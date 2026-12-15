namespace Localization.Cli;

/// <summary>
/// Мінімальний розбір аргументів: <c>команда [шляхи] [--опція значення | --опція=значення] [--прапорець]</c>.
/// Навмисно без зовнішніх пакетів.
/// </summary>
public sealed class CommandLineArguments
{
    private static readonly HashSet<string> ValueOptions = new(StringComparer.Ordinal)
    {
        "--format", "--output", "--id", "--against", "--only", "--config", "--workdir", "--source",
        "--connection", "--kind", "--skip", "--take", "--tag", "--key",
        "--mode", "--categories", "--output-dir", "--backup-dir", "--export",
        "--textures", "--icon",
    };

    private static readonly HashSet<string> FlagOptions = new(StringComparer.Ordinal)
    {
        "--summary-only", "--verbose", "--help", "--details", "--migrate",
        "--apply", "--no-backup",
    };

    private readonly Dictionary<string, List<string>> _values = new(StringComparer.Ordinal);
    private readonly HashSet<string> _flags = new(StringComparer.Ordinal);

    public string? Command { get; private set; }

    public List<string> Positionals { get; } = new();

    public List<string> Errors { get; } = new();

    public bool HasFlag(string name) => _flags.Contains(name);

    public string? GetValue(string name) =>
        _values.TryGetValue(name, out List<string>? list) && list.Count > 0 ? list[list.Count - 1] : null;

    public IReadOnlyList<string> GetValues(string name) =>
        _values.TryGetValue(name, out List<string>? list) ? list : new List<string>();

    public static CommandLineArguments Parse(IReadOnlyList<string> args)
    {
        var result = new CommandLineArguments();
        for (int i = 0; i < args.Count; i++)
        {
            string arg = args[i];
            if (!arg.StartsWith("--", StringComparison.Ordinal))
            {
                if (result.Command is null)
                {
                    result.Command = arg;
                }
                else
                {
                    result.Positionals.Add(arg);
                }

                continue;
            }

            string name = arg;
            string? inlineValue = null;
            int equals = arg.IndexOf('=');
            if (equals > 0)
            {
                name = arg.Substring(0, equals);
                inlineValue = arg.Substring(equals + 1);
            }

            if (FlagOptions.Contains(name))
            {
                result._flags.Add(name);
            }
            else if (ValueOptions.Contains(name))
            {
                string? value = inlineValue;
                if (value is null)
                {
                    if (i + 1 < args.Count)
                    {
                        value = args[++i];
                    }
                    else
                    {
                        result.Errors.Add($"Опція {name} потребує значення.");
                        continue;
                    }
                }

                if (!result._values.TryGetValue(name, out List<string>? list))
                {
                    list = new List<string>();
                    result._values[name] = list;
                }

                list.Add(value);
            }
            else
            {
                result.Errors.Add($"Невідома опція: {name}");
            }
        }

        return result;
    }
}
