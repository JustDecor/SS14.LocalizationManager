namespace Localization.Manager.Reporting;

/// <summary>Збережений знімок. <see cref="ReportSentAt"/> == null — звіт ще не надіслано.</summary>
public sealed record StoredSnapshot(long Id, ProgressSnapshot Snapshot, DateTimeOffset? ReportSentAt);

public interface ISnapshotStore
{
    /// <summary>Зберігає знімок (історія не перезаписується) і повертає його Id.</summary>
    long Add(ProgressSnapshot snapshot);

    /// <summary>Усі знімки від найстаршого до найновішого.</summary>
    IReadOnlyList<StoredSnapshot> GetAll();

    void MarkReportSent(long id, DateTimeOffset sentAt);
}

public sealed class InMemorySnapshotStore : ISnapshotStore
{
    private readonly object _gate = new();
    private readonly List<StoredSnapshot> _items = new();

    public long Add(ProgressSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        lock (_gate)
        {
            long id = _items.Count + 1;
            _items.Add(new StoredSnapshot(id, snapshot, null));
            return id;
        }
    }

    public IReadOnlyList<StoredSnapshot> GetAll()
    {
        lock (_gate)
        {
            return _items.ToArray();
        }
    }

    public void MarkReportSent(long id, DateTimeOffset sentAt)
    {
        lock (_gate)
        {
            int index = _items.FindIndex(i => i.Id == id);
            if (index < 0)
            {
                throw new InvalidOperationException($"Знімок {id} не знайдено.");
            }

            _items[index] = _items[index] with { ReportSentAt = sentAt };
        }
    }
}

/// <summary>Вибір знімка для порівняння «за тиждень» і пошук неналагоджених звітів.</summary>
public static class SnapshotHistory
{
    /// <summary>Допуск: знімки робляться щотижня з невеликим дрейфом, тож «тиждень тому» = не пізніше ніж 6 діб до поточного.</summary>
    public static readonly TimeSpan MinAge = TimeSpan.FromDays(6);

    /// <summary>Найновіший знімок, що не новіший за <c>takenAt − 6 діб</c>; null, якщо такого немає.</summary>
    public static ProgressSnapshot? PickPrevious(IEnumerable<StoredSnapshot> all, DateTimeOffset takenAt)
    {
        ArgumentNullException.ThrowIfNull(all);
        return all
            .Where(s => s.Snapshot.TakenAt <= takenAt - MinAge)
            .OrderBy(s => s.Snapshot.TakenAt)
            .ThenBy(s => s.Id)
            .LastOrDefault()?.Snapshot;
    }

    /// <summary>Знімки, звіт за якими ще не надіслано (для повторної спроби після збою Discord).</summary>
    public static IReadOnlyList<StoredSnapshot> Unsent(IEnumerable<StoredSnapshot> all) =>
        all.Where(s => s.ReportSentAt is null).OrderBy(s => s.Snapshot.TakenAt).ThenBy(s => s.Id).ToList();
}
