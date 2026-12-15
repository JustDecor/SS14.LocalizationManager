using System.Text;
using YamlDotNet.RepresentationModel;

namespace Localization.RepositoryScanner.Prototypes;

/// <summary>
/// Читає YAML-прототипи SS14 з каталогу (рекурсивно, детермінований порядок шляхів).
/// Використовує YamlDotNet RepresentationModel: коректно працює з тегами <c>!type:...</c>, anchor-ами,
/// блоковими рядками й цитуванням. Пошкоджений файл не зупиняє решту — він потрапляє в <see cref="PrototypeScanResult.Diagnostics"/>.
/// </summary>
public sealed class PrototypeScanner
{
    private static readonly string[] StructureKeys = { "type", "id", "parent", "abstract", "components" };

    public PrototypeScanResult Scan(string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);

        var prototypes = new List<PrototypeDefinition>();
        var diagnostics = new List<PrototypeScanDiagnostic>();
        int filesScanned = 0;
        int filesFailed = 0;

        if (!Directory.Exists(directory))
        {
            diagnostics.Add(new PrototypeScanDiagnostic(directory, null, $"Каталог прототипів не знайдено: {directory}"));
            return new PrototypeScanResult(prototypes, diagnostics, 0, 0);
        }

        List<(string Relative, string Full)> files = Directory
            .EnumerateFiles(directory, "*.yml", SearchOption.AllDirectories)
            .Concat(Directory.EnumerateFiles(directory, "*.yaml", SearchOption.AllDirectories))
            .Select(full => (Relative: Path.GetRelativePath(directory, full).Replace('\\', '/'), Full: full))
            .OrderBy(f => f.Relative, StringComparer.Ordinal)
            .ToList();

        foreach ((string relative, string full) in files)
        {
            string text;
            try
            {
                text = File.ReadAllText(full, Encoding.UTF8);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                filesFailed++;
                diagnostics.Add(new PrototypeScanDiagnostic(relative, null, $"Не вдалося прочитати файл: {ex.Message}"));
                continue;
            }

            try
            {
                ReadFile(relative, text, prototypes, diagnostics);
                filesScanned++;
            }
            catch (Exception ex)
            {
                filesFailed++;
                diagnostics.Add(new PrototypeScanDiagnostic(relative, null, $"Некоректний YAML: {ex.Message}"));
            }
        }

        return new PrototypeScanResult(prototypes, diagnostics, filesScanned, filesFailed);
    }

    private static void ReadFile(
        string relativePath,
        string text,
        List<PrototypeDefinition> output,
        List<PrototypeScanDiagnostic> diagnostics)
    {
        var stream = new YamlStream();
        using var reader = new StringReader(text.TrimStart('\uFEFF'));
        stream.Load(reader);

        foreach (YamlDocument document in stream.Documents)
        {
            if (document.RootNode is not YamlSequenceNode sequence)
            {
                continue;
            }

            foreach (YamlNode item in sequence.Children)
            {
                if (item is not YamlMappingNode map)
                {
                    continue;
                }

                PrototypeDefinition? prototype = ReadPrototype(relativePath, map);
                if (prototype is null)
                {
                    continue;
                }

                if (prototype.Id.Length == 0 || prototype.Type.Length == 0)
                {
                    diagnostics.Add(new PrototypeScanDiagnostic(
                        relativePath, prototype.Line, "Прототип без id або type — пропущено."));
                    continue;
                }

                output.Add(prototype);
            }
        }
    }

    private static PrototypeDefinition? ReadPrototype(string relativePath, YamlMappingNode map)
    {
        string? type = null;
        string? id = null;
        bool isAbstract = false;
        var parents = new List<string>();
        var fields = new Dictionary<string, string>(StringComparer.Ordinal);
        PrototypeSpriteSpec? sprite = null;

        foreach (KeyValuePair<YamlNode, YamlNode> pair in map.Children)
        {
            if (pair.Key is not YamlScalarNode keyNode || keyNode.Value is not { } key)
            {
                continue;
            }

            switch (key)
            {
                case "type":
                    type = Scalar(pair.Value);
                    break;
                case "id":
                    id = Scalar(pair.Value);
                    break;
                case "abstract":
                    isAbstract = bool.TryParse(Scalar(pair.Value), out bool value) && value;
                    break;
                case "parent":
                    ReadParents(pair.Value, parents);
                    break;
                case "components":
                    sprite = ReadSpriteComponent(pair.Value);
                    break;
                case "icon":
                    if (pair.Value is YamlMappingNode)
                    {
                        // Деякі прототипи (напр. jobIcon) задають іконку у top-level полі icon: { sprite, state }.
                        sprite ??= ReadSpriteSpec(pair.Value);
                    }
                    else if (Scalar(pair.Value) is { Length: > 0 } iconRef)
                    {
                        // У job поле icon — це id прототипу jobIcon; його треба лишити в Fields.
                        fields[key] = iconRef;
                    }

                    break;
                default:
                    if (Array.IndexOf(StructureKeys, key) < 0 && Scalar(pair.Value) is { Length: > 0 } scalar)
                    {
                        fields[key] = scalar;
                    }

                    break;
            }
        }

        if (id is null || type is null)
        {
            return null;
        }

        int line = map.Start.Line > 0 ? (int)map.Start.Line : 0;
        return new PrototypeDefinition(id, type, isAbstract, parents, relativePath, line, fields, sprite);
    }

    private static void ReadParents(YamlNode node, List<string> parents)
    {
        if (node is YamlScalarNode)
        {
            if (Scalar(node) is { Length: > 0 } single)
            {
                parents.Add(single);
            }
        }
        else if (node is YamlSequenceNode sequence)
        {
            foreach (YamlNode item in sequence.Children)
            {
                if (Scalar(item) is { Length: > 0 } parent)
                {
                    parents.Add(parent);
                }
            }
        }
    }

    private static PrototypeSpriteSpec? ReadSpriteComponent(YamlNode components)
    {
        if (components is not YamlSequenceNode sequence)
        {
            return null;
        }

        foreach (YamlNode item in sequence.Children)
        {
            if (item is not YamlMappingNode map)
            {
                continue;
            }

            string? componentType = ChildScalar(map, "type");
            if (!string.Equals(componentType, "Sprite", StringComparison.Ordinal))
            {
                continue;
            }

            string? sprite = ChildScalar(map, "sprite");
            string? state = ChildScalar(map, "state");
            List<PrototypeSpriteLayer>? layers = null;

            if (TryChild(map, "layers", out YamlNode? layersNode) && layersNode is YamlSequenceNode layerSequence)
            {
                layers = new List<PrototypeSpriteLayer>();
                foreach (YamlNode layerNode in layerSequence.Children)
                {
                    if (layerNode is not YamlMappingNode layerMap)
                    {
                        continue;
                    }

                    layers.Add(new PrototypeSpriteLayer(
                        ChildScalar(layerMap, "state"),
                        ChildScalar(layerMap, "sprite")));
                }
            }

            return new PrototypeSpriteSpec(sprite, state, layers);
        }

        return null;
    }

    private static PrototypeSpriteSpec? ReadSpriteSpec(YamlNode node)
    {
        if (node is not YamlMappingNode map)
        {
            return null;
        }

        string? sprite = ChildScalar(map, "sprite");
        string? state = ChildScalar(map, "state");
        return sprite is null && state is null ? null : new PrototypeSpriteSpec(sprite, state, null);
    }

    private static bool TryChild(YamlMappingNode map, string key, out YamlNode? value)
    {
        foreach (KeyValuePair<YamlNode, YamlNode> pair in map.Children)
        {
            if (pair.Key is YamlScalarNode keyNode && string.Equals(keyNode.Value, key, StringComparison.Ordinal))
            {
                value = pair.Value;
                return true;
            }
        }

        value = null;
        return false;
    }

    private static string? ChildScalar(YamlMappingNode map, string key) =>
        TryChild(map, key, out YamlNode? value) ? Scalar(value) : null;

    private static string? Scalar(YamlNode? node)
    {
        if (node is not YamlScalarNode scalar || scalar.Value is null)
        {
            return null;
        }

        string value = scalar.Value.Trim();
        return value.Length == 0 ? null : value;
    }
}
