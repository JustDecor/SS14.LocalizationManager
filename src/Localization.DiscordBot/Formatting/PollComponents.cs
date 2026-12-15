using Discord;
using Localization.Manager.Voting;
// Явний аліас: Discord.Poll (Discord.Net) конфліктує з Localization.Manager.Voting.Poll (CS0104).
using Poll = Localization.Manager.Voting.Poll;

namespace Localization.DiscordBot.Formatting;

/// <summary>
/// Кнопки/меню голосування. Правило: SingleChoice із ≤5 варіантів — кнопки (один клік = голос);
/// інакше — select menu (підтримує і вибір кількох). Другий рядок: «Мій голос» і, якщо дозволено, «Результати».
/// </summary>
public static class PollComponents
{
    public const int MaxButtonOptions = 5;

    public static MessageComponent Build(Poll poll)
    {
        var policy = poll.Policy;
        var builder = new ComponentBuilder();

        if (policy.Mode == SelectionMode.SingleChoice && poll.Options.Count <= MaxButtonOptions)
        {
            foreach (var option in poll.Options)
                builder.WithButton(option.Label, CustomIds.Vote(poll.ShortId, option.Id), ButtonStyle.Primary, row: 0);
        }
        else
        {
            var max = Math.Min(policy.EffectiveMaxChoices, poll.Options.Count);
            var menu = new SelectMenuBuilder()
                .WithCustomId(CustomIds.Select(poll.ShortId))
                .WithPlaceholder(max == 1 ? "Оберіть варіант" : $"Оберіть до {max} варіантів")
                .WithMinValues(1)
                .WithMaxValues(max);

            foreach (var option in poll.Options)
                menu.AddOption(option.Label, option.Id);

            builder.WithSelectMenu(menu, row: 0);
        }

        builder.WithButton("Мій голос", CustomIds.Mine(poll.ShortId), ButtonStyle.Secondary, row: 1);
        if (policy.ShowLiveResults)
            builder.WithButton("Результати", CustomIds.Results(poll.ShortId), ButtonStyle.Secondary, row: 1);

        // Голосування за записом перекладу: кнопки «Запропонувати переклад» і «Контекст» (токен запису береться з metadata).
        if (poll.Metadata.TryGetValue(Localization.Manager.Translation.TranslationWorkflow.MetaEntryKey, out var entryKey))
        {
            var token = Localization.Manager.Translation.EntryToken.Of(entryKey);
            builder.WithButton(EntryComponents.ProposeLabel, CustomIds.Propose(token), ButtonStyle.Success, row: 2);
            builder.WithButton(EntryComponents.ContextLabel, CustomIds.Context(token), ButtonStyle.Secondary, row: 2);
        }

        return builder.Build();
    }

    /// <summary>Порожній набір компонентів — прибирає кнопки з повідомлення після закриття.</summary>
    public static MessageComponent Empty() => new ComponentBuilder().Build();
}
