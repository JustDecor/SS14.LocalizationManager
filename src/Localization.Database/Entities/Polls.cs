namespace Localization.Database.Entities;

/// <summary>Голосування (журнал для відновлення після перезапуску бота). Складні значення зберігаються як JSON-текст.</summary>
public class PollEntity
{
    /// <summary>Генерується в застосунку (Guid голосування), не базою.</summary>
    public Guid Id { get; set; }

    public string Title { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string? SubjectKey { get; set; }
    public string? TemplateName { get; set; }
    public string CreatedBy { get; set; } = string.Empty;

    /// <summary>JSON-масив <c>PollOption</c>.</summary>
    public string OptionsJson { get; set; } = "[]";

    /// <summary>JSON <c>VotePolicy</c>, зафіксований на момент створення.</summary>
    public string PolicyJson { get; set; } = "{}";

    public DateTimeOffset OpensAt { get; set; }
    public DateTimeOffset ClosesAt { get; set; }

    /// <summary>"Open" або "Closed" (рядок, щоб база не залежала від enum домену).</summary>
    public string Status { get; set; } = "Open";

    public DateTimeOffset? ClosedAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>Append-only історія голосів; актуальний — останній запис користувача.</summary>
public class PollBallotEntity
{
    public long Id { get; set; }
    public Guid PollId { get; set; }
    public PollEntity Poll { get; set; } = null!;

    /// <summary>Порядковий номер у межах голосування (унікальний разом із PollId).</summary>
    public int Sequence { get; set; }

    public string VoterId { get; set; } = string.Empty;

    /// <summary>JSON-масив ID варіантів.</summary>
    public string OptionIdsJson { get; set; } = "[]";

    public DateTimeOffset CastAt { get; set; }
}

/// <summary>Підсумки по черзі (автоматичний, потім адмін-рішення). Не видаляються.</summary>
public class PollResultEntity
{
    public long Id { get; set; }
    public Guid PollId { get; set; }
    public PollEntity Poll { get; set; } = null!;
    public int Sequence { get; set; }

    /// <summary>JSON <c>VoteResult</c>.</summary>
    public string ResultJson { get; set; } = "{}";

    public DateTimeOffset RecordedAt { get; set; }
}

/// <summary>Дані інтеграцій (Discord channelId/messageId, позначка «оголошено»…).</summary>
public class PollMetadataEntity
{
    public Guid PollId { get; set; }
    public PollEntity Poll { get; set; } = null!;
    public string Key { get; set; } = string.Empty;
    public string Value { get; set; } = string.Empty;
}
