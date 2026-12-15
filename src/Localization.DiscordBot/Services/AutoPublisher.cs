using Localization.DiscordBot.Configuration;
using Localization.Manager.Translation;

namespace Localization.DiscordBot.Services;

/// <summary>
/// Автоматична публікація: раз на <c>AUTO_PUBLISH_MINUTES</c> бере перший запис черги, який ще не публікувався
/// в цьому запуску, і надсилає його в <c>DISCORD_POLL_CHANNEL_ID</c> (голосування або картку). Мета — гравці
/// одразу бачать готові варіанти й вибирають серед них, а не пишуть нові. Показані ключі тримаються в пам'яті:
/// після перезапуску бот може показати запис ще раз.
/// </summary>
public sealed class AutoPublisher
{
    private const int ScanLimit = 25;

    private readonly EntryCommandService _entries;
    private readonly EntryPublisher _publisher;
    private readonly BotOptions _options;
    private readonly HashSet<string> _published = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim _gate = new(1, 1);

    private volatile bool _enabled;
    private TimeSpan _interval;

    public AutoPublisher(EntryCommandService entries, EntryPublisher publisher, BotOptions options)
    {
        _entries = entries ?? throw new ArgumentNullException(nameof(entries));
        _publisher = publisher ?? throw new ArgumentNullException(nameof(publisher));
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _interval = options.AutoPublishInterval;
        _enabled = _interval > TimeSpan.Zero && options.PollChannelId is not null;
    }

    public bool Enabled => _enabled;

    public TimeSpan Interval => _interval;

    public ulong? ChannelId => _options.PollChannelId;

    public TranslationQueueOptions QueueOptions => _options.Queue;

    /// <summary>Увімкнути або вимкнути автоматизацію без перезапуску (не зберігається на диск).</summary>
    public void Configure(bool enabled, TimeSpan? interval = null)
    {
        if (interval is { } value && value > TimeSpan.Zero)
        {
            _interval = value;
        }

        _enabled = enabled && ChannelId is not null && _interval > TimeSpan.Zero;
    }

    /// <summary>Опублікувати наступний запис черги один раз. Null, якщо публікувати нічого або не дозволено.</summary>
    public async Task<AutoPublishOutcome?> RunOnceAsync(string actor)
    {
        if (!_enabled || ChannelId is not { } channelId)
        {
            return null;
        }

        await _gate.WaitAsync();
        try
        {
            IReadOnlyList<QueueItem> queue = await Task.Run(() => _entries.GetQueue(ScanLimit, _options.Queue));
            QueueItem? next = queue.FirstOrDefault(i => !_published.Contains(i.Entry.EntryKey));
            if (next is null)
            {
                return null;
            }

            string key = next.Entry.EntryKey;
            EntryPublishOutcome outcome = await _publisher.PublishAsync(key, channelId, actor);
            // Відмова (затверджено, уже голосування) теж більше не цікава до кінця запуску.
            _published.Add(key);
            return new AutoPublishOutcome(key, outcome);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Цикл автоматизації: перша публікація одразу, далі — кожні <see cref="Interval"/>.</summary>
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        if (!_enabled)
        {
            return;
        }

        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                AutoPublishOutcome? outcome = await RunOnceAsync("automation");
                if (outcome is not null)
                {
                    Console.WriteLine($"[automation] {outcome.EntryKey}: {outcome.Publish.Message}");
                }
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception ex)
            {
                // Збій публікації не має зупиняти бота: пишемо в лог і чекаємо наступний цикл.
                Console.Error.WriteLine($"[automation] публікація не вдалась: {ex.Message}");
            }

            try
            {
                await Task.Delay(_interval, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }
}

public sealed record AutoPublishOutcome(string EntryKey, EntryPublishOutcome Publish);
