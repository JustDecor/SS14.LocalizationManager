using Localization.Cli;

namespace Localization.RepositoryScanner.Tests;

public sealed class CliTests
{
    [Fact]
    public void Repos_without_arguments_is_usage_error()
    {
        var output = new StringWriter();
        var error = new StringWriter();
        int code = Program.Run(new[] { "repos" }, output, error);
        Assert.Equal(2, code);
        Assert.Contains("repos compare", error.ToString());
    }

    [Fact]
    public void Repos_compare_with_missing_config_file_fails_without_crashing()
    {
        var output = new StringWriter();
        var error = new StringWriter();
        string missing = Path.Combine(Path.GetTempPath(), "no-such-config-" + Guid.NewGuid().ToString("N") + ".json");
        int code = Program.Run(new[] { "repos", "compare", "--config", missing }, output, error);
        Assert.Equal(3, code);
    }

    [Fact]
    public void Repos_compare_with_invalid_config_reports_problem()
    {
        string path = Path.Combine(Path.GetTempPath(), "bad-config-" + Guid.NewGuid().ToString("N") + ".json");
        File.WriteAllText(path, "{ \"main\": { \"name\": \"m\", \"gitUrl\": \"file:///x\", \"localePath\": \"a\" } }");
        try
        {
            var output = new StringWriter();
            var error = new StringWriter();
            int code = Program.Run(new[] { "repos", "compare", "--config", path }, output, error);
            Assert.Equal(3, code);
            Assert.Contains("gitUrl", error.ToString());
        }
        finally
        {
            File.Delete(path);
        }
    }
}
