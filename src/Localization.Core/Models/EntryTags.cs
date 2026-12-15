namespace Localization.Core.Models;

/// <summary>
/// Назви автоматичних тегів. Технічні теги виставляє Reader; ManualReview — лише людина.
/// </summary>
public static class EntryTags
{
    public const string Multiline = "Multiline";
    public const string HasPlaceables = "HasPlaceables";
    public const string HasVariables = "HasVariables";
    public const string HasSelectors = "HasSelectors";
    public const string HasFunctions = "HasFunctions";
    public const string HasTerms = "HasTerms";
    public const string HasMessageReferences = "HasMessageReferences";
    public const string HasAttributes = "HasAttributes";
    public const string HasMarkup = "HasMarkup";
    public const string HasStringLiterals = "HasStringLiterals";
    public const string HasSs14GrammarFunctions = "HasSs14GrammarFunctions";
    public const string HasTextAfterPlaceable = "HasTextAfterPlaceable";
    public const string HasComments = "HasComments";
    public const string ManualReview = "ManualReview";
}
