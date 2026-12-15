namespace Localization.Database.Entities;

/// <summary>Довідник тегів. Автоматичні теги виставляє Reader; ручні додає адміністратор.</summary>
public class TranslationTag
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public bool IsAutomatic { get; set; }
    public string? Description { get; set; }

    public List<LocalizationEntryTag> Entries { get; set; } = new();
}

/// <summary>Зв'язок запису з тегом.</summary>
public class LocalizationEntryTag
{
    public long EntryId { get; set; }
    public LocalizationEntry Entry { get; set; } = null!;

    public int TagId { get; set; }
    public TranslationTag Tag { get; set; } = null!;

    public DateTimeOffset AddedAt { get; set; }

    /// <summary>Discord User ID для ручного тегу; null для автоматичного.</summary>
    public string? AddedBy { get; set; }
}
