using Localization.DiscordBot.Services;
using Localization.Manager.Voting;

namespace Localization.DiscordBot.Tests;

public sealed class StartupRecoveryTests
{
    private static Poll NewPoll(PollRegistry registry, string subject) =>
        registry.Create(new CreatePollRequest
        {
            Title = "T",
            CreatedBy = "author",
            SubjectKey = subject,
            Options = new[] { new PollOption("o1", "A"), new PollOption("o2", "B") },
            Policy = new VotePolicy(),
        });

    [Fact]
    public void CloseUnpublished_closes_only_open_polls_without_discord_message()
    {
        var engine = new VoteEngine();
        var registry = new PollRegistry(engine);
        var orphan = NewPoll(registry, "orphan");
        var published = NewPoll(registry, "published");
        engine.SetMetadata(published, PollMessagePublisher.ChannelKey, "1");
        engine.SetMetadata(published, PollMessagePublisher.MessageKey, "2");

        var closed = StartupRecovery.CloseUnpublished(registry, engine);

        Assert.Equal(1, closed);
        Assert.Equal(PollStatus.Closed, orphan.Status);
        Assert.Equal(PollStatus.Open, published.Status);
        Assert.Equal(0, StartupRecovery.CloseUnpublished(registry, engine)); // ідемпотентно
    }

    [Fact]
    public void Database_connection_is_optional_and_read_from_environment()
    {
        Assert.Null(Env.Valid().DatabaseConnection);

        var options = Env.Valid(("LOCALIZATION_DB_CONNECTION", "Host=db;Database=x"));

        Assert.Equal("Host=db;Database=x", options.DatabaseConnection);
        Assert.DoesNotContain("Host=db", options.ToString());
    }
}
