using Discord;
using Discord.Interactions;
using Localization.DiscordBot.Configuration;
using Localization.DiscordBot.Formatting;
using Localization.DiscordBot.Services;
using Localization.Manager.Voting;
// Явний аліас: Discord.Poll (Discord.Net) конфліктує з Localization.Manager.Voting.Poll (CS0104).
using Poll = Localization.Manager.Voting.Poll;

namespace Localization.DiscordBot.Commands;

/// <summary>
/// Slash-команди /poll …. Тонкий шар: перевіряє права й ввід, викликає VoteEngine/PollRegistry/TemplateCatalog
/// і показує результат. Правил голосування тут немає. Обробники кнопок — в окремому модулі
/// (<see cref="Interactions.PollComponentModule"/>), бо в модулях із [Group] до custom_id додається префікс групи.
/// </summary>
[Group("poll", "Налаштовувані голосування")]
[RequireContext(ContextType.Guild)]
public class PollModule : InteractionModuleBase<SocketInteractionContext>
{
    private readonly VoteEngine _engine;
    private readonly PollRegistry _registry;
    private readonly TemplateCatalog _catalog;
    private readonly AccessPolicy _access;
    private readonly PollMessagePublisher _publisher;
    private readonly BotOptions _options;

    public PollModule(
        VoteEngine engine,
        PollRegistry registry,
        TemplateCatalog catalog,
        AccessPolicy access,
        PollMessagePublisher publisher,
        BotOptions options)
    {
        _engine = engine;
        _registry = registry;
        _catalog = catalog;
        _access = access;
        _publisher = publisher;
        _options = options;
    }

    private IReadOnlyCollection<ulong> CallerRoles =>
        (Context.User as IGuildUser)?.RoleIds ?? Array.Empty<ulong>();

    [SlashCommand("create", "Створити голосування за шаблоном")]
    public async Task Create(
        [Summary("template", "Назва шаблону (список: /poll templates)")] string template,
        [Summary("title", "Питання або назва голосування")] string title,
        [Summary("options", "Варіанти через ; (напр. Так;Ні). Порожньо — як у шаблоні")] string optionsText = "",
        [Summary("description", "Додатковий опис")] string description = "",
        [Summary("min_voters", "Мінімум голосуючих (0 = як у шаблоні)")] int minVoters = 0,
        [Summary("percent", "Поріг підтримки, % (0 = як у шаблоні)")] double percent = 0,
        [Summary("hours", "Тривалість, годин (0 = як у шаблоні)")] double hours = 0,
        [Summary("subject", "Ключ предмета: одне відкрите голосування на ключ")] string subject = "")
    {
        if (!_access.CanCreatePolls(Context.User.Id, CallerRoles))
        {
            await RespondAsync("⛔ У вас немає права створювати голосування.", ephemeral: true);
            return;
        }

        var templateName = template.Trim().ToLowerInvariant();
        if (!_catalog.TryGet(templateName, out var tpl))
        {
            await RespondAsync($"❌ Шаблон '{templateName}' не знайдено. Доступні: {string.Join(", ", _catalog.Names)}.",
                ephemeral: true);
            return;
        }

        var customLabels = OptionParser.ParseLabels(optionsText);
        var labels = customLabels.Count > 0 ? customLabels : tpl.DefaultOptions;
        if (labels.Count == 0)
        {
            await RespondAsync("❌ Для цього шаблону потрібно вказати варіанти (параметр options, через ;).",
                ephemeral: true);
            return;
        }

        var errors = new List<string>(DiscordInputValidator.ValidateCreate(title, description, labels));
        if (minVoters < 0) errors.Add("min_voters не може бути від'ємним.");
        if (percent < 0 || percent > 100) errors.Add("percent має бути в межах 0–100.");
        if (hours < 0 || hours > 24 * 365) errors.Add("hours має бути в межах 0–8760.");
        if (errors.Count > 0)
        {
            await RespondAsync("❌ " + string.Join("\n❌ ", errors), ephemeral: true);
            return;
        }

        var channelId = _options.PollChannelId ?? Context.Interaction.ChannelId;
        if (channelId is null)
        {
            await RespondAsync("❌ Не вдалося визначити канал для публікації.", ephemeral: true);
            return;
        }

        var overrides = new PolicyOverrides(
            MinVoters: minVoters > 0 ? minVoters : null,
            ApprovalPercent: percent > 0 ? (decimal)percent : null,
            DurationHours: hours > 0 ? hours : null);

        // Публікація в Discord може тривати довше за 3 с, тому одразу підтверджуємо взаємодію.
        await DeferAsync(ephemeral: true);

        Poll poll;
        try
        {
            var request = _catalog.BuildRequest(
                templateName,
                title.Trim(),
                Context.User.Id.ToString(),
                customLabels.Count > 0 ? customLabels : null,
                overrides,
                string.IsNullOrWhiteSpace(description) ? null : description.Trim(),
                string.IsNullOrWhiteSpace(subject) ? null : subject.Trim());
            // Пресет порогів і формула ваги голосів фіксуються в політиці під час створення.
            request = request with { Policy = _options.WithVoterWeights(_options.ApplyCommunityPreset(request.Policy)) };

            poll = _registry.Create(request);
        }
        catch (PollValidationException ex)
        {
            await FollowupAsync("❌ " + string.Join("\n❌ ", ex.Errors), ephemeral: true);
            return;
        }
        catch (PollConflictException ex)
        {
            await FollowupAsync("❌ " + ex.Message, ephemeral: true);
            return;
        }

        try
        {
            await _publisher.PublishAsync(poll, channelId.Value);
        }
        catch (Exception ex)
        {
            // Не лишаємо «висячих» відкритих голосувань без повідомлення: закриваємо, щоб звільнити ключ і ліміт.
            _engine.Close(poll);
            Console.Error.WriteLine($"[poll create] публікація не вдалась: {ex}");
            await FollowupAsync($"❌ Не вдалося опублікувати голосування: {ex.Message}", ephemeral: true);
            return;
        }

        await FollowupAsync($"✅ Голосування створено: `{poll.ShortId}` у <#{channelId.Value}>.", ephemeral: true);
    }

    [SlashCommand("list", "Відкриті голосування")]
    public async Task List()
    {
        var open = _registry.OpenPolls().OrderBy(p => p.ClosesAt).ToList();
        if (open.Count == 0)
        {
            await RespondAsync("Відкритих голосувань немає.", ephemeral: true);
            return;
        }

        var guildId = Context.Guild.Id;
        var lines = open.Take(20).Select(p =>
        {
            var title = PollTextFormatter.Truncate(p.Title, 60);
            var url = PollMessagePublisher.MessageUrl(p, guildId);
            var name = url is null ? title : $"[{title}]({url})";
            return $"`{p.ShortId}` · {name} · до <t:{p.ClosesAt.ToUnixTimeSeconds()}:R>";
        });

        var text = string.Join("\n", lines);
        if (open.Count > 20)
            text += $"\n… та ще {open.Count - 20}.";

        await RespondAsync(PollTextFormatter.Truncate(text, 1900), ephemeral: true,
            allowedMentions: AllowedMentions.None);
    }

    [SlashCommand("results", "Показати результати голосування")]
    public async Task Results([Summary("id", "ID голосування (з футера повідомлення)")] string id)
    {
        var poll = _registry.FindByShortId(id.Trim());
        if (poll is null)
        {
            await RespondAsync(NotFoundText, ephemeral: true);
            return;
        }

        var closed = poll.Status == PollStatus.Closed;
        if (!closed && !poll.Policy.ShowLiveResults &&
            !_access.CanSeeHiddenResults(Context.User.Id, CallerRoles, poll))
        {
            await RespondAsync("🔒 Результати цього голосування приховані до його завершення.", ephemeral: true);
            return;
        }

        var result = closed ? poll.Result! : _engine.Evaluate(poll);
        var text = $"**{PollTextFormatter.Truncate(poll.Title, 200)}** (`{poll.ShortId}`)\n"
                   + string.Join("\n", PollTextFormatter.ResultLines(poll, result, markWinners: closed))
                   + $"\nГолосуючих: {result.VoterCount}";
        if (closed)
            text += "\n" + PollTextFormatter.OutcomeText(poll, result);

        await RespondAsync(PollTextFormatter.Truncate(text, 1900), ephemeral: true,
            allowedMentions: AllowedMentions.None);
    }

    [SlashCommand("close", "Закрити голосування достроково (автор або адмін)")]
    public async Task Close([Summary("id", "ID голосування")] string id)
    {
        var poll = _registry.FindByShortId(id.Trim());
        if (poll is null)
        {
            await RespondAsync(NotFoundText, ephemeral: true);
            return;
        }

        if (!_access.CanClose(Context.User.Id, CallerRoles, poll))
        {
            await RespondAsync("⛔ Закрити голосування може лише автор або адміністратор.", ephemeral: true);
            return;
        }

        if (poll.Status == PollStatus.Closed)
        {
            await RespondAsync("ℹ️ Це голосування вже закрите.", ephemeral: true);
            return;
        }

        await DeferAsync(ephemeral: true);
        var result = _engine.Close(poll);

        try
        {
            await _publisher.AnnounceClosedAsync(poll);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[poll close] не вдалося оновити повідомлення: {ex}");
            await FollowupAsync("⚠️ Голосування закрито, але повідомлення в каналі оновити не вдалося.\n"
                                + PollTextFormatter.OutcomeText(poll, result), ephemeral: true,
                allowedMentions: AllowedMentions.None);
            return;
        }

        await FollowupAsync("✅ Голосування закрито.", ephemeral: true);
    }

    [SlashCommand("override", "Адмін: затвердити варіант вручну (голоси зберігаються)")]
    public async Task Override(
        [Summary("id", "ID голосування")] string id,
        [Summary("option", "Номер варіанта (1, 2, …; кілька — через кому)")] string optionNumbers,
        [Summary("comment", "Причина рішення")] string comment = "")
    {
        if (!_access.IsAdmin(Context.User.Id, CallerRoles))
        {
            await RespondAsync("⛔ Лише для адміністраторів.", ephemeral: true);
            return;
        }

        var poll = _registry.FindByShortId(id.Trim());
        if (poll is null)
        {
            await RespondAsync(NotFoundText, ephemeral: true);
            return;
        }

        if (!OptionParser.TryParseNumbers(optionNumbers, poll.Options.Count, out var indexes, out var error))
        {
            await RespondAsync("❌ " + error, ephemeral: true);
            return;
        }

        if (poll.Policy.Resolution == ResolutionMode.SingleWinner && indexes.Count != 1)
        {
            await RespondAsync("❌ У цьому голосуванні може бути лише один переможець.", ephemeral: true);
            return;
        }

        await DeferAsync(ephemeral: true);

        var winnerIds = indexes.Select(i => poll.Options[i].Id).ToArray();
        var result = _engine.AdminOverride(
            poll,
            Context.User.Id.ToString(),
            winnerIds,
            string.IsNullOrWhiteSpace(comment) ? null : PollTextFormatter.Truncate(comment.Trim(), 500));

        try
        {
            await _publisher.AnnounceClosedAsync(poll);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[poll override] не вдалося оновити повідомлення: {ex}");
            await FollowupAsync("⚠️ Рішення збережено, але повідомлення в каналі оновити не вдалося.\n"
                                + PollTextFormatter.OutcomeText(poll, result), ephemeral: true,
                allowedMentions: AllowedMentions.None);
            return;
        }

        await FollowupAsync("✅ Рішення адміністратора збережено.", ephemeral: true);
    }

    [SlashCommand("templates", "Шаблони голосувань і їхні правила")]
    public async Task Templates()
    {
        var lines = new List<string>();
        foreach (var name in _catalog.Names)
        {
            if (!_catalog.TryGet(name, out var t))
                continue;

            var defaults = t.DefaultOptions.Count > 0 ? $"\n   варіанти: {string.Join(" / ", t.DefaultOptions)}" : "";
            lines.Add($"**{name}** — {t.Description}\n   {PollTextFormatter.RulesText(t.Policy)} · "
                      + $"{PollTextFormatter.FormatPercent((decimal)t.Policy.DurationHours)} год{defaults}");
        }

        await RespondAsync(PollTextFormatter.Truncate(string.Join("\n", lines), 1900), ephemeral: true);
    }

    [SlashCommand("reload-templates", "Адмін: перечитати шаблони з файла")]
    public async Task ReloadTemplates()
    {
        if (!_access.IsAdmin(Context.User.Id, CallerRoles))
        {
            await RespondAsync("⛔ Лише для адміністраторів.", ephemeral: true);
            return;
        }

        if (_options.TemplatesPath is null)
        {
            await RespondAsync("ℹ️ Файл шаблонів не налаштовано (POLL_TEMPLATES_PATH).", ephemeral: true);
            return;
        }

        try
        {
            _catalog.LoadJson(await File.ReadAllTextAsync(_options.TemplatesPath));
        }
        catch (PollValidationException ex)
        {
            await RespondAsync("❌ Файл шаблонів некоректний, нічого не змінено:\n❌ " + string.Join("\n❌ ", ex.Errors),
                ephemeral: true);
            return;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            await RespondAsync($"❌ Не вдалося прочитати файл шаблонів: {ex.Message}", ephemeral: true);
            return;
        }

        await RespondAsync($"✅ Шаблони оновлено. Зараз доступно: {string.Join(", ", _catalog.Names)}. "
                           + "Відкриті голосування не змінились — вони зберігають свої правила.", ephemeral: true);
    }

    private const string NotFoundText =
        "❌ Голосування не знайдено. Якщо бота перезапускали — голосування поки зберігаються лише в пам'яті.";
}
