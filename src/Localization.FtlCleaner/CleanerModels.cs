using Localization.Core.Models;

namespace Localization.FtlCleaner;

/// <summary>
/// Коди діагностики клінера. Не перетинаються з кодами Core (FTL0xx/FTL1xx/VALxxx); коди не перевикористовуються.
/// </summary>
public static class CleanerDiagnosticCodes
{
    /// <summary>Перевірка після очищення не пройшла: файл НЕ змінено.</summary>
    public const string VerificationFailed = "FTLC001";

    /// <summary>Межі проблемного блока визначити не вдалося: блок не чіпали.</summary>
    public const string BlockBoundsUnknown = "FTLC002";

    /// <summary>Не вдалося прочитати англійський оригінал для категорії validation: запуск перервано, нічого не змінено.</summary>
    public const string ReferenceUnavailable = "FTLC003";

    /// <summary>Не вдалося створити резервну копію або записати файл: файл НЕ змінено.</summary>
    public const string WriteFailed = "FTLC004";
}

/// <summary>Одна причина, з якої блок вважається проблемним.</summary>
public sealed record CleanReason(CleanCategories Category, string Code, string Message);

/// <summary>
/// Проблемний блок у файлі. Рядки 1-based, включно. Для записів (дублікат, validation) — увесь message/term разом з атрибутами;
/// для синтаксичної помилки — фрагмент Junk, який повернув парсер.
/// </summary>
/// <param name="EntryId">Id запису (<c>foo</c> або <c>-term</c>); null для синтаксичного Junk.</param>
public sealed record CleanBlock(
    string RelativeFilePath,
    int StartLine,
    int EndLine,
    string? EntryId,
    IReadOnlyList<CleanReason> Reasons);

public enum CleanFileStatus
{
    /// <summary>Проблем не знайдено.</summary>
    Clean,

    /// <summary>Проблеми знайдено, файл змінився б (dry-run).</summary>
    WouldChange,

    /// <summary>Файл змінено (або записано очищену копію в OutputDirectory).</summary>
    Written,

    /// <summary>Файл не змінено попри знайдені проблеми (збій читання/перевірки/запису). Деталі — у Note та діагностиці.</summary>
    Skipped,
}

public sealed record CleanFileResult(string RelativeFilePath, CleanFileStatus Status, int BlockCount, string? Note);

public sealed record CleanReport(
    string RootPath,
    CleanMode Mode,
    CleanCategories Categories,
    bool Applied,
    string? OutputDirectory,
    string? BackupDirectory,
    bool Failed,
    IReadOnlyList<CleanFileResult> Files,
    IReadOnlyList<CleanBlock> Blocks,
    IReadOnlyList<FtlDiagnostic> Diagnostics)
{
    public int FilesScanned => Files.Count;

    public int FilesWithProblems => Files.Count(f => f.Status != CleanFileStatus.Clean);

    public int FilesWritten => Files.Count(f => f.Status == CleanFileStatus.Written);

    public int FilesSkipped => Files.Count(f => f.Status == CleanFileStatus.Skipped);

    public int BlockCount => Blocks.Count;

    public int CountByCategory(CleanCategories category) =>
        Blocks.Count(b => b.Reasons.Any(r => r.Category == category));
}
