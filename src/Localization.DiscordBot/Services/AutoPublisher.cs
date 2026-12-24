using System.Globalization;
using Localization.DiscordBot.Configuration;
using Localization.Manager.Translation;

namespace Localization.DiscordBot.Services;

/// <summary>
/// Автоматична публікація: раз на <c>AUTO_PUBLISH_MINUTES</c> бере перший запис черги й надсилає його
/// в <c>DISCORD_POLL_CHANNEL_ID</c> (голосування або картку). Мета — гравці одразу бачать готові варіанти
/// й вибирають серед них, а не пишуть нові. Показані записи позначаються в сховищі часу показу
/// (<see cref="IEntryShowStore"/>), тому черга не показує їх повторно до спливу паузи, навіть після перезапуску.
/// Стан і період, змінені командою, зберігаються в <see cref="IBotSettingsStore"/>.
/// </summary>
public sealed class AutoPublisher
{
    public const string EnabledKey = "automation.enabled";
    public const string IntervalMinutesKey = "automation.minutes";

    private const int ScanLimit = 25;
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private readonly EntryCommandService _entries;
    private readonly EntryPublisher _publisher;
    private readonly BotOptions _options;
    private readonly IBotSettingsStore? _settings;
    private readonly IAuditLog? _audit;
    private readonly TimeProvider _time;
    private readonly SemaphoreSlim _gate = new(1, 1);

    private volatile bool _enabled;
    private TimeSpan _interval;

    public AutoPublisher(
        EntryCommandService entries,
        EntryPublisher publisher,
        BotOptions options,
        IBotSettingsStore? settings = null,
        IAuditLog? audit = null,
        TimeProvider? time = null)
    {
        _entries = entries ?? throw new ArgumentNullException(nameof(entries));
        _publisher = publisher ?? throw new ArgumentNullException(nameof(publisher));
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _settings = settings;
        _audit = audit;
        _time = time ?? TimeProvider.System;
        _interval = options.AutoPublishInterval;
        _enabled = _interval > TimeSpan.Zero && options.PollChannelId is not null;
        ApplyStored();
    }

    public bool Enabled => _enabled;

    public TimeSpan Interval => _interval;

    public ulong? ChannelId => _options.PollChannelId;

    public TranslationQueueOptions QueueOptions => _options.Queue;

    /// <summary>
    /// Увімкнути або вимкнути автоматизацію без перезапуску. Зміна зберігається в <see cref="IBotSettingsStore"/>
    /// і переживає перезапуск, якщо є БД.
    /// </summary>
    public void Configure(bool enabled, TimeSpan? interval = null, string? actor = null)
    {
        if (interval is { } value && value > TimeSpan.Zero)
        {
            _interval = value;
        }

        _enabled = enabled && ChannelId is not null && _interval > TimeSpan.Zero;

        if (_settings is not null)
        {
            DateTimeOffset now = _time.GetUtcNow();
            string who = actor ?? "system";
            _settings.Set(EnabledKey, _enabled ? "true" : "false", who, now);
            if (interval is not null)
            {
                _settings.Set(IntervalMinutesKey, _interval.TotalMinutes.ToString("0.###", Inv), who, now);
            }
        }

        _audit?.Record(new AuditEntry(
            actor ?? "system",
            "automation",
            null,
            $"увімкнено: {_enabled}; період: {_interval.TotalMinutes.ToString("0.#", Inv)} хв",
            _time.GetUtcNow()));
    }

    private void ApplyStored()
    {
        if (_settings is null)
        {
            return;
        }

        string? storedEnabled = _settings.Get(EnabledKey);
        string? storedMinutes = _settings.Get(IntervalMinutesKey);
        bool hasStored = false;

        if (bool.TryParse(storedEnabled, out bool enabled))
        {
            _enabled = enabled;
            hasStored = true;
        }

        if (double.TryParse(storedMinutes, NumberStyles.Float, Inv, out double minutes)
            && minutes is >= 0 and <= 1440)
        {
            _interval = TimeSpan.FromMinutes(minutes);
            hasStored = true;
        }

        if (hasStored)
        {
            _enabled = _enabled && ChannelId is not null && _interval > TimeSpan.Zero;
        }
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
            // Черга вже відкидає записи, показані останнім часом (пауза повторного показу),
            // тому перший запис — це справді наступний кандидат.
            IReadOnlyList<QueueItem> queue = await Task.Run(() => _entries.GetQueue(ScanLimit, _options.Queue));
            QueueItem? next = queue.FirstOrDefault();
            if (next is null)
            {
                return null;
            }

            string key = next.Entry.EntryKey;
            EntryPublishOutcome outcome = await _publisher.PublishAsync(key, channelId, actor);
            return new AutoPublishOutcome(key, outcome);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Цикл автоматизації: завжди працює; чекає, поки увімкнуть, публікує по інтервалу.</summary>
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            if (!_enabled)
            {
                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(5), cancellationToken);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
                continue;
            }

            TimeSpan delay = _interval > TimeSpan.Zero ? _interval : TimeSpan.FromMinutes(1);
            try
            {
                AutoPublishOutcome? outcome = await RunOnceAsync("automation");
                if (outcome is not null)
                {
                    Console.WriteLine($"[automation] {outcome.EntryKey}: {outcome.Publish.Message}");
                }
                else
                {
                    Console.WriteLine("[automation] черга порожня — нічого публікувати.");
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
                await Task.Delay(delay, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }
}

public sealed record AutoPublishOutcome(string EntryKey, EntryPublishOutcome Publish);
