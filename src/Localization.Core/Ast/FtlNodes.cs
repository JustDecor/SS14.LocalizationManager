using System.Text.Json.Serialization;

namespace Localization.Core.Ast;

// Власне структурне представлення Fluent-значення.
// Воно навмисно НЕ залежить від типів Linguini: решта системи (БД, Manager, Discord)
// працює з цією моделлю, а Linguini використовується лише в адаптері FtlReader.

/// <summary>Fluent-шаблон: послідовність текстових фрагментів та placeables.</summary>
public sealed record FtlPattern(IReadOnlyList<FtlNode> Elements);

[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(TextNode), "text")]
[JsonDerivedType(typeof(PlaceableNode), "placeable")]
[JsonDerivedType(typeof(VariableNode), "variable")]
[JsonDerivedType(typeof(StringLiteralNode), "string")]
[JsonDerivedType(typeof(NumberLiteralNode), "number")]
[JsonDerivedType(typeof(FunctionCallNode), "function")]
[JsonDerivedType(typeof(MessageReferenceNode), "message-ref")]
[JsonDerivedType(typeof(TermReferenceNode), "term-ref")]
[JsonDerivedType(typeof(SelectNode), "select")]
[JsonDerivedType(typeof(UnsupportedNode), "unsupported")]
public abstract record FtlNode;

/// <summary>Звичайний текст значення. Пробіли всередині збережені (відступи знято за правилами Fluent).</summary>
public sealed record TextNode(string Text) : FtlNode;

/// <summary>Placeable <c>{ ... }</c>. Вкладений placeable має Expression типу <see cref="PlaceableNode"/>.</summary>
public sealed record PlaceableNode(FtlNode Expression) : FtlNode;

/// <summary>Змінна <c>$name</c>. Name — без знака долара.</summary>
public sealed record VariableNode(string Name) : FtlNode;

/// <summary>Рядковий літерал <c>"..."</c>. Value — вміст між лапками, escape-послідовності не розкриваються.</summary>
public sealed record StringLiteralNode(string Value) : FtlNode;

public sealed record NumberLiteralNode(string Value) : FtlNode;

public sealed record FunctionCallNode(string Name, FtlCallArguments Arguments) : FtlNode;

/// <summary>Посилання на message: <c>id</c> або <c>id.attr</c>.</summary>
public sealed record MessageReferenceNode(string Id, string? Attribute) : FtlNode;

/// <summary>Посилання на term. Id — без провідного дефіса.</summary>
public sealed record TermReferenceNode(string Id, string? Attribute, FtlCallArguments? Arguments) : FtlNode;

public sealed record SelectNode(FtlNode Selector, IReadOnlyList<FtlVariant> Variants) : FtlNode;

/// <summary>Конструкція, яку адаптер не зміг відобразити (наприклад, експериментальне посилання Linguini).</summary>
public sealed record UnsupportedNode(string Description) : FtlNode;

public sealed record FtlVariant(string Key, bool IsNumericKey, bool IsDefault, FtlPattern Value);

public sealed record FtlCallArguments(IReadOnlyList<FtlNode> Positional, IReadOnlyList<FtlNamedArgument> Named);

public sealed record FtlNamedArgument(string Name, FtlNode Value);
