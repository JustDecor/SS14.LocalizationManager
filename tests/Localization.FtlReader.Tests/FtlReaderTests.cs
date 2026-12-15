using Localization.Core.Ast;
using Localization.Core.Enums;
using Localization.Core.Models;
using Localization.FtlReader.Extraction;
using Localization.FtlReader.Source;
using Xunit;
using static Localization.FtlReader.Tests.TestHelpers;

namespace Localization.FtlReader.Tests;

public class FtlReaderTests
{
    [Fact]
    public void Acceptance_TextAfterPlaceable_IsPreserved()
    {
        FtlScanResult r = ScanFixture("basic", "02-placeables-and-selectors.ftl");
        FtlEntry e = Get(r, "Message:sample");
        Assert.Equal("Before { $value } after the placeable.", e.SourceText);
        Assert.Contains(EntryTags.HasTextAfterPlaceable, e.Tags);
    }

    [Fact]
    public void Simple_And_Multiline_Messages()
    {
        FtlScanResult r = ScanFixture("basic", "01-simple-and-multiline.ftl");
        Assert.Equal(ScanStatus.Completed, r.Status);
        Assert.Equal("Hello, world.", Get(r, "Message:simple-message").SourceText);
        FtlEntry ml = Get(r, "Message:multiline-message");
        Assert.Contains(EntryTags.Multiline, ml.Tags);
        Assert.Contains("Second line.", ml.SourceText);
    }

    [Fact]
    public void Attributes_AreSeparateUnits()
    {
        FtlScanResult r = ScanFixture("basic", "01-simple-and-multiline.ftl");
        Assert.Equal("oxygen tank", Get(r, "Message:ent-RedOxygenTank").SourceText);
        FtlEntry desc = Get(r, "MessageAttribute:ent-RedOxygenTank:desc");
        Assert.Equal("A tank of oxygen. This one is red.", desc.SourceText);
        Assert.Equal("desc", desc.AttributeName);
        Assert.Contains(r.Entries, e => e.EntryKey == "MessageAttribute:attribute-only:label");
        Assert.DoesNotContain(r.Entries, e => e.EntryKey == "Message:attribute-only");
    }

    [Fact]
    public void Terms_UseKeyWithoutHyphen()
    {
        FtlScanResult r = ScanFixture("basic", "03-terms-and-references.ftl");
        FtlEntry t = Get(r, "Term:brand-name");
        Assert.Equal(EntryKind.Term, t.EntryKind);
        Assert.Equal("brand-name", t.FluentId);
        Assert.Contains(r.Entries, e => e.EntryKey == "TermAttribute:station-type:gender");
    }

    [Fact]
    public void Selector_KeepsTrailingText()
    {
        FtlScanResult r = ScanFixture("basic", "02-placeables-and-selectors.ftl");
        FtlEntry e = Get(r, "Message:humanoid-character-profile-summary");
        Assert.Contains(EntryTags.HasSelectors, e.Tags);
        Assert.EndsWith(" years old.", e.SourceText);
    }

    [Fact]
    public void Comments_AttachByAdjacency_AndGroupComment()
    {
        FtlScanResult r = ScanFixture("basic", "01-simple-and-multiline.ftl");
        FtlEntry e = Get(r, "Message:simple-message");
        Assert.Contains("Single-line message", string.Join("\n", e.LeadingComments));
        Assert.Contains("simple values", e.GroupComment);
    }

    [Fact]
    public void InvalidSyntax_ReportsError_AndKeepsValidEntries()
    {
        FtlScanResult r = ScanFixture("basic", "05-invalid-syntax.ftl");
        Assert.Equal(ScanStatus.CompletedWithErrors, r.Status);
        Assert.Contains(r.Entries, e => e.EntryKey == "Message:valid-before");
        Assert.Contains(r.Entries, e => e.EntryKey == "Message:valid-after");
        Assert.True(r.Statistics.SyntaxErrors >= 2);
        Assert.Contains(r.Diagnostics, d => d.Code == FtlDiagnosticCodes.SyntaxError && d.Line is not null);
    }

    [Fact]
    public void MultiFile_ErrorsInOneFile_DoNotStopOthers()
    {
        FtlScanResult r = ScanFixture("multi-file-errors");
        Assert.Equal(ScanStatus.CompletedWithErrors, r.Status);
        Assert.Equal(3, r.Statistics.FilesScanned);
        Assert.Equal(2, r.Statistics.FilesWithSyntaxErrors);
        Assert.Contains(r.Entries, e => e.EntryKey == "Message:good-two");
        Assert.Contains(r.Entries, e => e.EntryKey == "Message:bad-a-valid");
        Assert.Contains(r.Entries, e => e.EntryKey == "Message:bad-b-valid");
    }

    [Fact]
    public void Scan_IsDeterministic()
    {
        string[] a = ScanFixture("multi-file-errors").Entries.Select(e => e.EntryKey + e.SourceHash).ToArray();
        string[] b = ScanFixture("multi-file-errors").Entries.Select(e => e.EntryKey + e.SourceHash).ToArray();
        Assert.Equal(a, b);
    }

    [Fact]
    public void Ss14Grammar_FunctionsAndMarkup_AreTagged()
    {
        FtlScanResult r = ScanFixture("basic", "04-ss14-grammar.ftl");
        Assert.Contains(r.Entries, e => e.Tags.Contains(EntryTags.HasSs14GrammarFunctions));
        Assert.Contains("CONJUGATE-BASIC", r.FunctionUsage.Keys);
        Assert.Contains(r.Entries, e => e.Tags.Contains(EntryTags.HasMarkup));
    }

    [Fact]
    public void Duplicates_FirstWins_SecondReported()
    {
        FtlScanResult scan = new FtlScanner().Scan(WriteTemp("a = one\na = two\n"));
        Assert.Equal("one", scan.Entries.Single(e => e.EntryKey == "Message:a").SourceText);
        Assert.Single(scan.DuplicateEntries);
        Assert.Contains(scan.Diagnostics, d => d.Code == FtlDiagnosticCodes.DuplicateEntryKey);
        Assert.Equal(ScanStatus.CompletedWithErrors, scan.Status);
    }

    [Fact]
    public void Ss14_TermArgumentWithVariable_IsRecoveredInCompatMode()
    {
        FtlFileReadResult r = ReadText("-t = Hi { $n }\nuse = { -t(name: $who) }\n");
        Assert.Contains(r.Entries, e => e.EntryKey == "Message:use");
        Assert.Contains(r.Diagnostics, d => d.Code == FtlDiagnosticCodes.Ss14CompatEntry && d.Severity == DiagnosticSeverity.Info);
        Assert.Equal(1, r.CompatEntryCount);
    }

    [Fact]
    public void Hash_IgnoresLineEndings_IndentationAndComments()
    {
        string lf = "# note\nm =\n    Hello\n    world\n";
        string crlf = "m =\r\n        Hello\r\n        world\r\n";
        string h1 = ReadText(lf).Entries.Single().SourceHash;
        string h2 = ReadText(crlf).Entries.Single().SourceHash;
        Assert.Equal(h1, h2);
    }

    [Fact]
    public void Hash_ChangesWhenTextChanges()
    {
        Assert.NotEqual(
            ReadText("m = Hello { $a } x\n").Entries.Single().SourceHash,
            ReadText("m = Hello { $a } y\n").Entries.Single().SourceHash);
    }

    [Fact]
    public void Bom_IsStripped()
    {
        FtlFileReadResult r = ReadText("﻿m = Hi\n");
        Assert.Equal("Hi", r.Entries.Single().SourceText);
    }

    [Fact]
    public void Spans_AreOneBased_AndCoverEntry()
    {
        FtlFileReadResult r = ReadText("a = x\n\nb =\n    y\n    z\n");
        FtlEntry b = r.Entries.Single(e => e.EntryKey == "Message:b");
        Assert.Equal(3, b.StartLine);
        Assert.Equal(5, b.EndLine);
    }

    [Fact]
    public void Comment_Hash_WithoutSpace_IsNotAComment()
    {
        Assert.Equal(0, SourceBlockScanner.GetCommentLevel("#foo"));
        Assert.Equal(1, SourceBlockScanner.GetCommentLevel("# foo"));
        Assert.Equal(2, SourceBlockScanner.GetCommentLevel("## foo"));
        Assert.Equal(3, SourceBlockScanner.GetCommentLevel("###"));
        Assert.Equal(0, SourceBlockScanner.GetCommentLevel("#### foo"));
    }

    [Fact]
    public void ClosingBraceInColumnZero_DoesNotSplitEntry()
    {
        FtlFileReadResult r = ReadText("m =\n    { $x ->\n        [a] A\n       *[b] B\n}\nn = next\n");
        Assert.Contains(r.Entries, e => e.EntryKey == "Message:m");
        Assert.Contains(r.Entries, e => e.EntryKey == "Message:n");
    }

    [Fact]
    public void Renderer_RoundTripsSample()
    {
        FtlEntry e = ReadText("s = A { $v } b\n").Entries.Single();
        Assert.Equal("A { $v } b", FtlPatternRenderer.Render(e.AstData));
        Assert.Equal("FTLHASH1", FtlSourceHasher.FormatVersion);
    }

    [Fact]
    public void MissingPath_FailsScan()
    {
        FtlScanResult r = new FtlScanner().Scan(Path.Combine(AppContext.BaseDirectory, "no-such-dir"));
        Assert.Equal(ScanStatus.Failed, r.Status);
        Assert.Contains(r.Diagnostics, d => d.Code == FtlDiagnosticCodes.RootNotFound);
    }

    private static string WriteTemp(string content)
    {
        string dir = Path.Combine(Path.GetTempPath(), "ftl-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "x.ftl"), content);
        return dir;
    }
}
