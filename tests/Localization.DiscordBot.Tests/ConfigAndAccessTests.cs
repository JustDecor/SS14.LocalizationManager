using Localization.DiscordBot.Configuration;
using Localization.DiscordBot.Services;
using Localization.Manager.Voting;

namespace Localization.DiscordBot.Tests;

internal static class Env
{
    public static Func<string, string?> Of(params (string Key, string Value)[] pairs)
    {
        var map = pairs.ToDictionary(p => p.Key, p => p.Value);
        return name => map.GetValueOrDefault(name);
    }

    public static BotOptions Valid(params (string Key, string Value)[] extra)
    {
        var baseline = new List<(string, string)>
        {
            ("DISCORD_BOT_TOKEN", "secret-token"),
            ("DISCORD_ADMIN_ROLE_IDS", "100,200"),
            ("DISCORD_ADMIN_USER_IDS", "7"),
        };
        foreach (var e in extra)
        {
            baseline.RemoveAll(b => b.Item1 == e.Key);
            baseline.Add(e);
        }
        return BotOptions.Parse(Of(baseline.ToArray()));
    }
}

public class BotOptionsTests
{
    [Fact]
    public void Valid_Minimal_Parses_WithDefaults()
    {
        var o = Env.Valid();
        Assert.Equal("secret-token", o.Token);
        Assert.Null(o.GuildId);
        Assert.Null(o.PollChannelId);
        Assert.Equal(new ulong[] { 100, 200 }, o.AdminRoleIds.OrderBy(x => x));
        Assert.Equal(new ulong[] { 7 }, o.AdminUserIds);
        Assert.Empty(o.PollCreatorRoleIds);
        Assert.Equal(0, o.MaxActivePolls);
        Assert.Equal(TimeSpan.FromSeconds(30), o.CloseCheckInterval);
        Assert.True(o.RecreateDeletedPolls);
        // Нові налаштування черги й автоматизації: типові значення без змін у .env.
        Assert.Equal(TimeSpan.FromDays(7), o.QueueRepeatInterval);
        Assert.True(o.QueuePreferVariants);
        Assert.True(o.QueueDemoteManualReview);
        Assert.Equal(0, o.QueueMinVariants);
        Assert.Equal(10, o.QueueDefaultLimit);
        Assert.Equal(TimeSpan.Zero, o.AutoPublishInterval);
        Assert.Equal(TimeSpan.FromDays(7), o.Queue.RepeatShowInterval);
    }

    [Fact]
    public void AllValues_Parse()
    {
        var o = Env.Valid(
            ("DISCORD_GUILD_ID", "111"),
            ("DISCORD_POLL_CHANNEL_ID", "222"),
            ("POLL_CREATOR_ROLE_IDS", "5; 6"),
            ("POLL_TEMPLATES_PATH", "/data/templates.json"),
            ("MAX_ACTIVE_POLLS", "2"),
            ("POLL_CHECK_INTERVAL_SECONDS", "10"),
            ("POLL_RECREATE_DELETED", "false"),
            ("QUEUE_REPEAT_DAYS", "3"),
            ("QUEUE_PREFER_VARIANTS", "false"),
            ("QUEUE_DEMOTE_MANUAL_REVIEW", "0"),
            ("QUEUE_MIN_VARIANTS", "2"),
            ("QUEUE_DEFAULT_LIMIT", "5"),
            ("AUTO_PUBLISH_MINUTES", "30"));

        Assert.Equal(111UL, o.GuildId);
        Assert.Equal(222UL, o.PollChannelId);
        Assert.Equal(new ulong[] { 5, 6 }, o.PollCreatorRoleIds.OrderBy(x => x));
        Assert.Equal("/data/templates.json", o.TemplatesPath);
        Assert.Equal(2, o.MaxActivePolls);
        Assert.Equal(TimeSpan.FromSeconds(10), o.CloseCheckInterval);
        Assert.False(o.RecreateDeletedPolls);
        Assert.Equal(TimeSpan.FromDays(3), o.QueueRepeatInterval);
        Assert.False(o.QueuePreferVariants);
        Assert.False(o.QueueDemoteManualReview);
        Assert.Equal(2, o.QueueMinVariants);
        Assert.Equal(5, o.QueueDefaultLimit);
        Assert.Equal(TimeSpan.FromMinutes(30), o.AutoPublishInterval);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("PUT_TOKEN_HERE")]
    public void MissingOrPlaceholderToken_Fails(string? token)
    {
        var get = Env.Of(("DISCORD_BOT_TOKEN", token ?? ""), ("DISCORD_ADMIN_USER_IDS", "7"));
        var ex = Assert.Throws<BotConfigurationException>(() => BotOptions.Parse(get));
        Assert.Contains(ex.Errors, e => e.Contains("DISCORD_BOT_TOKEN"));
    }

    [Fact]
    public void NoAdmins_Fails()
    {
        var get = Env.Of(("DISCORD_BOT_TOKEN", "t"));
        var ex = Assert.Throws<BotConfigurationException>(() => BotOptions.Parse(get));
        Assert.Contains(ex.Errors, e => e.Contains("адмін"));
    }

    [Theory]
    [InlineData("DISCORD_GUILD_ID", "abc")]
    [InlineData("DISCORD_GUILD_ID", "0")]
    [InlineData("DISCORD_POLL_CHANNEL_ID", "-5")]
    [InlineData("DISCORD_ADMIN_ROLE_IDS", "1,x")]
    [InlineData("MAX_ACTIVE_POLLS", "-1")]
    [InlineData("MAX_ACTIVE_POLLS", "two")]
    [InlineData("POLL_CHECK_INTERVAL_SECONDS", "0")]
    [InlineData("POLL_CHECK_INTERVAL_SECONDS", "99999")]
    [InlineData("POLL_RECREATE_DELETED", "maybe")]
    [InlineData("QUEUE_REPEAT_DAYS", "0")]
    [InlineData("QUEUE_MIN_VARIANTS", "-1")]
    [InlineData("QUEUE_DEFAULT_LIMIT", "26")]
    [InlineData("QUEUE_PREFER_VARIANTS", "maybe")]
    [InlineData("AUTO_PUBLISH_MINUTES", "-5")]
    public void InvalidValues_Fail_AndNameTheVariable(string key, string value)
    {
        var ex = Assert.Throws<BotConfigurationException>(() => Env.Valid((key, value)));
        Assert.Contains(ex.Errors, e => e.Contains(key));
    }

    [Fact]
    public void AutoPublish_WithoutChannel_Fails()
    {
        var ex = Assert.Throws<BotConfigurationException>(() => Env.Valid(("AUTO_PUBLISH_MINUTES", "15")));
        Assert.Contains(ex.Errors, e => e.Contains("AUTO_PUBLISH_MINUTES") && e.Contains("DISCORD_POLL_CHANNEL_ID"));
    }

    [Fact]
    public void AllErrors_AreReportedTogether()
    {
        var get = Env.Of(("DISCORD_GUILD_ID", "x"), ("MAX_ACTIVE_POLLS", "y"));
        var ex = Assert.Throws<BotConfigurationException>(() => BotOptions.Parse(get));
        Assert.True(ex.Errors.Count >= 3);
    }

    [Fact]
    public void Token_IsNotExposedByToString_OrExceptionMessages()
    {
        var o = Env.Valid();
        Assert.DoesNotContain("secret-token", o.ToString());

        var ex = Assert.Throws<BotConfigurationException>(() =>
            Env.Valid(("DISCORD_GUILD_ID", "bad")));
        Assert.DoesNotContain("secret-token", ex.Message);
    }
}

public class AccessPolicyTests
{
    private static readonly ulong[] NoRoles = Array.Empty<ulong>();

    private static Poll PollBy(ulong author) =>
        new VoteEngine().CreatePoll(new CreatePollRequest
        {
            Title = "T",
            CreatedBy = author.ToString(),
            Options = TemplateCatalog.OptionsFromLabels(new[] { "A", "B" }),
            Policy = new VotePolicy(),
        });

    [Fact]
    public void Admin_ByUserId_ByRole_OrNot()
    {
        var access = new AccessPolicy(Env.Valid());
        Assert.True(access.IsAdmin(7, NoRoles));
        Assert.True(access.IsAdmin(1, new ulong[] { 3, 200 }));
        Assert.False(access.IsAdmin(1, new ulong[] { 3, 4 }));
        Assert.False(access.IsAdmin(1, NoRoles));
    }

    [Fact]
    public void CreatePolls_EveryoneWhenNoCreatorRoles()
    {
        var access = new AccessPolicy(Env.Valid());
        Assert.True(access.CanCreatePolls(1, NoRoles));
    }

    [Fact]
    public void CreatePolls_RestrictedToCreatorRolesAndAdmins()
    {
        var access = new AccessPolicy(Env.Valid(("POLL_CREATOR_ROLE_IDS", "50")));
        Assert.False(access.CanCreatePolls(1, NoRoles));
        Assert.False(access.CanCreatePolls(1, new ulong[] { 51 }));
        Assert.True(access.CanCreatePolls(1, new ulong[] { 50 }));
        Assert.True(access.CanCreatePolls(7, NoRoles)); // адмін завжди може
    }

    [Fact]
    public void Close_AuthorOrAdminOnly()
    {
        var access = new AccessPolicy(Env.Valid());
        var poll = PollBy(42);
        Assert.True(access.CanClose(42, NoRoles, poll));
        Assert.True(access.CanClose(7, NoRoles, poll));
        Assert.False(access.CanClose(43, NoRoles, poll));
    }

    [Fact]
    public void HiddenResults_AuthorOrAdminOnly()
    {
        var access = new AccessPolicy(Env.Valid());
        var poll = PollBy(42);
        Assert.True(access.CanSeeHiddenResults(42, NoRoles, poll));
        Assert.False(access.CanSeeHiddenResults(43, NoRoles, poll));
    }
}
