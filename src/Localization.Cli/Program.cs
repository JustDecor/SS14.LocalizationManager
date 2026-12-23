using System.Text;
using Localization.Core.Configuration;

namespace Localization.Cli;

public static class Program
{
    public static int Main(string[] args)
    {
        Console.OutputEncoding = new UTF8Encoding(false);
        // .env у корені репозиторію (у .gitignore): рядок підключення й інші змінні без ручного set.
        DotEnv.Load();
        return Run(args, Console.Out, Console.Error);
    }

    public static int Run(string[] args, TextWriter output, TextWriter error)
    {
        CommandLineArguments parsed = CommandLineArguments.Parse(args);
        if (parsed.Errors.Count > 0)
        {
            foreach (string message in parsed.Errors)
            {
                error.WriteLine(message);
            }

            PrintUsage(error);
            return ReportFormatting.ExitUsage;
        }

        if (parsed.Command is null || parsed.HasFlag("--help") || parsed.Command == "help")
        {
            PrintUsage(parsed.Command is null && !parsed.HasFlag("--help") ? error : output);
            return parsed.Command is null && !parsed.HasFlag("--help") ? ReportFormatting.ExitUsage : ReportFormatting.ExitOk;
        }

        switch (parsed.Command)
        {
            case "scan":
                return Commands.Scan(parsed, output, error);
            case "inspect":
                return Commands.Inspect(parsed, output, error);
            case "validate":
                return Commands.Validate(parsed, output, error);
            case "clean":
                return CleanCommand.Run(parsed, output, error);
            case "repos":
                return RepositoryCommands.Run(parsed, output, error);
            case "prototypes":
                return PrototypeCommands.Run(parsed, output, error);
            case "db":
                return DatabaseCommands.Run(parsed, output, error);
            case "export":
                return ExportCommand.Run(parsed, output, error);
            default:
                error.WriteLine($"Невідома команда: {parsed.Command}");
                PrintUsage(error);
                return ReportFormatting.ExitUsage;
        }
    }

    private static void PrintUsage(TextWriter writer)
    {
        writer.WriteLine("SS14 Localization Manager: FTL Reader");
        writer.WriteLine();
        writer.WriteLine("Команди:");
        writer.WriteLine("  localization scan <шлях> [--format text|json] [--output <файл>] [--summary-only] [--only <шлях>] [--verbose]");
        writer.WriteLine("  localization inspect <шлях> --id <FluentId>");
        writer.WriteLine("  localization validate <переклад> --against <en-US> [--format text|json] [--output <файл>] [--verbose]");
        writer.WriteLine("  localization clean <шлях> [--mode comment|remove] [--categories syntax,duplicates,validation,unmatched|all] [--quick] [--against <en-US>] [--apply] [--output-dir <каталог>] [--backup-dir <каталог>] [--no-backup] [--format text|json] [--output <файл>] [--verbose]");
        writer.WriteLine("  localization repos compare --config <repositories.json> [--workdir <каталог>] [--source <назва>]... [--format text|json] [--output <файл>] [--details]");
        writer.WriteLine("  localization repos import --config <repositories.json> [--connection <рядок>] [--workdir <каталог>] [--source <назва>]... [--migrate]");
        writer.WriteLine("  localization prototypes <каталог Prototypes> [--against <каталог локалі>] [--export <файл.ftl>] [--format text|json] [--output <файл>]");
        writer.WriteLine("  localization db <migrate|summary|queue|candidates> [--connection <рядок>] (див. docs/database.md)");
        writer.WriteLine("  localization export <каталог> [--lang uk-UA] [--connection <рядок>]");
        writer.WriteLine();
        writer.WriteLine("Коди завершення: 0 успіх; 1 завершено з помилками; 2 помилка використання; 3 збій.");
    }
}
