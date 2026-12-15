using Discord;
using Localization.Manager.Voting;
// Явний аліас: Discord.Poll (Discord.Net) конфліктує з Localization.Manager.Voting.Poll (CS0104).
using Poll = Localization.Manager.Voting.Poll;

namespace Localization.DiscordBot.Formatting;

/// <summary>Збирає embed повідомлення голосування. Лише подання — жодної логіки рішень.</summary>
public static class PollEmbeds
{
    public static Embed Build(Poll poll, VoteResult current, string? iconUrl = null)
    {
        var closed = poll.Status == PollStatus.Closed;
        var result = closed ? poll.Result ?? current : current;

        var color = !closed ? Color.Blue
            : result.Outcome == VoteOutcome.Approved ? Color.Green
            : Color.Orange;

        var builder = new EmbedBuilder()
            .WithTitle(PollTextFormatter.Truncate(poll.Title, 250))
            .WithColor(color);

        if (!string.IsNullOrWhiteSpace(iconUrl))
            builder.WithImageUrl(iconUrl);

        if (!string.IsNullOrWhiteSpace(poll.Description))
            builder.WithDescription(PollTextFormatter.Truncate(poll.Description, 3500));

        if (closed)
        {
            var at = (poll.ClosedAt ?? poll.ClosesAt).ToUnixTimeSeconds();
            builder.AddField("🏁 Завершено", $"<t:{at}:f>", inline: true);
        }
        else
        {
            var at = poll.ClosesAt.ToUnixTimeSeconds();
            builder.AddField("⏳ Завершення", $"<t:{at}:R>\n<t:{at}:f>", inline: true);
        }

        if (ulong.TryParse(poll.CreatedBy, out var authorId))
            builder.AddField("👤 Автор", $"<@{authorId}>", inline: true);

        builder.AddField("🗳️ Голосуючих", result.VoterCount.ToString(), inline: true);
        builder.AddField("📋 Правила", PollTextFormatter.Truncate(PollTextFormatter.RulesBlock(poll.Policy), 1000));

        if (closed)
        {
            var lines = PollTextFormatter.ResultLines(poll, result, markWinners: true);
            builder.AddField("📊 Результати", PollTextFormatter.Truncate(string.Join("\n", lines), 1000));
            builder.AddField("Підсумок", PollTextFormatter.Truncate(PollTextFormatter.OutcomeText(poll, result), 1000));
        }
        else if (poll.Policy.ShowLiveResults)
        {
            var lines = PollTextFormatter.ResultLines(poll, result, markWinners: false);
            builder.AddField("📊 Поточні результати", PollTextFormatter.Truncate(string.Join("\n", lines), 1000));
        }

        var footer = $"ID: {poll.ShortId}";
        if (!string.IsNullOrEmpty(poll.TemplateName))
            footer += $" · шаблон: {poll.TemplateName}";
        builder.WithFooter(footer);

        return builder.Build();
    }
}
