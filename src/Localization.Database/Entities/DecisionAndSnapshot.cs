namespace Localization.Database.Entities;

/// <summary>
/// Затвердження перекладу. Лише додається: заміна рішення створює новий рядок, чинним є рядок із найбільшим Id.
/// Зв'язок із записом — за <see cref="EntryKey"/> (без FK, щоб рішення переживали зникнення ключа з джерела).
/// </summary>
public class TranslationDecisionEntity
{
    public long Id { get; set; }

    /// <summary>Ідентифікатор рішення з Manager (<c>TranslationDecision.Id</c>), унікальний.</summary>
    public string DecisionId { get; set; } = string.Empty;

    public string EntryKey { get; set; } = string.Empty;
    public string CandidateId { get; set; } = string.Empty;
    public string Text { get; set; } = string.Empty;

    /// <summary>Хеш англійського оригіналу на момент рішення; розбіжність із поточним = рішення застаріло.</summary>
    public string SourceHash { get; set; } = string.Empty;

    /// <summary>"Vote" або "Admin" (рядок, щоб база не залежала від enum домену).</summary>
    public string Kind { get; set; } = string.Empty;

    public DateTimeOffset DecidedAt { get; set; }
    public string? DecidedBy { get; set; }
    public string? Comment { get; set; }
    public Guid? PollId { get; set; }
}

/// <summary>Історичний знімок прогресу. Не оновлюється й не видаляється; змінюється лише <see cref="ReportSentAt"/>.</summary>
public class ProgressSnapshotEntity
{
    public long Id { get; set; }
    public DateTimeOffset TakenAt { get; set; }
    public int Total { get; set; }
    public int Approved { get; set; }
    public int Untranslated { get; set; }
    public int WithCandidates { get; set; }
    public int NeedsReview { get; set; }
    public decimal ProgressPercent { get; set; }
    public string? CommitHash { get; set; }

    /// <summary>Коли звіт за цим знімком надіслано в Discord; null — ще ні.</summary>
    public DateTimeOffset? ReportSentAt { get; set; }
}
