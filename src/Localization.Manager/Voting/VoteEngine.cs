namespace Localization.Manager.Voting;

public sealed record CreatePollRequest
{
    public required string Title { get; init; }
    public string? Description { get; init; }
    public string? SubjectKey { get; init; }
    public required string CreatedBy { get; init; }
    public required IReadOnlyList<PollOption> Options { get; init; }
    public required VotePolicy Policy { get; init; }
    public string? TemplateName { get; init; }

    /// <summary>Якщо null — голосування відкривається одразу.</summary>
    public DateTimeOffset? OpensAt { get; init; }
}

public sealed class PollValidationException : Exception
{
    public IReadOnlyList<string> Errors { get; }

    public PollValidationException(IReadOnlyList<string> errors)
        : base("Некоректні параметри голосування: " + string.Join(" ", errors))
    {
        Errors = errors;
    }
}

/// <summary>Результат додавання варіанта до відкритого голосування.</summary>
public enum AddOptionStatus
{
    Added,
    PollClosed,
    DuplicateOption,
    TooManyOptions,
    InvalidOption,
}

/// <summary>
/// Доменний рушій голосувань. Нічого не знає про Discord. Час береться з <see cref="TimeProvider"/>,
/// тому поведінку можна детерміновано тестувати. Усі операції над одним <see cref="Poll"/>
/// серіалізуються через його lock.
/// </summary>
public sealed class VoteEngine
{
    public const int MaxOptions = 25; // ліміт Discord для select menu; для кнопок — менше, це справа UI-шару

    private readonly TimeProvider _time;
    private readonly IPollStore? _store;

    /// <param name="store">
    /// Журнал для збереження. Null — голосування живуть лише в пам'яті.
    /// Записи йдуть до зміни стану в пам'яті: якщо збереження не вдалося, голос/закриття не приймається.
    /// </param>
    public VoteEngine(TimeProvider? time = null, IPollStore? store = null)
    {
        _time = time ?? TimeProvider.System;
        _store = store;
    }

    internal IPollStore? Store => _store;

    /// <summary>Зберігає щойно створене голосування (викликає <see cref="PollRegistry"/> після перевірки конфліктів).</summary>
    internal void Persist(Poll poll) => _store?.PollCreated(poll.ToSnapshot());

    /// <summary>Відновлює голосування зі знімка без запису в журнал.</summary>
    internal Poll Restore(PollSnapshot s)
    {
        var poll = new Poll
        {
            Id = s.Id,
            Title = s.Title,
            Description = s.Description,
            SubjectKey = s.SubjectKey,
            TemplateName = s.TemplateName,
            CreatedBy = s.CreatedBy,
            Options = s.Options.ToArray(),
            Policy = s.Policy,
            OpensAt = s.OpensAt,
            ClosesAt = s.ClosesAt,
        };
        poll.RestoreState(s);
        return poll;
    }

    /// <summary>Записує дані інтеграції (напр. Discord channelId/messageId) і зберігає їх у журналі.</summary>
    public void SetMetadata(Poll poll, string key, string value)
    {
        ArgumentNullException.ThrowIfNull(poll);
        ArgumentException.ThrowIfNullOrEmpty(key);
        ArgumentNullException.ThrowIfNull(value);
        lock (poll.SyncRoot)
        {
            _store?.MetadataSet(poll.Id, key, value);
            poll.Metadata[key] = value;
        }
    }

    /// <summary>
    /// Додає варіант до відкритого голосування (напр. нову пропозицію під час голосування).
    /// Журнал оновлюється до зміни стану в пам'яті: якщо збереження не вдалося, варіанта немає.
    /// </summary>
    public AddOptionStatus AddOption(Poll poll, PollOption option)
    {
        ArgumentNullException.ThrowIfNull(poll);
        ArgumentNullException.ThrowIfNull(option);

        lock (poll.SyncRoot)
        {
            if (poll.Status != PollStatus.Open || _time.GetUtcNow() >= poll.ClosesAt)
                return AddOptionStatus.PollClosed;
            if (string.IsNullOrWhiteSpace(option.Id) || string.IsNullOrWhiteSpace(option.Label))
                return AddOptionStatus.InvalidOption;
            if (poll.Options.Any(o => string.Equals(o.Id, option.Id, StringComparison.Ordinal)))
                return AddOptionStatus.DuplicateOption;
            if (poll.Options.Count >= MaxOptions)
                return AddOptionStatus.TooManyOptions;

            PollOption[] updated = poll.Options.Append(option).ToArray();
            _store?.OptionsUpdated(poll.Id, updated);
            poll.SetOptions(updated);
            return AddOptionStatus.Added;
        }
    }

    public DateTimeOffset Now => _time.GetUtcNow();

    public Poll CreatePoll(CreatePollRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var errors = new List<string>();

        if (string.IsNullOrWhiteSpace(request.Title))
            errors.Add("Назва не може бути порожньою.");
        if (string.IsNullOrWhiteSpace(request.CreatedBy))
            errors.Add("CreatedBy не може бути порожнім.");

        errors.AddRange(request.Policy.Validate());

        var options = request.Options ?? Array.Empty<PollOption>();
        if (options.Count < 2 || options.Count > MaxOptions)
            errors.Add($"Кількість варіантів має бути від 2 до {MaxOptions}.");
        if (options.Any(o => string.IsNullOrWhiteSpace(o.Id) || string.IsNullOrWhiteSpace(o.Label)))
            errors.Add("Id і назва кожного варіанта мають бути непорожніми.");
        if (options.Select(o => o.Id).Distinct(StringComparer.Ordinal).Count() != options.Count)
            errors.Add("Id варіантів мають бути унікальними.");

        if (request.Policy.Mode == SelectionMode.MultiChoice && request.Policy.MaxChoicesPerVoter > options.Count)
            errors.Add("MaxChoicesPerVoter не може перевищувати кількість варіантів.");

        if (errors.Count > 0)
            throw new PollValidationException(errors);

        var now = _time.GetUtcNow();
        var opensAt = request.OpensAt ?? now;

        return new Poll
        {
            Id = Guid.NewGuid(),
            Title = request.Title.Trim(),
            Description = request.Description,
            SubjectKey = request.SubjectKey,
            TemplateName = request.TemplateName,
            CreatedBy = request.CreatedBy,
            Options = options.ToArray(),
            // Копія політики фіксується в голосуванні.
            Policy = request.Policy with
            {
                EligibleGroups = request.Policy.EligibleGroups.ToArray(),
                FullWeightRoleIds = request.Policy.FullWeightRoleIds.ToArray(),
            },
            OpensAt = opensAt,
            ClosesAt = opensAt + request.Policy.Duration,
        };
    }

    public CastResult Cast(Poll poll, Voter voter, IEnumerable<string> optionIds)
    {
        ArgumentNullException.ThrowIfNull(poll);
        ArgumentNullException.ThrowIfNull(voter);
        ArgumentNullException.ThrowIfNull(optionIds);

        lock (poll.SyncRoot)
        {
            var now = _time.GetUtcNow();
            var current = CurrentSelectionLocked(poll, voter.Id);

            if (poll.Status != PollStatus.Open || now >= poll.ClosesAt)
                return new CastResult(CastStatus.PollClosed, current);
            if (now < poll.OpensAt)
                return new CastResult(CastStatus.NotYetOpen, current);

            var policy = poll.Policy;

            if (!policy.AuthorCanVote && voter.Id == poll.CreatedBy)
                return new CastResult(CastStatus.AuthorNotAllowed, current);

            if (policy.EligibleGroups.Count > 0 &&
                (voter.Groups is null || !voter.Groups.Any(g => policy.EligibleGroups.Contains(g))))
                return new CastResult(CastStatus.NotEligible, current);

            var selected = optionIds.Distinct(StringComparer.Ordinal).ToArray();
            if (selected.Length == 0)
                return new CastResult(CastStatus.NoOptionsSelected, current);

            var known = poll.Options.Select(o => o.Id).ToHashSet(StringComparer.Ordinal);
            if (selected.Any(id => !known.Contains(id)))
                return new CastResult(CastStatus.UnknownOption, current);

            if (selected.Length > policy.EffectiveMaxChoices)
                return new CastResult(CastStatus.TooManyChoices, current);

            if (current.Count > 0)
            {
                if (current.ToHashSet(StringComparer.Ordinal).SetEquals(selected))
                    return new CastResult(CastStatus.Unchanged, current);
                if (!policy.AllowChangeVote)
                    return new CastResult(CastStatus.ChangeNotAllowed, current);
            }

            // Append-only: попередні записи не видаляються, актуальний — останній.
            // Вага фіксується в бюлетені за формулою політики на момент голосування.
            decimal weight = policy.WeightFor(voter.Groups);
            var ballot = new BallotRecord(poll.Ballots.Count + 1, voter.Id, selected, now, weight);
            _store?.BallotCast(poll.Id, ballot);
            poll.Ballots.Add(ballot);

            return new CastResult(current.Count > 0 ? CastStatus.Changed : CastStatus.Accepted, selected);
        }
    }

    /// <summary>Поточний вибір користувача (порожній, якщо не голосував).</summary>
    public IReadOnlyList<string> GetSelection(Poll poll, string voterId)
    {
        lock (poll.SyncRoot) { return CurrentSelectionLocked(poll, voterId); }
    }

    /// <summary>Попередній підрахунок без закриття голосування.</summary>
    public VoteResult Evaluate(Poll poll)
    {
        lock (poll.SyncRoot) { return EvaluateLocked(poll); }
    }

    /// <summary>Закриває голосування і фіксує підсумок. Повторний виклик повертає чинний підсумок.</summary>
    public VoteResult Close(Poll poll)
    {
        lock (poll.SyncRoot)
        {
            if (poll.Status == PollStatus.Closed)
                return poll.Result!;

            var result = EvaluateLocked(poll);
            var closedAt = _time.GetUtcNow();
            _store?.ResultAdded(poll.Id, result, closedAt);
            poll.AddResult(result);
            poll.MarkClosed(closedAt);
            return result;
        }
    }

    /// <summary>Закриває голосування, лише якщо час вийшов. Повертає null, якщо закривати не було чого.</summary>
    public VoteResult? CloseIfExpired(Poll poll)
    {
        lock (poll.SyncRoot)
        {
            if (poll.Status != PollStatus.Open || _time.GetUtcNow() < poll.ClosesAt)
                return null;
            return Close(poll);
        }
    }

    /// <summary>
    /// Адміністративне рішення. Не видаляє голоси та попередній автоматичний підсумок:
    /// додається новий запис в <see cref="Poll.ResultHistory"/>. Якщо голосування було відкрите — закриває його.
    /// </summary>
    public VoteResult AdminOverride(Poll poll, string adminId, IReadOnlyCollection<string> winnerOptionIds, string? comment)
    {
        ArgumentNullException.ThrowIfNull(poll);
        if (string.IsNullOrWhiteSpace(adminId))
            throw new ArgumentException("adminId обов'язковий.", nameof(adminId));
        if (winnerOptionIds is null || winnerOptionIds.Count == 0)
            throw new ArgumentException("Потрібен хоча б один варіант.", nameof(winnerOptionIds));

        lock (poll.SyncRoot)
        {
            var known = poll.Options.Select(o => o.Id).ToHashSet(StringComparer.Ordinal);
            if (winnerOptionIds.Any(id => !known.Contains(id)))
                throw new ArgumentException("Невідомий варіант.", nameof(winnerOptionIds));

            var tally = EvaluateLocked(poll);
            var result = new VoteResult(
                VoteOutcome.Approved,
                ReviewReason.None,
                winnerOptionIds.Distinct(StringComparer.Ordinal).ToArray(),
                tally.Tallies,
                tally.VoterCount,
                tally.WinnerPercent,
                IsAdminOverride: true,
                OverrideBy: adminId,
                OverrideComment: comment,
                TotalWeight: tally.TotalWeight);

            DateTimeOffset? closedAt = poll.Status == PollStatus.Open ? _time.GetUtcNow() : null;
            _store?.ResultAdded(poll.Id, result, closedAt);
            poll.AddResult(result);
            if (closedAt is not null)
                poll.MarkClosed(closedAt.Value);
            return result;
        }
    }

    // ---- внутрішня логіка (виклик лише під lock(poll.SyncRoot)) ----

    private static IReadOnlyList<string> CurrentSelectionLocked(Poll poll, string voterId)
    {
        for (var i = poll.Ballots.Count - 1; i >= 0; i--)
        {
            if (poll.Ballots[i].VoterId == voterId)
                return poll.Ballots[i].OptionIds;
        }
        return Array.Empty<string>();
    }

    private static VoteResult EvaluateLocked(Poll poll)
    {
        var policy = poll.Policy;

        // Один актуальний голос на користувача: останній запис перекриває попередні.
        var latest = new Dictionary<string, BallotRecord>(StringComparer.Ordinal);
        foreach (var ballot in poll.Ballots)
            latest[ballot.VoterId] = ballot;

        var voterCount = latest.Count;

        var counts = poll.Options.ToDictionary(o => o.Id, _ => 0, StringComparer.Ordinal);
        var weights = poll.Options.ToDictionary(o => o.Id, _ => 0m, StringComparer.Ordinal);
        decimal totalWeight = 0m;
        foreach (var ballot in latest.Values)
        {
            decimal weight = ballot.Weight > 0m ? ballot.Weight : 1m;
            totalWeight += weight;
            foreach (var id in ballot.OptionIds)
            {
                counts[id]++;
                weights[id] += weight;
            }
        }

        // OrderByDescending стабільний: при рівності зберігається порядок варіантів.
        var tallies = poll.Options
            .Select(o => new OptionTally(o.Id, counts[o.Id], weights[o.Id]))
            .OrderByDescending(t => t.Weight)
            .ThenByDescending(t => t.Votes)
            .ToList();

        decimal? topPercent = totalWeight == 0m ? null : Math.Round(tallies[0].Weight * 100m / totalWeight, 1);

        VoteResult Review(ReviewReason reason) =>
            new(VoteOutcome.NeedsReview, reason, Array.Empty<string>(), tallies, voterCount, topPercent, TotalWeight: totalWeight);

        if (voterCount == 0)
            return Review(ReviewReason.NoVotes);
        if (voterCount < policy.MinVoters)
            return Review(ReviewReason.QuorumNotMet);

        // Точне порівняння без округлення: зважені голоси / сумарна вага * 100 >= ApprovalPercent.
        bool MeetsThreshold(decimal votes) => votes * 100m >= policy.ApprovalPercent * totalWeight;

        if (policy.Resolution == ResolutionMode.SingleWinner)
        {
            var top = tallies[0];
            if (tallies.Count(t => t.Weight == top.Weight) > 1)
                return Review(ReviewReason.Tie);
            if (!MeetsThreshold(top.Weight))
                return Review(ReviewReason.ThresholdNotMet);

            return new VoteResult(VoteOutcome.Approved, ReviewReason.None,
                new[] { top.OptionId }, tallies, voterCount, topPercent, TotalWeight: totalWeight);
        }

        var winners = tallies
            .Where(t => t.Weight > 0m && MeetsThreshold(t.Weight))
            .Select(t => t.OptionId)
            .ToArray();

        return winners.Length == 0
            ? Review(ReviewReason.ThresholdNotMet)
            : new VoteResult(VoteOutcome.Approved, ReviewReason.None, winners, tallies, voterCount, topPercent, TotalWeight: totalWeight);
    }
}
