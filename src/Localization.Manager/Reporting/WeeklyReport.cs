using System.Globalization;
using System.Text;
using Localization.Manager.Points;

namespace Localization.Manager.Reporting;

public enum ScanOutcome
{
    Unknown,
    Succeeded,
    Failed,
}

/// <summary>Джерело підсумку останнього сканування для звіту (реалізація над БД — <c>EfScanStatusStore</c>).</summary>
public interface IScanStatusStore
{
    ScanOutcome LastScan();
}

/// <param name="Previous">Знімок тижневої давнини; null — порівняти нема з чим.</param>
public sealed record WeeklyReportData(
    ProgressSnapshot Current,
    ProgressSnapshot? Previous,
    int NewApprovals,
    int NewProposals,
    ScanOutcome LastScan,
    IReadOnlyList<PointsEntry>? TopContributors = null);

/// <summary>Текст щотижневого звіту. Не знає про Discord.</summary>
public static class WeeklyReportFormatter
{
    public static string Format(WeeklyReportData data)
    {
        ArgumentNullException.ThrowIfNull(data);
        CultureInfo inv = CultureInfo.InvariantCulture;
        ProgressSnapshot cur = data.Current;

        string week = data.Previous is null
            ? "—"
            : FormatDelta(cur.ProgressPercent - data.Previous.ProgressPercent) + " процентного пункту";

        string scan = data.LastScan switch
        {
            ScanOutcome.Succeeded => "успішне",
            ScanOutcome.Failed => "невдале",
            _ => "невідомо",
        };

        string commit = string.IsNullOrEmpty(cur.CommitHash)
            ? "—"
            : cur.CommitHash.Length > 7 ? cur.CommitHash[..7] : cur.CommitHash;

        var sb = new StringBuilder();
        sb.Append("Українська локалізація SS14\n\n");
        sb.Append("Загальний прогрес: ").Append(cur.ProgressPercent.ToString("0.0", inv)).Append("%\n");
        sb.Append("Затверджено: ").Append(Group(cur.Approved)).Append(" / ").Append(Group(cur.Total)).Append('\n');
        sb.Append("За тиждень: ").Append(week).Append('\n');
        sb.Append("Нових затверджень: ").Append(Group(data.NewApprovals)).Append('\n');
        sb.Append("Нових пропозицій: ").Append(Group(data.NewProposals)).Append('\n');
        sb.Append("На перевірці: ").Append(Group(cur.NeedsReview)).Append("\n\n");
        sb.Append("Останнє сканування: ").Append(scan).Append('\n');
        sb.Append("Джерельний commit: ").Append(commit);
        if (data.TopContributors is { Count: > 0 } top)
        {
            sb.Append("\n\nТоп активних:\n");
            for (int i = 0; i < top.Count; i++)
            {
                PointsEntry e = top[i];
                string user = ulong.TryParse(e.UserId, out ulong id) ? $"<@{id}>" : e.UserId;
                sb.Append(inv, $"{i + 1}. {user} — {e.Points} балів").Append('\n');
            }
        }

        return sb.ToString();
    }

    private static string FormatDelta(decimal delta)
    {
        string number = Math.Abs(delta).ToString("0.0", CultureInfo.InvariantCulture);
        return delta > 0m ? "+" + number : delta < 0m ? "-" + number : number;
    }

    /// <summary>Розділювач груп — звичайний пробіл: 6740 → «6 740».</summary>
    private static string Group(int value) =>
        value.ToString("N0", CultureInfo.InvariantCulture).Replace(',', ' ');
}
