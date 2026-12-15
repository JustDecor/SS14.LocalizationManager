using Localization.Core.Enums;
using Localization.Database.Entities;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Localization.Database.Tests;

/// <summary>SQLite in-memory із відкритим з'єднанням на час тесту. Це не PostgreSQL: перевіряються модель і обмеження, а не специфіка Npgsql.</summary>
internal sealed class TestDb : IDisposable
{
    private readonly SqliteConnection _connection;

    public TestDb()
    {
        _connection = new SqliteConnection("DataSource=:memory:");
        _connection.Open();
        using (SqliteCommand pragma = _connection.CreateCommand())
        {
            pragma.CommandText = "PRAGMA foreign_keys = ON;";
            pragma.ExecuteNonQuery();
        }

        using LocalizationDbContext context = CreateContext();
        context.Database.EnsureCreated();
    }

    public LocalizationDbContext CreateContext() =>
        new(new DbContextOptionsBuilder<LocalizationDbContext>().UseSqlite(_connection).Options);

    public void Dispose() => _connection.Dispose();

    public static DateTimeOffset Now => new(2026, 12, 12, 12, 0, 0, TimeSpan.Zero);

    public static Repository NewRepository(string name = "main", RepositoryRole role = RepositoryRole.Main) => new()
    {
        Name = name,
        GitUrl = "https://example.com/" + name + ".git",
        Branch = "master",
        LocalePath = "Resources/Locale/en-US",
        Role = role,
        CreatedAt = Now,
        UpdatedAt = Now,
    };

    public static RepositoryScan NewScan(Repository repository) => new()
    {
        Repository = repository,
        Status = ScanStatus.Completed,
        CommitHash = new string('a', 40),
        StartedAt = Now,
        FinishedAt = Now,
    };

    public static LocalizationEntry NewEntry(string key = "Message:a") => new()
    {
        EntryKey = key,
        EntryKind = EntryKind.Message,
        FluentId = key.Split(':')[1],
        SourceText = "A",
        RawSource = "a = A",
        EntryRawSource = "a = A",
        AstJson = "{}",
        StructureSignature = "v=|m=|t=|f=|x=|p=0|s=0",
        SourceHash = "hash-1",
        RelativeFilePath = "f.ftl",
        StartLine = 1,
        EndLine = 1,
        CreatedAt = Now,
        UpdatedAt = Now,
    };

    public static ServerTranslationCandidate NewCandidate(LocalizationEntry entry, Repository repository) => new()
    {
        Entry = entry,
        Repository = repository,
        Text = "Привіт",
        RawSource = "a = Привіт",
        AstJson = "{}",
        StructureSignature = "v=|m=|t=|f=|x=|p=0|s=0",
        TextHash = "text-hash",
        Quality = CandidateQuality.Usable,
        CommitHash = new string('b', 40),
        RelativeFilePath = "uk.ftl",
        StartLine = 1,
        EndLine = 1,
        SourceHashAtImport = "hash-1",
        FirstSeenAt = Now,
        LastSeenAt = Now,
    };
}
