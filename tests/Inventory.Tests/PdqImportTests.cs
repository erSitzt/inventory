using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using Inventory.Contracts;
using Inventory.Core;
using Inventory.Core.Pdq;
using Inventory.Core.Model;
using Inventory.Data;
using Inventory.Data.Services;
using Microsoft.Data.Sqlite;

namespace Inventory.Tests;

public class PdqImportTests
{
    private static readonly PassthroughLocalizer L = PassthroughLocalizer.Instance;
    private const string Repository = @"\\pdq\Repository";

    // Aufbau wie ein echter Export von PDQ Deploy 20.2 (gekürzt, Namen geändert).
    private const string Export = """
        <?xml version="1.0" encoding="utf-8"?>
        <AdminArsenal.Export Code="PDQDeploy" Name="PDQ Deploy" Version="20.2.31.0" MinimumVersion="18.0">
          <Folder>
            <Name>Packages</Name>
            <Children type="list">
              <Package>
                <LibraryPackageId value="null" />
                <Name>Viewer</Name>
                <Path>Packages\Firma\Tools\Viewer</Path>
                <Description>Betrachter</Description>
                <Version />
                <PackageDefinition name="Definition">
                  <Conditions type="list">
                    <PackageStepCondition><Architecture>Bits64</Architecture><Version>Windows10, Windows11</Version><TypeName>OperatingSystem</TypeName></PackageStepCondition>
                    <PackageStepCondition><IsUserLoggedOn>AlwaysRun</IsUserLoggedOn><TypeName>LoggedOnUser</TypeName></PackageStepCondition>
                  </Conditions>
                  <RunAs value="null" />
                  <Timeout value="60" />
                  <UseCustomTimeout value="false" />
                  <Steps type="list">
                    <InstallStep>
                      <CustomCommandLine />
                      <FileName>$(Repository)\Viewer\viewer.msi</FileName>
                      <Files>$(Repository)\Viewer\settings.mst</Files>
                      <MsiOperation>Install</MsiOperation>
                      <Parameters>TRANSFORMS=settings.mst</Parameters>
                      <SuccessCodes>0,1641,3010</SuccessCodes>
                      <RunAs value="null" />
                      <Conditions type="list">
                        <PackageStepCondition>
                          <ConditionMode>DoesNotExist</ConditionMode><Hive>HKEY_LOCAL_MACHINE</Hive><Key>SOFTWARE\Viewer</Key>
                          <MatchToWow6432 value="false" /><ValueName /><TypeName>Registry</TypeName>
                        </PackageStepCondition>
                      </Conditions>
                      <ErrorMode>StopDeploymentFail</ErrorMode>
                      <Title>Install</Title>
                      <TypeName>Install</TypeName>
                      <IsEnabled value="true" />
                      <IsPostStep value="false" />
                    </InstallStep>
                    <CommandStep>
                      <Command>taskkill /im viewer.exe /f
        del "C:\Temp\viewer.log"</Command>
                      <Files />
                      <SuccessCodes>0,128</SuccessCodes>
                      <RunAs>LoggedOnUser</RunAs>
                      <Conditions type="list" />
                      <ErrorMode>Continue</ErrorMode>
                      <Title>Aufräumen</Title>
                      <TypeName>Command</TypeName>
                      <IsEnabled value="true" />
                      <IsPostStep value="false" />
                    </CommandStep>
                    <CommandStep>
                      <Command>echo aus</Command>
                      <Conditions type="list" />
                      <ErrorMode>StopDeploymentFail</ErrorMode>
                      <Title>Deaktiviert</Title>
                      <TypeName>Command</TypeName>
                      <IsEnabled value="false" />
                      <IsPostStep value="false" />
                    </CommandStep>
                    <MessageStep>
                      <Message>Fertig, bitte neu starten</Message>
                      <ShowForSeconds value="60" />
                      <WaitForUser value="false" />
                      <Conditions type="list" />
                      <ErrorMode>StopDeploymentFail</ErrorMode>
                      <Title>Hinweis</Title>
                      <TypeName>Message</TypeName>
                      <IsEnabled value="true" />
                      <IsPostStep value="false" />
                    </MessageStep>
                  </Steps>
                </PackageDefinition>
              </Package>
              <Package>
                <LibraryPackageId value="null" />
                <Name>Neustart</Name>
                <Path>Packages\Firma\Neustart</Path>
                <Description />
                <PackageDefinition name="Definition">
                  <Conditions type="list" />
                  <Steps type="list">
                    <RebootStep><Message>Neustart</Message><ShutdownOnly value="false" /><Conditions type="list" /><ErrorMode>StopDeploymentFail</ErrorMode><Title>Reboot</Title><TypeName>Reboot</TypeName><IsEnabled value="true" /><IsPostStep value="false" /></RebootStep>
                  </Steps>
                </PackageDefinition>
              </Package>
              <Package>
                <LibraryPackageId value="null" />
                <Name>Neustart</Name>
                <Path>Packages\Firma\Neustart</Path>
                <Description />
                <PackageDefinition name="Definition">
                  <Conditions type="list" />
                  <Steps type="list">
                    <SleepStep><Seconds value="30" /><Conditions type="list" /><ErrorMode>StopDeploymentFail</ErrorMode><Title>Warten</Title><TypeName>Sleep</TypeName><IsEnabled value="true" /><IsPostStep value="false" /></SleepStep>
                  </Steps>
                </PackageDefinition>
              </Package>
              <Package>
                <LibraryPackageId value="12" />
                <Name>Bundle</Name>
                <Path>Packages\Bundle</Path>
                <Description />
                <PackageDefinition name="Definition">
                  <Conditions type="list" />
                  <Steps type="list">
                    <NestedPackageStep><TargetPackageId value="1" /><TargetPackageName>Viewer</TargetPackageName><TargetPackagePath>Packages\Firma\Tools\Viewer</TargetPackagePath><Conditions type="list" /><ErrorMode>StopDeploymentFail</ErrorMode><Title>Viewer</Title><TypeName>NestedPackage</TypeName><IsEnabled value="true" /><IsPostStep value="false" /></NestedPackageStep>
                    <NestedPackageStep><TargetPackageId value="3" /><TargetPackageName>Neustart</TargetPackageName><TargetPackagePath>Packages\Firma\Neustart</TargetPackagePath><Conditions type="list" /><ErrorMode>StopDeploymentFail</ErrorMode><Title>Neustart</Title><TypeName>NestedPackage</TypeName><IsEnabled value="true" /><IsPostStep value="false" /></NestedPackageStep>
                  </Steps>
                </PackageDefinition>
              </Package>
            </Children>
          </Folder>
        </AdminArsenal.Export>
        """;

    private static List<PdqImportItem> FromXml() =>
        PdqImporter.Map(PdqImporter.ReadXml(new MemoryStream(Encoding.UTF8.GetBytes(Export)), L), Repository + "\\", L);

    [Fact]
    public void Xml_export_becomes_packages_with_runnable_steps()
    {
        var items = FromXml();
        Assert.Equal(4, items.Count);

        var viewer = items[0];
        Assert.Equal(@"Firma\Tools", viewer.Folder);
        Assert.Equal("Betrachter", viewer.Package.Description);
        Assert.False(viewer.Library);
        var steps = viewer.Package.Steps.Select(s => s.Definition).ToList();
        Assert.Equal(["Install", "Aufräumen", "Hinweis"], steps.Select(s => s.Name));

        // Der Installer läuft direkt von der Freigabe; Zusatzdateien landen vorher im Arbeitsverzeichnis.
        Assert.Equal(StepType.Command, steps[0].Type);
        Assert.Equal($"copy /y \"{Repository}\\Viewer\\settings.mst\" . >nul && msiexec.exe /i \"{Repository}\\Viewer\\viewer.msi\" /qn /norestart TRANSFORMS=settings.mst", steps[0].Script);
        Assert.Equal([0, 1641, 3010], steps[0].SuccessCodes);
        // Paketbedingung (Betriebssystem) und Schrittbedingung (Registry) gelten zusammen.
        Assert.Equal(@"HKLM\SOFTWARE\Viewer", steps[0].Conditions!.RegistryKeyMissing);
        Assert.Equal("x64", steps[0].Conditions!.Architecture);
        Assert.Equal("10.0", steps[0].Conditions!.MinOsVersion);
        Assert.Null(steps[0].Conditions!.BelowOsVersion);

        // Mehrzeilige Befehle laufen als Batchdatei.
        Assert.Equal(StepType.PowerShell, steps[1].Type);
        Assert.Contains("taskkill /im viewer.exe /f\r\ndel \"C:\\Temp\\viewer.log\"", steps[1].Script);
        Assert.True(steps[1].ContinueOnError);
        Assert.Equal(StepRunAs.LoggedOnUser, steps[1].RunAs);
        Assert.Equal([0, 128], steps[1].SuccessCodes);

        Assert.Equal("msg.exe * /TIME:60 'Fertig, bitte neu starten'", steps[2].Script);
        Assert.Contains(viewer.Warnings, w => w.Contains("client and server"));
    }

    [Fact]
    public void Xml_resolves_nested_packages_by_path_and_reports_ambiguous_ones()
    {
        var items = FromXml();
        var bundle = items[3];
        Assert.True(bundle.Library);
        Assert.Same(items[0], bundle.Nested[0].Target);
        Assert.Equal(0, bundle.Nested[0].StepIndex);
        Assert.Null(bundle.Nested[1].Target);
        Assert.Contains(bundle.Warnings, w => w.Contains("ambiguous"));
    }

    [Theory]
    [InlineData(@" Firma \ Tools\\", @"Firma\Tools")]
    [InlineData("Firma/Tools", @"Firma\Tools")]
    [InlineData(@" \ ", null)]
    [InlineData(null, null)]
    public void Package_folders_are_normalized(string? input, string? expected) =>
        Assert.Equal(expected, PackageService.NormalizeFolder(input));

    [Fact]
    public void Rejects_files_that_are_not_a_pdq_export()
    {
        Assert.Throws<InvalidDataException>(() => PdqImporter.ReadXml(new MemoryStream("<root />"u8.ToArray()), L));
    }

    [Fact]
    public void Database_copy_yields_the_same_packages_and_resolves_duplicates_by_id()
    {
        var path = Path.Combine(Path.GetTempPath(), $"pdq-{Guid.NewGuid():N}.db");
        try
        {
            BuildDatabase(path, XDocument.Parse(Export).Descendants("Package").ToList());
            var result = PdqDatabaseReader.Read(path, L);
            Assert.Null(result.Warning);
            Assert.Equal(Repository, result.Repository);
            var items = PdqImporter.Map(result.Packages, result.Repository, L);

            static string Shape(PdqImportItem i) => i.Path + JsonSerializer.Serialize(i.Package.Steps.Select(s => s.Definition));
            Assert.Equal(FromXml().Select(Shape).Order(), items.Select(Shape).Order());

            var bundle = items.Single(i => i.Package.Name == "Bundle");
            Assert.Equal("Warten", bundle.Nested[1].Target!.Package.Steps[0].Definition.Name);
            Assert.DoesNotContain(bundle.Warnings, w => w.Contains("ambiguous"));
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            File.Delete(path);
        }
    }

    [Fact]
    public void Database_reader_rejects_other_databases()
    {
        var path = Path.Combine(Path.GetTempPath(), $"pdq-{Guid.NewGuid():N}.db");
        try
        {
            using (var db = new SqliteConnection($"Data Source={path};Pooling=False"))
            {
                db.Open();
                Exec(db, "CREATE TABLE Other (Id INTEGER)");
            }
            Assert.Throws<InvalidDataException>(() => PdqDatabaseReader.Read(path, L));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task Import_creates_replaces_renames_and_uses_the_package_library()
    {
        using var db = new TestDb();
        var repoDir = Directory.CreateTempSubdirectory("inventory-pdq-").FullName;
        try
        {
            var packages = new PackageService(db, new PackageRepository(repoDir));
            var source = new CatalogTests.FakeCatalog();
            source.Publish("Vendor.Bundle", "Bundle", "1.0", "/qn");
            var catalog = new CatalogService(db, source, packages, new CollectionService(db), new AuditService(db), TimeProvider.System, "test", "index", "versions");
            var import = new PdqImportService(db, packages, catalog);
            var existing = await packages.SaveAsync(null, "Viewer", "0.9", "alt");
            await packages.SaveStepAsync(existing.Id, null, new JobStep { Name = "alt", Type = StepType.Command, Script = "echo" }, null);

            var preview = await import.ReadAsync(new MemoryStream(Encoding.UTF8.GetBytes(Export)), "Packages.xml", Repository);
            var rows = preview.Rows.ToDictionary(r => r.Item.Path + (r.Item.Package.Steps[0].Definition.Name == "Warten" ? "#2" : ""));
            var viewer = rows[@"Packages\Firma\Tools\Viewer"];
            Assert.Equal(existing.Id, viewer.Existing?.Id);
            Assert.Equal("Viewer (2)", viewer.Name);
            viewer.Action = PdqConflict.Replace;
            Assert.True(rows[@"Packages\Firma\Neustart#2"].DuplicateInImport);
            Assert.Equal("Neustart (2)", rows[@"Packages\Firma\Neustart#2"].Name);
            Assert.Equal("Bundle", rows[@"Packages\Bundle"].CatalogMatch?.Name);
            Assert.True(rows[@"Packages\Bundle"].UseCatalog);

            var result = await import.ImportAsync(preview.Rows, new AuditActor("admin"));
            Assert.Empty(result.Errors);
            Assert.Equal((2, 1, 1, 0), (result.Created, result.Replaced, result.FromLibrary, result.Skipped));

            var all = await packages.ListAsync();
            Assert.Equal(["Bundle", "Neustart", "Neustart (2)", "Viewer"], all.Select(p => p.Name));
            var replaced = (await packages.GetAsync(existing.Id))!;
            Assert.Equal(["Install", "Aufräumen", "Hinweis"], replaced.Steps.Select(s => s.Definition.Name));
            Assert.Equal(@"Firma\Tools", replaced.Folder);
            Assert.NotNull(replaced.ReplacedDefinition);
            // Aus der Bibliothek gilt deren Freigabe; die übernommenen PDQ-Pakete sind nicht freigegeben.
            Assert.All(all.Where(p => p.CatalogId is null), p => Assert.False(p.IsApproved));
        }
        finally
        {
            Directory.Delete(repoDir, recursive: true);
        }
    }

    [Fact]
    public async Task Import_embeds_nested_packages_imported_in_the_same_run()
    {
        using var db = new TestDb();
        var repoDir = Directory.CreateTempSubdirectory("inventory-pdq-").FullName;
        try
        {
            var packages = new PackageService(db, new PackageRepository(repoDir));
            var catalog = new CatalogService(db, new CatalogTests.FakeCatalog(), packages, new CollectionService(db), new AuditService(db), TimeProvider.System, "test", "index", "versions");
            var import = new PdqImportService(db, packages, catalog);
            var preview = await import.ReadAsync(new MemoryStream(Encoding.UTF8.GetBytes(Export)), "Packages.xml", Repository);

            var result = await import.ImportAsync(preview.Rows, new AuditActor("admin"));
            // Das mehrdeutige "Neustart" ist nicht aufgelöst: sein Schritt entfällt mit Hinweis.
            Assert.Single(result.Errors);
            var bundle = (await packages.GetAsync((await packages.ListAsync()).Single(p => p.Name == "Bundle").Id))!;
            Assert.Equal("Viewer", Assert.Single(bundle.Steps).NestedPackage!.Name);
        }
        finally
        {
            Directory.Delete(repoDir, recursive: true);
        }
    }

    [Theory]
    [InlineData("Mozilla Firefox 161.0", "Mozilla Firefox", true)]
    [InlineData("Google Chrome Enterprise 150.0.7871.125", "Google Chrome", true)]
    [InlineData("Notepad++ (64-bit) 8.9.9.1", "Notepad++", true)]
    [InlineData("Omnissa Horizon Client 64bit 8.20.1", "Omnissa Horizon Client", true)]
    [InlineData("Java 8 (64-bit) 8.0.4310.10", "Java 8", true)]
    [InlineData("Java 10 (64-bit) 10.0.2.0.1", "Java 8", false)]
    [InlineData("WinRAR Lizenz", "WinRAR", false)]
    [InlineData("Uninstall Mozilla Firefox 1.4", "Mozilla Firefox", false)]
    [InlineData("Citrix Workspace App 26.10.0.31 NICHT DEN INSTALLUSER AENDERN!!!", "Citrix Workspace", false)]
    public void Package_library_matches_need_the_same_program_name(string pdqName, string catalogName, bool expected) =>
        Assert.Equal(expected, PdqImportService.SameProgram(pdqName, catalogName));

    [Theory]
    [InlineData("Greenshot 1.3.328", "Greenshot 1.2.10.6", true)]
    [InlineData("Notepad++ (64-bit) 8.9.9.1", "Notepad++ (x64)", true)]
    [InlineData("7-Zip 26.6", "7-Zip 26.06 (x64 edition)", true)]
    [InlineData("Microsoft Edge for Business 150.0", "Microsoft Edge", true)]
    [InlineData("PDQ Deploy 20.2.31.0", "PDQ Inventory", false)]
    [InlineData("Java 10 (64-bit) 10.0.2.0", "Java 8 Update 513 (64-bit)", false)]
    [InlineData("SQL Server Management Studio 22.12.1", "Greenshot", false)]
    public void Packages_are_matched_to_installed_programs_by_their_words(string package, string program, bool expected) =>
        Assert.Equal(expected, PdqSoftware.Matches(PdqSoftware.Words(package), PdqSoftware.Words(program)));

    [Fact]
    public async Task Installed_software_from_inventory_and_pdq_inventory_is_counted_per_computer()
    {
        using var db = new TestDb();
        var repoDir = Directory.CreateTempSubdirectory("inventory-pdq-").FullName;
        var pdqPath = Path.Combine(Path.GetTempPath(), $"pdqinv-{Guid.NewGuid():N}.db");
        try
        {
            await using (var context = db.CreateDbContext())
            {
                var pc = new Computer { Name = "PC-01" };
                context.Computers.Add(pc);
                await context.SaveChangesAsync();
                context.Software.Add(new ComputerSoftware { ComputerId = pc.Id, Name = "Viewer 1.2" });
                await context.SaveChangesAsync();
            }
            using (var pdq = new SqliteConnection($"Data Source={pdqPath};Pooling=False"))
            {
                pdq.Open();
                Exec(pdq, """
                    CREATE TABLE DatabaseInfo (Version TEXT); INSERT INTO DatabaseInfo VALUES ('20.2.31.0');
                    CREATE TABLE Computers (ComputerId INTEGER, Name TEXT, SuccessfulScanDate TEXT);
                    CREATE TABLE Applications (ComputerId INTEGER, Name TEXT);
                    INSERT INTO Computers VALUES (1, 'pc-01.firma.local', '2026-12-01 10:00:00'), (2, 'PC-02', NULL);
                    INSERT INTO Applications VALUES (1, 'Viewer 1.3 (x64)'), (2, 'Viewer 1.3 (x64)'), (2, 'Anderes');
                    """);
            }
            var packages = new PackageService(db, new PackageRepository(repoDir));
            var catalog = new CatalogService(db, new CatalogTests.FakeCatalog(), packages, new CollectionService(db), new AuditService(db), TimeProvider.System, "test", "index", "versions");
            var import = new PdqImportService(db, packages, catalog);
            var preview = await import.ReadAsync(new MemoryStream(Encoding.UTF8.GetBytes(Export)), "Packages.xml", Repository);

            var check = await import.CheckInstalledAsync(preview.Rows, pdqPath);
            Assert.Equal((2, 1, 2), (check.Computers, check.FromInventory, check.FromPdqInventory));
            var viewer = preview.Rows.Single(r => r.Item.Package.Name == "Viewer");
            // PC-01 kennen beide Quellen; er zählt einmal.
            Assert.Equal(2, viewer.InstalledOn);
            // Neustart, Bundle: keine Installation, also nicht prüfbar.
            Assert.All(preview.Rows.Where(r => r.Item.Package.Name != "Viewer"), r => Assert.Null(r.InstalledOn));
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            File.Delete(pdqPath);
            Directory.Delete(repoDir, recursive: true);
        }
    }

    [Fact]
    public async Task Embedded_packages_are_matched_against_the_package_library_too()
    {
        using var db = new TestDb();
        var repoDir = Directory.CreateTempSubdirectory("inventory-pdq-").FullName;
        try
        {
            var packages = new PackageService(db, new PackageRepository(repoDir));
            var source = new CatalogTests.FakeCatalog();
            source.Publish("Vendor.Viewer", "Viewer", "2.0", "/qn");
            source.Publish("Vendor.Reboot", "Neustart", "1.0", "/qn");
            var catalog = new CatalogService(db, source, packages, new CollectionService(db), new AuditService(db), TimeProvider.System, "test", "index", "versions");
            var preview = await new PdqImportService(db, packages, catalog).ReadAsync(new MemoryStream(Encoding.UTF8.GetBytes(Export)), "Packages.xml", Repository);

            // Viewer ist im Bundle eingebettet; die beiden "Neustart" sind es nicht (der Verweis ist mehrdeutig).
            Assert.Equal("Viewer", preview.Rows.Single(r => r.Item.Package.Name == "Viewer").CatalogMatch?.Name);
            Assert.All(preview.Rows.Where(r => r.Item.Package.Name == "Neustart"), r => Assert.Null(r.CatalogMatch));
        }
        finally
        {
            Directory.Delete(repoDir, recursive: true);
        }
    }

    [Fact]
    public async Task Import_can_copy_installers_into_the_package_repository()
    {
        using var db = new TestDb();
        var repoDir = Directory.CreateTempSubdirectory("inventory-pdq-").FullName;
        var pdqRepo = Directory.CreateTempSubdirectory("pdq-repo-").FullName;
        try
        {
            Directory.CreateDirectory(Path.Combine(pdqRepo, "Viewer"));
            File.WriteAllText(Path.Combine(pdqRepo, "Viewer", "viewer.msi"), "msi");
            File.WriteAllText(Path.Combine(pdqRepo, "Viewer", "settings.mst"), "mst");
            var packages = new PackageService(db, new PackageRepository(repoDir));
            var catalog = new CatalogService(db, new CatalogTests.FakeCatalog(), packages, new CollectionService(db), new AuditService(db), TimeProvider.System, "test", "index", "versions");
            var import = new PdqImportService(db, packages, catalog);

            var preview = await import.ReadAsync(new MemoryStream(Encoding.UTF8.GetBytes(Export)), "Packages.xml", pdqRepo, copyFiles: true);
            var viewer = preview.Rows.Single(r => r.Item.Package.Name == "Viewer");
            var install = viewer.Item.Package.Steps[0].Definition;
            Assert.Equal((StepType.Install, @"Viewer\viewer.msi", "TRANSFORMS=settings.mst"), (install.Type, install.File, install.Arguments));

            var result = await import.ImportAsync([viewer], new AuditActor("admin"));
            Assert.Empty(result.Errors);
            var id = (await packages.ListAsync()).Single().Id;
            Assert.Equal([@"Viewer\settings.mst", @"Viewer\viewer.msi"], packages.Repository.List(id).Select(f => f.RelativePath));
        }
        finally
        {
            Directory.Delete(repoDir, recursive: true);
            Directory.Delete(pdqRepo, recursive: true);
        }
    }

    /// <summary>Baut die Tabellen der PDQ-Datenbank (nur die gelesenen Spalten) aus dem Export nach.</summary>
    private static void BuildDatabase(string path, List<XElement> packages)
    {
        using var db = new SqliteConnection($"Data Source={path};Pooling=False");
        db.Open();
        Exec(db, """
            CREATE TABLE DatabaseInfo (Version TEXT);
            INSERT INTO DatabaseInfo VALUES ('20.2.31.0');
            CREATE TABLE SystemVariables (Name TEXT, Value TEXT);
            CREATE TABLE Credentials (UserName TEXT, Password BLOB);
            CREATE TABLE Packages (PackageId INTEGER, Name TEXT, Path TEXT, Description TEXT, Version TEXT, PackageDefinitionId INTEGER, LibraryPackageId INTEGER);
            CREATE TABLE PackageDefinitions (PackageDefinitionId INTEGER, Timeout INTEGER, UseCustomTimeout INTEGER, RunAs TEXT);
            CREATE TABLE PackageSteps (PackageStepId INTEGER, PackageDefinitionId INTEGER, Sequence INTEGER, StepType TEXT, ErrorMode TEXT, Title TEXT, IsEnabled INTEGER, RunAs TEXT, IsPostStep INTEGER);
            CREATE TABLE InstallSteps (PackageStepId INTEGER, FileName TEXT, MsiOperation TEXT, Parameters TEXT, SuccessCodes TEXT, CustomCommandLine TEXT, Files TEXT, RunAs TEXT);
            CREATE TABLE CommandSteps (PackageStepId INTEGER, Command TEXT, SuccessCodes TEXT, Files TEXT, RunAs TEXT);
            CREATE TABLE MessageSteps (PackageStepId INTEGER, Message TEXT, ShowForSeconds INTEGER, WaitForUser INTEGER);
            CREATE TABLE RebootSteps (PackageStepId INTEGER, Message TEXT, ShutdownOnly INTEGER);
            CREATE TABLE SleepSteps (PackageStepId INTEGER, Seconds INTEGER);
            CREATE TABLE NestedPackageSteps (PackageStepId INTEGER, PackageId INTEGER, Name TEXT, Path TEXT);
            CREATE TABLE PackageStepConditions (PackageStepConditionId INTEGER, PackageStepId INTEGER, Sequence INTEGER, TypeName TEXT, PackageDefinitionId INTEGER);
            CREATE TABLE PackageStepConditionOperatingSystem (PackageStepConditionId INTEGER, Architecture TEXT, Version TEXT);
            CREATE TABLE PackageStepConditionLoggedOnUser (PackageStepConditionId INTEGER, IsUserLoggedOn TEXT);
            CREATE TABLE PackageStepConditionRegistry (PackageStepConditionId INTEGER, ConditionMode TEXT, Hive TEXT, Key TEXT, MatchToWow6432 INTEGER, ValueName TEXT);
            """);
        Exec(db, "INSERT INTO SystemVariables VALUES ('Repository', @p0)", Repository);
        // Abgelegte Bibliotheksversionen gehören nicht zum Import.
        Exec(db, "INSERT INTO Packages VALUES (99, 'Alt', 'Auto Download Archive\\Alt', '', '', 99, 5)");

        long id = 0;
        void Conditions(IEnumerable<XElement> conditions, long? stepId, long? definitionId)
        {
            var sequence = 0;
            foreach (var c in conditions)
            {
                var conditionId = ++id;
                var type = c.Element("TypeName")!.Value;
                Exec(db, "INSERT INTO PackageStepConditions VALUES (@p0, @p1, @p2, @p3, @p4)", conditionId, stepId, ++sequence, type, definitionId);
                var columns = c.Elements().Where(e => e.Name != "TypeName" && e.Name != "Value" && e.Name != "TextCompare").ToList();
                Exec(db, $"INSERT INTO PackageStepCondition{type} (PackageStepConditionId, {string.Join(", ", columns.Select(e => e.Name.LocalName))}) VALUES (@p0, {string.Join(", ", columns.Select((_, i) => $"@p{i + 1}"))})",
                    [conditionId, .. columns.Select(Value)]);
            }
        }

        var packageId = 0;
        foreach (var package in packages)
        {
            var definitionId = ++id;
            var definition = package.Element("PackageDefinition")!;
            Exec(db, "INSERT INTO Packages VALUES (@p0, @p1, @p2, @p3, @p4, @p5, @p6)", ++packageId, package.Element("Name")!.Value, package.Element("Path")!.Value,
                package.Element("Description")!.Value, null, definitionId, Value(package.Element("LibraryPackageId")!));
            Exec(db, "INSERT INTO PackageDefinitions VALUES (@p0, 60, 0, NULL)", definitionId);
            Conditions(definition.Element("Conditions")!.Elements(), null, definitionId);

            var sequence = 0;
            foreach (var step in definition.Element("Steps")!.Elements())
            {
                var stepId = ++id;
                var type = step.Element("TypeName")!.Value;
                Exec(db, "INSERT INTO PackageSteps VALUES (@p0, @p1, @p2, @p3, @p4, @p5, @p6, @p7, @p8)", stepId, definitionId, ++sequence, type,
                    step.Element("ErrorMode")!.Value, step.Element("Title")!.Value, Value(step.Element("IsEnabled")!), Value(step.Element("RunAs")), Value(step.Element("IsPostStep")!));
                Conditions(step.Element("Conditions")!.Elements(), stepId, null);
                var columns = step.Elements()
                    .Where(e => e.Name.LocalName is not ("Conditions" or "ErrorMode" or "Title" or "TypeName" or "IsEnabled" or "IsPostStep" or "TargetPackageName"))
                    .Select(e => (Name: e.Name.LocalName switch { "TargetPackageId" => "PackageId", "TargetPackagePath" => "Path", var n => n }, Value: Value(e)))
                    .ToList();
                Exec(db, $"INSERT INTO {type}Steps (PackageStepId, {string.Join(", ", columns.Select(c => c.Name))}) VALUES (@p0, {string.Join(", ", columns.Select((_, i) => $"@p{i + 1}"))})",
                    [stepId, .. columns.Select(c => c.Value)]);
            }
        }
    }

    /// <summary>Wert wie in der Datenbank: Wahrheitswerte als 0/1, "null" als NULL.</summary>
    private static object? Value(XElement? e)
    {
        if (e is null)
            return null;
        var value = e.Attribute("value")?.Value ?? e.Value;
        return value switch { "null" => null, "true" => 1, "false" => 0, _ => value };
    }

    private static void Exec(SqliteConnection db, string sql, params object?[] values)
    {
        using var command = db.CreateCommand();
        command.CommandText = sql;
        for (var i = 0; i < values.Length; i++)
            command.Parameters.AddWithValue($"@p{i}", values[i] ?? DBNull.Value);
        command.ExecuteNonQuery();
    }

    [Fact]
    public void Backup_folder_is_a_local_path_on_the_pdq_server_with_the_standard_folder_as_fallback()
    {
        const string standard = @"\\pdq\C$\ProgramData\Admin Arsenal\PDQ Inventory\Backups";
        Assert.Equal([standard], Inventory.Server.Services.PdqServerSource.BackupFolders("pdq", Inventory.Server.Services.PdqProduct.Inventory, " "));
        Assert.Equal([@"\\pdq\D$\PDQ\Backups", standard], Inventory.Server.Services.PdqServerSource.BackupFolders("pdq", Inventory.Server.Services.PdqProduct.Inventory, @"D:\PDQ\Backups\"));
        Assert.Equal([standard], Inventory.Server.Services.PdqServerSource.BackupFolders("pdq", Inventory.Server.Services.PdqProduct.Inventory, @"c:\programdata\admin arsenal\pdq inventory\backups"));
        foreach (var bad in new[] { @"\\other\share", "D:Backups", @"D:\..\x", "D:/x", @"D:\a:b", @"\D:\x" })
            Assert.Null(Inventory.Server.Services.PdqServerSource.BackupFolders("pdq", Inventory.Server.Services.PdqProduct.Deploy, bad));
    }
}
