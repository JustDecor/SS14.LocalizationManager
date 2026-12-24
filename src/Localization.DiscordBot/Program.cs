using System.Net;
using System.Runtime.InteropServices;
using Discord;
using Discord.Interactions;
using Discord.WebSocket;
using Localization.Core.Configuration;
using Localization.DiscordBot.Configuration;
using Localization.DiscordBot.Interactions;
using Localization.Database;
using Localization.Database.Polls;
using Localization.Database.Translation;
using Localization.Manager.Points;
using Localization.Manager.Translation;
using Localization.DiscordBot.Services;
using Localization.Manager.Voting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Localization.DiscordBot;

public static class Program
{
    public static async Task<int> Main()
    {
        // Міні-HTTP-сервер для платформ, що вимагають відкритий порт (наприклад Render).
        var port = Environment.GetEnvironmentVariable("PORT") ?? "10000";
        _ = Task.Run(async () =>
        {
            try
            {
                using var listener = new HttpListener();
                listener.Prefixes.Add($"http://+:{port}/");
                listener.Start();
                while (true)
                {
                    var context = await listener.GetContextAsync();
                    var buffer = System.Text.Encoding.UTF8.GetBytes("OK");
                    context.Response.ContentLength64 = buffer.Length;
                    await context.Response.OutputStream.WriteAsync(buffer);
                    context.Response.Close();
                }
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"[render] HTTP listener failed: {ex.Message}");
            }
        });

        // Налаштування з файлу .env (він у .gitignore). Уже задані змінні середовища мають приоритет.
        DotEnvResult env = DotEnv.Load();
        if (env.Path is not null)
        {
            Console.WriteLine($"[bot] Файл налаштувань: {env.Path} (застосовано: {env.Loaded}, уже задано раніше: {env.Skipped}).");
            foreach (string warning in env.Warnings)
                Console.Error.WriteLine($"[bot] .env: {warning}");
        }

        BotOptions options;
        try
        {
            options = BotOptions.FromEnvironment();
        }
        catch (BotConfigurationException ex)
        {
            Console.Error.WriteLine("Помилка конфігурації:");
            foreach (var error in ex.Errors)
                Console.Error.WriteLine($"  - {error}");
            return 1;
        }

        var catalog = new TemplateCatalog();
        if (options.TemplatesPath is not null)
        {
            try
            {
                catalog.LoadJson(await File.ReadAllTextAsync(options.TemplatesPath));
                Console.WriteLine($"[bot] Шаблони завантажено з {options.TemplatesPath}.");
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"Не вдалося завантажити шаблони з '{options.TemplatesPath}': {ex.Message}");
                if (ex is PollValidationException validation)
                    foreach (var error in validation.Errors)
                        Console.Error.WriteLine($"  - {error}");
                return 1;
            }
        }

        IPollStore? store = null;
        Func<LocalizationDbContext>? contextFactory = null;
        if (options.DatabaseConnection is not null)
        {
            try
            {
                // Під час розгортання (контейнер, нова VM) схема створюється сама.
                // Вимкнути можна через LOCALIZATION_DB_AUTO_MIGRATE=false.
                if (options.DatabaseAutoMigrate)
                {
                    var dbOptions = new DbContextOptionsBuilder<LocalizationDbContext>()
                        .UseNpgsql(options.DatabaseConnection)
                        .Options;
                    using var db = new LocalizationDbContext(dbOptions);
                    db.Database.Migrate();
                    Console.WriteLine("[bot] Міграції бази даних застосовано.");
                }

                contextFactory = PollStoreFactory.CreateNpgsqlContextFactory(options.DatabaseConnection);
                store = new EfPollStore(contextFactory);
            }
            catch (Exception ex)
            {
                // Не продовжуємо «в пам'яті» мовчки: власник очікує, що голосування збережуться.
                Console.Error.WriteLine($"Не вдалося підготувати базу даних: {ex.Message}");
                return 1;
            }
        }
        else
        {
            Console.Error.WriteLine(
                "[bot] УВАГА: LOCALIZATION_DB_CONNECTION не задано — голосування зберігаються лише в пам'яті і зникнуть після перезапуску.");
        }

        var engine = new VoteEngine(store: store);
        var registry = new PollRegistry(engine, options.MaxActivePolls);
        if (store is not null)
        {
            var restored = registry.RestoreFrom(store);
            Console.WriteLine($"[bot] Відновлено голосувань із бази: {restored} (відкритих: {registry.OpenPolls().Count}).");
        }

        // Каталог записів, рішення й пропозиції: у БД, якщо вона підключена; інакше порожній каталог у пам'яті
        // (команди /localization працюватимуть, але записів не знайдуть).
        IDecisionStore decisions;
        IProposalStore proposals;
        IEntryCatalog entryCatalog;
        IEntryShowStore shows;
        ICandidateRejectionStore rejections;
        IEntryTagStore? tags;
        IBotSettingsStore settings;
        IAuditLog audit;
        if (contextFactory is not null)
        {
            decisions = new EfDecisionStore(contextFactory);
            proposals = new EfProposalStore(contextFactory);
            shows = new EfEntryShowStore(contextFactory);
            rejections = new EfCandidateRejectionStore(contextFactory);
            tags = new EfEntryTagStore(contextFactory);
            settings = new EfBotSettingsStore(contextFactory);
            audit = new EfAuditLog(contextFactory);
            entryCatalog = new DbEntryCatalog(contextFactory, proposals, registry, shows: shows, rejections: rejections);
        }
        else
        {
            decisions = new InMemoryDecisionStore();
            proposals = new InMemoryProposalStore();
            shows = new InMemoryEntryShowStore();
            rejections = new InMemoryCandidateRejectionStore();
            tags = null;
            settings = new InMemoryBotSettingsStore();
            audit = new InMemoryAuditLog();
            entryCatalog = new InMemoryEntryCatalog(Array.Empty<EntryDetails>());
            Console.Error.WriteLine("[bot] УВАГА: без бази даних каталог записів порожній — /localization не знаходитиме записів.");
        }

        var workflow = new TranslationWorkflow(engine, registry, decisions);
        var entryCommands = new EntryCommandService(entryCatalog, workflow, decisions,
            rejections: rejections, proposals: proposals, tags: tags, audit: audit);
        var proposalService = new ProposalService(entryCatalog, proposals, new FtlProposalValidator());
        Console.WriteLine(options.RecreateDeletedPolls
            ? "[bot] Відновлення видалених голосувань: увімкнено (POLL_RECREATE_DELETED=true)."
            : "[bot] Відновлення видалених голосувань: вимкнено (POLL_RECREATE_DELETED=false).");

        var iconProvider = new EntryIconProvider(options.GameResourcesPath);
        if (iconProvider.IsConfigured)
            Console.WriteLine($"[bot] Іконки прототипів: {options.GameResourcesPath} (індекс завантажиться за потреби).");
        else
            Console.WriteLine("[bot] Іконки прототипів: вимкнено (GAME_RESOURCES_PATH не задано).");

        var points = new PointsLedger(options.PointsFile);
        if (options.PointsFile is not null)
            Console.WriteLine($"[bot] Бали активності: {options.PointsFile}.");
        else
            Console.WriteLine("[bot] Бали активності: лише в пам'яті (POINTS_FILE не задано).");

        Console.WriteLine(options.TranslatorRoleIds.Count > 0
            ? $"[bot] Роль перекладача: увімкнено (ролі: {string.Join(", ", options.TranslatorRoleIds.OrderBy(x => x))})."
            : "[bot] Роль перекладача: вимкнено (TRANSLATOR_ROLE_IDS порожній).");
        if (options.CommunityPreset is not null)
            Console.WriteLine($"[bot] Пресет спільноти: {options.CommunityPreset}.");

        await using var services = new ServiceCollection()
            .AddSingleton(options)
            .AddSingleton(engine)
            .AddSingleton(registry)
            .AddSingleton(catalog)
            .AddSingleton(entryCatalog)
            .AddSingleton(entryCommands)
            .AddSingleton(proposalService)
            .AddSingleton(shows)
            .AddSingleton(rejections)
            .AddSingleton(settings)
            .AddSingleton(audit)
            .AddSingleton(iconProvider)
            .AddSingleton(points)
            .AddSingleton<EntryPublisher>()
            .AddSingleton<AutoPublisher>()
            .AddSingleton<AccessPolicy>()
            .AddSingleton(new DiscordSocketConfig
            {
                // Достатньо Guilds: використовуються лише slash-команди та компоненти, повідомлення не читаються.
                GatewayIntents = GatewayIntents.Guilds,
            })
            .AddSingleton<DiscordSocketClient>()
            .AddSingleton(sp => new InteractionService(
                sp.GetRequiredService<DiscordSocketClient>(),
                new InteractionServiceConfig()))
            .AddSingleton<PollMessagePublisher>()
            .AddSingleton<InteractionHandler>()
            .AddSingleton(sp => new PollCloser(
                sp.GetRequiredService<PollRegistry>(),
                sp.GetRequiredService<PollMessagePublisher>(),
                options.CloseCheckInterval,
                entryCommands,
                engine,
                options.RecreateDeletedPolls))
            .BuildServiceProvider();

        var client = services.GetRequiredService<DiscordSocketClient>();
        client.Log += message =>
        {
            Console.WriteLine(message.ToString());
            return Task.CompletedTask;
        };

        await services.GetRequiredService<InteractionHandler>().InitializeAsync();

        using var cts = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            cts.Cancel();
        };
        // docker stop надсилає SIGTERM. Якщо платформа не підтримує — лишається лише Ctrl+C.
        PosixSignalRegistration? sigterm = null;
        try
        {
            sigterm = PosixSignalRegistration.Create(PosixSignal.SIGTERM, context =>
            {
                context.Cancel = true;
                cts.Cancel();
            });
        }
        catch (PlatformNotSupportedException)
        {
        }

        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        client.Ready += () =>
        {
            ready.TrySetResult();
            return Task.CompletedTask;
        };

        await client.LoginAsync(TokenType.Bot, options.Token);
        await client.StartAsync();

        var closer = services.GetRequiredService<PollCloser>();
        if (store is not null)
        {
            // Відновлення робимо, коли кеш Discord готовий (канали доступні); без Ready чекаємо щонайбільше 90 с.
            try
            {
                await Task.WhenAny(ready.Task, Task.Delay(TimeSpan.FromSeconds(90), cts.Token));
            }
            catch (OperationCanceledException)
            {
            }

            var unpublished = StartupRecovery.CloseUnpublished(registry, engine);
            var refreshed = await StartupRecovery.ResyncOpenAsync(registry, services.GetRequiredService<PollMessagePublisher>());
            closer.EnqueueUnannounced();
            Console.WriteLine($"[bot] Відновлення: неопублікованих закрито {unpublished}, повідомлень оновлено {refreshed}.");
            await closer.TickAsync(); // одразу закриває прострочені й оголошує неоголошені
        }

        // Автоматизація: сама публікує наступний запис черги, коли задано AUTO_PUBLISH_MINUTES і канал.
        AutoPublisher autoPublisher = services.GetRequiredService<AutoPublisher>();
        if (autoPublisher.Enabled)
        {
            Console.WriteLine($"[bot] Автопублікація: кожні {autoPublisher.Interval.TotalMinutes:0.#} хв у канал {autoPublisher.ChannelId}.");
            _ = autoPublisher.RunAsync(cts.Token);
        }
        else
        {
            Console.WriteLine("[bot] Автопублікацію вимкнено (AUTO_PUBLISH_MINUTES=0 або немає DISCORD_POLL_CHANNEL_ID).");
        }

        Console.WriteLine("[bot] Запущено. Ctrl+C для зупинки.");
        await closer.RunAsync(cts.Token);

        Console.WriteLine("[bot] Зупинка…");
        sigterm?.Dispose();
        await client.StopAsync();
        return 0;
    }
}
