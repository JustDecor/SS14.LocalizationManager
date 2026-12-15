using Localization.Manager.Translation;

namespace Localization.Manager.Reporting;

/// <summary>Розрахунок прогресу: затверджені актуальні / поточні одиниці × 100.</summary>
public static class ProgressCalculator
{
    /// <param name="currentEntries">ЛИШЕ записи поточного головного джерела (див. <c>EntryInfoMapper.MapCurrent</c>).</param>
    public static ProgressSnapshot Calculate(IEnumerable<EntryInfo> currentEntries, DateTimeOffset takenAt, string? commitHash)
    {
        ArgumentNullException.ThrowIfNull(currentEntries);

        int total = 0, approved = 0, untranslated = 0, withCandidates = 0, needsReview = 0;
        foreach (EntryInfo entry in currentEntries)
        {
            total++;
            switch (EntryStateResolver.Resolve(entry))
            {
                case EntryState.Approved:
                    approved++;
                    break;
                case EntryState.Untranslated:
                    untranslated++;
                    break;
                case EntryState.CandidatesAvailable:
                case EntryState.Proposed:
                case EntryState.Voting:
                    withCandidates++;
                    break;
                default: // NeedsReview, Outdated
                    needsReview++;
                    break;
            }
        }

        decimal percent = total == 0 ? 0m : Math.Round(approved * 100m / total, 1, MidpointRounding.AwayFromZero);
        return new ProgressSnapshot(takenAt, total, approved, untranslated, withCandidates, needsReview, percent, commitHash);
    }
}
