using System.Text.Json;
using System.Text.RegularExpressions;

namespace Localization.RepositoryScanner.Configuration;

/// <summary>Одне Git-джерело. Усі значення задаються конфігурацією, а не кодом.</summary>
public sealed record RepositorySource
{
    /// <summary>Унікальна коротка назва; також ім'я каталогу локальної копії.</summary>
    public string Name { get; init; } = string.Empty;

    public string GitUrl { get; init; } = string.Empty;

    public string Branch { get; init; } = "master";

    /// <summary>Шлях до локалі всередині репозиторію, напр. <c>Resources/Locale/uk-UA</c>.</summary>
    public string LocalePath { get; init; } = string.Empty;

    /// <summary>
    /// Необов'язковий шлях до YAML-прототипів (напр. <c>Resources/Prototypes</c>). Якщо задано — прототипи
    /// перетворюються на стандартні FTL-ключі (головне джерело) і зіставляються як кандидати (інші джерела).
    /// </summary>
    public string? PrototypesPath { get; init; }

    public bool Enabled { get; init; } = true;

    public string? Notes { get; init; }
}

/// <summary>Конфігурація: головне англійське джерело та джерела кандидатів перекладу.</summary>
public sealed record RepositoryConfig
{
    public RepositorySource Main { get; init; } = new();

    public IReadOnlyList<RepositorySource> Sources { get; init; } = Array.Empty<RepositorySource>();
}

public static class RepositoryConfigLoader
{
    private static readonly Regex NamePattern = new("^[A-Za-z0-9][A-Za-z0-9._-]*$", RegexOptions.Compiled);
    private static readonly Regex BranchPattern = new("^[A-Za-z0-9][A-Za-z0-9._/-]*$", RegexOptions.Compiled);

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    public static RepositoryConfig Load(string path)
    {
        string json = File.ReadAllText(path);
        return Parse(json);
    }

    public static RepositoryConfig Parse(string json)
    {
        RepositoryConfig? config;
        try
        {
            config = JsonSerializer.Deserialize<RepositoryConfig>(json, Options);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("Некоректний JSON конфігурації репозиторіїв: " + ex.Message, ex);
        }

        if (config is null)
        {
            throw new InvalidDataException("Конфігурація репозиторіїв порожня.");
        }

        IReadOnlyList<string> problems = Validate(config);
        if (problems.Count > 0)
        {
            throw new InvalidDataException("Конфігурація репозиторіїв некоректна:\n- " + string.Join("\n- ", problems));
        }

        return config;
    }

    /// <summary>Повертає список проблем; порожній список означає, що конфігурація коректна.</summary>
    public static IReadOnlyList<string> Validate(RepositoryConfig config)
    {
        var problems = new List<string>();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        ValidateSource(config.Main, "main", problems, names);
        for (int i = 0; i < config.Sources.Count; i++)
        {
            ValidateSource(config.Sources[i], $"sources[{i}]", problems, names);
        }

        return problems;
    }

    private static void ValidateSource(RepositorySource source, string label, List<string> problems, HashSet<string> names)
    {
        if (source is null)
        {
            problems.Add($"{label}: джерело не задано.");
            return;
        }

        if (!NamePattern.IsMatch(source.Name))
        {
            problems.Add($"{label}: назва '{source.Name}' має містити лише літери, цифри, '.', '_' або '-' і починатися з літери/цифри.");
        }
        else if (!names.Add(source.Name))
        {
            problems.Add($"{label}: назва '{source.Name}' повторюється (має бути унікальною без урахування регістру).");
        }

        // Лише http(s): виключає file://, ext:: та URL, що починаються з '-' (ін'єкція аргументів git).
        bool urlOk = Uri.TryCreate(source.GitUrl, UriKind.Absolute, out Uri? uri)
            && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp);
        if (!urlOk)
        {
            problems.Add($"{label}: gitUrl '{source.GitUrl}' має бути абсолютним http(s) URL.");
        }

        if (!BranchPattern.IsMatch(source.Branch) || source.Branch.Contains(".."))
        {
            problems.Add($"{label}: гілка '{source.Branch}' некоректна.");
        }

        ValidateRelativePath(source.LocalePath, "localePath", label, problems, required: true);
        if (!string.IsNullOrWhiteSpace(source.PrototypesPath))
        {
            ValidateRelativePath(source.PrototypesPath, "prototypesPath", label, problems, required: false);
        }
    }

    private static void ValidateRelativePath(string path, string field, string label, List<string> problems, bool required)
    {
        string normalized = (path ?? string.Empty).Replace('\\', '/');
        bool ok = normalized.Length > 0
            && !normalized.StartsWith('/')
            && !normalized.StartsWith('-')
            && !normalized.Contains(':')
            && !normalized.Split('/').Any(part => part == "..");
        if (!ok)
        {
            string kind = required ? "має бути відносним шляхом" : "має бути відносним шляхом або порожнім";
            problems.Add($"{label}: {field} '{path}' {kind} усередині репозиторію без '..'.");
        }
    }
}
