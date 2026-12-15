using System.Diagnostics;
using System.Text;
using Localization.RepositoryScanner.Configuration;

namespace Localization.RepositoryScanner.Git;

/// <summary>Результат синхронізації: де лежить копія та який commit у ній.</summary>
public sealed record RepositorySyncResult(string CheckoutPath, string CommitHash);

public interface IRepositorySyncer
{
    /// <summary>Клонує або оновлює локальну копію джерела в <paramref name="workDirectory"/>/<c>Name</c>.</summary>
    Task<RepositorySyncResult> SyncAsync(RepositorySource source, string workDirectory, CancellationToken cancellationToken);
}

public sealed class GitCommandException : Exception
{
    public GitCommandException(string message) : base(message)
    {
    }
}

/// <summary>
/// Синхронізація через Git CLI.
/// Використовується shallow + partial clone без checkout і не-cone sparse-checkout: на диску лише каталог локалі.
/// Аргументи передаються списком (без оболонки), термінальні запити облікових даних вимкнені.
/// </summary>
public sealed class GitClient : IRepositorySyncer
{
    private static readonly TimeSpan CommandTimeout = TimeSpan.FromMinutes(15);
    private readonly string _gitExecutable;

    public GitClient(string gitExecutable = "git")
    {
        _gitExecutable = gitExecutable;
    }

    public async Task<RepositorySyncResult> SyncAsync(RepositorySource source, string workDirectory, CancellationToken cancellationToken)
    {
        string sparsePath = source.LocalePath.Replace('\\', '/').Trim('/');
        string checkout = Path.GetFullPath(Path.Combine(workDirectory, source.Name));
        Directory.CreateDirectory(workDirectory);

        if (!Directory.Exists(Path.Combine(checkout, ".git")))
        {
            await RunAsync(workDirectory,
                new[]
                {
                    "clone", "--depth", "1", "--filter=blob:none", "--no-checkout",
                    "--branch", source.Branch, "--", source.GitUrl, checkout,
                },
                cancellationToken);
        }
        else
        {
            await RunAsync(checkout, new[] { "remote", "set-url", "origin", source.GitUrl }, cancellationToken);
        }

        // Не-cone режим: на диск потрапляють лише каталог локалі (і, якщо задано, каталог прототипів).
        // У cone-режимі Git завжди розгортає і всі файли кореня репозиторію (README, .sln тощо).
        // Підмодулі (RobustToolbox) не ініціалізуються.
        var sparsePatterns = new List<string> { "/" + sparsePath + "/" };
        if (!string.IsNullOrWhiteSpace(source.PrototypesPath))
        {
            string prototypesPath = source.PrototypesPath.Replace('\\', '/').Trim('/');
            if (prototypesPath.Length > 0)
                sparsePatterns.Add("/" + prototypesPath + "/");
        }

        var sparseArgs = new List<string> { "sparse-checkout", "set", "--no-cone", "--" };
        sparseArgs.AddRange(sparsePatterns);
        await RunAsync(checkout, sparseArgs, cancellationToken);
        await RunAsync(checkout, new[] { "fetch", "--depth", "1", "origin", source.Branch }, cancellationToken);
        await RunAsync(checkout, new[] { "reset", "--hard", "FETCH_HEAD" }, cancellationToken);
        string commit = (await RunAsync(checkout, new[] { "rev-parse", "HEAD" }, cancellationToken)).Trim();
        return new RepositorySyncResult(checkout, commit);
    }

    private async Task<string> RunAsync(string workingDirectory, IReadOnlyList<string> arguments, CancellationToken cancellationToken)
    {
        var startInfo = new ProcessStartInfo(_gitExecutable)
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };

        startInfo.ArgumentList.Add("-c");
        startInfo.ArgumentList.Add("core.longpaths=true");
        startInfo.ArgumentList.Add("-c");
        startInfo.ArgumentList.Add("core.autocrlf=false");
        foreach (string argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        startInfo.Environment["GIT_TERMINAL_PROMPT"] = "0";

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(CommandTimeout);

        using var process = new Process { StartInfo = startInfo };
        try
        {
            process.Start();
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            throw new GitCommandException($"Не вдалося запустити '{_gitExecutable}': {ex.Message}. Переконайтеся, що Git встановлено й доступний у PATH.");
        }

        Task<string> stdout = process.StandardOutput.ReadToEndAsync(timeout.Token);
        Task<string> stderr = process.StandardError.ReadToEndAsync(timeout.Token);
        try
        {
            await process.WaitForExitAsync(timeout.Token);
            string output = await stdout;
            string errors = await stderr;
            if (process.ExitCode != 0)
            {
                throw new GitCommandException(
                    $"git {string.Join(' ', arguments.Take(2))} завершився з кодом {process.ExitCode}: {errors.Trim()}");
            }

            return output;
        }
        catch (OperationCanceledException)
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException)
            {
            }

            throw;
        }
    }
}
