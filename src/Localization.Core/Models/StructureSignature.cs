namespace Localization.Core.Models;

/// <summary>
/// Компактний опис структурних елементів, які переклад має зберегти сумісними.
/// Це НЕ вимога побуквенної ідентичності: ключі selector-варіантів, текстові літерали
/// та порядок елементів сюди не входять, бо в українській вони можуть законно відрізнятися.
/// </summary>
/// <param name="Variables">Унікальні імена змінних (без $), відсортовані.</param>
/// <param name="MessageReferences">Посилання на messages: "id" або "id.attr", унікальні, відсортовані.</param>
/// <param name="TermReferences">Посилання на terms: "-id" або "-id.attr", унікальні, відсортовані.</param>
/// <param name="Functions">Кожен виклик функції як дескриптор, напр. <c>CONJUGATE-BASIC($ent,"*","*")</c>; відсортовані.</param>
/// <param name="MarkupTags">Теги розмітки: "open:bold", "close:bold", "self:bullet"; відсортовані.</param>
/// <param name="PlaceableCount">Кількість placeables (включно з вкладеними).</param>
/// <param name="SelectorCount">Кількість select-виразів.</param>
public sealed record StructureSignature(
    IReadOnlyList<string> Variables,
    IReadOnlyList<string> MessageReferences,
    IReadOnlyList<string> TermReferences,
    IReadOnlyList<string> Functions,
    IReadOnlyList<string> MarkupTags,
    int PlaceableCount,
    int SelectorCount)
{
    /// <summary>Детермінований рядок для збереження в БД та порівняння.</summary>
    public string ToCanonicalString() =>
        $"v={string.Join(';', Variables)}|m={string.Join(';', MessageReferences)}|t={string.Join(';', TermReferences)}" +
        $"|f={string.Join(';', Functions)}|x={string.Join(';', MarkupTags)}|p={PlaceableCount}|s={SelectorCount}";
}
