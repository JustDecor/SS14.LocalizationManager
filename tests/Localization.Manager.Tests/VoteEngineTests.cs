using Localization.Manager.Voting;

namespace Localization.Manager.Tests;

/// <summary>Сценарії правил за замовчуванням (мін. 2, 60%).</summary>
public class SpecThresholdTests
{
    private static VoteResult Run(int forA, int forB)
    {
        var f = new Fixture();
        var poll = f.NewPoll();
        f.Votes(poll, "o1", forA, "a");
        f.Votes(poll, "o2", forB, "b");
        return f.Engine.Close(poll);
    }

    [Fact]
    public void OneVote_NoQuorum_NeedsReview()
    {
        var r = Run(1, 0);
        Assert.Equal(VoteOutcome.NeedsReview, r.Outcome);
        Assert.Equal(ReviewReason.QuorumNotMet, r.Reason);
        Assert.Empty(r.WinnerOptionIds);
    }

    [Fact]
    public void TwoZero_Approved()
    {
        var r = Run(2, 0);
        Assert.Equal(VoteOutcome.Approved, r.Outcome);
        Assert.Equal(new[] { "o1" }, r.WinnerOptionIds);
    }

    [Fact]
    public void OneOne_Tie_NeedsReview()
    {
        var r = Run(1, 1);
        Assert.Equal(VoteOutcome.NeedsReview, r.Outcome);
        Assert.Equal(ReviewReason.Tie, r.Reason);
    }

    [Fact]
    public void TwoOne_Approved_66_7()
    {
        var r = Run(2, 1);
        Assert.Equal(VoteOutcome.Approved, r.Outcome);
        Assert.Equal(66.7m, r.WinnerPercent);
    }

    [Fact]
    public void TwoTwo_NotApproved()
    {
        var r = Run(2, 2);
        Assert.Equal(VoteOutcome.NeedsReview, r.Outcome);
    }

    [Fact]
    public void ThreeTwo_ExactlySixtyPercent_Approved()
    {
        var r = Run(3, 2);
        Assert.Equal(VoteOutcome.Approved, r.Outcome);
        Assert.Equal(60.0m, r.WinnerPercent);
    }

    [Fact]
    public void SingleLeader_ButBelowThreshold_NeedsReview()
    {
        // 3 з 6 → 50%: перше місце єдине (3 проти 2 і 1), але поріг 60% не пройдено.
        var f = new Fixture();
        var poll = f.NewPoll(optionCount: 3);
        f.Votes(poll, "o1", 3, "a");
        f.Votes(poll, "o2", 2, "b");
        f.Votes(poll, "o3", 1, "c");
        var r = f.Engine.Close(poll);
        Assert.Equal(VoteOutcome.NeedsReview, r.Outcome);
        Assert.Equal(ReviewReason.ThresholdNotMet, r.Reason);
    }

    [Fact]
    public void NoVotes_NeedsReview_NotRejected()
    {
        var r = Run(0, 0);
        Assert.Equal(VoteOutcome.NeedsReview, r.Outcome);
        Assert.Equal(ReviewReason.NoVotes, r.Reason);
    }
}

public class BallotTests
{
    [Fact]
    public void ChangingVote_KeepsSingleCurrentVote_AndHistory()
    {
        var f = new Fixture();
        var poll = f.NewPoll();

        Assert.Equal(CastStatus.Accepted, f.Vote(poll, "u1", "o1").Status);
        Assert.Equal(CastStatus.Changed, f.Vote(poll, "u1", "o2").Status);

        var r = f.Engine.Evaluate(poll);
        Assert.Equal(1, r.VoterCount);
        Assert.Equal(1, r.Tallies.Single(t => t.OptionId == "o2").Votes);
        Assert.Equal(0, r.Tallies.Single(t => t.OptionId == "o1").Votes);
        Assert.Equal(2, poll.BallotHistory.Count);
        Assert.Equal(new[] { "o2" }, f.Engine.GetSelection(poll, "u1"));
    }

    [Fact]
    public void SameSelectionAgain_IsUnchanged_AndNotRecorded()
    {
        var f = new Fixture();
        var poll = f.NewPoll();
        f.Vote(poll, "u1", "o1");
        Assert.Equal(CastStatus.Unchanged, f.Vote(poll, "u1", "o1").Status);
        Assert.Single(poll.BallotHistory);
    }

    [Fact]
    public void ChangeNotAllowed_RejectsChange()
    {
        var f = new Fixture();
        var poll = f.NewPoll(new VotePolicy { AllowChangeVote = false });
        f.Vote(poll, "u1", "o1");
        var r = f.Vote(poll, "u1", "o2");
        Assert.Equal(CastStatus.ChangeNotAllowed, r.Status);
        Assert.Equal(new[] { "o1" }, r.CurrentSelection);
    }

    [Fact]
    public void UnknownOption_Rejected()
    {
        var f = new Fixture();
        var poll = f.NewPoll();
        Assert.Equal(CastStatus.UnknownOption, f.Vote(poll, "u1", "nope").Status);
    }

    [Fact]
    public void EmptySelection_Rejected()
    {
        var f = new Fixture();
        var poll = f.NewPoll();
        Assert.Equal(CastStatus.NoOptionsSelected, f.Vote(poll, "u1").Status);
    }

    [Fact]
    public void SingleChoice_RejectsTwoOptions()
    {
        var f = new Fixture();
        var poll = f.NewPoll();
        Assert.Equal(CastStatus.TooManyChoices, f.Vote(poll, "u1", "o1", "o2").Status);
    }

    [Fact]
    public void AuthorCannotVote_WhenDisabled()
    {
        var f = new Fixture();
        var poll = f.NewPoll(new VotePolicy { AuthorCanVote = false }, author: "boss");
        Assert.Equal(CastStatus.AuthorNotAllowed, f.Vote(poll, "boss", "o1").Status);
        Assert.True(f.Vote(poll, "other", "o1").Success);
    }

    [Fact]
    public void EligibleGroups_Enforced()
    {
        var f = new Fixture();
        var poll = f.NewPoll(new VotePolicy { EligibleGroups = new[] { "role-translator" } });

        Assert.Equal(CastStatus.NotEligible, f.Engine.Cast(poll, new Voter("u1"), new[] { "o1" }).Status);
        Assert.Equal(CastStatus.NotEligible,
            f.Engine.Cast(poll, new Voter("u2", new[] { "role-other" }), new[] { "o1" }).Status);
        Assert.True(f.Engine.Cast(poll, new Voter("u3", new[] { "role-translator" }), new[] { "o1" }).Success);
    }

    [Fact]
    public void DuplicateOptionIds_InOneCast_CountOnce()
    {
        var f = new Fixture();
        var poll = f.NewPoll(new VotePolicy { Mode = SelectionMode.MultiChoice, MaxChoicesPerVoter = 2 });
        var r = f.Vote(poll, "u1", "o1", "o1");
        Assert.True(r.Success);
        Assert.Equal(1, f.Engine.Evaluate(poll).Tallies.Single(t => t.OptionId == "o1").Votes);
    }
}

public class LifecycleTests
{
    [Fact]
    public void CastAfterDeadline_Rejected_EvenBeforeClose()
    {
        var f = new Fixture();
        var poll = f.NewPoll(new VotePolicy { DurationHours = 1 });
        f.Time.Advance(TimeSpan.FromHours(1));
        Assert.Equal(CastStatus.PollClosed, f.Vote(poll, "u1", "o1").Status);
    }

    [Fact]
    public void CloseIfExpired_OnlyAfterDeadline()
    {
        var f = new Fixture();
        var poll = f.NewPoll(new VotePolicy { DurationHours = 2 });

        Assert.Null(f.Engine.CloseIfExpired(poll));
        Assert.Equal(PollStatus.Open, poll.Status);

        f.Time.Advance(TimeSpan.FromHours(2));
        var r = f.Engine.CloseIfExpired(poll);
        Assert.NotNull(r);
        Assert.Equal(PollStatus.Closed, poll.Status);
        Assert.Equal(ReviewReason.NoVotes, r!.Reason);
    }

    [Fact]
    public void Close_IsIdempotent()
    {
        var f = new Fixture();
        var poll = f.NewPoll();
        f.Votes(poll, "o1", 2, "a");
        var first = f.Engine.Close(poll);
        f.Time.Advance(TimeSpan.FromDays(1));
        var second = f.Engine.Close(poll);
        Assert.Same(first, second);
        Assert.Single(poll.ResultHistory);
    }

    [Fact]
    public void FutureOpensAt_RejectsEarlyVotes()
    {
        var f = new Fixture();
        var poll = f.Engine.CreatePoll(new CreatePollRequest
        {
            Title = "Later",
            CreatedBy = "a",
            Options = TemplateCatalog.OptionsFromLabels(new[] { "A", "B" }),
            Policy = new VotePolicy(),
            OpensAt = f.Time.GetUtcNow().AddHours(1),
        });
        Assert.Equal(CastStatus.NotYetOpen, f.Vote(poll, "u1", "o1").Status);
        f.Time.Advance(TimeSpan.FromHours(1));
        Assert.True(f.Vote(poll, "u1", "o1").Success);
    }

    [Fact]
    public void AdminOverride_KeepsBallots_AndAddsResultHistory()
    {
        var f = new Fixture();
        var poll = f.NewPoll();
        f.Vote(poll, "u1", "o1");
        var auto = f.Engine.Close(poll); // 1 голос → NeedsReview

        var over = f.Engine.AdminOverride(poll, "admin-1", new[] { "o2" }, "ручне рішення");

        Assert.Equal(VoteOutcome.NeedsReview, auto.Outcome);
        Assert.True(over.IsAdminOverride);
        Assert.Equal("admin-1", over.OverrideBy);
        Assert.Equal(new[] { "o2" }, over.WinnerOptionIds);
        Assert.Single(poll.BallotHistory);
        Assert.Equal(2, poll.ResultHistory.Count);
        Assert.Same(over, poll.Result);
    }

    [Fact]
    public void AdminOverride_OnOpenPoll_ClosesIt()
    {
        var f = new Fixture();
        var poll = f.NewPoll();
        f.Engine.AdminOverride(poll, "admin", new[] { "o1" }, null);
        Assert.Equal(PollStatus.Closed, poll.Status);
    }

    [Fact]
    public void AdminOverride_UnknownOption_Throws()
    {
        var f = new Fixture();
        var poll = f.NewPoll();
        Assert.Throws<ArgumentException>(() => f.Engine.AdminOverride(poll, "admin", new[] { "zzz" }, null));
    }

    [Fact]
    public void Policy_IsSnapshot_UnaffectedByLaterTemplateChanges()
    {
        var f = new Fixture();
        var catalog = new TemplateCatalog();
        var poll = f.Engine.CreatePoll(catalog.BuildRequest("yes-no", "Q", "author"));
        var before = poll.Policy;

        catalog.Set(new PollTemplate
        {
            Name = "yes-no",
            Description = "змінено",
            DefaultOptions = new[] { "Так", "Ні" },
            Policy = new VotePolicy { MinVoters = 10, ApprovalPercent = 99m, DurationHours = 1 },
        });

        Assert.Equal(before, poll.Policy);
        Assert.Equal(2, poll.Policy.MinVoters);
        Assert.Equal(60m, poll.Policy.ApprovalPercent);
    }

    [Fact]
    public void MutatingSourceEligibleGroups_DoesNotAffectPoll()
    {
        var f = new Fixture();
        var groups = new List<string> { "a" };
        var poll = f.NewPoll(new VotePolicy { EligibleGroups = groups });
        groups.Add("b");
        Assert.Single(poll.Policy.EligibleGroups);
    }
}

public class MultiChoiceTests
{
    private static VotePolicy Multi(decimal percent, int max = 2, int minVoters = 2) => new()
    {
        Mode = SelectionMode.MultiChoice,
        MaxChoicesPerVoter = max,
        Resolution = ResolutionMode.AllAboveThreshold,
        ApprovalPercent = percent,
        MinVoters = minVoters,
    };

    [Fact]
    public void TooManyChoices_Rejected()
    {
        var f = new Fixture();
        var poll = f.NewPoll(Multi(50m, max: 2), optionCount: 4);
        Assert.Equal(CastStatus.TooManyChoices, f.Vote(poll, "u1", "o1", "o2", "o3").Status);
    }

    [Fact]
    public void AllAboveThreshold_ReturnsEveryQualifyingOption()
    {
        var f = new Fixture();
        var poll = f.NewPoll(Multi(50m, max: 2), optionCount: 3);
        f.Vote(poll, "u1", "o1", "o2");
        f.Vote(poll, "u2", "o1", "o3");
        f.Vote(poll, "u3", "o1", "o2");
        f.Vote(poll, "u4", "o3");

        var r = f.Engine.Close(poll); // o1=3/4, o2=2/4, o3=2/4 → усі ≥50%
        Assert.Equal(VoteOutcome.Approved, r.Outcome);
        Assert.Equal(new[] { "o1", "o2", "o3" }.OrderBy(x => x), r.WinnerOptionIds.OrderBy(x => x));
    }

    [Fact]
    public void AllAboveThreshold_NoneQualify_NeedsReview()
    {
        var f = new Fixture();
        var poll = f.NewPoll(Multi(80m, max: 1), optionCount: 3);
        f.Vote(poll, "u1", "o1");
        f.Vote(poll, "u2", "o2");
        f.Vote(poll, "u3", "o3");
        var r = f.Engine.Close(poll);
        Assert.Equal(VoteOutcome.NeedsReview, r.Outcome);
        Assert.Equal(ReviewReason.ThresholdNotMet, r.Reason);
    }

    [Fact]
    public void MaxChoicesAboveOptionCount_FailsValidation()
    {
        var f = new Fixture();
        Assert.Throws<PollValidationException>(() => f.NewPoll(Multi(50m, max: 5), optionCount: 3));
    }
}

public class CreationValidationTests
{
    private static CreatePollRequest Req(Action<List<PollOption>>? mutate = null, VotePolicy? policy = null,
        string title = "T")
    {
        var options = new List<PollOption> { new("o1", "A"), new("o2", "B") };
        mutate?.Invoke(options);
        return new CreatePollRequest
        {
            Title = title, CreatedBy = "a", Options = options, Policy = policy ?? new VotePolicy(),
        };
    }

    [Fact]
    public void FewerThanTwoOptions_Throws()
    {
        var e = new VoteEngine();
        Assert.Throws<PollValidationException>(() => e.CreatePoll(Req(o => o.RemoveAt(1))));
    }

    [Fact]
    public void DuplicateOptionIds_Throws()
    {
        var e = new VoteEngine();
        Assert.Throws<PollValidationException>(() => e.CreatePoll(Req(o => o.Add(new PollOption("o1", "dup")))));
    }

    [Fact]
    public void EmptyTitle_Throws()
    {
        var e = new VoteEngine();
        Assert.Throws<PollValidationException>(() => e.CreatePoll(Req(title: "  ")));
    }

    [Theory]
    [InlineData(0, 60.0, 48.0)]
    [InlineData(2, 0.0, 48.0)]
    [InlineData(2, 101.0, 48.0)]
    [InlineData(2, 60.0, 0.0)]
    [InlineData(2, 60.0, -1.0)]
    public void InvalidPolicy_Throws(int minVoters, double approval, double hours)
    {
        var e = new VoteEngine();
        var policy = new VotePolicy { MinVoters = minVoters, ApprovalPercent = (decimal)approval, DurationHours = hours };
        Assert.Throws<PollValidationException>(() => e.CreatePoll(Req(policy: policy)));
    }

    [Fact]
    public void ClosesAt_IsOpensAtPlusDuration()
    {
        var f = new Fixture();
        var poll = f.NewPoll(new VotePolicy { DurationHours = 0.5 });
        Assert.Equal(TimeSpan.FromMinutes(30), poll.ClosesAt - poll.OpensAt);
    }
}

public class RegistryTests
{
    [Fact]
    public void SecondOpenPoll_ForSameSubject_Conflicts()
    {
        var f = new Fixture();
        var reg = new PollRegistry(f.Engine);
        var catalog = new TemplateCatalog();

        reg.Create(catalog.BuildRequest("yes-no", "Q1", "a", subjectKey: "Message:item-name"));
        Assert.Throws<PollConflictException>(() =>
            reg.Create(catalog.BuildRequest("yes-no", "Q2", "a", subjectKey: "Message:item-name")));
    }

    [Fact]
    public void SubjectIsFree_AfterClose()
    {
        var f = new Fixture();
        var reg = new PollRegistry(f.Engine);
        var catalog = new TemplateCatalog();

        var first = reg.Create(catalog.BuildRequest("yes-no", "Q1", "a", subjectKey: "k"));
        f.Engine.Close(first);
        reg.Create(catalog.BuildRequest("yes-no", "Q2", "a", subjectKey: "k"));
    }

    [Fact]
    public void MaxActivePolls_Enforced()
    {
        var f = new Fixture();
        var reg = new PollRegistry(f.Engine, maxActivePolls: 2);
        var catalog = new TemplateCatalog();

        reg.Create(catalog.BuildRequest("yes-no", "1", "a"));
        reg.Create(catalog.BuildRequest("yes-no", "2", "a"));
        Assert.Throws<PollConflictException>(() => reg.Create(catalog.BuildRequest("yes-no", "3", "a")));
    }

    [Fact]
    public void CloseExpired_ClosesOnlyExpired()
    {
        var f = new Fixture();
        var reg = new PollRegistry(f.Engine);
        var catalog = new TemplateCatalog();

        reg.Create(catalog.BuildRequest("plurality", "short", "a", new[] { "A", "B" })); // 24h
        reg.Create(catalog.BuildRequest("yes-no", "long", "a"));     // 48h

        f.Time.Advance(TimeSpan.FromHours(25));
        var closed = reg.CloseExpired();

        Assert.Single(closed);
        Assert.Equal("short", closed[0].Poll.Title);
        Assert.Single(reg.OpenPolls());
    }

    [Fact]
    public void FindByShortId_Works()
    {
        var f = new Fixture();
        var reg = new PollRegistry(f.Engine);
        var poll = reg.Create(new TemplateCatalog().BuildRequest("yes-no", "Q", "a"));
        Assert.Same(poll, reg.FindByShortId(poll.ShortId.ToUpperInvariant()));
        Assert.Null(reg.FindByShortId("zzzzzzzz"));
    }
}

public class TemplateTests
{
    [Fact]
    public void AllBuiltInTemplates_AreValid()
    {
        foreach (var t in TemplateCatalog.BuiltIn)
            Assert.Empty(TemplateCatalog.ValidateTemplate(t));
    }

    [Fact]
    public void TranslationApproval_MatchesSpecDefaults()
    {
        Assert.True(new TemplateCatalog().TryGet("translation-approval", out var t));
        Assert.Equal(2, t.Policy.MinVoters);
        Assert.Equal(60m, t.Policy.ApprovalPercent);
        Assert.Equal(48, t.Policy.DurationHours);
        Assert.True(t.Policy.AllowChangeVote);
    }

    [Fact]
    public void Overrides_ApplyOnTopOfTemplate()
    {
        var catalog = new TemplateCatalog();
        var req = catalog.BuildRequest("yes-no", "Q", "a",
            overrides: new PolicyOverrides(MinVoters: 5, DurationHours: 6));
        Assert.Equal(5, req.Policy.MinVoters);
        Assert.Equal(6, req.Policy.DurationHours);
        Assert.Equal(60m, req.Policy.ApprovalPercent); // не перекрито
    }

    [Fact]
    public void CustomOptions_OverrideDefaults()
    {
        var req = new TemplateCatalog().BuildRequest("yes-no", "Q", "a", new[] { "X", "Y", "Z" });
        Assert.Equal(3, req.Options.Count);
        Assert.Equal("Z", req.Options[2].Label);
    }

    [Fact]
    public void TemplateWithoutDefaultOptions_AndNoCustom_FailsOnCreate()
    {
        var f = new Fixture();
        var req = new TemplateCatalog().BuildRequest("plurality", "Q", "a");
        Assert.Throws<PollValidationException>(() => f.Engine.CreatePoll(req));
    }

    [Fact]
    public void UnknownTemplate_Throws()
    {
        Assert.Throws<KeyNotFoundException>(() => new TemplateCatalog().BuildRequest("nope", "Q", "a"));
    }

    [Fact]
    public void Json_RoundTrip_PreservesPolicy()
    {
        var source = new TemplateCatalog();
        source.Set(new PollTemplate
        {
            Name = "custom-one",
            Description = "тест",
            DefaultOptions = new[] { "A", "B", "C" },
            Policy = new VotePolicy
            {
                Mode = SelectionMode.MultiChoice,
                MaxChoicesPerVoter = 2,
                Resolution = ResolutionMode.AllAboveThreshold,
                MinVoters = 4,
                ApprovalPercent = 33.5m,
                DurationHours = 12.5,
                AllowChangeVote = false,
                EligibleGroups = new[] { "role-1" },
            },
        });

        var json = source.ToJson();
        var target = new TemplateCatalog(includeBuiltIn: false);
        target.LoadJson(json);

        Assert.True(target.TryGet("custom-one", out var loaded));
        var p = loaded.Policy;
        Assert.Equal(SelectionMode.MultiChoice, p.Mode);
        Assert.Equal(2, p.MaxChoicesPerVoter);
        Assert.Equal(ResolutionMode.AllAboveThreshold, p.Resolution);
        Assert.Equal(4, p.MinVoters);
        Assert.Equal(33.5m, p.ApprovalPercent);
        Assert.Equal(12.5, p.DurationHours);
        Assert.False(p.AllowChangeVote);
        Assert.Equal(new[] { "role-1" }, p.EligibleGroups);
        Assert.Equal(new[] { "A", "B", "C" }, loaded.DefaultOptions);
        Assert.Contains("\"MultiChoice\"", json); // enum як рядок, зручно редагувати вручну
    }

    [Fact]
    public void InvalidTemplateJson_IsRejected_AndNothingLoaded()
    {
        var catalog = new TemplateCatalog(includeBuiltIn: false);
        const string json = """
            [
              { "name": "good-one", "policy": { "minVoters": 2, "approvalPercent": 60, "durationHours": 1 } },
              { "name": "Bad Name!", "policy": { "minVoters": 0 } }
            ]
            """;
        Assert.Throws<PollValidationException>(() => catalog.LoadJson(json));
        Assert.Empty(catalog.Names);
    }

    [Fact]
    public void SetTemplate_WithBadName_Throws()
    {
        Assert.Throws<PollValidationException>(() =>
            new TemplateCatalog().Set(new PollTemplate { Name = "UPPER", Policy = new VotePolicy() }));
    }
}
