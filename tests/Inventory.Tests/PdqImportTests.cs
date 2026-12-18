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

        // Der Installer läuft direkt von der Freigabe; Zusatzdateien liegen im Ordner des Schritts, wo er startet.
        Assert.Equal(StepType.PowerShell, steps[0].Type);
        Assert.Contains($"Copy-Item -LiteralPath '{Repository}\\Viewer\\settings.mst' -Destination $dir", steps[0].Script);
        Assert.Contains($"'msiexec.exe /i \"{Repository}\\Viewer\\viewer.msi\" /qn /norestart TRANSFORMS=settings.mst'", steps[0].Script);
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

        Assert.Equal("$ErrorActionPreference = 'Stop'\r\nmsg.exe * /TIME:60 'Fertig, bitte neu starten'\r\nexit $LASTEXITCODE", steps[2].Script);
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
            // Bundle installiert selbst nichts (nur eingebettete Pakete): vorgeschlagen, aber nicht vorgewählt.
            Assert.False(rows[@"Packages\Bundle"].UseCatalog);
            rows[@"Packages\Bundle"].UseCatalog = true;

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
    [InlineData("Notepad++ (64-bit) 8.9.9.1", "Notepad", false)]
    [InlineData("Firefox (Uninstall)", "Firefox", false)]
    public void Package_library_matches_need_the_same_program_name(string pdqName, string catalogName, bool expected) =>
        Assert.Equal(expected, PdqImportService.SameProgram(pdqName, catalogName));

    [Theory]
    [InlineData("Uninstall Firefox", true)]
    [InlineData("Firefox (Uninstall)", true)]
    [InlineData("Java 8 - entfernen", true)]
    [InlineData("Remote Desktop Manager", false)]
    [InlineData("Firefox Uninstaller Cleanup", false)]
    public void Removal_packages_are_recognised_by_the_word_anywhere(string name, bool expected) =>
        Assert.Equal(expected, PdqSoftware.IsRemover(name));

    [Theory]
    [InlineData("Greenshot 1.3.328", "Greenshot 1.2.10.6", true)]
    [InlineData("Notepad++ (64-bit) 8.9.9.1", "Notepad++ (x64)", true)]
    [InlineData("7-Zip 26.6", "7-Zip 26.06 (x64 edition)", true)]
    [InlineData("Microsoft Edge for Business 150.0", "Microsoft Edge", true)]
    [InlineData("PDQ Deploy 20.2.31.0", "PDQ Inventory", false)]
    [InlineData("Java 10 (64-bit) 10.0.2.0", "Java 8 Update 513 (64-bit)", false)]
    [InlineData("SQL Server Management Studio 22.12.1", "Greenshot", false)]
    [InlineData("Java 8 64-bit", "Java 8 Update 513 (64-bit)", true)]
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
            var viewer = preview.Rows.Single(r => r.Item.Package.Name == "Viewer");
            Assert.Equal("Viewer", viewer.CatalogMatch?.Name);
            // Nur vorgeschlagen: das Bibliothekspaket ersetzte alle PDQ-Schritte, und der Name ohne Version kann täuschen.
            Assert.False(viewer.UseCatalog);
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

            // Direkt übersetzt: ReadAsync lehnt einen Laufwerkspfad (unter Windows der Temp-Ordner) als Repository ab, siehe A_local_repository_path_is_refused_for_xml_exports_too.
            var item = PdqImporter.Map(PdqImporter.ReadXml(new MemoryStream(Encoding.UTF8.GetBytes(Export)), L), pdqRepo, L, copyToPackage: true).Single(i => i.Package.Name == "Viewer");
            var viewer = new PdqImportRow { Item = item, Name = item.Package.Name };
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

    /// <summary>Wie die Spalte (NOCASE) unterscheidet der Namensvergleich nur A–Z nicht nach Groß/klein: "überwachung" ist frei.</summary>
    [Fact]
    public async Task Names_differing_beyond_ascii_case_do_not_conflict()
    {
        using var db = new TestDb();
        var repoDir = Directory.CreateTempSubdirectory("inventory-pdq-").FullName;
        try
        {
            var packages = new PackageService(db, new PackageRepository(repoDir));
            var catalog = new CatalogService(db, new CatalogTests.FakeCatalog(), packages, new CollectionService(db), new AuditService(db), TimeProvider.System, "test", "index", "versions");
            await packages.SaveAsync(null, "Überwachung", null, null);
            var xml = ThreeViewers().Replace("<Name>Viewer (2)</Name>", "<Name>überwachung</Name>").Replace("<Name>Viewer</Name>", "<Name>ÜBERWACHUNG</Name>");
            var preview = await new PdqImportService(db, packages, catalog).ReadAsync(new MemoryStream(Encoding.UTF8.GetBytes(xml)), "p.xml", null);
            Assert.Equal(["ÜBERWACHUNG (2)", "überwachung", "ÜBERWACHUNG (3)"], preview.Rows.Select(r => r.Name));
            Assert.False(preview.Rows[1].HasConflict);
        }
        finally
        {
            Directory.Delete(repoDir, recursive: true);
        }
    }

    private static string ThreeViewers() => """
        <AdminArsenal.Export Code="PDQDeploy" Version="20.2.31.0"><Folder><Name>Packages</Name><Children type="list">
        """ + string.Concat(new[] { (@"A\Viewer", "Viewer"), (@"B\Viewer (2)", "Viewer (2)"), (@"C\Viewer", "Viewer") }.Select(p => $"""
          <Package><Name>{p.Item2}</Name><Path>Packages\{p.Item1}</Path><PackageDefinition name="Definition"><Conditions type="list" /><Steps type="list">
            <CommandStep><Command>echo</Command><Conditions type="list" /><ErrorMode>StopDeploymentFail</ErrorMode><Title>c</Title><TypeName>Command</TypeName><IsEnabled value="true" /></CommandStep>
          </Steps></PackageDefinition></Package>
        """)) + "</Children></Folder></AdminArsenal.Export>";

    /// <summary>
    /// Ersatznamen früherer Zeilen gelten als vergeben; zwei Zeilen ersetzen nie dasselbe Paket; ein inzwischen
    /// gelöschtes Paket wird als Fehler gemeldet, statt den Import abzubrechen.
    /// </summary>
    [Fact]
    public async Task Import_keeps_names_unique_and_reports_instead_of_aborting()
    {
        using var db = new TestDb();
        var repoDir = Directory.CreateTempSubdirectory("inventory-pdq-").FullName;
        try
        {
            var packages = new PackageService(db, new PackageRepository(repoDir));
            var catalog = new CatalogService(db, new CatalogTests.FakeCatalog(), packages, new CollectionService(db), new AuditService(db), TimeProvider.System, "test", "index", "versions");
            var import = new PdqImportService(db, packages, catalog);
            var existing = await packages.SaveAsync(null, "Viewer", null, null);

            var preview = await import.ReadAsync(new MemoryStream(Encoding.UTF8.GetBytes(ThreeViewers())), "p.xml", null);
            Assert.Equal(["Viewer (2)", "Viewer (2) (2)", "Viewer (3)"], preview.Rows.Select(r => r.Name));
            Assert.All(preview.Rows, r => Assert.True(r.HasConflict));
            preview.Rows[0].Action = preview.Rows[2].Action = PdqConflict.Replace;

            var result = await import.ImportAsync(preview.Rows, new AuditActor("admin"));
            Assert.Equal((1, 1), (result.Created, result.Replaced));
            Assert.Contains(result.Errors, e => e.Contains("already replaces this package"));

            preview = await import.ReadAsync(new MemoryStream(Encoding.UTF8.GetBytes(ThreeViewers())), "p.xml", null);
            var stale = preview.Rows[0];
            Assert.Equal(existing.Id, stale.Existing?.Id);
            stale.Action = PdqConflict.Replace;
            await packages.DeleteAsync(existing.Id);
            result = await import.ImportAsync([stale], new AuditActor("admin"));
            Assert.Single(result.Errors);

            // Nach der Vorschau umbenannt: das Paket passt nicht mehr zu dem, was der Benutzer gesehen hat, und bleibt.
            var other = await packages.SaveAsync(null, "Viewer", null, null);
            preview = await import.ReadAsync(new MemoryStream(Encoding.UTF8.GetBytes(ThreeViewers())), "p.xml", null);
            stale = preview.Rows[0];
            Assert.Equal(other.Id, stale.Existing?.Id);
            stale.Action = PdqConflict.Replace;
            await packages.SaveAsync(other.Id, "Viewer alt", null, null);
            result = await import.ImportAsync([stale], new AuditActor("admin"));
            Assert.Contains(result.Errors, e => e.Contains("changed after the preview"));
            Assert.Equal(0, result.Replaced);
            Assert.Empty((await packages.GetAsync(other.Id))!.Steps);
        }
        finally
        {
            Directory.Delete(repoDir, recursive: true);
        }
    }

    private static PdqImportItem One(string steps, string conditions = "") =>
        Assert.Single(PdqImporter.Map(PdqImporter.ReadXml(new MemoryStream(Encoding.UTF8.GetBytes($"""
            <AdminArsenal.Export Code="PDQDeploy" Version="20.2.31.0"><Folder><Name>Packages</Name><Children type="list">
              <Package><Name>P</Name><Path>Packages\P</Path><PackageDefinition name="Definition"><Conditions type="list">{conditions}</Conditions>
                <Steps type="list">{steps}</Steps></PackageDefinition></Package></Children></Folder></AdminArsenal.Export>
            """)), L), Repository, L, copyToPackage: true));

    private static string Install(string file, bool includeDirectory = false) =>
        $"""<InstallStep><FileName>{file}</FileName><MsiOperation>Install</MsiOperation><IncludeDirectory value="{(includeDirectory ? "true" : "false")}" /><Conditions type="list" /><ErrorMode>StopDeploymentFail</ErrorMode><Title>I</Title><TypeName>Install</TypeName><IsEnabled value="true" /></InstallStep>""";

    /// <summary>Der Ordner wird an "\" erkannt, auch wenn der Server unter Linux läuft.</summary>
    [Fact]
    public void Include_entire_directory_copies_the_installer_folder()
    {
        var item = One(Install(@"$(Repository)\Tools\Viewer\setup.exe", includeDirectory: true));
        Assert.Equal(new PdqFile(Repository + @"\Tools\Viewer", @"Tools\Viewer", true), Assert.Single(item.Files));
        Assert.Equal(@"Tools\Viewer\setup.exe", item.Package.Steps[0].Definition.File);
        Assert.True(item.Package.Steps[0].Definition.StartInFileFolder);
    }

    /// <summary>Was nicht mitkommt, bleibt auf der Freigabe; sonst fehlte z. B. TRANSFORMS=x.mst auf dem Ziel.</summary>
    [Fact]
    public void An_additional_file_outside_the_repository_keeps_the_installer_on_the_share()
    {
        var item = One(Install(@"$(Repository)\Viewer\viewer.msi").Replace("<MsiOperation>", @"<Files>\\other\share\x.mst</Files><MsiOperation>"));
        Assert.Empty(item.Files);
        Assert.Contains(@"Copy-Item -LiteralPath '\\other\share\x.mst'", item.Package.Steps[0].Definition.Script);
        Assert.Contains(item.Warnings, w => w.Contains("outside the repository; the step runs from the share"));
    }

    /// <summary>Ein Skript von der Freigabe fände seine Zusatzdateien nicht neben sich (%~dp0): es läuft als Kopie im Schrittordner.</summary>
    [Fact]
    public void A_script_installer_on_the_share_runs_beside_its_additional_files()
    {
        var script = One(Install(@"\\other\share\setup.cmd").Replace("<MsiOperation>", @"<Files>\\other\share\x.ini</Files><MsiOperation>")).Package.Steps[0].Definition.Script;
        Assert.Contains(@"Copy-Item -LiteralPath '\\other\share\setup.cmd'", script);
        Assert.Contains(@"Copy-Item -LiteralPath '\\other\share\x.ini'", script);
        Assert.Contains("'call \"setup.cmd\"'", script);
    }

    [Fact]
    public void Include_entire_directory_on_the_share_starts_in_the_installer_folder()
    {
        var script = One(Install(@"$(Repository)\Tools\run.vbs", includeDirectory: true)).Package.Steps[0].Definition.Script;
        Assert.StartsWith($"pushd \"{Repository}\\Tools\" && ", script);
    }

    [Fact]
    public void Hkcu_registry_conditions_are_dropped_with_a_warning()
    {
        var item = One(Install(@"$(Repository)\Viewer\viewer.msi"),
            "<PackageStepCondition><TypeName>Registry</TypeName><ConditionMode>Exists</ConditionMode><Hive>HKEY_CURRENT_USER</Hive><Key>Software\\X</Key></PackageStepCondition>");
        Assert.Null(item.Package.Steps[0].Definition.Conditions);
        Assert.Contains(item.Warnings, w => w.Contains("HKEY_CURRENT_USER"));
    }

    private static JobStep Step(string xml) => One(xml).Package.Steps[0].Definition;

    [Fact]
    public void Share_backed_installers_keep_reboot_codes_and_the_install_timeout()
    {
        var step = Step(Install(@"$(Repository)\Tools\run.vbs"));
        Assert.Equal([0, 3010, 1641], step.SuccessCodes);
        Assert.Equal(3600, step.TimeoutSeconds);
    }

    [Fact]
    public void Reg_files_keep_their_parameters() =>
        Assert.EndsWith("/reg:32", Step(Install(@"$(Repository)\x.reg").Replace("<MsiOperation>", "<Parameters>/reg:32</Parameters><MsiOperation>")).Script);

    [Fact]
    public void Typographic_quotes_are_escaped_and_msg_returns_its_exit_code()
    {
        var script = Step("<MessageStep><Message>Don’t restart</Message><Title>M</Title><TypeName>Message</TypeName><IsEnabled value=\"true\" /></MessageStep>").Script;
        Assert.Contains("'Don’’t restart'", script);
        Assert.EndsWith("exit $LASTEXITCODE", script);
    }

    /// <summary>
    /// Mit Zusatzdateien liegt das Skript als eigene Datei neben ihnen, in einem Ordner im TEMP des ausführenden Kontos:
    /// param(...) bleibt am Anfang, $PSScriptRoot findet die Dateien, und ein angemeldeter Benutzer darf dort schreiben.
    /// </summary>
    [Fact]
    public void Scripts_with_files_run_as_their_own_file_beside_them()
    {
        var script = Step($"""<PowerShellStep><Script>param($a)\nWrite-Output $a</Script><Files>{Repository}\x.txt</Files><Title>S</Title><TypeName>PowerShell</TypeName><IsEnabled value="true" /></PowerShellStep>""").Script;
        Assert.StartsWith("$dir = Join-Path $env:TEMP", script);
        Assert.Contains($"Copy-Item -LiteralPath '{Repository}\\x.txt' -Destination $dir", script);
        Assert.Contains("'param($a)", script);
        Assert.Contains("-File $script; exit $LASTEXITCODE", script);
    }

    [Fact]
    public void A_drive_root_keeps_its_separator() =>
        Assert.Equal(@"C:\", Step("""<FileCopyStep><Source>C:\</Source><Target>D:\Copy</Target><Mode>Folder</Mode><CopyAllFiles value="true" /><IncludeSubFolders value="true" /><Title>F</Title><TypeName>FileCopy</TypeName><IsEnabled value="true" /></FileCopyStep>""").SourcePath);

    [Fact]
    public void Sources_outside_the_repository_warn_when_copying() =>
        Assert.Contains(One(Install(@"\\other\share\setup.vbs")).Warnings, w => w.Contains("outside the repository and stays on the share"));

    [Fact]
    public void Deep_folders_are_shortened() =>
        Assert.Equal(Package.MaxFolderLevels, Assert.Single(Packages($"<Package><Name>P</Name><Path>Packages\\{string.Join('\\', Enumerable.Range(1, 40))}\\P</Path></Package>")).Folder.Split('\\').Length);

    /// <summary>Berechnete Spalten wertet SQLite beim Lesen aus; eine präparierte Datei könnte damit riesige Werte erzeugen.</summary>
    [Fact]
    public void Database_reader_rejects_generated_columns()
    {
        var path = Path.Combine(Path.GetTempPath(), $"pdq-{Guid.NewGuid():N}.db");
        try
        {
            BuildDatabase(path, XDocument.Parse(Export).Descendants("Package").ToList());
            using (var db = new SqliteConnection($"Data Source={path};Pooling=False"))
            {
                db.Open();
                Exec(db, "ALTER TABLE PackageDefinitions ADD COLUMN Big TEXT GENERATED ALWAYS AS (zeroblob(1000)) VIRTUAL");
            }
            Assert.Throws<InvalidDataException>(() => PdqDatabaseReader.Read(path, L));
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static List<PdqImportItem> Packages(string packages) =>
        PdqImporter.Map(PdqImporter.ReadXml(new MemoryStream(Encoding.UTF8.GetBytes(
            $"""<AdminArsenal.Export Code="PDQDeploy" Version="20.2.31.0"><Folder><Children type="list">{packages}</Children></Folder></AdminArsenal.Export>""")), L), Repository, L);

    [Fact]
    public void Empty_folder_levels_are_dropped() =>
        Assert.Equal("A", Assert.Single(Packages(@"<Package><Name>P</Name><Path>Packages\\A\P</Path></Package>")).Folder);

    [Fact]
    public void Duplicate_package_ids_are_rejected() =>
        Assert.Throws<InvalidDataException>(() => Packages("<Package><PackageId>1</PackageId><Name>A</Name></Package><Package><PackageId>1</PackageId><Name>B</Name></Package>"));

    /// <summary>Mit Paket-IDs gilt nur die ID: ein anderes Paket, das inzwischen unter dem Pfad liegt, wird nicht eingebettet.</summary>
    [Fact]
    public void With_package_ids_a_missing_target_is_not_matched_by_path()
    {
        var items = Packages("""
            <Package><PackageId>2</PackageId><Name>Neu</Name><Path>Packages\Ziel</Path></Package>
            <Package><PackageId>3</PackageId><Name>Bundle</Name><Path>Packages\Bundle</Path><PackageDefinition><Steps type="list">
              <NestedPackageStep><TargetPackageId value="1" /><TargetPackagePath>Packages\Ziel</TargetPackagePath><Title>Ziel</Title><TypeName>NestedPackage</TypeName><IsEnabled value="true" /></NestedPackageStep>
            </Steps></PackageDefinition></Package>
            """);
        var bundle = items.Single(i => i.Package.Name == "Bundle");
        Assert.Null(Assert.Single(bundle.Nested).Target);
        Assert.Contains(bundle.Warnings, w => w.Contains("is missing"));
    }

    /// <summary>Eine Sicht unter einem Tabellennamen könnte endlos Zeilen liefern; gelesen werden nur echte Tabellen.</summary>
    [Fact]
    public void Database_reader_rejects_views()
    {
        var path = Path.Combine(Path.GetTempPath(), $"pdq-{Guid.NewGuid():N}.db");
        try
        {
            BuildDatabase(path, XDocument.Parse(Export).Descendants("Package").ToList());
            using (var db = new SqliteConnection($"Data Source={path};Pooling=False"))
            {
                db.Open();
                Exec(db, "DROP TABLE PackageDefinitions; CREATE VIEW PackageDefinitions AS WITH RECURSIVE n(x) AS (SELECT 1 UNION ALL SELECT x + 1 FROM n) SELECT x AS PackageDefinitionId FROM n");
            }
            Assert.Throws<InvalidDataException>(() => PdqDatabaseReader.Read(path, L));
        }
        finally
        {
            File.Delete(path);
        }
    }

    /// <summary>Wie bei PDQ liegen Zusatzdateien neben dem Installer, wo der Runner ihn startet.</summary>
    [Fact]
    public void Additional_files_are_placed_beside_the_installer()
    {
        var install = Install(@"$(Repository)\Viewer\viewer.msi").Replace("<MsiOperation>", @"<Files>$(Repository)\Common\settings.mst</Files><MsiOperation>");
        Assert.Equal([@"Viewer\viewer.msi", @"Viewer\settings.mst"], One(install).Files.Select(f => f.RelativePath));
    }

    [Fact]
    public void Include_entire_directory_at_the_repository_top_copies_only_the_installer_and_warns()
    {
        var item = One(Install(@"$(Repository)\setup.exe", includeDirectory: true));
        Assert.Equal(new PdqFile(Repository + @"\setup.exe", "setup.exe", false), Assert.Single(item.Files));
        Assert.Contains(item.Warnings, w => w.Contains("top folder of the repository"));
    }

    [Theory]
    [InlineData(@"$(Repository)\..\pwned.msi")]
    [InlineData(@"$(Repository)\Viewer\..\..\pwned.msi")]
    [InlineData(@"$(Repository)\C:\pwned.msi")]
    public void Paths_leaving_the_repository_are_not_copied(string file)
    {
        var item = One(Install(file));
        Assert.Empty(item.Files);
        Assert.Equal(StepType.Command, item.Package.Steps[0].Definition.Type);
    }

    [Theory]
    [InlineData("Windows7, Server2019", "6.1", "10.0.20348")]
    [InlineData("Windows10", "10.0", "10.0.22000")]
    [InlineData("Windows10, Server2016", "10.0", "10.0.22000")]
    [InlineData("Server2019, Windows11", "10.0.17763", null)]
    public void Os_range_covers_every_selected_system(string versions, string min, string? below)
    {
        var item = One(Install(@"$(Repository)\a.msi"), $"<PackageStepCondition><Architecture>Both</Architecture><Version>{versions}</Version><TypeName>OperatingSystem</TypeName></PackageStepCondition>");
        var conditions = item.Package.Steps[0].Definition.Conditions!;
        Assert.Equal((min, below), (conditions.MinOsVersion, conditions.BelowOsVersion));
    }

    /// <summary>Ein System, das PDQ neuer kennt: allein entfällt die Bedingung mit Hinweis, neben bekannten fehlt es im Bereich mit Hinweis.</summary>
    [Theory]
    [InlineData("Windows12", null, null, "the condition is dropped")]
    [InlineData("Windows10, Windows12", "10.0", "10.0.22000", "not part of the version range")]
    public void Unknown_operating_systems_are_reported(string versions, string? min, string? below, string warning)
    {
        var item = One(Install(@"$(Repository)\a.msi"), $"<PackageStepCondition><Architecture>Both</Architecture><Version>{versions}</Version><TypeName>OperatingSystem</TypeName></PackageStepCondition>");
        var conditions = item.Package.Steps[0].Definition.Conditions;
        Assert.Equal((min, below), (conditions?.MinOsVersion, conditions?.BelowOsVersion));
        Assert.Contains(item.Warnings, w => w.Contains(warning));
    }

    /// <summary>Der Upload aus dem Browser lässt sich nicht zurückspulen; gelesen wird dann die Kopie von vorn.</summary>
    [Fact]
    public void A_non_seekable_xml_stream_is_read()
    {
        using var stream = new NonSeekable(Encoding.UTF8.GetBytes(Export));
        Assert.NotEmpty(PdqImporter.ReadXml(stream, L));
    }

    private sealed class NonSeekable(byte[] data) : MemoryStream(data)
    {
        public override bool CanSeek => false;
    }

    /// <summary>Nur ein Rechnername: "." und ".." meinten den Geräte-Namensraum des Inventory-Servers selbst.</summary>
    [Theory]
    [InlineData("pdq", true)]
    [InlineData("pdq.firma.local", true)]
    [InlineData(".", false)]
    [InlineData("..", false)]
    [InlineData("", false)]
    [InlineData(@"pdq\C$", false)]
    public void Only_a_computer_name_is_accepted_as_pdq_server(string host, bool valid) =>
        Assert.Equal(valid, Inventory.Server.Services.PdqServerSource.IsHostName(host));

    [Fact]
    public void Unset_run_as_warns_once_that_pdq_used_the_deploy_user()
    {
        var item = One(Install(@"$(Repository)\a.msi") + Install(@"$(Repository)\b.msi"));
        Assert.Single(item.Warnings, w => w.StartsWith("Ran as the deploy user in PDQ"));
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

    /// <summary>Zwei Registry-Bedingungen müssten beide gelten; behalten wird eine, mit Warnung statt stillem Verlust.</summary>
    [Fact]
    public void Repeated_conditions_of_one_kind_keep_the_first_and_warn()
    {
        var item = One(Install(@"$(Repository)\a.msi"),
            @"<PackageStepCondition><TypeName>Registry</TypeName><ConditionMode>Exists</ConditionMode><Hive>HKEY_LOCAL_MACHINE</Hive><Key>SOFTWARE\A</Key></PackageStepCondition>"
            + @"<PackageStepCondition><TypeName>Registry</TypeName><ConditionMode>Exists</ConditionMode><Hive>HKEY_LOCAL_MACHINE</Hive><Key>SOFTWARE\B</Key></PackageStepCondition>");
        Assert.Equal(@"HKLM\SOFTWARE\A", item.Package.Steps[0].Definition.Conditions!.RegistryKeyExists);
        Assert.Contains(item.Warnings, w => w.Contains("condition RegistryKeyExists appears more than once"));
    }

    /// <summary>Eine große Paketbedingung steckt in jedem Schritt: die gespeicherten Schritte zählen zum Budget, nicht nur der Export.</summary>
    [Fact]
    public void Registry_value_comparisons_require_the_key_and_unknown_modes_are_dropped()
    {
        StepConditions? Of(string mode, string valueName) => One(Install(@"$(Repository)\a.msi"),
            $@"<PackageStepCondition><TypeName>Registry</TypeName><ConditionMode>{mode}</ConditionMode><Hive>HKEY_LOCAL_MACHINE</Hive><Key>SOFTWARE\A</Key><ValueName>{valueName}</ValueName></PackageStepCondition>")
            .Package.Steps[0].Definition.Conditions;
        var equals = Of("Equals", "Version")!;
        Assert.Equal(@"HKLM\SOFTWARE\A", equals.RegistryKeyExists);
        Assert.Null(equals.RegistryKeyMissing);
        Assert.Equal(@"HKLM\SOFTWARE\A", Of("DoesNotExist", "")!.RegistryKeyMissing);
        Assert.Null(Of("Whatever", ""));
    }

    [Fact]
    public void A_large_package_condition_repeated_in_many_steps_is_refused()
    {
        var condition = $"<PackageStepCondition><TypeName>File</TypeName><FileConditionMode>Exists</FileConditionMode><Directory>C:\\{new string('d', 1 << 20)}</Directory><Filename>a.txt</Filename></PackageStepCondition>";
        var steps = string.Concat(Enumerable.Range(0, 80).Select(i => $"""<CommandStep><Command>echo {i}</Command><Title>c{i}</Title><TypeName>Command</TypeName><IsEnabled value="true" /></CommandStep>"""));
        var refused = Assert.Throws<InvalidDataException>(() => One(steps, condition));
        Assert.Contains("too large", refused.Message);
    }

    [Fact]
    public void A_one_line_for_loop_runs_as_a_batch_file()
    {
        var step = Step("""<CommandStep><Command>for %%F in (*.log) do del "%%F"</Command><Title>c</Title><TypeName>Command</TypeName><IsEnabled value="true" /></CommandStep>""");
        Assert.Equal(StepType.PowerShell, step.Type);
        Assert.Contains("'for %%F in (*.log) do del \"%%F\"'", step.Script);
        Assert.Contains("cmd.exe /d /c", step.Script);
    }

    [Fact]
    public void Parameters_pointing_to_copied_files_follow_them_into_the_package()
    {
        var item = One(Install(@"$(Repository)\Viewer\viewer.msi")
            .Replace("<MsiOperation>", @"<Files>$(Repository)\Common\settings.mst</Files><Parameters>TRANSFORMS=""$(Repository)\Common\settings.mst""</Parameters><MsiOperation>"));
        Assert.Equal(StepType.Install, item.Package.Steps[0].Definition.Type);
        Assert.Equal("TRANSFORMS=\"settings.mst\"", item.Package.Steps[0].Definition.Arguments);
    }

    [Fact]
    public void Parameters_pointing_to_other_share_files_keep_the_installer_on_the_share()
    {
        var item = One(Install(@"$(Repository)\Viewer\viewer.msi").Replace("<MsiOperation>", @"<Parameters>CONFIG=$(Repository)\Other\x.cfg</Parameters><MsiOperation>"));
        Assert.Empty(item.Files);
        Assert.Equal(StepType.Command, item.Package.Steps[0].Definition.Type);
        Assert.Contains(item.Warnings, w => w.Contains("parameters refer to other files on the share"));
    }

    /// <summary>PDQ kopiert den Installer in den Arbeitsordner; ein eigener Befehl verlässt sich darauf.</summary>
    [Fact]
    public void A_custom_install_command_finds_the_installer_in_its_folder()
    {
        var script = Step(Install(@"$(Repository)\App\app.msi").Replace("<MsiOperation>", "<CustomCommandLine>msiexec /i app.msi /qn</CustomCommandLine><MsiOperation>")).Script;
        Assert.Contains($"Copy-Item -LiteralPath '{Repository}\\App\\app.msi' -Destination $dir", script);
        Assert.Contains("'msiexec /i app.msi /qn'", script);
    }

    [Theory]
    [InlineData("pc01.firma.local", "PC01")]
    [InlineData("PC01", "PC01")]
    [InlineData("10.1.1.1", "10.1.1.1")]
    [InlineData(" 10.1.1.2 ", "10.1.1.2")]
    public void Computer_keys_drop_the_domain_but_keep_ip_addresses(string name, string key) =>
        Assert.Equal(key, PdqSoftware.ComputerKey(name));

    [Fact]
    public void Unique_names_continue_after_the_last_number_given()
    {
        var taken = new HashSet<string>(["A", "A (2)"], StringComparer.OrdinalIgnoreCase);
        var next = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        Assert.Equal("A (3)", PdqImportService.UniqueName("A", taken, next));
        taken.Add("A (3)");
        Assert.Equal("A (4)", PdqImportService.UniqueName("A", taken, next));
        Assert.Equal("B", PdqImportService.UniqueName("B", taken, next));
    }

    /// <summary>Viele Pakete auf derselben Definition kopieren deren Schritte; die Ausgabe endet am Budget, nicht am Speicher.</summary>
    [Fact]
    public void Database_packages_sharing_a_large_definition_are_limited()
    {
        var path = Path.Combine(Path.GetTempPath(), $"pdq-{Guid.NewGuid():N}.db");
        try
        {
            using (var db = new SqliteConnection($"Data Source={path};Pooling=False"))
            {
                db.Open();
                Exec(db, """
                    CREATE TABLE DatabaseInfo (Version TEXT);
                    CREATE TABLE SystemVariables (Name TEXT, Value TEXT);
                    CREATE TABLE PackageDefinitions (PackageDefinitionId INTEGER);
                    INSERT INTO PackageDefinitions VALUES (1);
                    CREATE TABLE PackageSteps (PackageStepId INTEGER, PackageDefinitionId INTEGER, Sequence INTEGER, StepType TEXT);
                    INSERT INTO PackageSteps VALUES (1, 1, 0, 'Command');
                    CREATE TABLE CommandSteps (PackageStepId INTEGER, Command TEXT);
                    CREATE TABLE PackageStepConditions (PackageStepConditionId INTEGER, PackageStepId TEXT, PackageDefinitionId INTEGER, Sequence INTEGER, TypeName TEXT);
                    CREATE TABLE Packages (PackageId INTEGER, PackageDefinitionId INTEGER, Name TEXT, Path TEXT);
                    """);
                Exec(db, "INSERT INTO CommandSteps VALUES (1, @p0)", new string('x', 1 << 20));
                Exec(db, "WITH RECURSIVE n(x) AS (SELECT 1 UNION ALL SELECT x + 1 FROM n WHERE x < 100) INSERT INTO Packages SELECT x, 1, 'P' || x, 'Packages\\P' || x FROM n");
            }
            Assert.Throws<InvalidDataException>(() => PdqDatabaseReader.Read(path, L));
        }
        finally
        {
            File.Delete(path);
        }
    }

    /// <summary>Nur ganze Pfade: settings.mst.backup ist nicht die mitkopierte settings.mst und bleibt auf der Freigabe.</summary>
    [Fact]
    public void Parameters_are_remapped_only_for_whole_paths()
    {
        var item = One(Install(@"$(Repository)\Viewer\viewer.msi")
            .Replace("<MsiOperation>", @"<Files>$(Repository)\Common\settings.mst</Files><Parameters>TRANSFORMS=""$(Repository)\Common\settings.mst.backup""</Parameters><MsiOperation>"));
        Assert.Empty(item.Files);
        Assert.Contains(item.Warnings, w => w.Contains("parameters refer to other files on the share"));
    }

    /// <summary>Ein Installer namens pdq.cmd wird nicht vom Wrapper überschrieben, der ihn aufruft.</summary>
    [Fact]
    public void A_staged_file_named_like_the_wrapper_is_not_overwritten()
    {
        var script = One(Install(@"\\other\share\pdq.cmd").Replace("<MsiOperation>", @"<Files>\\other\share\x.ini</Files><MsiOperation>")).Package.Steps[0].Definition.Script;
        Assert.Contains("'call \"pdq.cmd\"'", script);
        Assert.DoesNotContain("Join-Path $dir 'pdq.cmd'", script);
    }

    /// <summary>%~dp0 zeigt auf den Ordner des Schritts, in dem auch die Zusatzdateien liegen.</summary>
    [Fact]
    public void Batch_files_and_additional_files_share_a_folder()
    {
        var script = Step($"""<CommandStep><Command>call "%~dp0helper.cmd"</Command><Files>{Repository}\helper.cmd</Files><Title>c</Title><TypeName>Command</TypeName><IsEnabled value="true" /></CommandStep>""").Script;
        Assert.Contains($"Copy-Item -LiteralPath '{Repository}\\helper.cmd' -Destination $dir", script);
        Assert.Contains("$script = Join-Path $dir ('pdq-' + [guid]::NewGuid().ToString('N') + '.cmd')", script);
        Assert.Contains("Push-Location -LiteralPath $dir", script);
    }

    [Fact]
    public void Packages_inside_packages_are_rejected()
    {
        var xml = """<AdminArsenal.Export Code="PDQDeploy"><Package><Name><Package><Name>x</Name></Package></Name></Package></AdminArsenal.Export>""";
        Assert.Throws<InvalidDataException>(() => PdqImporter.ReadXml(new MemoryStream(Encoding.UTF8.GetBytes(xml)), L));
    }

    [Fact]
    public void Too_many_packages_are_rejected_before_mapping()
    {
        var xml = "<AdminArsenal.Export Code=\"PDQDeploy\">" + string.Concat(Enumerable.Repeat("<Package/>", PdqImporter.MaxPackages + 1)) + "</AdminArsenal.Export>";
        Assert.Throws<InvalidDataException>(() => PdqImporter.ReadXml(new MemoryStream(Encoding.UTF8.GetBytes(xml)), L));
    }

    /// <summary>Viele kurze $(Repository) auf einen langen Pfad: die Summe nach dem Ersetzen ist begrenzt.</summary>
    [Fact]
    public void Repository_expansion_is_limited()
    {
        var steps = string.Concat(Enumerable.Repeat("""<CommandStep><Command>$(Repository)</Command><Title>c</Title><TypeName>Command</TypeName><IsEnabled value="true" /></CommandStep>""", 70_000));
        var xml = $"""<AdminArsenal.Export Code="PDQDeploy"><Package><Name>P</Name><Path>Packages\P</Path><PackageDefinition><Steps type="list">{steps}</Steps></PackageDefinition></Package></AdminArsenal.Export>""";
        var packages = PdqImporter.ReadXml(new MemoryStream(Encoding.UTF8.GetBytes(xml)), L);
        Assert.Throws<InvalidDataException>(() => PdqImporter.Map(packages, @"\\pdq\" + new string('r', PdqImporter.MaxRepositoryLength - 10), L));
        Assert.Throws<InvalidDataException>(() => PdqImporter.Map(packages, new string('r', PdqImporter.MaxRepositoryLength + 1), L));
    }

    [Fact]
    public void Database_values_are_limited_before_they_are_read()
    {
        var path = Path.Combine(Path.GetTempPath(), $"pdq-{Guid.NewGuid():N}.db");
        try
        {
            BuildDatabase(path, XDocument.Parse(Export).Descendants("Package").ToList());
            using (var db = new SqliteConnection($"Data Source={path};Pooling=False"))
            {
                db.Open();
                Exec(db, "UPDATE SystemVariables SET Value = @p0", new string('r', PdqDatabaseReader.MaxValueLength + 1));
            }
            Assert.Throws<InvalidDataException>(() => PdqDatabaseReader.Read(path, L));
        }
        finally
        {
            File.Delete(path);
        }
    }

    /// <summary>XElement.Value läuft rekursiv; tiefe Schachtelung im Namen eines Pakets wird vor dem Laden abgelehnt.</summary>
    [Fact]
    public void Deep_nesting_inside_a_package_name_is_rejected()
    {
        var xml = "<AdminArsenal.Export Code=\"PDQDeploy\"><Package><Name>" + string.Concat(Enumerable.Repeat("<a>", 100_000)) + "x"
                  + string.Concat(Enumerable.Repeat("</a>", 100_000)) + "</Name></Package></AdminArsenal.Export>";
        Assert.Throws<InvalidDataException>(() => PdqImporter.ReadXml(new MemoryStream(Encoding.UTF8.GetBytes(xml)), L));
    }

    /// <summary>Ein eigener Here-String im Skript ('@ am Zeilenanfang) darf die Hülle nicht beenden.</summary>
    [Fact]
    public void Scripts_with_their_own_here_string_are_embedded_intact()
    {
        const string body = "$text = @'\r\nit's\r\n'@\r\nWrite-Output $text";
        var script = Step($"""<PowerShellStep><Script>{body}</Script><Files>{Repository}\x.txt</Files><Title>S</Title><TypeName>PowerShell</TypeName><IsEnabled value="true" /></PowerShellStep>""").Script;
        // Als Literal in einfachen Anführungszeichen, jedes ' verdoppelt; die Hülle selbst nutzt keinen Here-String.
        var literal = "'" + body.Replace("'", "''") + "'";
        Assert.Contains(literal, script);
        Assert.DoesNotContain("@'", script.Replace(literal, ""));
    }

    /// <summary>Ein eigener Befehl kann deinstallieren; das Paket gilt dann nicht als Installer.</summary>
    [Fact]
    public void Custom_install_commands_are_not_counted_as_installers()
    {
        var item = One(Install(@"$(Repository)\Viewer\viewer.msi").Replace("<MsiOperation>", "<CustomCommandLine>msiexec /x viewer.msi /qn</CustomCommandLine><MsiOperation>"));
        Assert.False(item.Installs);
    }

    /// <summary>Muster gelten für Dateien in allen Unterordnern, nicht schon für die obersten Ordner.</summary>
    [Fact]
    public void Pattern_copies_filter_files_at_every_level()
    {
        var script = Step("""<FileCopyStep><Source>\\srv\share\cfg</Source><Target>C:\App</Target><Mode>Folder</Mode><CopyAllFiles value="false" /><FilePatternsText>*.config</FilePatternsText><IncludeSubFolders value="true" /><Title>F</Title><TypeName>FileCopy</TypeName><IsEnabled value="true" /></FileCopyStep>""").Script;
        Assert.Contains("Get-ChildItem -LiteralPath $source -File -Force -ErrorAction Stop -Recurse", script);
        Assert.Contains("$patterns = @('*.config')", script);
        Assert.DoesNotContain("-Include", script);
    }

    [Theory]
    [InlineData(@"%ProgramData%\PDQ\Repository")]
    [InlineData("Repository")]
    [InlineData(@"\\server")]
    public async Task Only_a_share_path_is_used_as_repository(string repository)
    {
        using var db = new TestDb();
        var repoDir = Directory.CreateTempSubdirectory("inventory-pdq-").FullName;
        try
        {
            var packages = new PackageService(db, new PackageRepository(repoDir));
            var catalog = new CatalogService(db, new CatalogTests.FakeCatalog(), packages, new CollectionService(db), new AuditService(db), TimeProvider.System, "test", "index", "versions");
            var preview = await new PdqImportService(db, packages, catalog).ReadAsync(new MemoryStream(Encoding.UTF8.GetBytes(Export)), "Packages.xml", repository, copyFiles: true);
            Assert.Null(preview.Repository);
            Assert.Contains("is not a share path", preview.Warning);
        }
        finally
        {
            Directory.Delete(repoDir, recursive: true);
        }
    }

    /// <summary>Scheitert beim Ersetzen eine Kopie, fehlt die Datei; der neue Schritt findet nicht den alten Installer.</summary>
    [Fact]
    public async Task A_failed_copy_does_not_leave_the_old_file_for_the_new_steps()
    {
        using var db = new TestDb();
        var repoDir = Directory.CreateTempSubdirectory("inventory-pdq-").FullName;
        var pdqRepo = Directory.CreateTempSubdirectory("pdq-repo-").FullName;
        try
        {
            Directory.CreateDirectory(Path.Combine(pdqRepo, "Viewer"));
            File.WriteAllText(Path.Combine(pdqRepo, "Viewer", "settings.mst"), "mst");
            var packages = new PackageService(db, new PackageRepository(repoDir));
            var catalog = new CatalogService(db, new CatalogTests.FakeCatalog(), packages, new CollectionService(db), new AuditService(db), TimeProvider.System, "test", "index", "versions");
            var existing = await packages.SaveAsync(null, "Viewer", null, null);
            await packages.Repository.SaveAsync(existing.Id, @"Viewer\viewer.msi", new MemoryStream("alt"u8.ToArray()));

            var item = PdqImporter.Map(PdqImporter.ReadXml(new MemoryStream(Encoding.UTF8.GetBytes(Export)), L), pdqRepo, L, copyToPackage: true).Single(i => i.Package.Name == "Viewer");
            var row = new PdqImportRow { Item = item, Name = "Viewer", Existing = existing, Action = PdqConflict.Replace };
            var result = await new PdqImportService(db, packages, catalog).ImportAsync([row], new AuditActor("admin"));

            Assert.Contains(result.Errors, e => e.Contains("is missing in the package"));
            Assert.Equal([@"Viewer\settings.mst"], packages.Repository.List(existing.Id).Select(f => f.RelativePath));
        }
        finally
        {
            Directory.Delete(repoDir, recursive: true);
            Directory.Delete(pdqRepo, recursive: true);
        }
    }

    /// <summary>
    /// Ersetzen mit handgebauten Dateien: <paramref name="files"/> relativ zum PDQ-Repository, <paramref name="old"/> liegt
    /// vorher im Paketordner. Liefert die Fehler und die Dateien danach.
    /// </summary>
    /// <param name="locked">Datei relativ zum PDQ-Repository, die während des Imports nicht lesbar ist.</param>
    private static async Task<(List<string> Errors, List<string> Files)> ReplaceWithFilesAsync(Action<string> prepare, string[] old, (string Source, string Relative, bool Directory)[] files, string? installer = null, string? locked = null)
    {
        using var db = new TestDb();
        var repoDir = Directory.CreateTempSubdirectory("inventory-pdq-").FullName;
        var pdqRepo = Directory.CreateTempSubdirectory("pdq-repo-").FullName;
        try
        {
            prepare(pdqRepo);
            var packages = new PackageService(db, new PackageRepository(repoDir));
            var catalog = new CatalogService(db, new CatalogTests.FakeCatalog(), packages, new CollectionService(db), new AuditService(db), TimeProvider.System, "test", "index", "versions");
            var existing = await packages.SaveAsync(null, "Viewer", null, null);
            foreach (var file in old)
                await packages.Repository.SaveAsync(existing.Id, file, new MemoryStream("alt"u8.ToArray()));
            var item = new PdqImportItem { Path = @"Packages\Viewer", Folder = "", Package = new Package { Name = "Viewer" } };
            item.Package.Steps.Add(new PackageStep { Definition = installer is null ? new JobStep { Name = "c", Type = StepType.Command, Script = "echo" } : new JobStep { Name = "i", Type = StepType.Install, File = installer } });
            item.Files.AddRange(files.Select(f => new PdqFile(Path.Combine(pdqRepo, f.Source), f.Relative, f.Directory)));
            using var hold = locked is null ? null : new FileStream(Path.Combine(pdqRepo, locked), FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            var result = await new PdqImportService(db, packages, catalog).ImportAsync([new PdqImportRow { Item = item, Name = "Viewer", Existing = existing, Action = PdqConflict.Replace }], new AuditActor("admin"));
            return (result.Errors, [.. packages.Repository.List(existing.Id).Select(f => f.RelativePath)]);
        }
        finally
        {
            Directory.Delete(repoDir, recursive: true);
            Directory.Delete(pdqRepo, recursive: true);
        }
    }

    /// <summary>Dieselbe Quelldatei über einen Ordner und als einzelne Datei ist keine Kollision.</summary>
    [Fact]
    public async Task The_same_source_file_from_two_steps_is_no_collision()
    {
        var (errors, files) = await ReplaceWithFilesAsync(repo =>
        {
            Directory.CreateDirectory(Path.Combine(repo, "Viewer"));
            File.WriteAllText(Path.Combine(repo, "Viewer", "viewer.msi"), "msi");
        }, [], [("Viewer", "Viewer", true), (Path.Combine("Viewer", "viewer.msi"), @"Viewer\viewer.msi", false)]);
        Assert.Empty(errors);
        Assert.Equal([@"Viewer\viewer.msi"], files);
    }

    /// <summary>Ein fehlender Ordner entfernt nur seine alten Dateien, nicht die eben kopierten einer anderen Quelle im selben Ziel.</summary>
    [Fact]
    public async Task A_failed_folder_copy_keeps_the_files_copied_from_other_sources()
    {
        var (errors, files) = await ReplaceWithFilesAsync(repo => File.WriteAllText(Path.Combine(repo, "settings.mst"), "neu"),
            [@"Viewer\old.msi", @"Viewer\settings.mst"], [("settings.mst", @"Viewer\settings.mst", false), ("Viewer", "Viewer", true)]);
        Assert.Contains(errors, e => e.Contains("is missing in the package"));
        Assert.Equal([@"Viewer\settings.mst"], files);
    }

    /// <summary>Beim Ersetzen verschwinden Dateien, die es im kopierten Ordner nicht mehr gibt; andere Ordner des Pakets bleiben.</summary>
    [Fact]
    public async Task A_replaced_folder_loses_files_the_source_no_longer_has()
    {
        var (errors, files) = await ReplaceWithFilesAsync(repo =>
        {
            Directory.CreateDirectory(Path.Combine(repo, "Tools"));
            File.WriteAllText(Path.Combine(repo, "Tools", "setup.exe"), "neu");
        }, [@"Tools\setup.exe", @"Tools\obsolete.dll", @"Other\keep.txt"], [("Tools", "Tools", true)]);
        Assert.Empty(errors);
        Assert.Equal([@"Other\keep.txt", @"Tools\setup.exe"], files.Order());
    }

    /// <summary>Eine unlesbare Datei im Ordner fehlt im Paket; die übrigen werden trotzdem kopiert und bleiben.</summary>
    [Fact]
    public async Task An_unreadable_file_in_a_folder_does_not_stop_the_other_files()
    {
        var (errors, files) = await ReplaceWithFilesAsync(repo =>
        {
            Directory.CreateDirectory(Path.Combine(repo, "Tools"));
            foreach (var name in new[] { "a.dll", "b.dll", "c.dll" })
                File.WriteAllText(Path.Combine(repo, "Tools", name), "neu");
        }, [@"Tools\a.dll", @"Tools\b.dll", @"Tools\c.dll"], [("Tools", "Tools", true)], locked: Path.Combine("Tools", "b.dll"));
        Assert.Contains(errors, e => e.Contains("b.dll could not be copied"));
        Assert.Equal([@"Tools\a.dll", @"Tools\c.dll"], files.Order());
    }

    /// <summary>Fehlt der Installer im mitkopierten Ordner, bleibt nicht die alte Version im Paket stehen.</summary>
    [Fact]
    public async Task A_copied_folder_without_its_installer_removes_the_old_installer()
    {
        var (errors, files) = await ReplaceWithFilesAsync(repo =>
        {
            Directory.CreateDirectory(Path.Combine(repo, "Tools"));
            File.WriteAllText(Path.Combine(repo, "Tools", "readme.txt"), "x");
        }, [@"Tools\setup.exe"], [("Tools", "Tools", true)], installer: @"Tools\setup.exe");
        Assert.Contains(errors, e => e.Contains(@"the installer Tools\setup.exe is missing"));
        Assert.Equal([@"Tools\readme.txt"], files);
    }

    /// <summary>Nicht gewählte Zeilen steigen nicht in ihre eingebetteten Pakete ab; eine lange Kette meldet daher nichts.</summary>
    [Fact]
    public async Task Unselected_rows_do_not_walk_their_nested_packages()
    {
        using var db = new TestDb();
        var repoDir = Directory.CreateTempSubdirectory("inventory-pdq-").FullName;
        try
        {
            var packages = new PackageService(db, new PackageRepository(repoDir));
            var catalog = new CatalogService(db, new CatalogTests.FakeCatalog(), packages, new CollectionService(db), new AuditService(db), TimeProvider.System, "test", "index", "versions");
            var items = Enumerable.Range(0, 40).Select(i => new PdqImportItem { Path = $"P{i}", Folder = "", Package = new Package { Name = $"P{i}" } }).ToList();
            for (var i = 0; i < items.Count - 1; i++)
                items[i].Nested.Add(new PdqNestedReference { Path = items[i + 1].Path, Target = items[i + 1] });
            var result = await new PdqImportService(db, packages, catalog).ImportAsync([.. items.Select(i => new PdqImportRow { Item = i, Name = i.Package.Name, Selected = false })], new AuditActor("admin"));
            Assert.Empty(result.Errors);
            Assert.Equal(40, result.Skipped);
        }
        finally
        {
            Directory.Delete(repoDir, recursive: true);
        }
    }

    /// <summary>Ein später kopierter Ordner überschreibt keine schon kopierte Datei gleichen Ziels.</summary>
    [Fact]
    public async Task A_copied_folder_does_not_overwrite_an_earlier_file()
    {
        using var db = new TestDb();
        var repoDir = Directory.CreateTempSubdirectory("inventory-pdq-").FullName;
        var pdqRepo = Directory.CreateTempSubdirectory("pdq-repo-").FullName;
        try
        {
            Directory.CreateDirectory(Path.Combine(pdqRepo, "Common"));
            Directory.CreateDirectory(Path.Combine(pdqRepo, "Viewer"));
            File.WriteAllText(Path.Combine(pdqRepo, "Common", "settings.mst"), "erste");
            File.WriteAllText(Path.Combine(pdqRepo, "Viewer", "settings.mst"), "zweite");
            var packages = new PackageService(db, new PackageRepository(repoDir));
            var catalog = new CatalogService(db, new CatalogTests.FakeCatalog(), packages, new CollectionService(db), new AuditService(db), TimeProvider.System, "test", "index", "versions");
            var item = new PdqImportItem { Path = @"Packages\P", Folder = "", Package = new Package { Name = "P" } };
            item.Files.Add(new PdqFile(Path.Combine(pdqRepo, "Common", "settings.mst"), @"Viewer\settings.mst", false));
            item.Files.Add(new PdqFile(Path.Combine(pdqRepo, "Viewer"), "Viewer", true));

            var result = await new PdqImportService(db, packages, catalog).ImportAsync([new PdqImportRow { Item = item, Name = "P" }], new AuditActor("admin"));
            Assert.Contains(result.Errors, e => e.Contains("has the same name as a file of another step"));
            var id = (await packages.ListAsync()).Single().Id;
            Assert.Equal("erste", File.ReadAllText(packages.Repository.Resolve(id, @"Viewer\settings.mst")));
        }
        finally
        {
            Directory.Delete(repoDir, recursive: true);
            Directory.Delete(pdqRepo, recursive: true);
        }
    }

    /// <summary>length() eines Texts endet am ersten NUL; gemessen wird in Bytes.</summary>
    [Fact]
    public void Database_values_hiding_their_length_behind_a_nul_are_rejected()
    {
        var path = Path.Combine(Path.GetTempPath(), $"pdq-{Guid.NewGuid():N}.db");
        try
        {
            BuildDatabase(path, XDocument.Parse(Export).Descendants("Package").ToList());
            using (var db = new SqliteConnection($"Data Source={path};Pooling=False"))
            {
                db.Open();
                // Als Bytes geschrieben und zu TEXT gemacht: so steht das NUL sicher im gespeicherten Wert.
                Exec(db, "UPDATE SystemVariables SET Value = CAST(@p0 AS TEXT)", Encoding.UTF8.GetBytes("x\0" + new string('r', PdqDatabaseReader.MaxValueLength + 1)));
                using var check = db.CreateCommand();
                check.CommandText = "SELECT length(Value) FROM SystemVariables";
                Assert.Equal(1L, check.ExecuteScalar());
            }
            Assert.Throws<InvalidDataException>(() => PdqDatabaseReader.Read(path, L));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Database_imports_are_limited_to_the_same_number_of_packages()
    {
        var path = Path.Combine(Path.GetTempPath(), $"pdq-{Guid.NewGuid():N}.db");
        try
        {
            using (var db = new SqliteConnection($"Data Source={path};Pooling=False"))
            {
                db.Open();
                Exec(db, """
                    CREATE TABLE DatabaseInfo (Version TEXT);
                    CREATE TABLE SystemVariables (Name TEXT, Value TEXT);
                    CREATE TABLE PackageDefinitions (PackageDefinitionId INTEGER);
                    CREATE TABLE PackageSteps (PackageStepId INTEGER, PackageDefinitionId INTEGER, Sequence INTEGER, StepType TEXT);
                    CREATE TABLE PackageStepConditions (PackageStepConditionId INTEGER, PackageStepId TEXT, PackageDefinitionId INTEGER, Sequence INTEGER, TypeName TEXT);
                    CREATE TABLE Packages (PackageId INTEGER, PackageDefinitionId INTEGER, Name TEXT, Path TEXT);
                    """);
                Exec(db, $"WITH RECURSIVE n(x) AS (SELECT 1 UNION ALL SELECT x + 1 FROM n WHERE x < {PdqImporter.MaxPackages + 1}) INSERT INTO Packages SELECT x, x, 'P' || x, 'Packages\\P' || x FROM n");
            }
            Assert.Throws<InvalidDataException>(() => PdqDatabaseReader.Read(path, L));
        }
        finally
        {
            File.Delete(path);
        }
    }

    /// <summary>Baut einen CAB-Kopf: 36 Bytes CFHEADER, danach je Datei CFFILE (cbFile, 12 Bytes, Name mit 0).</summary>
    private static string Cab(uint signature, ushort count, params (uint Size, string Name)[] files)
    {
        var path = Path.Combine(Path.GetTempPath(), $"pdq-{Guid.NewGuid():N}.cab");
        using var writer = new BinaryWriter(File.Create(path));
        writer.Write(signature);
        writer.Write(new byte[12]);
        writer.Write(36u);
        writer.Write(new byte[8]);
        writer.Write(count);
        writer.Write(new byte[6]);
        foreach (var (size, name) in files)
        {
            writer.Write(size);
            writer.Write(new byte[12]);
            writer.Write(Encoding.ASCII.GetBytes(name));
            writer.Write((byte)0);
        }
        return path;
    }

    [Fact]
    public void Cab_headers_give_the_unpacked_size_or_nothing()
    {
        const uint mscf = 0x4643534D;
        var cases = new (string Path, long? Expected)[]
        {
            (Cab(mscf, 2, (100, "a.db"), (200, "b.db")), 300),
            (Cab(0x12345678, 1, (100, "a.db")), null),
            // Mehr Dateien angekündigt, als Daten folgen (abgeschnitten).
            (Cab(mscf, 3, (100, "a.db")), null),
            (Cab(mscf, 1, (100, new string('n', 300))), null),
            (Cab(mscf, ushort.MaxValue, (100, "a.db"), (100, "b.db")), null),
        };
        try
        {
            foreach (var (path, expected) in cases)
                Assert.Equal(expected, Inventory.Server.Services.PdqServerSource.CabUnpackedSize(path));
            var tooShort = Path.Combine(Path.GetTempPath(), $"pdq-{Guid.NewGuid():N}.cab");
            File.WriteAllBytes(tooShort, [0x4D, 0x53, 0x43, 0x46]);
            Assert.Null(Inventory.Server.Services.PdqServerSource.CabUnpackedSize(tooShort));
            File.Delete(tooShort);
        }
        finally
        {
            foreach (var (path, _) in cases)
                File.Delete(path);
        }
    }

    [Fact]
    public async Task Gzip_backups_stop_at_the_unpacked_limit()
    {
        var packed = Path.Combine(Path.GetTempPath(), $"pdq-{Guid.NewGuid():N}.db.gz");
        var target = Path.ChangeExtension(packed, ".out");
        try
        {
            await using (var gz = new System.IO.Compression.GZipStream(File.Create(packed), System.IO.Compression.CompressionLevel.Fastest))
                gz.Write(new byte[1000]);
            await Assert.ThrowsAsync<InvalidOperationException>(() => Inventory.Server.Services.PdqServerSource.GunzipAsync(packed, target, 999, "zu groß", default));
            await Inventory.Server.Services.PdqServerSource.GunzipAsync(packed, target, 1000, "zu groß", default);
            Assert.Equal(1000, new FileInfo(target).Length);
        }
        finally
        {
            File.Delete(packed);
            File.Delete(target);
        }
    }
}
