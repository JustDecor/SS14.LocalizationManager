using System.Text;

namespace Localization.Core.Configuration;

/// <summary>Один рядок файлу <c>.env</c>.</summary>
public readonly record struct EnvEntry(string Key, string Value, int Line);

/// <summary>Результат завантаження файлу <c>.env</c>. Значення навмисно не зберігаються.</summary>
public sealed record DotEnvResult(string? Path, int Loaded, int Skipped, IReadOnlyList<string> Warnings)
{
    public static readonly DotEnvResult None = new(null, 0, 0, Array.Empty<string>());
}

/// <summary>
/// Мінімальний завантажувач файлу <c>.env</c> без зовнішніх пакетів.
/// Формат: <c>KEY=value</c>, рядки з <c>#</c> — коментарі, лапки навколо значення знімаються,
/// префікс <c>export</c> дозволений. Уже задані змінні середовища мають приоритет і не перезаписуються.
/// Файл шукається в поточному каталозі, потім у батьківських (до 12 рівнів);
/// шлях можна задати змінною <c>LOCALIZATION_ENV_FILE</c>.
/// </summary>
public static class DotEnv
{
    public const string PathVariable = "LOCALIZATION_ENV_FILE";

    /// <summary>Завантажує <c>.env</c>, починаючи з <paramref name="startDirectory"/> (за замовчуванням — поточний каталог).</summary>
    public static DotEnvResult Load(string? startDirectory = null)
    {
        string? path = FindFile(startDirectory ?? Directory.GetCurrentDirectory());
        if (path is null)
            return DotEnvResult.None;

        string text;
        try
        {
            text = File.ReadAllText(path, Encoding.UTF8);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new DotEnvResult(path, 0, 0, new[] { $"не вдалося прочитати файл: {ex.Message}" });
        }

        return Apply(text, path);
    }

    /// <summary>Шлях до файлу <c>.env</c>: зі змінної середовища або найближчий угору від <paramref name="startDirectory"/>.</summary>
    public static string? FindFile(string startDirectory)
    {
        string? explicitPath = Environment.GetEnvironmentVariable(PathVariable);
        if (!string.IsNullOrWhiteSpace(explicitPath))
        {
            string full = Path.GetFullPath(explicitPath.Trim());
            return File.Exists(full) ? full : null;
        }

        DirectoryInfo? directory;
        try
        {
            directory = new DirectoryInfo(Path.GetFullPath(startDirectory));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }

        for (int depth = 0; directory is not null && depth < 12; depth++, directory = directory.Parent)
        {
            string candidate = Path.Combine(directory.FullName, ".env");
            if (File.Exists(candidate))
                return candidate;
        }

        return null;
    }

    /// <summary>Розбирає текст файлу. Невірні рядки потрапляють у <see cref="DotEnvResult.Warnings"/>.</summary>
    public static IReadOnlyList<EnvEntry> Parse(string text, out IReadOnlyList<string> warnings)
    {
        var entries = new List<EnvEntry>();
        var problems = new List<string>();
        string[] lines = text.Split('\n');

        for (int index = 0; index < lines.Length; index++)
        {
            int number = index + 1;
            string line = lines[index].Trim().TrimEnd('\r').Trim();
            if (line.Length == 0 || line[0] == '#')
                continue;

            if (line.StartsWith("export ", StringComparison.Ordinal))
                line = line[7..].TrimStart();

            int separator = line.IndexOf('=');
            if (separator <= 0)
            {
                problems.Add($"рядок {number}: немає '=' — пропущено");
                continue;
            }

            string key = line[..separator].Trim();
            string value = line[(separator + 1)..].Trim();
            if (key.Length == 0 || !IsValidKey(key))
            {
                problems.Add($"рядок {number}: некоректна назва змінної — пропущено");
                continue;
            }

            if (value.Length >= 2 && (value[0] == '"' || value[0] == '\'') && value[^1] == value[0])
                value = value[1..^1];

            entries.Add(new EnvEntry(key, value, number));
        }

        warnings = problems;
        return entries;
    }

    /// <summary>Застосовує вже розібраний текст: задані змінні не перезаписуються.</summary>
    public static DotEnvResult Apply(string text, string? path = null)
    {
        IReadOnlyList<EnvEntry> entries = Parse(text, out IReadOnlyList<string> warnings);
        int loaded = 0;
        int skipped = 0;

        foreach (EnvEntry entry in entries)
        {
            bool exists = !string.IsNullOrEmpty(Environment.GetEnvironmentVariable(entry.Key));
            if (exists)
            {
                skipped++;
                continue;
            }

            Environment.SetEnvironmentVariable(entry.Key, entry.Value);
            loaded++;
        }

        return new DotEnvResult(path, loaded, skipped, warnings);
    }

    private static bool IsValidKey(string key)
    {
        foreach (char c in key)
        {
            if (!char.IsAsciiLetterOrDigit(c) && c != '_')
                return false;
        }

        return !char.IsAsciiDigit(key[0]);
    }
}
