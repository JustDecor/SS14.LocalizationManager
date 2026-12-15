using System.Text.RegularExpressions;
using Localization.Core.Enums;
using Localization.Core.Models;

namespace Localization.RepositoryScanner.Prototypes;

public enum PrototypeValueKind
{
    /// <summary>У полі YAML — звичайний текст (його треба перекласти через стандартний FTL-ключ).</summary>
    Literal,

    /// <summary>У полі YAML уже посилання на локалізаційний ключ (<c>ent-Foo</c>, <c>seeds-holymelon-name</c>).</summary>
    Reference,
}

/// <summary>Куди в FTL належить значення поля прототипу: FluentId і необов'язковий атрибут (<c>desc</c>, <c>suffix</c>).</summary>
public sealed record PrototypeKeyTarget(string FluentId, string? Attribute)
{
    public string EntryKey => Attribute is null
        ? EntryKeys.Message(FluentId)
        : EntryKeys.MessageAttribute(FluentId, Attribute);
}

public sealed record PrototypeFieldMapping(
    string Field,
    PrototypeValueKind Kind,
    string Value,
    PrototypeKeyTarget? Target);

/// <summary>Відомі ключі FTL (з наявного скану локалі): дозволяють відрізнити посилання від звичайного тексту.</summary>
public sealed class KnownFluentKeys
{
    private readonly HashSet<string> _messages = new(StringComparer.Ordinal);
    private readonly HashSet<string> _attributes = new(StringComparer.Ordinal);
    private readonly HashSet<string> _entryKeys = new(StringComparer.Ordinal);

    public KnownFluentKeys(IEnumerable<FtlEntry> entries)
    {
        foreach (FtlEntry entry in entries)
        {
            _entryKeys.Add(entry.EntryKey);
            if (entry.EntryKind is EntryKind.Message or EntryKind.Term)
            {
                _messages.Add(entry.FluentId);
            }
            else if (entry.AttributeName is not null)
            {
                _attributes.Add(entry.FluentId + "." + entry.AttributeName);
            }
        }
    }

    public IReadOnlySet<string> MessageIds => _messages;

    public IReadOnlySet<string> EntryKeys => _entryKeys;

    public bool IsKnownMessage(string id) => _messages.Contains(id);

    public bool IsKnownAttribute(string id, string attribute) => _attributes.Contains(id + "." + attribute);

    public bool ContainsEntryKey(string entryKey) => _entryKeys.Contains(entryKey);

    public static KnownFluentKeys FromEntries(IEnumerable<FtlEntry> entries) => new(entries);
}

/// <summary>
/// Зіставляє поля YAML-прототипів зі стандартними FTL-ключами SS14.
/// Якщо в YAML уже стоїть ключ (напр. <c>seeds-holymelon-name</c> або <c>ent-ActionX.desc</c>) — це
/// <see cref="PrototypeValueKind.Reference"/>: ключ уже є в FTL, його не генеруємо. Якщо текст звичайний —
/// <see cref="PrototypeValueKind.Literal"/> зі стандартним ключем для типу прототипу:
/// entity → <c>ent-&lt;Id&gt;</c> (+ <c>.desc</c>, <c>.suffix</c>), seed → <c>seeds-&lt;id&gt;-name</c>,
/// reagent → <c>reagent-name-&lt;id&gt;</c>, job → <c>job-name-&lt;id&gt;</c>, species → <c>species-name-&lt;id&gt;</c>.
/// Невідомі типи/поля не отримують вигаданих ключів (Target = null).
/// </summary>
public static class PrototypeKeyMapper
{
    private static readonly Regex FluentIdPattern = new("^[A-Za-z][A-Za-z0-9_-]*$", RegexOptions.Compiled);
    private static readonly Regex AttributePattern = new("^[A-Za-z][A-Za-z0-9_-]*$", RegexOptions.Compiled);

    public static bool IsValidFluentId(string value) => FluentIdPattern.IsMatch(value);

    public static IReadOnlyList<PrototypeFieldMapping> Map(PrototypeDefinition prototype, KnownFluentKeys known)
    {
        ArgumentNullException.ThrowIfNull(prototype);
        ArgumentNullException.ThrowIfNull(known);

        var result = new List<PrototypeFieldMapping>();
        foreach (string field in MappedFields(prototype.Type))
        {
            if (!prototype.Fields.TryGetValue(field, out string? value) || string.IsNullOrWhiteSpace(value))
            {
                continue;
            }

            string trimmed = value.Trim();
            if (TryParseReference(trimmed, known, out PrototypeKeyTarget? reference))
            {
                result.Add(new PrototypeFieldMapping(field, PrototypeValueKind.Reference, trimmed, reference));
                continue;
            }

            PrototypeKeyTarget? target = DefineLiteralTarget(prototype, field);
            result.Add(new PrototypeFieldMapping(field, PrototypeValueKind.Literal, trimmed, target));
        }

        return result;
    }

    /// <summary>Поля прототипу, які взагалі можуть бути локалізованими для цього типу.</summary>
    public static IReadOnlyList<string> MappedFields(string type) => type.ToLowerInvariant() switch
    {
        "entity" => new[] { "name", "description", "suffix" },
        "seed" => new[] { "name", "displayName" },
        "reagent" => new[] { "name", "desc", "description" },
        "job" => new[] { "name", "description" },
        "species" => new[] { "name" },
        _ => Array.Empty<string>(),
    };

    public static bool TryParseReference(string value, KnownFluentKeys known, out PrototypeKeyTarget? target)
    {
        target = null;
        if (value.Length == 0 || value.Any(char.IsWhiteSpace))
        {
            return false;
        }

        int dot = value.IndexOf('.');
        if (dot > 0 && dot < value.Length - 1)
        {
            string id = value[..dot];
            string attribute = value[(dot + 1)..];
            if (IsValidFluentId(id) && AttributePattern.IsMatch(attribute)
                && (known.IsKnownAttribute(id, attribute)
                    || known.IsKnownMessage(id)
                    || id.StartsWith("ent-", StringComparison.Ordinal)))
            {
                target = new PrototypeKeyTarget(id, attribute);
                return true;
            }

            return false;
        }

        if (IsValidFluentId(value)
            && (known.IsKnownMessage(value) || LooksLikeStandardKey(value)))
        {
            target = new PrototypeKeyTarget(value, null);
            return true;
        }

        return false;
    }

    /// <summary>Стандартні префікси ключів SS14, навіть якщо відповідний .ftl не потрапив у скан.</summary>
    private static bool LooksLikeStandardKey(string value) =>
        value.StartsWith("ent-", StringComparison.Ordinal)
        || value.StartsWith("seeds-", StringComparison.Ordinal)
        || value.StartsWith("reagent-name-", StringComparison.Ordinal)
        || value.StartsWith("reagent-desc-", StringComparison.Ordinal)
        || value.StartsWith("job-name-", StringComparison.Ordinal)
        || value.StartsWith("job-description-", StringComparison.Ordinal)
        || value.StartsWith("species-name-", StringComparison.Ordinal);

    public static PrototypeKeyTarget? DefineLiteralTarget(PrototypeDefinition prototype, string field)
    {
        string id = prototype.Id;
        string lower = id.ToLowerInvariant();

        // Некоректний id (напр. з кирилицею) не може стати Fluent-ключем: поле лишається unmapped.
        PrototypeKeyTarget? Target(string fluentId, string? attribute = null) =>
            IsValidFluentId(fluentId) ? new PrototypeKeyTarget(fluentId, attribute) : null;

        switch (prototype.Type.ToLowerInvariant())
        {
            case "entity":
                return field switch
                {
                    "name" => Target("ent-" + id),
                    "description" => Target("ent-" + id, "desc"),
                    "suffix" => Target("ent-" + id, "suffix"),
                    _ => null,
                };
            case "seed":
                return field switch
                {
                    "name" => Target("seeds-" + lower + "-name"),
                    "displayName" => Target("seeds-" + lower + "-display-name"),
                    _ => null,
                };
            case "reagent":
                return field switch
                {
                    "name" => Target("reagent-name-" + lower),
                    "desc" or "description" => Target("reagent-desc-" + lower),
                    _ => null,
                };
            case "job":
                return field switch
                {
                    "name" => Target("job-name-" + lower),
                    "description" => Target("job-description-" + lower),
                    _ => null,
                };
            case "species":
                return field == "name" ? Target("species-name-" + lower) : null;
            default:
                return null;
        }
    }
}
