using Discord;
using Localization.Manager.Translation;

namespace Localization.DiscordBot.Formatting;

/// <summary>Кнопки картки запису. Для голосувань ті самі кнопки додає <see cref="PollComponents"/>.</summary>
public static class EntryComponents
{
    public const string ProposeLabel = "Запропонувати переклад";
    public const string ContextLabel = "Контекст";

    public static MessageComponent Card(string entryKey)
    {
        var token = EntryToken.Of(entryKey);
        return new ComponentBuilder()
            .WithButton(ProposeLabel, CustomIds.Propose(token), ButtonStyle.Success)
            .WithButton(ContextLabel, CustomIds.Context(token), ButtonStyle.Secondary)
            .Build();
    }
}
