using System.Text;
using Localization.Core.Enums;
using Localization.Database;
using Localization.Database.Entities;
using Microsoft.EntityFrameworkCore;

namespace Localization.Cli;

/// <summary>
/// <c>localization export</c>: вивантажує затверджені переклади в готові .ftl-файли зі збереженням структури папок
/// (шлях англійського джерела з заміною <c>en-US</c> на цільову локаль) і пише <c>SOURCES.md</c> із джерелами.
/// </summary>
internal static class ExportCommand
{
    private const string Usage =
        "Використання: localization export <каталог> [--lang uk-UA] [--connection <рядок>]";

    public static int Run(CommandLineArguments args, TextWriter output, TextWriter error)
    {
        if (args.Positionals.Count != 1)
        {
            error.WriteLine(Usage);
            return ReportFormatting.ExitUsage;
        }

        string outputRoot = Path.GetFullPath(args.Positionals[0]);
        string locale = (args.GetValue("--lang") ?? "uk-UA").Trim();
        if (locale.Length == 0 || locale.IndexOfAny(new[] { '/', '\\', ':' }) >= 0)
        {
            error.WriteLine("--lang має бути назвою локалі без роздільників шляху (напр. uk-UA).");
            return ReportFormatting.ExitUsage;
        }

        using LocalizationDbContext? db = DatabaseCommands.OpenContext(args, error);
        if (db is null)
        {
            return ReportFormatting.ExitUsage;
        }

        try
        {
            List<LocalizationEntry> entries = db.LocalizationEntries.AsNoTracking()
                .Where(e => e.IsCurrent)
                .ToList();

            Dictionary<string, TranslationDecisionEntity> latest = db.TranslationDecisions.AsNoTracking()
                .AsEnumerable()
                .GroupBy(d => d.EntryKey, StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => g.OrderByDescending(d => d.Id).First(), StringComparer.Ordinal);

            // Чинне затвердження — лише коли хеш оригіналу збігається (застарілі не експортуємо).
            List<(LocalizationEntry Entry, TranslationDecisionEntity Decision)> approved = entries
                .Select(e => (Entry: e, Decision: latest.GetValueOrDefault(e.EntryKey)))
                .Where(p => p.Decision is not null && string.Equals(p.Decision.SourceHash, p.Entry.SourceHash, StringComparison.Ordinal))
                .Select(p => (p.Entry, p.Decision!))
                .ToList();

            Dictionary<string, SourceInfo> sources = ResolveSources(db, approved.Select(p => p.Decision).ToList());
            var byFile = approved
                .Where(p => !string.IsNullOrWhiteSpace(p.Entry.RelativeFilePath))
                .GroupBy(p => MapPath(p.Entry.RelativeFilePath, locale), StringComparer.Ordinal)
                .OrderBy(g => g.Key, StringComparer.Ordinal)
                .ToList();

            int written = 0;
            var sourceCounts = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var file in byFile)
            {
                string text = BuildFile(file.OrderBy(p => p.Entry.StartLine).ThenBy(p => p.Entry.EntryKey, StringComparer.Ordinal).ToList());
                string destination = Path.Combine(outputRoot, file.Key.Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                File.WriteAllText(destination, text, new UTF8Encoding(false));
                written++;

                foreach (var item in file)
                {
                    string label = sources.TryGetValue(item.Decision.CandidateId, out SourceInfo? info) ? info.Label : "невідомо";
                    sourceCounts[label] = sourceCounts.GetValueOrDefault(label) + 1;
                }
            }

            WriteSources(outputRoot, sourceCounts, sources, locale);
            output.WriteLine($"Exported {approved.Count} approved translation(s) into {written} file(s) under {outputRoot} ({locale}).");
            output.WriteLine("Sources: " + (sourceCounts.Count == 0
                ? "none"
                : string.Join("; ", sourceCounts.OrderByDescending(p => p.Value).Select(p => $"{p.Key} — {p.Value}"))));
            return ReportFormatting.ExitOk;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            error.WriteLine("Помилка експорту: " + ex.Message);
            return ReportFormatting.ExitFailed;
        }
    }

    /// <summary>Шлях англійського джерела → шлях цільової локалі (замінює сегмент en-US).</summary>
    public static string MapPath(string relativePath, string locale)
    {
        string path = relativePath.Replace('\\', '/').TrimStart('/');
        string[] parts = path.Split('/');
        bool replaced = false;
        for (int i = 0; i < parts.Length; i++)
        {
            if (string.Equals(parts[i], "en-US", StringComparison.OrdinalIgnoreCase))
            {
                parts[i] = locale;
                replaced = true;
                break;
            }
        }

        return replaced ? string.Join('/', parts) : locale + "/" + path;
    }

    private static string BuildFile(List<(LocalizationEntry Entry, TranslationDecisionEntity Decision)> items)
    {
        var sb = new StringBuilder();
        var byFluent = items
            .GroupBy(p => (p.Entry.EntryKind is EntryKind.Term or EntryKind.TermAttribute ? "term" : "message", p.Entry.FluentId))
            .ToList();

        foreach (var group in byFluent)
        {
            bool isTerm = group.Key.Item1 == "term";
            string prefix = isTerm ? "-" : string.Empty;
            var main = group.FirstOrDefault(p => p.Entry.EntryKind is EntryKind.Message or EntryKind.Term);

            if (main.Entry is not null)
            {
                sb.Append(FormatValue(prefix + group.Key.FluentId, main.Decision.Text));
                sb.Append('\n');
            }
            else
            {
                sb.Append(prefix).Append(group.Key.FluentId).Append(" =\n");
            }

            foreach (var attr in group.Where(p => p.Entry.AttributeName is not null)
                         .OrderBy(p => p.Entry.AttributeName, StringComparer.Ordinal))
            {
                string value = attr.Decision.Text.ReplaceLineEndings("\n").Trim();
                sb.Append("    .").Append(attr.Entry.AttributeName).Append(" =")
                  .Append(value.Contains('\n') ? "\n" + Indent(value) : " " + value)
                  .Append('\n');
            }

            sb.Append('\n');
        }

        return sb.ToString().TrimEnd() + "\n";
    }

    private static string FormatValue(string key, string text)
    {
        string value = text.ReplaceLineEndings("\n").Trim();
        return value.Contains('\n')
            ? key + " =\n" + Indent(value)
            : key + " = " + value;
    }

    private static string Indent(string value) =>
        string.Join('\n', value.Split('\n').Select(line => "    " + line));

    private static Dictionary<string, SourceInfo> ResolveSources(
        LocalizationDbContext db,
        List<TranslationDecisionEntity> decisions)
    {
        var result = new Dictionary<string, SourceInfo>(StringComparer.Ordinal);
        var repoCandidateIds = new List<long>();
        var proposalIds = new List<string>();
        foreach (string candidateId in decisions.Select(d => d.CandidateId).Distinct(StringComparer.Ordinal))
        {
            if (candidateId.StartsWith("repo:", StringComparison.Ordinal) && long.TryParse(candidateId["repo:".Length..], out long id))
                repoCandidateIds.Add(id);
            else
                proposalIds.Add(candidateId);
        }

        foreach (ServerTranslationCandidate candidate in db.ServerTranslationCandidates.AsNoTracking()
                     .Include(c => c.Repository)
                     .Where(c => repoCandidateIds.Contains(c.Id)))
        {
            string label = "сервер " + candidate.Repository.Name;
            string? url = candidate.Repository.GitUrl;
            result["repo:" + candidate.Id] = new SourceInfo(label, url, candidate.Repository.Name);
        }

        foreach (TranslationProposalEntity proposal in db.TranslationProposals.AsNoTracking()
                     .Where(p => proposalIds.Contains(p.ProposalId)))
        {
            string author = proposal.AuthorId;
            string label = ulong.TryParse(author, out ulong discordId) ? $"пропозиція <@{discordId}>" : "пропозиція користувача";
            result[proposal.ProposalId] = new SourceInfo(label, null, author);
        }

        return result;
    }

    private static void WriteSources(
        string outputRoot,
        Dictionary<string, int> counts,
        Dictionary<string, SourceInfo> sources,
        string locale)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"# Джерела перекладів ({locale})");
        sb.AppendLine();
        sb.AppendLine("Експорт містить лише затверджені переклади, актуальні для поточного англійського оригіналу.");
        sb.AppendLine("Частина текстів походить із відкритих українських локалізацій SS14 та пропозицій спільноти.");
        sb.AppendLine();
        if (counts.Count == 0)
        {
            sb.AppendLine("Джерел немає.");
        }
        else
        {
            sb.AppendLine("| Джерело | Посилання | Записів |");
            sb.AppendLine("|---|---|---|");
            foreach (string label in counts.Keys.OrderByDescending(k => counts[k]).ThenBy(k => k, StringComparer.Ordinal))
            {
                string? url = sources.Values.FirstOrDefault(s => s.Label == label)?.Url;
                sb.AppendLine($"| {label} | {url ?? "—"} | {counts[label]} |");
            }
        }

        Directory.CreateDirectory(outputRoot);
        File.WriteAllText(Path.Combine(outputRoot, "SOURCES.md"), sb.ToString(), new UTF8Encoding(false));
    }

    private sealed record SourceInfo(string Label, string? Url, string? Name);
}
