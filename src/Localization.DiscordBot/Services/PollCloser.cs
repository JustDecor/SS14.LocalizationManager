using Localization.Manager.Translation;
using Localization.Manager.Voting;

namespace Localization.DiscordBot.Services;

/// <summary>
/// Фоновий цикл: закриває прострочені голосування й оголошує підсумок у Discord.
/// Якщо Discord тимчасово недоступний — оголошення повторюється на наступних тактах (до 5 спроб),
/// самі підсумки в <see cref="Poll"/> уже збережені.
/// </summary>
public sealed class PollCloser
{
    private const int MaxAttempts = 5;
    private static readonly TimeSpan RecreateCheckInterval = TimeSpan.FromMinutes(1);

    /// <summary>Позначка в metadata: підсумок голосування за записом перенесено в рішення (результат застосування).</summary>
    public const string DecisionAppliedKey = "translation.decisionApplied";

    private readonly PollRegistry _registry;
    private readonly PollMessagePublisher _publisher;
    private readonly TimeSpan _interval;
    private readonly List<(Poll Poll, int Attempts)> _pending = new();
    private readonly EntryCommandService? _entries;
    private readonly VoteEngine? _engine;
    private readonly bool _recreateDeleted;
    private DateTimeOffset _lastRecreateCheck = DateTimeOffset.MinValue;

    /// <param name="entries">Якщо задано — підсумки голосувань за записами переносяться в рішення (разом з <paramref name="engine"/>).</param>
    public PollCloser(
        PollRegistry registry,
        PollMessagePublisher publisher,
        TimeSpan interval,
        EntryCommandService? entries = null,
        VoteEngine? engine = null,
        bool recreateDeleted = false)
    {
        _registry = registry;
        _publisher = publisher;
        _interval = interval;
        _entries = entries;
        _engine = engine;
        _recreateDeleted = recreateDeleted;
    }

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(_interval);
        try
        {
            while (await timer.WaitForNextTickAsync(cancellationToken))
                await TickAsync();
        }
        catch (OperationCanceledException)
        {
            // штатна зупинка
        }
    }

    /// <summary>
    /// Після старту (з відновленим реєстром): закриті, але не оголошені до збою голосування ставляться в чергу оголошення.
    /// Викликати один раз, коли Discord-клієнт уже готовий.
    /// </summary>
    public void EnqueueUnannounced()
    {
        foreach (var poll in _registry.ClosedPollsWithout(PollMessagePublisher.AnnouncedKey))
            if (!_pending.Any(p => p.Poll.Id == poll.Id))
                _pending.Add((poll, 0));
    }

    public async Task TickAsync()
    {
        foreach (var (poll, _) in _registry.CloseExpired())
            _pending.Add((poll, 0));

        ApplyDecisions();

        if (_recreateDeleted && _engine is not null && _engine.Now - _lastRecreateCheck >= RecreateCheckInterval)
        {
            _lastRecreateCheck = _engine.Now;
            foreach (var poll in _registry.OpenPolls())
            {
                try
                {
                    await _publisher.RecreateIfDeletedAsync(poll);
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine($"[closer] не вдалося перевірити повідомлення {poll.ShortId}: {ex.Message}");
                }
            }
        }

        var stillPending = new List<(Poll, int)>();
        foreach (var (poll, attempts) in _pending)
        {
            try
            {
                await _publisher.AnnounceClosedAsync(poll);
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"[closer] не вдалося оголосити підсумок {poll.ShortId} (спроба {attempts + 1}): {ex.Message}");
                if (attempts + 1 < MaxAttempts)
                    stillPending.Add((poll, attempts + 1));
            }
        }

        _pending.Clear();
        _pending.AddRange(stillPending);
    }

    /// <summary>
    /// Закриті голосування за записами без позначки <see cref="DecisionAppliedKey"/> (закриті таймером, командою /poll close
    /// або до перезапуску) переносяться в рішення. <c>ApplyClosedPoll</c> ідемпотентний; помилка збереження не ставить позначку,
    /// тож наступний такт повторить спробу.
    /// </summary>
    private void ApplyDecisions()
    {
        if (_entries is null || _engine is null)
            return;

        foreach (var poll in _registry.ClosedPollsWithout(DecisionAppliedKey))
        {
            if (!poll.Metadata.ContainsKey(TranslationWorkflow.MetaEntryKey))
                continue;

            try
            {
                var outcome = _entries.ApplyClosedPoll(poll);
                var note = outcome is null ? "none" : outcome.Reason.ToString();
                _engine.SetMetadata(poll, DecisionAppliedKey, note);
                Console.WriteLine($"[closer] голосування {poll.ShortId}: рішення — {note}.");
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"[closer] не вдалося застосувати підсумок {poll.ShortId}: {ex.Message}");
            }
        }
    }
}
