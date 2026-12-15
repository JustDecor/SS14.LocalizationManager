using Localization.Core.Ast;
using Localization.Core.Models;
using Localization.Database.Entities;
using Microsoft.EntityFrameworkCore;

namespace Localization.Database.Import;

/// <summary>
/// Імпорт кандидатів перекладу з одного репозиторію. Кандидат не є затвердженим перекладом.
/// Для пари (запис, репозиторій) зберігається один рядок; зміна тексту оновлює його.
/// Однакові тексти з різних репозиторіїв не зливаються. Імпортер очищає ChangeTracker, тому потрібен окремий DbContext.
/// </summary>
public sealed class CandidateImporter
{
    private const int ChunkSize = 500;
    private const int IdChunkSize = 1000;

    private sealed class EntryRow
    {
        public long Id { get; init; }
        public string EntryKey { get; init; } = string.Empty;
        public string SourceHash { get; init; } = string.Empty;
    }

    private sealed class ExistingCandidate
    {
        public long Id { get; init; }
        public long EntryId { get; init; }
        public string TextHash { get; init; } = string.Empty;
        public CandidateQuality Quality { get; init; }
        public string? StructureErrors { get; init; }
        public string SourceHashAtImport { get; init; } = string.Empty;
        public string RelativeFilePath { get; init; } = string.Empty;
        public int StartLine { get; init; }
        public int EndLine { get; init; }
        public bool IsCurrent { get; init; }
    }

    private sealed record Change(long CandidateId, CandidateImportItem Item, string EnglishHash);

    /// <param name="markMissingAsNotCurrent">
    /// false, якщо скан джерела неповний (синтаксичні помилки): відсутність кандидата тоді не означає, що його прибрали з джерела.
    /// </param>
    public async Task<CandidateImportSummary> ImportAsync(
        LocalizationDbContext db,
        int repositoryId,
        int scanId,
        string commitHash,
        IReadOnlyList<CandidateImportItem> items,
        bool markMissingAsNotCurrent,
        DateTimeOffset now,
        CancellationToken cancellationToken = default)
    {
        db.ChangeTracker.Clear();

        Dictionary<string, EntryRow> entries = await db.LocalizationEntries
            .AsNoTracking()
            .Where(e => e.IsCurrent)
            .Select(e => new EntryRow { Id = e.Id, EntryKey = e.EntryKey, SourceHash = e.SourceHash })
            .ToDictionaryAsync(e => e.EntryKey, StringComparer.Ordinal, cancellationToken);

        Dictionary<long, ExistingCandidate> existing = await db.ServerTranslationCandidates
            .AsNoTracking()
            .Where(c => c.RepositoryId == repositoryId)
            .Select(c => new ExistingCandidate
            {
                Id = c.Id,
                EntryId = c.EntryId,
                TextHash = c.TextHash,
                Quality = c.Quality,
                StructureErrors = c.StructureErrors,
                SourceHashAtImport = c.SourceHashAtImport,
                RelativeFilePath = c.RelativeFilePath,
                StartLine = c.StartLine,
                EndLine = c.EndLine,
                IsCurrent = c.IsCurrent,
            })
            .ToDictionaryAsync(c => c.EntryId, cancellationToken);

        var toAdd = new List<(CandidateImportItem Item, long EntryId, string EnglishHash)>();
        var toChange = new List<Change>();
        var unchangedIds = new List<long>();
        var seenEntryIds = new HashSet<long>();
        int skipped = 0;

        foreach (CandidateImportItem item in items)
        {
            if (!entries.TryGetValue(item.EntryKey, out EntryRow? entry))
            {
                skipped++;
                continue;
            }

            if (!seenEntryIds.Add(entry.Id))
            {
                continue;
            }

            if (!existing.TryGetValue(entry.Id, out ExistingCandidate? current))
            {
                toAdd.Add((item, entry.Id, entry.SourceHash));
                continue;
            }

            FtlEntry candidate = item.Candidate;
            bool same = current.IsCurrent
                && string.Equals(current.TextHash, candidate.SourceHash, StringComparison.Ordinal)
                && current.Quality == item.Quality
                && string.Equals(current.StructureErrors, item.StructureErrors, StringComparison.Ordinal)
                && string.Equals(current.SourceHashAtImport, entry.SourceHash, StringComparison.Ordinal)
                && string.Equals(current.RelativeFilePath, candidate.RelativeFilePath, StringComparison.Ordinal)
                && current.StartLine == candidate.StartLine
                && current.EndLine == candidate.EndLine;

            if (same)
            {
                unchangedIds.Add(current.Id);
            }
            else
            {
                toChange.Add(new Change(current.Id, item, entry.SourceHash));
            }
        }

        foreach (var chunk in toAdd.Chunk(ChunkSize))
        {
            foreach ((CandidateImportItem item, long entryId, string englishHash) in chunk)
            {
                var entity = new ServerTranslationCandidate
                {
                    EntryId = entryId,
                    RepositoryId = repositoryId,
                    FirstSeenAt = now,
                };
                Apply(entity, item, englishHash, scanId, commitHash, now);
                db.ServerTranslationCandidates.Add(entity);
            }

            await db.SaveChangesAsync(cancellationToken);
            db.ChangeTracker.Clear();
        }

        foreach (Change[] chunk in toChange.Chunk(ChunkSize))
        {
            long[] ids = chunk.Select(c => c.CandidateId).ToArray();
            Dictionary<long, ServerTranslationCandidate> entities = await db.ServerTranslationCandidates
                .Where(c => ids.Contains(c.Id))
                .ToDictionaryAsync(c => c.Id, cancellationToken);

            foreach (Change change in chunk)
            {
                Apply(entities[change.CandidateId], change.Item, change.EnglishHash, scanId, commitHash, now);
            }

            await db.SaveChangesAsync(cancellationToken);
            db.ChangeTracker.Clear();
        }

        foreach (long[] chunk in unchangedIds.Chunk(IdChunkSize))
        {
            await db.ServerTranslationCandidates
                .Where(c => chunk.Contains(c.Id))
                .ExecuteUpdateAsync(
                    s => s.SetProperty(c => c.LastSeenAt, now)
                        .SetProperty(c => c.LastSeenScanId, (int?)scanId)
                        .SetProperty(c => c.CommitHash, commitHash),
                    cancellationToken);
        }

        int markedNotCurrent = 0;
        if (markMissingAsNotCurrent)
        {
            long[] missing = existing.Values
                .Where(c => c.IsCurrent && !seenEntryIds.Contains(c.EntryId))
                .Select(c => c.Id)
                .ToArray();
            foreach (long[] chunk in missing.Chunk(IdChunkSize))
            {
                markedNotCurrent += await db.ServerTranslationCandidates
                    .Where(c => chunk.Contains(c.Id))
                    .ExecuteUpdateAsync(s => s.SetProperty(c => c.IsCurrent, false), cancellationToken);
            }
        }

        return new CandidateImportSummary(
            Added: toAdd.Count,
            Changed: toChange.Count,
            Unchanged: unchangedIds.Count,
            MarkedNotCurrent: markedNotCurrent,
            SkippedUnknownEntry: skipped);
    }

    private static void Apply(
        ServerTranslationCandidate entity,
        CandidateImportItem item,
        string englishHash,
        int scanId,
        string commitHash,
        DateTimeOffset now)
    {
        FtlEntry candidate = item.Candidate;
        entity.Text = candidate.SourceText;
        entity.RawSource = candidate.RawSource;
        entity.AstJson = FtlAstJson.Serialize(candidate.AstData);
        entity.StructureSignature = candidate.StructureSignature.ToCanonicalString();
        entity.TextHash = candidate.SourceHash;
        entity.Quality = item.Quality;
        entity.StructureErrors = item.StructureErrors;
        entity.CommitHash = commitHash;
        entity.RelativeFilePath = candidate.RelativeFilePath;
        entity.StartLine = candidate.StartLine;
        entity.EndLine = candidate.EndLine;
        entity.SourceHashAtImport = englishHash;
        entity.IsCurrent = true;
        entity.LastSeenAt = now;
        entity.LastSeenScanId = scanId;
    }
}
