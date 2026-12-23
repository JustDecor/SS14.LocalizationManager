namespace Localization.Manager.Voting;

/// <summary>
/// Повний знімок голосування для збереження й відновлення після перезапуску. Не містить логіки:
/// лише дані, достатні, щоб відновити <see cref="Poll"/> без втрат (голоси, усі підсумки, посилання на Discord).
/// </summary>
public sealed record PollSnapshot(
    Guid Id,
    string Title,
    string? Description,
    string? SubjectKey,
    string? TemplateName,
    string CreatedBy,
    IReadOnlyList<PollOption> Options,
    VotePolicy Policy,
    DateTimeOffset OpensAt,
    DateTimeOffset ClosesAt,
    PollStatus Status,
    DateTimeOffset? ClosedAt,
    IReadOnlyList<BallotRecord> Ballots,
    IReadOnlyList<VoteResult> Results,
    IReadOnlyDictionary<string, string> Metadata);

/// <summary>
/// Журнал голосувань. <see cref="VoteEngine"/> викликає методи <b>до</b> зміни стану в пам'яті
/// (write-ahead): якщо запис не вдався, виняток піднімається, а голос/закриття не вважається прийнятим.
/// Реалізації мають бути швидкими й потокобезпечними; виклики для одного голосування серіалізуються engine-ом.
/// </summary>
public interface IPollStore
{
    void PollCreated(PollSnapshot snapshot);

    void BallotCast(Guid pollId, BallotRecord ballot);

    /// <summary>Додає підсумок. <paramref name="closedAt"/> заданий, лише якщо цей підсумок закриває відкрите голосування.</summary>
    void ResultAdded(Guid pollId, VoteResult result, DateTimeOffset? closedAt);

    void MetadataSet(Guid pollId, string key, string value);

    /// <summary>Замінює список варіантів відкритого голосування (доданий варіант під час голосування).</summary>
    void OptionsUpdated(Guid pollId, IReadOnlyList<PollOption> options);

    /// <summary>Усі збережені голосування (відкриті й закриті) для відновлення при старті.</summary>
    IReadOnlyList<PollSnapshot> LoadAll();
}

/// <summary>
/// Реалізація в пам'яті. Використовується за замовчуванням-заглушкою й у тестах «перезапуску»:
/// другий <see cref="VoteEngine"/>/<see cref="PollRegistry"/> піднімається з того самого сховища.
/// </summary>
public sealed class InMemoryPollStore : IPollStore
{
    private sealed class Row
    {
        public required PollSnapshot Header { get; set; }
        public PollStatus Status { get; set; }
        public DateTimeOffset? ClosedAt { get; set; }
        public List<BallotRecord> Ballots { get; } = new();
        public List<VoteResult> Results { get; } = new();
        public Dictionary<string, string> Metadata { get; } = new(StringComparer.Ordinal);
    }

    private readonly object _gate = new();
    private readonly Dictionary<Guid, Row> _rows = new();

    public void PollCreated(PollSnapshot snapshot)
    {
        lock (_gate)
        {
            var row = new Row { Header = snapshot, Status = snapshot.Status, ClosedAt = snapshot.ClosedAt };
            row.Ballots.AddRange(snapshot.Ballots);
            row.Results.AddRange(snapshot.Results);
            foreach (var (k, v) in snapshot.Metadata)
                row.Metadata[k] = v;
            _rows[snapshot.Id] = row;
        }
    }

    public void BallotCast(Guid pollId, BallotRecord ballot)
    {
        lock (_gate) { Get(pollId).Ballots.Add(ballot); }
    }

    public void ResultAdded(Guid pollId, VoteResult result, DateTimeOffset? closedAt)
    {
        lock (_gate)
        {
            var row = Get(pollId);
            row.Results.Add(result);
            if (closedAt is not null)
            {
                row.Status = PollStatus.Closed;
                row.ClosedAt = closedAt;
            }
        }
    }

    public void MetadataSet(Guid pollId, string key, string value)
    {
        lock (_gate) { Get(pollId).Metadata[key] = value; }
    }

    public void OptionsUpdated(Guid pollId, IReadOnlyList<PollOption> options)
    {
        lock (_gate)
        {
            Row row = Get(pollId);
            row.Header = row.Header with { Options = options.ToArray() };
        }
    }

    public IReadOnlyList<PollSnapshot> LoadAll()
    {
        lock (_gate)
        {
            return _rows.Values
                .Select(r => r.Header with
                {
                    Status = r.Status,
                    ClosedAt = r.ClosedAt,
                    Ballots = r.Ballots.ToArray(),
                    Results = r.Results.ToArray(),
                    Metadata = new Dictionary<string, string>(r.Metadata, StringComparer.Ordinal),
                })
                .ToList();
        }
    }

    private Row Get(Guid id) =>
        _rows.TryGetValue(id, out var row) ? row : throw new InvalidOperationException($"Голосування {id} не збережено.");
}
