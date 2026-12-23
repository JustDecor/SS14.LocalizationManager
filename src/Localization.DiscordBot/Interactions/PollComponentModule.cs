using Discord;
using Discord.Interactions;
using Localization.DiscordBot.Formatting;
using Localization.DiscordBot.Services;
using Localization.Manager.Points;
using Localization.Manager.Voting;

namespace Localization.DiscordBot.Interactions;

/// <summary>
/// Кнопки й select menu під повідомленням голосування. Свідомо БЕЗ [Group]: у згрупованих модулях
/// до custom_id додається префікс групи, і ідентифікатори з <see cref="CustomIds"/> перестали б збігатися.
/// </summary>
public class PollComponentModule : InteractionModuleBase<SocketInteractionContext>
{
    private const string NotFoundText =
        "❌ Голосування не знайдено. Якщо бота перезапускали — голосування поки зберігаються лише в пам'яті.";

    private readonly VoteEngine _engine;
    private readonly PollRegistry _registry;
    private readonly PollMessagePublisher _publisher;
    private readonly AccessPolicy _access;
    private readonly PointsLedger _points;

    public PollComponentModule(
        VoteEngine engine,
        PollRegistry registry,
        PollMessagePublisher publisher,
        AccessPolicy access,
        PointsLedger points)
    {
        _engine = engine;
        _registry = registry;
        _publisher = publisher;
        _access = access;
        _points = points;
    }

    private IReadOnlyCollection<ulong> CallerRoles =>
        (Context.User as IGuildUser)?.RoleIds ?? Array.Empty<ulong>();

    [ComponentInteraction(CustomIds.VotePattern)]
    public Task Vote(string shortId, string optionId) => CastAsync(shortId, new[] { optionId });

    [ComponentInteraction(CustomIds.SelectPattern)]
    public Task Select(string shortId, string[] selected) => CastAsync(shortId, selected);

    [ComponentInteraction(CustomIds.MinePattern)]
    public async Task Mine(string shortId)
    {
        var poll = _registry.FindByShortId(shortId);
        if (poll is null)
        {
            await RespondAsync(NotFoundText, ephemeral: true);
            return;
        }

        var selection = _engine.GetSelection(poll, Context.User.Id.ToString());
        await RespondAsync(
            selection.Count == 0
                ? "ℹ️ Ви ще не голосували."
                : $"ℹ️ Ваш вибір: {PollTextFormatter.Labels(poll, selection)}",
            ephemeral: true);
    }

    [ComponentInteraction(CustomIds.ResultsPattern)]
    public async Task Results(string shortId)
    {
        var poll = _registry.FindByShortId(shortId);
        if (poll is null)
        {
            await RespondAsync(NotFoundText, ephemeral: true);
            return;
        }

        var closed = poll.Status == PollStatus.Closed;
        if (!closed && !poll.Policy.ShowLiveResults &&
            !_access.CanSeeHiddenResults(Context.User.Id, CallerRoles, poll))
        {
            await RespondAsync("🔒 Результати приховані до завершення голосування.", ephemeral: true);
            return;
        }

        var result = closed ? poll.Result! : _engine.Evaluate(poll);
        var text = string.Join("\n", PollTextFormatter.ResultLines(poll, result, markWinners: closed))
                   + $"\nГолосуючих: {result.VoterCount}";

        await RespondAsync(PollTextFormatter.Truncate(text, 1900), ephemeral: true,
            allowedMentions: AllowedMentions.None);
    }

    private async Task CastAsync(string shortId, IEnumerable<string> optionIds)
    {
        var poll = _registry.FindByShortId(shortId);
        if (poll is null)
        {
            await RespondAsync(NotFoundText, ephemeral: true);
            return;
        }

        // Групи голосуючого: ID ролей і власний ID (адміни за user ID теж мають повну вагу).
        string[] groups = CallerRoles.Select(r => r.ToString())
            .Append(Context.User.Id.ToString())
            .ToArray();
        var voter = new Voter(Context.User.Id.ToString(), groups);

        CastResult result;
        try
        {
            result = _engine.Cast(poll, voter, optionIds);
        }
        catch (Exception ex)
        {
            // Збереження голосу не вдалося (напр. база недоступна): голос НЕ прийнято.
            Console.Error.WriteLine($"[vote] не вдалося зберегти голос {poll.ShortId}: {ex.Message}");
            await RespondAsync("❌ Не вдалося зберегти ваш голос. Він не врахований, спробуйте ще раз трохи пізніше.", ephemeral: true);
            return;
        }

        // Спочатку відповідаємо користувачеві (є 3 секунди), потім оновлюємо публічне повідомлення.
        await RespondAsync(PollTextFormatter.CastText(poll, result), ephemeral: true);

        if (result.Status is CastStatus.Accepted or CastStatus.Changed)
        {
            _points.AwardVote(Context.User.Id.ToString());
            try
            {
                await _publisher.RefreshAsync(poll);
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"[vote] не вдалося оновити повідомлення {poll.ShortId}: {ex.Message}");
            }
        }
    }
}
