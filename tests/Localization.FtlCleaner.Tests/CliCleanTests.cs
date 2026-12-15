using System.Text.Json;
using Localization.Cli;

namespace Localization.FtlCleaner.Tests;

public sealed class CliCleanTests
{
    private static (int Code, string Output, string Error) Run(params string[] args)
    {
        var output = new StringWriter();
        var error = new StringWriter();
        int code = Program.Run(args, output, error);
        return (code, output.ToString(), error.ToString());
    }

    [Fact]
    public void Clean_without_path_is_usage_error()
    {
        (int code, _, string error) = Run("clean");
        Assert.Equal(2, code);
        Assert.Contains("localization clean", error);
    }

    [Theory]
    [InlineData("--mode", "weird")]
    [InlineData("--categories", "nonsense")]
    [InlineData("--categories", "validation")]
    [InlineData("--format", "xml")]
    [InlineData("--output-dir", "somewhere")]
    public void Invalid_option_combinations_are_usage_errors(string option, string value)
    {
        (int code, _, _) = Run("clean", "x", option, value);
        Assert.Equal(2, code);
    }

    [Fact]
    public void Against_without_validation_category_is_usage_error()
    {
        (int code, _, string error) = Run("clean", "x", "--categories", "syntax", "--against", "y");
        Assert.Equal(2, code);
        Assert.Contains("validation", error);
    }

    [Fact]
    public void Backup_options_conflict()
    {
        (int code, _, _) = Run("clean", "x", "--backup-dir", "b", "--no-backup");
        Assert.Equal(2, code);
    }

    [Fact]
    public void Missing_path_fails_with_exit_3()
    {
        using var dir = new TempDir();
        (int code, string output, _) = Run("clean", dir.Combine("nope"));
        Assert.Equal(3, code);
        Assert.Contains("FAILED", output);
    }

    [Fact]
    public void Dry_run_with_findings_exits_1_and_does_not_modify()
    {
        using var dir = new TempDir();
        string file = dir.Write("loc/a.ftl", Samples.InvalidSyntax);

        (int code, string output, _) = Run("clean", dir.Combine("loc"));

        Assert.Equal(1, code);
        Assert.Contains("DRY RUN", output);
        Assert.Equal(Samples.InvalidSyntax, File.ReadAllText(file));
    }

    [Fact]
    public void Dry_run_on_clean_tree_exits_0()
    {
        using var dir = new TempDir();
        dir.Write("loc/a.ftl", Samples.Clean);
        (int code, _, _) = Run("clean", dir.Combine("loc"));
        Assert.Equal(0, code);
    }

    [Fact]
    public void Apply_exits_0_and_cleans_the_file()
    {
        using var dir = new TempDir();
        string file = dir.Write("loc/a.ftl", Samples.InvalidSyntax);

        (int code, string output, _) = Run("clean", dir.Combine("loc"), "--apply", "--backup-dir", dir.Combine("bak"));

        Assert.Equal(0, code);
        Assert.Contains("APPLIED", output);
        Assert.Contains("FTL-CLEANER", File.ReadAllText(file));
        Assert.True(File.Exists(dir.Combine("bak", "a.ftl.bak")));

        (int again, _, _) = Run("clean", dir.Combine("loc"));
        Assert.Equal(0, again);
    }

    [Fact]
    public void Remove_mode_via_cli()
    {
        using var dir = new TempDir();
        string file = dir.Write("loc/a.ftl", Samples.InvalidSyntax);

        (int code, _, _) = Run("clean", dir.Combine("loc"), "--mode", "remove", "--apply", "--no-backup");

        Assert.Equal(0, code);
        Assert.DoesNotContain("broken-unclosed", File.ReadAllText(file));
    }

    [Fact]
    public void Output_dir_cli_leaves_original()
    {
        using var dir = new TempDir();
        string file = dir.Write("loc/a.ftl", Samples.InvalidSyntax);

        (int code, _, _) = Run("clean", dir.Combine("loc"), "--apply", "--output-dir", dir.Combine("out"));

        Assert.Equal(0, code);
        Assert.Equal(Samples.InvalidSyntax, File.ReadAllText(file));
        Assert.True(File.Exists(dir.Combine("out", "a.ftl")));
    }

    [Fact]
    public void Against_alone_enables_validation()
    {
        using var dir = new TempDir();
        dir.Write("en/a.ftl", "greet = Hello { $name }\n");
        dir.Write("uk/a.ftl", "greet = Привіт\n");

        (int code, string output, _) = Run("clean", dir.Combine("uk"), "--against", dir.Combine("en"));

        Assert.Equal(1, code);
        Assert.Contains("VAL001", output);
    }

    [Theory]
    [InlineData("robotics-console-brain = [color=gray]Brain installed:[/color] [color={$brain ->\n    [true] green]Yes\n    *[false] red]No\n}[/color]\n")]
    [InlineData("custom-exam-guidelines =\n    {\"[\"}color=yellow]0.[/color] This menu is scrollable.\n")]
    [InlineData("custom-exam-help = (for example, \"\\[color=red\\]red text\\[color\\]\" to create [color=red]red text[/color])\n")]
    public void Val007_has_no_false_positives_on_ss14_constructs(string ftl)
    {
        using var dir = new TempDir();
        dir.Write("en/a.ftl", ftl);
        dir.Write("uk/a.ftl", ftl);

        (int code, string output, _) = Run("clean", dir.Combine("uk"), "--against", dir.Combine("en"));

        Assert.DoesNotContain("VAL007", output);
        Assert.Equal(0, code);
    }

    [Fact]
    public void Json_report_is_valid_json_with_blocks()
    {
        using var dir = new TempDir();
        dir.Write("loc/a.ftl", Samples.InvalidSyntax);

        (_, string output, _) = Run("clean", dir.Combine("loc"), "--format", "json");

        using JsonDocument json = JsonDocument.Parse(output);
        Assert.Equal(2, json.RootElement.GetProperty("Blocks").GetArrayLength());
        Assert.False(json.RootElement.GetProperty("Applied").GetBoolean());
    }

    [Fact]
    public void Report_can_be_written_to_a_file()
    {
        using var dir = new TempDir();
        dir.Write("loc/a.ftl", Samples.InvalidSyntax);
        string report = dir.Combine("report.txt");

        (_, string output, _) = Run("clean", dir.Combine("loc"), "--output", report);

        Assert.Contains("Report written", output);
        Assert.Contains("DRY RUN", File.ReadAllText(report));
    }
}
