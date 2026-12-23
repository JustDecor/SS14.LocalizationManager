using System.Globalization;
using System.Text;
using Localization.Manager.Points;
using Localization.Manager.Reporting;
using Localization.Manager.Translation;

namespace Localization.DiscordBot.Formatting;

/// <summary>Тексти для /localization … і карток записів. Чисті функції без типів Discord (тестуються напряму).</summary>
public static class EntryTextFormatter
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static string StateLabel(EntryState state) => state switch
    {
        EntryState.Untranslated => "без перекладу",
        EntryState.CandidatesAvailable => "є варіанти",
        EntryState.Proposed => "є пропозиції",
        EntryState.Voting => "триває голосування",
        EntryState.Approved => "затверджено",
        EntryState.NeedsReview => "потребує перегляду",
        EntryState.Outdated => "оригінал змінився",
        _ => state.ToString(),
    };

    public static string OriginLabel(CandidateLine line)
    {
        switch (line.Origin)
        {
            case CandidateOrigin.User:
                return ulong.TryParse(line.SourceName, NumberStyles.None, Inv, out ulong id) ? $"пропозиція <@{id}>" : "пропозиція користувача";
            case CandidateOrigin.Admin:
                return "адміністратор";
            default:
                return line.SourceName is { Length: > 0 } name ? "сервер " + name : "репозиторій";
        }
    }

    /// <summary>Текст у блоці коду; потрійні зворотні лапки в тексті знешкоджуються, щоб не ламати розмітку.</summary>
    public static string CodeBlock(string? text, int max)
    {
        string safe = (text ?? string.Empty).Replace("```", "`​``", StringComparison.Ordinal);
        return "```\n" + PollTextFormatter.Truncate(safe, max) + "\n```";
    }

    /// <summary>Нумеровані варіанти (номер потрібен для /localization admin approve).</summary>
    public static string CandidateList(IReadOnlyList<CandidateLine> candidates, int maxEach = 300)
    {
        if (candidates.Count == 0)
        {
            return "Варіантів ще немає.";
        }

        var sb = new StringBuilder();
        for (int i = 0; i < candidates.Count; i++)
        {
            CandidateLine c = candidates[i];
            string support = c.Supporters > 1 ? $" ×{c.Supporters}" : string.Empty;
            sb.Append(Inv, $"**{i + 1}.** ").Append(PollTextFormatter.Truncate(c.Text.ReplaceLineEndings(" "), maxEach))
              .Append(" — ").Append(OriginLabel(c)).Append(support).Append('\n');
        }

        return sb.ToString().TrimEnd();
    }

    /// <summary>Опис голосування за записом: оригінал і повні тексти варіантів (кнопки показують лише початок).</summary>
    public static string PollDescription(EntryView view)
    {
        var sb = new StringBuilder();
        sb.Append("**Оригінал**\n").Append(CodeBlock(view.SourceText, 1000)).Append("\n\n");
        sb.Append("**Варіанти**\n").Append(CandidateList(view.Candidates, 400));
        return PollTextFormatter.Truncate(sb.ToString(), 3500);
    }

    public static string QueueLine(int index, QueueItem item)
    {
        int variants = TranslationQueue.VariantCount(item.Entry);
        string suffix = variants > 0 ? $" · варіантів: {variants.ToString(Inv)}" : string.Empty;
        return $"{index.ToString(Inv)}. `{PollTextFormatter.Truncate(item.Entry.EntryKey, 80)}` — {StateLabel(item.State)}{suffix}";
    }

    public static string QueueText(IReadOnlyList<QueueItem> items) =>
        items.Count == 0
            ? "Черга порожня."
            : PollTextFormatter.Truncate(string.Join("\n", items.Select((it, i) => QueueLine(i + 1, it))), 1900);

    /// <summary>Поточні налаштування черги й автоматизації для /localization admin settings|automation.</summary>
    public static string SettingsText(
        TranslationQueueOptions queue,
        int defaultLimit,
        bool automationEnabled,
        TimeSpan automationInterval,
        ulong? channelId,
        bool recreateDeleted = false,
        TimeSpan weeklyReportInterval = default,
        ulong? weeklyReportChannelId = null)
    {
        var sb = new StringBuilder();
        sb.Append("**Черга**\n");
        sb.Append("Спершу більше варіантів: ").Append(queue.PreferVariants ? "так" : "ні").Append('\n');
        sb.Append("Мінімум варіантів: ")
          .Append(queue.MinVariants == 0 ? "без обмеження" : queue.MinVariants.ToString(Inv)).Append('\n');
        sb.Append("Пауза повторного показу: ")
          .Append(queue.RepeatShowInterval.TotalDays.ToString("0.#", Inv)).Append(" дн.\n");
        sb.Append("ManualReview у кінці: ").Append(queue.DemoteManualReview ? "так" : "ні").Append('\n');
        sb.Append(Inv, $"Записів за замовчуванням: {defaultLimit}\n\n");
        sb.Append("**Автоматизація**\n");
        sb.Append("Стан: ").Append(automationEnabled ? "увімкнено" : "вимкнено").Append('\n');
        sb.Append("Період: ")
          .Append(automationInterval > TimeSpan.Zero
              ? automationInterval.TotalMinutes.ToString("0.#", Inv) + " хв"
              : "—")
          .Append('\n');
        sb.Append("Канал: ").Append(channelId is { } id ? $"<#{id}>" : "не задано");
        sb.Append("\n\n**Щотижневий звіт**\n");
        sb.Append("Стан: ").Append(weeklyReportInterval > TimeSpan.Zero && weeklyReportChannelId is not null ? "увімкнено" : "вимкнено").Append('\n');
        sb.Append("Період: ")
          .Append(weeklyReportInterval > TimeSpan.Zero ? weeklyReportInterval.TotalDays.ToString("0.#", Inv) + " дн" : "—")
          .Append('\n');
        sb.Append("Канал: ").Append(weeklyReportChannelId is { } reportChannel ? $"<#{reportChannel}>" : "не задано");
        sb.Append("\n\n**Відновлення**\n");
        sb.Append("Видалені голосування: ").Append(recreateDeleted ? "створюються заново" : "не створюються");
        return PollTextFormatter.Truncate(sb.ToString(), 1900);
    }

    /// <summary>Топ активних учасників за балами.</summary>
    public static string LeaderboardText(IReadOnlyList<PointsEntry> entries)
    {
        if (entries.Count == 0)
        {
            return "Лідерборд порожній: ще немає голосів і затверджених пропозицій.";
        }

        var sb = new StringBuilder();
        sb.Append("**Топ активних учасників**\n");
        for (int i = 0; i < entries.Count; i++)
        {
            PointsEntry e = entries[i];
            string user = ulong.TryParse(e.UserId, out ulong id) ? $"<@{id}>" : e.UserId;
            sb.Append(Inv, $"{i + 1}. {user} — {e.Points} балів")
              .Append(Inv, $" (голосів: {e.Votes}, затверджених пропозицій: {e.ApprovedProposals})\n");
        }

        return PollTextFormatter.Truncate(sb.ToString().TrimEnd(), 1900);
    }

    public static string StatusText(ProgressSnapshot s)
    {
        var sb = new StringBuilder();
        sb.Append("**Українська локалізація SS14**\n");
        sb.Append(Inv, $"Прогрес: **{s.ProgressPercent.ToString("0.0", Inv)}%** ({s.Approved} / {s.Total})\n");
        sb.Append(Inv, $"Без перекладу: {s.Untranslated}\n");
        sb.Append(Inv, $"Є кандидати: {s.WithCandidates}\n");
        sb.Append(Inv, $"На перевірці: {s.NeedsReview}");
        if (!string.IsNullOrEmpty(s.CommitHash))
        {
            sb.Append("\nДжерельний commit: `").Append(s.CommitHash.Length > 7 ? s.CommitHash[..7] : s.CommitHash).Append('`');
        }

        return sb.ToString();
    }

    /// <summary>Відповідь на подану пропозицію (помилки структури перелічено, попередження додано).</summary>
    public static string ProposalReply(ProposalOutcome outcome, bool addedToVoting = false)
    {
        var sb = new StringBuilder();
        sb.Append(outcome.Success ? "✅ " : "❌ ").Append(ProposalService.Explain(outcome.Result));
        if (outcome.Result is ProposalResult.AcceptedAsSupport or ProposalResult.DuplicateOwnProposal && outcome.ExistingText is not null)
        {
            sb.Append("\n").Append(CodeBlock(outcome.ExistingText, 500));
        }

        foreach (string e in outcome.Errors.Take(5))
        {
            sb.Append("\n• ").Append(PollTextFormatter.Truncate(e, 300));
        }

        if (outcome.Success && outcome.Warnings.Count > 0)
        {
            sb.Append("\n⚠️ Попередження (не блокують):");
            foreach (string w in outcome.Warnings.Take(5))
            {
                sb.Append("\n• ").Append(PollTextFormatter.Truncate(w, 300));
            }
        }

        if (outcome.Success && outcome.State == EntryState.Voting)
        {
            sb.Append(addedToVoting
                ? "\nГолосування вже триває: пропозицію додано варіантом до нього."
                : "\nГолосування вже триває: пропозиції не додано до поточного голосування (воно вже повне або закрите).");
        }

        return PollTextFormatter.Truncate(sb.ToString(), 1900);
    }

    /// <summary>Останні дії адміністраторів (журнал аудиту).</summary>
    public static string AuditText(IReadOnlyList<AuditEntry> entries)
    {
        if (entries.Count == 0)
        {
            return "Журнал аудиту порожній.";
        }

        var sb = new StringBuilder();
        sb.Append("**Журнал аудиту**\n");
        foreach (AuditEntry e in entries)
        {
            string actor = ulong.TryParse(e.ActorId, NumberStyles.None, Inv, out ulong id) ? $"<@{id}>" : e.ActorId;
            string when = e.At.UtcDateTime.ToString("yyyy-MM-dd HH:mm", Inv);
            sb.Append(when).Append(" · ").Append(actor).Append(" · ").Append(e.Action);
            if (!string.IsNullOrEmpty(e.EntryKey))
            {
                sb.Append(" · `").Append(PollTextFormatter.Truncate(e.EntryKey, 80)).Append('`');
            }

            if (!string.IsNullOrEmpty(e.Details))
            {
                sb.Append(" · ").Append(PollTextFormatter.Truncate(e.Details, 200));
            }

            sb.Append('\n');
        }

        return PollTextFormatter.Truncate(sb.ToString().TrimEnd(), 1900);
    }

    public static string StartVotingReason(StartVotingResult result) => result switch
    {
        StartVotingResult.EntryNotFound => "Такого запису немає в поточному джерелі.",
        StartVotingResult.AlreadyApproved => "Запис уже затверджено.",
        StartVotingResult.AlreadyVoting => "Для цього запису голосування вже триває.",
        StartVotingResult.NotEnoughVariants => "Для голосування потрібно щонайменше 2 різні придатні варіанти.",
        _ => string.Empty,
    };
}
