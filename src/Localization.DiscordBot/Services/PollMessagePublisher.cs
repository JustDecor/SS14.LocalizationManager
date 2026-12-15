using System.Net;
using Discord;
using Discord.Net;
using Discord.WebSocket;
using Localization.DiscordBot.Formatting;
using Localization.Manager.Translation;
using Localization.Manager.Voting;
// Явний аліас: Discord.Poll (Discord.Net) конфліктує з Localization.Manager.Voting.Poll (CS0104).
using Poll = Localization.Manager.Voting.Poll;

namespace Localization.DiscordBot.Services;

/// <summary>
/// Єдине місце, яке пише повідомлення голосувань у Discord: публікація, оновлення при кожному голосі,
/// фінальне оголошення. Посилання на повідомлення зберігаються в <see cref="Poll.Metadata"/>.
/// </summary>
public sealed class PollMessagePublisher
{
    public const string ChannelKey = "discord.channelId";
    public const string MessageKey = "discord.messageId";

    /// <summary>Позначка в metadata: підсумок оголошено (щоб після перезапуску не оголошувати двічі й не губити неоголошені).</summary>
    public const string AnnouncedKey = "discord.announced";

    private readonly DiscordSocketClient _client;
    private readonly VoteEngine _engine;
    private readonly EntryIconProvider? _icons;
    private readonly SemaphoreSlim _editGate = new(1, 1);

    // Редагування повідомлення серіалізуються: embed будується всередині lock, тому
    // останній запис завжди відображає найновіший стан (немає гонки «старий стан перекрив новий»).
    // Оголошення підсумку виконується не більше одного разу: команда /poll close і фоновий closer не дублюють його.
    private readonly SemaphoreSlim _announceGate = new(1, 1);

    public PollMessagePublisher(DiscordSocketClient client, VoteEngine engine, EntryIconProvider? icons = null)
    {
        _client = client;
        _engine = engine;
        _icons = icons;
    }

    private EntryIcon? ResolveIcon(Poll poll) =>
        _icons is not null && poll.Metadata.TryGetValue(TranslationWorkflow.MetaEntryKey, out string? entryKey)
            ? _icons.Get(entryKey)
            : null;

    public static bool TryGetLocation(Poll poll, out ulong channelId, out ulong messageId)
    {
        channelId = 0;
        messageId = 0;
        return poll.Metadata.TryGetValue(ChannelKey, out var c) && ulong.TryParse(c, out channelId)
            && poll.Metadata.TryGetValue(MessageKey, out var m) && ulong.TryParse(m, out messageId);
    }

    public static string? MessageUrl(Poll poll, ulong guildId) =>
        TryGetLocation(poll, out var channelId, out var messageId)
            ? $"https://discord.com/channels/{guildId}/{channelId}/{messageId}"
            : null;

    public async Task PublishAsync(Poll poll, ulong channelId)
    {
        if (_client.GetChannel(channelId) is not IMessageChannel channel)
            throw new InvalidOperationException($"Канал {channelId} не знайдено або бот не має до нього доступу.");

        EntryIcon? icon = ResolveIcon(poll);
        string? iconUrl = icon is null ? null : $"attachment://{icon.FileName}";
        var embed = PollEmbeds.Build(poll, _engine.Evaluate(poll), iconUrl);
        var components = PollComponents.Build(poll);

        IUserMessage message;
        if (icon is null)
        {
            message = await channel.SendMessageAsync(embed: embed, components: components);
        }
        else
        {
            using var stream = new MemoryStream(icon.Bytes, writable: false);
            var attachment = new FileAttachment(stream, icon.FileName);
            message = await channel.SendFilesAsync(new[] { attachment }, embed: embed, components: components);
        }

        // Через engine, щоб посилання на повідомлення потрапили в журнал і пережили перезапуск.
        _engine.SetMetadata(poll, ChannelKey, channelId.ToString());
        _engine.SetMetadata(poll, MessageKey, message.Id.ToString());
    }

    /// <summary>
    /// Перевіряє, чи повідомлення відкритого голосування ще існує. Якщо його видалили — надсилає заново
    /// в той самий канал і оновлює збережений messageId. Повертає true, якщо повідомлення відновлено.
    /// </summary>
    public async Task<bool> RecreateIfDeletedAsync(Poll poll)
    {
        if (poll.Status != PollStatus.Open)
            return false;
        if (!TryGetLocation(poll, out var channelId, out var messageId))
            return false;
        if (_client.GetChannel(channelId) is not IMessageChannel channel)
            return false;

        try
        {
            if (await channel.GetMessageAsync(messageId) is not null)
                return false;
        }
        catch (HttpException ex) when (ex.HttpCode == HttpStatusCode.NotFound || ex.DiscordCode == DiscordErrorCode.UnknownMessage)
        {
            // Повідомлення справді видалено — відправляємо заново.
        }

        await PublishAsync(poll, channelId);
        Console.WriteLine($"[poll] повідомлення голосування {poll.ShortId} видалено — надіслано заново.");
        return true;
    }

    /// <summary>Перемальовує повідомлення за поточним станом (кількість голосів, результати, закриття).</summary>
    public async Task RefreshAsync(Poll poll)
    {
        if (!TryGetLocation(poll, out var channelId, out var messageId))
            return;
        if (_client.GetChannel(channelId) is not IMessageChannel channel)
            return;

        await _editGate.WaitAsync();
        try
        {
            if (await channel.GetMessageAsync(messageId) is not IUserMessage message)
                return;

            var closed = poll.Status == PollStatus.Closed;
            EntryIcon? icon = ResolveIcon(poll);
            string? iconUrl = icon is null ? null : $"attachment://{icon.FileName}";
            var embed = PollEmbeds.Build(poll, _engine.Evaluate(poll), iconUrl);
            var components = closed ? PollComponents.Empty() : PollComponents.Build(poll);

            if (icon is null)
            {
                await message.ModifyAsync(m =>
                {
                    m.Embed = embed;
                    m.Components = components;
                });
            }
            else
            {
                using var stream = new MemoryStream(icon.Bytes, writable: false);
                var attachment = new FileAttachment(stream, icon.FileName);
                await message.ModifyAsync(m =>
                {
                    m.Embed = embed;
                    m.Components = components;
                    m.Attachments = new[] { attachment };
                });
            }
        }
        finally
        {
            _editGate.Release();
        }
    }

    /// <summary>Прибирає кнопки, показує підсумок і пише окреме коротке повідомлення в канал (без пінгів).</summary>
    public async Task AnnounceClosedAsync(Poll poll)
    {
        await _announceGate.WaitAsync();
        try
        {
            if (poll.Metadata.ContainsKey(AnnouncedKey))
                return;

            // Голосування так і не було опубліковане в Discord: оголошувати нічого.
            if (!TryGetLocation(poll, out var channelId, out _))
            {
                _engine.SetMetadata(poll, AnnouncedKey, "none");
                return;
            }

            // Канал не знайдено (напр. кеш Discord ще не готовий): кидаємо виняток, щоб closer повторив спробу,
            // а не вважав підсумок оголошеним.
            if (_client.GetChannel(channelId) is not IMessageChannel channel)
                throw new InvalidOperationException($"Канал {channelId} недоступний.");

            if (poll.Result is not { } result)
                return;

            await RefreshAsync(poll);

            var text = $"🏁 Голосування «{PollTextFormatter.Truncate(poll.Title, 200)}» (`{poll.ShortId}`) завершено.\n"
                       + PollTextFormatter.OutcomeText(poll, result);

            await channel.SendMessageAsync(PollTextFormatter.Truncate(text, 1900), allowedMentions: AllowedMentions.None);
            _engine.SetMetadata(poll, AnnouncedKey, _engine.Now.ToString("O"));
        }
        finally
        {
            _announceGate.Release();
        }
    }
}
