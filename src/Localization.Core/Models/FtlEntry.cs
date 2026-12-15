using Localization.Core.Ast;
using Localization.Core.Enums;

namespace Localization.Core.Models;

/// <summary>
/// Одна перекладна одиниця, зчитана з FTL.
/// Значення message/term і кожен атрибут — окремі одиниці з окремими ключами.
/// </summary>
/// <param name="EntryKey">Стабільний ключ, напр. <c>MessageAttribute:ent-X:desc</c>.</param>
/// <param name="FluentId">Fluent ID без провідного дефіса для terms.</param>
/// <param name="AttributeName">Назва атрибута; null для значення message/term.</param>
/// <param name="SourceText">Представлення значення для показу людині (не для хешування).</param>
/// <param name="RawSource">Фрагмент FTL саме цієї одиниці (нормалізовані переноси LF; без коментарів перед записом).</param>
/// <param name="EntryRawSource">Увесь блок message/term разом з атрибутами — контекст для перекладача.</param>
/// <param name="AstData">Структурне представлення значення.</param>
/// <param name="SourceHash">Стабільний хеш значення (див. <see cref="FtlSourceHasher"/>).</param>
/// <param name="StartLine">1-based. 0, якщо позицію не вдалося визначити (є діагностика FTL003).</param>
/// <param name="EndLine">1-based, включно. 0, якщо позицію не вдалося визначити.</param>
/// <param name="LeadingComments">Рядки коментаря <c>#</c>, що безпосередньо передує запису.</param>
/// <param name="GroupComment">Найближчий попередній груповий коментар <c>##</c> (контекст для перекладача).</param>
public sealed record FtlEntry(
    string EntryKey,
    EntryKind EntryKind,
    string FluentId,
    string? AttributeName,
    string SourceText,
    string RawSource,
    string EntryRawSource,
    FtlPattern AstData,
    StructureSignature StructureSignature,
    string SourceHash,
    string RelativeFilePath,
    int StartLine,
    int EndLine,
    IReadOnlyList<string> LeadingComments,
    string? GroupComment,
    IReadOnlyList<string> Tags,
    IReadOnlyList<FtlDiagnostic> Diagnostics)
{
    /// <summary>Серіалізований <see cref="AstData"/> (поле AstJson).</summary>
    public string ToAstJson() => FtlAstJson.Serialize(AstData);
}
