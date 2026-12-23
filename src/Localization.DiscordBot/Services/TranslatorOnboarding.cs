namespace Localization.DiscordBot.Services;

public sealed record QuizQuestion(string Text, IReadOnlyList<string> Options, int CorrectIndex);

public enum QuizVerdict
{
    NextQuestion,
    Passed,
    Failed,
    Unknown,
}

public sealed record QuizStep(QuizVerdict Verdict, int QuestionIndex, int TotalQuestions, bool? WasCorrect);

/// <summary>
/// Стан міні-тесту для ролі перекладача. Короткі правила й питання на уважність
/// (змінні, теги, селектори). Після успішного тесту учасник підтверджує згоду — і отримує роль.
/// </summary>
public sealed class TranslatorOnboarding
{
    public const string RulesText =
        "**Правила перекладу**\n"
        + "• Змінні `{$name}` зберігайте точно як в оригіналі: не перекладайте їхні назви.\n"
        + "• Теги розмітки `<b>…</b>`, `[color=…]…[/color]` мають збігатися з оригіналом.\n"
        + "• Селектори `{ $count -> [one] … *[other] … }` не можна вигадувати або прибирати.\n"
        + "• Не додавайте нових змінних, тегів і селекторів, яких немає в англійському оригіналі.\n"
        + "• За навмисне псування тексту або спам роль знімають без попередження.";

    public const string ResponsibilityText =
        "Підтверджую: переклади перевірятиму, а за навмисне псування тексту чи спам роль можуть зняти.";

    private static readonly QuizQuestion[] Questions =
    {
        new(
            "В оригіналі є `Hello, { $name }!`. Як правильно перекласти?",
            new[]
            {
                "Привіт, {$name}!",
                "Привіт, {$ім'я}!",
                "Привіт, {name}!",
            },
            0),
        new(
            "В оригіналі є тег `<b>Увага</b>`. Що робити в перекладі?",
            new[]
            {
                "Зберегти `<b>` і `</b>` навколо українського тексту",
                "Прибрати теги, щоб текст був чистішим",
                "Замінити `<b>` на `**`",
            },
            0),
    };

    private readonly object _gate = new();
    private readonly Dictionary<ulong, Progress> _progress = new();

    public const int TotalQuestions = 2;

    public (int Index, QuizQuestion Question) Start(ulong userId)
    {
        lock (_gate)
        {
            _progress[userId] = new Progress();
        }

        return (0, Questions[0]);
    }

    public QuizStep Answer(ulong userId, int optionIndex)
    {
        lock (_gate)
        {
            if (!_progress.TryGetValue(userId, out Progress? p) || p.AwaitingConsent)
                return new QuizStep(QuizVerdict.Unknown, 0, Questions.Length, null);

            if (p.Index >= Questions.Length || optionIndex < 0 || optionIndex >= Questions[p.Index].Options.Count)
                return new QuizStep(QuizVerdict.Failed, p.Index, Questions.Length, false);

            bool correct = optionIndex == Questions[p.Index].CorrectIndex;
            if (!correct)
            {
                _progress.Remove(userId);
                return new QuizStep(QuizVerdict.Failed, p.Index, Questions.Length, false);
            }

            p.Index++;
            if (p.Index < Questions.Length)
                return new QuizStep(QuizVerdict.NextQuestion, p.Index, Questions.Length, true);

            p.AwaitingConsent = true;
            return new QuizStep(QuizVerdict.Passed, p.Index - 1, Questions.Length, true);
        }
    }

    public bool TryConsumeConsent(ulong userId)
    {
        lock (_gate)
        {
            if (!_progress.TryGetValue(userId, out Progress? p) || !p.AwaitingConsent)
                return false;
            _progress.Remove(userId);
            return true;
        }
    }

    public bool HasPendingConsent(ulong userId)
    {
        lock (_gate)
        {
            return _progress.TryGetValue(userId, out Progress? p) && p.AwaitingConsent;
        }
    }

    public static QuizQuestion Question(int index) => Questions[index];

    private sealed class Progress
    {
        public int Index { get; set; }
        public bool AwaitingConsent { get; set; }
    }
}
