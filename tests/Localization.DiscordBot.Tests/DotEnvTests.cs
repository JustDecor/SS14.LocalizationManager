using Localization.Core.Configuration;

namespace Localization.DiscordBot.Tests;

public class DotEnvTests
{
    // Унікальні імена: тести не мають зачіпати справжні змінні середовища.
    private const string Key = "LOCALIZATION_TEST_DOTENV_KEY";
    private const string Kept = "LOCALIZATION_TEST_DOTENV_KEPT";

    [Fact]
    public void Parse_ReadsPairs_SkipsComments_AndStripsQuotes()
    {
        string text = "# comment\n\nexport " + Key + " = \"a b\"\nEMPTY=\n";
        var entries = DotEnv.Parse(text, out var warnings);

        Assert.Empty(warnings);
        Assert.Equal(2, entries.Count);
        Assert.Equal(Key, entries[0].Key);
        Assert.Equal("a b", entries[0].Value);
        Assert.Equal("EMPTY", entries[1].Key);
        Assert.Empty(entries[1].Value);
    }

    [Fact]
    public void Parse_ReportsBadLines_ButKeepsGoodOnes()
    {
        var entries = DotEnv.Parse("no separator\n1BAD=x\n" + Key + "=ok\n", out var warnings);

        Assert.Single(entries);
        Assert.Equal(2, warnings.Count);
        Assert.Contains(warnings, w => w.Contains("рядок 1"));
        Assert.Contains(warnings, w => w.Contains("рядок 2"));
    }

    [Fact]
    public void Apply_SetsMissing_AndKeepsExisting()
    {
        Environment.SetEnvironmentVariable(Key, null);
        Environment.SetEnvironmentVariable(Kept, "from-shell");
        try
        {
            var result = DotEnv.Apply(Key + "=from-file\n" + Kept + "=from-file\n");

            Assert.Equal("from-file", Environment.GetEnvironmentVariable(Key));
            Assert.Equal("from-shell", Environment.GetEnvironmentVariable(Kept));
            Assert.Equal(1, result.Loaded);
            Assert.Equal(1, result.Skipped);
        }
        finally
        {
            Environment.SetEnvironmentVariable(Key, null);
            Environment.SetEnvironmentVariable(Kept, null);
        }
    }

    [Fact]
    public void FindFile_WalksUpToParentDirectory()
    {
        string root = Path.Combine(Path.GetTempPath(), "dotenv-test-" + Guid.NewGuid().ToString("N"));
        string nested = Path.Combine(root, "a", "b");
        Directory.CreateDirectory(nested);
        string file = Path.Combine(root, ".env");
        File.WriteAllText(file, Key + "=1\n");
        string? previous = Environment.GetEnvironmentVariable(DotEnv.PathVariable);
        Environment.SetEnvironmentVariable(DotEnv.PathVariable, null);
        try
        {
            Assert.Equal(file, DotEnv.FindFile(nested));
        }
        finally
        {
            Environment.SetEnvironmentVariable(DotEnv.PathVariable, previous);
            Directory.Delete(root, recursive: true);
        }
    }
}
