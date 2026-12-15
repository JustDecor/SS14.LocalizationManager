namespace Localization.FtlCleaner.Tests;

/// <summary>Тести аналізу файла (залежать від Linguini через Reader). Перевіряють припущення про межі Junk і записів.</summary>
public sealed class FileAnalysisTests
{
    [Fact]
    public void Invalid_syntax_sample_gives_two_located_junk_blocks_that_start_at_the_broken_lines()
    {
        FileAnalysis analysis = FileAnalysis.Analyze("t.ftl", Samples.InvalidSyntax);

        Assert.Equal(2, analysis.Junks.Count);
        Assert.All(analysis.Junks, j => Assert.True(j.Located));
        Assert.StartsWith("broken-unclosed", analysis.Document.GetRange(analysis.Junks[0].StartLine, analysis.Junks[0].EndLine));
        Assert.StartsWith("= value without identifier", analysis.Document.GetRange(analysis.Junks[1].StartLine, analysis.Junks[1].EndLine));
        Assert.Equal(new[] { "valid-before", "valid-after" }, analysis.AllKeys);
    }

    [Fact]
    public void Junk_blocks_do_not_overlap_valid_entries()
    {
        FileAnalysis analysis = FileAnalysis.Analyze("t.ftl", Samples.InvalidSyntax);
        foreach (AnalyzedJunk junk in analysis.Junks)
        {
            foreach (AnalyzedEntry entry in analysis.LocatedEntries)
            {
                bool overlap = junk.StartLine <= entry.EndLine && entry.StartLine <= junk.EndLine;
                Assert.False(overlap, $"Junk {junk.StartLine}-{junk.EndLine} перетинається із записом {entry.Key} {entry.StartLine}-{entry.EndLine}");
            }
        }
    }

    [Fact]
    public void Entry_bounds_include_attributes_and_leading_comment_is_detected()
    {
        FileAnalysis analysis = FileAnalysis.Analyze("t.ftl", Samples.InvalidSyntax);
        AnalyzedEntry before = analysis.LocatedEntries.Single(e => e.Key == "valid-before");
        AnalyzedEntry after = analysis.LocatedEntries.Single(e => e.Key == "valid-after");
        Assert.Equal((2, 2, 1), (before.StartLine, before.EndLine, before.LeadingCommentStartLine));
        Assert.Equal((11, 11, 10), (after.StartLine, after.EndLine, after.LeadingCommentStartLine));
    }

    [Fact]
    public void Multiline_entry_with_attributes_is_one_block()
    {
        FileAnalysis analysis = FileAnalysis.Analyze("t.ftl", "m = Value\n    .a = A\n    .b = B\n\nn = N\n");
        AnalyzedEntry m = analysis.LocatedEntries.Single(e => e.Key == "m");
        AnalyzedEntry n = analysis.LocatedEntries.Single(e => e.Key == "n");
        Assert.Equal((1, 3), (m.StartLine, m.EndLine));
        Assert.Equal((5, 5), (n.StartLine, n.EndLine));
    }

    [Fact]
    public void Term_key_has_leading_dash()
    {
        FileAnalysis analysis = FileAnalysis.Analyze("t.ftl", "-brand = Brand\nmsg = { -brand }\n");
        Assert.Equal(new[] { "-brand", "msg" }, analysis.AllKeys);
    }

    [Fact]
    public void Malformed_hash_comment_is_not_a_syntax_error()
    {
        FileAnalysis analysis = FileAnalysis.Analyze("t.ftl", "#job-name = Lawyer\nok = x\n");
        Assert.Empty(analysis.Junks);
        Assert.Equal(new[] { "ok" }, analysis.AllKeys);
    }

    [Fact]
    public void Crlf_text_gives_the_same_lines_as_lf()
    {
        FileAnalysis analysis = FileAnalysis.Analyze("t.ftl", "a = 1\r\nb = 2\r\n");
        Assert.Equal((1, 1), (analysis.LocatedEntries[0].StartLine, analysis.LocatedEntries[0].EndLine));
        Assert.Equal((2, 2), (analysis.LocatedEntries[1].StartLine, analysis.LocatedEntries[1].EndLine));
    }

    [Fact]
    public void Verify_accepts_the_untouched_text_and_rejects_a_lost_entry()
    {
        FileAnalysis before = FileAnalysis.Analyze("t.ftl", Samples.InvalidSyntax);

        Assert.Null(FtlFileCleaner.Verify("t.ftl", Samples.InvalidSyntax, before, new List<string>(), 0));

        string lostEntry = Samples.InvalidSyntax.Replace("valid-after = I am fine too.\n", string.Empty);
        string? problem = FtlFileCleaner.Verify("t.ftl", lostEntry, before, new List<string>(), 0);
        Assert.NotNull(problem);
        Assert.Contains("valid-after", problem);
    }

    [Fact]
    public void Verify_rejects_text_where_syntax_errors_remain()
    {
        FileAnalysis before = FileAnalysis.Analyze("t.ftl", Samples.InvalidSyntax);
        string? problem = FtlFileCleaner.Verify("t.ftl", Samples.InvalidSyntax, before, new List<string>(), before.Junks.Count);
        Assert.NotNull(problem);
        Assert.Contains("синтаксичних", problem);
    }
}
