using Localization.DiscordBot.Configuration;
using Localization.Manager.Voting;

namespace Localization.DiscordBot.Services;

/// <summary>
/// Хто що може робити. Права визначаються лише числовими Discord ID (ролі/користувачі),
/// ніколи не іменем чи нікнеймом.
/// </summary>
public sealed class AccessPolicy
{
    private readonly BotOptions _options;

    public AccessPolicy(BotOptions options) => _options = options;

    public bool IsAdmin(ulong userId, IEnumerable<ulong> roleIds) =>
        _options.AdminUserIds.Contains(userId) || roleIds.Any(_options.AdminRoleIds.Contains);

    public bool CanCreatePolls(ulong userId, IEnumerable<ulong> roleIds) =>
        IsAdmin(userId, roleIds)
        || _options.PollCreatorRoleIds.Count == 0
        || roleIds.Any(_options.PollCreatorRoleIds.Contains);

    public bool IsCreator(ulong userId, Poll poll) =>
        string.Equals(poll.CreatedBy, userId.ToString(), StringComparison.Ordinal);

    /// <summary>Закрити достроково може адмін або автор голосування.</summary>
    public bool CanClose(ulong userId, IEnumerable<ulong> roleIds, Poll poll) =>
        IsCreator(userId, poll) || IsAdmin(userId, roleIds);

    /// <summary>Дивитись результати, які ще приховані, можуть адмін і автор.</summary>
    public bool CanSeeHiddenResults(ulong userId, IEnumerable<ulong> roleIds, Poll poll) =>
        CanClose(userId, roleIds, poll);

    /// <summary>Роль перекладача є опційною фічею: обмеження працює лише коли задано TRANSLATOR_ROLE_IDS.</summary>
    public bool TranslatorRoleEnabled => _options.TranslatorRoleIds.Count > 0;

    /// <summary>Роль, яку видають після міні-тесту (перша з TRANSLATOR_ROLE_IDS).</summary>
    public ulong? TranslatorRoleToGrant => _options.TranslatorRoleIds.OrderBy(id => id).Cast<ulong?>().FirstOrDefault();

    /// <summary>Перекладач — адмін або володар ролі перекладача.</summary>
    public bool IsTranslator(ulong userId, IEnumerable<ulong> roleIds) =>
        !TranslatorRoleEnabled || IsAdmin(userId, roleIds) || roleIds.Any(_options.TranslatorRoleIds.Contains);

    /// <summary>Створювати нові варіанти перекладу можуть лише перекладачі (коли фіча увімкнена).</summary>
    public bool CanProposeTranslations(ulong userId, IEnumerable<ulong> roleIds) =>
        !TranslatorRoleEnabled || IsTranslator(userId, roleIds);
}
