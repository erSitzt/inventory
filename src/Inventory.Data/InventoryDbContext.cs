using System.Text.Json;
using Inventory.Contracts;
using Inventory.Core.Model;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace Inventory.Data;

public class InventoryDbContext(DbContextOptions<InventoryDbContext> options) : DbContext(options)
{
    public DbSet<Computer> Computers => Set<Computer>();
    public DbSet<Credential> Credentials => Set<Credential>();
    public DbSet<Setting> Settings => Set<Setting>();
    public DbSet<Collection> Collections => Set<Collection>();
    public DbSet<ComputerSoftware> Software => Set<ComputerSoftware>();
    public DbSet<ComputerHotfix> Hotfixes => Set<ComputerHotfix>();
    public DbSet<ComputerDisk> Disks => Set<ComputerDisk>();
    public DbSet<ComputerNetworkAdapter> NetworkAdapters => Set<ComputerNetworkAdapter>();
    public DbSet<ComputerWindowsService> Services => Set<ComputerWindowsService>();
    public DbSet<ComputerLocalUser> LocalUsers => Set<ComputerLocalUser>();
    public DbSet<ComputerLocalAdmin> LocalAdmins => Set<ComputerLocalAdmin>();
    public DbSet<ComputerUserProfile> UserProfiles => Set<ComputerUserProfile>();
    public DbSet<ComputerUserSighting> UserSightings => Set<ComputerUserSighting>();
    public DbSet<ComputerPendingUpdate> PendingUpdates => Set<ComputerPendingUpdate>();
    public DbSet<ComputerMemoryModule> MemoryModules => Set<ComputerMemoryModule>();
    public DbSet<ComputerPhysicalDisk> PhysicalDisks => Set<ComputerPhysicalDisk>();
    public DbSet<ComputerVolumeEncryption> Volumes => Set<ComputerVolumeEncryption>();
    public DbSet<ComputerMonitor> Monitors => Set<ComputerMonitor>();
    public DbSet<ComputerPrinter> Printers => Set<ComputerPrinter>();
    public DbSet<ComputerApp> Apps => Set<ComputerApp>();
    public DbSet<ComputerServerFeature> ServerFeatures => Set<ComputerServerFeature>();
    public DbSet<ComputerSqlInstance> SqlInstances => Set<ComputerSqlInstance>();
    public DbSet<ComputerOptionalFeature> OptionalFeatures => Set<ComputerOptionalFeature>();
    public DbSet<ComputerWslDistro> WslDistros => Set<ComputerWslDistro>();
    public DbSet<ComputerPrinterConnection> PrinterConnections => Set<ComputerPrinterConnection>();
    public DbSet<ComputerUpdatePolicySetting> UpdatePolicySettings => Set<ComputerUpdatePolicySetting>();
    public DbSet<HostedVirtualMachine> HostedVirtualMachines => Set<HostedVirtualMachine>();
    public DbSet<HypervisorManager> HypervisorManagers => Set<HypervisorManager>();
    public DbSet<HypervisorHost> HypervisorHosts => Set<HypervisorHost>();
    public DbSet<HypervisorVm> HypervisorVms => Set<HypervisorVm>();
    public DbSet<LicenseEntitlement> LicenseEntitlements => Set<LicenseEntitlement>();
    public DbSet<InventoryChange> InventoryChanges => Set<InventoryChange>();
    public DbSet<Package> Packages => Set<Package>();
    public DbSet<PackageStep> PackageSteps => Set<PackageStep>();
    public DbSet<PackageDependency> PackageDependencies => Set<PackageDependency>();
    public DbSet<Deployment> Deployments => Set<Deployment>();
    public DbSet<DeploymentRequest> DeploymentRequests => Set<DeploymentRequest>();
    public DbSet<DeploymentTarget> DeploymentTargets => Set<DeploymentTarget>();
    public DbSet<Schedule> Schedules => Set<Schedule>();
    public DbSet<AuditEntry> AuditEntries => Set<AuditEntry>();
    public DbSet<ApiToken> ApiTokens => Set<ApiToken>();
    public DbSet<NotificationChannel> NotificationChannels => Set<NotificationChannel>();
    public DbSet<AlertRule> AlertRules => Set<AlertRule>();
    public DbSet<AlertProblem> AlertProblems => Set<AlertProblem>();
    public DbSet<Report> Reports => Set<Report>();
    public DbSet<DailySnapshot> DailySnapshots => Set<DailySnapshot>();
    public DbSet<SoftwareLicense> SoftwareLicenses => Set<SoftwareLicense>();
    public DbSet<NetworkRange> NetworkRanges => Set<NetworkRange>();
    public DbSet<NetworkDevice> NetworkDevices => Set<NetworkDevice>();
    public DbSet<DeviceSupply> DeviceSupplies => Set<DeviceSupply>();
    public DbSet<NetworkTrace> NetworkTraces => Set<NetworkTrace>();
    public DbSet<DeviceNeighbor> DeviceNeighbors => Set<DeviceNeighbor>();
    public DbSet<DevicePortMac> DevicePortMacs => Set<DevicePortMac>();
    public DbSet<DevicePort> DevicePorts => Set<DevicePort>();
    public DbSet<StackMember> StackMembers => Set<StackMember>();
    public DbSet<StackPort> StackPorts => Set<StackPort>();
    public DbSet<StackMemberLocation> StackMemberLocations => Set<StackMemberLocation>();
    public DbSet<Photo> Photos => Set<Photo>();
    public DbSet<PhotoLink> PhotoLinks => Set<PhotoLink>();
    public DbSet<DevicePart> DeviceParts => Set<DevicePart>();
    public DbSet<OwnSwitchLayout> OwnSwitchLayouts => Set<OwnSwitchLayout>();
    public DbSet<IpSubnet> IpSubnets => Set<IpSubnet>();
    public DbSet<ComputerCustomValue> CustomValues => Set<ComputerCustomValue>();
    public DbSet<ComputerCustomScriptRun> CustomScriptRuns => Set<ComputerCustomScriptRun>();
    public DbSet<IpObservation> IpObservations => Set<IpObservation>();
    public DbSet<ComputerIpSighting> ComputerIpSightings => Set<ComputerIpSighting>();
    public DbSet<ComputerMacSighting> ComputerMacSightings => Set<ComputerMacSighting>();
    public DbSet<ScanAttempt> ScanAttempts => Set<ScanAttempt>();
    public DbSet<IpReservation> IpReservations => Set<IpReservation>();
    public DbSet<LogSource> LogSources => Set<LogSource>();
    public DbSet<ChatConversation> ChatConversations => Set<ChatConversation>();
    public DbSet<ChatConversationMessage> ChatConversationMessages => Set<ChatConversationMessage>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<ComputerUserSighting>(e => e.HasIndex(s => new { s.ComputerId, s.UserName, s.Day }).IsUnique());
        // Nicht eindeutig: Agent und Erreichbarkeitsprüfung können dieselbe neue Adresse gleichzeitig eintragen; doppelte
        // Einträge führt das Fortschreiben wieder zusammen.
        modelBuilder.Entity<ComputerIpSighting>(e =>
        {
            e.HasIndex(s => new { s.ComputerId, s.Address });
            e.Property(s => s.Address).HasMaxLength(45);
        });
        modelBuilder.Entity<ComputerMacSighting>(e =>
        {
            e.HasIndex(s => new { s.ComputerId, s.MacAddress }).IsUnique();
            e.HasIndex(s => s.MacAddress);
            e.Property(s => s.MacAddress).HasMaxLength(17);
            e.Property(s => s.AdapterName).HasMaxLength(256);
        });
        modelBuilder.Entity<ScanAttempt>(e =>
        {
            e.HasIndex(a => new { a.ComputerId, a.FinishedUtc });
            e.Property(a => a.Address).HasMaxLength(45);
            e.Property(a => a.AnsweringName).HasMaxLength(253);
            e.Property(a => a.Error).HasMaxLength(ScanAttempt.ErrorLength);
            e.Property(a => a.JobId).HasMaxLength(64);
        });
        modelBuilder.Entity<Computer>(e =>
        {
            e.Property(c => c.Name).UseCollation("NOCASE").HasMaxLength(253);
            e.HasIndex(c => c.Name).IsUnique();
            e.HasOne(c => c.Credential).WithMany().HasForeignKey(c => c.CredentialId).OnDelete(DeleteBehavior.SetNull);
            e.HasMany(c => c.Software).WithOne().HasForeignKey(s => s.ComputerId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(c => c.Hotfixes).WithOne().HasForeignKey(s => s.ComputerId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(c => c.Disks).WithOne().HasForeignKey(s => s.ComputerId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(c => c.NetworkAdapters).WithOne().HasForeignKey(s => s.ComputerId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(c => c.Services).WithOne().HasForeignKey(s => s.ComputerId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(c => c.LocalUsers).WithOne().HasForeignKey(s => s.ComputerId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(c => c.LocalAdmins).WithOne().HasForeignKey(s => s.ComputerId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(c => c.UserProfiles).WithOne().HasForeignKey(s => s.ComputerId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany<ComputerUserSighting>().WithOne().HasForeignKey(s => s.ComputerId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany<ComputerIpSighting>().WithOne().HasForeignKey(s => s.ComputerId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany<ComputerMacSighting>().WithOne().HasForeignKey(s => s.ComputerId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany<ScanAttempt>().WithOne().HasForeignKey(a => a.ComputerId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(c => c.PendingUpdates).WithOne().HasForeignKey(s => s.ComputerId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(c => c.MemoryModules).WithOne().HasForeignKey(s => s.ComputerId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(c => c.PhysicalDisks).WithOne().HasForeignKey(s => s.ComputerId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(c => c.Volumes).WithOne().HasForeignKey(s => s.ComputerId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(c => c.Monitors).WithOne().HasForeignKey(s => s.ComputerId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(c => c.Printers).WithOne().HasForeignKey(s => s.ComputerId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(c => c.Apps).WithOne().HasForeignKey(s => s.ComputerId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(c => c.ServerFeatures).WithOne().HasForeignKey(s => s.ComputerId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(c => c.SqlInstances).WithOne().HasForeignKey(s => s.ComputerId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(c => c.OptionalFeatures).WithOne().HasForeignKey(s => s.ComputerId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(c => c.WslDistros).WithOne().HasForeignKey(s => s.ComputerId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(c => c.PrinterConnections).WithOne().HasForeignKey(s => s.ComputerId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(c => c.UpdatePolicySettings).WithOne().HasForeignKey(s => s.ComputerId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(c => c.VirtualMachines).WithOne().HasForeignKey(s => s.ComputerId).OnDelete(DeleteBehavior.Cascade);
            // Verschwindet der Host aus dem Inventar, ist die VM nur nicht mehr zugeordnet.
            e.HasOne<Computer>().WithMany().HasForeignKey(c => c.HostComputerId).OnDelete(DeleteBehavior.SetNull);
            e.HasIndex(c => c.BiosUuid);
            e.HasOne<HypervisorHost>().WithMany().HasForeignKey(c => c.HypervisorHostId).OnDelete(DeleteBehavior.SetNull);
            e.HasMany<InventoryChange>().WithOne().HasForeignKey(s => s.ComputerId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ComputerSoftware>(e =>
        {
            e.Property(s => s.Name).UseCollation("NOCASE");
            e.HasIndex(s => s.Name);
        });

        modelBuilder.Entity<LicenseEntitlement>(e =>
        {
            e.Property(l => l.Product).HasMaxLength(100);
            e.HasIndex(l => l.Product);
        });

        modelBuilder.Entity<HypervisorManager>(e =>
        {
            e.Property(m => m.Name).UseCollation("NOCASE").HasMaxLength(100);
            e.HasIndex(m => m.Name).IsUnique();
            e.HasOne<Credential>().WithMany().HasForeignKey(m => m.CredentialId).OnDelete(DeleteBehavior.SetNull);
        });
        modelBuilder.Entity<HypervisorHost>(e =>
        {
            e.HasIndex(h => new { h.ManagerId, h.ExternalId }).IsUnique();
            e.HasOne<HypervisorManager>().WithMany().HasForeignKey(h => h.ManagerId).OnDelete(DeleteBehavior.Cascade);
            // Verschwindet ein Host, bleiben seine VMs bis zum nächsten Abgleich ohne Host.
            e.HasMany(h => h.VirtualMachines).WithOne().HasForeignKey(v => v.HostId).OnDelete(DeleteBehavior.SetNull);
        });
        modelBuilder.Entity<HypervisorVm>(e =>
        {
            e.HasIndex(v => new { v.ManagerId, v.ExternalId }).IsUnique();
            e.HasOne<HypervisorManager>().WithMany().HasForeignKey(v => v.ManagerId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(v => v.BiosUuid);
            e.HasOne<Computer>().WithMany().HasForeignKey(v => v.GuestComputerId).OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<HostedVirtualMachine>(e =>
        {
            e.HasIndex(v => v.BiosUuid);
            e.HasOne<Computer>().WithMany().HasForeignKey(v => v.GuestComputerId).OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<InventoryChange>().HasIndex(c => c.TimeUtc);
        modelBuilder.Entity<AuditEntry>().HasIndex(e => e.TimeUtc);

        modelBuilder.Entity<NotificationChannel>(e =>
        {
            e.Property(c => c.Name).UseCollation("NOCASE").HasMaxLength(200);
            e.HasIndex(c => c.Name).IsUnique();
            // Gelöschte Zugangsdaten: der Kanal bleibt, meldet sich aber nicht mehr an (und der nächste Versand zeigt den Fehler).
            e.HasOne(c => c.Credential).WithMany().HasForeignKey(c => c.CredentialId).OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<AlertRule>(e =>
        {
            e.Property(r => r.Name).UseCollation("NOCASE").HasMaxLength(200);
            e.HasIndex(r => r.Name).IsUnique();
            // Ohne ihre Sammlung kann die Regel nichts mehr prüfen; sie bleibt sichtbar und ruht.
            e.HasOne(r => r.Collection).WithMany().HasForeignKey(r => r.CollectionId).OnDelete(DeleteBehavior.SetNull);
            e.HasMany(r => r.Channels).WithMany().UsingEntity("AlertRuleChannels");
            e.Property(r => r.Check).HasConversion(
                check => check == null ? null : JsonSerializer.Serialize(check, JsonSerializerOptions.Default),
                json => json == null ? null : JsonSerializer.Deserialize<AlertCheckSettings>(json, JsonSerializerOptions.Default));
        });

        modelBuilder.Entity<AlertProblem>(e =>
        {
            e.HasIndex(p => new { p.RuleId, p.ResolvedUtc });
            e.HasOne(p => p.Rule).WithMany().HasForeignKey(p => p.RuleId).OnDelete(DeleteBehavior.Cascade);
            // Ein gelöschter Rechner hat keine Probleme mehr; sie verschwinden still, ohne Entwarnung.
            e.HasOne(p => p.Computer).WithMany().HasForeignKey(p => p.ComputerId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<NetworkDevice>().WithMany().HasForeignKey(p => p.DeviceId).OnDelete(DeleteBehavior.Cascade);
            e.Property(p => p.Key).HasMaxLength(400);
        });

        modelBuilder.Entity<DailySnapshot>().HasIndex(s => s.Date).IsUnique();

        modelBuilder.Entity<SoftwareLicense>(e =>
        {
            e.Property(l => l.Name).UseCollation("NOCASE").HasMaxLength(200);
            e.HasIndex(l => l.Name).IsUnique();
        });

        modelBuilder.Entity<NetworkRange>(e =>
        {
            e.Property(r => r.Name).UseCollation("NOCASE").HasMaxLength(200);
            e.HasIndex(r => r.Name).IsUnique();
        });

        modelBuilder.Entity<NetworkDevice>(e =>
        {
            e.HasIndex(d => d.IpAddress).IsUnique();
            e.HasIndex(d => d.MacAddress);
            e.Ignore(d => d.Kind);
            e.Ignore(d => d.DisplayName);
            e.Ignore(d => d.ModelText);
            e.Ignore(d => d.Ports);
            // Der Rechner verschwindet, das Gerät bleibt; ebenso ohne seinen Bereich.
            e.HasOne(d => d.Computer).WithMany().HasForeignKey(d => d.ComputerId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne(d => d.NetworkRange).WithMany().HasForeignKey(d => d.NetworkRangeId).OnDelete(DeleteBehavior.SetNull);
            e.HasMany(d => d.Supplies).WithOne().HasForeignKey(s => s.NetworkDeviceId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<DeviceSupply>().Ignore(s => s.Percent);
        modelBuilder.Entity<Photo>(e =>
        {
            e.HasIndex(p => p.Hash).IsUnique();
            e.HasMany(p => p.Links).WithOne().HasForeignKey(l => l.PhotoId).OnDelete(DeleteBehavior.Cascade);
        });
        // Mit dem Gerät oder Rechner geht nur die Zuordnung; das Foto bleibt.
        modelBuilder.Entity<PhotoLink>(e =>
        {
            e.HasIndex(l => new { l.PhotoId, l.NetworkDeviceId }).IsUnique();
            e.HasIndex(l => new { l.PhotoId, l.ComputerId }).IsUnique();
            e.HasOne(l => l.NetworkDevice).WithMany().HasForeignKey(l => l.NetworkDeviceId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(l => l.Computer).WithMany().HasForeignKey(l => l.ComputerId).OnDelete(DeleteBehavior.Cascade);
        });
        // Nachbarn und gelernte Adressen gehören zum meldenden Gerät; verschwindet der Nachbar, bleibt der Eintrag ohne Zuordnung.
        modelBuilder.Entity<DeviceNeighbor>(e =>
        {
            e.Ignore(n => n.LeadsToInfrastructure);
            e.Ignore(n => n.DisplayName);
            e.HasIndex(n => n.NetworkDeviceId);
            e.HasOne<NetworkDevice>().WithMany().HasForeignKey(n => n.NetworkDeviceId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(n => n.NeighborDevice).WithMany().HasForeignKey(n => n.NeighborDeviceId).OnDelete(DeleteBehavior.SetNull);
        });
        modelBuilder.Entity<DevicePortMac>(e =>
        {
            e.HasIndex(m => m.MacAddress);
            e.HasIndex(m => m.NetworkDeviceId);
            e.HasOne<NetworkDevice>().WithMany().HasForeignKey(m => m.NetworkDeviceId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<DevicePort>(e =>
        {
            e.HasIndex(p => p.NetworkDeviceId);
            e.HasOne<NetworkDevice>().WithMany().HasForeignKey(p => p.NetworkDeviceId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<StackMember>(e =>
        {
            e.HasIndex(m => m.NetworkDeviceId);
            e.HasOne<NetworkDevice>().WithMany().HasForeignKey(m => m.NetworkDeviceId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<StackMemberLocation>(e =>
        {
            e.HasIndex(l => new { l.NetworkDeviceId, l.Member }).IsUnique();
            e.HasOne<NetworkDevice>().WithMany().HasForeignKey(l => l.NetworkDeviceId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<StackPort>(e =>
        {
            e.HasIndex(p => p.NetworkDeviceId);
            e.HasOne<NetworkDevice>().WithMany().HasForeignKey(p => p.NetworkDeviceId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<DevicePart>(e =>
        {
            e.HasIndex(p => p.NetworkDeviceId);
            e.HasOne<NetworkDevice>().WithMany().HasForeignKey(p => p.NetworkDeviceId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<NetworkTrace>().Ignore(t => t.HopList);

        // Werte eigener Inventarfelder verschwinden mit dem Rechner.
        modelBuilder.Entity<ComputerCustomValue>(e =>
        {
            e.HasIndex(v => new { v.ComputerId, v.Key }).IsUnique();
            e.HasIndex(v => v.Key);
            e.HasOne<Computer>().WithMany(c => c.CustomValues).HasForeignKey(v => v.ComputerId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<ComputerCustomScriptRun>(e =>
        {
            e.HasIndex(r => new { r.ComputerId, r.Script }).IsUnique();
            e.HasOne<Computer>().WithMany().HasForeignKey(r => r.ComputerId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<IpSubnet>(e =>
        {
            e.Property(s => s.Name).UseCollation("NOCASE").HasMaxLength(200);
            e.HasIndex(s => s.Name).IsUnique();
            e.HasIndex(s => s.Cidr).IsUnique();
        });
        // Mit dem Subnetz verschwinden seine Beobachtungen und Reservierungen.
        modelBuilder.Entity<IpObservation>(e =>
        {
            e.HasIndex(o => new { o.SubnetId, o.Address }).IsUnique();
            e.HasOne<IpSubnet>().WithMany().HasForeignKey(o => o.SubnetId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<IpReservation>(e =>
        {
            e.HasIndex(r => r.Address).IsUnique();
            e.HasOne<IpSubnet>().WithMany().HasForeignKey(r => r.SubnetId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Report>(e =>
        {
            e.Property(r => r.Name).UseCollation("NOCASE").HasMaxLength(200);
            e.HasIndex(r => r.Name).IsUnique();
            // Ohne ihre Sammlung zeigt der Bericht wieder alle Rechner; das ist auf der Berichtsseite zu sehen.
            e.HasOne(r => r.Collection).WithMany().HasForeignKey(r => r.CollectionId).OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<Credential>(e =>
        {
            e.Property(c => c.Name).UseCollation("NOCASE").HasMaxLength(200);
            e.HasIndex(c => c.Name).IsUnique();
        });

        modelBuilder.Entity<Collection>(e =>
        {
            e.Property(c => c.Name).UseCollation("NOCASE").HasMaxLength(200);
            e.HasIndex(c => c.Name).IsUnique();
            e.HasMany(c => c.Members).WithMany(c => c.Collections).UsingEntity("CollectionMembers");
            // Restrict: DeleteAsync hängt die Kinder vorher eine Ebene höher.
            e.HasOne<Collection>().WithMany().HasForeignKey(c => c.ParentId).OnDelete(DeleteBehavior.Restrict);
            e.Property(c => c.MaintenanceWindow).HasConversion(
                window => window == null ? null : JsonSerializer.Serialize(window, JsonSerializerOptions.Default),
                json => json == null ? null : JsonSerializer.Deserialize<MaintenanceWindow>(json, JsonSerializerOptions.Default));
            e.Property(c => c.Rules)
                .HasConversion(
                    rules => JsonSerializer.Serialize(rules, JsonSerializerOptions.Default),
                    json => JsonSerializer.Deserialize<List<CollectionRule>>(json, JsonSerializerOptions.Default) ?? new List<CollectionRule>())
                .Metadata.SetValueComparer(new ValueComparer<List<CollectionRule>>(
                    (a, b) => JsonSerializer.Serialize(a, JsonSerializerOptions.Default) == JsonSerializer.Serialize(b, JsonSerializerOptions.Default),
                    rules => JsonSerializer.Serialize(rules, JsonSerializerOptions.Default).GetHashCode(),
                    rules => JsonSerializer.Deserialize<List<CollectionRule>>(JsonSerializer.Serialize(rules, JsonSerializerOptions.Default), JsonSerializerOptions.Default)!));
        });

        modelBuilder.Entity<Package>(e =>
        {
            e.Property(p => p.Name).UseCollation("NOCASE").HasMaxLength(200);
            e.HasIndex(p => p.Name).IsUnique();
            e.Property(p => p.Folder).HasMaxLength(400);
            e.HasMany(p => p.Steps).WithOne().HasForeignKey(s => s.PackageId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Collection>().WithMany().HasForeignKey(p => p.CatalogCollectionId).OnDelete(DeleteBehavior.SetNull);
            e.Property(p => p.Detection).HasConversion(
                detection => detection == null ? null : JobJson.Serialize(detection, false),
                json => json == null ? null : JobJson.Deserialize<StepConditions>(json));
        });

        // Mit dem Paket verschwinden seine offenen und erledigten Anfragen.
        modelBuilder.Entity<DeploymentRequest>(e =>
        {
            e.HasOne(r => r.Package).WithMany().HasForeignKey(r => r.PackageId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(r => r.Status);
            e.Property(r => r.ComputerIds).HasConversion(
                ids => string.Join(',', ids),
                text => text.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(int.Parse).ToList(),
                new Microsoft.EntityFrameworkCore.ChangeTracking.ValueComparer<List<int>>((a, b) => a!.SequenceEqual(b!), l => l.Aggregate(0, (h, v) => HashCode.Combine(h, v)), l => l.ToList()));
        });

        modelBuilder.Entity<PackageDependency>(e =>
        {
            e.HasOne<Package>().WithMany(p => p.Dependencies).HasForeignKey(d => d.PackageId).OnDelete(DeleteBehavior.Cascade);
            // Wird das vorausgesetzte Paket gelöscht, entfällt die Voraussetzung.
            e.HasOne(d => d.RequiredPackage).WithMany().HasForeignKey(d => d.RequiredPackageId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(d => new { d.PackageId, d.RequiredPackageId }).IsUnique();
        });

        modelBuilder.Entity<PackageStep>(e =>
        {
            // Wird ein eingebettetes Paket gelöscht, verschwindet auch der Schritt, der es aufruft.
            e.HasOne(s => s.NestedPackage).WithMany().HasForeignKey(s => s.NestedPackageId).OnDelete(DeleteBehavior.Cascade);
            e.Property(s => s.Definition).HasConversion(
                step => JobJson.Serialize(step, false),
                json => JobJson.Deserialize<JobStep>(json) ?? new JobStep());
        });

        modelBuilder.Entity<Deployment>(e =>
        {
            e.HasOne<Schedule>().WithMany().HasForeignKey(d => d.ScheduleId).OnDelete(DeleteBehavior.SetNull);
            e.HasMany(d => d.Targets).WithOne().HasForeignKey(t => t.DeploymentId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Package>().WithMany().HasForeignKey(d => d.PackageId).OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<LogSource>(e =>
        {
            e.Property(s => s.Name).UseCollation("NOCASE").HasMaxLength(200);
            e.HasIndex(s => s.Name).IsUnique();
            e.HasIndex(s => s.BuiltInKey).IsUnique();
            e.Property(s => s.Paths)
                .HasConversion(
                    paths => JsonSerializer.Serialize(paths, JsonSerializerOptions.Default),
                    json => JsonSerializer.Deserialize<List<string>>(json, JsonSerializerOptions.Default) ?? new List<string>())
                .Metadata.SetValueComparer(new ValueComparer<List<string>>(
                    (a, b) => a!.SequenceEqual(b!),
                    paths => paths.Aggregate(0, (hash, path) => HashCode.Combine(hash, path.GetHashCode())),
                    paths => paths.ToList()));
            e.Property(s => s.Rules)
                .HasConversion(
                    rules => JsonSerializer.Serialize(rules, JsonSerializerOptions.Default),
                    json => JsonSerializer.Deserialize<List<CollectionRule>>(json, JsonSerializerOptions.Default) ?? new List<CollectionRule>())
                .Metadata.SetValueComparer(new ValueComparer<List<CollectionRule>>(
                    (a, b) => JsonSerializer.Serialize(a, JsonSerializerOptions.Default) == JsonSerializer.Serialize(b, JsonSerializerOptions.Default),
                    rules => JsonSerializer.Serialize(rules, JsonSerializerOptions.Default).GetHashCode(),
                    rules => JsonSerializer.Deserialize<List<CollectionRule>>(JsonSerializer.Serialize(rules, JsonSerializerOptions.Default), JsonSerializerOptions.Default)!));
        });

        modelBuilder.Entity<DeploymentTarget>(e =>
        {
            e.HasOne<Computer>().WithMany().HasForeignKey(t => t.ComputerId).OnDelete(DeleteBehavior.SetNull);
            // Ein nachgeliefertes Ergebnis wird über die Job-Kennung zugeordnet.
            e.HasIndex(t => t.JobId);
            e.Property(t => t.Steps)
                .HasConversion(
                    steps => JobJson.Serialize(steps, false),
                    json => JobJson.Deserialize<List<StepResult>>(json) ?? new List<StepResult>())
                .Metadata.SetValueComparer(new ValueComparer<List<StepResult>>(
                    (a, b) => ReferenceEquals(a, b),
                    steps => steps.Count,
                    steps => steps.ToList()));
        });

        modelBuilder.Entity<Schedule>(e =>
        {
            e.HasOne(s => s.Package).WithMany().HasForeignKey(s => s.PackageId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(s => s.Collection).WithMany().HasForeignKey(s => s.CollectionId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(s => s.Report).WithMany().HasForeignKey(s => s.ReportId).OnDelete(DeleteBehavior.Cascade);
            // Mit dem Kanal geht auch der Zeitplan: ohne ihn fiele der Versand auf "alle Kanäle" zurück und der Bericht erreichte mehr Empfänger als gewollt.
            e.HasOne(s => s.NotificationChannel).WithMany().HasForeignKey(s => s.NotificationChannelId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ApiToken>().HasIndex(t => t.TokenHash).IsUnique();

        modelBuilder.Entity<Setting>().HasKey(s => s.Key);

        modelBuilder.Entity<ChatConversation>(e =>
        {
            // Kennung des Kontos (oidc:Aussteller|sub, windows:SID); sub unterscheidet Groß- und Kleinschreibung.
            e.Property(c => c.Owner).HasMaxLength(300);
            e.Property(c => c.Title).HasMaxLength(200);
            e.HasIndex(c => new { c.Owner, c.UpdatedUtc });
            e.HasIndex(c => c.UpdatedUtc);
            e.HasMany(c => c.Messages).WithOne().HasForeignKey(m => m.ConversationId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<ChatConversationMessage>(e =>
        {
            e.Property(m => m.Role).HasMaxLength(20);
            e.HasIndex(m => new { m.ConversationId, m.Seq }).IsUnique();
        });
    }
}
