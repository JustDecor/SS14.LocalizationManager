using System.Globalization;
using System.Text;
using Localization.Database;
using Localization.Database.Queries;
using Microsoft.EntityFrameworkCore;

namespace Localization.Cli;

internal static class DatabaseCommands
{
    private const string Usage =
        "Використання: localization db <migrate|summary|queue|candidates> [--connection <рядок>]\n"
        + "  db migrate\n"
        + "  db summary\n"
        + "  db queue --kind untranslated|candidates [--skip N] [--take N] [--tag <тег>]\n"
        + "  db candidates --key <EntryKey>\n"
        + $"Рядок підключення береться з --connection або зі змінної середовища {LocalizationDbContextFactory.ConnectionStringVariable} (краще змінна: пароль не потрапляє в історію команд).";

    /// <summary>Відкриває контекст за рядком підключення; null, якщо рядок не задано (повідомлення вже виведено).</summary>
    public static LocalizationDbContext? OpenContext(CommandLineArguments args, TextWriter error)
    {
        string? connectionString = args.GetValue("--connection")
            ?? Environment.GetEnvironmentVariable(LocalizationDbContextFactory.ConnectionStringVariable);
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            error.WriteLine($"Не задано рядок підключення: --connection або змінна {LocalizationDbContextFactory.ConnectionStringVariable}.");
            return null;
        }

        return new LocalizationDbContext(new DbContextOptionsBuilder<LocalizationDbContext>().UseNpgsql(connectionString).Options);
    }

    public static int Run(CommandLineArguments args, TextWriter output, TextWriter error)
    {
        string? verb = args.Positionals.Count == 1 ? args.Positionals[0] : null;
        if (verb is not ("migrate" or "summary" or "queue" or "candidates"))
        {
            error.WriteLine(Usage);
            return ReportFormatting.ExitUsage;
        }

        QueueKind kind = QueueKind.Untranslated;
        int skip = 0;
        int take = 50;
        string? key = args.GetValue("--key");
        if (verb == "queue")
        {
            string? kindText = args.GetValue("--kind");
            if (kindText is "untranslated")
            {
                kind = QueueKind.Untranslated;
            }
            else if (kindText is "candidates")
            {
                kind = QueueKind.CandidatesAvailable;
            }
            else
            {
                error.WriteLine("Для 'db queue' потрібен --kind untranslated|candidates.");
                return ReportFormatting.ExitUsage;
            }

            if (!TryReadInt(args, "--skip", 0, out skip, allowZero: true) || !TryReadInt(args, "--take", 50, out take, allowZero: false))
            {
                error.WriteLine("--skip має бути цілим числом >= 0, --take — цілим числом > 0.");
                return ReportFormatting.ExitUsage;
            }
        }

        if (verb == "candidates" && string.IsNullOrWhiteSpace(key))
        {
            error.WriteLine("Для 'db candidates' потрібен --key <EntryKey>.");
            return ReportFormatting.ExitUsage;
        }

        using LocalizationDbContext? db = OpenContext(args, error);
        if (db is null)
        {
            return ReportFormatting.ExitUsage;
        }

        try
        {
            switch (verb)
            {
                case "migrate":
                    if (!db.Database.GetMigrations().Any())
                    {
                        error.WriteLine("У збірці немає міграцій. Згенеруйте InitialCreate (див. docs/database.md).");
                        return ReportFormatting.ExitFailed;
                    }

                    db.Database.Migrate();
                    output.WriteLine("Міграції застосовано.");
                    return ReportFormatting.ExitOk;

                case "summary":
                    output.Write(FormatSummary(CatalogQueries.GetSummaryAsync(db).GetAwaiter().GetResult()));
                    return ReportFormatting.ExitOk;

                case "queue":
                    IReadOnlyList<QueueItem> page = CatalogQueries
                        .GetQueuePageAsync(db, kind, skip, take, args.GetValue("--tag"))
                        .GetAwaiter().GetResult();
                    foreach (QueueItem item in page)
                    {
                        output.WriteLine(
                            $"{item.EntryKey}\tusable={item.UsableCandidates}\tdistinct={item.DistinctUsableTexts}\t{Shorten(item.SourceText)}");
                    }

                    output.WriteLine($"-- {page.Count} row(s), skip {skip}, take {take}");
                    return ReportFormatting.ExitOk;

                default:
                    IReadOnlyList<CandidateGroup> groups = CatalogQueries.GetCandidateGroupsAsync(db, key!).GetAwaiter().GetResult();
                    foreach (CandidateGroup group in groups)
                    {
                        output.WriteLine(
                            $"[{group.Quality}] {string.Join(", ", group.Repositories)}{(group.IsStale ? "  (STALE: English source changed)" : string.Empty)}");
                        output.WriteLine($"    {Shorten(group.Text)}");
                    }

                    output.WriteLine($"-- {groups.Count} distinct text(s)");
                    return ReportFormatting.ExitOk;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            error.WriteLine("Помилка бази даних: " + ex.Message);
            return ReportFormatting.ExitFailed;
        }
    }

    public static string FormatSummary(CatalogSummary s)
    {
        var sb = new StringBuilder();
        sb.AppendLine("CATALOG SUMMARY (candidates only, not approved translations)");
        sb.AppendLine($"  Current entries:              {Num(s.TotalEntries)}");
        sb.AppendLine($"  With >=1 usable candidate:    {Num(s.WithUsableCandidate)}");
        sb.AppendLine($"  Only non-usable candidates:   {Num(s.OnlyNonUsableCandidates)}");
        sb.AppendLine($"  Without any candidate:        {Num(s.WithoutAnyCandidate)}");
        sb.AppendLine($"  Usable candidates (rows):     {Num(s.UsableCandidates)}");
        sb.AppendLine($"  Stale candidates:             {Num(s.StaleCandidates)}");
        return sb.ToString();
    }

    private static bool TryReadInt(CommandLineArguments args, string name, int defaultValue, out int value, bool allowZero)
    {
        string? text = args.GetValue(name);
        if (text is null)
        {
            value = defaultValue;
            return true;
        }

        bool ok = int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value);
        return ok && (allowZero || value > 0);
    }

    private static string Shorten(string text)
    {
        string line = text.Replace("\r", string.Empty, StringComparison.Ordinal).Replace('\n', ' ');
        return line.Length <= 100 ? line : line[..100] + "…";
    }

    private static string Num(int value) => value.ToString("N0", CultureInfo.InvariantCulture);
}
