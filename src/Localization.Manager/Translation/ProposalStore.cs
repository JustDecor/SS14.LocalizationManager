namespace Localization.Manager.Translation;

public enum ProposalStatus
{
    Active,
    Superseded,
    Rejected,
}

/// <summary>
/// Пропозиція перекладу від користувача. Лише додається; замінена пропозиція
/// того самого автора отримує статус <see cref="ProposalStatus.Superseded"/>, але не видаляється.
/// <see cref="SourceHash"/> — хеш англійського оригіналу на момент пропозиції: якщо оригінал змінився, пропозиція не придатна.
/// <see cref="AuthorId"/> — непрозорий ідентифікатор автора (для Discord — його числовий ID).
/// </summary>
public sealed record TranslationProposal(
    string Id,
    string EntryKey,
    string Text,
    string SourceHash,
    string AuthorId,
    ProposalStatus Status,
    DateTimeOffset CreatedAt,
    IReadOnlyList<string> Warnings);

public interface IProposalStore
{
    /// <summary>Усі пропозиції запису (будь-який статус), від найстаршої до найновішої.</summary>
    IReadOnlyList<TranslationProposal> GetForEntry(string entryKey);

    /// <summary>Усі активні пропозиції всіх записів (для побудови черги).</summary>
    IReadOnlyList<TranslationProposal> GetActive();

    /// <summary>Активні пропозиції лише вказаних записів (короткий запит для черги з кількох ключів).</summary>
    IReadOnlyList<TranslationProposal> GetActiveForEntries(IReadOnlyCollection<string> entryKeys) =>
        GetActive().Where(p => entryKeys.Contains(p.EntryKey, StringComparer.Ordinal)).ToList();

    /// <summary>Змінює статус пропозиції (напр. <see cref="ProposalStatus.Rejected"/>). false — пропозиції немає.</summary>
    bool SetStatus(string proposalId, ProposalStatus status);

    /// <summary>Скільки пропозицій створено від <paramref name="since"/> (усі статуси) — для щотижневого звіту.</summary>
    int CountCreatedSince(DateTimeOffset since);

    /// <summary>
    /// Додає активну пропозицію. Попередні активні пропозиції цього ж автора для цього запису стають Superseded
    /// в тій самій операції: в автора завжди не більше однієї активної пропозиції на запис.
    /// </summary>
    void Add(TranslationProposal proposal);
}

/// <summary>Перетворення пропозицій на кандидатів для правил Translation Manager.</summary>
public static class ProposalMapper
{
    public const string IdPrefix = "user:";

    /// <summary>Активні й відхилені пропозиції. Придатна — якщо оригінал не змінився відтоді.</summary>
    public static IReadOnlyList<CandidateInfo> ToCandidates(IEnumerable<TranslationProposal> proposals, string currentSourceHash)
    {
        ArgumentNullException.ThrowIfNull(proposals);
        return proposals
            .Where(p => p.Status != ProposalStatus.Superseded)
            .Select(p => new CandidateInfo(
                IdPrefix + p.Id,
                p.Text,
                CandidateOrigin.User,
                p.AuthorId,
                p.Status == ProposalStatus.Rejected ? CandidateStatus.Rejected : CandidateStatus.Active,
                string.Equals(p.SourceHash, currentSourceHash, StringComparison.Ordinal),
                p.CreatedAt))
            .ToList();
    }
}

/// <summary>Реалізація в пам'яті (для тестів і запуску без БД).</summary>
public sealed class InMemoryProposalStore : IProposalStore
{
    private readonly object _gate = new();
    private readonly List<TranslationProposal> _items = new();

    public IReadOnlyList<TranslationProposal> GetForEntry(string entryKey)
    {
        lock (_gate)
        {
            return _items.Where(p => p.EntryKey == entryKey).ToList();
        }
    }

    public IReadOnlyList<TranslationProposal> GetActive()
    {
        lock (_gate)
        {
            return _items.Where(p => p.Status == ProposalStatus.Active).ToList();
        }
    }

    public int CountCreatedSince(DateTimeOffset since)
    {
        lock (_gate)
        {
            return _items.Count(p => p.CreatedAt >= since);
        }
    }

    public IReadOnlyList<TranslationProposal> GetActiveForEntries(IReadOnlyCollection<string> entryKeys)
    {
        lock (_gate)
        {
            return _items.Where(p => p.Status == ProposalStatus.Active && entryKeys.Contains(p.EntryKey, StringComparer.Ordinal)).ToList();
        }
    }

    public bool SetStatus(string proposalId, ProposalStatus status)
    {
        lock (_gate)
        {
            for (int i = 0; i < _items.Count; i++)
            {
                if (string.Equals(_items[i].Id, proposalId, StringComparison.Ordinal))
                {
                    _items[i] = _items[i] with { Status = status };
                    return true;
                }
            }

            return false;
        }
    }

    public void Add(TranslationProposal proposal)
    {
        ArgumentNullException.ThrowIfNull(proposal);
        lock (_gate)
        {
            for (int i = 0; i < _items.Count; i++)
            {
                TranslationProposal old = _items[i];
                if (old.Status == ProposalStatus.Active && old.EntryKey == proposal.EntryKey && old.AuthorId == proposal.AuthorId)
                {
                    _items[i] = old with { Status = ProposalStatus.Superseded };
                }
            }

            _items.Add(proposal with { Status = ProposalStatus.Active });
        }
    }
}
