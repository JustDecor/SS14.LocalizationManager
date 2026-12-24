using System.Data.Common;
using Localization.Database.Entities;
using Localization.Manager.Reporting;
using Localization.Manager.Translation;
using Localization.Manager.Voting;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using NpgsqlTypes;

namespace Localization.Database.Translation;

/// <summary>
/// <see cref="IEntryCatalog"/> над БД: поточні англійські записи + кандидати з репозиторіїв (<see cref="EntryInfoMapper"/>),
/// доповнені чинним рішенням, пропозиціями користувачів і відкритими голосуваннями (<see cref="EntryOverlayBuilder"/>).
/// Кожен виклик — короткий контекст; даних не кешує (стан змінюється командами й голосуваннями), крім індексу токенів.
/// Черга й прогрес на Postgres рахуються в SQL (<see cref="IEntryInsights"/>), бо повний каталог — це десятки тисяч
/// рядків, а їх передача з хмарної бази триває хвилини. <see cref="All"/> лишається для інших провайдерів (тести).
/// </summary>
public sealed class DbEntryCatalog : IEntryCatalog, IEntryInsights
{
    private static readonly TimeSpan TokenIndexMinAge = TimeSpan.FromSeconds(30);

    private const string LatestDecisionCte =
        "latest AS ("
        + " SELECT DISTINCT ON (\"EntryKey\") \"EntryKey\", \"SourceHash\", \"DecidedAt\""
        + " FROM \"TranslationDecisions\" ORDER BY \"EntryKey\", \"Id\" DESC)";

    private const string ActiveProposalsCte =
        "active_proposals AS ("
        + " SELECT DISTINCT \"EntryKey\" FROM \"TranslationProposals\" WHERE \"Status\" = 'Active')";

    private const string SuitableExists =
        "EXISTS (SELECT 1 FROM \"ServerTranslationCandidates\" c"
        + " WHERE c.\"EntryId\" = e.\"Id\" AND c.\"IsCurrent\""
        + " AND c.\"Quality\" = 'Usable' AND c.\"SourceHashAtImport\" = e.\"SourceHash\")";

    // Скільки різних придатних текстів має запис: за цим числом черга ставить «багатоваріантні» записи першими.
    private const string SuitableCount =
        "(SELECT count(DISTINCT c.\"Text\") FROM \"ServerTranslationCandidates\" c"
        + " WHERE c.\"EntryId\" = e.\"Id\" AND c.\"IsCurrent\""
        + " AND c.\"Quality\" = 'Usable' AND c.\"SourceHashAtImport\" = e.\"SourceHash\")";

    private const string QueueSql =
        "WITH " + LatestDecisionCte + ", "
        + ActiveProposalsCte + " "
        + "SELECT s.\"EntryKey\", s.\"Priority\" FROM ("
        + " SELECT e.\"EntryKey\" AS \"EntryKey\","
        + " length(e.\"SourceText\") AS \"SourceTextLength\","
        + " CASE"
        + " WHEN d.\"EntryKey\" IS NOT NULL AND d.\"SourceHash\" <> e.\"SourceHash\" THEN 1"
        + " WHEN d.\"EntryKey\" IS NOT NULL THEN 5"
        + " WHEN p.\"EntryKey\" IS NOT NULL THEN 3"
        + " WHEN " + SuitableExists + " THEN 3"
        + " WHEN EXISTS (SELECT 1 FROM \"ServerTranslationCandidates\" c"
        + " WHERE c.\"EntryId\" = e.\"Id\" AND c.\"IsCurrent\") THEN 4"
        + " ELSE 2 END AS \"Priority\","
        + " EXISTS (SELECT 1 FROM \"LocalizationEntryTags\" t"
        + " JOIN \"TranslationTags\" g ON g.\"Id\" = t.\"TagId\""
        + " WHERE t.\"EntryId\" = e.\"Id\" AND g.\"Name\" = 'ManualReview') AS \"ManualReview\","
        + " (p.\"EntryKey\" IS NOT NULL) AS \"Proposed\","
        + SuitableExists + " AS \"Suitable\","
        + SuitableCount + " AS \"Variants\","
        + " sh.\"LastShownAt\" AS \"LastShownAt\","
        + " GREATEST("
        + " COALESCE(d.\"DecidedAt\", '-infinity'::timestamptz),"
        + " COALESCE((SELECT max(r.\"RecordedAt\") FROM \"EntrySourceRevisions\" r WHERE r.\"EntryId\" = e.\"Id\"), '-infinity'::timestamptz),"
        + " COALESCE((SELECT max(c2.\"FirstSeenAt\") FROM \"ServerTranslationCandidates\" c2 WHERE c2.\"EntryId\" = e.\"Id\" AND c2.\"IsCurrent\"), '-infinity'::timestamptz),"
        + " COALESCE((SELECT max(p2.\"CreatedAt\") FROM \"TranslationProposals\" p2 WHERE p2.\"EntryKey\" = e.\"EntryKey\" AND p2.\"Status\" <> 'Superseded'), '-infinity'::timestamptz),"
        + " e.\"CreatedAt\") AS \"StateChangedAt\""
        + " FROM \"LocalizationEntries\" e"
        + " LEFT JOIN latest d ON d.\"EntryKey\" = e.\"EntryKey\""
        + " LEFT JOIN active_proposals p ON p.\"EntryKey\" = e.\"EntryKey\""
        + " LEFT JOIN \"EntryShows\" sh ON sh.\"EntryKey\" = e.\"EntryKey\""
        + " WHERE e.\"IsCurrent\" AND NOT (e.\"EntryKey\" = ANY(@voting))"
        + ") s"
        + " WHERE (@minVariants = 0 OR s.\"Variants\" >= @minVariants)"
        + " AND NOT (@useCooldown AND s.\"LastShownAt\" IS NOT NULL"
        + " AND s.\"LastShownAt\" > @coolBefore AND s.\"StateChangedAt\" <= s.\"LastShownAt\")"
        + " ORDER BY CASE WHEN @prefer THEN s.\"Variants\" ELSE 0 END DESC,"
        + " s.\"Priority\","
        + " CASE WHEN @demote AND s.\"ManualReview\" THEN 1 ELSE 0 END,"
        + " s.\"SourceTextLength\", s.\"LastShownAt\" ASC NULLS FIRST, s.\"EntryKey\""
        + " LIMIT @limit";

    private const string StatusSql =
        "WITH " + LatestDecisionCte + ", "
        + ActiveProposalsCte + " "
        + "SELECT count(*) AS \"Total\","
        + " count(*) FILTER (WHERE s.\"Voting\") AS \"Voting\","
        + " count(*) FILTER (WHERE NOT s.\"Voting\" AND s.\"DecisionHash\" IS NOT NULL"
        + " AND s.\"DecisionHash\" = s.\"SourceHash\") AS \"Approved\","
        + " count(*) FILTER (WHERE NOT s.\"Voting\" AND s.\"DecisionHash\" IS NOT NULL"
        + " AND s.\"DecisionHash\" <> s.\"SourceHash\") AS \"Outdated\","
        + " count(*) FILTER (WHERE NOT s.\"Voting\" AND s.\"DecisionHash\" IS NULL AND s.\"Proposed\") AS \"Proposed\","
        + " count(*) FILTER (WHERE NOT s.\"Voting\" AND s.\"DecisionHash\" IS NULL"
        + " AND NOT s.\"Proposed\" AND s.\"Suitable\") AS \"CandidatesAvailable\""
        + " FROM ("
        + " SELECT e.\"SourceHash\" AS \"SourceHash\", d.\"SourceHash\" AS \"DecisionHash\","
        + " (e.\"EntryKey\" = ANY(@voting)) AS \"Voting\","
        + " (p.\"EntryKey\" IS NOT NULL) AS \"Proposed\","
        + " " + SuitableExists + " AS \"Suitable\""
        + " FROM \"LocalizationEntries\" e"
        + " LEFT JOIN latest d ON d.\"EntryKey\" = e.\"EntryKey\""
        + " LEFT JOIN active_proposals p ON p.\"EntryKey\" = e.\"EntryKey\""
        + " WHERE e.\"IsCurrent\""
        + ") s";

    private readonly Func<LocalizationDbContext> _contextFactory;
    private readonly IProposalStore _proposals;
    private readonly PollRegistry? _polls;
    private readonly IEntryShowStore? _shows;
    private readonly ICandidateRejectionStore? _rejections;
    private readonly TimeProvider _time;

    private readonly object _tokenGate = new();
    private Dictionary<string, string> _tokenIndex = new(StringComparer.Ordinal);
    private DateTimeOffset _tokenIndexBuiltAt = DateTimeOffset.MinValue;

    public DbEntryCatalog(
        Func<LocalizationDbContext> contextFactory,
        IProposalStore proposals,
        PollRegistry? polls = null,
        TimeProvider? time = null,
        IEntryShowStore? shows = null,
        ICandidateRejectionStore? rejections = null)
    {
        _contextFactory = contextFactory ?? throw new ArgumentNullException(nameof(contextFactory));
        _proposals = proposals ?? throw new ArgumentNullException(nameof(proposals));
        _polls = polls;
        _time = time ?? TimeProvider.System;
        _shows = shows;
        _rejections = rejections;
    }

    public EntryDetails? Find(string entryKey)
    {
        if (string.IsNullOrWhiteSpace(entryKey))
        {
            return null;
        }

        using LocalizationDbContext db = _contextFactory();
        LocalizationEntry? entry = WithIncludes(db.LocalizationEntries.AsNoTracking())
            .FirstOrDefault(e => e.EntryKey == entryKey && e.IsCurrent);
        if (entry is null)
        {
            return null;
        }

        TranslationDecisionEntity? decision = db.TranslationDecisions
            .AsNoTracking()
            .Where(d => d.EntryKey == entryKey)
            .OrderByDescending(d => d.Id)
            .FirstOrDefault();

        EntryOverlay overlay = EntryOverlayBuilder.Build(
            entry,
            decision,
            _proposals.GetForEntry(entryKey),
            OpenVotingKeys().Contains(entryKey),
            RejectedFor(entryKey),
            _shows?.GetLastShown(entryKey));
        return ToDetails(entry, overlay);
    }

    public IReadOnlyList<EntryContextLine> GetContextLines(string entryKey)
    {
        if (string.IsNullOrWhiteSpace(entryKey))
        {
            return Array.Empty<EntryContextLine>();
        }

        using LocalizationDbContext db = _contextFactory();
        LocalizationEntry? current = db.LocalizationEntries.AsNoTracking()
            .FirstOrDefault(e => e.EntryKey == entryKey && e.IsCurrent);
        if (current is null || string.IsNullOrWhiteSpace(current.RelativeFilePath) || current.StartLine <= 0)
        {
            return Array.Empty<EntryContextLine>();
        }

        string file = current.RelativeFilePath;
        List<LocalizationEntry> ordered = db.LocalizationEntries.AsNoTracking()
            .Where(e => e.IsCurrent && e.RelativeFilePath == file && e.StartLine > 0)
            .ToList()
            .OrderBy(e => e.StartLine)
            .ThenBy(e => e.EntryKey, StringComparer.Ordinal)
            .ToList();
        int idx = ordered.FindIndex(e => string.Equals(e.EntryKey, entryKey, StringComparison.Ordinal));
        if (idx < 0)
        {
            return Array.Empty<EntryContextLine>();
        }

        const int radius = 3;
        int start = Math.Max(0, idx - radius);
        int end = Math.Min(ordered.Count, idx + radius + 1);
        return ordered.GetRange(start, end - start)
            .Where(e => !string.Equals(e.EntryKey, entryKey, StringComparison.Ordinal))
            .Select(e => new EntryContextLine(e.EntryKey, e.SourceText, e.StartLine))
            .ToList();
    }

    public IReadOnlyList<EntryInfo> All()
    {
        using LocalizationDbContext db = _contextFactory();

        // Легкі проєкції: важкі стовпці (RawSource, AstJson, EntryRawSource) не завантажуються —
        // черзі й підрахунку прогресу вони не потрібні.
        var entries = db.LocalizationEntries.AsNoTracking()
            .Where(e => e.IsCurrent)
            .Select(e => new
            {
                e.Id,
                e.EntryKey,
                e.SourceHash,
                SourceTextLength = e.SourceText.Length,
                e.CreatedAt,
            })
            .ToList();

        var candidates = db.ServerTranslationCandidates.AsNoTracking()
            .Where(c => c.Entry.IsCurrent)
            .Select(c => new
            {
                c.EntryId,
                Snapshot = new CandidateSnapshot(
                    "repo:" + c.Id,
                    c.Text,
                    c.Quality,
                    c.SourceHashAtImport,
                    c.FirstSeenAt,
                    c.Repository.Name,
                    c.IsCurrent),
            })
            .ToList();

        var tags = db.LocalizationEntryTags.AsNoTracking()
            .Select(t => new { t.EntryId, Name = t.Tag.Name })
            .ToList();

        // SQLite (тести) не сортує DateTimeOffset, тому найпізніша ревізія обчислюється в пам'яті.
        var revisions = db.EntrySourceRevisions.AsNoTracking()
            .Select(r => new { r.EntryId, r.RecordedAt })
            .ToList();

        // Останнє рішення на ключ — рядок із найбільшим Id (порядок за Id, не за часом: SQLite не сортує DateTimeOffset).
        Dictionary<string, TranslationDecisionEntity> decisions = db.TranslationDecisions
            .AsNoTracking()
            .AsEnumerable()
            .GroupBy(d => d.EntryKey, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(d => d.Id).First(), StringComparer.Ordinal);

        Dictionary<string, List<TranslationProposal>> proposals = _proposals.GetActive()
            .GroupBy(p => p.EntryKey, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);

        Dictionary<long, List<CandidateSnapshot>> candidatesByEntry = candidates
            .GroupBy(c => c.EntryId)
            .ToDictionary(g => g.Key, g => g.Select(c => c.Snapshot).ToList());

        Dictionary<long, List<string>> tagsByEntry = tags
            .GroupBy(t => t.EntryId)
            .ToDictionary(g => g.Key, g => g.Select(t => t.Name).ToList());

        Dictionary<long, DateTimeOffset> lastRevisionByEntry = revisions
            .GroupBy(r => r.EntryId)
            .ToDictionary(g => g.Key, g => g.Max(r => r.RecordedAt));

        HashSet<string> voting = OpenVotingKeys();
        string[] allKeys = entries.Select(e => e.EntryKey).ToArray();
        IReadOnlyDictionary<string, DateTimeOffset> shown = _shows?.GetLastShown(allKeys)
            ?? new Dictionary<string, DateTimeOffset>(StringComparer.Ordinal);
        IReadOnlyDictionary<string, IReadOnlyCollection<string>> rejected = _rejections?.GetRejected(allKeys)
            ?? new Dictionary<string, IReadOnlyCollection<string>>(StringComparer.Ordinal);

        var result = new List<EntryInfo>(entries.Count);
        foreach (var e in entries)
        {
            var keyOnly = new LocalizationEntry { EntryKey = e.EntryKey, SourceHash = e.SourceHash };
            EntryOverlay overlay = EntryOverlayBuilder.Build(
                keyOnly,
                decisions.GetValueOrDefault(e.EntryKey),
                proposals.GetValueOrDefault(e.EntryKey) ?? new List<TranslationProposal>(),
                voting.Contains(e.EntryKey),
                rejected.GetValueOrDefault(e.EntryKey),
                shown.TryGetValue(e.EntryKey, out DateTimeOffset lastShown) ? lastShown : null);

            result.Add(EntryInfoMapper.Map(
                e.EntryKey,
                e.SourceHash,
                e.SourceTextLength,
                e.CreatedAt,
                candidatesByEntry.GetValueOrDefault(e.Id) ?? new List<CandidateSnapshot>(),
                lastRevisionByEntry.GetValueOrDefault(e.Id),
                tagsByEntry.GetValueOrDefault(e.Id) ?? new List<string>(),
                overlay));
        }

        return result;
    }

    /// <inheritdoc />
    /// <remarks>Postgres: сортування й відбір робляться в SQL, тому передаються лише вибрані рядки.</remarks>
    public IReadOnlyList<QueueItem> GetQueue(int limit, DateTimeOffset now, TranslationQueueOptions? options = null)
    {
        options ??= new TranslationQueueOptions();
        int bounded = Math.Clamp(limit, 1, 25);

        List<QueueRow>? rows = RunQueueQuery(bounded, options, now);
        if (rows is null)
        {
            return TranslationQueue.Build(All(), now, options, bounded);
        }

        if (rows.Count == 0)
        {
            return Array.Empty<QueueItem>();
        }

        using LocalizationDbContext db = _contextFactory();
        string[] keys = rows.Select(r => r.EntryKey).ToArray();
        List<LocalizationEntry> entries = WithIncludes(db.LocalizationEntries.AsNoTracking())
            .Where(e => e.IsCurrent && keys.Contains(e.EntryKey))
            .ToList();

        // Фільтр по ключах робиться в SQL: повну таблицю рішень не завантажуємо.
        Dictionary<string, TranslationDecisionEntity> decisions = db.TranslationDecisions
            .AsNoTracking()
            .Where(d => keys.Contains(d.EntryKey))
            .AsEnumerable()
            .GroupBy(d => d.EntryKey, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(d => d.Id).First(), StringComparer.Ordinal);

        Dictionary<string, List<TranslationProposal>> proposals = _proposals.GetActiveForEntries(keys)
            .GroupBy(p => p.EntryKey, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);

        HashSet<string> voting = OpenVotingKeys();
        IReadOnlyDictionary<string, IReadOnlyCollection<string>> rejected = _rejections?.GetRejected(keys)
            ?? new Dictionary<string, IReadOnlyCollection<string>>(StringComparer.Ordinal);
        IReadOnlyDictionary<string, DateTimeOffset> shown = _shows?.GetLastShown(keys)
            ?? new Dictionary<string, DateTimeOffset>(StringComparer.Ordinal);
        Dictionary<string, LocalizationEntry> byKey = entries.ToDictionary(e => e.EntryKey, StringComparer.Ordinal);

        var result = new List<QueueItem>(rows.Count);
        foreach (QueueRow row in rows)
        {
            if (!byKey.TryGetValue(row.EntryKey, out LocalizationEntry? entry))
            {
                continue;
            }

            EntryOverlay overlay = EntryOverlayBuilder.Build(
                entry,
                decisions.GetValueOrDefault(row.EntryKey),
                proposals.GetValueOrDefault(row.EntryKey) ?? new List<TranslationProposal>(),
                voting.Contains(row.EntryKey),
                rejected.GetValueOrDefault(row.EntryKey),
                shown.TryGetValue(row.EntryKey, out DateTimeOffset lastShown) ? lastShown : null);

            EntryInfo info = EntryInfoMapper.Map(entry, overlay);
            result.Add(new QueueItem(info, EntryStateResolver.Resolve(info), (QueuePriority)row.Priority));
        }

        return result;
    }

    /// <inheritdoc />
    /// <remarks>Postgres: підрахунок робиться одним запитом у SQL.</remarks>
    public ProgressSnapshot GetStatus(DateTimeOffset takenAt, string? commitHash = null)
    {
        StatusRow? row = RunStatusQuery();
        if (row is null)
        {
            return ProgressCalculator.Calculate(All(), takenAt, commitHash);
        }

        int total = (int)row.Total;
        int approved = (int)row.Approved;
        int withCandidates = (int)(row.Voting + row.Proposed + row.CandidatesAvailable);
        int needsReview = (int)row.Outdated;
        int untranslated = total - approved - withCandidates - needsReview;
        decimal percent = total == 0 ? 0m : Math.Round(approved * 100m / total, 1, MidpointRounding.AwayFromZero);

        return new ProgressSnapshot(takenAt, total, approved, untranslated, withCandidates, needsReview, percent, commitHash);
    }

    /// <summary>Пошук за токеном без повного перебору: індекс ключів будується ліниво і оновлюється не частіше ніж раз на 30 с.</summary>
    public EntryDetails? FindByToken(string token)
    {
        if (string.IsNullOrEmpty(token))
        {
            return null;
        }

        string? key = LookupToken(token);
        if (key is null)
        {
            lock (_tokenGate)
            {
                if (_time.GetUtcNow() - _tokenIndexBuiltAt >= TokenIndexMinAge)
                {
                    RebuildTokenIndex();
                }
            }

            key = LookupToken(token);
        }

        return key is null ? null : Find(key);
    }

    private string? LookupToken(string token)
    {
        lock (_tokenGate)
        {
            return _tokenIndex.GetValueOrDefault(token);
        }
    }

    // Викликати під _tokenGate.
    private void RebuildTokenIndex()
    {
        using LocalizationDbContext db = _contextFactory();
        var index = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (string key in db.LocalizationEntries.AsNoTracking().Where(e => e.IsCurrent).Select(e => e.EntryKey))
        {
            index[EntryToken.Of(key)] = key;
        }

        _tokenIndex = index;
        _tokenIndexBuiltAt = _time.GetUtcNow();
    }

    private HashSet<string> OpenVotingKeys() =>
        _polls is null
            ? new HashSet<string>(StringComparer.Ordinal)
            : _polls.OpenPolls().Where(p => p.SubjectKey is not null).Select(p => p.SubjectKey!).ToHashSet(StringComparer.Ordinal);

    private List<QueueRow>? RunQueueQuery(int limit, TranslationQueueOptions options, DateTimeOffset now)
    {
        using LocalizationDbContext db = _contextFactory();
        if (!db.Database.IsNpgsql())
        {
            return null;
        }

        using DbCommand command = CreateCommand(db, QueueSql);
        TimeSpan repeat = options.RepeatShowInterval;
        command.Parameters.Add(new NpgsqlParameter("demote", NpgsqlDbType.Boolean) { Value = options.DemoteManualReview });
        command.Parameters.Add(new NpgsqlParameter("prefer", NpgsqlDbType.Boolean) { Value = options.PreferVariants });
        command.Parameters.Add(new NpgsqlParameter("minVariants", NpgsqlDbType.Integer) { Value = Math.Max(0, options.MinVariants) });
        command.Parameters.Add(new NpgsqlParameter("limit", NpgsqlDbType.Integer) { Value = limit });
        command.Parameters.Add(new NpgsqlParameter("useCooldown", NpgsqlDbType.Boolean) { Value = repeat > TimeSpan.Zero });
        command.Parameters.Add(new NpgsqlParameter("coolBefore", NpgsqlDbType.TimestampTz)
        {
            Value = (repeat > TimeSpan.Zero ? now - repeat : now).ToUniversalTime(),
        });

        var rows = new List<QueueRow>();
        using DbDataReader reader = command.ExecuteReader();
        while (reader.Read())
        {
            rows.Add(new QueueRow
            {
                EntryKey = reader.GetString(0),
                Priority = reader.GetInt32(1),
            });
        }

        return rows;
    }

    private StatusRow? RunStatusQuery()
    {
        using LocalizationDbContext db = _contextFactory();
        if (!db.Database.IsNpgsql())
        {
            return null;
        }

        using DbCommand command = CreateCommand(db, StatusSql);
        using DbDataReader reader = command.ExecuteReader();
        if (!reader.Read())
        {
            return null;
        }

        return new StatusRow
        {
            Total = reader.GetInt64(0),
            Voting = reader.GetInt64(1),
            Approved = reader.GetInt64(2),
            Outdated = reader.GetInt64(3),
            Proposed = reader.GetInt64(4),
            CandidatesAvailable = reader.GetInt64(5),
        };
    }

    // Викликати після перевірки IsNpgsql: параметр @voting має тип text[].
    private DbCommand CreateCommand(LocalizationDbContext db, string sql)
    {
        db.Database.OpenConnection();
        DbCommand command = db.Database.GetDbConnection().CreateCommand();
        command.CommandText = sql;
        command.Parameters.Add(new NpgsqlParameter("voting", NpgsqlDbType.Array | NpgsqlDbType.Text)
        {
            Value = OpenVotingKeys().ToArray(),
        });
        return command;
    }

    private static IQueryable<LocalizationEntry> WithIncludes(IQueryable<LocalizationEntry> query) =>
        query
            .AsSplitQuery()
            .Include(e => e.Candidates).ThenInclude(c => c.Repository)
            .Include(e => e.Revisions)
            .Include(e => e.Tags).ThenInclude(t => t.Tag);

    private static EntryDetails ToDetails(LocalizationEntry entry, EntryOverlay overlay) => new(
        EntryInfoMapper.Map(entry, overlay),
        entry.SourceText,
        entry.SourceHash,
        entry.RelativeFilePath,
        entry.StartLine > 0 ? entry.StartLine : null,
        entry.EntryRawSource);

    private IReadOnlyCollection<string>? RejectedFor(string entryKey)
    {
        if (_rejections is null)
        {
            return null;
        }

        return _rejections.GetRejected(new[] { entryKey }).TryGetValue(entryKey, out IReadOnlyCollection<string>? ids)
            ? ids
            : null;
    }

    private sealed class QueueRow
    {
        public string EntryKey { get; set; } = string.Empty;
        public int Priority { get; set; }
    }

    private sealed class StatusRow
    {
        public long Total { get; set; }
        public long Voting { get; set; }
        public long Approved { get; set; }
        public long Outdated { get; set; }
        public long Proposed { get; set; }
        public long CandidatesAvailable { get; set; }
    }
}
