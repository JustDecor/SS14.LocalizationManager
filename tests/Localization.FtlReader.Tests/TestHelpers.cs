using Localization.Core.Models;
using Localization.FtlReader.Extraction;

namespace Localization.FtlReader.Tests;

internal static class TestHelpers
{
    public static string FixturePath(params string[] parts) =>
        Path.Combine(new[] { AppContext.BaseDirectory, "Fixtures" }.Concat(parts).ToArray());

    public static FtlScanResult ScanFixture(params string[] parts) => new FtlScanner().Scan(FixturePath(parts));

    public static FtlEntry Get(FtlScanResult result, string entryKey) =>
        result.Entries.Single(e => e.EntryKey == entryKey);

    public static FtlFileReadResult ReadText(string text, string path = "test.ftl") =>
        new FtlFileReader().Read(path, text);
}
