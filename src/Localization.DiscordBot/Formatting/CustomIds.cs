namespace Localization.DiscordBot.Formatting;

/// <summary>
/// custom_id компонентів. Формат — рядки з ':'; <c>*</c> у шаблонах — це wildcard Discord.Net
/// (захоплені значення передаються в метод по порядку). Ліміт Discord — 100 символів;
/// shortId = 8 hex, optionId = "o1".."o25", тож запас великий.
/// </summary>
public static class CustomIds
{
    public const string VotePattern = "poll:vote:*:*";
    public const string SelectPattern = "poll:sel:*";
    public const string MinePattern = "poll:mine:*";
    public const string ResultsPattern = "poll:res:*";

    public static string Vote(string shortId, string optionId) => $"poll:vote:{shortId}:{optionId}";
    public static string Select(string shortId) => $"poll:sel:{shortId}";
    public static string Mine(string shortId) => $"poll:mine:{shortId}";
    public static string Results(string shortId) => $"poll:res:{shortId}";

    // Картки записів: токен — EntryToken.Of(entryKey) (16 hex), бо EntryKey може не вміститися в 100 символів.
    public const string ProposePattern = "loc:propose:*";
    public const string ContextPattern = "loc:ctx:*";
    public const string ModalPattern = "loc:modal:*";

    public static string Propose(string token) => $"loc:propose:{token}";
    public static string Context(string token) => $"loc:ctx:{token}";
    public static string Modal(string token) => $"loc:modal:{token}";

    // Міні-тест для ролі перекладача.
    public const string TranslatorStart = "translator:start";
    public const string TranslatorConsent = "translator:consent";
    public const string TranslatorAnswerPattern = "translator:ans:*";

    public static string TranslatorAnswer(int index) => $"translator:ans:{index}";
}
