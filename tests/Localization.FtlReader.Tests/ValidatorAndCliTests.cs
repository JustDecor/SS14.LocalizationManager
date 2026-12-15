using Localization.Core.Models;
using Localization.FtlReader.Analysis;
using Xunit;
using static Localization.FtlReader.Tests.TestHelpers;

namespace Localization.FtlReader.Tests;

public class ValidatorAndCliTests
{
    private static IReadOnlyList<FtlDiagnostic> Validate(string en, string uk) =>
        StructureValidator.Validate(ReadText(en).Entries.Single(), ReadText(uk).Entries.Single());

    [Fact]
    public void Validator_MissingVariable_IsError()
    {
        Assert.Contains(Validate("m = Hi { $a } { $b }\n", "m = Привіт { $a }\n"),
            d => d.Code == FtlDiagnosticCodes.MissingVariable && d.Severity == Localization.Core.Enums.DiagnosticSeverity.Error);
    }

    [Fact]
    public void Validator_UnknownVariable_IsError()
    {
        Assert.Contains(Validate("m = Hi { $a }\n", "m = Привіт { $a } { $z }\n"),
            d => d.Code == FtlDiagnosticCodes.UnknownVariable);
    }

    [Fact]
    public void Validator_IdenticalStructure_NoDiagnostics()
    {
        Assert.Empty(Validate("m = Hi { $a }\n", "m = Привіт, { $a }!\n"));
    }

    [Fact]
    public void Cli_Scan_ReturnsExitCodes()
    {
        var o = new StringWriter();
        var e = new StringWriter();
        Assert.Equal(0, Cli.Program.Run(new[] { "scan", FixturePath("basic", "01-simple-and-multiline.ftl") }, o, e));
        Assert.Contains("FTL SCAN COMPLETE", o.ToString());
        Assert.Equal(1, Cli.Program.Run(new[] { "scan", FixturePath("multi-file-errors") }, new StringWriter(), e));
        Assert.Equal(2, Cli.Program.Run(new[] { "scan" }, new StringWriter(), e));
        Assert.Equal(2, Cli.Program.Run(new[] { "bogus" }, new StringWriter(), e));
    }

    [Fact]
    public void Cli_Json_IsValidJson()
    {
        var o = new StringWriter();
        Cli.Program.Run(new[] { "scan", FixturePath("basic", "01-simple-and-multiline.ftl"), "--format", "json" }, o, new StringWriter());
        using var doc = System.Text.Json.JsonDocument.Parse(o.ToString());
        Assert.True(doc.RootElement.TryGetProperty("Entries", out _));
    }

    [Fact]
    public void Cli_Inspect_FindsEntry()
    {
        var o = new StringWriter();
        int code = Cli.Program.Run(new[] { "inspect", FixturePath("basic", "01-simple-and-multiline.ftl"), "--id", "simple-message" }, o, new StringWriter());
        Assert.Equal(0, code);
        Assert.Contains("Message:simple-message", o.ToString());
    }
}
