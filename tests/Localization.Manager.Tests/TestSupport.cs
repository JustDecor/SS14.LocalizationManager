using Localization.Manager.Voting;

namespace Localization.Manager.Tests;

internal sealed class ManualTimeProvider : TimeProvider
{
    private DateTimeOffset _now;

    public ManualTimeProvider(DateTimeOffset start) => _now = start;

    public override DateTimeOffset GetUtcNow() => _now;

    public void Advance(TimeSpan by) => _now += by;
}

internal sealed class Fixture
{
    public ManualTimeProvider Time { get; } = new(new DateTimeOffset(2026, 12, 12, 8, 0, 0, TimeSpan.Zero));
    public VoteEngine Engine { get; }

    public Fixture() => Engine = new VoteEngine(Time);

    public Poll NewPoll(VotePolicy? policy = null, int optionCount = 2, string author = "author", string? subject = null)
    {
        var options = Enumerable.Range(1, optionCount).Select(i => new PollOption($"o{i}", $"Option {i}")).ToList();
        return Engine.CreatePoll(new CreatePollRequest
        {
            Title = "Test",
            CreatedBy = author,
            Options = options,
            Policy = policy ?? new VotePolicy(),
            SubjectKey = subject,
        });
    }

    public CastResult Vote(Poll poll, string voter, params string[] options) =>
        Engine.Cast(poll, new Voter(voter), options);

    /// <summary>Кожен рядок: (кількість голосуючих, варіант).</summary>
    public void Votes(Poll poll, string option, int count, string prefix)
    {
        for (var i = 0; i < count; i++)
            Assert.True(Vote(poll, $"{prefix}{i}", option).Success);
    }
}
