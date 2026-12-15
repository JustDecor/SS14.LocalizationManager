using Localization.Core.Models;

namespace Localization.RepositoryScanner.Matching;

/// <summary>
/// Покриття головного каталогу кандидатами з усіх джерел разом (за EntryKey).
/// "Usable" — як у <see cref="CandidateClassification.Usable"/>: кандидат, що містить кирилицю й не порушує структуру.
/// Це лише кандидати, не затверджені переклади.
/// </summary>
/// <param name="MainUnits">Кількість одиниць у головному en-US.</param>
/// <param name="WithUsableCandidate">Ключі, що мають хоча б одного usable-кандидата в будь-якому джерелі.</param>
/// <param name="WithoutUsableCandidate">Ключі без жодного usable-кандидата (<c>MainUnits - WithUsableCandidate</c>).</param>
/// <param name="WithAnyMatch">Ключі, знайдені принаймні в одному джерелі, у будь-якій класифікації.</param>
/// <param name="UsableBySourceCount">Скільки ключів мають usable-кандидата рівно в N джерелах (ключ словника — N ≥ 1).</param>
/// <param name="UniqueUsablePerSource">Для кожного джерела: ключі, usable лише в ньому (унікальний внесок джерела).</param>
public sealed record CandidateCoverage(
    int MainUnits,
    int WithUsableCandidate,
    int WithoutUsableCandidate,
    int WithAnyMatch,
    IReadOnlyDictionary<int, int> UsableBySourceCount,
    IReadOnlyDictionary<string, int> UniqueUsablePerSource);

public static class CandidateCoverageCalculator
{
    /// <param name="mainUnits">Кількість одиниць головного джерела.</param>
    /// <param name="sources">Назва джерела та його порівняння (із заповненим <see cref="SourceComparison.Matches"/>).</param>
    public static CandidateCoverage Calculate(int mainUnits, IReadOnlyList<(string Name, SourceComparison Comparison)> sources)
    {
        var usableSourcesByKey = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        var anyMatch = new HashSet<string>(StringComparer.Ordinal);
        var uniquePerSource = new SortedDictionary<string, int>(StringComparer.Ordinal);

        foreach ((string name, SourceComparison comparison) in sources)
        {
            uniquePerSource[name] = 0;
            foreach (CandidateMatch match in comparison.Matches)
            {
                anyMatch.Add(match.EntryKey);
                if (match.Classification != CandidateClassification.Usable)
                {
                    continue;
                }

                if (!usableSourcesByKey.TryGetValue(match.EntryKey, out HashSet<string>? names))
                {
                    names = new HashSet<string>(StringComparer.Ordinal);
                    usableSourcesByKey[match.EntryKey] = names;
                }

                names.Add(name);
            }
        }

        var bySourceCount = new SortedDictionary<int, int>();
        foreach (HashSet<string> names in usableSourcesByKey.Values)
        {
            bySourceCount[names.Count] = bySourceCount.TryGetValue(names.Count, out int count) ? count + 1 : 1;
            if (names.Count == 1)
            {
                string only = names.First();
                uniquePerSource[only] = uniquePerSource[only] + 1;
            }
        }

        int withUsable = usableSourcesByKey.Count;
        return new CandidateCoverage(
            mainUnits,
            withUsable,
            mainUnits - withUsable,
            anyMatch.Count,
            new Dictionary<int, int>(bySourceCount),
            new Dictionary<string, int>(uniquePerSource));
    }
}
