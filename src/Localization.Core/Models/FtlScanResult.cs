using Localization.Core.Enums;

namespace Localization.Core.Models;

/// <summary>
/// Лічильники скану. Визначення однозначні: "одиниця" — це окреме значення message/term або атрибут.
/// </summary>
public sealed record FtlScanStatistics
{
    public int FilesScanned { get; init; }
    public int FilesWithSyntaxErrors { get; init; }
    public int FilesFailed { get; init; }

    /// <summary>Одиниці виду Message (значення message). Атрибути сюди НЕ входять.</summary>
    public int MessageUnits { get; init; }

    public int TermUnits { get; init; }
    public int MessageAttributeUnits { get; init; }
    public int TermAttributeUnits { get; init; }

    /// <summary>Усі одиниці-атрибути (message + term).</summary>
    public int AttributeUnits => MessageAttributeUnits + TermAttributeUnits;

    public int TotalUnits => MessageUnits + TermUnits + AttributeUnits;

    public int MultilineUnits { get; init; }

    /// <summary>Сума за одиницями кількості РІЗНИХ змінних у кожній одиниці.</summary>
    public int VariableUsages { get; init; }

    /// <summary>Загальна кількість select-виразів у всіх одиницях.</summary>
    public int SelectorUsages { get; init; }

    /// <summary>Нерозв'язані синтаксичні помилки (записи, яких немає в результаті).</summary>
    public int SyntaxErrors { get; init; }

    /// <summary>Розбивка <see cref="SyntaxErrors"/> за видом помилки Linguini (<c>ErrorType</c>, наприклад MissingValue).</summary>
    public IReadOnlyDictionary<string, int> SyntaxErrorsByKind { get; init; } = new Dictionary<string, int>();

    /// <summary>Рядки <c>#слово</c> без пробілу (діагностика FTL102): не помилки, не входять у <see cref="SyntaxErrors"/>.</summary>
    public int MalformedComments { get; init; }

    /// <summary>Записи, прийняті в режимі сумісності з SS14 (діагностика FTL101).</summary>
    public int Ss14CompatEntries { get; init; }

    public int DuplicateKeys { get; init; }
    public int Warnings { get; init; }

    /// <summary>Одиниці, додані з YAML-прототипів (уже входять у MessageUnits/MessageAttributeUnits).</summary>
    public int PrototypeDerivedUnits { get; init; }

    /// <summary>YAML-файли прототипів, які не вдалося прочитати (скан неповний).</summary>
    public int PrototypeFilesFailed { get; init; }

    /// <summary>Прототипи, для яких не вдалося згенерувати FTL-блок (скан неповний).</summary>
    public int PrototypeFailedBlocks { get; init; }
}

/// <summary>Результат сканування директорії або файла з FTL.</summary>
/// <param name="Entries">Унікальні записи у детермінованому порядку (файли за ordinal-сортуванням шляху, далі порядок у файлі).</param>
/// <param name="DuplicateEntries">Записи з уже зайнятим EntryKey: не перезаписують перший, а лишаються тут для аналізу.</param>
/// <param name="FunctionUsage">Назви Fluent-функцій і кількість викликів (допомагає знайти функції, яких немає в таблиці правил).</param>
public sealed record FtlScanResult(
    string RootPath,
    ScanStatus Status,
    IReadOnlyList<FtlFileResult> Files,
    IReadOnlyList<FtlEntry> Entries,
    IReadOnlyList<FtlEntry> DuplicateEntries,
    IReadOnlyList<FtlDiagnostic> Diagnostics,
    FtlScanStatistics Statistics,
    IReadOnlyDictionary<string, int> FunctionUsage);
