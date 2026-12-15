using Localization.Database.Entities;
using Microsoft.EntityFrameworkCore;

namespace Localization.Database.Queries;

/// <param name="TotalEntries">Актуальні записи каталогу (IsCurrent).</param>
/// <param name="WithUsableCandidate">Мають хоча б одного актуального usable-кандидата.</param>
/// <param name="OnlyNonUsableCandidates">Мають кандидатів, але жоден не usable (англійська копія, без кирилиці, структурні помилки).</param>
/// <param name="WithoutAnyCandidate">Не мають жодного актуального кандидата.</param>
/// <param name="UsableCandidates">Усього актуальних usable-кандидатів (по одному на пару запис/репозиторій).</param>
/// <param name="StaleCandidates">Актуальні кандидати, зіставлені зі старою версією оригіналу (source hash змінився).</param>
public sealed record CatalogSummary(
    int TotalEntries,
    int WithUsableCandidate,
    int OnlyNonUsableCandidates,
    int WithoutAnyCandidate,
    int UsableCandidates,
    int StaleCandidates);

/// <summary>Однакові тексти з різних репозиторіїв, згруповані за хешем.</summary>
public sealed record CandidateGroup(
    string TextHash,
    string Text,
    CandidateQuality Quality,
    IReadOnlyList<string> Repositories,
    bool IsStale);

public enum QueueKind
{
    /// <summary>Немає жодного usable-кандидата.</summary>
    Untranslated,

    /// <summary>Є хоча б один usable-кандидат (потрібен вибір/затвердження).</summary>
    CandidatesAvailable,
}

public sealed record QueueItem(
    string EntryKey,
    string SourceText,
    string RelativeFilePath,
    int UsableCandidates,
    int DistinctUsableTexts);

/// <summary>Запити каталогу: зведення, групи кандидатів, вибірка черги.</summary>
public static class CatalogQueries
{
    public static async Task<CatalogSummary> GetSummaryAsync(LocalizationDbContext db, CancellationToken cancellationToken = default)
    {
        int total = await db.LocalizationEntries.CountAsync(e => e.IsCurrent, cancellationToken);
        int withUsable = await db.LocalizationEntries.CountAsync(
            e => e.IsCurrent && e.Candidates.Any(c => c.IsCurrent && c.Quality == CandidateQuality.Usable), cancellationToken);
        int withAny = await db.LocalizationEntries.CountAsync(
            e => e.IsCurrent && e.Candidates.Any(c => c.IsCurrent), cancellationToken);
        int usableCandidates = await db.ServerTranslationCandidates.CountAsync(
            c => c.IsCurrent && c.Entry.IsCurrent && c.Quality == CandidateQuality.Usable, cancellationToken);
        int stale = await db.ServerTranslationCandidates.CountAsync(
            c => c.IsCurrent && c.Entry.IsCurrent && c.SourceHashAtImport != c.Entry.SourceHash, cancellationToken);

        return new CatalogSummary(
            TotalEntries: total,
            WithUsableCandidate: withUsable,
            OnlyNonUsableCandidates: withAny - withUsable,
            WithoutAnyCandidate: total - withAny,
            UsableCandidates: usableCandidates,
            StaleCandidates: stale);
    }

    /// <summary>Актуальні кандидати запису, згруповані за TextHash; відсортовані за кількістю репозиторіїв (спадання), потім за хешем.</summary>
    public static async Task<IReadOnlyList<CandidateGroup>> GetCandidateGroupsAsync(
        LocalizationDbContext db, string entryKey, CancellationToken cancellationToken = default)
    {
        var rows = await db.ServerTranslationCandidates
            .AsNoTracking()
            .Where(c => c.IsCurrent && c.Entry.EntryKey == entryKey)
            .Select(c => new
            {
                c.TextHash,
                c.Text,
                c.Quality,
                Repository = c.Repository.Name,
                IsStale = c.SourceHashAtImport != c.Entry.SourceHash,
            })
            .ToListAsync(cancellationToken);

        return rows
            .GroupBy(r => r.TextHash, StringComparer.Ordinal)
            .Select(g => new CandidateGroup(
                g.Key,
                g.First().Text,
                g.First().Quality,
                g.Select(r => r.Repository).OrderBy(n => n, StringComparer.Ordinal).ToList(),
                g.Any(r => r.IsStale)))
            .OrderByDescending(g => g.Repositories.Count)
            .ThenBy(g => g.TextHash, StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>Сторінка вибірки: записи без usable-кандидатів або з ними; необов'язковий фільтр за тегом; стабільний порядок за Id.</summary>
    public static async Task<IReadOnlyList<QueueItem>> GetQueuePageAsync(
        LocalizationDbContext db,
        QueueKind kind,
        int skip,
        int take,
        string? tag = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(skip);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(take);

        IQueryable<LocalizationEntry> query = db.LocalizationEntries.AsNoTracking().Where(e => e.IsCurrent);
        if (tag is not null)
        {
            query = query.Where(e => e.Tags.Any(t => t.Tag.Name == tag));
        }

        query = kind == QueueKind.Untranslated
            ? query.Where(e => !e.Candidates.Any(c => c.IsCurrent && c.Quality == CandidateQuality.Usable))
            : query.Where(e => e.Candidates.Any(c => c.IsCurrent && c.Quality == CandidateQuality.Usable));

        var page = await query
            .OrderBy(e => e.Id)
            .Skip(skip)
            .Take(take)
            .Select(e => new
            {
                e.EntryKey,
                e.SourceText,
                e.RelativeFilePath,
                UsableCandidates = e.Candidates.Count(c => c.IsCurrent && c.Quality == CandidateQuality.Usable),
                DistinctUsableTexts = e.Candidates
                    .Where(c => c.IsCurrent && c.Quality == CandidateQuality.Usable)
                    .Select(c => c.TextHash)
                    .Distinct()
                    .Count(),
            })
            .ToListAsync(cancellationToken);

        return page
            .Select(p => new QueueItem(p.EntryKey, p.SourceText, p.RelativeFilePath, p.UsableCandidates, p.DistinctUsableTexts))
            .ToList();
    }
}
