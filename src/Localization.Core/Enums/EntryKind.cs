namespace Localization.Core.Enums;

/// <summary>
/// Вид перекладної одиниці.
/// Одне Fluent-повідомлення з атрибутами дає кілька одиниць: значення та кожен атрибут окремо.
/// </summary>
public enum EntryKind
{
    Message,
    Term,
    MessageAttribute,
    TermAttribute,
}
