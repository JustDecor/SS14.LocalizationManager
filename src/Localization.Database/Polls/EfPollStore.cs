using System.Text.Json;
using System.Text.Json.Serialization;
using Localization.Database.Entities;
using Localization.Manager.Voting;
using Microsoft.EntityFrameworkCore;

namespace Localization.Database.Polls;

/// <summary>
/// Журнал голосувань у базі даних (<see cref="IPollStore"/>). Кожна операція — окремий короткий
/// <see cref="LocalizationDbContext"/> і одна транзакція <c>SaveChanges</c>, тому збій між операціями
/// лишає базу в узгодженому стані. Методи синхронні: engine викликає їх під lock голосування (write-ahead).
/// </summary>
public sealed class EfPollStore : IPollStore
{
    private static readonly JsonSerializerOptions Json = new()
    {
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly Func<LocalizationDbContext> _contextFactory;

    public EfPollStore(Func<LocalizationDbContext> contextFactory)
    {
        _contextFactory = contextFactory ?? throw new ArgumentNullException(nameof(contextFactory));
    }

    public void PollCreated(PollSnapshot s)
    {
        using var db = _contextFactory();
        db.Polls.Add(new PollEntity
        {
            Id = s.Id,
            Title = s.Title,
            Description = s.Description,
            SubjectKey = s.SubjectKey,
            TemplateName = s.TemplateName,
            CreatedBy = s.CreatedBy,
            OptionsJson = JsonSerializer.Serialize(s.Options, Json),
            PolicyJson = JsonSerializer.Serialize(s.Policy, Json),
            OpensAt = s.OpensAt.ToUniversalTime(),
            ClosesAt = s.ClosesAt.ToUniversalTime(),
            Status = s.Status.ToString(),
            ClosedAt = s.ClosedAt?.ToUniversalTime(),
            CreatedAt = DateTimeOffset.UtcNow,
        });

        foreach (var ballot in s.Ballots)
            db.PollBallots.Add(ToEntity(s.Id, ballot));

        var sequence = 0;
        foreach (var result in s.Results)
            db.PollResults.Add(new PollResultEntity
            {
                PollId = s.Id,
                Sequence = ++sequence,
                ResultJson = JsonSerializer.Serialize(result, Json),
                RecordedAt = DateTimeOffset.UtcNow,
            });

        foreach (var (key, value) in s.Metadata)
            db.PollMetadata.Add(new PollMetadataEntity { PollId = s.Id, Key = key, Value = value });

        db.SaveChanges();
    }

    public void BallotCast(Guid pollId, BallotRecord ballot)
    {
        using var db = _contextFactory();
        db.PollBallots.Add(ToEntity(pollId, ballot));
        db.SaveChanges();
    }

    public void ResultAdded(Guid pollId, VoteResult result, DateTimeOffset? closedAt)
    {
        using var db = _contextFactory();
        var poll = db.Polls.SingleOrDefault(p => p.Id == pollId)
            ?? throw new InvalidOperationException($"Голосування {pollId} не збережено.");

        var next = db.PollResults.Count(r => r.PollId == pollId) + 1;
        db.PollResults.Add(new PollResultEntity
        {
            PollId = pollId,
            Sequence = next,
            ResultJson = JsonSerializer.Serialize(result, Json),
            RecordedAt = DateTimeOffset.UtcNow,
        });

        if (closedAt is not null)
        {
            poll.Status = PollStatus.Closed.ToString();
            poll.ClosedAt = closedAt.Value.ToUniversalTime();
        }

        db.SaveChanges();
    }

    public void MetadataSet(Guid pollId, string key, string value)
    {
        using var db = _contextFactory();
        var existing = db.PollMetadata.SingleOrDefault(m => m.PollId == pollId && m.Key == key);
        if (existing is null)
            db.PollMetadata.Add(new PollMetadataEntity { PollId = pollId, Key = key, Value = value });
        else
            existing.Value = value;
        db.SaveChanges();
    }

    public void OptionsUpdated(Guid pollId, IReadOnlyList<PollOption> options)
    {
        using var db = _contextFactory();
        var poll = db.Polls.SingleOrDefault(p => p.Id == pollId)
            ?? throw new InvalidOperationException($"Голосування {pollId} не збережено.");
        poll.OptionsJson = JsonSerializer.Serialize(options, Json);
        db.SaveChanges();
    }

    public IReadOnlyList<PollSnapshot> LoadAll()
    {
        using var db = _contextFactory();

        // Сортування в пам'яті: SQLite (тести) не вміє ORDER BY за DateTimeOffset.
        var polls = db.Polls.AsNoTracking().ToList().OrderBy(p => p.CreatedAt).ToList();
        var ballots = db.PollBallots.AsNoTracking().OrderBy(b => b.PollId).ThenBy(b => b.Sequence).ToList()
            .GroupBy(b => b.PollId).ToDictionary(g => g.Key, g => g.ToList());
        var results = db.PollResults.AsNoTracking().OrderBy(r => r.PollId).ThenBy(r => r.Sequence).ToList()
            .GroupBy(r => r.PollId).ToDictionary(g => g.Key, g => g.ToList());
        var metadata = db.PollMetadata.AsNoTracking().ToList()
            .GroupBy(m => m.PollId).ToDictionary(g => g.Key, g => g.ToList());

        var snapshots = new List<PollSnapshot>(polls.Count);
        foreach (var p in polls)
        {
            snapshots.Add(new PollSnapshot(
                p.Id,
                p.Title,
                p.Description,
                p.SubjectKey,
                p.TemplateName,
                p.CreatedBy,
                JsonSerializer.Deserialize<List<PollOption>>(p.OptionsJson, Json)!,
                JsonSerializer.Deserialize<VotePolicy>(p.PolicyJson, Json)!,
                p.OpensAt,
                p.ClosesAt,
                Enum.Parse<PollStatus>(p.Status),
                p.ClosedAt,
                (ballots.GetValueOrDefault(p.Id) ?? new())
                    .Select(b => new BallotRecord(
                        b.Sequence,
                        b.VoterId,
                        JsonSerializer.Deserialize<List<string>>(b.OptionIdsJson, Json)!,
                        b.CastAt))
                    .ToList(),
                (results.GetValueOrDefault(p.Id) ?? new())
                    .Select(r => JsonSerializer.Deserialize<VoteResult>(r.ResultJson, Json)!)
                    .ToList(),
                (metadata.GetValueOrDefault(p.Id) ?? new())
                    .ToDictionary(m => m.Key, m => m.Value, StringComparer.Ordinal)));
        }

        return snapshots;
    }

    private static PollBallotEntity ToEntity(Guid pollId, BallotRecord ballot) => new()
    {
        PollId = pollId,
        Sequence = (int)ballot.Sequence,
        VoterId = ballot.VoterId,
        OptionIdsJson = JsonSerializer.Serialize(ballot.OptionIds, Json),
        CastAt = ballot.CastAt.ToUniversalTime(),
    };
}
