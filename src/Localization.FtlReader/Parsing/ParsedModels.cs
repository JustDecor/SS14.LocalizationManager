using Localization.Core.Ast;
using Localization.Core.Models;

namespace Localization.FtlReader.Parsing;

public sealed record ParsedAttribute(string Name, FtlPattern Value);

/// <param name="IsTerm">true для term (Id — без провідного дефіса).</param>
/// <param name="Value">Значення; null лише для message, що складається тільки з атрибутів.</param>
/// <param name="RecoveredByCompatMode">Запис прийнято лише в режимі сумісності з SS14 (див. FTL101).</param>
public sealed record ParsedEntry(
    bool IsTerm,
    string Id,
    FtlPattern? Value,
    IReadOnlyList<ParsedAttribute> Attributes,
    bool RecoveredByCompatMode);

/// <param name="SliceStart">Початок фрагмента Junk у тексті (зсув у символах), -1 якщо невідомо.</param>
/// <param name="SliceEnd">Кінець фрагмента Junk (виключно), -1 якщо невідомо.</param>
/// <param name="IsMalformedComment">
/// Junk починається з <c>#</c>: Fluent вимагає пропуск після <c>#</c>, тому рядок на кшталт <c>#job-name = Lawyer</c>
/// не є коментарем, і Linguini відкидає його як Junk. Це не втрата контенту (зазвичай закоментований запис),
/// тому такі випадки не рахуються синтаксичними помилками й дають попередження FTL102. Діапазон усе одно
/// потрібен вирівнювачу записів.
/// </param>
public sealed record ParsedSyntaxError(
    string Kind,
    string Message,
    int Offset,
    int SliceStart,
    int SliceEnd,
    bool IsMalformedComment = false);

/// <summary>Результат адаптера Linguini для одного файла. Entries — у порядку появи у файлі.</summary>
public sealed record ParsedFile(
    IReadOnlyList<ParsedEntry> Entries,
    IReadOnlyList<ParsedSyntaxError> Errors,
    IReadOnlyList<FtlDiagnostic> Diagnostics);
