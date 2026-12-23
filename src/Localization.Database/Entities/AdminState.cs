namespace Localization.Database.Entities;

/// <summary>Час останнього показу запису спільноті. Один рядок на запис.</summary>
public class EntryShowEntity
{
    public string EntryKey { get; set; } = string.Empty;

    public DateTimeOffset LastShownAt { get; set; }
}

/// <summary>Відхилений кандидат запису. Ключ — <see cref="EntryKey"/> + <see cref="CandidateId"/> (як у Manager: <c>repo:…</c> / <c>user:…</c>).</summary>
public class CandidateRejectionEntity
{
    public long Id { get; set; }

    public string EntryKey { get; set; } = string.Empty;
    public string CandidateId { get; set; } = string.Empty;
    public string RejectedBy { get; set; } = string.Empty;
    public string? Reason { get; set; }
    public DateTimeOffset RejectedAt { get; set; }
}

/// <summary>Налаштування бота, які можна змінити без перезапуску (ключ — значення).</summary>
public class BotSettingEntity
{
    public string Key { get; set; } = string.Empty;
    public string Value { get; set; } = string.Empty;
    public string? UpdatedBy { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>Журнал дій адміністраторів: хто затвердив, відхилив, змінив налаштування.</summary>
public class AuditLogEntity
{
    public long Id { get; set; }

    public DateTimeOffset OccurredAt { get; set; }
    public string ActorId { get; set; } = string.Empty;
    public string Action { get; set; } = string.Empty;
    public string? EntryKey { get; set; }
    public string? Details { get; set; }
}
