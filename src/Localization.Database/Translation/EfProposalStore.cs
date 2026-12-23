using System.Text.Json;
using Localization.Database.Entities;
using Localization.Manager.Translation;
using Microsoft.EntityFrameworkCore;

namespace Localization.Database.Translation;

/// <summary>
/// Пропозиції користувачів у БД (<see cref="IProposalStore"/>). Кожна операція — короткий контекст.
/// <see cref="Add"/> замінює попередню активну пропозицію автора й додає нову одним <c>SaveChanges</c> (одна транзакція).
/// </summary>
public sealed class EfProposalStore : IProposalStore
{
    private const string Active = "Active";
    private const string Superseded = "Superseded";

    private readonly Func<LocalizationDbContext> _contextFactory;

    public EfProposalStore(Func<LocalizationDbContext> contextFactory)
    {
        _contextFactory = contextFactory ?? throw new ArgumentNullException(nameof(contextFactory));
    }

    public IReadOnlyList<TranslationProposal> GetForEntry(string entryKey)
    {
        using LocalizationDbContext db = _contextFactory();
        return db.TranslationProposals
            .AsNoTracking()
            .Where(p => p.EntryKey == entryKey)
            .OrderBy(p => p.Id)
            .AsEnumerable()
            .Select(ToModel)
            .ToList();
    }

    public IReadOnlyList<TranslationProposal> GetActive()
    {
        using LocalizationDbContext db = _contextFactory();
        return db.TranslationProposals
            .AsNoTracking()
            .Where(p => p.Status == Active)
            .OrderBy(p => p.Id)
            .AsEnumerable()
            .Select(ToModel)
            .ToList();
    }

    public IReadOnlyList<TranslationProposal> GetActiveForEntries(IReadOnlyCollection<string> entryKeys)
    {
        if (entryKeys.Count == 0)
        {
            return Array.Empty<TranslationProposal>();
        }

        using LocalizationDbContext db = _contextFactory();
        return db.TranslationProposals
            .AsNoTracking()
            .Where(p => p.Status == Active && entryKeys.Contains(p.EntryKey))
            .OrderBy(p => p.Id)
            .AsEnumerable()
            .Select(ToModel)
            .ToList();
    }

    public int CountCreatedSince(DateTimeOffset since)
    {
        using LocalizationDbContext db = _contextFactory();
        return db.TranslationProposals.AsNoTracking().Count(p => p.CreatedAt >= since);
    }

    public bool SetStatus(string proposalId, ProposalStatus status)
    {
        using LocalizationDbContext db = _contextFactory();
        TranslationProposalEntity? row = db.TranslationProposals.SingleOrDefault(p => p.ProposalId == proposalId);
        if (row is null)
        {
            return false;
        }

        row.Status = status.ToString();
        db.SaveChanges();
        return true;
    }

    public void Add(TranslationProposal proposal)
    {
        ArgumentNullException.ThrowIfNull(proposal);
        using LocalizationDbContext db = _contextFactory();

        foreach (TranslationProposalEntity old in db.TranslationProposals
                     .Where(p => p.EntryKey == proposal.EntryKey && p.AuthorId == proposal.AuthorId && p.Status == Active)
                     .ToList())
        {
            old.Status = Superseded;
        }

        db.TranslationProposals.Add(new TranslationProposalEntity
        {
            ProposalId = proposal.Id,
            EntryKey = proposal.EntryKey,
            Text = proposal.Text,
            SourceHash = proposal.SourceHash,
            AuthorId = proposal.AuthorId,
            Status = Active,
            CreatedAt = proposal.CreatedAt.ToUniversalTime(),
            WarningsJson = JsonSerializer.Serialize(proposal.Warnings),
        });
        db.SaveChanges();
    }

    private static TranslationProposal ToModel(TranslationProposalEntity e) => new(
        e.ProposalId,
        e.EntryKey,
        e.Text,
        e.SourceHash,
        e.AuthorId,
        Enum.Parse<ProposalStatus>(e.Status),
        e.CreatedAt,
        JsonSerializer.Deserialize<string[]>(e.WarningsJson) ?? Array.Empty<string>());
}
