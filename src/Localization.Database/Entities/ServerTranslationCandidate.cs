namespace Localization.Database.Entities;

/// <summary>
/// Переклад, знайдений у репозиторії. Кандидат НЕ є затвердженим перекладом.
/// Для пари (запис, репозиторій) зберігається один поточний рядок; однакові тексти з різних репозиторіїв
/// не зливаються — групувати їх можна за <see cref="TextHash"/>.
/// </summary>
public class ServerTranslationCandidate
{
    public long Id { get; set; }

    public long EntryId { get; set; }
    public LocalizationEntry Entry { get; set; } = null!;

    public int RepositoryId { get; set; }
    public Repository Repository { get; set; } = null!;

    /// <summary>Сканування, яке востаннє підтвердило цей кандидат.</summary>
    public int? LastSeenScanId { get; set; }
    public RepositoryScan? LastSeenScan { get; set; }

    public string Text { get; set; } = string.Empty;
    public string RawSource { get; set; } = string.Empty;
    public string AstJson { get; set; } = string.Empty;
    public string StructureSignature { get; set; } = string.Empty;

    /// <summary>Стабільний хеш значення перекладу (FTLHASH1) для групування однакових текстів.</summary>
    public string TextHash { get; set; } = string.Empty;

    public CandidateQuality Quality { get; set; }

    /// <summary>Текст діагностик рівня Error структурної перевірки (VALxxx), якщо є.</summary>
    public string? StructureErrors { get; set; }

    public string CommitHash { get; set; } = string.Empty;
    public string RelativeFilePath { get; set; } = string.Empty;
    public int StartLine { get; set; }
    public int EndLine { get; set; }

    /// <summary>Хеш англійського оригіналу на момент зіставлення: розбіжність із поточним означає застарілий кандидат.</summary>
    public string SourceHashAtImport { get; set; } = string.Empty;

    /// <summary>false, якщо кандидата більше немає в поточній версії джерела.</summary>
    public bool IsCurrent { get; set; } = true;

    public DateTimeOffset FirstSeenAt { get; set; }
    public DateTimeOffset LastSeenAt { get; set; }
}
