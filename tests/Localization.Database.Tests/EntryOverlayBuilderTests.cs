using Localization.Core.Enums;
using Localization.Database.Entities;
using Localization.Database.Translation;
using Localization.Manager.Translation;

namespace Localization.Database.Tests;

public class EntryOverlayBuilderTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 14, 12, 0, 0, TimeSpan.Zero);

    private static LocalizationEntry Entry(string hash = "H1") => new()
    {
        EntryKey = "Message:a", EntryKind = EntryKind.Message, FluentId = "a", SourceText = "A", SourceHash = hash,
        CreatedAt = T0, UpdatedAt = T0,
    };

    private static TranslationProposal Proposal(string id, string hash, ProposalStatus status, DateTimeOffset at) =>
        new(id, "Message:a", "Привіт " + id, hash, "42", status, at, Array.Empty<string>());

    [Fact]
    public void Build_Empty_HasNoApprovalNoCandidatesNoStateChange()
    {
        EntryOverlay overlay = EntryOverlayBuilder.Build(Entry(), null, Array.Empty<TranslationProposal>(), false);

        Assert.Null(overlay.Approval);
        Assert.Empty(overlay.ExtraCandidates!);
        Assert.False(overlay.HasActiveVoting);
        Assert.Null(overlay.StateChangedAt);
    }

    [Fact]
    public void Build_DecisionAndProposals_MapApprovalCandidatesAndLatestChange()
    {
        var decision = new TranslationDecisionEntity
        {
            CandidateId = "repo:1", Text = "Готово", SourceHash = "H1", DecidedAt = T0.AddHours(1),
        };
        TranslationProposal[] proposals =
        {
            Proposal("p1", "H1", ProposalStatus.Active, T0.AddHours(3)),
            Proposal("p2", "H1", ProposalStatus.Superseded, T0.AddHours(9)),
        };

        EntryOverlay overlay = EntryOverlayBuilder.Build(Entry(), decision, proposals, true);

        Assert.Equal("Готово", overlay.Approval!.Text);
        Assert.Equal("H1", overlay.Approval.SourceHashAtApproval);
        Assert.Single(overlay.ExtraCandidates!);
        Assert.True(overlay.HasActiveVoting);
        Assert.Equal(T0.AddHours(3), overlay.StateChangedAt);
    }

    [Fact]
    public void Build_ProposalForOldSource_IsNotSuitable()
    {
        EntryOverlay overlay = EntryOverlayBuilder.Build(
            Entry("H2"), null, new[] { Proposal("p1", "H1", ProposalStatus.Active, T0) }, false);

        Assert.False(overlay.ExtraCandidates![0].IsSuitable);
    }
}
