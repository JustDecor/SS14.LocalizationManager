using Localization.Database.Entities;
using Localization.Manager.Translation;
using Microsoft.EntityFrameworkCore;

namespace Localization.Database.Translation;

/// <summary>Час останнього показу записів у БД (<see cref="IEntryShowStore"/>).</summary>
public sealed class EfEntryShowStore : IEntryShowStore
{
    private readonly Func<LocalizationDbContext> _contextFactory;

    public EfEntryShowStore(Func<LocalizationDbContext> contextFactory)
    {
        _contextFactory = contextFactory ?? throw new ArgumentNullException(nameof(contextFactory));
    }

    public DateTimeOffset? GetLastShown(string entryKey)
    {
        using LocalizationDbContext db = _contextFactory();
        return db.EntryShows.AsNoTracking()
            .Where(s => s.EntryKey == entryKey)
            .Select(s => (DateTimeOffset?)s.LastShownAt)
            .FirstOrDefault();
    }

    public IReadOnlyDictionary<string, DateTimeOffset> GetLastShown(IReadOnlyCollection<string> entryKeys)
    {
        if (entryKeys.Count == 0)
        {
            return new Dictionary<string, DateTimeOffset>(StringComparer.Ordinal);
        }

        using LocalizationDbContext db = _contextFactory();
        return db.EntryShows.AsNoTracking()
            .Where(s => entryKeys.Contains(s.EntryKey))
            .AsEnumerable()
            .ToDictionary(s => s.EntryKey, s => s.LastShownAt, StringComparer.Ordinal);
    }

    public void MarkShown(string entryKey, DateTimeOffset shownAt)
    {
        ArgumentException.ThrowIfNullOrEmpty(entryKey);
        DateTimeOffset utc = shownAt.ToUniversalTime();
        using LocalizationDbContext db = _contextFactory();
        EntryShowEntity? row = db.EntryShows.SingleOrDefault(s => s.EntryKey == entryKey);
        if (row is null)
        {
            db.EntryShows.Add(new EntryShowEntity { EntryKey = entryKey, LastShownAt = utc });
        }
        else if (utc > row.LastShownAt)
        {
            row.LastShownAt = utc;
        }
        else
        {
            return;
        }

        db.SaveChanges();
    }
}

/// <summary>Відхилені кандидати в БД (<see cref="ICandidateRejectionStore"/>).</summary>
public sealed class EfCandidateRejectionStore : ICandidateRejectionStore
{
    private readonly Func<LocalizationDbContext> _contextFactory;

    public EfCandidateRejectionStore(Func<LocalizationDbContext> contextFactory)
    {
        _contextFactory = contextFactory ?? throw new ArgumentNullException(nameof(contextFactory));
    }

    public IReadOnlyDictionary<string, IReadOnlyCollection<string>> GetRejected(IReadOnlyCollection<string> entryKeys)
    {
        if (entryKeys.Count == 0)
        {
            return new Dictionary<string, IReadOnlyCollection<string>>(StringComparer.Ordinal);
        }

        using LocalizationDbContext db = _contextFactory();
        return db.CandidateRejections.AsNoTracking()
            .Where(r => entryKeys.Contains(r.EntryKey))
            .Select(r => new { r.EntryKey, r.CandidateId })
            .AsEnumerable()
            .GroupBy(r => r.EntryKey, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => (IReadOnlyCollection<string>)g.Select(r => r.CandidateId).ToArray(), StringComparer.Ordinal);
    }

    public void Reject(string entryKey, string candidateId, string rejectedBy, string? reason, DateTimeOffset at)
    {
        ArgumentException.ThrowIfNullOrEmpty(entryKey);
        ArgumentException.ThrowIfNullOrEmpty(candidateId);
        using LocalizationDbContext db = _contextFactory();
        CandidateRejectionEntity? row = db.CandidateRejections
            .SingleOrDefault(r => r.EntryKey == entryKey && r.CandidateId == candidateId);
        if (row is null)
        {
            db.CandidateRejections.Add(new CandidateRejectionEntity
            {
                EntryKey = entryKey,
                CandidateId = candidateId,
                RejectedBy = rejectedBy,
                Reason = reason,
                RejectedAt = at.ToUniversalTime(),
            });
        }
        else
        {
            row.RejectedBy = rejectedBy;
            row.Reason = reason;
            row.RejectedAt = at.ToUniversalTime();
        }

        db.SaveChanges();
    }

    public bool Restore(string entryKey, string candidateId)
    {
        using LocalizationDbContext db = _contextFactory();
        CandidateRejectionEntity? row = db.CandidateRejections
            .SingleOrDefault(r => r.EntryKey == entryKey && r.CandidateId == candidateId);
        if (row is null)
        {
            return false;
        }

        db.CandidateRejections.Remove(row);
        db.SaveChanges();
        return true;
    }

    public int RestoreAll(string entryKey)
    {
        using LocalizationDbContext db = _contextFactory();
        return db.CandidateRejections.Where(r => r.EntryKey == entryKey).ExecuteDelete();
    }
}

/// <summary>Ручні теги (ManualReview) у БД (<see cref="IEntryTagStore"/>).</summary>
public sealed class EfEntryTagStore : IEntryTagStore
{
    private readonly Func<LocalizationDbContext> _contextFactory;

    public EfEntryTagStore(Func<LocalizationDbContext> contextFactory)
    {
        _contextFactory = contextFactory ?? throw new ArgumentNullException(nameof(contextFactory));
    }

    public bool SetManualReview(string entryKey, bool enabled, string changedBy, DateTimeOffset now)
    {
        using LocalizationDbContext db = _contextFactory();
        LocalizationEntry? entry = db.LocalizationEntries
            .AsNoTracking()
            .FirstOrDefault(e => e.EntryKey == entryKey && e.IsCurrent);
        if (entry is null)
        {
            return false;
        }

        TranslationTag? tag = db.TranslationTags.FirstOrDefault(t => t.Name == TranslationQueue.ManualReviewTag);
        LocalizationEntryTag? link = tag is null
            ? null
            : db.LocalizationEntryTags.FirstOrDefault(t => t.EntryId == entry.Id && t.TagId == tag.Id);

        if (enabled)
        {
            if (link is not null)
            {
                return true;
            }

            if (tag is null)
            {
                tag = new TranslationTag { Name = TranslationQueue.ManualReviewTag, IsAutomatic = false };
                db.TranslationTags.Add(tag);
                db.SaveChanges();
            }

            db.LocalizationEntryTags.Add(new LocalizationEntryTag
            {
                EntryId = entry.Id,
                TagId = tag.Id,
                AddedAt = now.ToUniversalTime(),
                AddedBy = changedBy,
            });
            db.SaveChanges();
            return true;
        }

        if (link is null)
        {
            return true;
        }

        db.LocalizationEntryTags.Remove(link);
        db.SaveChanges();
        return true;
    }
}

/// <summary>Налаштування бота в БД (<see cref="IBotSettingsStore"/>).</summary>
public sealed class EfBotSettingsStore : IBotSettingsStore
{
    private readonly Func<LocalizationDbContext> _contextFactory;

    public EfBotSettingsStore(Func<LocalizationDbContext> contextFactory)
    {
        _contextFactory = contextFactory ?? throw new ArgumentNullException(nameof(contextFactory));
    }

    public string? Get(string key)
    {
        using LocalizationDbContext db = _contextFactory();
        return db.BotSettings.AsNoTracking().Where(s => s.Key == key).Select(s => s.Value).FirstOrDefault();
    }

    public IReadOnlyDictionary<string, string> GetAll()
    {
        using LocalizationDbContext db = _contextFactory();
        return db.BotSettings.AsNoTracking().AsEnumerable()
            .ToDictionary(s => s.Key, s => s.Value, StringComparer.Ordinal);
    }

    public void Set(string key, string value, string actor, DateTimeOffset at)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        ArgumentNullException.ThrowIfNull(value);
        using LocalizationDbContext db = _contextFactory();
        BotSettingEntity? row = db.BotSettings.SingleOrDefault(s => s.Key == key);
        if (row is null)
        {
            db.BotSettings.Add(new BotSettingEntity
            {
                Key = key,
                Value = value,
                UpdatedBy = actor,
                UpdatedAt = at.ToUniversalTime(),
            });
        }
        else
        {
            row.Value = value;
            row.UpdatedBy = actor;
            row.UpdatedAt = at.ToUniversalTime();
        }

        db.SaveChanges();
    }
}

/// <summary>Журнал дій адміністраторів у БД (<see cref="IAuditLog"/>).</summary>
public sealed class EfAuditLog : IAuditLog
{
    private readonly Func<LocalizationDbContext> _contextFactory;

    public EfAuditLog(Func<LocalizationDbContext> contextFactory)
    {
        _contextFactory = contextFactory ?? throw new ArgumentNullException(nameof(contextFactory));
    }

    public void Record(AuditEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        using LocalizationDbContext db = _contextFactory();
        db.AuditLog.Add(new AuditLogEntity
        {
            OccurredAt = entry.At.ToUniversalTime(),
            ActorId = entry.ActorId,
            Action = entry.Action,
            EntryKey = entry.EntryKey,
            Details = entry.Details,
        });
        db.SaveChanges();
    }

    public IReadOnlyList<AuditEntry> Recent(int limit)
    {
        using LocalizationDbContext db = _contextFactory();
        return db.AuditLog.AsNoTracking()
            .OrderByDescending(a => a.Id)
            .Take(Math.Clamp(limit, 1, 100))
            .AsEnumerable()
            .Select(a => new AuditEntry(a.ActorId, a.Action, a.EntryKey, a.Details, a.OccurredAt))
            .ToList();
    }
}
