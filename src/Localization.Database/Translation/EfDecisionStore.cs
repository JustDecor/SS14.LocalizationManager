using Localization.Database.Entities;
using Localization.Manager.Translation;
using Microsoft.EntityFrameworkCore;

namespace Localization.Database.Translation;

/// <summary>
/// Журнал затверджень у БД (<see cref="IDecisionStore"/>). Кожна операція — короткий контекст і одна транзакція.
/// Чинне рішення — рядок із найбільшим Id (порядок за Id, а не за часом: SQLite не сортує DateTimeOffset).
/// </summary>
public sealed class EfDecisionStore : IDecisionStore
{
    private readonly Func<LocalizationDbContext> _contextFactory;

    public EfDecisionStore(Func<LocalizationDbContext> contextFactory)
    {
        _contextFactory = contextFactory ?? throw new ArgumentNullException(nameof(contextFactory));
    }

    public TranslationDecision? GetCurrent(string entryKey)
    {
        using LocalizationDbContext db = _contextFactory();
        TranslationDecisionEntity? row = db.TranslationDecisions
            .AsNoTracking()
            .Where(d => d.EntryKey == entryKey)
            .OrderByDescending(d => d.Id)
            .FirstOrDefault();
        return row is null ? null : ToModel(row);
    }

    public IReadOnlyList<TranslationDecision> GetHistory(string entryKey)
    {
        using LocalizationDbContext db = _contextFactory();
        return db.TranslationDecisions
            .AsNoTracking()
            .Where(d => d.EntryKey == entryKey)
            .OrderBy(d => d.Id)
            .AsEnumerable()
            .Select(ToModel)
            .ToList();
    }

    public void Add(TranslationDecision decision)
    {
        ArgumentNullException.ThrowIfNull(decision);
        using LocalizationDbContext db = _contextFactory();
        db.TranslationDecisions.Add(new TranslationDecisionEntity
        {
            DecisionId = decision.Id,
            EntryKey = decision.EntryKey,
            CandidateId = decision.CandidateId,
            Text = decision.Text,
            SourceHash = decision.SourceHash,
            Kind = decision.Kind.ToString(),
            DecidedAt = decision.DecidedAt.ToUniversalTime(),
            DecidedBy = decision.DecidedBy,
            Comment = decision.Comment,
            PollId = decision.PollId,
        });
        db.SaveChanges();
    }

    private static TranslationDecision ToModel(TranslationDecisionEntity e) => new(
        e.DecisionId,
        e.EntryKey,
        e.CandidateId,
        e.Text,
        e.SourceHash,
        Enum.Parse<DecisionKind>(e.Kind),
        e.DecidedAt,
        e.DecidedBy,
        e.Comment,
        e.PollId);
}
