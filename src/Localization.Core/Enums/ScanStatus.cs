namespace Localization.Core.Enums;

/// <summary>
/// Статуси сканування. FTL Reader використовує лише
/// <see cref="Completed"/>, <see cref="CompletedWithErrors"/> і <see cref="Failed"/>;
/// решта потрібна майбутньому Repository Scanner та базі даних.
/// </summary>
public enum ScanStatus
{
    Queued,
    Running,
    Completed,
    CompletedWithErrors,
    Failed,
    Cancelled,
}
