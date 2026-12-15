namespace Localization.Manager.Translation;

/// <summary>Пріоритет черги; менше число — раніше.</summary>
public enum QueuePriority
{
    SourceChanged = 1,
    NoCandidates = 2,
    CandidatesNotApproved = 3,
    NeedsNewVariant = 4,
    NotYetShown = 5,
}

public sealed record QueueItem(EntryInfo Entry, EntryState State, QueuePriority Priority);

public sealed record TranslationQueueOptions
{
    /// <summary>Період повторного показу; запис, показаний раніше і без зміни стану, пропускається.</summary>
    public TimeSpan RepeatShowInterval { get; init; } = TimeSpan.FromDays(7);

    /// <summary>Записи з тегом ManualReview йдуть у кінці свого пріоритету.</summary>
    public bool DemoteManualReview { get; init; } = true;

    /// <summary>
    /// Спершу показувати записи з найбільшою кількістю готових варіантів: гравці вибирають наявний переклад,
    /// а не пишуть свій. Кількість варіантів головніша за пріоритет (записи без варіантів — у кінці).
    /// Вимкнено — порядок за пріоритетами, як раніше.
    /// </summary>
    public bool PreferVariants { get; init; } = true;

    /// <summary>Показувати лише записи, у яких є щонайменше стільки різних варіантів (0 = без обмеження).</summary>
    public int MinVariants { get; init; }
}

/// <summary>Побудова черги перекладу за пріоритетами.</summary>
public static class TranslationQueue
{
    public const string ManualReviewTag = "ManualReview";

    /// <summary>Кількість різних придатних варіантів перекладу (однакові тексти рахуються один раз).</summary>
    public static int VariantCount(EntryInfo entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return entry.Candidates
            .Where(c => c.Status == CandidateStatus.Active && c.IsSuitable)
            .Select(c => c.Text)
            .Distinct(StringComparer.Ordinal)
            .Count();
    }

    /// <summary>Пріоритет запису або null, якщо його не слід показувати (є голосування чи затверджено й уже показано).</summary>
    public static QueuePriority? Classify(EntryInfo entry, EntryState state)
    {
        ArgumentNullException.ThrowIfNull(entry);

        switch (state)
        {
            case EntryState.Voting:
                return null;
            case EntryState.Outdated:
                return QueuePriority.SourceChanged;
            case EntryState.Approved:
                return entry.SourceChangedNeedsReview
                    ? QueuePriority.SourceChanged
                    : entry.LastShownAt is null ? QueuePriority.NotYetShown : null;
            case EntryState.NeedsReview:
                return entry.SourceChangedNeedsReview ? QueuePriority.SourceChanged : QueuePriority.CandidatesNotApproved;
            case EntryState.Proposed:
            case EntryState.CandidatesAvailable:
                return entry.SourceChangedNeedsReview ? QueuePriority.SourceChanged : QueuePriority.CandidatesNotApproved;
            default:
                if (entry.SourceChangedNeedsReview)
                {
                    return QueuePriority.SourceChanged;
                }

                // Є лише відхилені/непридатні/застарілі кандидати → потрібен новий варіант.
                return entry.Candidates.Count > 0 ? QueuePriority.NeedsNewVariant : QueuePriority.NoCandidates;
        }
    }

    public static IReadOnlyList<QueueItem> Build(
        IEnumerable<EntryInfo> entries,
        DateTimeOffset now,
        TranslationQueueOptions? options = null,
        int? limit = null)
    {
        ArgumentNullException.ThrowIfNull(entries);
        options ??= new TranslationQueueOptions();

        var items = new List<QueueItem>();
        foreach (EntryInfo entry in entries)
        {
            EntryState state = EntryStateResolver.Resolve(entry);
            QueuePriority? priority = Classify(entry, state);
            if (priority is null || IsCoolingDown(entry, now, options))
            {
                continue;
            }

            if (options.MinVariants > 0 && VariantCount(entry) < options.MinVariants)
            {
                continue;
            }

            items.Add(new QueueItem(entry, state, priority.Value));
        }

        IOrderedEnumerable<QueueItem> ordered = options.PreferVariants
            ? items.OrderByDescending(i => VariantCount(i.Entry))
            : items.OrderBy(_ => 0);

        ordered = ordered
            .ThenBy(i => i.Priority)
            .ThenBy(i => options.DemoteManualReview && HasManualReviewTag(i.Entry) ? 1 : 0)
            .ThenBy(i => i.Entry.SourceTextLength)
            .ThenBy(i => i.Entry.LastShownAt ?? DateTimeOffset.MinValue)
            .ThenBy(i => i.Entry.EntryKey, StringComparer.Ordinal);

        IEnumerable<QueueItem> result = limit is { } n ? ordered.Take(Math.Max(0, n)) : ordered;
        return result.ToList();
    }

    private static bool HasManualReviewTag(EntryInfo entry) =>
        entry.Tags.Contains(ManualReviewTag, StringComparer.Ordinal);

    private static bool IsCoolingDown(EntryInfo entry, DateTimeOffset now, TranslationQueueOptions options)
    {
        if (entry.LastShownAt is not { } shown)
        {
            return false;
        }

        // Зміна стану після останнього показу знімає паузу.
        if (entry.StateChangedAt > shown)
        {
            return false;
        }

        return now - shown < options.RepeatShowInterval;
    }
}
