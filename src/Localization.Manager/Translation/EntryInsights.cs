using Localization.Manager.Reporting;

namespace Localization.Manager.Translation;

/// <summary>
/// Швидкий шлях для черги й прогресу: сховище може порахувати їх без завантаження всього каталогу.
/// Реалізація необов'язкова: без неї <see cref="EntryCommandService"/> бере дані з <see cref="IEntryCatalog.All"/>.
/// </summary>
public interface IEntryInsights
{
    IReadOnlyList<QueueItem> GetQueue(int limit, DateTimeOffset now, TranslationQueueOptions? options = null);

    ProgressSnapshot GetStatus(DateTimeOffset takenAt, string? commitHash = null);
}
