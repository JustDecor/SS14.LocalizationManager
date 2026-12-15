using Localization.Core.Enums;
using Localization.Core.Models;
using Localization.FtlReader.Analysis;
using Xunit;
using static Localization.FtlReader.Tests.TestHelpers;

namespace Localization.FtlReader.Tests;

/// <summary>Регресії VAL007: хибні спрацювання на типових конструкціях SS14 (баг-репорт про 2018 FTL-файлів).</summary>
public class MarkupBalanceTests
{
    internal const string RoboticsConsole =
        "robotics-console-brain = [color=gray]Brain installed:[/color] [color={$brain ->\n"
        + "    [true] green]Yes\n"
        + "    *[false] red]No\n"
        + "}[/color]\n";

    internal const string EscapedOpeningBracket =
        "custom-exam-guidelines =\n"
        + "    {\"[\"}color=yellow]0.[/color] This menu is scrollable.\n";

    internal const string EscapedExampleTags =
        "custom-exam-help = (for example, \"\\[color=red\\]red text\\[color\\]\" to create [color=red]red text[/color])\n";

    private static IReadOnlyList<FtlDiagnostic> Validate(string en, string uk) =>
        StructureValidator.Validate(ReadText(en).Entries.Single(), ReadText(uk).Entries.Single());

    private static bool HasVal007(IReadOnlyList<FtlDiagnostic> diagnostics) =>
        diagnostics.Any(d => d.Code == FtlDiagnosticCodes.MarkupUnbalanced);

    [Fact]
    public void SelectExpression_AttributeValue_IsNotUnbalanced()
    {
        Assert.False(HasVal007(Validate(RoboticsConsole, RoboticsConsole)));
    }

    [Fact]
    public void StringLiteral_EscapedOpeningBracket_IsNotUnbalanced()
    {
        Assert.False(HasVal007(Validate(EscapedOpeningBracket, EscapedOpeningBracket)));
    }

    [Fact]
    public void BackslashEscapedBrackets_AreNotTags()
    {
        Assert.False(HasVal007(Validate(EscapedExampleTags, EscapedExampleTags)));
    }

    [Fact]
    public void BackslashEscapedBrackets_AloneProduceNoTags()
    {
        FtlEntry entry = ReadText("m = Use \\[color=red\\]text\\[color\\] to colour.\n").Entries.Single();
        Assert.Empty(entry.StructureSignature.MarkupTags);
    }

    [Fact]
    public void StringLiteral_EscapedBracket_CountsAsRealTag()
    {
        FtlEntry entry = ReadText(EscapedOpeningBracket).Entries.Single();
        Assert.Equal(new[] { "close:color", "open:color" }, entry.StructureSignature.MarkupTags);
    }

    [Fact]
    public void SelectExpression_EachBranchIsBalanced_ForSignature()
    {
        FtlEntry entry = ReadText(RoboticsConsole).Entries.Single();
        // Шлях за замовчуванням: [color=gray]..[/color] [color=red]No[/color]
        Assert.Equal(new[] { "close:color", "close:color", "open:color", "open:color" }, entry.StructureSignature.MarkupTags);
    }

    [Fact]
    public void GenuinelyUnbalanced_StillReported()
    {
        IReadOnlyList<FtlDiagnostic> diagnostics = Validate("m = [b]x[/b]\n", "m = [b]x[/b] [b]y[/b] [b]z\n");
        Assert.Contains(diagnostics, d => d.Code == FtlDiagnosticCodes.MarkupUnbalanced && d.Severity == DiagnosticSeverity.Error);
    }

    [Fact]
    public void UnbalancedInNonDefaultBranch_StillReported()
    {
        const string en = "m = {$n ->\n    [one] [b]x[/b]\n   *[other] [b]x[/b]\n}\n";
        const string uk = "m = {$n ->\n    [one] [b]x[b]y[/b]\n   *[other] [b]x[/b]\n}\n";
        Assert.True(HasVal007(Validate(en, uk)));
    }
}
