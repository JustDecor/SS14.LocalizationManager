namespace Localization.Database.Entities;

/// <summary>
/// Пропозиція перекладу від користувача. Лише додається; замінена пропозиція
/// того самого автора отримує статус "Superseded". Зв'язок із записом — за <see cref="EntryKey"/> (без FK, як у рішень).
/// </summary>
public class TranslationProposalEntity
{
    public long Id { get; set; }

    /// <summary>Ідентифікатор із Manager (<c>TranslationProposal.Id</c>), унікальний.</summary>
    public string ProposalId { get; set; } = string.Empty;

    public string EntryKey { get; set; } = string.Empty;
    public string Text { get; set; } = string.Empty;

    /// <summary>Хеш англійського оригіналу на момент пропозиції; розбіжність із поточним = пропозиція застаріла.</summary>
    public string SourceHash { get; set; } = string.Empty;

    /// <summary>Непрозорий ідентифікатор автора (Discord User ID).</summary>
    public string AuthorId { get; set; } = string.Empty;

    /// <summary>"Active", "Superseded" або "Rejected" (рядок, щоб база не залежала від enum домену).</summary>
    public string Status { get; set; } = "Active";

    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>JSON-масив попереджень структурної перевірки.</summary>
    public string WarningsJson { get; set; } = "[]";
}
