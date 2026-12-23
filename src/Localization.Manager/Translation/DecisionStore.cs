namespace Localization.Manager.Translation;

public enum DecisionKind
{
    Vote,
    Admin,

    /// <summary>Затвердження скасовано адміністратором: запис знову відкритий для пропозицій і голосування.</summary>
    Revoke,
}

/// <summary>
/// Затвердження перекладу. Не видаляється при заміні — потрапляє в історію.
/// <see cref="SourceHash"/> — хеш англійського оригіналу на момент рішення; за ним визначається застарівання.
/// </summary>
public sealed record TranslationDecision(
    string Id,
    string EntryKey,
    string CandidateId,
    string Text,
    string SourceHash,
    DecisionKind Kind,
    DateTimeOffset DecidedAt,
    string? DecidedBy,
    string? Comment,
    Guid? PollId);

public interface IDecisionStore
{
    /// <summary>Чинне рішення (останнє додане) або null.</summary>
    TranslationDecision? GetCurrent(string entryKey);

    /// <summary>Усі рішення запису, від найстаршого до найновішого.</summary>
    IReadOnlyList<TranslationDecision> GetHistory(string entryKey);

    void Add(TranslationDecision decision);
}

/// <summary>Реалізація в пам'яті (для тестів і першого запуску). Збереження в БД — окрема віха.</summary>
public sealed class InMemoryDecisionStore : IDecisionStore
{
    private readonly object _gate = new();
    private readonly Dictionary<string, List<TranslationDecision>> _byEntry = new(StringComparer.Ordinal);

    public TranslationDecision? GetCurrent(string entryKey)
    {
        lock (_gate)
        {
            return _byEntry.TryGetValue(entryKey, out List<TranslationDecision>? list) && list.Count > 0 ? list[^1] : null;
        }
    }

    public IReadOnlyList<TranslationDecision> GetHistory(string entryKey)
    {
        lock (_gate)
        {
            return _byEntry.TryGetValue(entryKey, out List<TranslationDecision>? list) ? list.ToArray() : Array.Empty<TranslationDecision>();
        }
    }

    public void Add(TranslationDecision decision)
    {
        ArgumentNullException.ThrowIfNull(decision);
        lock (_gate)
        {
            if (!_byEntry.TryGetValue(decision.EntryKey, out List<TranslationDecision>? list))
            {
                list = new List<TranslationDecision>();
                _byEntry[decision.EntryKey] = list;
            }

            list.Add(decision);
        }
    }
}
