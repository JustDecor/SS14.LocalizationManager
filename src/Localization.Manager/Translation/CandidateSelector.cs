using System.Text;

namespace Localization.Manager.Translation;

/// <summary>Група однакових/схожих текстів. Походження кожного варіанта лишається в <see cref="Members"/>.</summary>
public sealed record CandidateGroup(string DisplayText, IReadOnlyList<CandidateInfo> Members);

/// <param name="Primary">Актуальний затверджений переклад; тоді <see cref="Groups"/> порожній.</param>
/// <param name="PreviousApproved">Застарілий затверджений переклад — лише як контекст.</param>
public sealed record CandidateView(
    ApprovedTranslation? Primary,
    ApprovedTranslation? PreviousApproved,
    IReadOnlyList<CandidateGroup> Groups);

/// <summary>Вибір кандидатів для показу.</summary>
public static class CandidateSelector
{
    public static CandidateView Select(EntryInfo entry)
    {
        ArgumentNullException.ThrowIfNull(entry);

        if (entry.Approved is { IsCurrent: true } current)
        {
            return new CandidateView(current, null, Array.Empty<CandidateGroup>());
        }

        ApprovedTranslation? previous = entry.Approved;
        var groups = entry.Candidates
            .Where(c => c.Status == CandidateStatus.Active && c.IsSuitable)
            .GroupBy(c => Normalize(c.Text), StringComparer.Ordinal)
            .Select(g =>
            {
                List<CandidateInfo> members = g
                    .OrderBy(c => c.Origin)
                    .ThenBy(c => c.CreatedAt)
                    .ThenBy(c => c.Id, StringComparer.Ordinal)
                    .ToList();
                return new CandidateGroup(members[0].Text, members);
            })
            .OrderByDescending(g => g.Members.Count)
            .ThenBy(g => g.Members.Min(m => m.CreatedAt))
            .ThenBy(g => g.DisplayText, StringComparer.Ordinal)
            .ToList();

        return new CandidateView(null, previous, groups);
    }

    /// <summary>Ключ групування: без різниці в пробілах і регістрі.</summary>
    internal static string Normalize(string text)
    {
        var sb = new StringBuilder(text.Length);
        bool pendingSpace = false;
        foreach (char c in text.Trim())
        {
            if (char.IsWhiteSpace(c))
            {
                pendingSpace = true;
                continue;
            }

            if (pendingSpace)
            {
                sb.Append(' ');
                pendingSpace = false;
            }

            sb.Append(char.ToLowerInvariant(c));
        }

        return sb.ToString();
    }
}
