using Localization.DiscordBot.Services;
using Localization.Manager.Points;
using Localization.Manager.Reporting;
using Localization.Manager.Voting;

namespace Localization.DiscordBot.Tests;

public class TranslatorRoleTests
{
    private static readonly ulong[] NoRoles = Array.Empty<ulong>();

    [Fact]
    public void Options_parse_translator_roles_points_file_and_preset()
    {
        var o = Env.Valid(
            ("TRANSLATOR_ROLE_IDS", "300, 301"),
            ("POINTS_FILE", "/tmp/points.json"),
            ("COMMUNITY_PRESET", "large"));

        Assert.Equal(new ulong[] { 300, 301 }, o.TranslatorRoleIds.OrderBy(x => x));
        Assert.Equal("/tmp/points.json", o.PointsFile);
        Assert.Equal("large", o.CommunityPreset);
    }

    [Fact]
    public void Invalid_translator_role_or_preset_fails()
    {
        var ex = Assert.Throws<Localization.DiscordBot.Configuration.BotConfigurationException>(() =>
            Env.Valid(("TRANSLATOR_ROLE_IDS", "abc")));
        Assert.Contains(ex.Errors, e => e.Contains("TRANSLATOR_ROLE_IDS"));

        var ex2 = Assert.Throws<Localization.DiscordBot.Configuration.BotConfigurationException>(() =>
            Env.Valid(("COMMUNITY_PRESET", "huge")));
        Assert.Contains(ex2.Errors, e => e.Contains("COMMUNITY_PRESET"));
    }

    [Fact]
    public void Feature_disabled_when_no_translator_roles_are_configured()
    {
        var access = new AccessPolicy(Env.Valid());
        Assert.False(access.TranslatorRoleEnabled);
        Assert.True(access.CanProposeTranslations(1, NoRoles));
    }

    [Fact]
    public void Proposals_are_restricted_to_translators_and_admins()
    {
        var access = new AccessPolicy(Env.Valid(("TRANSLATOR_ROLE_IDS", "300")));
        Assert.True(access.TranslatorRoleEnabled);
        Assert.False(access.CanProposeTranslations(1, NoRoles));
        Assert.False(access.CanProposeTranslations(1, new ulong[] { 301 }));
        Assert.True(access.CanProposeTranslations(1, new ulong[] { 300 }));
        Assert.True(access.CanProposeTranslations(7, NoRoles)); // адмін за user ID
        Assert.Equal(300UL, access.TranslatorRoleToGrant);
    }

    [Fact]
    public void WithVoterWeights_fixes_translators_and_admins_as_full_weight()
    {
        var o = Env.Valid(("TRANSLATOR_ROLE_IDS", "300"));
        VotePolicy weighted = o.WithVoterWeights(new VotePolicy());

        Assert.Equal(0.5m, weighted.DefaultVoterWeight);
        Assert.Contains("300", weighted.FullWeightRoleIds);
        Assert.Contains("100", weighted.FullWeightRoleIds); // адмін-роль
        Assert.Contains("7", weighted.FullWeightRoleIds); // адмін-користувач
        Assert.Equal(1m, weighted.WeightFor(new[] { "300" }));
        Assert.Equal(0.5m, weighted.WeightFor(new[] { "other" }));

        VotePolicy untouched = Env.Valid().WithVoterWeights(new VotePolicy());
        Assert.Empty(untouched.FullWeightRoleIds);
        Assert.Equal(1m, untouched.WeightFor(Array.Empty<string>()));
    }

    [Fact]
    public void Preset_applies_to_policy()
    {
        var o = Env.Valid(("COMMUNITY_PRESET", "small"));
        VotePolicy p = o.ApplyCommunityPreset(new VotePolicy());
        Assert.Equal(2, p.MinVoters);
        Assert.Equal(50m, p.ApprovalPercent);
    }
}

public class TranslatorOnboardingTests
{
    [Fact]
    public void Quiz_requires_correct_answers_and_consent()
    {
        var onboarding = new TranslatorOnboarding();
        const ulong user = 42;

        (int index, QuizQuestion first) = onboarding.Start(user);
        Assert.Equal(0, index);

        QuizStep wrong = onboarding.Answer(user, (first.CorrectIndex + 1) % first.Options.Count);
        Assert.Equal(QuizVerdict.Failed, wrong.Verdict);
        Assert.False(onboarding.HasPendingConsent(user));

        onboarding.Start(user);
        for (int q = 0; q < TranslatorOnboarding.TotalQuestions; q++)
        {
            QuizStep step = onboarding.Answer(user, TranslatorOnboarding.Question(q).CorrectIndex);
            if (q < TranslatorOnboarding.TotalQuestions - 1)
            {
                Assert.Equal(QuizVerdict.NextQuestion, step.Verdict);
            }
            else
            {
                Assert.Equal(QuizVerdict.Passed, step.Verdict);
            }
        }

        Assert.True(onboarding.HasPendingConsent(user));
        Assert.True(onboarding.TryConsumeConsent(user));
        Assert.False(onboarding.TryConsumeConsent(user));
    }
}

public class PointsLedgerTests
{
    [Fact]
    public void Awarded_points_are_counted_and_sorted()
    {
        var ledger = new PointsLedger();
        ledger.AwardVote("1");
        ledger.AwardVote("1");
        ledger.AwardVote("2");
        ledger.AwardApprovedProposal("2");

        var top = ledger.Top();
        Assert.Equal("2", top[0].UserId);
        Assert.Equal(6, top[0].Points);
        Assert.Equal(1, top[0].Votes);
        Assert.Equal(1, top[0].ApprovedProposals);
        Assert.Equal(2, top[1].Points);
        Assert.Null(ledger.Get("missing"));
    }

    [Fact]
    public void Ledger_persists_to_file_and_loads_back()
    {
        string path = Path.Combine(Path.GetTempPath(), "points-test-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var first = new PointsLedger(path);
            first.AwardVote("1");
            first.AwardApprovedProposal("1");

            var second = new PointsLedger(path);
            PointsEntry? entry = second.Get("1");
            Assert.NotNull(entry);
            Assert.Equal(6, entry!.Points);
            Assert.Equal(1, entry.Votes);
            Assert.Equal(1, entry.ApprovedProposals);
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [Fact]
    public void Weekly_report_includes_top_contributors_block()
    {
        var current = new ProgressSnapshot(DateTimeOffset.UnixEpoch, 10, 4, 3, 2, 1, 40m, null);
        string without = WeeklyReportFormatter.Format(new WeeklyReportData(current, null, 0, 0, ScanOutcome.Unknown));
        Assert.DoesNotContain("Топ активних", without, StringComparison.Ordinal);

        var top = new[] { new PointsEntry("1", 6, 1, 1) };
        string with = WeeklyReportFormatter.Format(new WeeklyReportData(current, null, 0, 0, ScanOutcome.Unknown, top));
        Assert.Contains("Топ активних:", with, StringComparison.Ordinal);
        Assert.Contains("<@1> — 6 балів", with, StringComparison.Ordinal);
    }
}
