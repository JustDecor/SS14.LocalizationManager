using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Localization.Manager.Voting;

/// <summary>Іменований набір правил, який адміністратор може задати без зміни коду.</summary>
public sealed record PollTemplate
{
    public string Name { get; init; } = "";
    public string Description { get; init; } = "";
    public VotePolicy Policy { get; init; } = new();

    /// <summary>Варіанти за замовчуванням (напр. «Так»/«Ні»). Порожньо — варіанти задає автор.</summary>
    public IReadOnlyList<string> DefaultOptions { get; init; } = Array.Empty<string>();
}

public sealed class TemplateCatalog
{
    private static readonly Regex NamePattern = new("^[a-z0-9-]{1,32}$", RegexOptions.Compiled);

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly Dictionary<string, PollTemplate> _templates = new(StringComparer.Ordinal);
    private readonly object _gate = new();

    public static IReadOnlyList<PollTemplate> BuiltIn { get; } = new[]
    {
        new PollTemplate
        {
            Name = "yes-no",
            Description = "Так/Ні: рішення проходить, якщо «Так» набрало ≥60% голосуючих (мін. 2 людини).",
            DefaultOptions = new[] { "Так", "Ні" },
            Policy = new VotePolicy { MinVoters = 2, ApprovalPercent = 60m, DurationHours = 48 },
        },
        new PollTemplate
        {
            Name = "simple-majority",
            Description = "Проста більшість: переможець має набрати понад 50% голосуючих (мін. 3 людини).",
            Policy = new VotePolicy { MinVoters = 3, ApprovalPercent = 50.01m, DurationHours = 48 },
        },
        new PollTemplate
        {
            Name = "plurality",
            Description = "Швидке опитування: перемагає варіант з найбільшою кількістю голосів; нічия → перегляд.",
            Policy = new VotePolicy
            {
                MinVoters = 1, ApprovalPercent = 1m, DurationHours = 24, ShowLiveResults = true,
            },
        },
        new PollTemplate
        {
            Name = "approval-multi",
            Description = "До 3 варіантів на людину; проходять усі, що набрали ≥40% голосуючих.",
            Policy = new VotePolicy
            {
                Mode = SelectionMode.MultiChoice,
                MaxChoicesPerVoter = 3,
                Resolution = ResolutionMode.AllAboveThreshold,
                MinVoters = 2,
                ApprovalPercent = 40m,
                DurationHours = 48,
            },
        },
        new PollTemplate
        {
            Name = "translation-approval",
            Description = "Стандартні правила: мінімум 2 голосуючих, ≥60%, 48 год.",
            Policy = new VotePolicy { MinVoters = 2, ApprovalPercent = 60m, DurationHours = 48 },
        },
    };

    public TemplateCatalog(bool includeBuiltIn = true)
    {
        if (includeBuiltIn)
        {
            foreach (var t in BuiltIn)
                _templates[t.Name] = t;
        }
    }

    public IReadOnlyList<string> Names
    {
        get { lock (_gate) { return _templates.Keys.OrderBy(n => n, StringComparer.Ordinal).ToList(); } }
    }

    public bool TryGet(string name, out PollTemplate template)
    {
        lock (_gate)
        {
            if (_templates.TryGetValue(name, out var found))
            {
                template = found;
                return true;
            }
        }
        template = null!;
        return false;
    }

    /// <summary>Додає або замінює шаблон. Уже створені голосування не змінюються (політика скопійована в Poll).</summary>
    public void Set(PollTemplate template)
    {
        var errors = ValidateTemplate(template);
        if (errors.Count > 0)
            throw new PollValidationException(errors);
        lock (_gate) { _templates[template.Name] = template; }
    }

    public bool Remove(string name)
    {
        lock (_gate) { return _templates.Remove(name); }
    }

    public static IReadOnlyList<string> ValidateTemplate(PollTemplate template)
    {
        var errors = new List<string>();
        if (!NamePattern.IsMatch(template.Name ?? ""))
            errors.Add("Назва шаблону: 1–32 символи [a-z0-9-].");
        errors.AddRange(template.Policy.Validate());
        if (template.DefaultOptions.Count > 0 &&
            (template.DefaultOptions.Count < 2 || template.DefaultOptions.Count > VoteEngine.MaxOptions))
            errors.Add($"DefaultOptions: від 2 до {VoteEngine.MaxOptions} варіантів або порожньо.");
        return errors;
    }

    /// <summary>
    /// Збирає запит на голосування з шаблону. <paramref name="optionLabels"/> перекривають DefaultOptions.
    /// </summary>
    public CreatePollRequest BuildRequest(
        string templateName,
        string title,
        string createdBy,
        IEnumerable<string>? optionLabels = null,
        PolicyOverrides? overrides = null,
        string? description = null,
        string? subjectKey = null)
    {
        if (!TryGet(templateName, out var template))
            throw new KeyNotFoundException($"Шаблон '{templateName}' не знайдено.");

        var labels = (optionLabels ?? template.DefaultOptions).ToList();
        var policy = overrides is { HasAny: true } ? overrides.ApplyTo(template.Policy) : template.Policy;

        return new CreatePollRequest
        {
            Title = title,
            Description = description,
            SubjectKey = subjectKey,
            CreatedBy = createdBy,
            Options = OptionsFromLabels(labels),
            Policy = policy,
            TemplateName = template.Name,
        };
    }

    public static IReadOnlyList<PollOption> OptionsFromLabels(IEnumerable<string> labels) =>
        labels.Select((label, i) => new PollOption($"o{i + 1}", label.Trim())).ToList();

    // ---- JSON: шаблони можна зберігати у файлі й редагувати без перекомпіляції ----

    public string ToJson()
    {
        lock (_gate) { return JsonSerializer.Serialize(_templates.Values.OrderBy(t => t.Name, StringComparer.Ordinal), JsonOptions); }
    }

    /// <summary>Завантажує шаблони з JSON-масиву. Некоректний шаблон → <see cref="PollValidationException"/>.</summary>
    public void LoadJson(string json)
    {
        var loaded = JsonSerializer.Deserialize<List<PollTemplate>>(json, JsonOptions)
                     ?? throw new PollValidationException(new[] { "JSON не містить шаблонів." });

        var errors = new List<string>();
        foreach (var t in loaded)
            errors.AddRange(ValidateTemplate(t).Select(e => $"[{t.Name}] {e}"));
        if (errors.Count > 0)
            throw new PollValidationException(errors);

        lock (_gate)
        {
            foreach (var t in loaded)
                _templates[t.Name] = t;
        }
    }
}
