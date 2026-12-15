using Localization.Core.Enums;
using Localization.Database;
using Localization.RepositoryScanner.Configuration;
using Localization.RepositoryScanner.Git;
using Localization.RepositoryScanner.Scanning;
using Microsoft.EntityFrameworkCore;

namespace Localization.Cli;

/// <summary>
/// <c>repos import</c>: те саме сканування, що й <c>repos compare</c>, але результат зберігається в PostgreSQL
/// (джерела, історія сканувань, англійські записи з ревізіями, кандидати). Не затверджує жодних перекладів.
/// </summary>
internal static class RepositoryImportCommand
{
    public const string Usage =
        "Використання: localization repos import --config <repositories.json> [--connection <рядок>] [--workdir <каталог>] [--source <назва>]... [--migrate]";

    public static int Run(CommandLineArguments args, TextWriter output, TextWriter error)
    {
        if (string.IsNullOrWhiteSpace(args.GetValue("--config")))
        {
            error.WriteLine(Usage);
            return ReportFormatting.ExitUsage;
        }

        RepositoryConfig config;
        try
        {
            config = RepositoryConfigLoader.Load(args.GetValue("--config")!);
        }
        catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException)
        {
            error.WriteLine(ex.Message);
            return ReportFormatting.ExitFailed;
        }

        using LocalizationDbContext? db = DatabaseCommands.OpenContext(args, error);
        if (db is null)
        {
            return ReportFormatting.ExitUsage;
        }

        string workDirectory = args.GetValue("--workdir") ?? Path.Combine(Directory.GetCurrentDirectory(), "work", "repos");

        try
        {
            if (args.HasFlag("--migrate"))
            {
                if (!db.Database.GetMigrations().Any())
                {
                    error.WriteLine("У збірці немає міграцій. Згенеруйте InitialCreate (див. docs/database.md).");
                    return ReportFormatting.ExitFailed;
                }

                db.Database.Migrate();
            }

            var bridge = new ScanImportBridge(db);
            var options = new ScanRunOptions
            {
                OnlySources = args.GetValues("--source").ToList(),
                OnSourceScanned = bridge.HandleAsync,
            };
            var service = new RepositoryScanService(new GitClient());
            RepositoryScanReport report = service.RunAsync(config, workDirectory, options, CancellationToken.None).GetAwaiter().GetResult();

            output.WriteLine("REPOSITORY IMPORT " + report.Status switch
            {
                ScanStatus.Completed => "COMPLETE",
                ScanStatus.CompletedWithErrors => "COMPLETED WITH ERRORS",
                _ => "FAILED",
            });
            foreach (string line in bridge.Log)
            {
                output.WriteLine(line);
            }

            return report.Status switch
            {
                ScanStatus.Completed => ReportFormatting.ExitOk,
                ScanStatus.CompletedWithErrors => ReportFormatting.ExitCompletedWithErrors,
                _ => ReportFormatting.ExitFailed,
            };
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            error.WriteLine("Імпорт перервано: " + ex.Message);
            return ReportFormatting.ExitFailed;
        }
    }
}
