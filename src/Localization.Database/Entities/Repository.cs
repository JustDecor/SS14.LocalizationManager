namespace Localization.Database.Entities;

/// <summary>Налаштоване Git-джерело.</summary>
public class Repository
{
    public int Id { get; set; }

    /// <summary>Унікальна назва з конфігурації, напр. <c>panta-uk-ua</c>.</summary>
    public string Name { get; set; } = string.Empty;

    public string GitUrl { get; set; } = string.Empty;
    public string Branch { get; set; } = string.Empty;
    public string LocalePath { get; set; } = string.Empty;
    public RepositoryRole Role { get; set; }
    public bool IsEnabled { get; set; } = true;
    public string? Notes { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }

    public List<RepositoryScan> Scans { get; set; } = new();
    public List<ServerTranslationCandidate> Candidates { get; set; } = new();
}
