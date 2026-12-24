using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;
using Localization.Core.Models;

namespace Localization.RepositoryScanner.Prototypes;

/// <summary>Знайдена іконка прототипу у ресурсах гри.</summary>
public sealed record PrototypeIcon(
    string PrototypeId,
    string Sprite,
    string State,
    string RelativePath,
    string FullPath,
    string FileName = "icon.png",
    byte[]? Bytes = null);

/// <summary>
/// Індекс іконок YAML-прототипів: читає <c>Prototypes/**/*.yml</c>, успадковує компонент <c>Sprite</c>
/// від батьків (<c>parent</c>), знаходить <c>Textures/&lt;sprite&gt;/&lt;state&gt;.png</c> (з урахуванням meta.json).
/// Розуміє не лише <c>ent-&lt;Id&gt;</c>, а й стандартні ключі seed/reagent/job/species. Не змінює файли гри;
/// шляхи перевіряються, щоб не вийти за межі <c>Textures</c>.
/// </summary>
public sealed class PrototypeIconCatalog
{
    private readonly Dictionary<string, PrototypeDefinition> _prototypes;
    private readonly Dictionary<string, PrototypeDefinition> _byFluentId;
    private readonly string _texturesDirectory;
    private readonly string? _gitRoot;
    private readonly string _gitTexturesPrefix;
    private readonly Dictionary<string, PrototypeSpriteSpec?> _mergedCache = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, byte[]?> _gitBlobCache = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, IReadOnlyList<string>> _metaCache = new(StringComparer.Ordinal);

    private PrototypeIconCatalog(
        Dictionary<string, PrototypeDefinition> prototypes,
        Dictionary<string, PrototypeDefinition> byFluentId,
        string texturesDirectory)
    {
        _prototypes = prototypes;
        _byFluentId = byFluentId;
        _texturesDirectory = texturesDirectory;

        // Якщо Resources лежить у git-копії (напр. work/repos/<name>), відсутні текстури можна
        // дочитати з HEAD (partial clone підтягне blob на вимогу), не вивантажуючи всі 46k PNG.
        _gitRoot = FindGitRoot(texturesDirectory);
        string prefix = string.Empty;
        if (_gitRoot is not null)
        {
            string relative = Path.GetRelativePath(_gitRoot, texturesDirectory).Replace('\\', '/');
            if (relative.StartsWith("..", StringComparison.Ordinal))
            {
                _gitRoot = null;
            }
            else
            {
                prefix = relative == "." ? string.Empty : relative;
            }
        }

        _gitTexturesPrefix = prefix;
    }

    /// <summary>Завантажує індекс із каталогів <c>Prototypes</c> і <c>Textures</c> (напр. <c>.../Resources</c>).</summary>
    public static PrototypeIconCatalog Load(string prototypesDirectory, string texturesDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(prototypesDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(texturesDirectory);

        PrototypeScanResult scan = new PrototypeScanner().Scan(prototypesDirectory);
        var prototypes = new Dictionary<string, PrototypeDefinition>(StringComparer.Ordinal);
        var byFluentId = new Dictionary<string, PrototypeDefinition>(StringComparer.Ordinal);
        var emptyKnown = new KnownFluentKeys(Array.Empty<FtlEntry>());

        void RegisterFluentId(string fluentId, PrototypeDefinition definition)
        {
            if (!byFluentId.TryGetValue(fluentId, out PrototypeDefinition? existing))
            {
                byFluentId[fluentId] = definition;
            }
            else if (existing.Abstract && !definition.Abstract)
            {
                byFluentId[fluentId] = definition;
            }
        }

        foreach (PrototypeDefinition definition in scan.Prototypes)
        {
            if (definition.Id.Length == 0)
            {
                continue;
            }

            if (!prototypes.TryAdd(definition.Id, definition))
            {
                // Дублікат id: конкретний прототип важливіший за abstract.
                if (prototypes[definition.Id].Abstract && !definition.Abstract)
                {
                    prototypes[definition.Id] = definition;
                }
            }

            // Стандартні ключі за типом/id (працюють навіть якщо поле відсутнє в YAML).
            foreach (string field in PrototypeKeyMapper.MappedFields(definition.Type))
            {
                if (PrototypeKeyMapper.DefineLiteralTarget(definition, field) is { } target)
                {
                    RegisterFluentId(target.FluentId, definition);
                }
            }

            // Ключі-посилання з самих полів (напр. job name: job-name-mantis, seed name: seeds-holymelon-name).
            foreach (PrototypeFieldMapping mapping in PrototypeKeyMapper.Map(definition, emptyKnown))
            {
                if (mapping.Target is not null)
                {
                    RegisterFluentId(mapping.Target.FluentId, definition);
                }
            }
        }

        return new PrototypeIconCatalog(prototypes, byFluentId, Path.GetFullPath(texturesDirectory));
    }

    /// <summary>
    /// Відкриває індекс за шляхом до <c>Resources</c> (де є Prototypes і Textures) або до кореня гри
    /// (де є <c>Resources/Prototypes</c>). Повертає false з поясненням, якщо каталогів немає.
    /// </summary>
    public static bool TryOpen(string? resourcesRoot, out PrototypeIconCatalog? catalog, out string? error)
    {
        catalog = null;
        error = null;
        if (string.IsNullOrWhiteSpace(resourcesRoot))
        {
            error = "Шлях до ресурсів гри не задано (GAME_RESOURCES_PATH).";
            return false;
        }

        if (!Directory.Exists(resourcesRoot))
        {
            error = $"Каталог ресурсів гри не знайдено: {resourcesRoot}";
            return false;
        }

        string full = Path.GetFullPath(resourcesRoot);
        string candidatePrototypes = Path.Combine(full, "Prototypes");
        string candidateTextures = Path.Combine(full, "Textures");
        if (!Directory.Exists(candidatePrototypes))
        {
            candidatePrototypes = Path.Combine(full, "Resources", "Prototypes");
            candidateTextures = Path.Combine(full, "Resources", "Textures");
        }

        if (!Directory.Exists(candidatePrototypes))
        {
            error = $"У {resourcesRoot} не знайдено Prototypes (очікується Resources/Prototypes або Prototypes).";
            return false;
        }

        if (!Directory.Exists(candidateTextures))
        {
            // Дозволяємо sparse-клони: каталог Textures може бути відсутній на диску,
            // але файли підтягуються через `git show HEAD:...` на вимогу, якщо шлях лежить у git-копії.
            if (FindGitRoot(candidateTextures) is null)
            {
                error = $"У {resourcesRoot} не знайдено Textures (очікується Resources/Textures або Textures), і каталог не є git-копією.";
                return false;
            }
        }

        catalog = Load(candidatePrototypes, candidateTextures);
        return true;
    }

    public int Count => _prototypes.Count;

    /// <summary>Іконка прототипу за його id (напр. <c>Wirecutter</c> або <c>holymelon</c>).</summary>
    public PrototypeIcon? Resolve(string prototypeId)
    {
        if (string.IsNullOrWhiteSpace(prototypeId) || !_prototypes.TryGetValue(prototypeId.Trim(), out PrototypeDefinition? prototype))
        {
            return null;
        }

        return ResolveDefinition(prototype, new HashSet<string>(StringComparer.Ordinal));
    }

    /// <summary>
    /// Іконка для запису каталогу: <c>Message:ent-Wirecutter</c>, <c>MessageAttribute:ent-Wirecutter:desc</c>,
    /// <c>Message:seeds-holymelon-name</c>, <c>Message:job-name-mantis</c> тощо.
    /// </summary>
    public PrototypeIcon? ResolveForEntryKey(string? entryKey)
    {
        if (!TryExtractFluentId(entryKey, out string fluentId))
        {
            return null;
        }

        if (_byFluentId.TryGetValue(fluentId, out PrototypeDefinition? definition))
        {
            return ResolveDefinition(definition, new HashSet<string>(StringComparer.Ordinal));
        }

        // Запасний шлях для entity, навіть якщо name у YAML відсутній.
        if (fluentId.StartsWith("ent-", StringComparison.Ordinal) && fluentId.Length > "ent-".Length
            && _prototypes.TryGetValue(fluentId["ent-".Length..], out definition))
        {
            return ResolveDefinition(definition, new HashSet<string>(StringComparer.Ordinal));
        }

        return null;
    }

    /// <summary>Витягає FluentId зі standardного entry key: <c>Message:ent-X</c> → <c>ent-X</c>.</summary>
    public static bool TryExtractFluentId(string? entryKey, out string fluentId)
    {
        fluentId = string.Empty;
        if (string.IsNullOrWhiteSpace(entryKey))
        {
            return false;
        }

        string key = entryKey.Trim();
        string? id;
        if (key.StartsWith("Message:", StringComparison.Ordinal))
        {
            id = key["Message:".Length..];
        }
        else if (key.StartsWith("MessageAttribute:", StringComparison.Ordinal))
        {
            string rest = key["MessageAttribute:".Length..];
            int colon = rest.IndexOf(':');
            id = colon > 0 ? rest[..colon] : rest;
        }
        else
        {
            id = key;
        }

        if (string.IsNullOrWhiteSpace(id))
        {
            return false;
        }

        fluentId = id;
        return true;
    }

    /// <summary>Витягає id entity-прототипу зі стандартного FTL-ключа <c>ent-&lt;Id&gt;</c>.</summary>
    public static bool TryGetPrototypeIdFromEntryKey(string? entryKey, out string prototypeId)
    {
        prototypeId = string.Empty;
        if (!TryExtractFluentId(entryKey, out string fluentId)
            || !fluentId.StartsWith("ent-", StringComparison.Ordinal)
            || fluentId.Length <= "ent-".Length)
        {
            return false;
        }

        prototypeId = fluentId["ent-".Length..];
        return prototypeId.Length > 0;
    }

    /// <summary>Для тестів і діагностики: ефективний Sprite-компонент прототипу після успадкування.</summary>
    public PrototypeSpriteSpec? GetMergedSprite(string prototypeId) =>
        _prototypes.ContainsKey(prototypeId) ? ResolveSprite(prototypeId, new HashSet<string>(StringComparer.Ordinal)) : null;

    private PrototypeIcon? ResolveDefinition(PrototypeDefinition definition, HashSet<string> visiting)
    {
        string visitKey = definition.Type + ":" + definition.Id;
        if (!visiting.Add(visitKey))
        {
            return null;
        }

        try
        {
            switch (definition.Type.ToLowerInvariant())
            {
                case "seed":
                {
                    // Іконка сіянця — пакетик (entity зі Sprite), напр. holymelon → HolymelonSeeds.
                    if (TryField(definition, "packetPrototype", out string packetId))
                    {
                        PrototypeIcon? packet = ResolveRelated(packetId, visiting);
                        if (packet is not null)
                        {
                            return packet;
                        }
                    }

                    // Запасний варіант: plantRsi (напр. Objects/Specific/Hydroponics/holymelon.rsi, стан produce).
                    if (TryField(definition, "plantRsi", out string plantRsi))
                    {
                        return BuildIcon(definition, new PrototypeSpriteSpec(plantRsi, null, null));
                    }

                    return null;
                }
                case "job":
                {
                    // Поле icon у job — id прототипу jobIcon (його іконка — у top-level icon: {sprite, state}).
                    if (TryField(definition, "icon", out string jobIconId))
                    {
                        PrototypeIcon? jobIcon = ResolveRelated(jobIconId, visiting);
                        if (jobIcon is not null)
                        {
                            return jobIcon;
                        }
                    }

                    return BuildIcon(definition, definition.Sprite);
                }
                case "species":
                {
                    // Вигляд виду: prototype (MobArachnid) або dollPrototype (AppearanceArachnid).
                    foreach (string field in new[] { "dollPrototype", "prototype" })
                    {
                        if (TryField(definition, field, out string relatedId))
                        {
                            PrototypeIcon? related = ResolveRelated(relatedId, visiting);
                            if (related is not null)
                            {
                                return related;
                            }
                        }
                    }

                    return BuildIcon(definition, definition.Sprite);
                }
                default:
                    return BuildIcon(definition, ResolveSprite(definition.Id, new HashSet<string>(StringComparer.Ordinal)));
            }
        }
        finally
        {
            visiting.Remove(visitKey);
        }
    }

    private PrototypeIcon? ResolveRelated(string relatedId, HashSet<string> visiting)
    {
        if (_prototypes.TryGetValue(relatedId, out PrototypeDefinition? related))
        {
            return ResolveDefinition(related, visiting);
        }

        // У полях іноді трапляються посилання з іншим регістром (напр. id у YAML).
        foreach (KeyValuePair<string, PrototypeDefinition> pair in _prototypes)
        {
            if (string.Equals(pair.Key, relatedId, StringComparison.OrdinalIgnoreCase))
            {
                return ResolveDefinition(pair.Value, visiting);
            }
        }

        return null;
    }

    private PrototypeSpriteSpec? ResolveSprite(string prototypeId, HashSet<string> visiting)
    {
        if (_mergedCache.TryGetValue(prototypeId, out PrototypeSpriteSpec? cached))
        {
            return cached;
        }

        if (!_prototypes.TryGetValue(prototypeId, out PrototypeDefinition? prototype) || !visiting.Add(prototypeId))
        {
            return null;
        }

        PrototypeSpriteSpec? merged = null;
        foreach (string parentId in prototype.Parents)
        {
            if (!_prototypes.ContainsKey(parentId))
            {
                continue;
            }

            PrototypeSpriteSpec? parent = ResolveSprite(parentId, visiting);
            merged = Merge(merged, parent);
        }

        visiting.Remove(prototypeId);
        merged = Merge(merged, prototype.Sprite);
        _mergedCache[prototypeId] = merged;
        return merged;
    }

    private PrototypeIcon? BuildIcon(PrototypeDefinition definition, PrototypeSpriteSpec? sprite)
    {
        if (sprite is null || string.IsNullOrWhiteSpace(sprite.Sprite))
        {
            return null;
        }

        string spritePath = NormalizeSpritePath(sprite.Sprite);
        if (spritePath.IndexOf("..", StringComparison.Ordinal) >= 0 || Path.IsPathRooted(spritePath))
        {
            return null;
        }

        string? state = EffectiveState(sprite);
        if (ResolveUnderTextures(spritePath) is null)
        {
            return null;
        }

        IReadOnlyList<string> metaStates = ReadMetaStates(spritePath);
        state ??= ChooseDefaultState(metaStates);

        PrototypeIcon? TryState(string? candidate)
        {
            if (string.IsNullOrWhiteSpace(candidate) || candidate.IndexOfAny(new[] { '/', '\\' }) >= 0)
            {
                return null;
            }

            string relativePath = spritePath + "/" + candidate + ".png";
            string? localFile = ResolveUnderTextures(relativePath);
            if (localFile is null)
            {
                return null;
            }

            string relative = Path.GetRelativePath(_texturesDirectory, localFile).Replace('\\', '/');
            if (File.Exists(localFile))
            {
                return new PrototypeIcon(definition.Id, spritePath, candidate, relative, localFile);
            }

            if (TryGitShow(relativePath, out byte[] bytes))
            {
                return new PrototypeIcon(definition.Id, spritePath, candidate, relative, localFile, "icon.png", bytes);
            }

            return null;
        }

        PrototypeIcon? icon = TryState(state);
        if (icon is not null)
        {
            return icon;
        }

        // Стан міг не збігтися з meta.json (напр. успадкований інший): пробуємо типовий стан RSI.
        string? fallback = ChooseDefaultState(metaStates);
        return fallback != state ? TryState(fallback) : null;
    }

    private IReadOnlyList<string> ReadMetaStates(string spritePath)
    {
        return _metaCache.GetOrAdd(spritePath, path =>
        {
            byte[]? metaBytes = null;
            string? localMeta = ResolveUnderTextures(path + "/meta.json");
            if (localMeta is not null && File.Exists(localMeta))
            {
                try
                {
                    metaBytes = File.ReadAllBytes(localMeta);
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                    metaBytes = null;
                }
            }

            if (metaBytes is null)
            {
                if (!TryGitShow(path + "/meta.json", out byte[] fromGit))
                {
                    return Array.Empty<string>();
                }

                metaBytes = fromGit;
            }

            return ParseMetaStates(metaBytes);
        });
    }

    private static IReadOnlyList<string> ParseMetaStates(byte[] metaBytes)
    {
        var states = new List<string>();
        try
        {
            using JsonDocument document = JsonDocument.Parse(metaBytes);
            if (document.RootElement.TryGetProperty("states", out JsonElement stateArray) && stateArray.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement item in stateArray.EnumerateArray())
                {
                    if (item.ValueKind == JsonValueKind.Object
                        && item.TryGetProperty("name", out JsonElement name)
                        && name.GetString() is { Length: > 0 } value)
                    {
                        states.Add(value);
                    }
                }
            }
        }
        catch (JsonException)
        {
            // Пошкоджений meta.json не має валити всю картку: повертаємо порожній список.
        }

        return states;
    }

    private bool TryGitShow(string textureRelativePath, out byte[] bytes)
    {
        bytes = Array.Empty<byte>();
        if (_gitRoot is null || textureRelativePath.IndexOf("..", StringComparison.Ordinal) >= 0)
        {
            return false;
        }

        string gitPath = _gitTexturesPrefix.Length == 0
            ? textureRelativePath
            : _gitTexturesPrefix + "/" + textureRelativePath;

        if (_gitBlobCache.TryGetValue(gitPath, out byte[]? cached))
        {
            if (cached is null)
            {
                return false;
            }

            bytes = cached;
            return true;
        }

        byte[]? fetched = RunGitShow(gitPath);
        _gitBlobCache[gitPath] = fetched;
        if (fetched is null)
        {
            return false;
        }

        bytes = fetched;
        return true;
    }

    private byte[]? RunGitShow(string gitPath)
    {
        try
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = "git",
                WorkingDirectory = _gitRoot!,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            startInfo.ArgumentList.Add("-c");
            startInfo.ArgumentList.Add("core.longpaths=true");
            startInfo.ArgumentList.Add("show");
            startInfo.ArgumentList.Add("HEAD:" + gitPath);
            startInfo.Environment["GIT_TERMINAL_PROMPT"] = "0";

            using Process? process = Process.Start(startInfo);
            if (process is null)
            {
                return null;
            }

            Task<string> errorTask = process.StandardError.ReadToEndAsync();
            using var output = new MemoryStream();
            process.StandardOutput.BaseStream.CopyTo(output);
            if (!process.WaitForExit(30000))
            {
                try { process.Kill(entireProcessTree: true); } catch { /* ignore */ }
                return null;
            }

            _ = errorTask.GetAwaiter().GetResult();
            return process.ExitCode == 0 && output.Length > 0 ? output.ToArray() : null;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException or InvalidOperationException)
        {
            return null;
        }
    }

    public static string? FindGitRoot(string startDirectory)
    {
        DirectoryInfo? directory = new DirectoryInfo(startDirectory);
        while (directory is not null)
        {
            string gitPath = Path.Combine(directory.FullName, ".git");
            if (Directory.Exists(gitPath) || File.Exists(gitPath))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        return null;
    }

    private static bool TryField(PrototypeDefinition definition, string name, out string value)
    {
        value = string.Empty;
        if (definition.Fields.TryGetValue(name, out string? raw) && !string.IsNullOrWhiteSpace(raw))
        {
            value = raw.Trim();
            return value.Length > 0;
        }

        return false;
    }

    private static PrototypeSpriteSpec? Merge(PrototypeSpriteSpec? parent, PrototypeSpriteSpec? child)
    {
        if (parent is null)
        {
            return child;
        }

        if (child is null)
        {
            return parent;
        }

        return new PrototypeSpriteSpec(
            child.Sprite ?? parent.Sprite,
            child.State ?? parent.State,
            child.Layers is { Count: > 0 } ? child.Layers : parent.Layers);
    }

    private static string? EffectiveState(PrototypeSpriteSpec sprite)
    {
        if (sprite.Layers is { Count: > 0 })
        {
            foreach (PrototypeSpriteLayer layer in sprite.Layers)
            {
                if (!string.IsNullOrWhiteSpace(layer.State))
                {
                    return layer.State;
                }
            }
        }

        return string.IsNullOrWhiteSpace(sprite.State) ? null : sprite.State;
    }

    private static string NormalizeSpritePath(string sprite)
    {
        string value = sprite.Trim().Replace('\\', '/');
        if (value.StartsWith("/Textures/", StringComparison.OrdinalIgnoreCase))
        {
            value = value["/Textures/".Length..];
        }
        else if (value.StartsWith("Textures/", StringComparison.OrdinalIgnoreCase))
        {
            value = value["Textures/".Length..];
        }
        else if (value.StartsWith("Resources/Textures/", StringComparison.OrdinalIgnoreCase))
        {
            value = value["Resources/Textures/".Length..];
        }

        value = value.Trim('/');
        while (value.StartsWith("./", StringComparison.Ordinal))
        {
            value = value[2..];
        }

        return value;
    }

    private string? ResolveUnderTextures(string relativePath)
    {
        string full = Path.GetFullPath(Path.Combine(_texturesDirectory, relativePath.Replace('/', Path.DirectorySeparatorChar)));
        string root = _texturesDirectory.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        return full.StartsWith(root, StringComparison.OrdinalIgnoreCase) ? full : null;
    }

    private static string? ChooseDefaultState(IReadOnlyList<string> states)
    {
        if (states.Count == 0)
        {
            return null;
        }

        foreach (string preferred in new[] { "base", "icon", "produce", "seed" })
        {
            if (states.Contains(preferred, StringComparer.Ordinal))
            {
                return preferred;
            }
        }

        foreach (string state in states)
        {
            if (!state.Contains("inhand", StringComparison.OrdinalIgnoreCase)
                && !state.Contains("equipped", StringComparison.OrdinalIgnoreCase)
                && !state.StartsWith("dead", StringComparison.OrdinalIgnoreCase)
                && !state.StartsWith("stage-", StringComparison.OrdinalIgnoreCase))
            {
                return state;
            }
        }

        return states[0];
    }
}
