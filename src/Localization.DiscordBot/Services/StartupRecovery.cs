using Localization.Manager.Voting;

namespace Localization.DiscordBot.Services;

/// <summary>
/// Дії після відновлення реєстру з журналу (старт бота). Усе ідемпотентне: повторний запуск нічого не псує.
/// </summary>
public static class StartupRecovery
{
    /// <summary>
    /// Закриває відкриті голосування, для яких так і не створено повідомлення в Discord (збій між створенням і публікацією):
    /// інакше вони б блокували <c>SubjectKey</c> і ліміт відкритих до кінця строку. Повертає кількість закритих.
    /// </summary>
    public static int CloseUnpublished(PollRegistry registry, VoteEngine engine)
    {
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(engine);

        var closed = 0;
        foreach (var poll in registry.OpenPolls())
        {
            if (PollMessagePublisher.TryGetLocation(poll, out _, out _))
                continue;
            engine.Close(poll);
            closed++;
        }
        return closed;
    }

    /// <summary>Оновлює повідомлення відкритих голосувань (голоси могли бути збережені, а embed не оновлений через збій).</summary>
    public static async Task<int> ResyncOpenAsync(PollRegistry registry, PollMessagePublisher publisher)
    {
        var refreshed = 0;
        foreach (var poll in registry.OpenPolls())
        {
            try
            {
                await publisher.RefreshAsync(poll);
                refreshed++;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"[recovery] не вдалося оновити повідомлення {poll.ShortId}: {ex.Message}");
            }
        }
        return refreshed;
    }
}
