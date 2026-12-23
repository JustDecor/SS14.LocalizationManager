using System.Globalization;
using Localization.Manager.Voting;

namespace Localization.DiscordBot.Formatting;

/// <summary>Усі тексти для користувачів. Чисті функції — без типів Discord, тому тестуються напряму.</summary>
public static class PollTextFormatter
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static string Truncate(string? text, int max)
    {
        if (string.IsNullOrEmpty(text) || max <= 0)
            return "";
        if (text.Length <= max)
            return text;

        var cut = max - 1;
        if (cut > 0 && char.IsHighSurrogate(text[cut - 1]))
            cut--; // не розрізати сурогатну пару (емодзі)
        return text[..cut] + "…";
    }

    public static string FormatPercent(decimal value) => value.ToString("0.##", Inv);

    public static string RulesText(VotePolicy p)
    {
        var parts = new List<string>
        {
            p.Mode == SelectionMode.SingleChoice ? "один варіант" : $"до {p.MaxChoicesPerVoter} варіантів",
            $"мін. голосуючих: {p.MinVoters}",
            $"поріг: {FormatPercent(p.ApprovalPercent)}%",
            p.AllowChangeVote ? "голос можна змінити" : "голос змінити не можна",
        };

        if (p.Resolution == ResolutionMode.AllAboveThreshold)
            parts.Add("проходять усі варіанти вище порога");
        if (p.EligibleGroups.Count > 0)
            parts.Add("голосують лише учасники з дозволених ролей");
        if (p.FullWeightRoleIds.Count > 0)
            parts.Add($"вага голосу без ролі: {FormatPercent(p.DefaultVoterWeight)}");
        if (!p.AuthorCanVote)
            parts.Add("автор не голосує");

        return string.Join(" · ", parts);
    }

    /// <summary>Ті самі правила, але списком — по одному пункту в рядку, для embed.</summary>
    public static string RulesBlock(VotePolicy p) =>
        string.Join("\n", RulesText(p).Split(" · ").Select(part => "• " + part));

    public static string ReasonText(ReviewReason reason) => reason switch
    {
        ReviewReason.NoVotes => "ніхто не проголосував",
        ReviewReason.QuorumNotMet => "не набрано мінімальну кількість голосуючих",
        ReviewReason.Tie => "нічия",
        ReviewReason.ThresholdNotMet => "жоден варіант не набрав потрібного порога",
        _ => "",
    };

    public static string Labels(Poll poll, IEnumerable<string> optionIds)
    {
        var map = poll.Options.ToDictionary(o => o.Id, o => o.Label, StringComparer.Ordinal);
        return string.Join(", ", optionIds.Select(id => map.TryGetValue(id, out var label) ? label : id));
    }

    public static string Bar(int votes, int voters, int width = 10) => Bar((decimal)votes, (decimal)voters, width);

    public static string Bar(decimal votes, decimal voters, int width = 10)
    {
        if (voters <= 0m)
            return new string('░', width);

        var filled = (int)Math.Round(votes * width / voters);
        filled = Math.Clamp(filled, 0, width);
        return new string('█', filled) + new string('░', width - filled);
    }

    /// <summary>Рядок на кожен варіант: «🏆 Назва — 3 (60%) ██████░░░░». Відсоток — від унікальних голосуючих.</summary>
    public static IReadOnlyList<string> ResultLines(Poll poll, VoteResult result, bool markWinners)
    {
        var labels = poll.Options.ToDictionary(o => o.Id, o => o.Label, StringComparer.Ordinal);
        var winners = markWinners ? result.WinnerOptionIds.ToHashSet(StringComparer.Ordinal) : new HashSet<string>();

        decimal totalWeight = result.TotalWeight is { } tw && tw > 0m ? tw : result.VoterCount;
        return result.Tallies.Select(t =>
        {
            decimal votes = t.Weight > 0m ? t.Weight : t.Votes;
            var pct = totalWeight == 0m ? 0m : Math.Round(votes * 100m / totalWeight, 1);
            var mark = winners.Contains(t.OptionId) ? "🏆" : "▫️";
            return $"{mark} {labels[t.OptionId]} — {FormatPercent(votes)} ({FormatPercent(pct)}%) {Bar(votes, totalWeight)}";
        }).ToList();
    }

    /// <summary>Підсумок закритого голосування одним-двома рядками.</summary>
    public static string OutcomeText(Poll poll, VoteResult result)
    {
        if (result.IsAdminOverride)
        {
            var text = $"🛡️ Рішення адміністратора <@{result.OverrideBy}>: {Labels(poll, result.WinnerOptionIds)}";
            if (!string.IsNullOrWhiteSpace(result.OverrideComment))
                text += $"\nКоментар: {Truncate(result.OverrideComment, 500)}";
            return text;
        }

        if (result.Outcome == VoteOutcome.Approved)
        {
            var label = Labels(poll, result.WinnerOptionIds);
            return poll.Policy.Resolution == ResolutionMode.SingleWinner && result.WinnerPercent is { } pct
                ? $"✅ Прийнято: {label} ({FormatPercent(pct)}%)"
                : $"✅ Пройшли: {label}";
        }

        return $"⚠️ Потрібен перегляд: {ReasonText(result.Reason)}";
    }

    /// <summary>Відповідь користувачу (ephemeral) на спробу проголосувати.</summary>
    public static string CastText(Poll poll, CastResult r)
    {
        var current = Labels(poll, r.CurrentSelection);
        return r.Status switch
        {
            CastStatus.Accepted => $"✅ Голос зараховано: {current}",
            CastStatus.Changed => $"🔁 Голос змінено: {current}",
            CastStatus.Unchanged => $"ℹ️ Цей вибір уже збережено: {current}",
            CastStatus.PollClosed => "⏹️ Голосування вже завершилось.",
            CastStatus.NotYetOpen => "⏳ Голосування ще не розпочалось.",
            CastStatus.NotEligible => "⛔ У вас немає ролі, яка дозволяє голосувати тут.",
            CastStatus.AuthorNotAllowed => "⛔ Автор не може голосувати в цьому голосуванні.",
            CastStatus.UnknownOption => "❌ Невідомий варіант (повідомлення могло застаріти).",
            CastStatus.NoOptionsSelected => "❌ Оберіть хоча б один варіант.",
            CastStatus.TooManyChoices => $"❌ Забагато варіантів — максимум {poll.Policy.EffectiveMaxChoices}.",
            CastStatus.ChangeNotAllowed => $"🔒 Змінювати голос у цьому голосуванні не можна. Ваш вибір: {current}",
            _ => "❌ Не вдалося врахувати голос.",
        };
    }
}
