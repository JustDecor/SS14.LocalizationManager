using Localization.Core.Enums;

namespace Localization.Database.Entities;

/// <summary>Один запуск сканування джерела. Повний commit hash дозволяє відновити версію джерела.</summary>
public class RepositoryScan
{
    public int Id { get; set; }
    public int RepositoryId { get; set; }
    public Repository Repository { get; set; } = null!;

    public ScanStatus Status { get; set; }

    /// <summary>Повний 40-символьний commit hash; null, доки синхронізація не завершилась.</summary>
    public string? CommitHash { get; set; }

    public DateTimeOffset StartedAt { get; set; }
    public DateTimeOffset? FinishedAt { get; set; }
    public string? Error { get; set; }

    public int UnitsRead { get; set; }
    public int SyntaxErrors { get; set; }
    public int DuplicateKeys { get; set; }
    public int MalformedComments { get; set; }
    public int Ss14CompatEntries { get; set; }
}
