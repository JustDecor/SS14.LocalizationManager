using Localization.Database.Entities;
using Localization.Manager.Translation;

namespace Localization.Database.Translation;

/// <summary>
/// Збирає <see cref="EntryOverlay"/> із даних БД: чинне рішення, активні пропозиції користувачів, наявність відкритого
/// голосування. Чиста функція (без доступу до БД), тому перевіряється без EF Core.
/// </summary>
public static class EntryOverlayBuilder
{
    public static EntryOverlay Build(
        LocalizationEntry entry,
        TranslationDecisionEntity? decision,
        IEnumerable<TranslationProposal> proposals,
        bool hasActiveVoting,
        IReadOnlyCollection<string>? rejectedCandidateIds = null,
        DateTimeOffset? lastShownAt = null)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(proposals);

        List<TranslationProposal> own = proposals.Where(p => p.Status != ProposalStatus.Superseded).ToList();
        IReadOnlyList<CandidateInfo> userCandidates = ProposalMapper.ToCandidates(own, entry.SourceHash);

        // Скасоване рішення (Revoke) не є чинним затвердженням.
        TranslationDecisionEntity? effective = decision is not null
            && !string.Equals(decision.Kind, DecisionKind.Revoke.ToString(), StringComparison.Ordinal)
            ? decision
            : null;

        // Зміна стану — найпізніша з: рішення, нова пропозиція (мінімум MinValue = «не відомо»).
        DateTimeOffset changed = new[]
        {
            decision?.DecidedAt ?? DateTimeOffset.MinValue,
            own.Select(p => p.CreatedAt).DefaultIfEmpty(DateTimeOffset.MinValue).Max(),
        }.Max();

        return new EntryOverlay(
            Approval: effective is null ? null : new ApprovalInfo(effective.CandidateId, effective.Text, effective.SourceHash),
            ExtraCandidates: userCandidates,
            HasActiveVoting: hasActiveVoting,
            SourceChangedNeedsReview: effective is not null
                && !string.Equals(effective.SourceHash, entry.SourceHash, StringComparison.Ordinal),
            LastShownAt: lastShownAt,
            StateChangedAt: changed == DateTimeOffset.MinValue ? null : changed,
            RejectedCandidateIds: rejectedCandidateIds);
    }
}
