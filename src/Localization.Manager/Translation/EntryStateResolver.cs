namespace Localization.Manager.Translation;

/// <summary>Визначає стан запису за його даними.</summary>
public static class EntryStateResolver
{
    public static EntryState Resolve(EntryInfo entry)
    {
        ArgumentNullException.ThrowIfNull(entry);

        if (entry.HasActiveVoting)
        {
            return EntryState.Voting;
        }

        if (entry.Approved is not null)
        {
            return entry.Approved.IsCurrent ? EntryState.Approved : EntryState.Outdated;
        }

        if (entry.NeedsManualReview)
        {
            return EntryState.NeedsReview;
        }

        List<CandidateInfo> active = entry.Candidates.Where(c => c.Status == CandidateStatus.Active).ToList();
        if (active.Any(c => c.Origin is CandidateOrigin.User or CandidateOrigin.Admin))
        {
            return EntryState.Proposed;
        }

        if (active.Any(c => c.IsSuitable))
        {
            return EntryState.CandidatesAvailable;
        }

        return EntryState.Untranslated;
    }
}
