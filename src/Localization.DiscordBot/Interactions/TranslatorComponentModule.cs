using Discord;
using Discord.Interactions;
using Localization.DiscordBot.Configuration;
using Localization.DiscordBot.Formatting;
using Localization.DiscordBot.Services;

namespace Localization.DiscordBot.Interactions;

/// <summary>Кнопки міні-тесту для ролі перекладача: питання, згода й видача ролі.</summary>
public class TranslatorComponentModule : InteractionModuleBase<SocketInteractionContext>
{
    private readonly TranslatorOnboarding _onboarding;
    private readonly AccessPolicy _access;
    private readonly BotOptions _options;

    public TranslatorComponentModule(TranslatorOnboarding onboarding, AccessPolicy access, BotOptions options)
    {
        _onboarding = onboarding;
        _access = access;
        _options = options;
    }

    [ComponentInteraction(CustomIds.TranslatorStart)]
    public async Task Start()
    {
        if (!_access.TranslatorRoleEnabled)
        {
            await RespondAsync("ℹ️ Роль перекладача не налаштована (TRANSLATOR_ROLE_IDS порожній) — обмеження вимкнено.", ephemeral: true);
            return;
        }

        (int index, QuizQuestion question) = _onboarding.Start(Context.User.Id);
        await RespondAsync(QuestionText(index, question), components: AnswerButtons(question), ephemeral: true,
            allowedMentions: AllowedMentions.None);
    }

    [ComponentInteraction(CustomIds.TranslatorAnswerPattern)]
    public async Task Answer(string option)
    {
        if (!int.TryParse(option, out int index))
        {
            await RespondAsync("❌ Некоректна відповідь. Почніть тест заново: `/localization translator`.", ephemeral: true);
            return;
        }

        QuizStep step = _onboarding.Answer(Context.User.Id, index);
        switch (step.Verdict)
        {
            case QuizVerdict.NextQuestion:
                QuizQuestion next = TranslatorOnboarding.Question(step.QuestionIndex);
                await RespondAsync(QuestionText(step.QuestionIndex, next), components: AnswerButtons(next), ephemeral: true,
                    allowedMentions: AllowedMentions.None);
                break;

            case QuizVerdict.Passed:
                await RespondAsync(
                    "✅ Тест пройдено.\n\n" + TranslatorOnboarding.ResponsibilityText,
                    components: new ComponentBuilder()
                        .WithButton("Погоджуюся", CustomIds.TranslatorConsent, ButtonStyle.Success)
                        .Build(),
                    ephemeral: true,
                    allowedMentions: AllowedMentions.None);
                break;

            default:
                await RespondAsync(
                    "❌ Відповідь неправильна. Перечитайте правила й спробуйте ще раз.",
                    components: new ComponentBuilder()
                        .WithButton("Пройти тест заново", CustomIds.TranslatorStart, ButtonStyle.Primary)
                        .Build(),
                    ephemeral: true,
                    allowedMentions: AllowedMentions.None);
                break;
        }
    }

    [ComponentInteraction(CustomIds.TranslatorConsent)]
    public async Task Consent()
    {
        if (!_onboarding.TryConsumeConsent(Context.User.Id))
        {
            await RespondAsync("❌ Спочатку пройдіть міні-тест: `/localization translator`.", ephemeral: true);
            return;
        }

        ulong? roleId = _access.TranslatorRoleToGrant;
        if (roleId is null)
        {
            await RespondAsync("ℹ️ Роль перекладача не налаштована.", ephemeral: true);
            return;
        }

        await DeferAsync(ephemeral: true);
        try
        {
            IGuild guild = Context.Guild;
            IGuildUser? user = await guild.GetUserAsync(Context.User.Id);
            if (user is null)
            {
                await FollowupAsync("❌ Не вдалося знайти вас на сервері.", ephemeral: true);
                return;
            }

            await user.AddRoleAsync(roleId.Value);
            await FollowupAsync($"✅ Роль <@&{roleId.Value}> видано. Тепер ви можете пропонувати переклади й маєте повну вагу голосу.", ephemeral: true);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[translator] не вдалося видати роль {roleId.Value}: {ex.Message}");
            await FollowupAsync(
                "⚠️ Згоду збережено, але роль видати не вдалося. Попросіть адміністратора видати її вручну: "
                + "бот має мати право «Керувати ролями» і стояти вище за цю роль.",
                ephemeral: true);
        }
    }

    private static string QuestionText(int index, QuizQuestion question) =>
        $"**Питання {index + 1} з {TranslatorOnboarding.TotalQuestions}**\n{question.Text}";

    private static MessageComponent AnswerButtons(QuizQuestion question)
    {
        var builder = new ComponentBuilder();
        for (int i = 0; i < question.Options.Count; i++)
        {
            builder.WithButton(PollTextFormatter.Truncate(question.Options[i], 80), CustomIds.TranslatorAnswer(i), ButtonStyle.Secondary);
        }

        return builder.Build();
    }
}
