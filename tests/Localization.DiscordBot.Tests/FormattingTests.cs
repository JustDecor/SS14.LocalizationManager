using System.Text.RegularExpressions;
using Localization.DiscordBot.Formatting;
using Localization.Manager.Voting;

namespace Localization.DiscordBot.Tests;

internal static class Polls
{
    public static (VoteEngine Engine, Poll Poll) Create(VotePolicy? policy = null, int options = 2)
    {
        var engine = new VoteEngine();
        var poll = engine.CreatePoll(new CreatePollRequest
        {
            Title = "Test",
            CreatedBy = "1",
            Options = Enumerable.Range(1, options).Select(i => new PollOption($"o{i}", $"Option {i}")).ToList(),
            Policy = policy ?? new VotePolicy(),
        });
        return (engine, poll);
    }

    public static void Vote(VoteEngine engine, Poll poll, string voter, params string[] optionIds) =>
        Assert.True(engine.Cast(poll, new Voter(voter), optionIds).Success);
}

public class CustomIdTests
{
    // Discord.Net перетворює '*' на lazy-захоплення; для перевірки узгодженості моделюємо це регулярним виразом.
    private static Regex ToRegex(string pattern) =>
        new("^" + Regex.Escape(pattern).Replace("\\*", "(.+?)") + "$");

    [Fact]
    public void Vote_RoundTrips_ThroughPattern()
    {
        var m = ToRegex(CustomIds.VotePattern).Match(CustomIds.Vote("ab12cd34", "o7"));
        Assert.True(m.Success);
        Assert.Equal("ab12cd34", m.Groups[1].Value);
        Assert.Equal("o7", m.Groups[2].Value);
    }

    [Fact]
    public void Select_Mine_Results_RoundTrip()
    {
        Assert.Equal("ab12cd34", ToRegex(CustomIds.SelectPattern).Match(CustomIds.Select("ab12cd34")).Groups[1].Value);
        Assert.Equal("ab12cd34", ToRegex(CustomIds.MinePattern).Match(CustomIds.Mine("ab12cd34")).Groups[1].Value);
        Assert.Equal("ab12cd34", ToRegex(CustomIds.ResultsPattern).Match(CustomIds.Results("ab12cd34")).Groups[1].Value);
    }

    [Fact]
    public void Patterns_DoNotOverlap()
    {
        var ids = new[]
        {
            CustomIds.Vote("ab12cd34", "o1"), CustomIds.Select("ab12cd34"),
            CustomIds.Mine("ab12cd34"), CustomIds.Results("ab12cd34"),
        };
        var patterns = new[] { CustomIds.VotePattern, CustomIds.SelectPattern, CustomIds.MinePattern, CustomIds.ResultsPattern };

        for (var i = 0; i < ids.Length; i++)
            for (var j = 0; j < patterns.Length; j++)
                Assert.Equal(i == j, ToRegex(patterns[j]).IsMatch(ids[i]));
    }

    [Fact]
    public void RealPollIds_FitDiscordLimit()
    {
        var (_, poll) = Polls.Create(options: VoteEngine.MaxOptions);
        foreach (var o in poll.Options)
            Assert.True(CustomIds.Vote(poll.ShortId, o.Id).Length <= 100);
    }
}

public class OptionParserTests
{
    [Fact]
    public void ParseLabels_SplitsAndTrims()
    {
        Assert.Equal(new[] { "Так", "Ні", "Утримався" }, OptionParser.ParseLabels("Так; Ні ;;\nУтримався"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ;  ; ")]
    public void ParseLabels_EmptyInput_GivesNothing(string? input)
    {
        Assert.Empty(OptionParser.ParseLabels(input));
    }

    [Fact]
    public void TryParseNumbers_Valid_IsZeroBased_AndDeduplicated()
    {
        Assert.True(OptionParser.TryParseNumbers("1, 3,1", 3, out var idx, out _));
        Assert.Equal(new[] { 0, 2 }, idx);
    }

    [Theory]
    [InlineData("")]
    [InlineData("0")]
    [InlineData("4")]
    [InlineData("a")]
    [InlineData("1,x")]
    public void TryParseNumbers_Invalid_ReturnsError(string input)
    {
        Assert.False(OptionParser.TryParseNumbers(input, 3, out var idx, out var error));
        Assert.Empty(idx);
        Assert.NotEmpty(error);
    }
}

public class ValidatorTests
{
    [Fact]
    public void Valid_Input_HasNoErrors()
    {
        Assert.Empty(DiscordInputValidator.ValidateCreate("Питання", "опис", new[] { "A", "B" }));
    }

    [Fact]
    public void EmptyTitle_LongTitle_Reported()
    {
        Assert.NotEmpty(DiscordInputValidator.ValidateCreate(" ", null, new[] { "A", "B" }));
        Assert.NotEmpty(DiscordInputValidator.ValidateCreate(new string('x', 201), null, new[] { "A", "B" }));
    }

    [Fact]
    public void LongLabel_Reported()
    {
        Assert.NotEmpty(DiscordInputValidator.ValidateCreate("T", null, new[] { new string('x', 81), "B" }));
        Assert.Empty(DiscordInputValidator.ValidateCreate("T", null, new[] { new string('x', 80), "B" }));
    }

    [Fact]
    public void DuplicateLabels_AreCaseInsensitive()
    {
        Assert.NotEmpty(DiscordInputValidator.ValidateCreate("T", null, new[] { "Так", "так" }));
    }

    [Fact]
    public void LongDescription_Reported()
    {
        Assert.NotEmpty(DiscordInputValidator.ValidateCreate("T", new string('x', 1501), new[] { "A", "B" }));
    }
}

public class TextFormatterTests
{
    [Fact]
    public void Truncate_ShortStringUnchanged_LongGetsEllipsis()
    {
        Assert.Equal("abc", PollTextFormatter.Truncate("abc", 5));
        Assert.Equal("abc…", PollTextFormatter.Truncate("abcdef", 4));
        Assert.Equal("", PollTextFormatter.Truncate(null, 4));
    }

    [Fact]
    public void Truncate_DoesNotSplitSurrogatePair()
    {
        // "😀" займає 2 char (індекси 2–3); обрізання на 4 дало б половину пари.
        var result = PollTextFormatter.Truncate("ab😀cd", 4);
        Assert.Equal("ab…", result);
    }

    [Fact]
    public void Bar_Shapes()
    {
        Assert.Equal("█████░░░░░", PollTextFormatter.Bar(1, 2));
        Assert.Equal("██████████", PollTextFormatter.Bar(3, 3));
        Assert.Equal("░░░░░░░░░░", PollTextFormatter.Bar(0, 0));
        Assert.Equal("░░░░░░░░░░", PollTextFormatter.Bar(0, 5));
    }

    [Fact]
    public void RulesText_DefaultPolicy()
    {
        Assert.Equal(
            "один варіант · мін. голосуючих: 2 · поріг: 60% · голос можна змінити",
            PollTextFormatter.RulesText(new VotePolicy()));
    }

    [Fact]
    public void RulesBlock_IsBulletList()
    {
        var text = PollTextFormatter.RulesBlock(new VotePolicy());

        Assert.StartsWith("• один варіант", text, StringComparison.Ordinal);
        Assert.Contains("\n• мін. голосуючих: 2", text, StringComparison.Ordinal);
    }

    [Fact]
    public void PollEmbed_ShowsRulesAndMetrics()
    {
        var (engine, poll) = Polls.Create();
        Discord.Embed embed = PollEmbeds.Build(poll, engine.Evaluate(poll));

        Assert.Contains(embed.Fields, f => f.Name == "📋 Правила" && f.Value.Contains("• один варіант", StringComparison.Ordinal));
        Assert.Contains(embed.Fields, f => f.Name == "🗳️ Голосуючих");
        Assert.Contains(embed.Fields, f => f.Name == "⏳ Завершення");
    }

    [Fact]
    public void RulesText_MultiChoice_MentionsLimitsAndRestrictions()
    {
        var text = PollTextFormatter.RulesText(new VotePolicy
        {
            Mode = SelectionMode.MultiChoice,
            MaxChoicesPerVoter = 3,
            Resolution = ResolutionMode.AllAboveThreshold,
            ApprovalPercent = 33.5m,
            AllowChangeVote = false,
            AuthorCanVote = false,
            EligibleGroups = new[] { "1" },
        });

        Assert.Contains("до 3 варіантів", text);
        Assert.Contains("33.5%", text);
        Assert.Contains("змінити не можна", text);
        Assert.Contains("усі варіанти вище порога", text);
        Assert.Contains("автор не голосує", text);
        Assert.Contains("дозволених ролей", text);
    }

    [Fact]
    public void ResultLines_ShowCountsPercentAndWinnerMark()
    {
        var (engine, poll) = Polls.Create();
        Polls.Vote(engine, poll, "a", "o1");
        Polls.Vote(engine, poll, "b", "o1");
        Polls.Vote(engine, poll, "c", "o2");
        var result = engine.Close(poll);

        var lines = PollTextFormatter.ResultLines(poll, result, markWinners: true);

        Assert.Equal(2, lines.Count);
        Assert.Contains("🏆", lines[0]);
        Assert.Contains("Option 1 — 2 (66.7%)", lines[0]);
        Assert.DoesNotContain("🏆", lines[1]);
        Assert.Contains("Option 2 — 1 (33.3%)", lines[1]);
    }

    [Fact]
    public void ResultLines_WithoutMarkWinners_HasNoTrophy()
    {
        var (engine, poll) = Polls.Create();
        Polls.Vote(engine, poll, "a", "o1");
        Polls.Vote(engine, poll, "b", "o1");
        var lines = PollTextFormatter.ResultLines(poll, engine.Evaluate(poll), markWinners: false);
        Assert.All(lines, l => Assert.DoesNotContain("🏆", l));
    }

    [Fact]
    public void Outcome_Approved_ShowsWinnerAndPercent()
    {
        var (engine, poll) = Polls.Create();
        Polls.Vote(engine, poll, "a", "o1");
        Polls.Vote(engine, poll, "b", "o1");
        Polls.Vote(engine, poll, "c", "o2");
        var text = PollTextFormatter.OutcomeText(poll, engine.Close(poll));

        Assert.Contains("Прийнято", text);
        Assert.Contains("Option 1", text);
        Assert.Contains("66.7%", text);
    }

    [Fact]
    public void Outcome_Tie_NeedsReview_WithReason()
    {
        var (engine, poll) = Polls.Create();
        Polls.Vote(engine, poll, "a", "o1");
        Polls.Vote(engine, poll, "b", "o2");
        var text = PollTextFormatter.OutcomeText(poll, engine.Close(poll));

        Assert.Contains("перегляд", text);
        Assert.Contains("нічия", text);
    }

    [Fact]
    public void Outcome_NoVotes_NamesReason()
    {
        var (engine, poll) = Polls.Create();
        Assert.Contains("ніхто не проголосував", PollTextFormatter.OutcomeText(poll, engine.Close(poll)));
    }

    [Fact]
    public void Outcome_AdminOverride_ShowsAdminAndComment()
    {
        var (engine, poll) = Polls.Create();
        var result = engine.AdminOverride(poll, "999", new[] { "o2" }, "так вирішили");
        var text = PollTextFormatter.OutcomeText(poll, result);

        Assert.Contains("<@999>", text);
        Assert.Contains("Option 2", text);
        Assert.Contains("так вирішили", text);
    }

    [Fact]
    public void Outcome_MultiChoice_ListsAllWinners()
    {
        var (engine, poll) = Polls.Create(new VotePolicy
        {
            Mode = SelectionMode.MultiChoice,
            MaxChoicesPerVoter = 2,
            Resolution = ResolutionMode.AllAboveThreshold,
            ApprovalPercent = 50m,
        }, options: 3);
        Polls.Vote(engine, poll, "a", "o1", "o2");
        Polls.Vote(engine, poll, "b", "o1", "o2");

        var text = PollTextFormatter.OutcomeText(poll, engine.Close(poll));
        Assert.Contains("Пройшли", text);
        Assert.Contains("Option 1", text);
        Assert.Contains("Option 2", text);
    }

    [Fact]
    public void CastText_CoversEveryStatus_WithNonEmptyText()
    {
        var (_, poll) = Polls.Create();
        foreach (var status in Enum.GetValues<CastStatus>())
        {
            var text = PollTextFormatter.CastText(poll, new CastResult(status, new[] { "o1" }));
            Assert.False(string.IsNullOrWhiteSpace(text), status.ToString());
        }
    }

    [Fact]
    public void CastText_Accepted_NamesChosenOption()
    {
        var (_, poll) = Polls.Create();
        var text = PollTextFormatter.CastText(poll, new CastResult(CastStatus.Accepted, new[] { "o2" }));
        Assert.Contains("Option 2", text);
    }

    [Fact]
    public void CastText_TooManyChoices_ShowsLimit()
    {
        var (_, poll) = Polls.Create(new VotePolicy { Mode = SelectionMode.MultiChoice, MaxChoicesPerVoter = 2 }, options: 3);
        var text = PollTextFormatter.CastText(poll, new CastResult(CastStatus.TooManyChoices, Array.Empty<string>()));
        Assert.Contains("2", text);
    }

    [Fact]
    public void Labels_UnknownId_FallsBackToId()
    {
        var (_, poll) = Polls.Create();
        Assert.Equal("Option 1, zzz", PollTextFormatter.Labels(poll, new[] { "o1", "zzz" }));
    }
}
