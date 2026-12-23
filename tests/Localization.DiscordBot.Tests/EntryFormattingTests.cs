using Localization.DiscordBot.Formatting;
using Localization.Manager.Reporting;
using Localization.Manager.Translation;

namespace Localization.DiscordBot.Tests;

public class EntryFormattingTests
{
    private static CandidateLine Line(string text, CandidateOrigin origin, string? source, int n = 1) => new("id", text, origin, source, n);

    [Fact]
    public void OriginLabel_UserWithDiscordId_IsMention_OthersByKind()
    {
        Assert.Equal("пропозиція <@123>", EntryTextFormatter.OriginLabel(Line("a", CandidateOrigin.User, "123")));
        Assert.Equal("пропозиція користувача", EntryTextFormatter.OriginLabel(Line("a", CandidateOrigin.User, "abc")));
        Assert.Equal("сервер Alpha", EntryTextFormatter.OriginLabel(Line("a", CandidateOrigin.Repository, "Alpha")));
        Assert.Equal("адміністратор", EntryTextFormatter.OriginLabel(Line("a", CandidateOrigin.Admin, null)));
    }

    [Fact]
    public void CandidateList_NumbersVariants_AndShowsSupporters()
    {
        string text = EntryTextFormatter.CandidateList(new[]
        {
            Line("Привіт", CandidateOrigin.Repository, "A", 2),
            Line("Вітаю\nвас", CandidateOrigin.User, "5"),
        });

        Assert.True(text.StartsWith("**1.** Привіт — сервер A ×2", StringComparison.Ordinal));
        Assert.True(text.Contains("**2.** Вітаю вас — пропозиція <@5>", StringComparison.Ordinal));
        Assert.Equal("Варіантів ще немає.", EntryTextFormatter.CandidateList(Array.Empty<CandidateLine>()));
    }

    [Fact]
    public void CodeBlock_NeutralizesBackticks_AndTruncates()
    {
        string block = EntryTextFormatter.CodeBlock("a```b", 100);
        Assert.False(block.Substring(4, block.Length - 8).Contains("```", StringComparison.Ordinal));
        Assert.True(EntryTextFormatter.CodeBlock(new string('x', 5000), 50).Length < 70);
    }

    [Fact]
    public void QueueText_EmptyAndFilled()
    {
        Assert.Equal("Черга порожня.", EntryTextFormatter.QueueText(Array.Empty<QueueItem>()));
        var info = new EntryInfo("Message:a", Array.Empty<string>(), 1, null, Array.Empty<CandidateInfo>(), false, false, false, null, DateTimeOffset.UnixEpoch);
        string text = EntryTextFormatter.QueueText(new[] { new QueueItem(info, EntryState.Untranslated, QueuePriority.NoCandidates) });
        Assert.Equal("1. `Message:a` — без перекладу", text);
    }

    [Fact]
    public void QueueLine_ShowsVariantCount()
    {
        var candidates = new[]
        {
            new CandidateInfo("a", "Привіт", CandidateOrigin.Repository, "srv", CandidateStatus.Active, true, DateTimeOffset.UnixEpoch),
            new CandidateInfo("b", "Вітаю", CandidateOrigin.Repository, "srv", CandidateStatus.Active, true, DateTimeOffset.UnixEpoch),
        };
        var info = new EntryInfo("Message:a", Array.Empty<string>(), 1, null, candidates, false, false, false, null, DateTimeOffset.UnixEpoch);

        string text = EntryTextFormatter.QueueLine(2, new QueueItem(info, EntryState.CandidatesAvailable, QueuePriority.CandidatesNotApproved));

        Assert.Equal("2. `Message:a` — є варіанти · варіантів: 2", text);
    }

    [Fact]
    public void SettingsText_DescribesQueueAndAutomation()
    {
        var queue = new Localization.Manager.Translation.TranslationQueueOptions
        {
            PreferVariants = true,
            MinVariants = 2,
            RepeatShowInterval = TimeSpan.FromDays(3),
        };

        string text = EntryTextFormatter.SettingsText(queue, 10, automationEnabled: true, TimeSpan.FromMinutes(30), 555);

        Assert.Contains("Мінімум варіантів: 2", text, StringComparison.Ordinal);
        Assert.Contains("Пауза повторного показу: 3", text, StringComparison.Ordinal);
        Assert.Contains("Стан: увімкнено", text, StringComparison.Ordinal);
        Assert.Contains("Період: 30 хв", text, StringComparison.Ordinal);
        Assert.Contains("<#555>", text, StringComparison.Ordinal);
        Assert.Contains("не створюються", text, StringComparison.Ordinal);

        string enabled = EntryTextFormatter.SettingsText(queue, 10, true, TimeSpan.FromMinutes(30), 555, recreateDeleted: true);
        Assert.Contains("створюються заново", enabled, StringComparison.Ordinal);
    }

    [Fact]
    public void StatusText_UsesInvariantPercent_AndShortCommit()
    {
        string text = EntryTextFormatter.StatusText(new ProgressSnapshot(DateTimeOffset.UnixEpoch, 10, 4, 3, 2, 1, 40m, "abcdef1234567"));
        Assert.True(text.Contains("**40.0%** (4 / 10)", StringComparison.Ordinal));
        Assert.True(text.Contains("`abcdef1`", StringComparison.Ordinal));
    }

    [Fact]
    public void ProposalReply_ShowsErrorsOrWarnings()
    {
        var bad = new ProposalOutcome(ProposalResult.InvalidStructure, null, new[] { "VAL001: немає $x" }, Array.Empty<string>());
        string badText = EntryTextFormatter.ProposalReply(bad);
        Assert.True(badText.StartsWith("❌", StringComparison.Ordinal) && badText.Contains("VAL001", StringComparison.Ordinal));

        var proposal = new TranslationProposal("p", "k", "t", "h", "1", ProposalStatus.Active, DateTimeOffset.UnixEpoch, Array.Empty<string>());
        var ok = new ProposalOutcome(ProposalResult.Accepted, proposal, Array.Empty<string>(), new[] { "VAL005: функції" }, EntryState.Voting);
        string okText = EntryTextFormatter.ProposalReply(ok);
        Assert.True(okText.StartsWith("✅", StringComparison.Ordinal));
        Assert.True(okText.Contains("VAL005", StringComparison.Ordinal) && okText.Contains("Голосування вже триває", StringComparison.Ordinal));

        string addedText = EntryTextFormatter.ProposalReply(ok, addedToVoting: true);
        Assert.Contains("додано варіантом", addedText, StringComparison.Ordinal);
    }

    [Fact]
    public void StartVotingReason_CoversFailures()
    {
        foreach (StartVotingResult r in Enum.GetValues<StartVotingResult>())
        {
            Assert.Equal(r == StartVotingResult.Started, EntryTextFormatter.StartVotingReason(r).Length == 0);
        }
    }

    [Fact]
    public void PollDescription_ContainsSourceAndVariants()
    {
        var view = new EntryView("Message:a", EntryState.CandidatesAvailable, "Hello", null, null, Array.Empty<string>(), null,
            new[] { Line("Привіт", CandidateOrigin.Repository, "A"), Line("Вітаю", CandidateOrigin.Repository, "B") }, Array.Empty<TranslationDecision>());
        string text = EntryTextFormatter.PollDescription(view);
        Assert.True(text.Contains("Hello", StringComparison.Ordinal) && text.Contains("**2.** Вітаю", StringComparison.Ordinal));
        Assert.Contains("**Оригінал**\n```\nHello\n```\n\n**Варіанти**", text, StringComparison.Ordinal);
    }
}
