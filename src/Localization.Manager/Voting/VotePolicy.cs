using System.Text.Json.Serialization;

namespace Localization.Manager.Voting;

/// <summary>Скільки варіантів може обрати один голосуючий.</summary>
public enum SelectionMode
{
    /// <summary>Один варіант (класичне голосування).</summary>
    SingleChoice,

    /// <summary>До <see cref="VotePolicy.MaxChoicesPerVoter"/> варіантів (approval voting).</summary>
    MultiChoice,
}

/// <summary>Як із результатів обирається переможець.</summary>
public enum ResolutionMode
{
    /// <summary>Один переможець. Нічия за перше місце → потрібен перегляд.</summary>
    SingleWinner,

    /// <summary>Переможцями стають усі варіанти, що пройшли поріг підтримки.</summary>
    AllAboveThreshold,
}

/// <summary>
/// Повний набір правил одного голосування. Незмінний (record): при створенні голосування
/// копія політики фіксується в <see cref="Poll"/>, тому зміна шаблону чи глобальних
/// налаштувань не впливає на вже відкриті голосування.
/// </summary>
public sealed record VotePolicy
{
    public SelectionMode Mode { get; init; } = SelectionMode.SingleChoice;

    /// <summary>Використовується лише для <see cref="SelectionMode.MultiChoice"/>.</summary>
    public int MaxChoicesPerVoter { get; init; } = 1;

    public ResolutionMode Resolution { get; init; } = ResolutionMode.SingleWinner;

    /// <summary>Кворум: мінімум унікальних голосуючих.</summary>
    public int MinVoters { get; init; } = 2;

    /// <summary>
    /// Мінімальна частка голосуючих (у відсотках), що підтримали варіант:
    /// <c>голоси_варіанта / унікальні_голосуючі * 100 &gt;= ApprovalPercent</c>.
    /// Для SingleChoice збігається з формулою.
    /// </summary>
    public decimal ApprovalPercent { get; init; } = 60m;

    /// <summary>Тривалість у годинах (дробові значення дозволені, напр. 0.5).</summary>
    public double DurationHours { get; init; } = 48;

    public bool AllowChangeVote { get; init; } = true;

    /// <summary>Чи може автор голосування голосувати сам.</summary>
    public bool AuthorCanVote { get; init; } = true;

    /// <summary>Чи показувати проміжні підсумки до завершення.</summary>
    public bool ShowLiveResults { get; init; }

    /// <summary>
    /// Групи (для Discord — ID ролей), яким дозволено голосувати. Порожньо = усім.
    /// </summary>
    public IReadOnlyList<string> EligibleGroups { get; init; } = Array.Empty<string>();

    /// <summary>
    /// Групи (ID ролей або користувачів), чий голос має повну вагу 1.0. Порожньо = вага всіх голосів 1.0.
    /// Фіксується в політиці під час створення голосування.
    /// </summary>
    public IReadOnlyList<string> FullWeightRoleIds { get; init; } = Array.Empty<string>();

    /// <summary>Вага голосу того, хто не входить до <see cref="FullWeightRoleIds"/> (0.5 = половина).</summary>
    public decimal DefaultVoterWeight { get; init; } = 0.5m;

    [JsonIgnore]
    public TimeSpan Duration => TimeSpan.FromHours(DurationHours);

    [JsonIgnore]
    public int EffectiveMaxChoices => Mode == SelectionMode.SingleChoice ? 1 : MaxChoicesPerVoter;

    /// <summary>Повертає список помилок; порожній список — політика коректна.</summary>
    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();

        if (MinVoters < 1)
            errors.Add("MinVoters має бути не менше 1.");

        if (ApprovalPercent <= 0m || ApprovalPercent > 100m)
            errors.Add("ApprovalPercent має бути в межах (0; 100].");

        if (!double.IsFinite(DurationHours) || DurationHours <= 0 || DurationHours > 24 * 365)
            errors.Add("DurationHours має бути більшим за 0 і не більшим за 8760 (рік).");

        if (MaxChoicesPerVoter < 1)
            errors.Add("MaxChoicesPerVoter має бути не менше 1.");

        if (EligibleGroups is null)
            errors.Add("EligibleGroups не може бути null.");

        if (FullWeightRoleIds is null)
            errors.Add("FullWeightRoleIds не може бути null.");

        if (DefaultVoterWeight <= 0m || DefaultVoterWeight > 1m)
            errors.Add("DefaultVoterWeight має бути в межах (0; 1].");

        return errors;
    }

    /// <summary>Вага голосу зафіксованою формулою політики. Без налаштованих ролей — завжди 1.0.</summary>
    public decimal WeightFor(IReadOnlyCollection<string>? groups)
    {
        if (FullWeightRoleIds is null || FullWeightRoleIds.Count == 0)
            return 1m;
        if (groups is not null && groups.Any(g => FullWeightRoleIds.Contains(g, StringComparer.Ordinal)))
            return 1m;
        return DefaultVoterWeight;
    }
}

/// <summary>Часткові зміни політики шаблону на момент створення конкретного голосування.</summary>
public sealed record PolicyOverrides(
    int? MinVoters = null,
    decimal? ApprovalPercent = null,
    double? DurationHours = null,
    bool? AllowChangeVote = null,
    bool? ShowLiveResults = null)
{
    public bool HasAny =>
        MinVoters is not null || ApprovalPercent is not null || DurationHours is not null ||
        AllowChangeVote is not null || ShowLiveResults is not null;

    public VotePolicy ApplyTo(VotePolicy basePolicy) => basePolicy with
    {
        MinVoters = MinVoters ?? basePolicy.MinVoters,
        ApprovalPercent = ApprovalPercent ?? basePolicy.ApprovalPercent,
        DurationHours = DurationHours ?? basePolicy.DurationHours,
        AllowChangeVote = AllowChangeVote ?? basePolicy.AllowChangeVote,
        ShowLiveResults = ShowLiveResults ?? basePolicy.ShowLiveResults,
    };
}
