namespace Localization.Manager.Reporting;

/// <summary>Знімок прогресу. Чотири категорії в сумі дають <see cref="Total"/>.</summary>
public sealed record ProgressSnapshot(
    DateTimeOffset TakenAt,
    int Total,
    int Approved,
    int Untranslated,
    int WithCandidates,
    int NeedsReview,
    decimal ProgressPercent,
    string? CommitHash);
