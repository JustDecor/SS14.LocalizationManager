using System.Text;
using Discord;
using Localization.Manager.Translation;

namespace Localization.DiscordBot.Formatting;

/// <summary>Embed картки запису. Лише подання: усі дані вже обчислено в <see cref="EntryView"/>.</summary>
public static class EntryEmbeds
{
    public static Embed Build(EntryView view, string? iconUrl = null, IReadOnlyList<EntryContextLine>? contextLines = null)
    {
        var builder = new EmbedBuilder()
            .WithTitle(PollTextFormatter.Truncate(view.EntryKey, 250))
            .WithColor(view.State == EntryState.Approved ? Color.Green : Color.Blue)
            .AddField("Стан", EntryTextFormatter.StateLabel(view.State), inline: true)
            .AddField("Оригінал", EntryTextFormatter.CodeBlock(view.SourceText, 900));

        if (!string.IsNullOrWhiteSpace(iconUrl))
            builder.WithImageUrl(iconUrl);

        if (view.FilePath is not null)
        {
            string where = view.Line is { } line ? $"{view.FilePath}:{line}" : view.FilePath;
            builder.AddField("Файл", "`" + PollTextFormatter.Truncate(where, 200) + "`", inline: true);
        }

        if (view.Tags.Count > 0)
            builder.AddField("Теги", PollTextFormatter.Truncate(string.Join(", ", view.Tags.OrderBy(t => t, StringComparer.Ordinal)), 500), inline: true);

        if (view.Approved is { } approved)
        {
            string label = approved.IsCurrent ? "Затверджений переклад" : "Затверджений переклад (ЗАСТАРІВ)";
            builder.AddField(label, EntryTextFormatter.CodeBlock(approved.Text, 900));
        }

        if (view.Candidates.Count > 0)
            builder.AddField("Варіанти", PollTextFormatter.Truncate(EntryTextFormatter.CandidateList(view.Candidates), 1000));

        if (view.History.Count > 0)
        {
            var last = view.History[^1];
            builder.AddField("Останнє рішення", $"{last.Kind} · <t:{last.DecidedAt.ToUnixTimeSeconds()}:f> (усього рішень: {view.History.Count})");
        }

        if (contextLines is { Count: > 0 })
        {
            var sb = new StringBuilder();
            foreach (EntryContextLine c in contextLines)
            {
                string prefix = c.Line is { } ln ? $"L{ln}: " : string.Empty;
                sb.Append(prefix).Append(PollTextFormatter.Truncate(c.SourceText.ReplaceLineEndings(" "), 120)).Append('\n');
            }

            builder.AddField("Контекст (сусідні рядки)", PollTextFormatter.Truncate(sb.ToString().TrimEnd(), 1000));
        }

        return builder.Build();
    }
}
