using Discord;
using Discord.WebSocket;
using Localization.DiscordBot.Configuration;
using Localization.DiscordBot.Formatting;
using Localization.Manager.Points;
using Localization.Manager.Reporting;
using Localization.Manager.Translation;

namespace Localization.DiscordBot.Services;

/// <summary>Відправник тексту звіту (абстракція над Discord, щоб планувальник тестувався без мережі).</summary>
public interface IReportSender
{
    Task SendAsync(ulong channelId, string text, CancellationToken cancellationToken = default);
}

public sealed class DiscordReportSender : IReportSender
{
    private readonly DiscordSocketClient _client;

    public DiscordReportSender(DiscordSocketClient client)
    {
        _client = client ?? throw new ArgumentNullException(nameof(client));
    }

    public async Task SendAsync(ulong channelId, string text, CancellationToken cancellationToken = default)
    {
        if (_client.GetChannel(channelId) is not IMessageChannel channel)
            throw new InvalidOperationException($"Канал {channelId} недоступний.");

        await channel.SendMessageAsync(PollTextFormatter.Truncate(text, 1900), allowedMentions: AllowedMentions.None);
    }
}

/// <param name="SnapshotCreated">Цього разу створено новий знімок прогресу.</param>
/// <param name="Baseline">Перший знімок — лише точка відліку, звіт не надсилався.</param>
/// <param name="ReportSnapshotId">Знімок, за яким надсилався звіт; null — звіт не надсилали.</param>
/// <param name="ReportSent">Звіт надіслано й позначено.</param>
/// <param name="ReportFailed">Надсилання не вдалося — повтор наступного разу.</param>
/// <param name="Delay">Скільки чекати до наступного запуску.</param>
public sealed record WeeklyReportRun(
    bool SnapshotCreated,
    bool Baseline,
    long? ReportSnapshotId,
    bool ReportSent,
    bool ReportFailed,
    TimeSpan Delay);

/// <summary>
/// Планувальник щотижневого звіту. Раз на <see cref="BotOptions.WeeklyReportInterval"/> зберігає знімок прогресу
/// й надсилає текст у канал; ненадіслані звіти повторює кожні <see cref="RetryDelay"/>. Перший знімок — лише точка відліку:
/// без попереднього тижня звіт не надсилається. Тяжкий запит прогресу виконується лише коли знімок справді потрібен;
/// між запусками планувальник спить (до <see cref="MaxWait"/>) і не опитує базу.
/// </summary>
public sealed class WeeklyReportScheduler
{
    public const int TopContributors = 5;
    public static readonly TimeSpan RetryDelay = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan MinWait = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan MaxWait = TimeSpan.FromHours(1);

    private readonly IReportSender _sender;
    private readonly EntryCommandService _entries;
    private readonly ISnapshotStore _snapshots;
    private readonly IProposalStore _proposals;
    private readonly PointsLedger _points;
    private readonly BotOptions _options;
    private readonly IScanStatusStore? _scans;
    private readonly TimeProvider _time;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public WeeklyReportScheduler(
        IReportSender sender,
        EntryCommandService entries,
        ISnapshotStore snapshots,
        IProposalStore proposals,
        PointsLedger points,
        BotOptions options,
        IScanStatusStore? scans = null,
        TimeProvider? time = null)
    {
        _sender = sender ?? throw new ArgumentNullException(nameof(sender));
        _entries = entries ?? throw new ArgumentNullException(nameof(entries));
        _snapshots = snapshots ?? throw new ArgumentNullException(nameof(snapshots));
        _proposals = proposals ?? throw new ArgumentNullException(nameof(proposals));
        _points = points ?? throw new ArgumentNullException(nameof(points));
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _scans = scans;
        _time = time ?? TimeProvider.System;
    }

    public bool Enabled => _options.WeeklyReportInterval > TimeSpan.Zero && ChannelId is not null;

    public TimeSpan Interval => _options.WeeklyReportInterval;

    public ulong? ChannelId => _options.WeeklyReportTargetChannelId;

    /// <summary>Один крок: створити знімок, якщо час, і надіслати щонайбільше один ненадісланий звіт.</summary>
    public async Task<WeeklyReportRun?> RunOnceAsync(CancellationToken cancellationToken = default)
    {
        if (!Enabled || ChannelId is not { } channelId)
            return null;

        await _gate.WaitAsync(cancellationToken);
        try
        {
            DateTimeOffset now = _time.GetUtcNow();
            IReadOnlyList<StoredSnapshot> all = _snapshots.GetAll();
            bool created = false, baseline = false;

            if (all.Count == 0 || now - Latest(all).Snapshot.TakenAt >= Interval)
            {
                ProgressSnapshot current = await Task.Run(() => _entries.GetStatus(), cancellationToken);
                long id = _snapshots.Add(current with { TakenAt = now });
                created = true;
                if (all.Count == 0)
                {
                    // Перший знімок — точка відліку: порівнювати нема з чим, тож не надсилаємо порожній звіт.
                    _snapshots.MarkReportSent(id, now);
                    baseline = true;
                }

                all = _snapshots.GetAll();
            }

            IReadOnlyList<StoredSnapshot> unsent = SnapshotHistory.Unsent(all);
            if (unsent.Count == 0)
                return new WeeklyReportRun(created, baseline, null, false, false, NextDelay(all, hasUnsent: false, now));

            StoredSnapshot snap = unsent[0];
            bool sent = false, failed = false;
            try
            {
                string text = BuildReportText(all, snap);
                await _sender.SendAsync(channelId, text, cancellationToken);
                _snapshots.MarkReportSent(snap.Id, _time.GetUtcNow());
                sent = true;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                failed = true;
                Console.Error.WriteLine($"[report] не вдалося надіслати звіт (знімок {snap.Id}): {ex.Message}");
            }

            return new WeeklyReportRun(created, baseline, snap.Id, sent, failed,
                NextDelay(all, hasUnsent: failed || unsent.Count > 1, now));
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        if (!Enabled)
            return;

        while (!cancellationToken.IsCancellationRequested)
        {
            TimeSpan delay = MaxWait;
            try
            {
                WeeklyReportRun? run = await RunOnceAsync(cancellationToken);
                if (run is not null)
                {
                    delay = run.Delay;
                    if (run.Baseline)
                        Console.WriteLine("[report] створено перший знімок прогресу (точка відліку).");
                    if (run.ReportSent)
                        Console.WriteLine($"[report] щотижневий звіт надіслано (знімок {run.ReportSnapshotId}).");
                }
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"[report] помилка планувальника: {ex.Message}");
                delay = RetryDelay;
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

    private string BuildReportText(IReadOnlyList<StoredSnapshot> all, StoredSnapshot snap)
    {
        ProgressSnapshot cur = snap.Snapshot;
        ProgressSnapshot? previous = SnapshotHistory.PickPrevious(all, cur.TakenAt);
        int newApprovals = previous is null ? 0 : Math.Max(0, cur.Approved - previous.Approved);
        int newProposals = _proposals.CountCreatedSince(cur.TakenAt - Interval);
        ScanOutcome lastScan = _scans?.LastScan() ?? ScanOutcome.Unknown;
        IReadOnlyList<PointsEntry> top = _points.Top(TopContributors);

        return WeeklyReportFormatter.Format(new WeeklyReportData(
            cur, previous, newApprovals, newProposals, lastScan, top.Count > 0 ? top : null));
    }

    private TimeSpan NextDelay(IReadOnlyList<StoredSnapshot> all, bool hasUnsent, DateTimeOffset now)
    {
        if (hasUnsent)
            return RetryDelay;
        if (all.Count == 0)
            return MinWait;

        TimeSpan wait = Latest(all).Snapshot.TakenAt + Interval - now;
        if (wait < MinWait)
            wait = MinWait;
        return wait > MaxWait ? MaxWait : wait;
    }

    private static StoredSnapshot Latest(IReadOnlyList<StoredSnapshot> all) =>
        all.OrderBy(s => s.Snapshot.TakenAt).ThenBy(s => s.Id).Last();
}
