using Localization.Core.Enums;
using Localization.Core.Models;
using Localization.FtlReader.Analysis;

namespace Localization.RepositoryScanner.Matching;

/// <summary>Чи придатний знайдений запис як кандидат перекладу.</summary>
public enum CandidateClassification
{
    /// <summary>Містить кириличний текст і не порушує обов'язкових структурних інваріантів.</summary>
    Usable,

    /// <summary>Текст збігається з англійським: ймовірно, непереклад.</summary>
    IdenticalToSource,

    /// <summary>В оригіналі є латинський текст, а в записі немає жодної кириличної літери.</summary>
    NotTranslated,

    /// <summary>Є діагностика рівня Error від <see cref="StructureValidator"/>.</summary>
    StructureErrors,
}

public sealed record CandidateMatch(
    string EntryKey,
    CandidateClassification Classification,
    string Text,
    string RelativeFilePath,
    int StartLine,
    IReadOnlyList<FtlDiagnostic> Diagnostics);

public sealed record SourceComparison(
    int SourceUnits,
    int CandidateUnits,
    int Matched,
    int Usable,
    int IdenticalToSource,
    int NotTranslated,
    int WithStructureErrors,
    int ExternalOnly,
    int MissingInCandidate,
    IReadOnlyList<CandidateMatch> Matches,
    IReadOnlyList<string> ExternalOnlyKeys);

/// <summary>
/// Зіставляє записи кандидата з англійським джерелом за <c>EntryKey</c>.
/// Ключі, яких немає в англійському джерелі, не потрапляють до каталогу (лише лічильник і список ExternalOnly).
/// Шлях до файла в ключ не входить.
/// </summary>
public static class TranslationMatcher
{
    public static SourceComparison Compare(FtlScanResult english, FtlScanResult candidate)
    {
        var sourceByKey = new Dictionary<string, FtlEntry>(StringComparer.Ordinal);
        foreach (FtlEntry entry in english.Entries)
        {
            sourceByKey[entry.EntryKey] = entry;
        }

        var matches = new List<CandidateMatch>();
        var externalOnly = new List<string>();
        var counts = new Dictionary<CandidateClassification, int>();

        foreach (FtlEntry entry in candidate.Entries)
        {
            if (!sourceByKey.TryGetValue(entry.EntryKey, out FtlEntry? original))
            {
                externalOnly.Add(entry.EntryKey);
                continue;
            }

            List<FtlDiagnostic> structure = StructureValidator.Validate(original, entry)
                .Where(d => d.Severity == DiagnosticSeverity.Error)
                .ToList();
            CandidateClassification classification = Classify(original.SourceText, entry.SourceText, structure.Count > 0);
            counts[classification] = counts.TryGetValue(classification, out int c) ? c + 1 : 1;
            matches.Add(new CandidateMatch(
                entry.EntryKey, classification, entry.SourceText, entry.RelativeFilePath, entry.StartLine, structure));
        }

        int matched = matches.Count;
        return new SourceComparison(
            SourceUnits: sourceByKey.Count,
            CandidateUnits: candidate.Entries.Count,
            Matched: matched,
            Usable: counts.GetValueOrDefault(CandidateClassification.Usable),
            IdenticalToSource: counts.GetValueOrDefault(CandidateClassification.IdenticalToSource),
            NotTranslated: counts.GetValueOrDefault(CandidateClassification.NotTranslated),
            WithStructureErrors: counts.GetValueOrDefault(CandidateClassification.StructureErrors),
            ExternalOnly: externalOnly.Count,
            MissingInCandidate: sourceByKey.Count - matched,
            Matches: matches,
            ExternalOnlyKeys: externalOnly);
    }

    /// <summary>
    /// Порядок перевірок: збіг з оригіналом → відсутність кирилиці → структурні помилки → придатний.
    /// Текст усередині <c>{ ... }</c> не враховується (імена змінних/функцій не є мовним текстом),
    /// тому записи без власне мовного тексту завжди проходять перші дві перевірки.
    /// </summary>
    public static CandidateClassification Classify(string sourceText, string candidateText, bool hasStructureErrors)
    {
        string sourceLiteral = LiteralText(sourceText);
        bool sourceHasLetters = sourceLiteral.Any(char.IsLetter);
        if (sourceHasLetters)
        {
            if (string.Equals(sourceText.Trim(), candidateText.Trim(), StringComparison.Ordinal))
            {
                return CandidateClassification.IdenticalToSource;
            }

            bool sourceHasLatin = sourceLiteral.Any(IsLatinLetter);
            bool candidateHasCyrillic = LiteralText(candidateText).Any(IsCyrillicLetter);
            if (sourceHasLatin && !candidateHasCyrillic)
            {
                return CandidateClassification.NotTranslated;
            }
        }

        return hasStructureErrors ? CandidateClassification.StructureErrors : CandidateClassification.Usable;
    }

    /// <summary>Видаляє все всередині фігурних дужок (з урахуванням вкладеності).</summary>
    public static string LiteralText(string text)
    {
        var sb = new System.Text.StringBuilder(text.Length);
        int depth = 0;
        foreach (char ch in text)
        {
            if (ch == '{')
            {
                depth++;
            }
            else if (ch == '}')
            {
                if (depth > 0)
                {
                    depth--;
                }
            }
            else if (depth == 0)
            {
                sb.Append(ch);
            }
        }

        return sb.ToString();
    }

    private static bool IsLatinLetter(char c) => (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z');

    private static bool IsCyrillicLetter(char c) => c >= 'Ѐ' && c <= 'ӿ' && char.IsLetter(c);
}
