using Localization.Core.Models;
using Localization.FtlReader.Extraction;
using Localization.RepositoryScanner.Matching;

namespace Localization.RepositoryScanner.Tests;

public sealed class MatcherTests
{
    private const string English = """
        a = Hello world
        b = Count: { $n } items
        c = Same
        d = Locked { $n }
        e = Only english
        f = Another text
        g = { $x }
        """;

    private const string Ukrainian = """
        a = Привіт світе
        b = Кількість: { $n } предметів
        c = Same
        d = Закрито { $m }
        f = Another txt
        extra-key = Тільки в них
        """;

    private static FtlScanResult ScanText(string ftl)
    {
        using var repos = new TempRepos();
        repos.AddLocale("x", "loc", "t.ftl", ftl);
        return new FtlScanner().Scan(Path.Combine(repos.Root, "x", "loc"));
    }

    [Fact]
    public void Compares_by_entry_key_and_classifies_candidates()
    {
        SourceComparison c = TranslationMatcher.Compare(ScanText(English), ScanText(Ukrainian));

        Assert.Equal(7, c.SourceUnits);
        Assert.Equal(6, c.CandidateUnits);
        Assert.Equal(5, c.Matched);
        Assert.Equal(2, c.Usable);
        Assert.Equal(1, c.IdenticalToSource);
        Assert.Equal(1, c.NotTranslated);
        Assert.Equal(1, c.WithStructureErrors);
        Assert.Equal(1, c.ExternalOnly);
        Assert.Equal(2, c.MissingInCandidate);
        Assert.Equal("Message:extra-key", Assert.Single(c.ExternalOnlyKeys));
    }

    [Fact]
    public void External_only_keys_are_not_in_matches()
    {
        SourceComparison c = TranslationMatcher.Compare(ScanText(English), ScanText(Ukrainian));
        Assert.DoesNotContain(c.Matches, m => m.EntryKey == "Message:extra-key");
    }

    [Fact]
    public void Same_translation_from_two_sources_stays_separate_per_comparison()
    {
        FtlScanResult en = ScanText(English);
        SourceComparison first = TranslationMatcher.Compare(en, ScanText(Ukrainian));
        SourceComparison second = TranslationMatcher.Compare(en, ScanText(Ukrainian));
        Assert.Equal(first.Usable, second.Usable);
        Assert.Equal(first.Matches.Count, second.Matches.Count);
    }

    [Theory]
    [InlineData("{ $x }", "{ $x }", false, CandidateClassification.Usable)]
    [InlineData("Hello", "Hello", false, CandidateClassification.IdenticalToSource)]
    [InlineData("Hello", "Hallo", false, CandidateClassification.NotTranslated)]
    [InlineData("Hello", "Привіт", false, CandidateClassification.Usable)]
    [InlineData("Hello", "Привіт", true, CandidateClassification.StructureErrors)]
    [InlineData("Hello { $n }", "{ $n } Hello", false, CandidateClassification.NotTranslated)]
    [InlineData("42", "42", false, CandidateClassification.Usable)]
    public void Classify_rules(string source, string candidate, bool structureErrors, CandidateClassification expected)
    {
        Assert.Equal(expected, TranslationMatcher.Classify(source, candidate, structureErrors));
    }

    [Fact]
    public void LiteralText_strips_nested_placeables()
    {
        Assert.Equal("a  b", TranslationMatcher.LiteralText("a { $x { $y } } b"));
    }
}
