using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Localization.Database;

/// <summary>
/// Лише для інструментів часу проєктування (<c>dotnet ef migrations add</c>): створення міграцій не потребує живої бази.
/// Рядок підключення береться зі змінної середовища; значення за замовчуванням — шаблон без секретів.
/// </summary>
public sealed class LocalizationDbContextFactory : IDesignTimeDbContextFactory<LocalizationDbContext>
{
    public const string ConnectionStringVariable = "LOCALIZATION_DB_CONNECTION";

    public LocalizationDbContext CreateDbContext(string[] args)
    {
        string connectionString = Environment.GetEnvironmentVariable(ConnectionStringVariable)
            ?? "Host=localhost;Port=5432;Database=ss14_localization;Username=localization;Password=change-me";

        DbContextOptions<LocalizationDbContext> options = new DbContextOptionsBuilder<LocalizationDbContext>()
            .UseNpgsql(connectionString)
            .Options;
        return new LocalizationDbContext(options);
    }
}
