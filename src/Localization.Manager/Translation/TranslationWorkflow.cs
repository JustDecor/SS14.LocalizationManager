using Localization.Manager.Voting;

namespace Localization.Manager.Translation;

public enum DecisionReason
{
    Applied,
    AlreadyApplied,
    NeedsReview,
    MultipleWinners,
    UnknownCandidate,
    SourceChanged,
    WrongEntry,
}

public sealed record DecisionOutcome(DecisionReason Reason, TranslationDecision? Decision)
{
    public bool Success => Reason is DecisionReason.Applied or DecisionReason.AlreadyApplied;
}

public enum PollOptionAddResult
{
    Added,
    NoOpenPoll,
    PollClosed,
    AlreadyAdded,
    VotingFull,
    InvalidText,
}

/// <summary>
/// З'єднує правила запису з голосуваннями: створює голосування для запису
/// і переносить його результат або адмінрішення в <see cref="IDecisionStore"/>. Не знає про Discord і БД.
/// </summary>
public sealed class TranslationWorkflow
{
    public const string MetaEntryKey = "entry-key";
    public const string MetaSourceHash = "source-hash";
    // Ліміт Discord для напису кнопки — 80 символів (для пунктів select menu — 100).
    private const int MaxLabelLength = 80;

    private readonly VoteEngine _engine;
    private readonly PollRegistry _registry;
    private readonly IDecisionStore _decisions;

    public TranslationWorkflow(VoteEngine engine, PollRegistry registry, IDecisionStore decisions)
    {
        _engine = engine ?? throw new ArgumentNullException(nameof(engine));
        _registry = registry ?? throw new ArgumentNullException(nameof(registry));
        _decisions = decisions ?? throw new ArgumentNullException(nameof(decisions));
    }

    /// <summary>
    /// Відкриває голосування між придатними варіантами (групи однакових текстів → один варіант).
    /// Потрібно щонайменше 2 різні тексти; з одним варіантом голосувати нема за що — це справа адміністратора.
    /// </summary>
    /// <exception cref="InvalidOperationException">Запис уже затверджено, активне голосування є, або варіантів менше двох.</exception>
    public Poll StartVoting(EntryInfo entry, string currentSourceHash, string createdBy, VotePolicy policy, string? description = null)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(policy);

        CandidateView view = CandidateSelector.Select(entry);
        if (view.Primary is not null)
        {
            throw new InvalidOperationException($"Запис '{entry.EntryKey}' уже має актуальний затверджений переклад.");
        }

        List<CandidateGroup> groups = view.Groups.Take(VoteEngine.MaxOptions).ToList();
        if (groups.Count < 2)
        {
            throw new InvalidOperationException(
                $"Для голосування за '{entry.EntryKey}' потрібно щонайменше 2 різні придатні варіанти (є {groups.Count}).");
        }

        Poll poll = _registry.Create(new CreatePollRequest
        {
            Title = "Переклад: " + entry.EntryKey,
            Description = description,
            SubjectKey = entry.EntryKey,
            CreatedBy = createdBy,
            Policy = policy,
            Options = groups.Select(g => new PollOption(g.Members[0].Id, Truncate(g.DisplayText))).ToList(),
        });

        _engine.SetMetadata(poll, MetaEntryKey, entry.EntryKey);
        _engine.SetMetadata(poll, MetaSourceHash, currentSourceHash);
        return poll;
    }

    /// <summary>Переносить підсумок голосування (або адмін-рішення) у рішення про переклад. Ідемпотентно.</summary>
    public DecisionOutcome ApplyPollResult(Poll poll, VoteResult result, EntryInfo entry, string currentSourceHash)
    {
        ArgumentNullException.ThrowIfNull(poll);
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(entry);

        if (!poll.Metadata.TryGetValue(MetaEntryKey, out string? key) || !string.Equals(key, entry.EntryKey, StringComparison.Ordinal))
        {
            return new DecisionOutcome(DecisionReason.WrongEntry, null);
        }

        if (result.Outcome != VoteOutcome.Approved)
        {
            return new DecisionOutcome(DecisionReason.NeedsReview, null);
        }

        if (result.WinnerOptionIds.Count != 1)
        {
            return new DecisionOutcome(DecisionReason.MultipleWinners, null);
        }

        TranslationDecision? current = _decisions.GetCurrent(entry.EntryKey);
        string winnerId = result.WinnerOptionIds[0];
        DecisionKind kind = result.IsAdminOverride ? DecisionKind.Admin : DecisionKind.Vote;
        if (current is not null && current.PollId == poll.Id && current.CandidateId == winnerId && current.Kind == kind)
        {
            return new DecisionOutcome(DecisionReason.AlreadyApplied, current);
        }

        // Голосували за переклад старого оригіналу — затверджувати його не можна.
        if (poll.Metadata.TryGetValue(MetaSourceHash, out string? pollHash)
            && !string.Equals(pollHash, currentSourceHash, StringComparison.Ordinal))
        {
            return new DecisionOutcome(DecisionReason.SourceChanged, null);
        }

        CandidateInfo? winner = entry.Candidates.FirstOrDefault(c => c.Id == winnerId && c.Status == CandidateStatus.Active);
        if (winner is null)
        {
            return new DecisionOutcome(DecisionReason.UnknownCandidate, null);
        }

        TranslationDecision decision = NewDecision(entry.EntryKey, winner, currentSourceHash, kind, result.OverrideBy, result.OverrideComment, poll.Id);
        _decisions.Add(decision);
        return new DecisionOutcome(DecisionReason.Applied, decision);
    }

    /// <summary>Адміністративне затвердження без голосування. Попереднє рішення лишається в історії.</summary>
    public DecisionOutcome ApproveByAdmin(EntryInfo entry, string candidateId, string currentSourceHash, string adminId, string? comment)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (string.IsNullOrWhiteSpace(adminId))
        {
            throw new ArgumentException("adminId обов'язковий.", nameof(adminId));
        }

        CandidateInfo? candidate = entry.Candidates.FirstOrDefault(c => c.Id == candidateId && c.Status == CandidateStatus.Active);
        if (candidate is null)
        {
            return new DecisionOutcome(DecisionReason.UnknownCandidate, null);
        }

        TranslationDecision decision = NewDecision(entry.EntryKey, candidate, currentSourceHash, DecisionKind.Admin, adminId, comment, null);
        _decisions.Add(decision);
        return new DecisionOutcome(DecisionReason.Applied, decision);
    }

    /// <summary>
    /// Скасовує чинне затвердження: запис знову відкритий для пропозицій і голосування. Історія рішень лишається.
    /// </summary>
    public DecisionOutcome RevokeByAdmin(EntryInfo entry, string currentSourceHash, string adminId, string? comment)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (string.IsNullOrWhiteSpace(adminId))
        {
            throw new ArgumentException("adminId обов'язковий.", nameof(adminId));
        }

        if (entry.Approved is not { } approved)
        {
            return new DecisionOutcome(DecisionReason.UnknownCandidate, null);
        }

        TranslationDecision decision = new(
            Guid.NewGuid().ToString("N"), entry.EntryKey, approved.CandidateId, approved.Text, currentSourceHash,
            DecisionKind.Revoke, _engine.Now, adminId, comment, null);
        _decisions.Add(decision);
        return new DecisionOutcome(DecisionReason.Applied, decision);
    }

    /// <summary>
    /// Додає нову пропозицію як варіант до вже відкритого голосування за записом.
    /// Варіант отримує той самий ідентифікатор, що й кандидат (<c>user:…</c>), тому підсумок голосування знайде його.
    /// </summary>
    public PollOptionAddResult AddProposalToOpenVoting(string entryKey, string proposalId, string text)
    {
        ArgumentException.ThrowIfNullOrEmpty(entryKey);
        ArgumentException.ThrowIfNullOrEmpty(proposalId);

        Poll? poll = _registry.OpenPolls()
            .FirstOrDefault(p => string.Equals(p.SubjectKey, entryKey, StringComparison.Ordinal));
        if (poll is null)
        {
            return PollOptionAddResult.NoOpenPoll;
        }

        string label = Truncate(text);
        if (string.IsNullOrWhiteSpace(label))
        {
            return PollOptionAddResult.InvalidText;
        }

        return _engine.AddOption(poll, new PollOption(ProposalMapper.IdPrefix + proposalId, label)) switch
        {
            AddOptionStatus.Added => PollOptionAddResult.Added,
            AddOptionStatus.DuplicateOption => PollOptionAddResult.AlreadyAdded,
            AddOptionStatus.TooManyOptions => PollOptionAddResult.VotingFull,
            AddOptionStatus.PollClosed => PollOptionAddResult.PollClosed,
            _ => PollOptionAddResult.InvalidText,
        };
    }

    /// <summary>Overlay для <c>EntryInfoMapper</c>: чинне затвердження та наявність відкритого голосування.</summary>
    public EntryOverlay BuildOverlay(
        string entryKey,
        IReadOnlyList<CandidateInfo>? userCandidates = null,
        DateTimeOffset? lastShownAt = null,
        bool needsManualReview = false)
    {
        TranslationDecision? current = _decisions.GetCurrent(entryKey);
        bool voting = _registry.OpenPolls().Any(p => string.Equals(p.SubjectKey, entryKey, StringComparison.Ordinal));
        ApprovalInfo? approval = current is null || current.Kind == DecisionKind.Revoke
            ? null
            : new ApprovalInfo(current.CandidateId, current.Text, current.SourceHash);
        return new EntryOverlay(
            Approval: approval,
            ExtraCandidates: userCandidates,
            HasActiveVoting: voting,
            NeedsManualReview: needsManualReview,
            LastShownAt: lastShownAt,
            StateChangedAt: current?.DecidedAt);
    }

    private TranslationDecision NewDecision(
        string entryKey, CandidateInfo candidate, string sourceHash, DecisionKind kind, string? by, string? comment, Guid? pollId) =>
        new(Guid.NewGuid().ToString("N"), entryKey, candidate.Id, candidate.Text, sourceHash, kind, _engine.Now, by, comment, pollId);

    private static string Truncate(string text)
    {
        string single = text.ReplaceLineEndings(" ").Trim();
        return single.Length <= MaxLabelLength ? single : single[..(MaxLabelLength - 1)] + "…";
    }
}
