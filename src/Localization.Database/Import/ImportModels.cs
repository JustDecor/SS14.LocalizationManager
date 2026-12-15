using Localization.Core.Enums;
using Localization.Core.Models;
using Localization.Database.Entities;

namespace Localization.Database.Import;

/// <summary>Налаштування джерела для запису в таблицю Repositories (значення беруться з конфігурації).</summary>
public sealed record RepositoryInfo(
    string Name,
    string GitUrl,
    string Branch,
    string LocalePath,
    RepositoryRole Role,
    bool IsEnabled = true,
    string? Notes = null);

/// <summary>Результат одного сканування джерела для запису в RepositoryScans.</summary>
public sealed record ScanRecord(
    ScanStatus Status,
    string? CommitHash,
    string? Error,
    DateTimeOffset StartedAt,
    DateTimeOffset FinishedAt,
    FtlScanStatistics? Statistics);

/// <summary>Один кандидат перекладу, готовий до імпорту. Класифікацію й структурні помилки визначає сканер, а не база.</summary>
public sealed record CandidateImportItem(
    string EntryKey,
    FtlEntry Candidate,
    CandidateQuality Quality,
    string? StructureErrors);

/// <param name="Added">Нових записів каталогу.</param>
/// <param name="SourceChanged">Записів, у яких змінився англійський оригінал (додано ревізію); включно з поверненими в каталог.</param>
/// <param name="Reactivated">Записів, що були позначені неактуальними й знову з'явились з тим самим оригіналом.</param>
/// <param name="Moved">Записів із тим самим оригіналом, але іншим шляхом чи рядками.</param>
/// <param name="Unchanged">Без змін.</param>
/// <param name="MarkedNotCurrent">Записів, яких більше немає в джерелі (позначено IsCurrent=false, не видалено).</param>
public sealed record SourceImportSummary(
    int Added,
    int SourceChanged,
    int Reactivated,
    int Moved,
    int Unchanged,
    int MarkedNotCurrent)
{
    public int RevisionsAdded => Added + SourceChanged;
}

/// <param name="SkippedUnknownEntry">Кандидатів, для яких немає актуального запису каталогу (їх не імпортовано).</param>
public sealed record CandidateImportSummary(
    int Added,
    int Changed,
    int Unchanged,
    int MarkedNotCurrent,
    int SkippedUnknownEntry);
