using Localization.Manager.Voting;

namespace Localization.Manager.Tests;

public sealed class WeightedVoteTests
{
    private static Poll NewPoll(VotePolicy? policy = null)
    {
        var engine = new VoteEngine();
        return engine.CreatePoll(new CreatePollRequest
        {
            Title = "Weighted",
            CreatedBy = "author",
            Options = new[] { new PollOption("o1", "A"), new PollOption("o2", "B") },
            Policy = policy ?? new VotePolicy { MinVoters = 2, ApprovalPercent = 50m, DurationHours = 24 },
        });
    }

    [Fact]
    public void Voter_without_full_weight_role_gets_half_weight_and_it_changes_the_result()
    {
        var engine = new VoteEngine();
        Poll poll = NewPoll(new VotePolicy
        {
            MinVoters = 2,
            ApprovalPercent = 50m,
            DurationHours = 24,
            FullWeightRoleIds = new[] { "translator" },
            DefaultVoterWeight = 0.5m,
        });

        // Перекладач голосує за o1 (вага 1.0), звичайний учасник — за o2 (вага 0.5).
        Assert.True(engine.Cast(poll, new Voter("t1", new[] { "translator" }), new[] { "o1" }).Success);
        Assert.True(engine.Cast(poll, new Voter("u1", new[] { "guest" }), new[] { "o2" }).Success);

        Assert.Equal(1m, poll.BallotHistory.Single(b => b.VoterId == "t1").Weight);
        Assert.Equal(0.5m, poll.BallotHistory.Single(b => b.VoterId == "u1").Weight);

        VoteResult result = engine.Evaluate(poll);
        Assert.Equal(VoteOutcome.Approved, result.Outcome);
        Assert.Equal("o1", Assert.Single(result.WinnerOptionIds));
        Assert.Equal(1m, result.Tallies.Single(t => t.OptionId == "o1").Weight);
        Assert.Equal(0.5m, result.Tallies.Single(t => t.OptionId == "o2").Weight);
        Assert.Equal(66.7m, result.WinnerPercent);
    }

    [Fact]
    public void Without_full_weight_roles_every_vote_has_weight_one()
    {
        var engine = new VoteEngine();
        Poll poll = NewPoll();

        engine.Cast(poll, new Voter("u1"), new[] { "o1" });
        engine.Cast(poll, new Voter("u2"), new[] { "o2" });

        VoteResult result = engine.Evaluate(poll);
        Assert.All(poll.BallotHistory, b => Assert.Equal(1m, b.Weight));
        Assert.Equal(VoteOutcome.NeedsReview, result.Outcome);
        Assert.Equal(ReviewReason.Tie, result.Reason);
    }

    [Fact]
    public void DefaultVoterWeight_outside_range_fails_validation()
    {
        var policy = new VotePolicy { DefaultVoterWeight = 1.5m };
        Assert.Contains(policy.Validate(), e => e.Contains("DefaultVoterWeight"));
    }

    [Fact]
    public void Community_presets_change_thresholds()
    {
        var basePolicy = new VotePolicy();
        VotePolicy small = CommunityPresets.Apply("small", basePolicy);
        Assert.Equal(2, small.MinVoters);
        Assert.Equal(50m, small.ApprovalPercent);
        Assert.Equal(48, small.DurationHours);

        VotePolicy large = CommunityPresets.Apply("large", basePolicy);
        Assert.Equal(5, large.MinVoters);
        Assert.Equal(60m, large.ApprovalPercent);
        Assert.Equal(72, large.DurationHours);

        Assert.Equal(basePolicy, CommunityPresets.Apply(null, basePolicy));
    }
}
