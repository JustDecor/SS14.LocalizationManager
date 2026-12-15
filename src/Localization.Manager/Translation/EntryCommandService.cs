using System.Security.Cryptography;
using System.Text;
using Localization.Manager.Reporting;
using Localization.Manager.Voting;

namespace Localization.Manager.Translation;

/// <summary>
/// Запис разом із даними, яких немає в <see cref="EntryInfo"/>: оригінал, хеш, місце у файлі.
/// <paramref name="EntryRawSource"/> — увесь блок message/term з атрибутами; потрібен перевірці структури перекладу
/// (null допустимий: тоді перевірка обмежується базовими правилами).
/// </summary>
public sealed record EntryDetails(
    EntryInfo Info,
    string SourceText,
    string SourceHash,
    string? FilePath,
    int? Line,
    string? EntryRawSource = null);

/// <summary>Короткий стабільний ідентифікатор запису для custom_id (ліміт Discord — 100 символів, а EntryKey може бути довшим).</summary>
public static class EntryToken
{
    public const int Length = 16;

    public static string Of(string entryKey)
    {
        ArgumentNullException.ThrowIfNull(entryKey);
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(entryKey));
        return Convert.ToHexString(hash, 0, Length / 2).ToLowerInvariant();
    }
}

/// <summary>Джерело записів для команд. Реалізація над БД — <c>DbEntryCatalog</c> у Localization.Database.</summary>
public interface IEntryCatalog
{
    EntryDetails? Find(string entryKey);

    IReadOnlyList<EntryInfo> All();

    /// <summary>
    /// Пошук за <see cref="EntryToken.Of"/>. Типова реалізація — повний перебір <see cref="All"/>;
    /// сховища з індексом мають її перевизначити.
    /// </summary>
    EntryDetails? FindByToken(string token)
    {
        foreach (EntryInfo info in All())
        {
            if (string.Equals(EntryToken.Of(info.EntryKey), token, StringComparison.Ordinal))
            {
                return Find(info.EntryKey);
            }
        }

        return null;
    }
}

/// <summary>
/// Пошук запису за введеним ключем. Люди часто вводять ключ без префікса («obvious-thing-pin» замість
/// «Message:obvious-thing-pin»), тому після точного збігу пробуємо <c>Message:</c> і <c>Term:</c>.
/// </summary>
public static class EntryLookup
{
    public static EntryDetails? FindFlexible(this IEntryCatalog catalog, string? entryKey)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        if (string.IsNullOrWhiteSpace(entryKey))
        {
            return null;
        }

        string key = entryKey.Trim().Trim('`', '"', '\'');
        if (key.Length == 0)
        {
            return null;
        }

        EntryDetails? found = catalog.Find(key);
        if (found is not null || key.Contains(':'))
        {
            return found;
        }

        return catalog.Find("Message:" + key) ?? catalog.Find("Term:" + key);
    }
}

public sealed record CandidateLine(string CandidateId, string Text, CandidateOrigin Origin, string? SourceName, int Supporters);

/// <summary>Результат <see cref="EntryCommandService.Describe"/>. Це дані, а не готовий текст: форматує інтерфейс (Discord).</summary>
public sealed record EntryView(
    string EntryKey,
    EntryState State,
    string SourceText,
    string? FilePath,
    int? Line,
    IReadOnlyCollection<string> Tags,
    ApprovedTranslation? Approved,
    IReadOnlyList<CandidateLine> Candidates,
    IReadOnlyList<TranslationDecision> History);

public enum AdminActionResult
{
    Done,
    EntryNotFound,
    CandidateNotFound,
    NotAllowed,
}

public enum StartVotingResult
{
    Started,
    EntryNotFound,
    AlreadyApproved,
    AlreadyVoting,
    NotEnoughVariants,
}

public sealed record StartVotingOutcome(StartVotingResult Result, Poll? Poll)
{
    public bool Success => Result == StartVotingResult.Started;
}

public sealed record AdminActionOutcome(AdminActionResult Result, DecisionReason? Reason, TranslationDecision? Decision)
{
    public bool Success => Result == AdminActionResult.Done;
}

/// <summary>
/// Дії над записами для команд <c>/localization entry|queue|status|admin approve</c>. Не знає про Discord і БД:
/// перевірка прав (хто адмін) робиться викликачем і передається як <c>isAdmin</c>, щоб сервіс не залежав від Discord ID.
/// Відхилення кандидата й повторне відкриття запису тут не реалізовані: їм потрібні нові стани у БД (див. CHANGELOG).
/// </summary>
public sealed class EntryCommandService
{
    private readonly IEntryCatalog _catalog;
    private readonly TranslationWorkflow _workflow;
    private readonly IDecisionStore _decisions;
    private readonly TimeProvider _time;

    public EntryCommandService(IEntryCatalog catalog, TranslationWorkflow workflow, IDecisionStore decisions, TimeProvider? time = null)
    {
        _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
        _workflow = workflow ?? throw new ArgumentNullException(nameof(workflow));
        _decisions = decisions ?? throw new ArgumentNullException(nameof(decisions));
        _time = time ?? TimeProvider.System;
    }

    /// <summary>Картка запису або null, якщо ключа немає. Групи однакових текстів злито, підтримка = кількість джерел.</summary>
    public EntryView? Describe(string entryKey)
    {
        if (string.IsNullOrWhiteSpace(entryKey))
        {
            return null;
        }

        EntryDetails? details = _catalog.FindFlexible(entryKey);
        if (details is null)
        {
            return null;
        }

        EntryInfo info = details.Info;
        CandidateView view = CandidateSelector.Select(info);
        List<CandidateLine> lines = view.Groups
            .Select(g => new CandidateLine(g.Members[0].Id, g.DisplayText, g.Members[0].Origin, g.Members[0].SourceName, g.Members.Count))
            .ToList();

        return new EntryView(
            info.EntryKey,
            EntryStateResolver.Resolve(info),
            details.SourceText,
            details.FilePath,
            details.Line,
            info.Tags,
            info.Approved,
            lines,
            _decisions.GetHistory(info.EntryKey));
    }

    /// <summary>Наступні записи для перекладу за пріоритетами (від 1 до 25).</summary>
    public IReadOnlyList<QueueItem> GetQueue(int limit = 10, TranslationQueueOptions? options = null)
    {
        int bounded = Math.Clamp(limit, 1, 25);
        // Сховище може порахувати чергу в SQL: інакше повний каталог (≈50 тис. записів) передається цілком.
        if (_catalog is IEntryInsights insights)
        {
            return insights.GetQueue(bounded, _time.GetUtcNow(), options);
        }

        return TranslationQueue.Build(_catalog.All(), _time.GetUtcNow(), options, bounded);
    }

    public ProgressSnapshot GetStatus(string? commitHash = null)
    {
        if (_catalog is IEntryInsights insights)
        {
            return insights.GetStatus(_time.GetUtcNow(), commitHash);
        }

        return ProgressCalculator.Calculate(_catalog.All(), _time.GetUtcNow(), commitHash);
    }

    /// <summary>Адміністративне затвердження кандидата. Попереднє рішення лишається в історії.</summary>
    public AdminActionOutcome AdminApprove(string entryKey, string candidateId, string adminId, bool isAdmin, string? comment = null)
    {
        if (!isAdmin)
        {
            return new AdminActionOutcome(AdminActionResult.NotAllowed, null, null);
        }

        EntryDetails? details = _catalog.FindFlexible(entryKey);
        if (details is null)
        {
            return new AdminActionOutcome(AdminActionResult.EntryNotFound, null, null);
        }

        DecisionOutcome outcome = _workflow.ApproveByAdmin(details.Info, candidateId, details.SourceHash, adminId, comment);
        return outcome.Success
            ? new AdminActionOutcome(AdminActionResult.Done, outcome.Reason, outcome.Decision)
            : new AdminActionOutcome(AdminActionResult.CandidateNotFound, outcome.Reason, null);
    }

    /// <summary>
    /// Відкриває голосування для запису, якщо воно доречне.
    /// Права й ліміти активних голосувань (<see cref="PollConflictException"/>) перевіряє викликач/реєстр.
    /// </summary>
    public StartVotingOutcome StartVoting(string entryKey, string createdBy, VotePolicy policy, string? description = null)
    {
        EntryDetails? details = _catalog.FindFlexible(entryKey);
        if (details is null)
        {
            return new StartVotingOutcome(StartVotingResult.EntryNotFound, null);
        }

        EntryState state = EntryStateResolver.Resolve(details.Info);
        if (state == EntryState.Approved)
        {
            return new StartVotingOutcome(StartVotingResult.AlreadyApproved, null);
        }

        if (state == EntryState.Voting)
        {
            return new StartVotingOutcome(StartVotingResult.AlreadyVoting, null);
        }

        if (CandidateSelector.Select(details.Info).Groups.Count < 2)
        {
            return new StartVotingOutcome(StartVotingResult.NotEnoughVariants, null);
        }

        Poll poll = _workflow.StartVoting(details.Info, details.SourceHash, createdBy, policy, description);
        return new StartVotingOutcome(StartVotingResult.Started, poll);
    }

    /// <summary>
    /// Переносить підсумок закритого голосування в рішення про переклад. Null, якщо це не голосування за запис
    /// (немає ключа запису в metadata), запису вже немає або підсумку ще немає. Ідемпотентно: повторний виклик
    /// після перезапуску не створює другого рішення.
    /// </summary>
    public DecisionOutcome? ApplyClosedPoll(Poll poll)
    {
        ArgumentNullException.ThrowIfNull(poll);
        if (!poll.Metadata.TryGetValue(TranslationWorkflow.MetaEntryKey, out string? entryKey) || poll.Result is not { } result)
        {
            return null;
        }

        EntryDetails? details = _catalog.FindFlexible(entryKey);
        return details is null ? null : _workflow.ApplyPollResult(poll, result, details.Info, details.SourceHash);
    }

    /// <summary>Пояснення причини для користувача українською.</summary>
    public static string Explain(DecisionReason reason) => reason switch
    {
        DecisionReason.Applied => "Рішення збережено.",
        DecisionReason.AlreadyApplied => "Це рішення вже було застосовано.",
        DecisionReason.NeedsReview => "Голосування не дало рішення — потрібен розгляд адміністратором.",
        DecisionReason.MultipleWinners => "Кілька варіантів набрали однаково — автоматично затвердити не можна.",
        DecisionReason.UnknownCandidate => "Такого активного варіанта немає.",
        DecisionReason.SourceChanged => "Англійський оригінал змінився після початку голосування — затвердження неможливе.",
        DecisionReason.WrongEntry => "Голосування стосується іншого запису.",
        _ => "Невідома причина.",
    };
}

/// <summary>Каталог у пам'яті для тестів і запуску без БД.</summary>
public sealed class InMemoryEntryCatalog : IEntryCatalog
{
    private readonly Dictionary<string, EntryDetails> _entries;

    public InMemoryEntryCatalog(IEnumerable<EntryDetails> entries)
    {
        _entries = entries.ToDictionary(e => e.Info.EntryKey, StringComparer.Ordinal);
    }

    public EntryDetails? Find(string entryKey) => _entries.GetValueOrDefault(entryKey);

    public IReadOnlyList<EntryInfo> All() => _entries.Values.Select(e => e.Info).ToList();
}
