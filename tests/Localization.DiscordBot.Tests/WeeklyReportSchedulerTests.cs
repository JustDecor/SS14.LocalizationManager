using Localization.DiscordBot.Services;
using Localization.Manager.Points;
using Localization.Manager.Reporting;
using Localization.Manager.Translation;
using Localization.Manager.Voting;

namespace Localization.DiscordBot.Tests;

public class WeeklyReportSchedulerTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 21, 12, 0, 0, TimeSpan.Zero);

    private sealed class MutableClock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class CapturingSender : IReportSender
    {
        public List<(ulong ChannelId, string Text)> Sent { get; } = new();
        public Exception? Fail { get; set; }

        public Task SendAsync(ulong channelId, string text, CancellationToken cancellationToken = default)
        {
            if (Fail is not null)
                throw Fail;
            Sent.Add((channelId, text));
            return Task.CompletedTask;
        }
    }

    private static EntryCommandService Entries()
    {
        var engine = new VoteEngine();
        var registry = new PollRegistry(engine);
        var decisions = new InMemoryDecisionStore();
        return new EntryCommandService(
            new InMemoryEntryCatalog(Array.Empty<EntryDetails>()),
            new TranslationWorkflow(engine, registry, decisions),
            decisions);
    }

    private static WeeklyReportScheduler Build(
        ISnapshotStore snapshots,
        CapturingSender sender,
        MutableClock clock,
        IScanStatusStore? scans = null)
    {
        var options = Env.Valid(
            ("WEEKLY_REPORT_DAYS", "7"),
            ("WEEKLY_REPORT_CHANNEL_ID", "999"));
        return new WeeklyReportScheduler(sender, Entries(), snapshots, new InMemoryProposalStore(), new PointsLedger(), options, scans, clock);
    }

    [Fact]
    public void Options_ParseWeeklyReportSettings()
    {
        var o = Env.Valid(("WEEKLY_REPORT_DAYS", "7"), ("WEEKLY_REPORT_CHANNEL_ID", "999"));
        Assert.Equal(TimeSpan.FromDays(7), o.WeeklyReportInterval);
        Assert.Equal(999UL, o.WeeklyReportChannelId);
        Assert.Equal(999UL, o.WeeklyReportTargetChannelId);

        // Без окремого каналу береться канал голосувань.
        var fallback = Env.Valid(("WEEKLY_REPORT_DAYS", "7"), ("DISCORD_POLL_CHANNEL_ID", "555"));
        Assert.Equal(555UL, fallback.WeeklyReportTargetChannelId);

        var ex = Assert.Throws<Localization.DiscordBot.Configuration.BotConfigurationException>(() =>
            Env.Valid(("WEEKLY_REPORT_DAYS", "7")));
        Assert.Contains(ex.Errors, e => e.Contains("WEEKLY_REPORT_DAYS"));
    }

    [Fact]
    public async Task FirstSnapshot_IsBaseline_NoReportSent()
    {
        var store = new InMemorySnapshotStore();
        var sender = new CapturingSender();
        var clock = new MutableClock(T0);
        var scheduler = Build(store, sender, clock);

        WeeklyReportRun? run = await scheduler.RunOnceAsync();

        Assert.NotNull(run);
        Assert.True(run!.SnapshotCreated);
        Assert.True(run.Baseline);
        Assert.False(run.ReportSent);
        Assert.Empty(sender.Sent);
        IReadOnlyList<StoredSnapshot> all = store.GetAll();
        Assert.Single(all);
        Assert.NotNull(all[0].ReportSentAt);
    }

    [Fact]
    public async Task WeekLater_SendsReport_WithPreviousComparison_AndMarksSent()
    {
        var store = new InMemorySnapshotStore();
        long prior = store.Add(new ProgressSnapshot(T0.AddDays(-7), 100, 0, 100, 0, 0, 0m, "abc1234"));
        store.MarkReportSent(prior, T0.AddDays(-7));

        var sender = new CapturingSender();
        var clock = new MutableClock(T0);
        var scheduler = Build(store, sender, clock, new FixedScanStatus(ScanOutcome.Succeeded));

        WeeklyReportRun? run = await scheduler.RunOnceAsync();

        Assert.NotNull(run);
        Assert.True(run!.SnapshotCreated);
        Assert.False(run.Baseline);
        Assert.True(run.ReportSent);
        var message = Assert.Single(sender.Sent);
        Assert.Equal(999UL, message.ChannelId);
        Assert.Contains("За тиждень: 0.0 процентного пункту", message.Text, StringComparison.Ordinal);
        Assert.Contains("Останнє сканування: успішне", message.Text, StringComparison.Ordinal);
        Assert.All(store.GetAll(), s => Assert.NotNull(s.ReportSentAt));

        // До наступного тижня нічого не робимо: знімок не створюється, звіт не надсилається.
        clock.Now = T0.AddDays(1);
        WeeklyReportRun? idle = await scheduler.RunOnceAsync();
        Assert.NotNull(idle);
        Assert.False(idle!.SnapshotCreated);
        Assert.False(idle.ReportSent);
        Assert.Single(sender.Sent);
        Assert.Equal(2, store.GetAll().Count());
    }

    [Fact]
    public async Task FailedSend_KeepsUnsent_AndRetriesNextRun()
    {
        var store = new InMemorySnapshotStore();
        long prior = store.Add(new ProgressSnapshot(T0.AddDays(-7), 100, 20, 80, 0, 0, 20m, null));
        store.MarkReportSent(prior, T0.AddDays(-7));

        var sender = new CapturingSender { Fail = new InvalidOperationException("Discord down") };
        var clock = new MutableClock(T0);
        var scheduler = Build(store, sender, clock);

        WeeklyReportRun? failed = await scheduler.RunOnceAsync();
        Assert.True(failed!.ReportFailed);
        Assert.False(failed.ReportSent);
        Assert.Equal(WeeklyReportScheduler.RetryDelay, failed.Delay);
        Assert.Equal(1, SnapshotHistory.Unsent(store.GetAll()).Count);

        sender.Fail = null;
        clock.Now = T0.AddMinutes(5);
        WeeklyReportRun? retried = await scheduler.RunOnceAsync();
        Assert.True(retried!.ReportSent);
        Assert.Single(sender.Sent);
        Assert.Empty(SnapshotHistory.Unsent(store.GetAll()));
    }

    private sealed class FixedScanStatus(ScanOutcome outcome) : IScanStatusStore
    {
        public ScanOutcome LastScan() => outcome;
    }
}
