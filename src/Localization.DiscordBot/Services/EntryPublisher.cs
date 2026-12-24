using Discord;
using Discord.WebSocket;
using Localization.DiscordBot.Configuration;
using Localization.DiscordBot.Formatting;
using Localization.Manager.Translation;
using Localization.Manager.Voting;
// Явний аліас: Discord.Poll (Discord.Net) конфліктує з Localization.Manager.Voting.Poll (CS0104).
using Poll = Localization.Manager.Voting.Poll;

namespace Localization.DiscordBot.Services;

public enum EntryPublishKind
{
    Voting,
    Card,
    Refused,
}

public sealed record EntryPublishOutcome(EntryPublishKind Kind, string Message, Poll? Poll = null);

/// <summary>
/// Публікує запис у каналі: якщо є ≥2 придатні варіанти — голосування з кнопками, інакше картка
/// з кнопкою «Запропонувати переклад». Правил вибору тут немає: вони в <see cref="EntryCommandService"/>.
/// </summary>
public sealed class EntryPublisher
{
    private readonly DiscordSocketClient _client;
    private readonly EntryCommandService _entries;
    private readonly PollMessagePublisher _polls;
    private readonly VoteEngine _engine;
    private readonly EntryIconProvider? _icons;
    private readonly BotOptions? _options;
    private readonly IEntryShowStore? _shows;

    public EntryPublisher(
        DiscordSocketClient client,
        EntryCommandService entries,
        PollMessagePublisher polls,
        VoteEngine engine,
        EntryIconProvider? icons = null,
        BotOptions? options = null,
        IEntryShowStore? shows = null)
    {
        _client = client;
        _entries = entries;
        _polls = polls;
        _engine = engine;
        _icons = icons;
        _options = options;
        _shows = shows;
    }

    public async Task<EntryPublishOutcome> PublishAsync(string entryKey, ulong channelId, string createdBy)
    {
        EntryView? view = await Task.Run(() => _entries.Describe(entryKey));
        if (view is null)
            return new EntryPublishOutcome(EntryPublishKind.Refused, "Такого запису немає в поточному джерелі.");
        if (view.State == EntryState.Approved)
        {
            _shows?.MarkShown(view.EntryKey, DateTimeOffset.UtcNow);
            return new EntryPublishOutcome(EntryPublishKind.Refused, "Запис уже затверджено.");
        }
        if (view.State == EntryState.Voting)
        {
            _shows?.MarkShown(view.EntryKey, DateTimeOffset.UtcNow);
            return new EntryPublishOutcome(EntryPublishKind.Refused, "Для цього запису голосування вже триває.");
        }

        if (view.Candidates.Count >= 2)
            return await PublishVotingAsync(view, channelId, createdBy);

        if (_client.GetChannel(channelId) is not IMessageChannel channel)
            return new EntryPublishOutcome(EntryPublishKind.Refused, $"Канал {channelId} не знайдено або бот не має до нього доступу.");

        EntryIcon? icon = _icons?.Get(view.EntryKey);
        string? iconUrl = icon is null ? null : $"attachment://{icon.FileName}";
        if (icon is null)
        {
            await channel.SendMessageAsync(
                embed: EntryEmbeds.Build(view),
                components: EntryComponents.Card(view.EntryKey),
                allowedMentions: AllowedMentions.None);
        }
        else
        {
            using var stream = new MemoryStream(icon.Bytes, writable: false);
            var attachment = new FileAttachment(stream, icon.FileName);
            await channel.SendFilesAsync(
                new[] { attachment },
                embed: EntryEmbeds.Build(view, iconUrl),
                components: EntryComponents.Card(view.EntryKey),
                allowedMentions: AllowedMentions.None);
        }

        _shows?.MarkShown(view.EntryKey, DateTimeOffset.UtcNow);
        return new EntryPublishOutcome(EntryPublishKind.Card, "Картку запису опубліковано.");
    }

    private async Task<EntryPublishOutcome> PublishVotingAsync(EntryView view, ulong channelId, string createdBy)
    {
        StartVotingOutcome started;
        try
        {
            VotePolicy policy = _options?.WithVoterWeights(_options.ApplyCommunityPreset(new VotePolicy())) ?? new VotePolicy();
            started = await Task.Run(() => _entries.StartVoting(view.EntryKey, createdBy, policy, EntryTextFormatter.PollDescription(view)));
        }
        catch (PollConflictException ex)
        {
            _shows?.MarkShown(view.EntryKey, DateTimeOffset.UtcNow);
            return new EntryPublishOutcome(EntryPublishKind.Refused, ex.Message);
        }

        if (!started.Success)
        {
            _shows?.MarkShown(view.EntryKey, DateTimeOffset.UtcNow);
            return new EntryPublishOutcome(EntryPublishKind.Refused, EntryTextFormatter.StartVotingReason(started.Result));
        }

        Poll poll = started.Poll!;
        try
        {
            await _polls.PublishAsync(poll, channelId);
        }
        catch (Exception ex)
        {
            // Як у /poll create: не лишаємо відкритого голосування без повідомлення.
            _engine.Close(poll);
            Console.Error.WriteLine($"[entry publish] публікація не вдалась: {ex}");
            return new EntryPublishOutcome(EntryPublishKind.Refused, $"Не вдалося опублікувати голосування: {ex.Message}");
        }

        _shows?.MarkShown(view.EntryKey, DateTimeOffset.UtcNow);
        return new EntryPublishOutcome(EntryPublishKind.Voting, $"Голосування створено: `{poll.ShortId}`.", poll);
    }
}
