using Localization.Core.Enums;

namespace Localization.Database.Entities;

/// <summary>Канонічна англійська перекладна одиниця. Ідентифікується <see cref="EntryKey"/>, а не шляхом файла.</summary>
public class LocalizationEntry
{
    public long Id { get; set; }

    /// <summary>Напр. <c>MessageAttribute:ent-X:desc</c>. Унікальний.</summary>
    public string EntryKey { get; set; } = string.Empty;

    public EntryKind EntryKind { get; set; }
    public string FluentId { get; set; } = string.Empty;
    public string? AttributeName { get; set; }

    public string SourceText { get; set; } = string.Empty;
    public string RawSource { get; set; } = string.Empty;

    /// <summary>Увесь блок message/term з атрибутами — контекст для перекладача.</summary>
    public string EntryRawSource { get; set; } = string.Empty;

    /// <summary>Структурне представлення значення (JSON, зараз у текстовому стовпці; перехід на jsonb — окреме рішення).</summary>
    public string AstJson { get; set; } = string.Empty;

    /// <summary>Канонічний рядок <c>StructureSignature.ToCanonicalString()</c>.</summary>
    public string StructureSignature { get; set; } = string.Empty;

    /// <summary>Хеш актуального оригіналу (формат FTLHASH1 з Core).</summary>
    public string SourceHash { get; set; } = string.Empty;

    public string RelativeFilePath { get; set; } = string.Empty;
    public int StartLine { get; set; }
    public int EndLine { get; set; }

    /// <summary>Коментарі перед записом і груповий коментар (контекст), текстом, рядки через LF.</summary>
    public string? LeadingComments { get; set; }

    public string? GroupComment { get; set; }

    /// <summary>false, якщо запис зник із поточного головного джерела (не видаляється: історія зберігається).</summary>
    public bool IsCurrent { get; set; } = true;

    /// <summary>Сканування головного джерела, у якому запис востаннє бачили.</summary>
    public int? LastSeenScanId { get; set; }
    public RepositoryScan? LastSeenScan { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }

    public List<EntrySourceRevision> Revisions { get; set; } = new();
    public List<ServerTranslationCandidate> Candidates { get; set; } = new();
    public List<LocalizationEntryTag> Tags { get; set; } = new();
}
