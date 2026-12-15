using System.Diagnostics;
using System.Text;
using Localization.Core.Enums;
using Localization.Core.Models;
using Localization.FtlReader.Extraction;
using Localization.RepositoryScanner.Configuration;
using Localization.RepositoryScanner.Matching;
using Localization.RepositoryScanner.Prototypes;
using Localization.RepositoryScanner.Scanning;

namespace Localization.RepositoryScanner.Tests;

public sealed class PrototypeTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "ss14loc-prototypes-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private string Write(string relativePath, string content)
    {
        string full = Path.Combine(_root, relativePath.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, content.Replace("\r\n", "\n"));
        return full;
    }

    private static FtlScanResult ScanFtl(string ftl)
    {
        using var temp = new TempRepos();
        temp.AddLocale("x", "loc", "t.ftl", ftl);
        return new FtlScanner().Scan(Path.Combine(temp.Root, "x", "loc"));
    }

    [Fact]
    public void Scanner_reads_fields_parents_and_sprite_layers()
    {
        Write("Prototypes/objects.yml", """
            - type: entity
              name: wirecutter
              parent: BaseItem
              id: Wirecutter
              description: This kills the wire.
              suffix: Full
              components:
              - type: Sprite
                sprite: Objects/Tools/wirecutters.rsi
                layers:
                - state: cutters
                  map: [ "enum.DamageStateVisualLayers.Base" ]
                - state: cutters-cutty-thingy
              - type: Tag
                tags:
                - Wirecutter
            - type: seed
              id: holymelon
              name: seeds-holymelon-name
              displayName: seeds-holymelon-display-name
            """);

        PrototypeScanResult result = new PrototypeScanner().Scan(Path.Combine(_root, "Prototypes"));

        Assert.Equal(2, result.Prototypes.Count);
        Assert.Equal(0, result.FilesFailed);
        PrototypeDefinition entity = result.Prototypes[0];
        Assert.Equal("Wirecutter", entity.Id);
        Assert.Equal("entity", entity.Type);
        Assert.Equal(new[] { "BaseItem" }, entity.Parents);
        Assert.Equal("wirecutter", entity.Fields["name"]);
        Assert.Equal("This kills the wire.", entity.Fields["description"]);
        Assert.Equal("Full", entity.Fields["suffix"]);
        Assert.Equal("Objects/Tools/wirecutters.rsi", entity.Sprite!.Sprite);
        Assert.Equal(new[] { "cutters", "cutters-cutty-thingy" }, entity.Sprite.Layers!.Select(l => l.State).ToArray());
    }

    [Fact]
    public void Scanner_reports_broken_file_and_continues()
    {
        Write("Prototypes/bad.yml", "- type: entity\n  id: \"Bad\n");
        Write("Prototypes/good.yml", "- type: entity\n  id: Good\n  name: good\n");

        PrototypeScanResult result = new PrototypeScanner().Scan(Path.Combine(_root, "Prototypes"));

        Assert.Equal(1, result.FilesFailed);
        Assert.Equal(1, result.FilesScanned);
        Assert.Single(result.Prototypes);
        Assert.Equal("Good", result.Prototypes[0].Id);
        Assert.Contains(result.Diagnostics, d => d.RelativeFilePath == "bad.yml");
    }

    [Fact]
    public void Key_mapper_converts_entity_literals_and_recognizes_seed_reference()
    {
        Write("Prototypes/p.yml", """
            - type: entity
              id: Wirecutter
              name: кусачки
              description: Ріжуть дроти.
              suffix: Повний
            - type: seed
              id: holymelon
              name: seeds-holymelon-name
              displayName: seeds-holymelon-display-name
            - type: seed
              id: megamelon
              name: мегакавун
              displayName: ліана мегакавуна
            """);
        PrototypeScanResult scan = new PrototypeScanner().Scan(Path.Combine(_root, "Prototypes"));
        FtlScanResult ftl = ScanFtl("seeds-holymelon-name = holymelon\nseeds-holymelon-display-name = holymelon vines\n");
        KnownFluentKeys known = KnownFluentKeys.FromEntries(ftl.Entries);

        IReadOnlyList<PrototypeFieldMapping> entity = PrototypeKeyMapper.Map(scan.Prototypes[0], known);
        Assert.Equal(new[] { "Message:ent-Wirecutter", "MessageAttribute:ent-Wirecutter:desc", "MessageAttribute:ent-Wirecutter:suffix" },
            entity.Select(m => m.Target!.EntryKey).ToArray());
        Assert.All(entity, m => Assert.Equal(PrototypeValueKind.Literal, m.Kind));

        IReadOnlyList<PrototypeFieldMapping> seedRef = PrototypeKeyMapper.Map(scan.Prototypes[1], known);
        Assert.All(seedRef, m => Assert.Equal(PrototypeValueKind.Reference, m.Kind));
        Assert.Equal("seeds-holymelon-name", seedRef[0].Target!.FluentId);

        IReadOnlyList<PrototypeFieldMapping> seedLiteral = PrototypeKeyMapper.Map(scan.Prototypes[2], known);
        Assert.Equal(new[] { "Message:seeds-megamelon-name", "Message:seeds-megamelon-display-name" },
            seedLiteral.Select(m => m.Target!.EntryKey).ToArray());
        Assert.All(seedLiteral, m => Assert.Equal(PrototypeValueKind.Literal, m.Kind));
    }

    [Fact]
    public void Converter_generates_standard_entries_and_keeps_existing_ftl()
    {
        Write("Prototypes/p.yml", """
            - type: entity
              id: AbstractBase
              abstract: true
              name: base
            - type: entity
              id: Wirecutter
              name: wirecutter
              description: This kills the wire.
              suffix: Full
            - type: entity
              id: Existing
              name: New name from YAML
              description: New description from YAML
            """);
        PrototypeScanResult scan = new PrototypeScanner().Scan(Path.Combine(_root, "Prototypes"));
        FtlScanResult ftl = ScanFtl("ent-Existing = FTL name wins\n    .desc = FTL description wins\n");
        PrototypeConversionResult conversion = new PrototypeFtlConverter().Convert(
            scan, KnownFluentKeys.FromEntries(ftl.Entries), "Resources/Prototypes");

        Assert.Equal(0, conversion.Summary.FailedBlocks);
        Assert.Equal(2, conversion.Summary.Prototypes); // abstract пропущено
        FtlEntry name = conversion.Entries.Single(e => e.EntryKey == "Message:ent-Wirecutter");
        FtlEntry desc = conversion.Entries.Single(e => e.EntryKey == "MessageAttribute:ent-Wirecutter:desc");
        FtlEntry suffix = conversion.Entries.Single(e => e.EntryKey == "MessageAttribute:ent-Wirecutter:suffix");
        Assert.Equal("wirecutter", name.SourceText);
        Assert.Equal("This kills the wire.", desc.SourceText);
        Assert.Equal("Full", suffix.SourceText);
        Assert.Equal("Resources/Prototypes/p.yml", name.RelativeFilePath);
        Assert.DoesNotContain(conversion.Entries, e => e.FluentId == "ent-Existing");
        Assert.Equal(2, conversion.Summary.SkippedExisting);
    }

    [Fact]
    public void Converter_skips_invalid_fluent_ids_and_abstract_prototypes()
    {
        Write("Prototypes/p.yml", """
            - type: entity
              id: AbstractBase
              abstract: true
              name: base
            - type: entity
              id: Badіd
              name: bad
            - type: entity
              id: Good
              description: only description
            """);
        PrototypeScanResult scan = new PrototypeScanner().Scan(Path.Combine(_root, "Prototypes"));
        PrototypeConversionResult conversion = new PrototypeFtlConverter().Convert(
            scan, new KnownFluentKeys(Array.Empty<FtlEntry>()), "Resources/Prototypes");

        // AbstractBase пропущено; Badіd має Target=null (unmapped); Good дає лише .desc.
        Assert.Single(conversion.Entries);
        Assert.Equal("MessageAttribute:ent-Good:desc", conversion.Entries[0].EntryKey);
        Assert.Equal("only description", conversion.Entries[0].SourceText);
        Assert.Equal(1, conversion.Summary.UnmappedFields);
        Assert.Equal(2, conversion.Summary.Prototypes);
    }

    private static RepositorySource Source(string name) => new()
    {
        Name = name,
        GitUrl = "https://example.com/" + name + ".git",
        Branch = "master",
        LocalePath = "Resources/Locale",
        PrototypesPath = "Resources/Prototypes",
    };

    [Fact]
    public async Task Scan_service_adds_prototype_keys_to_main_and_finds_source_yaml_candidates()
    {
        Write("main/Resources/Locale/a.ftl", "other-key = Other\nent-Existing = FTL wins\n");
        Write("main/Resources/Prototypes/p.yml", """
            - type: entity
              id: Wirecutter
              name: wirecutter
              description: This kills the wire.
            - type: entity
              id: Existing
              name: ignored by FTL
            """);
        Write("uk/Resources/Locale/a.ftl", "other-key = Інше\n");
        Write("uk/Resources/Prototypes/p.yml", """
            - type: entity
              id: Wirecutter
              name: кусачки
              description: Ріже дріт.
            - type: seed
              id: holymelon
              name: seeds-holymelon-name
              displayName: seeds-holymelon-display-name
            """);
        var config = new RepositoryConfig
        {
            Main = Source("main"),
            Sources = new[] { Source("uk") },
        };
        var service = new RepositoryScanService(new FakeSyncer(_root));
        var mainArtifact = default(SourceScanArtifact);
        var options = new ScanRunOptions
        {
            OnSourceScanned = (artifact, _) =>
            {
                if (artifact.IsMain) mainArtifact = artifact;
                return Task.CompletedTask;
            },
        };

        RepositoryScanReport report = await service.RunAsync(config, _root, options, CancellationToken.None);

        Assert.Equal(ScanStatus.Completed, report.Status);
        Assert.NotNull(mainArtifact);
        Assert.Equal("FTL wins", mainArtifact!.Scan!.Entries.Single(e => e.EntryKey == "Message:ent-Existing").SourceText);
        Assert.Equal("wirecutter", mainArtifact.Scan.Entries.Single(e => e.EntryKey == "Message:ent-Wirecutter").SourceText);
        Assert.NotNull(report.Main.Prototypes);
        Assert.Equal(2, report.Main.Prototypes!.GeneratedEntries); // ent-Wirecutter + .desc; ent-Existing уже у FTL
        Assert.Equal(1, report.Main.Prototypes.SkippedExisting);

        SourceComparison comparison = report.Sources[0].Comparison!;
        CandidateMatch wire = comparison.Matches.Single(m => m.EntryKey == "Message:ent-Wirecutter");
        Assert.Equal(CandidateClassification.Usable, wire.Classification);
        Assert.Equal("кусачки", wire.Text);
        Assert.Equal("Ріже дріт.", comparison.Matches.Single(m => m.EntryKey == "MessageAttribute:ent-Wirecutter:desc").Text);
        // Ключ seeds-holymelon-name у YAML — посилання, а не текст: кандидата з нього немає.
        Assert.DoesNotContain(comparison.Matches, m => m.EntryKey.Contains("seeds-holymelon", StringComparison.Ordinal));
    }

    [Fact]
    public void Icon_catalog_inherits_sprite_and_resolves_png_for_entry_key()
    {
        Write("Resources/Prototypes/tools.yml", """
            - type: entity
              abstract: true
              id: BaseTool
              components:
              - type: Sprite
                state: base
            - type: entity
              id: Wirecutter
              parent: BaseTool
              name: wirecutter
              components:
              - type: Sprite
                sprite: Objects/Tools/wirecutters.rsi
                layers:
                - state: cutters
                - state: cutters-cutty-thingy
            - type: entity
              id: NoState
              parent: BaseTool
              components:
              - type: Sprite
                sprite: Objects/Tools/wirecutters.rsi
            - type: entity
              id: SeedBase
              abstract: true
              components:
              - type: Sprite
                sprite: Objects/Specific/Hydroponics/seeds.rsi
                layers:
                - state: seed
            - type: entity
              id: HolymelonSeeds
              parent: SeedBase
              components:
              - type: Sprite
                sprite: Objects/Specific/Hydroponics/holymelon.rsi
            - type: seed
              id: holymelon
              name: seeds-holymelon-name
              displayName: seeds-holymelon-display-name
              packetPrototype: HolymelonSeeds
              plantRsi: Objects/Specific/Hydroponics/holymelon.rsi
            - type: jobIcon
              id: JobIconMantis
              icon:
                sprite: /Textures/Interface/Misc/job_icons.rsi
                state: PsionicMantis
            - type: job
              id: ForensicMantis
              name: job-name-mantis
              icon: JobIconMantis
            - type: species
              id: Arachnid
              name: species-name-arachnid
              prototype: MobArachnid
            - type: entity
              id: MobArachnid
              components:
              - type: Sprite
                sprite: Mobs/Species/Arachnid/parts.rsi
                state: full
            """);
        Write("Resources/Textures/Objects/Tools/wirecutters.rsi/meta.json", """
            { "version": 1, "states": [ { "name": "cutters" }, { "name": "base" }, { "name": "inhand-left" } ] }
            """);
        Write("Resources/Textures/Objects/Tools/wirecutters.rsi/cutters.png", "png-bytes");
        Write("Resources/Textures/Objects/Tools/wirecutters.rsi/base.png", "base-bytes");
        Write("Resources/Textures/Objects/Specific/Hydroponics/holymelon.rsi/meta.json", """
            { "version": 1, "states": [ { "name": "seed" }, { "name": "produce" } ] }
            """);
        Write("Resources/Textures/Objects/Specific/Hydroponics/holymelon.rsi/seed.png", "seed-bytes");
        Write("Resources/Textures/Interface/Misc/job_icons.rsi/meta.json", """
            { "version": 1, "states": [ { "name": "PsionicMantis" } ] }
            """);
        Write("Resources/Textures/Interface/Misc/job_icons.rsi/PsionicMantis.png", "job-bytes");
        Write("Resources/Textures/Mobs/Species/Arachnid/parts.rsi/meta.json", """
            { "version": 1, "states": [ { "name": "full" } ] }
            """);
        Write("Resources/Textures/Mobs/Species/Arachnid/parts.rsi/full.png", "mob-bytes");

        PrototypeIconCatalog catalog = PrototypeIconCatalog.Load(
            Path.Combine(_root, "Resources", "Prototypes"),
            Path.Combine(_root, "Resources", "Textures"));

        PrototypeIcon? icon = catalog.ResolveForEntryKey("Message:ent-Wirecutter");
        Assert.NotNull(icon);
        Assert.Equal("cutters", icon!.State);
        Assert.Equal("Objects/Tools/wirecutters.rsi/cutters.png", icon.RelativePath);
        Assert.EndsWith("cutters.png", icon.FullPath.Replace('\\', '/'));
        Assert.Equal("cutters", catalog.ResolveForEntryKey("MessageAttribute:ent-Wirecutter:desc")!.State);

        // Немає state/layers: беремо "base" з meta.json.
        Assert.Equal("base", catalog.Resolve("NoState")!.State);
        Assert.Equal("base", catalog.GetMergedSprite("NoState")!.State);

        Assert.Null(catalog.ResolveForEntryKey("Message:ent-Missing"));

        // Seed-ключ → пакетик HolymelonSeeds → стан seed з батьківського layers.
        PrototypeIcon? seed = catalog.ResolveForEntryKey("Message:seeds-holymelon-name");
        Assert.NotNull(seed);
        Assert.Equal("HolymelonSeeds", seed!.PrototypeId);
        Assert.Equal("seed", seed.State);
        Assert.Equal("seed-bytes", File.ReadAllText(seed.FullPath));
        Assert.Equal(seed.State, catalog.ResolveForEntryKey("Message:seeds-holymelon-display-name")!.State);

        // job-ключ → jobIcon (top-level icon: {sprite, state}).
        Assert.NotNull(catalog.Resolve("JobIconMantis"));
        PrototypeIcon? job = catalog.Resolve("ForensicMantis");
        Assert.NotNull(job);
        job = catalog.ResolveForEntryKey("Message:job-name-mantis");
        Assert.NotNull(job);
        Assert.Equal("PsionicMantis", job!.State);
        Assert.Equal("job-bytes", File.ReadAllText(job.FullPath));

        // species-ключ → prototype MobArachnid.
        PrototypeIcon? species = catalog.ResolveForEntryKey("Message:species-name-arachnid");
        Assert.NotNull(species);
        Assert.Equal("full", species!.State);
    }

    private static void RunGit(string directory, params string[] arguments)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = "git",
            WorkingDirectory = directory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (string argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        using Process process = Process.Start(startInfo) ?? throw new InvalidOperationException("git не запустився");
        string error = process.StandardError.ReadToEnd();
        process.WaitForExit();
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException("git завершився з кодом " + process.ExitCode + ": " + error);
        }
    }

    [Fact]
    public void Icon_catalog_reads_missing_textures_from_git_head()
    {
        const string repo = "gitrepo";
        Write(repo + "/Resources/Prototypes/t.yml", """
            - type: entity
              id: Packet
              components:
              - type: Sprite
                sprite: Objects/H/h.rsi
                state: seed
            """);
        string meta = Write(repo + "/Resources/Textures/Objects/H/h.rsi/meta.json",
            "{ \"version\": 1, \"states\": [ { \"name\": \"seed\" } ] }");
        string png = Write(repo + "/Resources/Textures/Objects/H/h.rsi/seed.png", "png-from-git");

        string repoRoot = Path.Combine(_root, repo);
        RunGit(repoRoot, "init", "-q");
        RunGit(repoRoot, "add", ".");
        RunGit(repoRoot, "-c", "user.name=Test", "-c", "user.email=test@example.com", "commit", "-q", "-m", "init");

        // Робоче дерево sparse: текстури відсутні, але вони є в HEAD.
        File.Delete(meta);
        File.Delete(png);
        Assert.False(File.Exists(png));

        PrototypeIconCatalog catalog = PrototypeIconCatalog.Load(
            Path.Combine(repoRoot, "Resources", "Prototypes"),
            Path.Combine(repoRoot, "Resources", "Textures"));
        PrototypeIcon? icon = catalog.ResolveForEntryKey("Message:ent-Packet");

        Assert.NotNull(icon);
        Assert.Equal("seed", icon!.State);
        Assert.NotNull(icon.Bytes);
        Assert.Equal("png-from-git", Encoding.UTF8.GetString(icon.Bytes!));
        Assert.False(File.Exists(icon.FullPath));
    }

    [Fact]
    public void Icon_catalog_rejects_path_traversal_and_supports_repo_root()
    {
        Write("Resources/Prototypes/t.yml", """
            - type: entity
              id: Evil
              components:
              - type: Sprite
                sprite: ../../outside.rsi
                state: base
            """);
        Write("Resources/Textures/Objects/a.rsi/meta.json", "{ \"states\": [ { \"name\": \"base\" } ] }");
        Write("Resources/Textures/Objects/a.rsi/base.png", "x");

        Assert.True(PrototypeIconCatalog.TryOpen(_root, out PrototypeIconCatalog? catalog, out string? error));
        Assert.Null(error);
        Assert.Null(catalog!.Resolve("Evil"));
    }

    [Fact]
    public void Icon_provider_returns_bytes_for_known_entry()
    {
        // Перевірка контракту каталогу для Discord: шлях + ім'я файлу стабільні.
        Write("Resources/Prototypes/t.yml", """
            - type: entity
              id: Item
              name: item
              components:
              - type: Sprite
                sprite: Objects/a.rsi
                state: base
            """);
        Write("Resources/Textures/Objects/a.rsi/meta.json", "{ \"states\": [ { \"name\": \"base\" } ] }");
        Write("Resources/Textures/Objects/a.rsi/base.png", "x");

        PrototypeIconCatalog catalog = PrototypeIconCatalog.Load(
            Path.Combine(_root, "Resources", "Prototypes"),
            Path.Combine(_root, "Resources", "Textures"));
        PrototypeIcon? icon = catalog.ResolveForEntryKey("Message:ent-Item");

        Assert.NotNull(icon);
        Assert.Equal("icon.png", icon!.FileName);
        Assert.Equal("x", File.ReadAllText(icon.FullPath));
    }
}
