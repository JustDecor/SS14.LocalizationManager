using Localization.RepositoryScanner.Configuration;

namespace Localization.RepositoryScanner.Tests;

public sealed class ConfigTests
{
    private const string Valid = """
        {
          // коментарі дозволені
          "main": { "name": "main-en", "gitUrl": "https://github.com/o/r.git", "branch": "master", "localePath": "Resources/Locale/en-US" },
          "sources": [
            { "name": "a", "gitUrl": "https://github.com/o/a.git", "branch": "feat/x", "localePath": "Resources/Locale/uk-UA" },
          ]
        }
        """;

    [Fact]
    public void Parses_valid_config_case_insensitively()
    {
        RepositoryConfig config = RepositoryConfigLoader.Parse(Valid);
        Assert.Equal("main-en", config.Main.Name);
        Assert.Single(config.Sources);
        Assert.Equal("feat/x", config.Sources[0].Branch);
        Assert.True(config.Sources[0].Enabled);
    }

    [Theory]
    [InlineData("file:///etc/passwd")]
    [InlineData("ext::sh -c touch /tmp/x")]
    [InlineData("--upload-pack=evil")]
    [InlineData("git@github.com:o/r.git")]
    public void Rejects_non_http_urls(string url)
    {
        string json = Valid.Replace("https://github.com/o/a.git", url);
        InvalidDataException ex = Assert.Throws<InvalidDataException>(() => RepositoryConfigLoader.Parse(json));
        Assert.Contains("gitUrl", ex.Message);
    }

    [Theory]
    [InlineData("../outside")]
    [InlineData("/abs/path")]
    [InlineData("a/../../b")]
    [InlineData("")]
    public void Rejects_unsafe_locale_paths(string path)
    {
        string json = Valid.Replace("Resources/Locale/uk-UA", path);
        Assert.Throws<InvalidDataException>(() => RepositoryConfigLoader.Parse(json));
    }

    [Fact]
    public void Rejects_duplicate_names_ignoring_case()
    {
        string json = Valid.Replace("\"name\": \"a\"", "\"name\": \"MAIN-EN\"");
        InvalidDataException ex = Assert.Throws<InvalidDataException>(() => RepositoryConfigLoader.Parse(json));
        Assert.Contains("повторюється", ex.Message);
    }

    [Fact]
    public void Rejects_branch_starting_with_dash()
    {
        string json = Valid.Replace("feat/x", "-evil");
        Assert.Throws<InvalidDataException>(() => RepositoryConfigLoader.Parse(json));
    }

    [Fact]
    public void Rejects_invalid_json()
    {
        Assert.Throws<InvalidDataException>(() => RepositoryConfigLoader.Parse("{ not json"));
    }
}
