using Localization.Core.Enums;

namespace Localization.Core.Models;

/// <summary>
/// Стабільний логічний ключ запису: <c>EntryKind + FluentId + AttributeName</c>.
/// Шлях до файла не входить до ключа. Id терма зберігається БЕЗ провідного дефіса.
/// </summary>
public static class EntryKeys
{
    public static string Message(string id) => $"Message:{id}";

    public static string MessageAttribute(string id, string attribute) => $"MessageAttribute:{id}:{attribute}";

    public static string Term(string id) => $"Term:{id}";

    public static string TermAttribute(string id, string attribute) => $"TermAttribute:{id}:{attribute}";

    public static string For(EntryKind kind, string fluentId, string? attributeName) => kind switch
    {
        EntryKind.Message => Message(fluentId),
        EntryKind.Term => Term(fluentId),
        EntryKind.MessageAttribute => MessageAttribute(fluentId, attributeName ?? throw new ArgumentNullException(nameof(attributeName))),
        EntryKind.TermAttribute => TermAttribute(fluentId, attributeName ?? throw new ArgumentNullException(nameof(attributeName))),
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
    };
}
