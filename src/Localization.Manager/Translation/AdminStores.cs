namespace Localization.Manager.Translation;

/// <summary>Час останнього показу запису. Черга не показує запис повторно, доки не спливе пауза.</summary>
public interface IEntryShowStore
{
    DateTimeOffset? GetLastShown(string entryKey);

    IReadOnlyDictionary<string, DateTimeOffset> GetLastShown(IReadOnlyCollection<string> entryKeys);

    /// <summary>Запам'ятовує час показу; давніший час не перекриває новіший.</summary>
    void MarkShown(string entryKey, DateTimeOffset shownAt);
}

/// <summary>Реалізація в пам'яті (запуск без БД і тести).</summary>
public sealed class InMemoryEntryShowStore : IEntryShowStore
{
    private readonly object _gate = new();
    private readonly Dictionary<string, DateTimeOffset> _shown = new(StringComparer.Ordinal);

    public DateTimeOffset? GetLastShown(string entryKey)
    {
        lock (_gate)
        {
            return _shown.TryGetValue(entryKey, out DateTimeOffset at) ? at : null;
        }
    }

    public IReadOnlyDictionary<string, DateTimeOffset> GetLastShown(IReadOnlyCollection<string> entryKeys)
    {
        lock (_gate)
        {
            var result = new Dictionary<string, DateTimeOffset>(StringComparer.Ordinal);
            foreach (string key in entryKeys)
            {
                if (_shown.TryGetValue(key, out DateTimeOffset at))
                {
                    result[key] = at;
                }
            }

            return result;
        }
    }

    public void MarkShown(string entryKey, DateTimeOffset shownAt)
    {
        lock (_gate)
        {
            if (!_shown.TryGetValue(entryKey, out DateTimeOffset old) || shownAt > old)
            {
                _shown[entryKey] = shownAt;
            }
        }
    }
}

/// <summary>Відхилений кандидат (ідентифікатор як у <see cref="CandidateInfo.Id"/>: <c>repo:…</c> або <c>user:…</c>).</summary>
public sealed record CandidateRejection(string EntryKey, string CandidateId, string RejectedBy, string? Reason, DateTimeOffset RejectedAt);

/// <summary>Хто відхилив кандидатів. Відхилений кандидат не бере участі у виборі, але історія лишається.</summary>
public interface ICandidateRejectionStore
{
    IReadOnlyDictionary<string, IReadOnlyCollection<string>> GetRejected(IReadOnlyCollection<string> entryKeys);

    void Reject(string entryKey, string candidateId, string rejectedBy, string? reason, DateTimeOffset at);

    /// <summary>Знімає відхилення з одного кандидата. true — запис існував і видалений.</summary>
    bool Restore(string entryKey, string candidateId);

    /// <summary>Знімає всі відхилення запису (повторне відкриття). Повертає кількість видалених.</summary>
    int RestoreAll(string entryKey);
}

/// <summary>Реалізація в пам'яті.</summary>
public sealed class InMemoryCandidateRejectionStore : ICandidateRejectionStore
{
    private readonly object _gate = new();
    private readonly Dictionary<string, Dictionary<string, CandidateRejection>> _byEntry = new(StringComparer.Ordinal);

    public IReadOnlyDictionary<string, IReadOnlyCollection<string>> GetRejected(IReadOnlyCollection<string> entryKeys)
    {
        lock (_gate)
        {
            var result = new Dictionary<string, IReadOnlyCollection<string>>(StringComparer.Ordinal);
            foreach (string key in entryKeys)
            {
                if (_byEntry.TryGetValue(key, out Dictionary<string, CandidateRejection>? items) && items.Count > 0)
                {
                    result[key] = items.Keys.ToArray();
                }
            }

            return result;
        }
    }

    public void Reject(string entryKey, string candidateId, string rejectedBy, string? reason, DateTimeOffset at)
    {
        lock (_gate)
        {
            if (!_byEntry.TryGetValue(entryKey, out Dictionary<string, CandidateRejection>? items))
            {
                items = new Dictionary<string, CandidateRejection>(StringComparer.Ordinal);
                _byEntry[entryKey] = items;
            }

            items[candidateId] = new CandidateRejection(entryKey, candidateId, rejectedBy, reason, at);
        }
    }

    public bool Restore(string entryKey, string candidateId)
    {
        lock (_gate)
        {
            return _byEntry.TryGetValue(entryKey, out Dictionary<string, CandidateRejection>? items)
                && items.Remove(candidateId);
        }
    }

    public int RestoreAll(string entryKey)
    {
        lock (_gate)
        {
            if (!_byEntry.TryGetValue(entryKey, out Dictionary<string, CandidateRejection>? items))
            {
                return 0;
            }

            int count = items.Count;
            _byEntry.Remove(entryKey);
            return count;
        }
    }
}

/// <summary>Ручні теги записів (напр. <c>ManualReview</c>), які ставить адміністратор.</summary>
public interface IEntryTagStore
{
    /// <summary>Ставить або знімає тег <c>ManualReview</c>. false — запису немає в поточному джерелі.</summary>
    bool SetManualReview(string entryKey, bool enabled, string changedBy, DateTimeOffset now);
}

/// <summary>Запис журналу дій адміністраторів (хто затвердив, відхилив чи змінив налаштування).</summary>
public sealed record AuditEntry(string ActorId, string Action, string? EntryKey, string? Details, DateTimeOffset At);

public interface IAuditLog
{
    void Record(AuditEntry entry);

    IReadOnlyList<AuditEntry> Recent(int limit);
}

/// <summary>Журнал у пам'яті (тести й запуск без БД).</summary>
public sealed class InMemoryAuditLog : IAuditLog
{
    private readonly object _gate = new();
    private readonly List<AuditEntry> _entries = new();

    public void Record(AuditEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        lock (_gate)
        {
            _entries.Add(entry);
        }
    }

    public IReadOnlyList<AuditEntry> Recent(int limit)
    {
        lock (_gate)
        {
            int take = Math.Clamp(limit, 1, 100);
            return _entries.Skip(Math.Max(0, _entries.Count - take)).ToArray();
        }
    }
}

/// <summary>Налаштування бота, які можна змінити без перезапуску (переживають рестарт із БД).</summary>
public interface IBotSettingsStore
{
    string? Get(string key);

    IReadOnlyDictionary<string, string> GetAll();

    void Set(string key, string value, string actor, DateTimeOffset at);
}

/// <summary>Реалізація в пам'яті.</summary>
public sealed class InMemoryBotSettingsStore : IBotSettingsStore
{
    private readonly object _gate = new();
    private readonly Dictionary<string, string> _values = new(StringComparer.Ordinal);

    public string? Get(string key)
    {
        lock (_gate)
        {
            return _values.GetValueOrDefault(key);
        }
    }

    public IReadOnlyDictionary<string, string> GetAll()
    {
        lock (_gate)
        {
            return new Dictionary<string, string>(_values, StringComparer.Ordinal);
        }
    }

    public void Set(string key, string value, string actor, DateTimeOffset at)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        ArgumentNullException.ThrowIfNull(value);
        lock (_gate)
        {
            _values[key] = value;
        }
    }
}
