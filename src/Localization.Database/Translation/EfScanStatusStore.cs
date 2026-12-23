using Localization.Core.Enums;
using Localization.Database.Entities;
using Localization.Manager.Reporting;
using Microsoft.EntityFrameworkCore;

namespace Localization.Database.Translation;

/// <summary>Підсумок останнього сканування головного джерела з таблиці <c>RepositoryScans</c> (<see cref="IScanStatusStore"/>).</summary>
public sealed class EfScanStatusStore : IScanStatusStore
{
    private readonly Func<LocalizationDbContext> _contextFactory;

    public EfScanStatusStore(Func<LocalizationDbContext> contextFactory)
    {
        _contextFactory = contextFactory ?? throw new ArgumentNullException(nameof(contextFactory));
    }

    public ScanOutcome LastScan()
    {
        using LocalizationDbContext db = _contextFactory();
        ScanStatus? status = db.RepositoryScans.AsNoTracking()
            .Where(s => s.Repository.Role == RepositoryRole.Main)
            .OrderByDescending(s => s.Id)
            .Select(s => (ScanStatus?)s.Status)
            .FirstOrDefault();

        return status switch
        {
            ScanStatus.Completed or ScanStatus.CompletedWithErrors => ScanOutcome.Succeeded,
            ScanStatus.Failed or ScanStatus.Cancelled => ScanOutcome.Failed,
            _ => ScanOutcome.Unknown,
        };
    }
}
