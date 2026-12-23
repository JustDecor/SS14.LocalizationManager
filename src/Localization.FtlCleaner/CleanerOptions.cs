namespace Localization.FtlCleaner;

/// <summary>Що робити з блоком, який спричиняє помилку.</summary>
public enum CleanMode
{
    /// <summary>Закоментувати блок (<c># </c> перед кожним рядком) і додати службовий рядок-маркер. Оборотно вручну.</summary>
    Comment,

    /// <summary>Видалити блок із файла (разом із коментарем <c>#</c>, що безпосередньо передує запису).</summary>
    Remove,
}

/// <summary>Категорії проблем, які чистить клінер.</summary>
[Flags]
public enum CleanCategories
{
    None = 0,

    /// <summary>Синтаксичні помилки Fluent (FTL001): блок Junk.</summary>
    Syntax = 1,

    /// <summary>Повторне визначення message/term із тим самим id у межах скану (FTL002): другий і наступні записи.</summary>
    Duplicates = 2,

    /// <summary>
    /// Помилки перевірки проти англійського оригіналу (VAL001, VAL002, VAL007 — лише серйозність Error).
    /// Потрібен <see cref="CleanerOptions.ReferencePath"/>.
    /// </summary>
    Validation = 4,

    /// <summary>Ключі перекладу, яких немає в англійському оригіналі (VAL009). Потрібен <see cref="CleanerOptions.ReferencePath"/>.</summary>
    Unmatched = 8,

    Default = Syntax | Duplicates,
    All = Syntax | Duplicates | Validation | Unmatched,
}

public sealed record CleanerOptions
{
    public CleanMode Mode { get; init; } = CleanMode.Comment;

    public CleanCategories Categories { get; init; } = CleanCategories.Default;

    /// <summary>Шлях до англійського оригіналу (потрібен лише для <see cref="CleanCategories.Validation"/>).</summary>
    public string? ReferencePath { get; init; }

    /// <summary>false (за замовчуванням) = dry-run: нічого не записується, лише звіт.</summary>
    public bool Apply { get; init; }

    /// <summary>
    /// Якщо задано, очищені копії змінених файлів пишуться сюди (зі збереженням відносних шляхів),
    /// а вихідні файли не чіпаються й не потребують резервних копій.
    /// </summary>
    public string? OutputDirectory { get; init; }

    /// <summary>Куди класти резервні копії змінюваних файлів (режим на місці). За замовчуванням — поруч із каталогом/файлом.</summary>
    public string? BackupDirectory { get; init; }

    /// <summary>Робити резервні копії перед зміною на місці. Вимикати лише свідомо.</summary>
    public bool CreateBackup { get; init; } = true;
}
