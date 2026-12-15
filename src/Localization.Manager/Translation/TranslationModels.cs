namespace Localization.Manager.Translation;

/// <summary>Стан запису. <c>Rejected</c> тут немає: він стосується кандидата, а не запису.</summary>
public enum EntryState
{
    Untranslated,
    CandidatesAvailable,
    Proposed,
    Voting,
    Approved,
    NeedsReview,
    Outdated,
}

/// <summary>Тип джерела кандидата.</summary>
public enum CandidateOrigin
{
    Admin,
    User,
    Repository,
    Imported,
}

public enum CandidateStatus
{
    Active,
    Rejected,
    Superseded,
}

/// <summary>Кандидат перекладу. Походження (<see cref="Origin"/>, <see cref="SourceName"/>) зберігається завжди.</summary>
/// <param name="IsSuitable">Структурна перевірка пройдена і це не копія оригіналу/«неперекладено».</param>
public sealed record CandidateInfo(
    string Id,
    string Text,
    CandidateOrigin Origin,
    string? SourceName,
    CandidateStatus Status,
    bool IsSuitable,
    DateTimeOffset CreatedAt);

/// <param name="IsCurrent">false, якщо англійське джерело змінилося після затвердження.</param>
public sealed record ApprovedTranslation(string CandidateId, string Text, bool IsCurrent);

/// <summary>Знімок запису для правил Translation Manager. Не залежить від БД і Discord.</summary>
public sealed record EntryInfo(
    string EntryKey,
    IReadOnlyCollection<string> Tags,
    int SourceTextLength,
    ApprovedTranslation? Approved,
    IReadOnlyList<CandidateInfo> Candidates,
    bool HasActiveVoting,
    bool SourceChangedNeedsReview,
    bool NeedsManualReview,
    DateTimeOffset? LastShownAt,
    DateTimeOffset StateChangedAt);
