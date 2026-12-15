using Localization.Database.Translation;
using Localization.Manager.Translation;

namespace Localization.Database.Tests;

/// <summary>Потребує Linguini (NuGet).</summary>
public class FtlProposalValidatorTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 14, 12, 0, 0, TimeSpan.Zero);
    private readonly FtlProposalValidator _validator = new();

    private static EntryDetails Details(string key, string sourceText, string rawBlock) =>
        new(new EntryInfo(key, Array.Empty<string>(), sourceText.Length, null, Array.Empty<CandidateInfo>(), false, false, false, null, T0),
            sourceText, "H1", "a.ftl", 1, rawBlock);

    private static readonly EntryDetails Greeting = Details("Message:greet", "Hello, { $name }!", "greet = Hello, { $name }!");

    [Fact]
    public void Valid_TranslationKeepingVariable_Passes() =>
        Assert.True(_validator.Validate(Greeting, "Привіт, { $name }!").IsValid);

    [Fact]
    public void MissingVariable_IsError() =>
        Assert.False(_validator.Validate(Greeting, "Привіт!").IsValid);

    [Fact]
    public void UnknownVariable_IsError() =>
        Assert.False(_validator.Validate(Greeting, "Привіт, { $user }!").IsValid);

    [Fact]
    public void UnbalancedBraces_IsError() =>
        Assert.False(_validator.Validate(Greeting, "Привіт, { $name !").IsValid);

    [Fact]
    public void IdenticalToSource_AndLatinOnly_AreErrors()
    {
        Assert.False(_validator.Validate(Greeting, "Hello, { $name }!").IsValid);
        Assert.False(_validator.Validate(Greeting, "Hallo, { $name }!").IsValid);
    }

    [Fact]
    public void InjectedAttributeLine_IsRejected()
    {
        // Рядок «.desc = …» усередині тексту створив би другу одиницю в записі.
        Assert.False(_validator.Validate(Greeting, "Привіт, { $name }!\n.desc = зайве").IsValid);
    }

    [Fact]
    public void MultilineText_IsAccepted()
    {
        EntryDetails multi = Details("Message:m", "Line one\nLine two", "m =\n    Line one\n    Line two");
        Assert.True(_validator.Validate(multi, "Перший рядок\nДругий рядок").IsValid);
    }

    [Fact]
    public void AttributeEntry_IsValidatedAsAttribute()
    {
        EntryDetails attr = Details("MessageAttribute:item:desc", "A red tank.", "item = tank\n    .desc = A red tank.");
        Assert.True(_validator.Validate(attr, "Червоний балон.").IsValid);
    }

    [Theory]
    [InlineData("Message:a", "a", null)]
    [InlineData("Term:t", "-t", null)]
    [InlineData("MessageAttribute:a:desc", "a", "desc")]
    [InlineData("TermAttribute:t:x", "-t", "x")]
    public void TryParseKey_SupportedKinds(string key, string header, string? attribute)
    {
        Assert.True(FtlProposalValidator.TryParseKey(key, out string? h, out string? a));
        Assert.Equal(header, h);
        Assert.Equal(attribute, a);
    }

    [Fact]
    public void TryParseKey_Garbage_IsRejected()
    {
        Assert.False(FtlProposalValidator.TryParseKey("Weird", out _, out _));
        Assert.False(FtlProposalValidator.TryParseKey("Message:a:b", out _, out _));
    }

    [Fact]
    public void IndentContinuation_IndentsAllButFirstLine_KeepsBlankLines() =>
        Assert.Equal("a\n    b\n\n    c", FtlProposalValidator.IndentContinuation("a\nb\n\nc"));
}
