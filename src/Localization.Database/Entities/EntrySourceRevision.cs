namespace Localization.Database.Entities;

/// <summary>
/// Історія змін англійського оригіналу: рядок додається, коли source hash запису змінився.
/// Попередні значення не видаляються — потрібні, щоб бачити, що саме змінилось після затвердження перекладу.
/// </summary>
public class EntrySourceRevision
{
    public long Id { get; set; }
    public long EntryId { get; set; }
    public LocalizationEntry Entry { get; set; } = null!;

    public string SourceHash { get; set; } = string.Empty;
    public string SourceText { get; set; } = string.Empty;
    public string RawSource { get; set; } = string.Empty;
    public string AstJson { get; set; } = string.Empty;
    public string StructureSignature { get; set; } = string.Empty;

    public int? ScanId { get; set; }
    public RepositoryScan? Scan { get; set; }

    /// <summary>Commit головного репозиторію, у якому з'явилась ця версія оригіналу.</summary>
    public string? CommitHash { get; set; }

    public DateTimeOffset RecordedAt { get; set; }
}
