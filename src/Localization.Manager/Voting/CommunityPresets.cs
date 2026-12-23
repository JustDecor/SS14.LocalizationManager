namespace Localization.Manager.Voting;

/// <summary>
/// Пресети порогів під розмір спільноти: <c>small</c> (до 20 активних) і <c>large</c> (100+ гравців).
/// Змінюють лише кворум, поріг підтримки й тривалість; решта правил голосування лишається як була.
/// </summary>
public static class CommunityPresets
{
    public static readonly IReadOnlyList<string> Names = new[] { "small", "large" };

    public static VotePolicy Apply(string? preset, VotePolicy policy)
    {
        ArgumentNullException.ThrowIfNull(policy);
        return preset?.Trim().ToLowerInvariant() switch
        {
            "small" => policy with { MinVoters = 2, ApprovalPercent = 50m, DurationHours = 48 },
            "large" => policy with { MinVoters = 5, ApprovalPercent = 60m, DurationHours = 72 },
            _ => policy,
        };
    }
}
