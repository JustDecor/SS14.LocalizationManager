using Localization.Database.Entities;
using Localization.Manager.Reporting;
using Microsoft.EntityFrameworkCore;

namespace Localization.Database.Translation;

/// <summary>Історія знімків прогресу в БД (<see cref="ISnapshotStore"/>). Знімки лише додаються.</summary>
public sealed class EfSnapshotStore : ISnapshotStore
{
    private readonly Func<LocalizationDbContext> _contextFactory;

    public EfSnapshotStore(Func<LocalizationDbContext> contextFactory)
    {
        _contextFactory = contextFactory ?? throw new ArgumentNullException(nameof(contextFactory));
    }

    public long Add(ProgressSnapshot s)
    {
        ArgumentNullException.ThrowIfNull(s);
        using LocalizationDbContext db = _contextFactory();
        var row = new ProgressSnapshotEntity
        {
            TakenAt = s.TakenAt.ToUniversalTime(),
            Total = s.Total,
            Approved = s.Approved,
            Untranslated = s.Untranslated,
            WithCandidates = s.WithCandidates,
            NeedsReview = s.NeedsReview,
            ProgressPercent = s.ProgressPercent,
            CommitHash = s.CommitHash,
        };
        db.ProgressSnapshots.Add(row);
        db.SaveChanges();
        return row.Id;
    }

    public IReadOnlyList<StoredSnapshot> GetAll()
    {
        using LocalizationDbContext db = _contextFactory();
        return db.ProgressSnapshots
            .AsNoTracking()
            .OrderBy(x => x.Id)
            .AsEnumerable()
            .Select(x => new StoredSnapshot(
                x.Id,
                new ProgressSnapshot(x.TakenAt, x.Total, x.Approved, x.Untranslated, x.WithCandidates, x.NeedsReview, x.ProgressPercent, x.CommitHash),
                x.ReportSentAt))
            .ToList();
    }

    public void MarkReportSent(long id, DateTimeOffset sentAt)
    {
        using LocalizationDbContext db = _contextFactory();
        ProgressSnapshotEntity row = db.ProgressSnapshots.SingleOrDefault(x => x.Id == id)
            ?? throw new InvalidOperationException($"Знімок {id} не знайдено.");
        row.ReportSentAt = sentAt.ToUniversalTime();
        db.SaveChanges();
    }
}
