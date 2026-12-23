using System.Security.Cryptography;
using System.Text;
using Localization.Core.Models;
using Localization.FtlReader.Extraction;

namespace Localization.FtlCleaner.Tests;

public sealed class CleanerTests
{
    private static CleanReport Clean(string path, CleanerOptions options) => new FtlFileCleaner().Clean(path, options);

    private static string Hash(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));

    private static FtlScanResult Scan(string path) => new FtlScanner().Scan(path);

    private static CleanerOptions Apply(TempDir dir, CleanMode mode = CleanMode.Comment) => new()
    {
        Mode = mode,
        Apply = true,
        BackupDirectory = dir.Combine("backup"),
    };

    // ---------- Синтаксичні помилки ----------

    [Fact]
    public void Dry_run_changes_nothing_and_reports_blocks()
    {
        using var dir = new TempDir();
        string file = dir.Write("loc/a.ftl", Samples.InvalidSyntax);
        string before = Hash(file);

        CleanReport report = Clean(dir.Combine("loc"), new CleanerOptions());

        Assert.Equal(before, Hash(file));
        Assert.False(report.Applied);
        Assert.False(report.Failed);
        Assert.Equal(2, report.BlockCount);
        Assert.Equal(CleanFileStatus.WouldChange, Assert.Single(report.Files).Status);
        Assert.False(Directory.Exists(dir.Combine("backup")));
    }

    [Fact]
    public void Comment_mode_removes_syntax_errors_and_keeps_valid_entries()
    {
        using var dir = new TempDir();
        string file = dir.Write("loc/a.ftl", Samples.InvalidSyntax);

        CleanReport report = Clean(dir.Combine("loc"), Apply(dir));

        Assert.Equal(CleanFileStatus.Written, Assert.Single(report.Files).Status);
        string text = File.ReadAllText(file);
        Assert.Contains("FTL-CLEANER", text);
        foreach (string line in text.Split('\n').Where(l => l.Contains("broken-unclosed") || l.Contains("value without identifier")))
        {
            Assert.StartsWith("#", line);
        }

        FtlScanResult scan = Scan(file);
        Assert.Equal(0, scan.Statistics.SyntaxErrors);
        Assert.Equal(new[] { "valid-before", "valid-after" }, scan.Entries.Select(e => e.FluentId).ToArray());
    }

    [Fact]
    public void Remove_mode_deletes_broken_blocks_with_their_comments_and_keeps_the_rest()
    {
        using var dir = new TempDir();
        string file = dir.Write("loc/a.ftl", Samples.InvalidSyntax);

        Clean(dir.Combine("loc"), Apply(dir, CleanMode.Remove));

        string text = File.ReadAllText(file);
        Assert.DoesNotContain("broken-unclosed", text);
        Assert.DoesNotContain("Unclosed placeable", text);
        Assert.DoesNotContain("value without identifier", text);
        Assert.DoesNotContain("Missing identifier", text);
        Assert.Contains("valid-before = I am fine.", text);
        Assert.Contains("valid-after = I am fine too.", text);
        Assert.Contains("One valid entry before the errors", text);
        Assert.Contains("Valid entry after the errors", text);
        Assert.Equal(0, Scan(file).Statistics.SyntaxErrors);
    }

    [Theory]
    [InlineData(CleanMode.Comment)]
    [InlineData(CleanMode.Remove)]
    public void Second_run_finds_nothing_to_clean(CleanMode mode)
    {
        using var dir = new TempDir();
        dir.Write("loc/a.ftl", Samples.InvalidSyntax);
        Clean(dir.Combine("loc"), Apply(dir, mode));

        CleanReport again = Clean(dir.Combine("loc"), new CleanerOptions { Mode = mode });

        Assert.Equal(0, again.BlockCount);
        Assert.All(again.Files, f => Assert.Equal(CleanFileStatus.Clean, f.Status));
    }

    [Fact]
    public void Clean_files_are_not_touched_and_only_broken_files_change()
    {
        using var dir = new TempDir();
        string good = dir.Write("loc/good.ftl", Samples.Clean);
        string bad = dir.Write("loc/sub/bad.ftl", Samples.InvalidSyntax);
        string goodHash = Hash(good);
        string badHash = Hash(bad);

        CleanReport report = Clean(dir.Combine("loc"), Apply(dir));

        Assert.Equal(goodHash, Hash(good));
        Assert.NotEqual(badHash, Hash(bad));
        Assert.Equal(CleanFileStatus.Clean, report.Files.Single(f => f.RelativeFilePath == "good.ftl").Status);
        Assert.Equal(CleanFileStatus.Written, report.Files.Single(f => f.RelativeFilePath == "sub/bad.ftl").Status);
    }

    [Fact]
    public void Single_file_path_is_supported()
    {
        using var dir = new TempDir();
        string file = dir.Write("a.ftl", Samples.InvalidSyntax);

        CleanReport report = Clean(file, Apply(dir));

        Assert.Equal("a.ftl", Assert.Single(report.Files).RelativeFilePath);
        Assert.Equal(0, Scan(file).Statistics.SyntaxErrors);
    }

    [Fact]
    public void Malformed_hash_comments_and_compat_entries_are_not_treated_as_errors()
    {
        using var dir = new TempDir();
        dir.Write(
            "loc/a.ftl",
            "job-name-passenger = Passenger\n#job-name-lawyer = Lawyer\n\n"
            + "-edible-satiated = satiated\n"
            + "edible-nom = Nom. {$flavors}{ -edible-satiated(satiated: $satiated, verb: \"eat\") }\n");

        CleanReport report = Clean(dir.Combine("loc"), new CleanerOptions { Categories = CleanCategories.All, ReferencePath = dir.Combine("loc") });

        Assert.Equal(0, report.BlockCount);
    }

    // ---------- Збереження формату файла ----------

    [Fact]
    public void Crlf_and_bom_are_preserved()
    {
        using var dir = new TempDir();
        string file = dir.Combine("loc", "a.ftl");
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        string crlf = Samples.InvalidSyntax.Replace("\n", "\r\n");
        File.WriteAllBytes(file, new UTF8Encoding(true).GetPreamble().Concat(new UTF8Encoding(false).GetBytes(crlf)).ToArray());

        Clean(dir.Combine("loc"), Apply(dir));

        byte[] bytes = File.ReadAllBytes(file);
        Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, bytes.Take(3).ToArray());
        string text = Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        Assert.DoesNotContain("\n", text.Replace("\r\n", string.Empty));
        Assert.Contains("\r\n", text);
        Assert.Equal(0, Scan(file).Statistics.SyntaxErrors);
    }

    [Fact]
    public void Non_ascii_text_survives_round_trip()
    {
        using var dir = new TempDir();
        string file = dir.Write("loc/a.ftl", "ok = Привіт, світе!\n\n# Unclosed\nbroken = Значення { $x\n\n# Next\nnext = Далі\n");

        Clean(dir.Combine("loc"), Apply(dir, CleanMode.Remove));

        string text = File.ReadAllText(file, Encoding.UTF8);
        Assert.Contains("ok = Привіт, світе!", text);
        Assert.Contains("next = Далі", text);
        Assert.DoesNotContain("Значення", text);
    }

    // ---------- Резервні копії та вихідний каталог ----------

    [Fact]
    public void Backup_contains_the_original_bytes()
    {
        using var dir = new TempDir();
        string file = dir.Write("loc/sub/a.ftl", Samples.InvalidSyntax);
        byte[] original = File.ReadAllBytes(file);

        CleanReport report = Clean(dir.Combine("loc"), Apply(dir));

        string backup = dir.Combine("backup", "sub", "a.ftl.bak");
        Assert.True(File.Exists(backup));
        Assert.Equal(original, File.ReadAllBytes(backup));
        Assert.Equal(dir.Combine("backup"), report.BackupDirectory);
        Assert.Empty(Directory.EnumerateFiles(dir.Combine("backup"), "*.ftl", SearchOption.AllDirectories));
    }

    [Fact]
    public void Default_backup_directory_is_a_sibling_of_the_cleaned_directory()
    {
        using var dir = new TempDir();
        dir.Write("loc/a.ftl", Samples.InvalidSyntax);

        CleanReport report = Clean(dir.Combine("loc"), new CleanerOptions { Apply = true });

        Assert.NotNull(report.BackupDirectory);
        Assert.StartsWith(dir.Combine("loc.ftl-cleaner-backup"), report.BackupDirectory);
        Assert.True(File.Exists(Path.Combine(report.BackupDirectory!, "a.ftl.bak")));
    }

    [Fact]
    public void No_backup_option_writes_no_backup()
    {
        using var dir = new TempDir();
        dir.Write("loc/a.ftl", Samples.InvalidSyntax);

        CleanReport report = Clean(dir.Combine("loc"), new CleanerOptions { Apply = true, CreateBackup = false });

        Assert.Null(report.BackupDirectory);
        Assert.Empty(Directory.EnumerateFiles(dir.Root, "*.bak", SearchOption.AllDirectories));
        Assert.Equal(0, Scan(dir.Combine("loc")).Statistics.SyntaxErrors);
    }

    [Fact]
    public void Output_directory_receives_cleaned_copies_and_originals_stay_untouched()
    {
        using var dir = new TempDir();
        string file = dir.Write("loc/sub/a.ftl", Samples.InvalidSyntax);
        string before = Hash(file);

        CleanReport report = Clean(dir.Combine("loc"), new CleanerOptions { Apply = true, OutputDirectory = dir.Combine("out") });

        Assert.Equal(before, Hash(file));
        Assert.Null(report.BackupDirectory);
        Assert.Equal(0, Scan(dir.Combine("out")).Statistics.SyntaxErrors);
        Assert.Contains("valid-after", dir.Read("out/sub/a.ftl"));
        Assert.False(Directory.Exists(dir.Combine("backup")));
    }

    [Fact]
    public void Output_directory_equal_to_the_cleaned_directory_is_rejected()
    {
        using var dir = new TempDir();
        dir.Write("loc/a.ftl", Samples.InvalidSyntax);
        Assert.Throws<ArgumentException>(() =>
            Clean(dir.Combine("loc"), new CleanerOptions { Apply = true, OutputDirectory = dir.Combine("loc") + Path.DirectorySeparatorChar }));
    }

    // ---------- Дублікати ----------

    [Fact]
    public void Duplicate_in_a_later_file_is_commented_and_the_first_definition_stays()
    {
        using var dir = new TempDir();
        string a = dir.Write("loc/a.ftl", "dup = A\n");
        string b = dir.Write("loc/b.ftl", "dup = B\nunique = U\n");
        string aHash = Hash(a);

        CleanReport report = Clean(dir.Combine("loc"), Apply(dir));

        Assert.Equal(aHash, Hash(a));
        CleanBlock block = Assert.Single(report.Blocks);
        Assert.Equal("b.ftl", block.RelativeFilePath);
        Assert.Equal("dup", block.EntryId);
        Assert.Equal(FtlDiagnosticCodes.DuplicateEntryKey, Assert.Single(block.Reasons).Code);
        Assert.Contains("# dup = B", File.ReadAllText(b));

        FtlScanResult scan = Scan(dir.Combine("loc"));
        Assert.Equal(0, scan.Statistics.DuplicateKeys);
        Assert.Contains(scan.Entries, e => e.FluentId == "unique");
    }

    [Fact]
    public void Duplicate_with_attributes_is_removed_as_a_whole()
    {
        using var dir = new TempDir();
        string file = dir.Write("loc/a.ftl", "dup = A\n\ndup = B\n    .tip = T\n\nother = O\n");

        Clean(dir.Combine("loc"), Apply(dir, CleanMode.Remove));

        string text = File.ReadAllText(file);
        Assert.Contains("dup = A", text);
        Assert.DoesNotContain("dup = B", text);
        Assert.DoesNotContain(".tip", text);
        Assert.Contains("other = O", text);
        Assert.Equal(0, Scan(file).Statistics.DuplicateKeys);
    }

    [Fact]
    public void Message_and_term_with_the_same_name_are_not_duplicates()
    {
        using var dir = new TempDir();
        dir.Write("loc/a.ftl", "name = Message\n-name = Term\n");
        Assert.Equal(0, Clean(dir.Combine("loc"), new CleanerOptions()).BlockCount);
    }

    [Fact]
    public void Duplicates_category_can_be_switched_off()
    {
        using var dir = new TempDir();
        dir.Write("loc/a.ftl", "dup = A\n");
        dir.Write("loc/b.ftl", "dup = B\n");

        CleanReport report = Clean(dir.Combine("loc"), new CleanerOptions { Categories = CleanCategories.Syntax });

        Assert.Equal(0, report.BlockCount);
    }

    // ---------- Перевірка проти оригіналу ----------

    private static (string Uk, string En) Locales(TempDir dir, string en, string uk)
    {
        dir.Write("en/a.ftl", en);
        dir.Write("uk/a.ftl", uk);
        return (dir.Combine("uk"), dir.Combine("en"));
    }

    [Fact]
    public void Validation_removes_entries_with_missing_variable()
    {
        using var dir = new TempDir();
        (string uk, string en) = Locales(dir, "greet = Hello { $name }\nok = Fine\n", "greet = Привіт\nok = Добре\n");

        CleanReport report = Clean(uk, new CleanerOptions
        {
            Mode = CleanMode.Remove,
            Categories = CleanCategories.All,
            ReferencePath = en,
            Apply = true,
            BackupDirectory = dir.Combine("backup"),
        });

        string text = dir.Read("uk/a.ftl");
        Assert.DoesNotContain("greet", text);
        Assert.Contains("ok = Добре", text);
        CleanBlock block = Assert.Single(report.Blocks);
        Assert.Contains(block.Reasons, r => r.Code == FtlDiagnosticCodes.MissingVariable && r.Category == CleanCategories.Validation);
    }

    [Fact]
    public void Validation_flags_unknown_variable()
    {
        using var dir = new TempDir();
        (string uk, string en) = Locales(dir, "greet = Hello { $name }\n", "greet = Привіт { $name } { $extra }\n");

        CleanReport report = Clean(uk, new CleanerOptions { Categories = CleanCategories.Validation, ReferencePath = en });

        CleanBlock block = Assert.Single(report.Blocks);
        Assert.Contains(block.Reasons, r => r.Code == FtlDiagnosticCodes.UnknownVariable);
    }

    [Fact]
    public void Validation_error_in_an_attribute_cleans_the_whole_entry()
    {
        using var dir = new TempDir();
        (string uk, string en) = Locales(
            dir,
            "item = Thing\n    .desc = Desc { $x }\n\nok = Fine\n",
            "item = Річ\n    .desc = Опис\n\nok = Добре\n");

        CleanReport report = Clean(uk, new CleanerOptions
        {
            Mode = CleanMode.Remove,
            Categories = CleanCategories.Validation,
            ReferencePath = en,
            Apply = true,
            BackupDirectory = dir.Combine("backup"),
        });

        CleanBlock block = Assert.Single(report.Blocks);
        Assert.Equal("item", block.EntryId);
        string text = dir.Read("uk/a.ftl");
        Assert.DoesNotContain("item", text);
        Assert.DoesNotContain(".desc", text);
        Assert.Contains("ok = Добре", text);
    }

    [Fact]
    public void Validation_warnings_are_not_cleaned()
    {
        using var dir = new TempDir();
        (string uk, string en) = Locales(dir, "m = See { other }\nother = Other\n", "m = Дивись\nother = Інше\n");

        CleanReport report = Clean(uk, new CleanerOptions { Categories = CleanCategories.Validation, ReferencePath = en });

        Assert.Equal(0, report.BlockCount);
    }

    [Fact]
    public void Validation_is_off_by_default()
    {
        using var dir = new TempDir();
        (string uk, _) = Locales(dir, "greet = Hello { $name }\n", "greet = Привіт\n");
        Assert.Equal(0, Clean(uk, new CleanerOptions()).BlockCount);
    }

    [Fact]
    public void Validation_without_reference_path_is_a_usage_error()
    {
        using var dir = new TempDir();
        dir.Write("uk/a.ftl", Samples.Clean);
        Assert.Throws<ArgumentException>(() => Clean(dir.Combine("uk"), new CleanerOptions { Categories = CleanCategories.Validation }));
    }

    [Fact]
    public void Missing_reference_aborts_the_run_without_changes()
    {
        using var dir = new TempDir();
        string file = dir.Write("uk/a.ftl", Samples.InvalidSyntax);
        string before = Hash(file);

        CleanReport report = Clean(dir.Combine("uk"), new CleanerOptions
        {
            Categories = CleanCategories.All,
            ReferencePath = dir.Combine("no-such-en"),
            Apply = true,
            BackupDirectory = dir.Combine("backup"),
        });

        Assert.True(report.Failed);
        Assert.Contains(report.Diagnostics, d => d.Code == CleanerDiagnosticCodes.ReferenceUnavailable);
        Assert.Equal(before, Hash(file));
    }

    // ---------- Помилки використання ----------

    [Fact]
    public void Missing_root_gives_failed_report()
    {
        using var dir = new TempDir();
        CleanReport report = Clean(dir.Combine("nope"), new CleanerOptions());
        Assert.True(report.Failed);
        Assert.Contains(report.Diagnostics, d => d.Code == FtlDiagnosticCodes.RootNotFound);
    }

    [Fact]
    public void No_categories_is_rejected()
    {
        using var dir = new TempDir();
        dir.Write("a.ftl", Samples.Clean);
        Assert.Throws<ArgumentException>(() => Clean(dir.Root, new CleanerOptions { Categories = CleanCategories.None }));
    }

    [Fact]
    public void Unreadable_utf8_file_is_skipped_and_reported_without_aborting_others()
    {
        using var dir = new TempDir();
        dir.Write("loc/good.ftl", Samples.InvalidSyntax);
        File.WriteAllBytes(dir.Combine("loc", "bad-encoding.ftl"), new byte[] { 0x61, 0x20, 0x3D, 0x20, 0xFF, 0xFE, 0x0A });

        CleanReport report = Clean(dir.Combine("loc"), Apply(dir));

        Assert.Equal(CleanFileStatus.Skipped, report.Files.Single(f => f.RelativeFilePath == "bad-encoding.ftl").Status);
        Assert.Equal(CleanFileStatus.Written, report.Files.Single(f => f.RelativeFilePath == "good.ftl").Status);
        Assert.Contains(report.Diagnostics, d => d.Code == FtlDiagnosticCodes.FileReadFailed);
    }

    [Fact]
    public void Formatter_marks_dry_run_and_lists_blocks()
    {
        using var dir = new TempDir();
        dir.Write("loc/a.ftl", Samples.InvalidSyntax);

        string text = CleanReportFormatter.Format(Clean(dir.Combine("loc"), new CleanerOptions()), verbose: false);

        Assert.Contains("DRY RUN", text);
        Assert.Contains("would comment", text);
        Assert.Contains("a.ftl:", text);
        Assert.Contains("FTL001", text);
    }

    // ---------- Зайві ключі (unmatched) ----------

    [Fact]
    public void Unmatched_removes_entries_missing_in_the_english_source()
    {
        using var dir = new TempDir();
        (string uk, string en) = Locales(dir, "keep = Keep\n", "keep = Тримати\norphan = Зайвий\n");

        CleanReport report = Clean(uk, new CleanerOptions
        {
            Mode = CleanMode.Remove,
            Categories = CleanCategories.Unmatched,
            ReferencePath = en,
            Apply = true,
            BackupDirectory = dir.Combine("backup"),
        });

        CleanBlock block = Assert.Single(report.Blocks);
        Assert.Equal("orphan", block.EntryId);
        Assert.Contains(block.Reasons, r => r.Code == FtlDiagnosticCodes.ExternalOnlyEntry && r.Category == CleanCategories.Unmatched);
        string text = dir.Read("uk/a.ftl");
        Assert.Contains("keep = Тримати", text);
        Assert.DoesNotContain("orphan", text);
    }

    [Fact]
    public void Unmatched_is_off_by_default_even_with_reference()
    {
        using var dir = new TempDir();
        (string uk, string en) = Locales(dir, "keep = Keep\n", "keep = Тримати\norphan = Зайвий\n");

        CleanReport report = Clean(uk, new CleanerOptions { Categories = CleanCategories.Validation, ReferencePath = en });

        Assert.Equal(0, report.BlockCount);
    }

    [Fact]
    public void Unmatched_without_reference_path_is_a_usage_error()
    {
        using var dir = new TempDir();
        dir.Write("uk/a.ftl", Samples.Clean);
        Assert.Throws<ArgumentException>(() => Clean(dir.Combine("uk"), new CleanerOptions { Categories = CleanCategories.Unmatched }));
    }
}
