namespace Localization.Core.Models;

/// <summary>Стабільні коди діагностики. Коди не перевикористовуються й не змінюють значення.</summary>
public static class FtlDiagnosticCodes
{
    // --- Читання файлів (FTL0xx) ---

    /// <summary>Синтаксична помилка Fluent. Запис не потрапив до результату.</summary>
    public const string SyntaxError = "FTL001";

    /// <summary>Однаковий EntryKey у межах одного скану. Перший запис збережено, наступні винесено в DuplicateEntries.</summary>
    public const string DuplicateEntryKey = "FTL002";

    /// <summary>Не вдалося зіставити запис з його місцем у файлі: RawSource/номери рядків можуть бути порожні.</summary>
    public const string SourceAlignmentFailed = "FTL003";

    /// <summary>Файл не вдалося прочитати (I/O або некоректний UTF-8).</summary>
    public const string FileReadFailed = "FTL004";

    /// <summary>У записі є конструкція, яку адаптер не вміє відобразити у власну модель.</summary>
    public const string UnsupportedAstNode = "FTL005";

    /// <summary>Кореневий шлях сканування не існує.</summary>
    public const string RootNotFound = "FTL009";

    /// <summary>Парсер кинув виняток на цьому файлі.</summary>
    public const string UnexpectedParserFailure = "FTL010";

    // --- Інформаційні (FTL1xx) ---

    /// <summary>
    /// Запис не проходить стандартний Fluent у Linguini 0.10.2, але прийнятий у режимі сумісності з SS14
    /// (наприклад, змінна як іменований аргумент терма). Це не помилка контенту.
    /// </summary>
    public const string Ss14CompatEntry = "FTL101";

    /// <summary>
    /// Рядок починається з <c>#</c> без пробілу (наприклад, <c>#job-name-lawyer = Lawyer</c>): це не коментар Fluent,
    /// Linguini і сама гра відкидають його як Junk. Зазвичай це закоментований запис, тож контент не втрачено.
    /// Severity = Warning; не вважається синтаксичною помилкою і не змінює статус файла/скану.
    /// </summary>
    public const string MalformedComment = "FTL102";

    // --- Перевірка перекладу проти оригіналу (VALxxx) ---

    public const string MissingVariable = "VAL001";
    public const string UnknownVariable = "VAL002";
    public const string MissingReference = "VAL003";
    public const string ExtraReference = "VAL004";
    public const string FunctionMismatch = "VAL005";
    public const string MarkupMismatch = "VAL006";
    public const string MarkupUnbalanced = "VAL007";
    public const string MissingAttributeInTranslation = "VAL008";
    public const string ExternalOnlyEntry = "VAL009";
}
