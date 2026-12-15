using Localization.Core.Enums;
using Localization.Core.Models;
using Localization.FtlReader.Extraction;
using Xunit;
using static Localization.FtlReader.Tests.TestHelpers;

namespace Localization.FtlReader.Tests;

/// <summary>
/// Регресії за аналізом синтаксичних помилок на реальних репозиторіях (docs/ftl-syntax-analysis.md).
/// Фікстури в Fixtures/real-world повторюють реальні конструкції panta-main і panta-ua-loc-sys.
/// </summary>
public class RealWorldSyntaxTests
{
    [Fact]
    public void HashWithoutSpace_IsWarning_NotSyntaxError()
    {
        FtlScanResult r = ScanFixture("real-world", "malformed-comments");

        Assert.Equal(ScanStatus.Completed, r.Status);
        Assert.Equal(0, r.Statistics.SyntaxErrors);
        Assert.Empty(r.Statistics.SyntaxErrorsByKind);
        Assert.Equal(5, r.Statistics.MalformedComments);
        Assert.Equal(FtlFileStatus.Parsed, Assert.Single(r.Files).Status);
        Assert.DoesNotContain(r.Diagnostics, d => d.Code == FtlDiagnosticCodes.SyntaxError);

        List<FtlDiagnostic> warnings = r.Diagnostics.Where(d => d.Code == FtlDiagnosticCodes.MalformedComment).ToList();
        Assert.Equal(5, warnings.Count);
        Assert.All(warnings, d =>
        {
            Assert.Equal(DiagnosticSeverity.Warning, d.Severity);
            Assert.NotNull(d.Line);
        });
    }

    [Fact]
    public void HashWithoutSpace_DoesNotCreateEntries_AndNeighboursSurvive()
    {
        FtlScanResult r = ScanFixture("real-world", "malformed-comments");

        string[] keys = r.Entries.Select(e => e.EntryKey).OrderBy(k => k, StringComparer.Ordinal).ToArray();
        Assert.Equal(
            new[]
            {
                "Message:job-name-clown",
                "Message:job-name-passenger",
                "Message:last-entry",
                "Message:oni-name",
                "Message:station-name",
            },
            keys);
    }

    [Fact]
    public void HashWithoutSpace_Diagnostic_HasLine_AndKeepsEntrySpans()
    {
        FtlFileReadResult r = ReadText("a = A\n#b = B\nc = C\n");

        FtlDiagnostic warning = Assert.Single(r.Diagnostics, d => d.Code == FtlDiagnosticCodes.MalformedComment);
        Assert.Equal(2, warning.Line);
        Assert.Equal(0, r.File.SyntaxErrorCount);
        Assert.Equal(FtlFileStatus.Parsed, r.File.Status);
        Assert.Equal(1, r.MalformedCommentCount);

        FtlEntry c = r.Entries.Single(e => e.EntryKey == "Message:c");
        Assert.Equal(3, c.StartLine);
        Assert.Equal(3, c.EndLine);
    }

    [Fact]
    public void HashWithoutSpace_NextToValidComment_KeepsTheValidComment()
    {
        FtlFileReadResult r = ReadText("# valid note\nm = Hello\n#bad = x\nn = World\n");

        FtlEntry m = r.Entries.Single(e => e.EntryKey == "Message:m");
        Assert.Contains("valid note", string.Join("\n", m.LeadingComments));
        Assert.Contains(r.Entries, e => e.EntryKey == "Message:n");
        FtlDiagnostic warning = Assert.Single(r.Diagnostics, d => d.Code == FtlDiagnosticCodes.MalformedComment);
        Assert.Equal(3, warning.Line);
    }

    [Fact]
    public void EmptyValueStub_RemainsSyntaxError_WithKind()
    {
        FtlScanResult r = ScanFixture("real-world", "empty-value-stub");

        Assert.Equal(ScanStatus.CompletedWithErrors, r.Status);
        Assert.Equal(1, r.Statistics.SyntaxErrors);
        Assert.Equal(0, r.Statistics.MalformedComments);
        // Linguini 0.10.2: "key =" без значення й без атрибутів -> ErrorType.ExpectedMessageField (LinguiniParser.GetMessage).
        Assert.Equal(1, r.Statistics.SyntaxErrorsByKind["ExpectedMessageField"]);
        Assert.Contains(r.Diagnostics, d => d.Code == FtlDiagnosticCodes.SyntaxError && d.Line is not null);
        Assert.Contains(r.Entries, e => e.EntryKey == "Message:valid-before");
        Assert.Contains(r.Entries, e => e.EntryKey == "Message:valid-after");
        Assert.DoesNotContain(r.Entries, e => e.EntryKey == "Message:killtome-rules");
    }

    [Fact]
    public void SelectWithoutDefaultVariant_RemainsSyntaxError_WithKind()
    {
        FtlScanResult r = ScanFixture("real-world", "missing-default-variant");

        Assert.Equal(ScanStatus.CompletedWithErrors, r.Status);
        Assert.Equal(1, r.Statistics.SyntaxErrors);
        Assert.Equal(1, r.Statistics.SyntaxErrorsByKind["MissingDefaultVariant"]);
        Assert.Contains(r.Entries, e => e.EntryKey == "Message:magnet-before");
        Assert.Contains(r.Entries, e => e.EntryKey == "Message:magnet-after");
        Assert.DoesNotContain(r.Entries, e => e.EntryKey == "Message:salvage-magnet-resources");
    }

    [Fact]
    public void TermArgumentsWithVariables_AreRecoveredInCompatMode()
    {
        FtlScanResult r = ScanFixture("real-world", "term-args-with-variables");

        Assert.Equal(ScanStatus.Completed, r.Status);
        Assert.Equal(0, r.Statistics.SyntaxErrors);
        Assert.Equal(3, r.Statistics.Ss14CompatEntries);
        Assert.Equal(3, r.Diagnostics.Count(d => d.Code == FtlDiagnosticCodes.Ss14CompatEntry && d.Severity == DiagnosticSeverity.Info));
        Assert.Contains(r.Entries, e => e.EntryKey == "Message:damage-popup-component-switched");
        // Без пробілу після двокрапки: "state:$state".
        Assert.Contains(r.Entries, e => e.EntryKey == "Message:air-alarm-ui-window-listing-title");
        // Змішані аргументи: змінна + рядковий літерал.
        Assert.Contains(r.Entries, e => e.EntryKey == "Message:edible-nom");
    }

    [Fact]
    public void MixedFile_CountsOnlyRealErrors_AndMarksFileParsedWithErrors()
    {
        FtlFileReadResult r = ReadText("a = A\n#c = C\nb =\n\nd = D\n");

        Assert.Equal(1, r.File.SyntaxErrorCount);
        Assert.Equal(FtlFileStatus.ParsedWithErrors, r.File.Status);
        Assert.Equal(1, r.MalformedCommentCount);
        Assert.Equal("ExpectedMessageField", Assert.Single(r.SyntaxErrorKinds!).Key);
        Assert.Contains(r.Entries, e => e.EntryKey == "Message:a");
        Assert.Contains(r.Entries, e => e.EntryKey == "Message:d");
    }

    [Fact]
    public void WholeRealWorldFolder_AggregatesCountersAcrossFiles()
    {
        FtlScanResult r = ScanFixture("real-world");

        Assert.Equal(ScanStatus.CompletedWithErrors, r.Status);
        Assert.Equal(4, r.Statistics.FilesScanned);
        Assert.Equal(2, r.Statistics.FilesWithSyntaxErrors);
        Assert.Equal(2, r.Statistics.SyntaxErrors);
        Assert.Equal(1, r.Statistics.SyntaxErrorsByKind["ExpectedMessageField"]);
        Assert.Equal(1, r.Statistics.SyntaxErrorsByKind["MissingDefaultVariant"]);
        Assert.Equal(5, r.Statistics.MalformedComments);
        Assert.Equal(3, r.Statistics.Ss14CompatEntries);
    }
}
