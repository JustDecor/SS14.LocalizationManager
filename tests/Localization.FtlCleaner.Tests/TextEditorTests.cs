using Localization.FtlReader.Source;

namespace Localization.FtlCleaner.Tests;

/// <summary>
/// Тести редактора тексту. Не залежать від парсера: межі блоків задаються вручну,
/// тож очікувані результати визначені лише логікою редактора.
/// </summary>
public sealed class TextEditorTests
{
    private static CleanReason Reason(string code = "FTL001", string message = "msg") =>
        new(CleanCategories.Syntax, code, message);

    private static string Apply(string text, CleanMode mode, params EditBlock[] blocks) =>
        TextEditor.Apply(new SourceDocument(text), blocks, mode);

    private static EditBlock Block(int start, int end, int leading = 0, params CleanReason[] reasons) =>
        new(start, end, leading, reasons.Length == 0 ? new[] { Reason() } : reasons);

    [Fact]
    public void Comment_mode_prefixes_lines_adds_marker_and_separating_blank_line()
    {
        string result = Apply("a = 1\nbroken = {\nb = 2\n", CleanMode.Comment, Block(2, 2));
        Assert.Equal("a = 1\n# FTL-CLEANER [FTL001]: msg\n# broken = {\n\nb = 2\n", result);
    }

    [Fact]
    public void Comment_mode_turns_blank_lines_inside_block_into_bare_hash_and_keeps_indentation()
    {
        string text = "x = 1\n\nm =\n    first\n\n    second\n\ny = 2\n";
        string result = Apply(text, CleanMode.Comment, Block(3, 6, 0, Reason("C")));
        Assert.Equal("x = 1\n\n# FTL-CLEANER [C]: msg\n# m =\n#     first\n#\n#     second\n\ny = 2\n", result);
    }

    [Fact]
    public void Comment_mode_does_not_double_comment_existing_comment_lines()
    {
        string result = Apply("# note\nbroken = {\n", CleanMode.Comment, Block(1, 2, 0, Reason("C")));
        Assert.Equal("# FTL-CLEANER [C]: msg\n# note\n# broken = {\n", result);
    }

    [Fact]
    public void Comment_mode_preserves_missing_final_newline()
    {
        string result = Apply("a = 1\nbroken = {", CleanMode.Comment, Block(2, 2, 0, Reason("C")));
        Assert.Equal("a = 1\n# FTL-CLEANER [C]: msg\n# broken = {", result);
    }

    [Fact]
    public void Overlapping_blocks_are_merged_and_keep_all_reasons()
    {
        string text = "a = 1\nb = 1\nc = 1\nd = 1\ne = 1\n";
        string result = Apply(
            text,
            CleanMode.Comment,
            Block(3, 4, 0, Reason("R2", "m2")),
            Block(2, 3, 0, Reason("R1", "m1")));
        Assert.Equal(
            "a = 1\n# FTL-CLEANER [R1]: m1\n# FTL-CLEANER [R2]: m2\n# b = 1\n# c = 1\n# d = 1\n\ne = 1\n",
            result);
    }

    [Fact]
    public void Marker_message_is_single_line_and_truncated()
    {
        string multiline = Apply("broken = {\n", CleanMode.Comment, Block(1, 1, 0, Reason("C", "line1\nline2   x")));
        Assert.StartsWith("# FTL-CLEANER [C]: line1 line2 x\n", multiline);

        string longMessage = new string('a', 300);
        string truncated = Apply("broken = {\n", CleanMode.Comment, Block(1, 1, 0, Reason("C", longMessage)));
        string marker = truncated.Split('\n')[0];
        Assert.Equal("# FTL-CLEANER [C]: ".Length + 160 + 3, marker.Length);
        Assert.EndsWith("...", marker);
    }

    [Fact]
    public void Remove_mode_removes_block_with_directly_preceding_comment_and_collapses_blank_lines()
    {
        string text = "a = 1\n\n# about b\nb = {\n\nc = 3\n";
        string result = Apply(text, CleanMode.Remove, Block(4, 4, 3));
        Assert.Equal("a = 1\n\nc = 3\n", result);
    }

    [Fact]
    public void Remove_mode_without_leading_comment_info_keeps_the_comment()
    {
        string text = "a = 1\n\n# about b\nb = {\n\nc = 3\n";
        string result = Apply(text, CleanMode.Remove, Block(4, 4, 0));
        Assert.Equal("a = 1\n\n# about b\n\nc = 3\n", result);
    }

    [Fact]
    public void Remove_mode_at_end_of_file_trims_trailing_blank_lines()
    {
        string result = Apply("a = 1\n\nbroken = {\n", CleanMode.Remove, Block(3, 3));
        Assert.Equal("a = 1\n", result);
    }

    [Fact]
    public void Remove_mode_can_empty_the_file()
    {
        Assert.Equal(string.Empty, Apply("broken = {\n", CleanMode.Remove, Block(1, 1)));
    }

    [Fact]
    public void Remove_mode_does_not_reach_back_into_previous_removed_block()
    {
        // Другий блок "претендує" на коментар з рядка 1, але той уже входить у перший блок.
        string text = "# c\nx = {\ny = {\nz = 1\n";
        string result = Apply(text, CleanMode.Remove, Block(2, 2, 1), Block(3, 3, 1));
        Assert.Equal("z = 1\n", result);
    }

    [Fact]
    public void No_blocks_returns_the_same_text()
    {
        string text = "a = 1\n\nb = 2\n";
        Assert.Equal(text, Apply(text, CleanMode.Comment));
        Assert.Equal(text, Apply(text, CleanMode.Remove));
    }
}
