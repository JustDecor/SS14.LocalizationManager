namespace Localization.Manager.Translation;

/// <summary>Результат перевірки тексту пропозиції. Помилки блокують збереження, попередження зберігаються разом із пропозицією.</summary>
public sealed record ProposalValidation(IReadOnlyList<string> Errors, IReadOnlyList<string> Warnings)
{
    public bool IsValid => Errors.Count == 0;

    public static ProposalValidation Ok { get; } = new(Array.Empty<string>(), Array.Empty<string>());
}

/// <summary>
/// Перевірка структури перекладу проти оригіналу. Контракт тут, реалізація — там, де доступний
/// справжній парсер Fluent (Linguini), щоб Manager не залежав від нього.
/// </summary>
public interface IProposalValidator
{
    ProposalValidation Validate(EntryDetails entry, string text);
}

public enum ProposalResult
{
    Accepted,
    /// <summary>Той самий текст уже є в іншого автора: пропозицію збережено як підтримку цього варіанта.</summary>
    AcceptedAsSupport,
    EntryNotFound,
    EmptyText,
    TextTooLong,
    EntryAlreadyApproved,
    InvalidStructure,
    /// <summary>Цей автор уже пропонував такий самий текст: повторно не додаємо.</summary>
    DuplicateOwnProposal,
}

/// <param name="State">Стан запису після (не)збереження; корисно, якщо голосування вже відкрите.</param>
/// <param name="ExistingText">Для <see cref="ProposalResult.AcceptedAsSupport"/> і <see cref="ProposalResult.DuplicateOwnProposal"/>:
/// текст наявного варіанта.</param>
public sealed record ProposalOutcome(
    ProposalResult Result,
    TranslationProposal? Proposal,
    IReadOnlyList<string> Errors,
    IReadOnlyList<string> Warnings,
    EntryState? State = null,
    string? ExistingText = null)
{
    public bool Success => Result is ProposalResult.Accepted or ProposalResult.AcceptedAsSupport;
}

/// <summary>
/// Приймає пропозиції користувачів: базові перевірки, структурна валідація, збереження.
/// Не знає про Discord. Пропозиція — лише кандидат, а не затверджений переклад.
/// </summary>
public sealed class ProposalService
{
    public const int MaxTextLength = 4000; // ліміт Discord для поля modal

    private readonly IEntryCatalog _catalog;
    private readonly IProposalStore _store;
    private readonly IProposalValidator _validator;
    private readonly TimeProvider _time;

    public ProposalService(IEntryCatalog catalog, IProposalStore store, IProposalValidator validator, TimeProvider? time = null)
    {
        _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _validator = validator ?? throw new ArgumentNullException(nameof(validator));
        _time = time ?? TimeProvider.System;
    }

    public ProposalOutcome Submit(string entryKey, string? text, string authorId)
    {
        if (string.IsNullOrWhiteSpace(authorId))
        {
            throw new ArgumentException("authorId обов'язковий.", nameof(authorId));
        }

        EntryDetails? details = _catalog.FindFlexible(entryKey);
        if (details is null)
        {
            return Fail(ProposalResult.EntryNotFound);
        }

        string normalized = (text ?? string.Empty).ReplaceLineEndings("\n").Trim();
        if (normalized.Length == 0)
        {
            return Fail(ProposalResult.EmptyText);
        }

        if (normalized.Length > MaxTextLength)
        {
            return Fail(ProposalResult.TextTooLong);
        }

        EntryState state = EntryStateResolver.Resolve(details.Info);
        if (state == EntryState.Approved)
        {
            return Fail(ProposalResult.EntryAlreadyApproved, state);
        }

        // Однаковий текст — не помилка: у записів на кшталт «OK» → «OK» іншого перекладу бути не може.
        // Таку пропозицію зберігаємо як підтримку наявного варіанта (кількість прихильників зростає).
        string key = CandidateSelector.Normalize(normalized);
        List<CandidateInfo> sameText = details.Info.Candidates
            .Where(c => c.Status == CandidateStatus.Active && c.IsSuitable && CandidateSelector.Normalize(c.Text) == key)
            .ToList();
        if (sameText.Count > 0)
        {
            if (sameText.Any(c => c.Origin == CandidateOrigin.User && c.SourceName == authorId))
            {
                return new ProposalOutcome(ProposalResult.DuplicateOwnProposal, null, Array.Empty<string>(), Array.Empty<string>(), state, sameText[0].Text);
            }

            ProposalValidation supportValidation = _validator.Validate(details, normalized);
            if (!supportValidation.IsValid)
            {
                return new ProposalOutcome(ProposalResult.InvalidStructure, null, supportValidation.Errors, supportValidation.Warnings, state);
            }

            var support = new TranslationProposal(
                Guid.NewGuid().ToString("N"),
                details.Info.EntryKey,
                normalized,
                details.SourceHash,
                authorId,
                ProposalStatus.Active,
                _time.GetUtcNow(),
                supportValidation.Warnings);
            _store.Add(support);
            return new ProposalOutcome(ProposalResult.AcceptedAsSupport, support, Array.Empty<string>(), supportValidation.Warnings, state, sameText[0].Text);
        }

        ProposalValidation validation = _validator.Validate(details, normalized);
        if (!validation.IsValid)
        {
            return new ProposalOutcome(ProposalResult.InvalidStructure, null, validation.Errors, validation.Warnings, state);
        }

        var proposal = new TranslationProposal(
            Guid.NewGuid().ToString("N"),
            details.Info.EntryKey,
            normalized,
            details.SourceHash,
            authorId,
            ProposalStatus.Active,
            _time.GetUtcNow(),
            validation.Warnings);
        _store.Add(proposal);
        return new ProposalOutcome(ProposalResult.Accepted, proposal, Array.Empty<string>(), validation.Warnings, state);
    }

    private static ProposalOutcome Fail(ProposalResult result, EntryState? state = null) =>
        new(result, null, Array.Empty<string>(), Array.Empty<string>(), state);

    public static string Explain(ProposalResult result) => result switch
    {
        ProposalResult.Accepted => "Пропозицію збережено.",
        ProposalResult.AcceptedAsSupport => "Такий переклад уже є — вас додано як прихильника цього варіанта.",
        ProposalResult.EntryNotFound => "Такого запису немає в поточному англійському джерелі.",
        ProposalResult.EmptyText => "Переклад не може бути порожнім.",
        ProposalResult.TextTooLong => $"Переклад задовгий (максимум {MaxTextLength} символів).",
        ProposalResult.EntryAlreadyApproved => "Для цього запису вже є затверджений переклад. Змінити його може адміністратор.",
        ProposalResult.InvalidStructure => "Переклад порушує структуру Fluent-запису.",
        ProposalResult.DuplicateOwnProposal => "Ви вже пропонували цей самий текст.",
        _ => "Невідома причина.",
    };
}
