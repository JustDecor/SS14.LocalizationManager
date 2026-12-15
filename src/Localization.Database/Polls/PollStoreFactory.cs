using Microsoft.EntityFrameworkCore;

namespace Localization.Database.Polls;

public static class PollStoreFactory
{
    /// <summary>
    /// Створює журнал голосувань у PostgreSQL. Схему не змінює: якщо міграцій немає або вони не застосовані,
    /// кидає зрозумілу помилку (бот не повинен мовчки створювати чи змінювати схему).
    /// </summary>
    public static EfPollStore CreateNpgsql(string connectionString) => new(CreateNpgsqlContextFactory(connectionString));

    /// <summary>Фабрика контекстів із тією самою перевіркою міграцій; спільна для голосувань, рішень, пропозицій і каталогу.</summary>
    public static Func<LocalizationDbContext> CreateNpgsqlContextFactory(string connectionString)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);

        DbContextOptions<LocalizationDbContext> options = new DbContextOptionsBuilder<LocalizationDbContext>()
            .UseNpgsql(connectionString)
            .Options;

        using (var db = new LocalizationDbContext(options))
        {
            if (!db.Database.GetMigrations().Any())
                throw new InvalidOperationException(
                    "У проєкті Localization.Database немає міграцій. Згенеруйте InitialCreate (docs/database.md).");

            List<string> pending = db.Database.GetPendingMigrations().ToList();
            if (pending.Count > 0)
                throw new InvalidOperationException(
                    $"У базі не застосовано міграції ({pending.Count}): виконайте `localization db migrate`.");
        }

        return () => new LocalizationDbContext(options);
    }
}
