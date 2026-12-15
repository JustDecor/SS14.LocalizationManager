using Localization.RepositoryScanner.Configuration;
using Localization.RepositoryScanner.Git;

namespace Localization.RepositoryScanner.Tests;

/// <summary>Тимчасова структура «клонів»: &lt;root&gt;/&lt;name&gt;/&lt;localePath&gt;/*.ftl.</summary>
internal sealed class TempRepos : IDisposable
{
    public TempRepos()
    {
        Root = Path.Combine(Path.GetTempPath(), "ss14loc-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Root);
    }

    public string Root { get; }

    public void AddLocale(string name, string localePath, string fileName, string ftl)
    {
        string dir = Path.Combine(Root, name, localePath.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, fileName), ftl.Replace("\r\n", "\n"));
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(Root, recursive: true);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}

/// <summary>Підміна git: повертає вже підготовлені каталоги, а для вказаних назв кидає помилку.</summary>
internal sealed class FakeSyncer : IRepositorySyncer
{
    private readonly string _root;
    private readonly HashSet<string> _failing;

    public FakeSyncer(string root, params string[] failing)
    {
        _root = root;
        _failing = new HashSet<string>(failing, StringComparer.OrdinalIgnoreCase);
    }

    public List<string> Synced { get; } = new();

    public Task<RepositorySyncResult> SyncAsync(RepositorySource source, string workDirectory, CancellationToken cancellationToken)
    {
        Synced.Add(source.Name);
        if (_failing.Contains(source.Name))
        {
            throw new GitCommandException("мережа недоступна");
        }

        return Task.FromResult(new RepositorySyncResult(Path.Combine(_root, source.Name), "commit-" + source.Name));
    }
}
