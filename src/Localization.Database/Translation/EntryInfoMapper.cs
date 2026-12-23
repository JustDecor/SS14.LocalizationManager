using Localization.Database.Entities;
using Localization.Manager.Translation;

namespace Localization.Database.Translation;

/// <summary>Кандидат у легкому вигляді: без важких стовпців (RawSource, AstJson), яких не потребують правила черги й прогресу.</summary>
public sealed record CandidateSnapshot(
    string Id,
    string Text,
    CandidateQuality Quality,
    string SourceHashAtImport,
    DateTimeOffset FirstSeenAt,
    string? RepositoryName,
    bool IsCurrent = true);

/// <summary>
/// Перетворює <see cref="LocalizationEntry"/> (з підвантаженими <c>Candidates</c>, <c>Candidates.Repository</c>,
/// <c>Revisions</c>, <c>Tags.Tag</c>) на <see cref="EntryInfo"/> для правил Translation Manager.
/// Не звертається до БД: усе, що потрібно, передається аргументами.
/// </summary>
public static class EntryInfoMapper
{
    public static EntryInfo Map(LocalizationEntry entry, EntryOverlay? overlay = null)
    {
        ArgumentNullException.ThrowIfNull(entry);

        List<CandidateSnapshot> candidates = entry.Candidates
            .Select(c => new CandidateSnapshot(
                "repo:" + c.Id,
                c.Text,
                c.Quality,
                c.SourceHashAtImport,
                c.FirstSeenAt,
                c.Repository?.Name,
                c.IsCurrent))
            .ToList();

        DateTimeOffset lastRevision = entry.Revisions
            .Select(r => r.RecordedAt)
            .DefaultIfEmpty(DateTimeOffset.MinValue)
            .Max();

        string[] tags = entry.Tags
            .Select(t => t.Tag?.Name)
            .Where(n => !string.IsNullOrEmpty(n))
            .Select(n => n!)
            .ToArray();

        return Map(
            entry.EntryKey,
            entry.SourceHash,
            entry.SourceText.Length,
            entry.CreatedAt,
            candidates,
            lastRevision,
            tags,
            overlay);
    }

    /// <summary>
    /// Те саме, але з готових частин: дозволяє каталогу не завантажувати важкі стовпці запису.
    /// <paramref name="candidates"/> — усі кандидати (придатність визначається тут), <paramref name="lastRevisionAt"/> — найпізніша ревізія.
    /// </summary>
    public static EntryInfo Map(
        string entryKey,
        string sourceHash,
        int sourceTextLength,
        DateTimeOffset createdAt,
        IEnumerable<CandidateSnapshot> candidates,
        DateTimeOffset lastRevisionAt,
        IEnumerable<string> tags,
        EntryOverlay? overlay = null)
    {
        ArgumentNullException.ThrowIfNull(entryKey);
        ArgumentNullException.ThrowIfNull(candidates);
        ArgumentNullException.ThrowIfNull(tags);
        overlay ??= EntryOverlay.Empty;

        HashSet<string>? rejected = overlay.RejectedCandidateIds is { Count: > 0 } ids
            ? new HashSet<string>(ids, StringComparer.Ordinal)
            : null;

        List<CandidateSnapshot> all = candidates.ToList();
        var mapped = new List<CandidateInfo>(all.Count);
        foreach (CandidateSnapshot c in all.Where(c => c.IsCurrent))
        {
            // Кандидат придатний, лише якщо пройшов перевірку і зіставлений з актуальним оригіналом.
            bool suitable = c.Quality == CandidateQuality.Usable
                && string.Equals(c.SourceHashAtImport, sourceHash, StringComparison.Ordinal);
            CandidateStatus status = rejected?.Contains(c.Id) == true ? CandidateStatus.Rejected : CandidateStatus.Active;
            mapped.Add(new CandidateInfo(
                c.Id,
                c.Text,
                CandidateOrigin.Repository,
                c.RepositoryName,
                status,
                suitable,
                c.FirstSeenAt));
        }

        if (overlay.ExtraCandidates is not null)
        {
            mapped.AddRange(overlay.ExtraCandidates);
        }

        ApprovedTranslation? approved = overlay.Approval is { } a
            ? new ApprovedTranslation(a.CandidateId, a.Text, string.Equals(a.SourceHashAtApproval, sourceHash, StringComparison.Ordinal))
            : null;

        DateTimeOffset stateChanged = new[]
            {
                overlay.StateChangedAt ?? DateTimeOffset.MinValue,
                lastRevisionAt,
                all.Select(c => c.FirstSeenAt).DefaultIfEmpty(DateTimeOffset.MinValue).Max(),
                createdAt,
            }.Max();

        string[] tagArray = tags.ToArray();
        // Ручний тег ManualReview означає, що запис потрібно переглянути людині.
        bool needsManualReview = overlay.NeedsManualReview
            || tagArray.Contains(TranslationQueue.ManualReviewTag, StringComparer.Ordinal);

        return new EntryInfo(
            entryKey,
            tagArray,
            sourceTextLength,
            approved,
            mapped,
            overlay.HasActiveVoting,
            overlay.SourceChangedNeedsReview,
            needsManualReview,
            overlay.LastShownAt,
            stateChanged);
    }

    /// <summary>Лише записи, що є в поточному джерелі.</summary>
    public static IReadOnlyList<EntryInfo> MapCurrent(
        IEnumerable<LocalizationEntry> entries,
        Func<LocalizationEntry, EntryOverlay?>? overlayFor = null)
    {
        ArgumentNullException.ThrowIfNull(entries);
        return entries.Where(e => e.IsCurrent).Select(e => Map(e, overlayFor?.Invoke(e))).ToList();
    }
}
