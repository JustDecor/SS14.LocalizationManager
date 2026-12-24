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

/// <summary>Один рядок контексту запису: сусідній запис у тому самому файлі.</summary>
public sealed record EntryContextLine(string EntryKey, string SourceText, int? Line);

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

    /// <summary>
    /// Сусідні записи в тому самому файлі (до 3 до і після поточного за порядком рядків).
    /// Типова реалізація — порожній список; сховища з доступом до файлу/рядків мають її перевизначити.
    /// </summary>
    IReadOnlyList<EntryContextLine> GetContextLines(string entryKey) => Array.Empty<EntryContextLine>();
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

    /// <summary>Дія недоступна в цьому запуску (напр. немає сховища тегів без БД).</summary>
    NotAvailable,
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
/// Дії над записами для команд <c>/localization entry|queue|status|admin …</c>. Не знає про Discord:
/// перевірка прав (хто адмін) робиться викликачем і передається як <c>isAdmin</c>, щоб сервіс не залежав від Discord ID.
/// Сховища відхилень, тегів, налаштувань і аудиту необов'язкові: без них дія просто недоступна.
/// </summary>
public sealed class EntryCommandService
{
    private readonly IEntryCatalog _catalog;
    private readonly TranslationWorkflow _workflow;
    private readonly IDecisionStore _decisions;
    private readonly ICandidateRejectionStore? _rejections;
    private readonly IProposalStore? _proposals;
    private readonly IEntryTagStore? _tags;
    private readonly IAuditLog? _audit;
    private readonly TimeProvider _time;

    public EntryCommandService(
        IEntryCatalog catalog,
        TranslationWorkflow workflow,
        IDecisionStore decisions,
        TimeProvider? time = null,
        ICandidateRejectionStore? rejections = null,
        IProposalStore? proposals = null,
        IEntryTagStore? tags = null,
        IAuditLog? audit = null)
    {
        _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
        _workflow = workflow ?? throw new ArgumentNullException(nameof(workflow));
        _decisions = decisions ?? throw new ArgumentNullException(nameof(decisions));
        _time = time ?? TimeProvider.System;
        _rejections = rejections;
        _proposals = proposals;
        _tags = tags;
        _audit = audit;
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
        if (outcome.Success)
        {
            RecordAudit(adminId, "approve", entryKey, "варіант: " + candidateId);
        }

        return outcome.Success
            ? new AdminActionOutcome(AdminActionResult.Done, outcome.Reason, outcome.Decision)
            : new AdminActionOutcome(AdminActionResult.CandidateNotFound, outcome.Reason, null);
    }

    /// <summary>
    /// Відхиляє активний варіант. Відхилений варіант не бере участі в голосуванні й не показується.
    /// Пропозиція користувача отримує статус <see cref="ProposalStatus.Rejected"/>.
    /// </summary>
    public AdminActionOutcome AdminReject(string entryKey, string candidateId, string adminId, bool isAdmin, string? reason = null)
    {
        if (!isAdmin)
        {
            return new AdminActionOutcome(AdminActionResult.NotAllowed, null, null);
        }

        if (_rejections is null)
        {
            return new AdminActionOutcome(AdminActionResult.NotAvailable, null, null);
        }

        EntryDetails? details = _catalog.FindFlexible(entryKey);
        if (details is null)
        {
            return new AdminActionOutcome(AdminActionResult.EntryNotFound, null, null);
        }

        EntryInfo info = details.Info;
        CandidateInfo? candidate = info.Candidates.FirstOrDefault(
            c => string.Equals(c.Id, candidateId, StringComparison.Ordinal) && c.Status == CandidateStatus.Active);
        if (candidate is null)
        {
            return new AdminActionOutcome(AdminActionResult.CandidateNotFound, null, null);
        }

        DateTimeOffset now = _time.GetUtcNow();
        _rejections.Reject(info.EntryKey, candidate.Id, adminId, reason, now);
        if (candidate.Origin == CandidateOrigin.User && candidate.Id.StartsWith(ProposalMapper.IdPrefix, StringComparison.Ordinal))
        {
            _proposals?.SetStatus(candidate.Id[ProposalMapper.IdPrefix.Length..], ProposalStatus.Rejected);
        }

        RecordAudit(adminId, "reject", info.EntryKey, $"варіант: {candidate.Id}" + (string.IsNullOrWhiteSpace(reason) ? string.Empty : "; причина: " + reason));
        return new AdminActionOutcome(AdminActionResult.Done, null, null);
    }

    /// <summary>
    /// Повторно відкриває запис: знімає всі відхилення й ручний тег <c>ManualReview</c>.
    /// Якщо був затверджений переклад — скасовує затвердження (додає рішення <see cref="DecisionKind.Revoke"/>).
    /// </summary>
    public AdminActionOutcome AdminReopen(string entryKey, string adminId, bool isAdmin, string? comment = null)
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

        EntryInfo info = details.Info;
        DateTimeOffset now = _time.GetUtcNow();
        int restores = _rejections?.RestoreAll(info.EntryKey) ?? 0;
        bool untagged = _tags?.SetManualReview(info.EntryKey, enabled: false, adminId, now) ?? false;

        DecisionOutcome? revoked = null;
        if (info.Approved is not null)
        {
            revoked = _workflow.RevokeByAdmin(info, details.SourceHash, adminId, comment);
        }

        RecordAudit(adminId, "reopen", info.EntryKey,
            $"знято відхилень: {restores}; тег знято: {(untagged ? "так" : "ні")}; затвердження скасовано: {(revoked?.Success == true ? "так" : "ні")}");
        return new AdminActionOutcome(AdminActionResult.Done, revoked?.Reason, revoked?.Decision);
    }

    /// <summary>Ставить або знімає ручний тег <c>ManualReview</c>.</summary>
    public AdminActionOutcome AdminReview(string entryKey, bool enabled, string adminId, bool isAdmin)
    {
        if (!isAdmin)
        {
            return new AdminActionOutcome(AdminActionResult.NotAllowed, null, null);
        }

        if (_tags is null)
        {
            return new AdminActionOutcome(AdminActionResult.NotAvailable, null, null);
        }

        EntryDetails? details = _catalog.FindFlexible(entryKey);
        if (details is null)
        {
            return new AdminActionOutcome(AdminActionResult.EntryNotFound, null, null);
        }

        bool ok = _tags.SetManualReview(details.Info.EntryKey, enabled, adminId, _time.GetUtcNow());
        if (!ok)
        {
            return new AdminActionOutcome(AdminActionResult.EntryNotFound, null, null);
        }

        RecordAudit(adminId, enabled ? "review_on" : "review_off", details.Info.EntryKey, null);
        return new AdminActionOutcome(AdminActionResult.Done, null, null);
    }

    /// <summary>Додає щойно збережену пропозицію варіантом до відкритого голосування за записом.</summary>
    public PollOptionAddResult AddProposalToVoting(string entryKey, TranslationProposal proposal)
    {
        ArgumentNullException.ThrowIfNull(proposal);
        return _workflow.AddProposalToOpenVoting(entryKey, proposal.Id, proposal.Text);
    }

    private void RecordAudit(string actorId, string action, string? entryKey, string? details) =>
        _audit?.Record(new AuditEntry(actorId, action, entryKey, details, _time.GetUtcNow()));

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

    public static string Explain(AdminActionResult result) => result switch
    {
        AdminActionResult.Done => "Готово.",
        AdminActionResult.EntryNotFound => "Такого запису немає в поточному англійському джерелі.",
        AdminActionResult.CandidateNotFound => "Такого активного варіанта немає.",
        AdminActionResult.NotAllowed => "Недостатньо прав.",
        AdminActionResult.NotAvailable => "Дія недоступна без підключеної бази даних.",
        _ => "Невідома причина.",
    };
}

/// <summary>Каталог у пам'яті для тестів і запуску без БД. Пошук за токеном — за заздалегідь побудованим індексом.</summary>
public sealed class InMemoryEntryCatalog : IEntryCatalog
{
    private readonly Dictionary<string, EntryDetails> _entries;
    private readonly Dictionary<string, EntryDetails> _byToken;
    private readonly IReadOnlyList<EntryInfo> _all;

    public InMemoryEntryCatalog(IEnumerable<EntryDetails> entries)
    {
        _entries = entries.ToDictionary(e => e.Info.EntryKey, StringComparer.Ordinal);
        _byToken = _entries.Values.ToDictionary(e => EntryToken.Of(e.Info.EntryKey), StringComparer.Ordinal);
        _all = _entries.Values.Select(e => e.Info).ToList();
    }

    public EntryDetails? Find(string entryKey) => _entries.GetValueOrDefault(entryKey);

    public IReadOnlyList<EntryInfo> All() => _all;

    public EntryDetails? FindByToken(string token) => _byToken.GetValueOrDefault(token);

    public IReadOnlyList<EntryContextLine> GetContextLines(string entryKey)
    {
        if (!_entries.TryGetValue(entryKey, out EntryDetails? current) || string.IsNullOrWhiteSpace(current.FilePath) || current.Line is null)
        {
            return Array.Empty<EntryContextLine>();
        }

        string file = current.FilePath!;
        List<EntryDetails> ordered = _entries.Values
            .Where(e => string.Equals(e.FilePath, file, StringComparison.Ordinal) && e.Line is not null)
            .OrderBy(e => e.Line)
            .ThenBy(e => e.Info.EntryKey, StringComparer.Ordinal)
            .ToList();
        int idx = ordered.FindIndex(e => string.Equals(e.Info.EntryKey, entryKey, StringComparison.Ordinal));
        if (idx < 0)
        {
            return Array.Empty<EntryContextLine>();
        }

        const int radius = 3;
        int start = Math.Max(0, idx - radius);
        int end = Math.Min(ordered.Count, idx + radius + 1);
        return ordered.GetRange(start, end - start)
            .Where(e => !string.Equals(e.Info.EntryKey, entryKey, StringComparison.Ordinal))
            .Select(e => new EntryContextLine(e.Info.EntryKey, e.SourceText, e.Line))
            .ToList();
    }
}
