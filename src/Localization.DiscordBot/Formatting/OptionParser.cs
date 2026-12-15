namespace Localization.DiscordBot.Formatting;

/// <summary>Розбір користувацького вводу зі slash-команд. Без залежності від Discord.</summary>
public static class OptionParser
{
    /// <summary>"Так; Ні ;Утримався" → ["Так","Ні","Утримався"]. Роздільники — ';' та новий рядок.</summary>
    public static IReadOnlyList<string> ParseLabels(string? input)
    {
        if (string.IsNullOrWhiteSpace(input))
            return Array.Empty<string>();

        return input
            .Split(new[] { ';', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(s => s.Trim())
            .Where(s => s.Length > 0)
            .ToList();
    }

    /// <summary>
    /// "1,3" → [0,2] (нумерація користувача з 1). Дублікати прибираються, порядок зберігається.
    /// </summary>
    public static bool TryParseNumbers(string? input, int optionCount, out IReadOnlyList<int> zeroBased, out string error)
    {
        zeroBased = Array.Empty<int>();
        error = "";

        if (string.IsNullOrWhiteSpace(input))
        {
            error = "Вкажіть номер варіанта.";
            return false;
        }

        var result = new List<int>();
        foreach (var part in input.Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries))
        {
            if (!int.TryParse(part, out var n))
            {
                error = $"'{part}' не є числом.";
                return false;
            }
            if (n < 1 || n > optionCount)
            {
                error = $"Номер {n} поза межами 1–{optionCount}.";
                return false;
            }
            if (!result.Contains(n - 1))
                result.Add(n - 1);
        }

        if (result.Count == 0)
        {
            error = "Вкажіть номер варіанта.";
            return false;
        }

        zeroBased = result;
        return true;
    }
}

/// <summary>Обмеження Discord, які рушій голосувань знати не повинен (він від Discord незалежний).</summary>
public static class DiscordInputValidator
{
    public const int MaxTitleLength = 200;
    public const int MaxDescriptionLength = 1500;
    public const int MaxLabelLength = 80; // ліміт напису кнопки

    public static IReadOnlyList<string> ValidateCreate(string? title, string? description, IReadOnlyList<string> labels)
    {
        var errors = new List<string>();

        if (string.IsNullOrWhiteSpace(title))
            errors.Add("Назва не може бути порожньою.");
        else if (title.Length > MaxTitleLength)
            errors.Add($"Назва задовга (максимум {MaxTitleLength} символів).");

        if (description is not null && description.Length > MaxDescriptionLength)
            errors.Add($"Опис задовгий (максимум {MaxDescriptionLength} символів).");

        if (labels.Any(l => l.Length > MaxLabelLength))
            errors.Add($"Назва варіанта задовга (максимум {MaxLabelLength} символів).");

        if (labels.Select(l => l.ToLowerInvariant()).Distinct().Count() != labels.Count)
            errors.Add("Назви варіантів мають бути різними.");

        return errors;
    }
}
