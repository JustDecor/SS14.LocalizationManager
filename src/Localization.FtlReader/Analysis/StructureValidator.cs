using Localization.Core.Enums;
using Localization.Core.Models;

namespace Localization.FtlReader.Analysis;

/// <summary>
/// Перевіряє, що переклад зберіг обов'язкові структурні інваріанти оригіналу.
/// Початкові рівні серйозності — пропозиція, їх можна змінити, коли з'являться реальні переклади:
///  - Error: змінну оригіналу втрачено; використано змінну, якої немає в оригіналі; розбалансовані теги розмітки.
///  - Warning: розбіжності посилань, функцій і набору тегів розмітки (переклад може законно відрізнятися).
/// Ключі selector-варіантів і текстові літерали НЕ порівнюються: українська має інші форми множини.
/// </summary>
public static class StructureValidator
{
    public static IReadOnlyList<FtlDiagnostic> Validate(FtlEntry source, FtlEntry translation)
    {
        var diagnostics = new List<FtlDiagnostic>();
        StructureSignature s = source.StructureSignature;
        StructureSignature t = translation.StructureSignature;

        foreach (string variable in s.Variables.Except(t.Variables, StringComparer.Ordinal))
        {
            diagnostics.Add(Create(translation, DiagnosticSeverity.Error, FtlDiagnosticCodes.MissingVariable,
                $"У перекладі відсутня змінна ${variable}, яка є в оригіналі."));
        }

        foreach (string variable in t.Variables.Except(s.Variables, StringComparer.Ordinal))
        {
            diagnostics.Add(Create(translation, DiagnosticSeverity.Error, FtlDiagnosticCodes.UnknownVariable,
                $"У перекладі використано змінну ${variable}, якої немає в оригіналі."));
        }

        CompareReferences(translation, s.MessageReferences, t.MessageReferences, "message", diagnostics);
        CompareReferences(translation, s.TermReferences, t.TermReferences, "term", diagnostics);

        List<string> missingFunctions = MultisetDifference(s.Functions, t.Functions);
        List<string> extraFunctions = MultisetDifference(t.Functions, s.Functions);
        if (missingFunctions.Count > 0 || extraFunctions.Count > 0)
        {
            diagnostics.Add(Create(translation, DiagnosticSeverity.Warning, FtlDiagnosticCodes.FunctionMismatch,
                "Виклики функцій відрізняються від оригіналу. "
                + $"Відсутні: [{string.Join(" ", missingFunctions)}]. Зайві: [{string.Join(" ", extraFunctions)}]."));
        }

        CompareMarkup(translation, s.MarkupTags, t.MarkupTags, diagnostics);
        return diagnostics;
    }

    private static void CompareReferences(
        FtlEntry translation,
        IReadOnlyList<string> sourceRefs,
        IReadOnlyList<string> translationRefs,
        string kind,
        List<FtlDiagnostic> diagnostics)
    {
        foreach (string missing in sourceRefs.Except(translationRefs, StringComparer.Ordinal))
        {
            diagnostics.Add(Create(translation, DiagnosticSeverity.Warning, FtlDiagnosticCodes.MissingReference,
                $"У перекладі немає посилання на {kind} '{missing}', яке є в оригіналі."));
        }

        foreach (string extra in translationRefs.Except(sourceRefs, StringComparer.Ordinal))
        {
            diagnostics.Add(Create(translation, DiagnosticSeverity.Warning, FtlDiagnosticCodes.ExtraReference,
                $"У перекладі є посилання на {kind} '{extra}', якого немає в оригіналі."));
        }
    }

    private static void CompareMarkup(
        FtlEntry translation,
        IReadOnlyList<string> sourceTags,
        IReadOnlyList<string> translationTags,
        List<FtlDiagnostic> diagnostics)
    {
        // Баланс відкривальних і закривальних тегів у самому перекладі.
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (string tag in translationTags)
        {
            if (tag.StartsWith("open:", StringComparison.Ordinal) || tag.StartsWith("close:", StringComparison.Ordinal))
            {
                names.Add(tag.Substring(tag.IndexOf(':') + 1));
            }
        }

        foreach (string name in names.OrderBy(n => n, StringComparer.Ordinal))
        {
            int opens = translationTags.Count(x => x == "open:" + name);
            int closes = translationTags.Count(x => x == "close:" + name);
            if (opens != closes)
            {
                diagnostics.Add(Create(translation, DiagnosticSeverity.Error, FtlDiagnosticCodes.MarkupUnbalanced,
                    $"Розмітка [{name}] розбалансована: відкривальних {opens}, закривальних {closes}."));
            }
        }

        List<string> missing = MultisetDifference(sourceTags, translationTags);
        List<string> extra = MultisetDifference(translationTags, sourceTags);
        if (missing.Count > 0 || extra.Count > 0)
        {
            diagnostics.Add(Create(translation, DiagnosticSeverity.Warning, FtlDiagnosticCodes.MarkupMismatch,
                $"Набір тегів розмітки відрізняється. Відсутні: [{string.Join(" ", missing)}]. Зайві: [{string.Join(" ", extra)}]."));
        }
    }

    /// <summary>Елементи a, яких немає в b, з урахуванням кратності.</summary>
    private static List<string> MultisetDifference(IReadOnlyList<string> a, IReadOnlyList<string> b)
    {
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (string item in b)
        {
            counts[item] = counts.TryGetValue(item, out int c) ? c + 1 : 1;
        }

        var result = new List<string>();
        foreach (string item in a)
        {
            if (counts.TryGetValue(item, out int c) && c > 0)
            {
                counts[item] = c - 1;
            }
            else
            {
                result.Add(item);
            }
        }

        return result;
    }

    private static FtlDiagnostic Create(FtlEntry entry, DiagnosticSeverity severity, string code, string message) =>
        new(severity, code, message, entry.RelativeFilePath, entry.StartLine > 0 ? entry.StartLine : null, null, entry.EntryKey);
}
