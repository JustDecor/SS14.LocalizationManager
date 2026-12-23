using System.Collections.Concurrent;

namespace Localization.Manager.Voting;

public enum PollStatus { Open, Closed }

public enum VoteOutcome
{
    /// <summary>Є переможець(і).</summary>
    Approved,

    /// <summary>Автоматичного рішення немає — потрібен перегляд (не «відхилено»).</summary>
    NeedsReview,
}

public enum ReviewReason
{
    None,
    NoVotes,
    QuorumNotMet,
    Tie,
    ThresholdNotMet,
}

public sealed record PollOption(string Id, string Label);

/// <summary>Один запис у append-only історії голосів. Актуальним є останній запис користувача.</summary>
public sealed record BallotRecord(
    long Sequence,
    string VoterId,
    IReadOnlyList<string> OptionIds,
    DateTimeOffset CastAt,
    decimal Weight = 1m);

public sealed record OptionTally(string OptionId, int Votes, decimal Weight = 0m);

public sealed record VoteResult(
    VoteOutcome Outcome,
    ReviewReason Reason,
    IReadOnlyList<string> WinnerOptionIds,
    IReadOnlyList<OptionTally> Tallies,
    int VoterCount,
    decimal? WinnerPercent,
    bool IsAdminOverride = false,
    string? OverrideBy = null,
    string? OverrideComment = null,
    decimal? TotalWeight = null);

/// <summary>Користувач, що голосує. <see cref="Groups"/> — наприклад, ID ролей Discord.</summary>
public sealed record Voter(string Id, IReadOnlyCollection<string>? Groups = null);

public enum CastStatus
{
    Accepted,
    Changed,
    Unchanged,
    PollClosed,
    NotYetOpen,
    NotEligible,
    AuthorNotAllowed,
    UnknownOption,
    NoOptionsSelected,
    TooManyChoices,
    ChangeNotAllowed,
}

public sealed record CastResult(CastStatus Status, IReadOnlyList<string> CurrentSelection)
{
    public bool Success => Status is CastStatus.Accepted or CastStatus.Changed or CastStatus.Unchanged;
}

/// <summary>
/// Голосування. Змінюється лише через <see cref="VoteEngine"/>; публічні геттери повертають знімки.
/// </summary>
public sealed class Poll
{
    private readonly List<BallotRecord> _ballots = new();
    private readonly List<VoteResult> _results = new();

    internal object SyncRoot { get; } = new();

    public required Guid Id { get; init; }
    public required string Title { get; init; }
    public string? Description { get; init; }

    /// <summary>Зовнішній ключ предмета голосування (напр. EntryKey). Один відкритий poll на ключ.</summary>
    public string? SubjectKey { get; init; }

    public string? TemplateName { get; init; }
    public required string CreatedBy { get; init; }
    public IReadOnlyList<PollOption> Options { get; internal set; } = Array.Empty<PollOption>();

    /// <summary>Правила, зафіксовані на момент створення.</summary>
    public required VotePolicy Policy { get; init; }

    public required DateTimeOffset OpensAt { get; init; }
    public required DateTimeOffset ClosesAt { get; init; }

    public PollStatus Status { get; private set; } = PollStatus.Open;
    public DateTimeOffset? ClosedAt { get; private set; }

    /// <summary>Дані інтеграцій (напр. Discord channelId/messageId).</summary>
    public ConcurrentDictionary<string, string> Metadata { get; } = new();

    public string ShortId => Id.ToString("N")[..8];

    public IReadOnlyList<BallotRecord> BallotHistory
    {
        get { lock (SyncRoot) { return _ballots.ToArray(); } }
    }

    /// <summary>Усі підсумки по черзі (автоматичний, потім можливі адмін-рішення).</summary>
    public IReadOnlyList<VoteResult> ResultHistory
    {
        get { lock (SyncRoot) { return _results.ToArray(); } }
    }

    /// <summary>Чинний підсумок (останній) або null, якщо голосування ще відкрите.</summary>
    public VoteResult? Result
    {
        get { lock (SyncRoot) { return _results.Count == 0 ? null : _results[^1]; } }
    }

    /// <summary>Знімок для збереження (під lock).</summary>
    internal PollSnapshot ToSnapshot()
    {
        lock (SyncRoot)
        {
            return new PollSnapshot(
                Id, Title, Description, SubjectKey, TemplateName, CreatedBy, Options, Policy, OpensAt, ClosesAt,
                Status, ClosedAt, _ballots.ToArray(), _results.ToArray(),
                new Dictionary<string, string>(Metadata, StringComparer.Ordinal));
        }
    }

    /// <summary>Відновлює змінний стан зі збереженого знімка. Викликається лише одразу після створення об'єкта.</summary>
    internal void RestoreState(PollSnapshot snapshot)
    {
        lock (SyncRoot)
        {
            _ballots.AddRange(snapshot.Ballots.OrderBy(b => b.Sequence));
            _results.AddRange(snapshot.Results);
            Status = snapshot.Status;
            ClosedAt = snapshot.ClosedAt;
            foreach (var (key, value) in snapshot.Metadata)
                Metadata[key] = value;
        }
    }

    // Доступ без знімків — лише для VoteEngine під lock(SyncRoot).
    internal List<BallotRecord> Ballots => _ballots;
    internal void AddResult(VoteResult result) => _results.Add(result);

    internal void MarkClosed(DateTimeOffset at)
    {
        Status = PollStatus.Closed;
        ClosedAt = at;
    }

    internal void SetOptions(IReadOnlyList<PollOption> options) => Options = options;
}
