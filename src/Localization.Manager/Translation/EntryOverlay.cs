namespace Localization.Manager.Translation;

/// <summary>Затверджений переклад у сховищі рішень. Актуальність визначається порівнянням хешів оригіналу.</summary>
public sealed record ApprovalInfo(string CandidateId, string Text, string SourceHashAtApproval);

/// <summary>
/// Дані про запис, яких немає в каталозі англійських ключів і кандидатів із репозиторіїв:
/// рішення, пропозиції користувачів, голосування, історія показів. Заповнює той, хто має до них доступ
/// (бот, майбутня таблиця рішень). Порожній overlay = «нічого, крім імпортованих кандидатів».
/// </summary>
public sealed record EntryOverlay(
    ApprovalInfo? Approval = null,
    IReadOnlyList<CandidateInfo>? ExtraCandidates = null,
    bool HasActiveVoting = false,
    bool NeedsManualReview = false,
    bool SourceChangedNeedsReview = false,
    DateTimeOffset? LastShownAt = null,
    DateTimeOffset? StateChangedAt = null,
    IReadOnlyCollection<string>? RejectedCandidateIds = null)
{
    public static EntryOverlay Empty { get; } = new();
}
