using System.Text;
using Localization.FtlCleaner;

namespace Localization.Cli;

/// <summary>
/// <c>localization clean</c>: локально коментує або видаляє записи, що спричиняють помилки FTL.
/// За замовчуванням — dry-run; запис лише з <c>--apply</c>.
/// </summary>
internal static class CleanCommand
{
    private const string Usage =
        "Використання: localization clean <шлях> [--mode comment|remove] [--categories syntax,duplicates,validation,unmatched|all] "
        + "[--quick] [--against <en-US>] [--apply] [--output-dir <каталог>] [--backup-dir <каталог>] [--no-backup] "
        + "[--format text|json] [--output <файл звіту>] [--verbose]";

    public static int Run(CommandLineArguments args, TextWriter output, TextWriter error)
    {
        if (args.Positionals.Count != 1)
        {
            error.WriteLine(Usage);
            return ReportFormatting.ExitUsage;
        }

        string format = args.GetValue("--format") ?? "text";
        if (format != "text" && format != "json")
        {
            error.WriteLine($"Невідомий формат '{format}'. Допустимо: text, json.");
            return ReportFormatting.ExitUsage;
        }

        bool quick = args.HasFlag("--quick");
        string modeText = args.GetValue("--mode") ?? (quick ? "remove" : "comment");
        CleanMode mode;
        switch (modeText.ToLowerInvariant())
        {
            case "comment":
                mode = CleanMode.Comment;
                break;
            case "remove":
                mode = CleanMode.Remove;
                break;
            default:
                error.WriteLine($"Невідомий режим '{modeText}'. Допустимо: comment, remove.");
                return ReportFormatting.ExitUsage;
        }

        string? against = args.GetValue("--against");
        string? categoriesText = args.GetValue("--categories");
        CleanCategories categories;
        if (categoriesText is null)
        {
            // --quick або вказаний оригінал вмикають усі категорії одразу.
            categories = quick || against is not null ? CleanCategories.All : CleanCategories.Default;
        }
        else if (!TryParseCategories(categoriesText, out categories, out string? categoryError))
        {
            error.WriteLine(categoryError);
            return ReportFormatting.ExitUsage;
        }

        bool needsReference = categories.HasFlag(CleanCategories.Validation) || categories.HasFlag(CleanCategories.Unmatched);
        if (needsReference && string.IsNullOrWhiteSpace(against))
        {
            error.WriteLine("Для категорій validation і unmatched потрібен --against <шлях до en-US>.");
            return ReportFormatting.ExitUsage;
        }

        if (against is not null && !needsReference)
        {
            error.WriteLine("--against має сенс лише разом із категоріями validation або unmatched (додайте їх до --categories).");
            return ReportFormatting.ExitUsage;
        }

        if (quick && string.IsNullOrWhiteSpace(against))
        {
            error.WriteLine("Для --quick потрібен --against <шлях до en-US>.");
            return ReportFormatting.ExitUsage;
        }

        bool apply = args.HasFlag("--apply");
        string? outputDir = args.GetValue("--output-dir");
        string? backupDir = args.GetValue("--backup-dir");
        bool noBackup = args.HasFlag("--no-backup");
        if (outputDir is not null && (backupDir is not null || noBackup))
        {
            error.WriteLine("--output-dir не змінює вихідні файли, тому --backup-dir і --no-backup з ним не поєднуються.");
            return ReportFormatting.ExitUsage;
        }

        if (backupDir is not null && noBackup)
        {
            error.WriteLine("--backup-dir і --no-backup взаємовиключні.");
            return ReportFormatting.ExitUsage;
        }

        if (outputDir is not null && !apply)
        {
            error.WriteLine("--output-dir має сенс лише з --apply (без нього виконується dry-run і нічого не пишеться).");
            return ReportFormatting.ExitUsage;
        }

        var options = new CleanerOptions
        {
            Mode = mode,
            Categories = categories,
            ReferencePath = against,
            Apply = apply,
            OutputDirectory = outputDir,
            BackupDirectory = backupDir,
            CreateBackup = !noBackup,
        };

        CleanReport report;
        try
        {
            report = new FtlFileCleaner().Clean(args.Positionals[0], options);
        }
        catch (ArgumentException ex)
        {
            error.WriteLine(ex.Message);
            return ReportFormatting.ExitUsage;
        }

        string content = format == "json"
            ? ReportFormatting.ToJson(report)
            : CleanReportFormatter.Format(report, args.HasFlag("--verbose"));

        string? reportPath = args.GetValue("--output");
        if (reportPath is null)
        {
            output.Write(content);
        }
        else
        {
            File.WriteAllText(reportPath, content, new UTF8Encoding(false));
            output.WriteLine($"Report written to {reportPath}");
        }

        if (report.Failed)
        {
            return ReportFormatting.ExitFailed;
        }

        bool hasErrors = report.Diagnostics.Any(d => d.Severity == Localization.Core.Enums.DiagnosticSeverity.Error);
        if (report.Applied)
        {
            return hasErrors || report.FilesSkipped > 0 ? ReportFormatting.ExitCompletedWithErrors : ReportFormatting.ExitOk;
        }

        // Dry-run: знайдені проблеми = код 1 (зручно для CI-перевірок).
        return report.BlockCount > 0 || hasErrors ? ReportFormatting.ExitCompletedWithErrors : ReportFormatting.ExitOk;
    }

    private static bool TryParseCategories(string text, out CleanCategories categories, out string? error)
    {
        categories = CleanCategories.None;
        error = null;
        foreach (string part in text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            switch (part.ToLowerInvariant())
            {
                case "syntax":
                    categories |= CleanCategories.Syntax;
                    break;
                case "duplicates":
                    categories |= CleanCategories.Duplicates;
                    break;
                case "validation":
                    categories |= CleanCategories.Validation;
                    break;
                case "unmatched":
                    categories |= CleanCategories.Unmatched;
                    break;
                case "all":
                    categories |= CleanCategories.All;
                    break;
                default:
                    error = $"Невідома категорія '{part}'. Допустимо: syntax, duplicates, validation, unmatched, all.";
                    return false;
            }
        }

        if (categories == CleanCategories.None)
        {
            error = "Не вказано жодної категорії (--categories syntax,duplicates,validation).";
            return false;
        }

        return true;
    }
}
