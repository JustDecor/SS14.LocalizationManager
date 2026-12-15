using System.Reflection;
using Discord;
using Discord.Interactions;
using Discord.WebSocket;
using Localization.DiscordBot.Configuration;

namespace Localization.DiscordBot.Interactions;

/// <summary>
/// Підключає InteractionService до gateway-клієнта: реєстрація команд після Ready і виконання кожної взаємодії.
/// Побудовано за офіційним прикладом Discord.Net (samples/InteractionFramework/InteractionHandler.cs).
/// </summary>
public sealed class InteractionHandler
{
    private readonly DiscordSocketClient _client;
    private readonly InteractionService _service;
    private readonly IServiceProvider _services;
    private readonly BotOptions _options;
    private int _registered;

    public InteractionHandler(
        DiscordSocketClient client,
        InteractionService service,
        IServiceProvider services,
        BotOptions options)
    {
        _client = client;
        _service = service;
        _services = services;
        _options = options;
    }

    public async Task InitializeAsync()
    {
        _client.Ready += ReadyAsync;
        _service.Log += LogAsync;

        // Додає всі public-модулі, що успадковують InteractionModuleBase<T> (PollModule, PollComponentModule).
        await _service.AddModulesAsync(Assembly.GetExecutingAssembly(), _services);

        _client.InteractionCreated += HandleInteractionAsync;
        _service.InteractionExecuted += HandleExecutedAsync;
    }

    private static Task LogAsync(LogMessage message)
    {
        Console.WriteLine(message.ToString());
        return Task.CompletedTask;
    }

    private async Task ReadyAsync()
    {
        // Ready приходить і після перепідключень — реєструємо команди лише раз.
        if (Interlocked.Exchange(ref _registered, 1) == 1)
            return;

        try
        {
            if (_options.GuildId is { } guildId)
                await _service.RegisterCommandsToGuildAsync(guildId);
            else
                await _service.RegisterCommandsGloballyAsync();

            Console.WriteLine("[bot] Команди зареєстровано.");
        }
        catch (Exception ex)
        {
            Interlocked.Exchange(ref _registered, 0); // дозволити повтор при наступному Ready
            Console.Error.WriteLine($"[bot] Не вдалося зареєструвати команди: {ex}");
        }
    }

    /// <summary>
    /// Gateway віддає взаємодії по одній. Якщо виконувати команду прямо тут, повільна команда (запит до хмарної БД)
    /// затримує всі наступні, і вони приходять у Discord уже простроченими: «Unknown interaction» (10062) замість відповіді.
    /// Тому кожна взаємодія виконується у власній задачі, а gateway звільняється одразу.
    /// </summary>
    private Task HandleInteractionAsync(SocketInteraction interaction)
    {
        _ = Task.Run(() => ExecuteAsync(interaction));
        return Task.CompletedTask;
    }

    private async Task ExecuteAsync(SocketInteraction interaction)
    {
        try
        {
            var context = new SocketInteractionContext(_client, interaction);
            var result = await _service.ExecuteCommandAsync(context, _services);

            if (!result.IsSuccess)
                Console.Error.WriteLine($"[bot] Взаємодія не виконана: {result.Error} — {result.ErrorReason}");
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[bot] Необроблений виняток у взаємодії: {ex}");
        }
    }

    private async Task HandleExecutedAsync(ICommandInfo command, IInteractionContext context, IResult result)
    {
        if (result.IsSuccess)
            return;

        // Повідомляємо користувача про помилку (precondition, виняток у команді тощо).
        var text = result.Error == InteractionCommandError.UnmetPrecondition
            ? $"⛔ {result.ErrorReason}"
            : "❌ Сталася внутрішня помилка. Спробуйте ще раз.";

        Console.Error.WriteLine($"[bot] {command?.Name}: {result.Error} — {result.ErrorReason}");

        try
        {
            if (context.Interaction.HasResponded)
                await context.Interaction.FollowupAsync(text, ephemeral: true);
            else
                await context.Interaction.RespondAsync(text, ephemeral: true);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[bot] Не вдалося повідомити користувача про помилку: {ex.Message}");
        }
    }
}
