using Discord;
using Discord.Interactions;
using Localization.DiscordBot.Configuration;
using Localization.DiscordBot.Formatting;
using Localization.DiscordBot.Services;
using Localization.Manager.Points;
using Localization.Manager.Translation;

namespace Localization.DiscordBot.Commands;

/// <summary>
/// Slash-команди /localization …: тонкий шар над <see cref="EntryCommandService"/>. Права перевіряє <see cref="AccessPolicy"/>
/// (за числовими ID), правил перекладу тут немає. Читання з БД виконується поза потоком gateway після DeferAsync.
/// </summary>
[Group("localization", "Переклад SS14")]
[RequireContext(ContextType.Guild)]
public class LocalizationModule : InteractionModuleBase<SocketInteractionContext>
{
    private readonly EntryCommandService _entries;
    private readonly BotOptions _options;
    private readonly EntryIconProvider _icons;
    private readonly AccessPolicy _access;
    private readonly PointsLedger _points;

    public LocalizationModule(
        EntryCommandService entries,
        BotOptions options,
        EntryIconProvider icons,
        AccessPolicy access,
        PointsLedger points)
    {
        _entries = entries;
        _options = options;
        _icons = icons;
        _access = access;
        _points = points;
    }

    private IReadOnlyCollection<ulong> CallerRoles =>
        (Context.User as IGuildUser)?.RoleIds ?? Array.Empty<ulong>();

    [SlashCommand("leaderboard", "Топ активних учасників за балами")]
    public async Task Leaderboard([Summary("limit", "Скільки показати (1–25)")] int? limit = null)
    {
        IReadOnlyList<PointsEntry> top = _points.Top(limit ?? 10);
        await RespondAsync(EntryTextFormatter.LeaderboardText(top), ephemeral: true, allowedMentions: AllowedMentions.None);
    }

    [SlashCommand("translator", "Правила й міні-тест для ролі перекладача")]
    public async Task Translator()
    {
        if (!_access.TranslatorRoleEnabled)
        {
            await RespondAsync("ℹ️ Роль перекладача не налаштована (TRANSLATOR_ROLE_IDS порожній) — обмеження вимкнено.", ephemeral: true);
            return;
        }

        if (_access.IsTranslator(Context.User.Id, CallerRoles))
        {
            await RespondAsync("✅ У вас уже є роль перекладача.", ephemeral: true);
            return;
        }

        var components = new ComponentBuilder()
            .WithButton("Пройти міні-тест", CustomIds.TranslatorStart, ButtonStyle.Primary)
            .Build();
        await RespondAsync(TranslatorOnboarding.RulesText, components: components, ephemeral: true, allowedMentions: AllowedMentions.None);
    }

    [SlashCommand("entry", "Показати запис: оригінал, варіанти, стан")]
    public async Task Entry([Summary("id", "Ключ запису, напр. Message:ent-RedOxygenTank")] string id)
    {
        await DeferAsync(ephemeral: true);
        EntryView? view = await Task.Run(() => _entries.Describe(id));
        if (view is null)
        {
            await FollowupAsync("❌ Такого запису немає в поточному англійському джерелі.", ephemeral: true);
            return;
        }

        EntryIcon? icon = _icons.Get(view.EntryKey);
        if (icon is null)
        {
            await FollowupAsync(embed: EntryEmbeds.Build(view), components: EntryComponents.Card(view.EntryKey), ephemeral: true,
                allowedMentions: AllowedMentions.None);
            return;
        }

        using var stream = new MemoryStream(icon.Bytes, writable: false);
        var attachment = new FileAttachment(stream, icon.FileName);
        await FollowupWithFilesAsync(
            new[] { attachment },
            embed: EntryEmbeds.Build(view, $"attachment://{icon.FileName}"),
            components: EntryComponents.Card(view.EntryKey),
            ephemeral: true,
            allowedMentions: AllowedMentions.None);
    }

    [SlashCommand("queue", "Наступні записи для перекладу (спершу з більшою кількістю варіантів)")]
    public async Task Queue(
        [Summary("limit", "Скільки показати (1–25); порожньо = задано в конфігу")] int? limit = null,
        [Summary("min_variants", "Лише записи, де є щонайменше стільки варіантів")] int? min_variants = null)
    {
        await DeferAsync(ephemeral: true);
        int bounded = Math.Clamp(limit ?? _options.QueueDefaultLimit, 1, 25);
        TranslationQueueOptions queueOptions = min_variants is > 0
            ? _options.Queue with { MinVariants = Math.Clamp(min_variants.Value, 0, 20) }
            : _options.Queue;
        IReadOnlyList<QueueItem> items = await Task.Run(() => _entries.GetQueue(bounded, queueOptions));
        await FollowupAsync(EntryTextFormatter.QueueText(items), ephemeral: true, allowedMentions: AllowedMentions.None);
    }

    [SlashCommand("status", "Прогрес українізації")]
    public async Task Status()
    {
        await DeferAsync(ephemeral: true);
        var snapshot = await Task.Run(() => _entries.GetStatus());
        await FollowupAsync(EntryTextFormatter.StatusText(snapshot), ephemeral: true);
    }

    [Group("admin", "Адміністративні дії")]
    public class AdminGroup : InteractionModuleBase<SocketInteractionContext>
    {
        private readonly EntryCommandService _entries;
        private readonly EntryPublisher _publisher;
        private readonly AccessPolicy _access;
        private readonly BotOptions _options;
        private readonly AutoPublisher _automation;
        private readonly PointsLedger _points;
        private readonly IAuditLog _audit;

        public AdminGroup(
            EntryCommandService entries,
            EntryPublisher publisher,
            AccessPolicy access,
            BotOptions options,
            AutoPublisher automation,
            PointsLedger points,
            IAuditLog audit)
        {
            _entries = entries;
            _publisher = publisher;
            _access = access;
            _options = options;
            _automation = automation;
            _points = points;
            _audit = audit;
        }

        private bool IsAdmin =>
            _access.IsAdmin(Context.User.Id, (Context.User as IGuildUser)?.RoleIds ?? Array.Empty<ulong>());

        [SlashCommand("approve", "Затвердити варіант вручну (без голосування)")]
        public async Task Approve(
            [Summary("entry", "Ключ запису")] string entry,
            [Summary("variant", "Номер варіанта зі списку /localization entry")] int variant,
            [Summary("comment", "Причина або коментар")] string? comment = null)
        {
            if (!IsAdmin)
            {
                await RespondAsync("⛔ Лише для адміністраторів.", ephemeral: true);
                return;
            }

            await DeferAsync(ephemeral: true);
            EntryView? view = await Task.Run(() => _entries.Describe(entry));
            if (view is null)
            {
                await FollowupAsync("❌ Такого запису немає в поточному англійському джерелі.", ephemeral: true);
                return;
            }

            if (variant < 1 || variant > view.Candidates.Count)
            {
                await FollowupAsync($"❌ Номер варіанта має бути від 1 до {view.Candidates.Count}.", ephemeral: true);
                return;
            }

            CandidateLine chosen = view.Candidates[variant - 1];
            AdminActionOutcome outcome = await Task.Run(() =>
                _entries.AdminApprove(view.EntryKey, chosen.CandidateId, Context.User.Id.ToString(), isAdmin: true, comment));

            string text = outcome.Success
                ? "✅ Затверджено:\n" + EntryTextFormatter.CodeBlock(chosen.Text, 900)
                : "❌ " + (outcome.Reason is { } reason ? EntryCommandService.Explain(reason) : outcome.Result.ToString());
            if (outcome.Success && chosen.Origin == CandidateOrigin.User
                && ulong.TryParse(chosen.SourceName, out ulong authorId))
            {
                _points.AwardApprovedProposal(authorId.ToString());
                text += $"\n+{PointsLedger.ApprovedProposalPoints} балів автору <@{authorId}>.";
            }
            await FollowupAsync(text, ephemeral: true, allowedMentions: AllowedMentions.None);
        }

        [SlashCommand("reject", "Відхилити варіант перекладу (не брати участі у виборі)")]
        public async Task Reject(
            [Summary("entry", "Ключ запису")] string entry,
            [Summary("variant", "Номер варіанта зі списку /localization entry")] int variant,
            [Summary("reason", "Причина відхилення")] string? reason = null)
        {
            if (!IsAdmin)
            {
                await RespondAsync("⛔ Лише для адміністраторів.", ephemeral: true);
                return;
            }

            await DeferAsync(ephemeral: true);
            EntryView? view = await Task.Run(() => _entries.Describe(entry));
            if (view is null)
            {
                await FollowupAsync("❌ Такого запису немає в поточному англійському джерелі.", ephemeral: true);
                return;
            }

            if (variant < 1 || variant > view.Candidates.Count)
            {
                await FollowupAsync($"❌ Номер варіанта має бути від 1 до {view.Candidates.Count}.", ephemeral: true);
                return;
            }

            CandidateLine chosen = view.Candidates[variant - 1];
            AdminActionOutcome outcome = await Task.Run(() =>
                _entries.AdminReject(view.EntryKey, chosen.CandidateId, Context.User.Id.ToString(), isAdmin: true, reason));
            string text = outcome.Success
                ? "✅ Варіант відхилено."
                : "❌ " + EntryCommandService.Explain(outcome.Result);
            await FollowupAsync(text, ephemeral: true, allowedMentions: AllowedMentions.None);
        }

        [SlashCommand("reopen", "Відкрити запис знову: зняти відхилення, тег і затвердження")]
        public async Task Reopen(
            [Summary("entry", "Ключ запису")] string entry,
            [Summary("comment", "Причина або коментар")] string? comment = null)
        {
            if (!IsAdmin)
            {
                await RespondAsync("⛔ Лише для адміністраторів.", ephemeral: true);
                return;
            }

            await DeferAsync(ephemeral: true);
            AdminActionOutcome outcome = await Task.Run(() =>
                _entries.AdminReopen(entry, Context.User.Id.ToString(), isAdmin: true, comment));
            string text = outcome.Success
                ? "✅ Запис відкрито знову."
                : "❌ " + EntryCommandService.Explain(outcome.Result);
            await FollowupAsync(text, ephemeral: true, allowedMentions: AllowedMentions.None);
        }

        [SlashCommand("review", "Поставити або зняти тег ManualReview")]
        public async Task Review(
            [Summary("entry", "Ключ запису")] string entry,
            [Summary("state", "on або off")] string state = "on")
        {
            if (!IsAdmin)
            {
                await RespondAsync("⛔ Лише для адміністраторів.", ephemeral: true);
                return;
            }

            bool? enabled = state?.Trim().ToLowerInvariant() switch
            {
                "on" or "true" or "1" => true,
                "off" or "false" or "0" => false,
                _ => null,
            };
            if (enabled is null)
            {
                await RespondAsync("❌ Використайте on або off.", ephemeral: true);
                return;
            }

            await DeferAsync(ephemeral: true);
            AdminActionOutcome outcome = await Task.Run(() =>
                _entries.AdminReview(entry, enabled.Value, Context.User.Id.ToString(), isAdmin: true));
            string text = outcome.Success
                ? (enabled.Value ? "✅ Тег ManualReview поставлено." : "✅ Тег ManualReview знято.")
                : "❌ " + EntryCommandService.Explain(outcome.Result);
            await FollowupAsync(text, ephemeral: true, allowedMentions: AllowedMentions.None);
        }

        [SlashCommand("audit", "Останні дії адміністраторів")]
        public async Task Audit([Summary("limit", "Скільки записів показати (1–25)")] int? limit = null)
        {
            if (!IsAdmin)
            {
                await RespondAsync("⛔ Лише для адміністраторів.", ephemeral: true);
                return;
            }

            await DeferAsync(ephemeral: true);
            IReadOnlyList<AuditEntry> entries = await Task.Run(() => _audit.Recent(limit ?? 10));
            await FollowupAsync(EntryTextFormatter.AuditText(entries), ephemeral: true, allowedMentions: AllowedMentions.None);
        }

        [SlashCommand("publish", "Опублікувати запис у каналі (без аргументу — перший із черги)")]
        public async Task Publish([Summary("entry", "Ключ запису; порожньо = перший із черги")] string? entry = null)
        {
            if (!IsAdmin)
            {
                await RespondAsync("⛔ Лише для адміністраторів.", ephemeral: true);
                return;
            }

            ulong? channelId = _options.PollChannelId ?? Context.Interaction.ChannelId;
            if (channelId is null)
            {
                await RespondAsync("❌ Не вдалося визначити канал для публікації.", ephemeral: true);
                return;
            }

            await DeferAsync(ephemeral: true);
            string? key = entry?.Trim();
            if (string.IsNullOrEmpty(key))
            {
                IReadOnlyList<QueueItem> top = await Task.Run(() => _entries.GetQueue(1, _options.Queue));
                if (top.Count == 0)
                {
                    await FollowupAsync("Черга порожня.", ephemeral: true);
                    return;
                }

                key = top[0].Entry.EntryKey;
            }

            EntryPublishOutcome outcome = await _publisher.PublishAsync(key, channelId.Value, Context.User.Id.ToString());
            string prefix = outcome.Kind == EntryPublishKind.Refused ? "❌ " : "✅ ";
            await FollowupAsync($"{prefix}`{PollTextFormatter.Truncate(key, 80)}`: {outcome.Message}", ephemeral: true,
                allowedMentions: AllowedMentions.None);
        }

        [SlashCommand("settings", "Показати налаштування черги й автоматизації")]
        public async Task Settings()
        {
            if (!IsAdmin)
            {
                await RespondAsync("⛔ Лише для адміністраторів.", ephemeral: true);
                return;
            }

            await RespondAsync(SettingsText(), ephemeral: true);
        }

        [SlashCommand("automation", "Увімкнути, вимкнути або показати автопублікацію")]
        public async Task Automation(
            [Summary("state", "on, off або show")] string state = "show",
            [Summary("minutes", "Період у хвилинах (1–1440)")] int? minutes = null)
        {
            if (!IsAdmin)
            {
                await RespondAsync("⛔ Лише для адміністраторів.", ephemeral: true);
                return;
            }

            switch (state?.Trim().ToLowerInvariant())
            {
                case "on":
                    if (_options.PollChannelId is null)
                    {
                        await RespondAsync("❌ Задайте DISCORD_POLL_CHANNEL_ID — інакше невідомо, куди публікувати.", ephemeral: true);
                        return;
                    }

                    _automation.Configure(true, minutes is > 0 ? TimeSpan.FromMinutes(Math.Min(minutes.Value, 1440)) : null,
                        Context.User.Id.ToString());
                    break;
                case "off":
                    _automation.Configure(false, actor: Context.User.Id.ToString());
                    break;
                case "show":
                    break;
                default:
                    await RespondAsync("❌ Використайте on, off або show.", ephemeral: true);
                    return;
            }

            await RespondAsync(SettingsText(), ephemeral: true);
        }

        private string SettingsText() => EntryTextFormatter.SettingsText(
            _options.Queue, _options.QueueDefaultLimit, _automation.Enabled, _automation.Interval, _automation.ChannelId,
            _options.RecreateDeletedPolls, _options.WeeklyReportInterval, _options.WeeklyReportTargetChannelId);
    }
}
