using System.Collections.Concurrent;
using Localization.RepositoryScanner.Prototypes;

namespace Localization.DiscordBot.Services;

public sealed record EntryIcon(string FileName, byte[] Bytes);

/// <summary>
/// Іконка прототипу для картки голосування. Каталог прототипів і текстур читається один раз (ліниво),
/// Помилка чи відсутній шлях не зупиняють бота: картка просто публікується без іконки.
/// </summary>
public sealed class EntryIconProvider
{
    public const int MaxIconBytes = 2 * 1024 * 1024;

    private readonly Lazy<PrototypeIconCatalog?> _catalog;
    private readonly string? _resourcesPath;
    private readonly ConcurrentDictionary<string, byte> _missingKeys = new(StringComparer.Ordinal);
    private int _logged;

    public EntryIconProvider(string? resourcesPath)
    {
        _resourcesPath = resourcesPath;
        _catalog = new Lazy<PrototypeIconCatalog?>(LoadCatalog, LazyThreadSafetyMode.ExecutionAndPublication);
    }

    public bool IsConfigured => !string.IsNullOrWhiteSpace(_resourcesPath);

    public EntryIcon? Get(string? entryKey)
    {
        if (!IsConfigured || string.IsNullOrWhiteSpace(entryKey))
        {
            return null;
        }

        PrototypeIconCatalog? catalog = _catalog.Value;
        if (catalog is null)
        {
            return null;
        }

        PrototypeIcon? icon = catalog.ResolveForEntryKey(entryKey);
        if (icon is null)
        {
            if (_missingKeys.TryAdd(entryKey, 0) && _missingKeys.Count <= 10)
            {
                Console.Error.WriteLine(
                    $"[bot] Іконки прототипів: не знайдено іконку для '{entryKey}'. "
                    + "Перевірте, що GAME_RESOURCES_PATH містить Prototypes і Textures (усі .rsi, не лише частину).");
            }

            return null;
        }

        if (icon.Bytes is { Length: > 0 } bytes)
        {
            return bytes.Length <= MaxIconBytes ? new EntryIcon(icon.FileName, PngIconScaler.Upscale(bytes)) : null;
        }

        try
        {
            var info = new FileInfo(icon.FullPath);
            if (!info.Exists || info.Length <= 0 || info.Length > MaxIconBytes)
            {
                return null;
            }

            return new EntryIcon(icon.FileName, PngIconScaler.Upscale(File.ReadAllBytes(icon.FullPath)));
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
        {
            LogOnce($"не вдалося прочитати іконку {icon.FullPath}: {ex.Message}");
            return null;
        }
    }

    private PrototypeIconCatalog? LoadCatalog()
    {
        if (!PrototypeIconCatalog.TryOpen(_resourcesPath, out PrototypeIconCatalog? catalog, out string? error))
        {
            LogOnce(error ?? "Каталог ресурсів гри недоступний.");
            return null;
        }

        Console.WriteLine($"[bot] Іконки прототипів: індекс завантажено ({catalog!.Count} прототипів).");
        return catalog;
    }

    private void LogOnce(string message)
    {
        if (Interlocked.Exchange(ref _logged, 1) == 0)
        {
            Console.Error.WriteLine($"[bot] Іконки прототипів: {message}");
        }
    }
}
