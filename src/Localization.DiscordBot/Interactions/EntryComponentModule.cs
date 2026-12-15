using Discord;
using Discord.Interactions;
using Localization.DiscordBot.Formatting;
using Localization.DiscordBot.Services;
using Localization.Manager.Translation;

namespace Localization.DiscordBot.Interactions;

/// <summary>Modal «Запропонувати переклад». Один текстовий абзац; ліміт 4000 — як <see cref="ProposalService.MaxTextLength"/>.</summary>
public class ProposalModal : IModal
{
    public string Title => "Запропонувати переклад";

    [InputLabel("Український переклад")]
    [ModalTextInput("text", TextInputStyle.Paragraph, "Введіть переклад (змінні {$name} збережіть як в оригіналі)", maxLength: ProposalService.MaxTextLength)]
    public string Text { get; set; } = string.Empty;
}

/// <summary>
/// Кнопки й modal карток записів та голосувань за записами. Свідомо БЕЗ [Group] (див. <see cref="PollComponentModule"/>):
/// у згрупованих модулях до custom_id додається префікс групи.
/// </summary>
public class EntryComponentModule : InteractionModuleBase<SocketInteractionContext>
{
    private const string StaleText = "❌ Запис не знайдено (його могло не бути в поточному джерелі). Скористайтеся `/localization entry`.";

    private readonly IEntryCatalog _catalog;
    private readonly EntryCommandService _entries;
    private readonly ProposalService _proposals;
    private readonly EntryIconProvider _icons;

    public EntryComponentModule(IEntryCatalog catalog, EntryCommandService entries, ProposalService proposals, EntryIconProvider icons)
    {
        _catalog = catalog;
        _entries = entries;
        _proposals = proposals;
        _icons = icons;
    }

    [ComponentInteraction(CustomIds.ProposePattern)]
    public Task Propose(string token)
    {
        // Форму показуємо одразу: на відповідь є 3 секунди, а перевірка запису в хмарній БД може тривати довше.
        // Застарілий токен зловить Submit і покаже StaleText.
        return RespondWithModalAsync<ProposalModal>(CustomIds.Modal(token));
    }

    [ModalInteraction(CustomIds.ModalPattern)]
    public async Task Submit(string token, ProposalModal modal)
    {
        await DeferAsync(ephemeral: true);
        EntryDetails? details = await Task.Run(() => _catalog.FindByToken(token));
        if (details is null)
        {
            await FollowupAsync(StaleText, ephemeral: true);
            return;
        }

        ProposalOutcome outcome;
        try
        {
            outcome = await Task.Run(() => _proposals.Submit(details.Info.EntryKey, modal.Text, Context.User.Id.ToString()));
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[proposal] не вдалося зберегти: {ex}");
            await FollowupAsync("❌ Не вдалося зберегти пропозицію. Спробуйте ще раз трохи пізніше.", ephemeral: true);
            return;
        }

        await FollowupAsync(EntryTextFormatter.ProposalReply(outcome), ephemeral: true, allowedMentions: AllowedMentions.None);
    }

    [ComponentInteraction(CustomIds.ContextPattern)]
    public async Task ShowContext(string token)
    {
        await DeferAsync(ephemeral: true);
        EntryDetails? details = await Task.Run(() => _catalog.FindByToken(token));
        EntryView? view = details is null ? null : await Task.Run(() => _entries.Describe(details.Info.EntryKey));
        if (view is null)
        {
            await FollowupAsync(StaleText, ephemeral: true);
            return;
        }

        EntryIcon? icon = _icons.Get(view.EntryKey);
        if (icon is null)
        {
            await FollowupAsync(embed: EntryEmbeds.Build(view), ephemeral: true, allowedMentions: AllowedMentions.None);
            return;
        }

        using var stream = new MemoryStream(icon.Bytes, writable: false);
        var attachment = new FileAttachment(stream, icon.FileName);
        await FollowupWithFilesAsync(
            new[] { attachment },
            embed: EntryEmbeds.Build(view, $"attachment://{icon.FileName}"),
            ephemeral: true,
            allowedMentions: AllowedMentions.None);
    }
}
