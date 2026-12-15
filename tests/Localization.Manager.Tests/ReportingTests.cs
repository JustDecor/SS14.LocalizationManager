using Localization.Manager.Reporting;
using Localization.Manager.Translation;

namespace Localization.Manager.Tests;

public class ReportingTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 14, 12, 0, 0, TimeSpan.Zero);

    private static EntryInfo Entry(string key, ApprovedTranslation? approved = null, CandidateInfo[]? candidates = null,
        bool manual = false, bool voting = false) =>
        new(key, Array.Empty<string>(), 5, approved, candidates ?? Array.Empty<CandidateInfo>(), voting, false, manual, null, Now);

    private static CandidateInfo Cand(string id, CandidateOrigin origin = CandidateOrigin.Repository) =>
        new(id, "т", origin, "s", CandidateStatus.Active, true, Now);

    private static ProgressSnapshot Snap(int total, int approved, decimal percent, int review = 0, string? commit = null) =>
        new(Now, total, approved, total - approved - review, 0, review, percent, commit);

    [Fact]
    public void Progress_CountsEveryEntryInExactlyOneCategory()
    {
        var entries = new[]
        {
            Entry("a", approved: new ApprovedTranslation("x", "т", true)),
            Entry("b"),
            Entry("c", candidates: new[] { Cand("1") }),
            Entry("d", candidates: new[] { Cand("2", CandidateOrigin.User) }),
            Entry("e", voting: true),
            Entry("f", approved: new ApprovedTranslation("x", "т", false)),
            Entry("g", manual: true),
        };

        ProgressSnapshot s = ProgressCalculator.Calculate(entries, Now, "abc");

        Assert.Equal(7, s.Total);
        Assert.Equal(1, s.Approved);
        Assert.Equal(1, s.Untranslated);
        Assert.Equal(3, s.WithCandidates);
        Assert.Equal(2, s.NeedsReview);
        Assert.Equal(s.Total, s.Approved + s.Untranslated + s.WithCandidates + s.NeedsReview);
        Assert.Equal(14.3m, s.ProgressPercent);
    }

    [Fact]
    public void Progress_OutdatedApprovalIsNotCounted()
    {
        ProgressSnapshot s = ProgressCalculator.Calculate(
            new[] { Entry("a", approved: new ApprovedTranslation("x", "т", false)) }, Now, null);
        Assert.Equal(0, s.Approved);
        Assert.Equal(0m, s.ProgressPercent);
    }

    [Fact]
    public void Progress_Empty_IsZeroPercent_NoDivisionByZero()
    {
        ProgressSnapshot s = ProgressCalculator.Calculate(Array.Empty<EntryInfo>(), Now, null);
        Assert.Equal(0, s.Total);
        Assert.Equal(0m, s.ProgressPercent);
    }

    [Fact]
    public void Report_MatchesSpecExample()
    {
        var data = new WeeklyReportData(
            Snap(10000, 6740, 67.4m, review: 38, commit: "abc1234def"),
            Snap(10000, 6580, 65.8m),
            NewApprovals: 160, NewProposals: 24, ScanOutcome.Succeeded);

        string expected =
            "Українська локалізація SS14\n\n"
            + "Загальний прогрес: 67.4%\n"
            + "Затверджено: 6 740 / 10 000\n"
            + "За тиждень: +1.6 процентного пункту\n"
            + "Нових затверджень: 160\n"
            + "Нових пропозицій: 24\n"
            + "На перевірці: 38\n\n"
            + "Останнє сканування: успішне\n"
            + "Джерельний commit: abc1234";

        Assert.Equal(expected, WeeklyReportFormatter.Format(data));
    }

    [Fact]
    public void Report_NoPreviousSnapshot_ShowsDash()
    {
        string text = WeeklyReportFormatter.Format(new WeeklyReportData(Snap(10, 1, 10.0m), null, 0, 0, ScanOutcome.Unknown));
        Assert.Contains("За тиждень: —\n", text);
        Assert.Contains("Останнє сканування: невідомо\n", text);
        Assert.Contains("Джерельний commit: —", text);
    }

    [Fact]
    public void Report_NegativeAndZeroDelta()
    {
        string down = WeeklyReportFormatter.Format(new WeeklyReportData(Snap(10, 1, 10.0m), Snap(10, 2, 10.3m), 0, 0, ScanOutcome.Failed));
        Assert.Contains("За тиждень: -0.3 процентного пункту", down);
        Assert.Contains("Останнє сканування: невдале", down);

        string same = WeeklyReportFormatter.Format(new WeeklyReportData(Snap(10, 1, 10.0m), Snap(10, 1, 10.0m), 0, 0, ScanOutcome.Succeeded));
        Assert.Contains("За тиждень: 0.0 процентного пункту", same);
    }
}
