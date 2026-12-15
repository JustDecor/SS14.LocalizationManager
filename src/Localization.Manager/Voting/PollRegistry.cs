namespace Localization.Manager.Voting;

public sealed class PollConflictException : Exception
{
    public PollConflictException(string message) : base(message) { }
}

/// <summary>
/// Потокобезпечний реєстр голосувань у пам'яті. Тримає антиспам-правила:
/// не більше одного відкритого голосування на <see cref="Poll.SubjectKey"/> і глобальний ліміт відкритих.
/// Збереження — через <see cref="IPollStore"/> у <see cref="VoteEngine"/>; реєстр лишається кешем у пам'яті,
/// який при старті відновлюється викликом <see cref="RestoreFrom"/>.
/// </summary>
public sealed class PollRegistry
{
    private readonly VoteEngine _engine;
    private readonly object _gate = new();
    private readonly Dictionary<Guid, Poll> _polls = new();

    /// <summary>0 = без обмеження.</summary>
    public int MaxActivePolls { get; }

    public PollRegistry(VoteEngine engine, int maxActivePolls = 0)
    {
        if (maxActivePolls < 0)
            throw new ArgumentOutOfRangeException(nameof(maxActivePolls));
        _engine = engine ?? throw new ArgumentNullException(nameof(engine));
        MaxActivePolls = maxActivePolls;
    }

    public Poll Create(CreatePollRequest request)
    {
        lock (_gate)
        {
            var open = _polls.Values.Where(p => p.Status == PollStatus.Open).ToList();

            if (request.SubjectKey is not null &&
                open.Any(p => string.Equals(p.SubjectKey, request.SubjectKey, StringComparison.Ordinal)))
                throw new PollConflictException($"Для '{request.SubjectKey}' уже є відкрите голосування.");

            if (MaxActivePolls > 0 && open.Count >= MaxActivePolls)
                throw new PollConflictException($"Досягнуто ліміт відкритих голосувань ({MaxActivePolls}).");

            var poll = _engine.CreatePoll(request);
            _engine.Persist(poll); // write-ahead: якщо збереження не вдалося, голосування не з'являється
            _polls.Add(poll.Id, poll);
            return poll;
        }
    }

    /// <summary>
    /// Відновлює голосування з журналу (виклик один раз при старті). Уже відомі ID пропускаються.
    /// Повертає кількість відновлених голосувань. Закриття прострочених робить звичайний <see cref="CloseExpired"/>.
    /// </summary>
    public int RestoreFrom(IPollStore store)
    {
        ArgumentNullException.ThrowIfNull(store);
        var restored = 0;
        lock (_gate)
        {
            foreach (var snapshot in store.LoadAll())
            {
                if (_polls.ContainsKey(snapshot.Id))
                    continue;
                _polls.Add(snapshot.Id, _engine.Restore(snapshot));
                restored++;
            }
        }
        return restored;
    }

    /// <summary>Закриті голосування без позначки в metadata (напр. не оголошені до збою).</summary>
    public IReadOnlyList<Poll> ClosedPollsWithout(string metadataKey)
    {
        lock (_gate)
        {
            return _polls.Values
                .Where(p => p.Status == PollStatus.Closed && !p.Metadata.ContainsKey(metadataKey))
                .ToList();
        }
    }

    public Poll? Get(Guid id)
    {
        lock (_gate) { return _polls.GetValueOrDefault(id); }
    }

    /// <summary>Пошук за скороченим ID (перші 8 символів). Null, якщо немає або неоднозначно.</summary>
    public Poll? FindByShortId(string shortId)
    {
        lock (_gate)
        {
            var matches = _polls.Values
                .Where(p => string.Equals(p.ShortId, shortId, StringComparison.OrdinalIgnoreCase))
                .Take(2)
                .ToList();
            return matches.Count == 1 ? matches[0] : null;
        }
    }

    public IReadOnlyList<Poll> OpenPolls()
    {
        lock (_gate) { return _polls.Values.Where(p => p.Status == PollStatus.Open).ToList(); }
    }

    /// <summary>Закриває всі прострочені голосування; для фонового воркера.</summary>
    public IReadOnlyList<(Poll Poll, VoteResult Result)> CloseExpired()
    {
        var closed = new List<(Poll, VoteResult)>();
        foreach (var poll in OpenPolls())
        {
            var result = _engine.CloseIfExpired(poll);
            if (result is not null)
                closed.Add((poll, result));
        }
        return closed;
    }
}
