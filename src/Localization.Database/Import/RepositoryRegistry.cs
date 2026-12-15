using Localization.Database.Entities;
using Microsoft.EntityFrameworkCore;

namespace Localization.Database.Import;

/// <summary>Реєстрація джерел і запис історії сканувань.</summary>
public static class RepositoryRegistry
{
    /// <summary>Створює або оновлює запис про джерело за унікальною назвою. Повертає його Id.</summary>
    public static async Task<int> EnsureRepositoryAsync(
        LocalizationDbContext db, RepositoryInfo info, DateTimeOffset now, CancellationToken cancellationToken = default)
    {
        Repository? repository = await db.Repositories.SingleOrDefaultAsync(r => r.Name == info.Name, cancellationToken);
        if (repository is null)
        {
            repository = new Repository { Name = info.Name, CreatedAt = now };
            db.Repositories.Add(repository);
        }

        repository.GitUrl = info.GitUrl;
        repository.Branch = info.Branch;
        repository.LocalePath = info.LocalePath;
        repository.Role = info.Role;
        repository.IsEnabled = info.IsEnabled;
        repository.Notes = info.Notes;
        repository.UpdatedAt = now;

        await db.SaveChangesAsync(cancellationToken);
        int id = repository.Id;
        db.Entry(repository).State = EntityState.Detached;
        return id;
    }

    /// <summary>Записує завершене сканування. Повертає його Id.</summary>
    public static async Task<int> RecordScanAsync(
        LocalizationDbContext db, int repositoryId, ScanRecord record, CancellationToken cancellationToken = default)
    {
        var scan = new RepositoryScan
        {
            RepositoryId = repositoryId,
            Status = record.Status,
            CommitHash = record.CommitHash,
            StartedAt = record.StartedAt,
            FinishedAt = record.FinishedAt,
            Error = record.Error is { Length: > 4000 } error ? error[..4000] : record.Error,
            UnitsRead = record.Statistics?.TotalUnits ?? 0,
            SyntaxErrors = record.Statistics?.SyntaxErrors ?? 0,
            DuplicateKeys = record.Statistics?.DuplicateKeys ?? 0,
            MalformedComments = record.Statistics?.MalformedComments ?? 0,
            Ss14CompatEntries = record.Statistics?.Ss14CompatEntries ?? 0,
        };
        db.RepositoryScans.Add(scan);
        await db.SaveChangesAsync(cancellationToken);
        int id = scan.Id;
        db.Entry(scan).State = EntityState.Detached;
        return id;
    }
}
