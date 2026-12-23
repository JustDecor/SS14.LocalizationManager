namespace Localization.DiscordBot.Configuration;

public sealed class BotConfigurationException : Exception
{
    public IReadOnlyList<string> Errors { get; }

    public BotConfigurationException(IReadOnlyList<string> errors)
        : base("Некоректна конфігурація: " + string.Join(" ", errors))
    {
        Errors = errors;
    }
}

/// <summary>
/// Налаштування бота зі змінних середовища. Це клас, а не record, щоб токен
/// випадково не потрапив у ToString()/логи.
/// </summary>
public sealed class BotOptions
{
    public required string Token { get; init; }

    /// <summary>
    /// Ролі перекладачів (<c>TRANSLATOR_ROLE_IDS</c>). Порожньо = опційна фіча вимкнена:
    /// пропонувати переклади й голосувати з повною вагою можуть усі.
    /// </summary>
    public IReadOnlySet<ulong> TranslatorRoleIds { get; init; } = new HashSet<ulong>();

    /// <summary>Файл журналу балів активності (<c>POINTS_FILE</c>). Порожньо = бали лише в пам'яті.</summary>
    public string? PointsFile { get; init; }

    /// <summary>Пресет порогів для розміру спільноти (<c>COMMUNITY_PRESET</c>): <c>small</c>, <c>large</c> або null.</summary>
    public string? CommunityPreset { get; init; }

    /// <summary>Якщо задано — команди реєструються лише для цього сервера (миттєво). Інакше глобально.</summary>
    public ulong? GuildId { get; init; }

    /// <summary>Якщо задано — голосування публікуються в цьому каналі, інакше там, де викликали команду.</summary>
    public ulong? PollChannelId { get; init; }

    public IReadOnlySet<ulong> AdminRoleIds { get; init; } = new HashSet<ulong>();
    public IReadOnlySet<ulong> AdminUserIds { get; init; } = new HashSet<ulong>();

    /// <summary>Ролі, яким дозволено створювати голосування. Порожньо = усім.</summary>
    public IReadOnlySet<ulong> PollCreatorRoleIds { get; init; } = new HashSet<ulong>();

    /// <summary>Шлях до JSON із власними шаблонами (необов'язково).</summary>
    public string? TemplatesPath { get; init; }

    /// <summary>0 = без обмеження.</summary>
    public int MaxActivePolls { get; init; }

    public TimeSpan CloseCheckInterval { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>Якщо повідомлення відкритого голосування видалили — надіслати його заново (<c>POLL_RECREATE_DELETED</c>).</summary>
    public bool RecreateDeletedPolls { get; init; } = true;

    /// <summary>Пауза повторного показу запису в черзі (<c>QUEUE_REPEAT_DAYS</c>, дні).</summary>
    public TimeSpan QueueRepeatInterval { get; init; } = TimeSpan.FromDays(7);

    /// <summary>Записи з більшою кількістю готових варіантів ідуть першими (<c>QUEUE_PREFER_VARIANTS</c>).</summary>
    public bool QueuePreferVariants { get; init; } = true;

    /// <summary>Записи з тегом ManualReview — у кінці пріоритету (<c>QUEUE_DEMOTE_MANUAL_REVIEW</c>).</summary>
    public bool QueueDemoteManualReview { get; init; } = true;

    /// <summary>Скільки варіантів має бути в записі, щоб він потрапив у чергу (<c>QUEUE_MIN_VARIANTS</c>, 0 = без обмеження).</summary>
    public int QueueMinVariants { get; init; }

    /// <summary>Скільки записів показує /localization queue без аргументу (<c>QUEUE_DEFAULT_LIMIT</c>).</summary>
    public int QueueDefaultLimit { get; init; } = 10;

    /// <summary>Період автоматичної публікації наступного запису з черги (<c>AUTO_PUBLISH_MINUTES</c>, 0 = вимкнено).</summary>
    public TimeSpan AutoPublishInterval { get; init; } = TimeSpan.Zero;

    /// <summary>Період щотижневого звіту (<c>WEEKLY_REPORT_DAYS</c>, дні; 0 = вимкнено).</summary>
    public TimeSpan WeeklyReportInterval { get; init; } = TimeSpan.Zero;

    /// <summary>Канал щотижневого звіту (<c>WEEKLY_REPORT_CHANNEL_ID</c>). Порожньо = <see cref="PollChannelId"/>.</summary>
    public ulong? WeeklyReportChannelId { get; init; }

    /// <summary>Канал, у який надсилається щотижневий звіт.</summary>
    public ulong? WeeklyReportTargetChannelId => WeeklyReportChannelId ?? PollChannelId;

    /// <summary>Налаштування черги для <c>EntryCommandService.GetQueue</c>.</summary>
    public Manager.Translation.TranslationQueueOptions Queue => new()
    {
        RepeatShowInterval = QueueRepeatInterval,
        PreferVariants = QueuePreferVariants,
        DemoteManualReview = QueueDemoteManualReview,
        MinVariants = QueueMinVariants,
    };

    /// <summary>
    /// Застосовує до політики ваги голосів, якщо роль перекладача налаштована.
    /// Повну вагу 1.0 мають перекладачі та адміни, решта — <see cref="VotePolicy.DefaultVoterWeight"/> (0.5).
    /// Формула фіксується в політиці під час створення голосування.
    /// </summary>
    public Manager.Voting.VotePolicy WithVoterWeights(Manager.Voting.VotePolicy policy)
    {
        if (TranslatorRoleIds.Count == 0)
            return policy;

        string[] full = TranslatorRoleIds.Concat(AdminRoleIds).Concat(AdminUserIds)
            .Select(id => id.ToString(System.Globalization.CultureInfo.InvariantCulture))
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        return policy with { FullWeightRoleIds = full, DefaultVoterWeight = 0.5m };
    }

    /// <summary>Застосовує пресет порогів (<see cref="CommunityPreset"/>) до політики голосування.</summary>
    public Manager.Voting.VotePolicy ApplyCommunityPreset(Manager.Voting.VotePolicy policy) =>
        Manager.Voting.CommunityPresets.Apply(CommunityPreset, policy);

    /// <summary>
    /// Шлях до ресурсів гри (<c>GAME_RESOURCES_PATH</c>): каталог <c>Resources</c> (у ньому <c>Prototypes</c> і
    /// <c>Textures</c>) або корінь гри. Якщо задано — до карток голосувань додається іконка прототипу.
    /// </summary>
    public string? GameResourcesPath { get; init; }

    /// <summary>
    /// Рядок підключення PostgreSQL (<c>LOCALIZATION_DB_CONNECTION</c>). Якщо задано — голосування зберігаються в БД
    /// і переживають перезапуск. Якщо ні — лише в пам'яті (бот попереджає про це при старті).
    /// Не потрапляє в <c>ToString()</c>/логи.
    /// </summary>
    public string? DatabaseConnection { get; init; }

    public static BotOptions FromEnvironment() => Parse(Environment.GetEnvironmentVariable);

    public static BotOptions Parse(Func<string, string?> get)
    {
        var errors = new List<string>();

        string? Raw(string name)
        {
            var value = get(name);
            return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        }

        var token = Raw("DISCORD_BOT_TOKEN");
        if (token is null || token.StartsWith("PUT_", StringComparison.Ordinal))
            errors.Add("DISCORD_BOT_TOKEN не задано.");

        ulong? OptionalId(string name)
        {
            var raw = Raw(name);
            if (raw is null)
                return null;
            if (ulong.TryParse(raw, out var id) && id != 0)
                return id;
            errors.Add($"{name}: '{raw}' не є коректним ID.");
            return null;
        }

        IReadOnlySet<ulong> IdList(string name)
        {
            var set = new HashSet<ulong>();
            var raw = Raw(name);
            if (raw is null)
                return set;

            foreach (var part in raw.Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries))
            {
                if (ulong.TryParse(part, out var id) && id != 0)
                    set.Add(id);
                else
                    errors.Add($"{name}: '{part}' не є коректним ID.");
            }
            return set;
        }

        var guildId = OptionalId("DISCORD_GUILD_ID");
        var channelId = OptionalId("DISCORD_POLL_CHANNEL_ID");
        var adminRoles = IdList("DISCORD_ADMIN_ROLE_IDS");
        var adminUsers = IdList("DISCORD_ADMIN_USER_IDS");
        var creatorRoles = IdList("POLL_CREATOR_ROLE_IDS");
        var translatorRoles = IdList("TRANSLATOR_ROLE_IDS");

        var maxActive = 0;
        var maxRaw = Raw("MAX_ACTIVE_POLLS");
        if (maxRaw is not null && (!int.TryParse(maxRaw, out maxActive) || maxActive < 0))
            errors.Add($"MAX_ACTIVE_POLLS: '{maxRaw}' має бути цілим числом ≥ 0.");

        var interval = TimeSpan.FromSeconds(30);
        var intervalRaw = Raw("POLL_CHECK_INTERVAL_SECONDS");
        if (intervalRaw is not null)
        {
            if (int.TryParse(intervalRaw, out var seconds) && seconds is >= 1 and <= 3600)
                interval = TimeSpan.FromSeconds(seconds);
            else
                errors.Add($"POLL_CHECK_INTERVAL_SECONDS: '{intervalRaw}' має бути від 1 до 3600.");
        }

        int Number(string name, int fallback, int min, int max)
        {
            var raw = Raw(name);
            if (raw is null)
                return fallback;
            if (int.TryParse(raw, out var value) && value >= min && value <= max)
                return value;
            errors.Add($"{name}: '{raw}' має бути цілим числом від {min} до {max}.");
            return fallback;
        }

        bool Flag(string name, bool fallback)
        {
            var raw = Raw(name);
            if (raw is null)
                return fallback;
            if (bool.TryParse(raw, out var value))
                return value;
            if (raw == "1")
                return true;
            if (raw == "0")
                return false;
            errors.Add($"{name}: '{raw}' має бути true або false.");
            return fallback;
        }

        var recreateDeletedPolls = Flag("POLL_RECREATE_DELETED", true);
        var queueRepeatDays = Number("QUEUE_REPEAT_DAYS", 7, 1, 365);
        var queuePreferVariants = Flag("QUEUE_PREFER_VARIANTS", true);
        var queueDemoteManualReview = Flag("QUEUE_DEMOTE_MANUAL_REVIEW", true);
        var queueMinVariants = Number("QUEUE_MIN_VARIANTS", 0, 0, 20);
        var queueDefaultLimit = Number("QUEUE_DEFAULT_LIMIT", 10, 1, 25);
        var autoPublishMinutes = Number("AUTO_PUBLISH_MINUTES", 0, 0, 1440);
        var weeklyReportDays = Number("WEEKLY_REPORT_DAYS", 0, 0, 365);
        var weeklyReportChannel = OptionalId("WEEKLY_REPORT_CHANNEL_ID");

        string? communityPreset = Raw("COMMUNITY_PRESET")?.ToLowerInvariant();
        if (communityPreset is not (null or "small" or "large"))
        {
            errors.Add($"COMMUNITY_PRESET: '{communityPreset}' має бути small або large.");
            communityPreset = null;
        }

        if (autoPublishMinutes > 0 && channelId is null)
            errors.Add("AUTO_PUBLISH_MINUTES: потрібен DISCORD_POLL_CHANNEL_ID — інакше невідомо, куди публікувати.");

        if (weeklyReportDays > 0 && (weeklyReportChannel ?? channelId) is null)
            errors.Add("WEEKLY_REPORT_DAYS: потрібен WEEKLY_REPORT_CHANNEL_ID або DISCORD_POLL_CHANNEL_ID — інакше невідомо, куди надсилати звіт.");

        if (adminRoles.Count == 0 && adminUsers.Count == 0)
            errors.Add("Потрібно задати хоча б одну адмін-роль (DISCORD_ADMIN_ROLE_IDS) або користувача (DISCORD_ADMIN_USER_IDS).");

        if (errors.Count > 0)
            throw new BotConfigurationException(errors);

        return new BotOptions
        {
            Token = token!,
            GuildId = guildId,
            PollChannelId = channelId,
            AdminRoleIds = adminRoles,
            AdminUserIds = adminUsers,
            PollCreatorRoleIds = creatorRoles,
            TranslatorRoleIds = translatorRoles,
            PointsFile = Raw("POINTS_FILE"),
            CommunityPreset = communityPreset,
            TemplatesPath = Raw("POLL_TEMPLATES_PATH"),
            MaxActivePolls = maxActive,
            CloseCheckInterval = interval,
            RecreateDeletedPolls = recreateDeletedPolls,
            QueueRepeatInterval = TimeSpan.FromDays(queueRepeatDays),
            QueuePreferVariants = queuePreferVariants,
            QueueDemoteManualReview = queueDemoteManualReview,
            QueueMinVariants = queueMinVariants,
            QueueDefaultLimit = queueDefaultLimit,
            AutoPublishInterval = TimeSpan.FromMinutes(autoPublishMinutes),
            WeeklyReportInterval = TimeSpan.FromDays(weeklyReportDays),
            WeeklyReportChannelId = weeklyReportChannel,
            GameResourcesPath = Raw("GAME_RESOURCES_PATH"),
            DatabaseConnection = Raw("LOCALIZATION_DB_CONNECTION"),
        };
    }
}
