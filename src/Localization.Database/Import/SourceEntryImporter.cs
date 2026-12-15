using Localization.Core.Ast;
using Localization.Core.Models;
using Localization.Database.Entities;
using Microsoft.EntityFrameworkCore;

namespace Localization.Database.Import;

/// <summary>
/// Імпорт англійських записів у каталог. Ідентифікація — за <c>EntryKey</c>, шлях файла лише оновлюється.
/// Зміна source hash додає ревізію й не затирає історію. Записи, яких більше немає, не видаляються, а позначаються
/// <c>IsCurrent=false</c>. Імпортер очищає ChangeTracker контексту, тому використовуйте окремий екземпляр DbContext.
/// </summary>
public sealed class SourceEntryImporter
{
    private const int ChunkSize = 500;
    private const int IdChunkSize = 1000;

    private sealed class ExistingRow
    {
        public long Id { get; init; }
        public string EntryKey { get; init; } = string.Empty;
        public string SourceHash { get; init; } = string.Empty;
        public bool IsCurrent { get; init; }
        public string RelativeFilePath { get; init; } = string.Empty;
        public int StartLine { get; init; }
        public int EndLine { get; init; }
    }

    private sealed record Update(long Id, FtlEntry Entry, bool SourceChanged);

    /// <param name="scanId">Id запису RepositoryScan головного джерела (уже збереженого).</param>
    /// <param name="commitHash">Commit головного репозиторію для ревізій.</param>
    /// <param name="markMissingAsNotCurrent">
    /// false, якщо скан неповний (синтаксичні помилки чи недоступні файли): відсутність запису тоді не означає, що його видалено з джерела.
    /// </param>
    public async Task<SourceImportSummary> ImportAsync(
        LocalizationDbContext db,
        int scanId,
        string? commitHash,
        IReadOnlyList<FtlEntry> entries,
        bool markMissingAsNotCurrent,
        DateTimeOffset now,
        CancellationToken cancellationToken = default)
    {
        db.ChangeTracker.Clear();

        Dictionary<string, int> tagIds = await EnsureTagsAsync(db, entries, cancellationToken);

        Dictionary<string, ExistingRow> existing = await db.LocalizationEntries
            .AsNoTracking()
            .Select(e => new ExistingRow
            {
                Id = e.Id,
                EntryKey = e.EntryKey,
                SourceHash = e.SourceHash,
                IsCurrent = e.IsCurrent,
                RelativeFilePath = e.RelativeFilePath,
                StartLine = e.StartLine,
                EndLine = e.EndLine,
            })
            .ToDictionaryAsync(r => r.EntryKey, StringComparer.Ordinal, cancellationToken);

        var toAdd = new List<FtlEntry>();
        var toUpdate = new List<Update>();
        var unchangedIds = new List<long>();
        var seenKeys = new HashSet<string>(StringComparer.Ordinal);
        var seenIds = new HashSet<long>();
        int sourceChanged = 0, reactivated = 0, moved = 0;

        foreach (FtlEntry entry in entries)
        {
            if (!seenKeys.Add(entry.EntryKey))
            {
                continue;
            }

            if (!existing.TryGetValue(entry.EntryKey, out ExistingRow? row))
            {
                toAdd.Add(entry);
                continue;
            }

            seenIds.Add(row.Id);
            bool changed = !string.Equals(row.SourceHash, entry.SourceHash, StringComparison.Ordinal);
            bool wasNotCurrent = !row.IsCurrent;
            bool hasMoved = !string.Equals(row.RelativeFilePath, entry.RelativeFilePath, StringComparison.Ordinal)
                || row.StartLine != entry.StartLine
                || row.EndLine != entry.EndLine;

            if (changed)
            {
                sourceChanged++;
                toUpdate.Add(new Update(row.Id, entry, SourceChanged: true));
            }
            else if (wasNotCurrent)
            {
                reactivated++;
                toUpdate.Add(new Update(row.Id, entry, SourceChanged: false));
            }
            else if (hasMoved)
            {
                moved++;
                toUpdate.Add(new Update(row.Id, entry, SourceChanged: false));
            }
            else
            {
                unchangedIds.Add(row.Id);
            }
        }

        foreach (FtlEntry[] chunk in toAdd.Chunk(ChunkSize))
        {
            foreach (FtlEntry entry in chunk)
            {
                db.LocalizationEntries.Add(CreateEntity(entry, scanId, commitHash, now, tagIds));
            }

            await db.SaveChangesAsync(cancellationToken);
            db.ChangeTracker.Clear();
        }

        foreach (Update[] chunk in toUpdate.Chunk(ChunkSize))
        {
            long[] ids = chunk.Select(u => u.Id).ToArray();
            Dictionary<long, LocalizationEntry> entities = await db.LocalizationEntries
                .Include(e => e.Tags)
                .Where(e => ids.Contains(e.Id))
                .ToDictionaryAsync(e => e.Id, cancellationToken);

            foreach (Update update in chunk)
            {
                LocalizationEntry entity = entities[update.Id];
                FtlEntry entry = update.Entry;
                ApplyLocation(entity, entry);
                entity.IsCurrent = true;
                entity.LastSeenScanId = scanId;
                entity.UpdatedAt = now;

                if (update.SourceChanged)
                {
                    ApplySource(entity, entry);
                    entity.Revisions.Add(CreateRevision(entry, scanId, commitHash, now));
                    SyncAutomaticTags(db, entity, entry, tagIds, now);
                }
            }

            await db.SaveChangesAsync(cancellationToken);
            db.ChangeTracker.Clear();
        }

        foreach (long[] chunk in unchangedIds.Chunk(IdChunkSize))
        {
            await db.LocalizationEntries
                .Where(e => chunk.Contains(e.Id))
                .ExecuteUpdateAsync(s => s.SetProperty(e => e.LastSeenScanId, (int?)scanId), cancellationToken);
        }

        int markedNotCurrent = 0;
        if (markMissingAsNotCurrent)
        {
            long[] missing = existing.Values.Where(r => r.IsCurrent && !seenIds.Contains(r.Id)).Select(r => r.Id).ToArray();
            foreach (long[] chunk in missing.Chunk(IdChunkSize))
            {
                markedNotCurrent += await db.LocalizationEntries
                    .Where(e => chunk.Contains(e.Id))
                    .ExecuteUpdateAsync(
                        s => s.SetProperty(e => e.IsCurrent, false).SetProperty(e => e.UpdatedAt, now),
                        cancellationToken);
            }
        }

        return new SourceImportSummary(
            Added: toAdd.Count,
            SourceChanged: sourceChanged,
            Reactivated: reactivated,
            Moved: moved,
            Unchanged: unchangedIds.Count,
            MarkedNotCurrent: markedNotCurrent);
    }

    private static async Task<Dictionary<string, int>> EnsureTagsAsync(
        LocalizationDbContext db, IReadOnlyList<FtlEntry> entries, CancellationToken cancellationToken)
    {
        string[] wanted = entries.SelectMany(e => e.Tags).Distinct(StringComparer.Ordinal).ToArray();
        Dictionary<string, int> ids = await db.TranslationTags
            .AsNoTracking()
            .ToDictionaryAsync(t => t.Name, t => t.Id, StringComparer.Ordinal, cancellationToken);

        var created = new List<TranslationTag>();
        foreach (string name in wanted)
        {
            if (!ids.ContainsKey(name))
            {
                created.Add(new TranslationTag { Name = name, IsAutomatic = name != EntryTags.ManualReview });
            }
        }

        if (created.Count > 0)
        {
            db.TranslationTags.AddRange(created);
            await db.SaveChangesAsync(cancellationToken);
            foreach (TranslationTag tag in created)
            {
                ids[tag.Name] = tag.Id;
            }

            db.ChangeTracker.Clear();
        }

        return ids;
    }

    private static LocalizationEntry CreateEntity(
        FtlEntry entry, int scanId, string? commitHash, DateTimeOffset now, Dictionary<string, int> tagIds)
    {
        var entity = new LocalizationEntry
        {
            EntryKey = entry.EntryKey,
            EntryKind = entry.EntryKind,
            FluentId = entry.FluentId,
            AttributeName = entry.AttributeName,
            IsCurrent = true,
            LastSeenScanId = scanId,
            CreatedAt = now,
            UpdatedAt = now,
        };
        ApplySource(entity, entry);
        ApplyLocation(entity, entry);
        entity.Revisions.Add(CreateRevision(entry, scanId, commitHash, now));
        foreach (string tag in entry.Tags.Distinct(StringComparer.Ordinal))
        {
            entity.Tags.Add(new LocalizationEntryTag { TagId = tagIds[tag], AddedAt = now });
        }

        return entity;
    }

    private static void ApplySource(LocalizationEntry entity, FtlEntry entry)
    {
        entity.SourceText = entry.SourceText;
        entity.RawSource = entry.RawSource;
        entity.EntryRawSource = entry.EntryRawSource;
        entity.AstJson = FtlAstJson.Serialize(entry.AstData);
        entity.StructureSignature = entry.StructureSignature.ToCanonicalString();
        entity.SourceHash = entry.SourceHash;
    }

    private static void ApplyLocation(LocalizationEntry entity, FtlEntry entry)
    {
        entity.RelativeFilePath = entry.RelativeFilePath;
        entity.StartLine = entry.StartLine;
        entity.EndLine = entry.EndLine;
        entity.LeadingComments = entry.LeadingComments.Count > 0 ? string.Join("\n", entry.LeadingComments) : null;
        entity.GroupComment = entry.GroupComment;
    }

    private static EntrySourceRevision CreateRevision(FtlEntry entry, int scanId, string? commitHash, DateTimeOffset now) => new()
    {
        SourceHash = entry.SourceHash,
        SourceText = entry.SourceText,
        RawSource = entry.RawSource,
        AstJson = FtlAstJson.Serialize(entry.AstData),
        StructureSignature = entry.StructureSignature.ToCanonicalString(),
        ScanId = scanId,
        CommitHash = commitHash,
        RecordedAt = now,
    };

    /// <summary>Автоматичні теги (AddedBy == null) синхронізуються з Reader; ручні теги не змінюються.</summary>
    private static void SyncAutomaticTags(
        LocalizationDbContext db, LocalizationEntry entity, FtlEntry entry, Dictionary<string, int> tagIds, DateTimeOffset now)
    {
        HashSet<int> desired = entry.Tags.Select(t => tagIds[t]).ToHashSet();
        foreach (LocalizationEntryTag link in entity.Tags.ToList())
        {
            if (link.AddedBy is not null)
            {
                // Ручний тег: не чіпаємо і не дублюємо автоматичним.
                desired.Remove(link.TagId);
            }
            else if (!desired.Remove(link.TagId))
            {
                db.LocalizationEntryTags.Remove(link);
            }
        }

        foreach (int tagId in desired)
        {
            entity.Tags.Add(new LocalizationEntryTag { TagId = tagId, AddedAt = now });
        }
    }
}
