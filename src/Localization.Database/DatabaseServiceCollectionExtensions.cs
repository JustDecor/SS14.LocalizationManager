using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Localization.Database;

public static class DatabaseServiceCollectionExtensions
{
    /// <summary>Реєструє <see cref="LocalizationDbContext"/> для PostgreSQL.</summary>
    public static IServiceCollection AddLocalizationDatabase(this IServiceCollection services, string connectionString)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        return services.AddDbContext<LocalizationDbContext>(options => options.UseNpgsql(connectionString));
    }
}
