using System.Security.Claims;
using Inventory.Core;
using Inventory.Core.Model;
using Inventory.Data.Services;
using Inventory.Server.Services;
using Inventory.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Tests;

/// <summary>Die Matrix der Mindestrollen, ihr Speicher und die Auswertung als Richtlinie.</summary>
public sealed class PermissionTests : IDisposable
{
    private readonly TestDb _db = new();
    private readonly SettingsService _settings;
    private readonly AuditService _audit;
    private readonly PermissionService _service;
    private static readonly AuditActor Admin = new("admin", AccessRole.Admin, AuditSource.Web);

    public PermissionTests()
    {
        _settings = new SettingsService(_db);
        _audit = new AuditService(_db);
        _service = new PermissionService(_settings, _audit, TimeProvider.System);
    }

    public void Dispose() => _db.Dispose();

    private static KeyValuePair<(string, PermissionChannel), AccessRole> Set(string key, PermissionChannel channel, AccessRole role) => KeyValuePair.Create((key, channel), role);

    [Fact]
    public void The_catalog_is_consistent()
    {
        Assert.Equal(Permissions.All.Count, Permissions.All.Select(p => p.Key).Distinct().Count());
        foreach (var def in Permissions.All)
        {
            Assert.Equal(3, def.Defaults.Length);
            Assert.Equal(3, def.Locks.Length);
            // Ohne Werkzeug oder API-Aufruf, und was ein Assistent nie bekommt, ist aus.
            foreach (var channel in Permissions.Channels.Where(c => def.Lock(c) is PermissionLock.NoTool or PermissionLock.NoApi or PermissionLock.NeverAssistant or PermissionLock.NeedsPerson))
                Assert.True(def.Default(channel) == AccessRole.None, $"{def.Key} {channel}");
        }
    }

    [Fact]
    public void The_defaults_are_the_roles_from_before()
    {
        var matrix = PermissionMatrix.Defaults;
        Assert.True(matrix.IsDefault);
        Assert.Null(matrix.ToJson());
        Assert.False(matrix.Allows(Permissions.EventsRead, PermissionChannel.Mcp, AccessRole.Viewer));
        Assert.True(matrix.Allows(Permissions.EventsRead, PermissionChannel.Mcp, AccessRole.Operator));
        Assert.False(matrix.Allows(Permissions.EventsSecurity, PermissionChannel.Api, AccessRole.Operator));
        Assert.True(matrix.Allows(Permissions.LogsRead, PermissionChannel.Ui, AccessRole.Viewer));
        Assert.True(matrix.Allows(Permissions.PackagesEdit, PermissionChannel.Mcp, AccessRole.Operator));
        Assert.False(matrix.Allows(Permissions.PackagesEdit, PermissionChannel.Api, AccessRole.Operator));
        // Auch Administratoren bekommen per MCP keinen Remote-Befehl.
        Assert.False(matrix.Allows(Permissions.RemoteCommand, PermissionChannel.Mcp, AccessRole.Admin));
        Assert.False(matrix.Allows(Permissions.InventoryRead, PermissionChannel.Ui, AccessRole.None));
    }

    [Fact]
    public void A_switched_off_channel_allows_nobody()
    {
        var matrix = PermissionMatrix.Defaults.With([Set(Permissions.DeployStart, PermissionChannel.Api, AccessRole.None)]);
        Assert.False(matrix.Allows(Permissions.DeployStart, PermissionChannel.Api, AccessRole.Admin));
        Assert.True(matrix.Allows(Permissions.DeployStart, PermissionChannel.Ui, AccessRole.Operator));
    }

    [Fact]
    public void Locked_fields_and_unknown_functions_are_rejected()
    {
        Assert.Throws<ArgumentException>(() => PermissionMatrix.Defaults.With([Set(Permissions.RemoteCommand, PermissionChannel.Mcp, AccessRole.Admin)]));
        Assert.Throws<ArgumentException>(() => PermissionMatrix.Defaults.With([Set(Permissions.InventoryRead, PermissionChannel.Ui, AccessRole.Operator)]));
        Assert.Throws<ArgumentException>(() => PermissionMatrix.Defaults.With([Set("nope.unknown", PermissionChannel.Api, AccessRole.Admin)]));
        Assert.Throws<ArgumentException>(() => PermissionMatrix.Defaults.With([Set(Permissions.EventsRead, PermissionChannel.Api, (AccessRole)42)]));
        // Ein festes Feld mit seiner Vorgabe ist keine Änderung und stört nicht (die Seite schickt nur freie Felder, ein Skript vielleicht alle).
        Assert.True(PermissionMatrix.Defaults.With([Set(Permissions.RemoteCommand, PermissionChannel.Mcp, AccessRole.None)]).IsDefault);
    }

    [Fact]
    public void Only_differences_are_stored_and_read_back()
    {
        var matrix = PermissionMatrix.Defaults.With([
            Set(Permissions.EventsRead, PermissionChannel.Mcp, AccessRole.Viewer),
            Set(Permissions.EventsRead, PermissionChannel.Api, AccessRole.Operator),
            Set(Permissions.DeployStart, PermissionChannel.Api, AccessRole.None),
        ]);
        var json = matrix.ToJson();
        Assert.Equal("""{"events.read":{"Mcp":"Viewer"},"deploy.start":{"Api":"None"}}""", json);

        var read = PermissionMatrix.Parse(json);
        Assert.Equal(AccessRole.Viewer, read.Required(Permissions.EventsRead, PermissionChannel.Mcp));
        Assert.Equal(AccessRole.None, read.Required(Permissions.DeployStart, PermissionChannel.Api));
        Assert.Empty(read.ChangesFrom(matrix));
        Assert.Equal(
            [new PermissionChange(Permissions.EventsRead, PermissionChannel.Mcp, AccessRole.Operator, AccessRole.Viewer),
             new PermissionChange(Permissions.DeployStart, PermissionChannel.Api, AccessRole.Operator, AccessRole.None)],
            read.ChangesFrom(PermissionMatrix.Defaults));
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("""{"remote.command":{"Mcp":"Viewer"},"inventory.read":{"Ui":"Admin"}}""")]
    [InlineData("""{"gone.feature":{"Api":"Viewer"},"events.read":{"Web":"Viewer","Mcp":"Superuser"}}""")]
    [InlineData("""{"events.read":null}""")]
    public void A_broken_or_manipulated_setting_falls_back_to_the_defaults(string json) =>
        Assert.True(PermissionMatrix.Parse(json).IsDefault);

    [Fact]
    public async Task Saving_stores_the_differences_and_writes_the_audit_log()
    {
        var changes = await _service.SaveAsync([
            Set(Permissions.EventsRead, PermissionChannel.Mcp, AccessRole.Viewer),
            Set(Permissions.LogsRead, PermissionChannel.Api, AccessRole.Viewer),
        ], Admin);

        Assert.Equal([new PermissionChange(Permissions.EventsRead, PermissionChannel.Mcp, AccessRole.Operator, AccessRole.Viewer)], changes);
        Assert.Equal("""{"events.read":{"Mcp":"Viewer"}}""", await _settings.GetAsync(SettingKeys.Permissions));
        Assert.True((await _service.CurrentAsync()).Allows(Permissions.EventsRead, PermissionChannel.Mcp, AccessRole.Viewer));
        var entry = Assert.Single(await _audit.ListAsync(), e => e.Action == "Permissions changed");
        Assert.Equal("events.read MCP: Operator → Viewer", entry.Details);
        Assert.Equal("admin", entry.User);

        // Dasselbe noch einmal ändert nichts und schreibt nichts.
        Assert.Empty(await _service.SaveAsync([Set(Permissions.EventsRead, PermissionChannel.Mcp, AccessRole.Viewer)], Admin));
        Assert.Single(await _audit.ListAsync(), e => e.Action == "Permissions changed");

        Assert.Single(await _service.ResetAsync(Admin));
        Assert.Null(await _settings.GetAsync(SettingKeys.Permissions));
        Assert.True((await _service.CurrentAsync()).IsDefault);
    }

    [Fact]
    public async Task A_locked_field_is_neither_saved_nor_taken_from_the_database()
    {
        await Assert.ThrowsAsync<ArgumentException>(() => _service.SaveAsync([Set(Permissions.LogsFree, PermissionChannel.Mcp, AccessRole.Admin)], Admin));
        Assert.Null(await _settings.GetAsync(SettingKeys.Permissions));

        await _settings.SetAsync(SettingKeys.Permissions, """{"logs.free":{"Mcp":"Viewer"},"events.read":{"Mcp":"Viewer"}}""");
        var fresh = new PermissionService(_settings, _audit, TimeProvider.System);
        var matrix = await fresh.CurrentAsync();
        Assert.False(matrix.Allows(Permissions.LogsFree, PermissionChannel.Mcp, AccessRole.Admin));
        Assert.True(matrix.Allows(Permissions.EventsRead, PermissionChannel.Mcp, AccessRole.Viewer));
    }

    [Fact]
    public async Task The_cache_reads_a_replaced_setting_after_its_maximum_age()
    {
        var time = new ManualTime();
        var service = new PermissionService(_settings, _audit, time);
        Assert.True((await service.CurrentAsync()).IsDefault);
        // Wie nach einem Datenimport: die Einstellung ändert sich an der Seite vorbei.
        await _settings.SetAsync(SettingKeys.Permissions, """{"events.read":{"Mcp":"Viewer"}}""");
        Assert.True((await service.CurrentAsync()).IsDefault);
        time.Advance(PermissionService.MaxAge);
        Assert.False((await service.CurrentAsync()).IsDefault);
    }

    /// <summary>Hält den ersten Datenbankzugriff an, bis der Test ihn freigibt.</summary>
    private sealed class GatedDb(TestDb inner) : IDbContextFactory<InventoryDbContext>
    {
        private int _armed = 1;
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public InventoryDbContext CreateDbContext() => inner.CreateDbContext();

        public async Task<InventoryDbContext> CreateDbContextAsync(CancellationToken ct = default)
        {
            if (Interlocked.Exchange(ref _armed, 0) == 1)
            {
                Entered.SetResult();
                await Release.Task;
            }
            return inner.CreateDbContext();
        }
    }

    [Fact]
    public async Task Reloading_and_saving_do_not_overlap()
    {
        var gated = new GatedDb(_db);
        var service = new PermissionService(new SettingsService(gated), _audit, TimeProvider.System);
        var load = service.CurrentAsync().AsTask();
        await gated.Entered.Task;

        // Liefe das Speichern jetzt durch, könnte das angehaltene Nachladen danach den alten Stand in den Zwischenspeicher schreiben.
        var save = service.SaveAsync([Set(Permissions.EventsRead, PermissionChannel.Mcp, AccessRole.Viewer)], Admin);
        await Task.Delay(200);
        Assert.False(save.IsCompleted);

        gated.Release.SetResult();
        await Task.WhenAll(load, save);
        Assert.True((await service.CurrentAsync()).Allows(Permissions.EventsRead, PermissionChannel.Mcp, AccessRole.Viewer));
    }

    private sealed class ManualTime : TimeProvider
    {
        private DateTimeOffset _now = new(2026, 12, 1, 8, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan by) => _now += by;
    }

    [Theory]
    [InlineData("perm:mcp:events.read", PermissionChannel.Mcp, "events.read")]
    [InlineData("perm:api:deploy.start", PermissionChannel.Api, "deploy.start")]
    [InlineData("perm:ui:inventory.read", PermissionChannel.Ui, "inventory.read")]
    public void Policy_names_carry_channel_and_function(string name, PermissionChannel channel, string key)
    {
        Assert.Equal(name, PermissionPolicies.Name(channel, key));
        Assert.True(PermissionPolicies.TryParse(name, out var parsedChannel, out var parsedKey));
        Assert.Equal((channel, key), (parsedChannel, parsedKey));
    }

    [Theory]
    [InlineData("Operator")]
    [InlineData("perm:mcp:nope")]
    [InlineData("perm:web:events.read")]
    [InlineData("perm:events.read")]
    public void Other_policy_names_are_not_permissions(string name) => Assert.False(PermissionPolicies.TryParse(name, out _, out _));

    private static ClaimsPrincipal User(AccessRole role) =>
        new(new ClaimsIdentity([new Claim(ClaimTypes.Name, "user"), new Claim(AccessControl.RoleClaim, role.ToString())], "test"));

    private async Task<bool> AllowsAsync(bool authenticationEnabled, ClaimsPrincipal user, PermissionChannel channel, string key)
    {
        var requirement = new PermissionRequirement(channel, key);
        var context = new AuthorizationHandlerContext([requirement], user, null);
        await new PermissionHandler(_service, authenticationEnabled).HandleAsync(context);
        return context.HasSucceeded;
    }

    [Fact]
    public async Task The_handler_uses_the_role_and_without_sign_in_everyone_counts_as_administrator()
    {
        await _service.SaveAsync([Set(Permissions.DeployStart, PermissionChannel.Api, AccessRole.None), Set(Permissions.EventsRead, PermissionChannel.Mcp, AccessRole.Viewer)], Admin);

        Assert.True(await AllowsAsync(true, User(AccessRole.Viewer), PermissionChannel.Mcp, Permissions.EventsRead));
        Assert.False(await AllowsAsync(true, User(AccessRole.Viewer), PermissionChannel.Api, Permissions.EventsRead));
        Assert.False(await AllowsAsync(true, new ClaimsPrincipal(new ClaimsIdentity()), PermissionChannel.Mcp, Permissions.EventsRead));
        Assert.False(await AllowsAsync(true, User(AccessRole.Admin), PermissionChannel.Api, Permissions.DeployStart));

        var anonymous = new ClaimsPrincipal(new ClaimsIdentity());
        Assert.True(await AllowsAsync(false, anonymous, PermissionChannel.Api, Permissions.EventsSecurity));
        // Abgeschaltet bleibt abgeschaltet, auch ohne Anmeldung.
        Assert.False(await AllowsAsync(false, anonymous, PermissionChannel.Api, Permissions.DeployStart));
        Assert.False(await AllowsAsync(false, anonymous, PermissionChannel.Mcp, Permissions.RemoteCommand));
    }

    private static ClaimsPrincipal Scoped(AccessRole role) => new(new ClaimsIdentity(
        [new Claim(AccessControl.RoleClaim, role.ToString()), new Claim(AccessControl.ScopedClaim, "1"), new Claim(AccessControl.ScopeClaim, "Site B")], "test"));

    [Fact]
    public async Task Editing_computers_and_collections_is_never_for_users_with_an_operator_area()
    {
        await _service.SaveAsync([
            Set(Permissions.ComputersEdit, PermissionChannel.Ui, AccessRole.Viewer), Set(Permissions.ComputersEdit, PermissionChannel.Api, AccessRole.Viewer),
            Set(Permissions.CollectionsEdit, PermissionChannel.Ui, AccessRole.Operator),
            Set(Permissions.ComputersMaintain, PermissionChannel.Ui, AccessRole.Operator),
        ], Admin);

        // Sonst ließe sich ein Rechner im Bereich auf einen anderen umlenken oder der Bereich selbst erweitern.
        Assert.False(await AllowsAsync(true, Scoped(AccessRole.Operator), PermissionChannel.Ui, Permissions.ComputersEdit));
        Assert.False(await AllowsAsync(true, Scoped(AccessRole.Operator), PermissionChannel.Api, Permissions.ComputersEdit));
        Assert.False(await AllowsAsync(true, Scoped(AccessRole.Operator), PermissionChannel.Ui, Permissions.CollectionsEdit));
        // Ohne Bereich gilt die eingestellte Rolle.
        Assert.True(await AllowsAsync(true, User(AccessRole.Viewer), PermissionChannel.Ui, Permissions.ComputersEdit));
        Assert.True(await AllowsAsync(true, User(AccessRole.Operator), PermissionChannel.Ui, Permissions.CollectionsEdit));
        // Andere Funktionen bleiben erlaubt; welche Rechner, entscheidet dort der Bereich.
        Assert.True(await AllowsAsync(true, Scoped(AccessRole.Operator), PermissionChannel.Ui, Permissions.ComputersMaintain));
        Assert.True(await AllowsAsync(true, Scoped(AccessRole.Operator), PermissionChannel.Ui, Permissions.ComputersScan));
    }

    [Fact]
    public void Operator_areas_also_restrict_viewers()
    {
        // Sonst wäre ein Betrachter, dem man das Scannen erlaubt, unbeschränkt, ein Operator aber nicht.
        Assert.Equal(["Site B"], AccessControl.ScopeOf(Scoped(AccessRole.Viewer)));
        Assert.Equal(["Site B"], AccessControl.ScopeOf(Scoped(AccessRole.Operator)));
        Assert.Null(AccessControl.ScopeOf(Scoped(AccessRole.Admin)));
    }
}
