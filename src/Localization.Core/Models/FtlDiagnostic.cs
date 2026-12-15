using Localization.Core.Enums;

namespace Localization.Core.Models;

/// <summary>
/// Діагностика читання/перевірки FTL. Рядки й колонки — 1-based; відсутні, якщо невідомі.
/// </summary>
public sealed record FtlDiagnostic(
    DiagnosticSeverity Severity,
    string Code,
    string Message,
    string? RelativeFilePath = null,
    int? Line = null,
    int? Column = null,
    string? EntryKey = null);
