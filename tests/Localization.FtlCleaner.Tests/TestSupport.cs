using System.Text;

namespace Localization.FtlCleaner.Tests;

/// <summary>Тимчасовий каталог, який видаляється після тесту.</summary>
internal sealed class TempDir : IDisposable
{
    public TempDir()
    {
        Root = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "ftl-cleaner-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Root);
    }

    public string Root { get; }

    public string Combine(params string[] parts) => System.IO.Path.Combine(new[] { Root }.Concat(parts).ToArray());

    /// <summary>Записує UTF-8 без BOM; повертає повний шлях.</summary>
    public string Write(string relative, string content)
    {
        string full = Combine(relative.Split('/'));
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(full)!);
        File.WriteAllText(full, content, new UTF8Encoding(false));
        return full;
    }

    public string Read(string relative) => File.ReadAllText(Combine(relative.Split('/')), Encoding.UTF8);

    public void Dispose()
    {
        try
        {
            Directory.Delete(Root, true);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}

/// <summary>Тексти FTL для тестів.</summary>
internal static class Samples
{
    /// <summary>
    /// Той самий зміст, що й <c>Fixtures/basic/05-invalid-syntax.ftl</c> у FtlReader.Tests:
    /// CLI scan на ньому дав 2 синтаксичні помилки FTL001.
    /// </summary>
    public const string InvalidSyntax =
        "# One valid entry before the errors: the Reader must still return it\n"
        + "valid-before = I am fine.\n"
        + "\n"
        + "# Unclosed placeable\n"
        + "broken-unclosed = Value { $x\n"
        + "\n"
        + "# Missing identifier\n"
        + "= value without identifier\n"
        + "\n"
        + "# Valid entry after the errors: the Reader must still return it\n"
        + "valid-after = I am fine too.\n";

    public const string Clean = "first = One\nsecond = Two\n";
}
