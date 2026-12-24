using System.Diagnostics;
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
using Localization.RepositoryScanner.Prototypes;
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

        // Якщо GAME_RESOURCES_PATH не задано або невалідний — спробувати автоклонувати sparse-клон Panta-Rhei
        // (потрібен git у середовищі, напр. образ бота). Це дає іконки на Render без ручного клону.
        string? gameResourcesPath = options.GameResourcesPath;
        if (string.IsNullOrWhiteSpace(gameResourcesPath) && IsPantaRheiAutoCloneEnabled())
        {
            gameResourcesPath = EnsurePantaRheiClone();
        }
        else if (!string.IsNullOrWhiteSpace(gameResourcesPath)
                 && !PrototypeIconCatalog.TryOpen(gameResourcesPath, out _, out _))
        {
            Console.Error.WriteLine($"[bot] GAME_RESOURCES_PATH '{gameResourcesPath}' не містить Prototypes — іконки вимкнено.");
            gameResourcesPath = null;
        }

        var iconProvider = new EntryIconProvider(gameResourcesPath);
        if (iconProvider.IsConfigured)
            Console.WriteLine($"[bot] Іконки прототипів: {gameResourcesPath} (індекс завантажиться за потреби).");
        else
            Console.WriteLine("[bot] Іконки прототипів: вимкнено (GAME_RESOURCES_PATH не задано і автоклонування недоступне).");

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
        }
        else
        {
            Console.WriteLine("[bot] Автопублікацію вимкнено (увімкніть через /localization admin automation on або задайте AUTO_PUBLISH_MINUTES і DISCORD_POLL_CHANNEL_ID).");
        }
        _ = autoPublisher.RunAsync(cts.Token);

        Console.WriteLine("[bot] Запущено. Ctrl+C для зупинки.");
        await closer.RunAsync(cts.Token);

        Console.WriteLine("[bot] Зупинка…");
        sigterm?.Dispose();
        await client.StopAsync();
        return 0;
    }

    private static bool IsPantaRheiAutoCloneEnabled()
    {
        string? raw = Environment.GetEnvironmentVariable("PANTA_RHEI_AUTO_CLONE");
        if (string.IsNullOrWhiteSpace(raw))
            return true;
        string value = raw.Trim();
        return !string.Equals(value, "false", StringComparison.OrdinalIgnoreCase) && value != "0";
    }

    private static string? EnsurePantaRheiClone()
    {
        string cloneDir = Environment.GetEnvironmentVariable("PANTA_RHEI_CLONE_DIR")?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(cloneDir))
            cloneDir = Path.Combine(Directory.GetCurrentDirectory(), "work", "panta-main");

        if (Directory.Exists(Path.Combine(cloneDir, ".git")) || File.Exists(Path.Combine(cloneDir, ".git")))
        {
            Console.WriteLine($"[bot] Використовуємо існуючий клон Panta-Rhei: {cloneDir}.");
            return cloneDir;
        }

        if (!IsGitAvailable())
        {
            Console.Error.WriteLine("[bot] git не знайдено — автоклонування Panta-Rhei пропущено.");
            return null;
        }

        string url = Environment.GetEnvironmentVariable("PANTA_RHEI_REPO_URL")?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(url))
            url = "https://github.com/JustDecor/Panta-Rhei.git";

        try
        {
            if (Path.GetDirectoryName(cloneDir) is { Length: > 0 } parent)
                Directory.CreateDirectory(parent);

            Console.WriteLine($"[bot] Клонування Panta-Rhei (sparse) у {cloneDir}…");
            if (!RunGit("clone", "--filter=blob:none", "--sparse", "--depth", "1", url, cloneDir))
            {
                Console.Error.WriteLine("[bot] Не вдалося клонувати Panta-Rhei.");
                return null;
            }

            RunGit("-C", cloneDir, "sparse-checkout", "set", "Resources/Prototypes", "Resources/Locale/en-US");
            Console.WriteLine($"[bot] Клон Panta-Rhei готовий: {cloneDir}.");
            return cloneDir;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[bot] Помилка автоклонування Panta-Rhei: {ex.Message}");
            return null;
        }
    }

    private static bool IsGitAvailable()
    {
        try
        {
            var psi = new ProcessStartInfo("git", "--version")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            using Process? process = Process.Start(psi);
            if (process is null)
                return false;
            if (!process.WaitForExit(10000))
            {
                try { process.Kill(entireProcessTree: true); } catch { /* ignore */ }
                return false;
            }
            return process.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }

    private static bool RunGit(params string[] args)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "git",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            foreach (string arg in args)
                psi.ArgumentList.Add(arg);
            using Process? process = Process.Start(psi);
            if (process is null)
                return false;
            Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync();
            Task<string> stderrTask = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(300000))
            {
                try { process.Kill(entireProcessTree: true); } catch { /* ignore */ }
                return false;
            }
            try { _ = stdoutTask.GetAwaiter().GetResult(); } catch { /* ignore */ }
            string stderr = string.Empty;
            try { stderr = stderrTask.GetAwaiter().GetResult(); } catch { /* ignore */ }
            if (process.ExitCode != 0 && !string.IsNullOrWhiteSpace(stderr))
                Console.Error.WriteLine($"[bot] git: {stderr.Trim()}");
            return process.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }
}
