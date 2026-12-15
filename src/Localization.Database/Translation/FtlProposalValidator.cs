using Localization.Core.Enums;
using Localization.Core.Models;
using Localization.FtlReader.Analysis;
using Localization.FtlReader.Extraction;
using Localization.Manager.Translation;
using Localization.RepositoryScanner.Matching;

namespace Localization.Database.Translation;

/// <summary>
/// Перевіряє пропозицію користувача тим самим парсером (Linguini через <see cref="FtlFileReader"/>) і тими самими правилами,
/// що й імпорт кандидатів із репозиторіїв: <see cref="StructureValidator"/> і <see cref="TranslationMatcher.Classify"/>.
/// Текст користувача вбудовується в мінімальний FTL-блок із відступом продовження рядків, розбирається справжнім парсером,
/// і результат має містити рівно одну одиницю з очікуваним ключем без синтаксичних помилок; регулярних виразів немає.
/// Помилки (Error) блокують пропозицію; попередження (Warning) зберігаються разом із нею.
/// </summary>
public sealed class FtlProposalValidator : IProposalValidator
{
    private const string Indent = "    ";

    private readonly FtlFileReader _reader;

    public FtlProposalValidator(FtlFileReader? reader = null)
    {
        _reader = reader ?? new FtlFileReader();
    }

    public ProposalValidation Validate(EntryDetails entry, string text)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(text);

        var errors = new List<string>();
        var warnings = new List<string>();
        string key = entry.Info.EntryKey;

        if (!TryParseKey(key, out string? header, out string? attribute))
        {
            return new ProposalValidation(new[] { $"Некоректний ключ запису '{key}'." }, warnings);
        }

        // 1. Текст має бути коректним Fluent-значенням саме для цього запису.
        FtlEntry? translation = ParseTranslation(header!, attribute, text, key, errors);

        // 2. Структура відносно оригіналу.
        if (translation is not null)
        {
            FtlEntry? source = ReadSource(entry, key);
            if (source is null)
            {
                warnings.Add("Структуру не звірено з оригіналом: у базі немає придатного FTL-блоку оригіналу.");
            }
            else
            {
                foreach (FtlDiagnostic d in StructureValidator.Validate(source, translation))
                {
                    (d.Severity == DiagnosticSeverity.Error ? errors : warnings).Add($"{d.Code}: {d.Message}");
                }
            }
        }

        // 3. Не копія оригіналу і справді переклад (ті самі правила, що в імпорті кандидатів).
        CandidateClassification kind = TranslationMatcher.Classify(entry.SourceText, text, hasStructureErrors: errors.Count > 0);
        if (kind == CandidateClassification.IdenticalToSource)
        {
            errors.Add("Переклад збігається з англійським оригіналом.");
        }
        else if (kind == CandidateClassification.NotTranslated)
        {
            errors.Add("У тексті немає кирилиці — це не переклад.");
        }

        return new ProposalValidation(errors, warnings);
    }

    private FtlEntry? ParseTranslation(string header, string? attribute, string text, string key, List<string> errors)
    {
        string body = IndentContinuation(text);
        string block = attribute is null
            ? $"{header} = {body}\n"
            : $"{header} =\n{Indent}.{attribute} = {body}\n";

        FtlFileReadResult read = _reader.Read("proposal.ftl", block);
        List<FtlDiagnostic> parseErrors = read.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).ToList();
        if (read.File.SyntaxErrorCount > 0 || parseErrors.Count > 0)
        {
            errors.Add("Текст не є коректним значенням Fluent: перевірте фігурні дужки { } та синтаксис змінних.");
            foreach (FtlDiagnostic d in parseErrors.Take(3))
            {
                errors.Add($"{d.Code}: {d.Message}");
            }

            return null;
        }

        // Рівно одна одиниця з потрібним ключем: інакше текст містить службові конструкції (.атрибут, [варіант], *[варіант]).
        if (read.Entries.Count != 1 || read.Entries[0].EntryKey != key)
        {
            errors.Add("Текст містить службові конструкції Fluent (рядки, що починаються з «.», «[» чи «*»), які змінюють структуру запису.");
            return null;
        }

        return read.Entries[0];
    }

    private FtlEntry? ReadSource(EntryDetails entry, string key)
    {
        if (string.IsNullOrWhiteSpace(entry.EntryRawSource))
        {
            return null;
        }

        FtlFileReadResult read = _reader.Read("source.ftl", entry.EntryRawSource);
        return read.Entries.FirstOrDefault(e => e.EntryKey == key);
    }

    /// <summary>Усі рядки, крім першого, отримують відступ; порожні рядки лишаються порожніми.</summary>
    public static string IndentContinuation(string text)
    {
        string[] lines = text.ReplaceLineEndings("\n").Split('\n');
        for (int i = 1; i < lines.Length; i++)
        {
            lines[i] = lines[i].Length == 0 ? string.Empty : Indent + lines[i];
        }

        return string.Join('\n', lines);
    }

    /// <summary>
    /// Розбирає ключ запису на заголовок Fluent ("id" або "-id") і необов'язковий атрибут.
    /// Ідентифікатори Fluent не містять ':', тому розбиття за двокрапкою однозначне.
    /// </summary>
    public static bool TryParseKey(string key, out string? header, out string? attribute)
    {
        header = null;
        attribute = null;
        string[] parts = key.Split(':');
        switch (parts[0])
        {
            case "Message" when parts.Length == 2 && parts[1].Length > 0:
                header = parts[1];
                return true;
            case "Term" when parts.Length == 2 && parts[1].Length > 0:
                header = "-" + parts[1];
                return true;
            case "MessageAttribute" when parts.Length == 3 && parts[1].Length > 0 && parts[2].Length > 0:
                header = parts[1];
                attribute = parts[2];
                return true;
            case "TermAttribute" when parts.Length == 3 && parts[1].Length > 0 && parts[2].Length > 0:
                header = "-" + parts[1];
                attribute = parts[2];
                return true;
            default:
                return false;
        }
    }
}
