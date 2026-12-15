namespace Localization.RepositoryScanner.Prototypes;

/// <summary>Один шар <c>Sprite.layers</c> у YAML-прототипі.</summary>
public sealed record PrototypeSpriteLayer(string? State, string? Sprite);

/// <summary>Опис компонента <c>Sprite</c> з YAML-прототипу (лише поля, потрібні для іконки).</summary>
public sealed record PrototypeSpriteSpec(string? Sprite, string? State, IReadOnlyList<PrototypeSpriteLayer>? Layers);

/// <summary>
/// Один YAML-прототип SS14 (entity, seed, reagent…). <see cref="Fields"/> містить усі скалярні поля верхнього рівня
/// (name, description, suffix, desc, displayName…), крім службових type/id/parent/abstract/components.
/// </summary>
public sealed record PrototypeDefinition(
    string Id,
    string Type,
    bool Abstract,
    IReadOnlyList<string> Parents,
    string RelativeFilePath,
    int Line,
    IReadOnlyDictionary<string, string> Fields,
    PrototypeSpriteSpec? Sprite);

public sealed record PrototypeScanDiagnostic(string RelativeFilePath, int? Line, string Message);

public sealed record PrototypeScanResult(
    IReadOnlyList<PrototypeDefinition> Prototypes,
    IReadOnlyList<PrototypeScanDiagnostic> Diagnostics,
    int FilesScanned,
    int FilesFailed)
{
    public int ErrorCount => Diagnostics.Count;
}

/// <summary>Короткий підсумок обробки прототипів для звіту сканування джерела.</summary>
public sealed record PrototypeScanInfo(
    string Path,
    int FilesScanned,
    int FilesFailed,
    int Prototypes,
    int LiteralFields,
    int ReferencedFields,
    int GeneratedEntries,
    int SkippedExisting,
    int UnmappedFields,
    int FailedBlocks,
    string? Error = null);
