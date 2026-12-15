using System.Text;
using Localization.Core.Models;

namespace Localization.FtlCleaner;

/// <summary>Текстове подання звіту клінера (JSON формує CLI).</summary>
public static class CleanReportFormatter
{
    public static string Format(CleanReport report, bool verbose, int blockLimit = 100)
    {
        var sb = new StringBuilder();
        bool commentMode = report.Mode == CleanMode.Comment;
        string verbPast = commentMode ? "commented" : "removed";
        string verbWould = commentMode ? "would comment" : "would remove";

        if (report.Failed)
        {
            sb.AppendLine("FTL CLEANER FAILED (nothing was changed)");
        }
        else if (report.Applied)
        {
            sb.AppendLine(report.OutputDirectory is null ? "FTL CLEANER APPLIED" : "FTL CLEANER APPLIED (cleaned copies written; originals untouched)");
        }
        else
        {
            sb.AppendLine("FTL CLEANER DRY RUN (nothing was changed; add --apply to write)");
        }

        sb.AppendLine();
        sb.AppendLine($"Mode:                {(commentMode ? "comment" : "remove")}");
        sb.AppendLine($"Categories:          {DescribeCategories(report.Categories)}");
        sb.AppendLine($"Files scanned:       {report.FilesScanned,8}");
        sb.AppendLine($"Files with problems: {report.FilesWithProblems,8}");
        sb.AppendLine($"Blocks found:        {report.BlockCount,8}");
        sb.AppendLine($"  syntax errors:     {report.CountByCategory(CleanCategories.Syntax),8}");
        sb.AppendLine($"  duplicate keys:    {report.CountByCategory(CleanCategories.Duplicates),8}");
        sb.AppendLine($"  validation errors: {report.CountByCategory(CleanCategories.Validation),8}");
        if (report.Applied)
        {
            sb.AppendLine($"Files written:       {report.FilesWritten,8}");
            sb.AppendLine($"Files skipped:       {report.FilesSkipped,8}");
        }

        if (report.OutputDirectory is not null)
        {
            sb.AppendLine($"Output directory:    {report.OutputDirectory}");
        }

        if (report.BackupDirectory is not null)
        {
            sb.AppendLine($"Backup directory:    {report.BackupDirectory}");
        }

        if (report.Blocks.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine(verbose ? "Blocks:" : $"Blocks (first {blockLimit}; --verbose shows all):");
            IEnumerable<CleanBlock> shown = verbose ? report.Blocks : report.Blocks.Take(blockLimit);
            string action = report.Applied ? verbPast : verbWould;
            foreach (CleanBlock block in shown)
            {
                string range = block.StartLine == block.EndLine ? $"{block.StartLine}" : $"{block.StartLine}-{block.EndLine}";
                string id = block.EntryId is null ? string.Empty : $" [{block.EntryId}]";
                sb.AppendLine($"  {block.RelativeFilePath}:{range}{id} ({action})");
                foreach (CleanReason reason in block.Reasons)
                {
                    sb.AppendLine($"      {reason.Code} {reason.Message}");
                }
            }

            if (!verbose && report.Blocks.Count > blockLimit)
            {
                sb.AppendLine($"  ... and {report.Blocks.Count - blockLimit} more");
            }
        }

        List<FtlDiagnostic> problems = report.Diagnostics.ToList();
        if (problems.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("Diagnostics:");
            foreach (FtlDiagnostic diagnostic in problems.Take(verbose ? int.MaxValue : 50))
            {
                string location = diagnostic.RelativeFilePath is null
                    ? string.Empty
                    : diagnostic.Line is null ? diagnostic.RelativeFilePath : $"{diagnostic.RelativeFilePath}:{diagnostic.Line}";
                sb.AppendLine($"  {diagnostic.Severity.ToString().ToUpperInvariant(),-7} {diagnostic.Code} {location} {diagnostic.Message}");
            }

            if (!verbose && problems.Count > 50)
            {
                sb.AppendLine($"  ... and {problems.Count - 50} more (--verbose shows all)");
            }
        }

        return sb.ToString();
    }

    public static string DescribeCategories(CleanCategories categories)
    {
        var parts = new List<string>();
        if (categories.HasFlag(CleanCategories.Syntax))
        {
            parts.Add("syntax");
        }

        if (categories.HasFlag(CleanCategories.Duplicates))
        {
            parts.Add("duplicates");
        }

        if (categories.HasFlag(CleanCategories.Validation))
        {
            parts.Add("validation");
        }

        return parts.Count == 0 ? "none" : string.Join(", ", parts);
    }
}
