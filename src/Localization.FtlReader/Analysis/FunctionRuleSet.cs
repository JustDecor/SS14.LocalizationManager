namespace Localization.FtlReader.Analysis;

public enum FunctionArgumentType
{
    Variable,
    Identifier,
    StringLiteral,
    Other,
}

/// <summary>Рядок таблиці метаданих функцій.</summary>
/// <param name="IsTranslatable">Для StringLiteral: true — літерал є мовною формою і може перекладатися.</param>
public sealed record FunctionArgumentRule(
    string FunctionName,
    int ArgumentIndex,
    FunctionArgumentType ArgumentType,
    bool IsTranslatable,
    string? ValidationRule = null);

/// <summary>
/// Правила для Fluent-функцій. Спеціфіка SS14 зібрана тут, а не розкидана по коду.
/// Функція, якої немає в таблиці, не помилка: вона потрапляє у звіт FunctionUsage для ручного розгляду.
/// </summary>
public sealed class FunctionRuleSet
{
    private readonly Dictionary<string, List<FunctionArgumentRule>> _rules = new(StringComparer.Ordinal);
    private readonly HashSet<string> _grammarFunctions;
    private readonly HashSet<string> _builtInFunctions;

    public FunctionRuleSet(
        IEnumerable<FunctionArgumentRule> rules,
        IEnumerable<string> ss14GrammarFunctions,
        IEnumerable<string> builtInFunctions)
    {
        foreach (FunctionArgumentRule rule in rules)
        {
            if (!_rules.TryGetValue(rule.FunctionName, out List<FunctionArgumentRule>? list))
            {
                list = new List<FunctionArgumentRule>();
                _rules[rule.FunctionName] = list;
            }

            list.Add(rule);
        }

        _grammarFunctions = new HashSet<string>(ss14GrammarFunctions, StringComparer.Ordinal);
        _builtInFunctions = new HashSet<string>(builtInFunctions, StringComparer.Ordinal);
    }

    /// <summary>
    /// Початкова таблиця: функції SS14 плюс GENDER.
    /// Перелік навмисно не вигадує інших функцій; реальні дані покаже FunctionUsage.
    /// </summary>
    public static FunctionRuleSet Default { get; } = CreateDefault();

    public bool IsSs14GrammarFunction(string name) => _grammarFunctions.Contains(name);

    public bool IsKnownFunction(string name) =>
        _grammarFunctions.Contains(name) || _builtInFunctions.Contains(name) || _rules.ContainsKey(name);

    /// <summary>
    /// true, лише якщо таблиця ЯВНО забороняє перекладати рядковий літерал на цій позиції.
    /// В усіх інших випадках літерал у підписі структури маскується (безпечніше для перекладачів).
    /// </summary>
    public bool ShouldPreserveLiteral(string functionName, int positionalIndex)
    {
        if (!_rules.TryGetValue(functionName, out List<FunctionArgumentRule>? list))
        {
            return false;
        }

        foreach (FunctionArgumentRule rule in list)
        {
            if (rule.ArgumentIndex == positionalIndex
                && rule.ArgumentType == FunctionArgumentType.StringLiteral
                && !rule.IsTranslatable)
            {
                return true;
            }
        }

        return false;
    }

    private static FunctionRuleSet CreateDefault()
    {
        var rules = new List<FunctionArgumentRule>();
        string[] grammar =
        {
            "SUBJECT", "OBJECT", "POSS-PRONOUN", "POSS-ADJ", "REFLEXIVE",
            "CONJUGATE-BE", "CONJUGATE-HAVE", "CONJUGATE-BASIC",
            "THE", "INDEFINITE", "GENDER",
        };

        foreach (string name in grammar)
        {
            rules.Add(new FunctionArgumentRule(name, 0, FunctionArgumentType.Variable, false, "Variable must be preserved"));
        }

        // CONJUGATE-BASIC($ent, "run", "runs"): аргументи 1 і 2 — мовні форми, їх перекладають.
        rules.Add(new FunctionArgumentRule("CONJUGATE-BASIC", 1, FunctionArgumentType.StringLiteral, true));
        rules.Add(new FunctionArgumentRule("CONJUGATE-BASIC", 2, FunctionArgumentType.StringLiteral, true));

        return new FunctionRuleSet(rules, grammar, new[] { "NUMBER", "DATETIME" });
    }
}
