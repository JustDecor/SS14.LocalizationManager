# Голосування й Discord-бот

Бот публікує записи перекладу, проводить голосування й зберігає стан у PostgreSQL.

## Налаштування

Скопіюйте `.env.example` у `.env` і заповніть значення. Бот читає `.env` сам; змінні середовища мають приоритет.

| Змінна | Призначення |
|---|---|
| `DISCORD_BOT_TOKEN` | токен бота (обов'язково) |
| `DISCORD_ADMIN_ROLE_IDS` / `DISCORD_ADMIN_USER_IDS` | хоча б одне — хто адмін |
| `DISCORD_GUILD_ID` | реєструвати команди лише для цього сервера |
| `DISCORD_POLL_CHANNEL_ID` | канал публікації голосувань |
| `POLL_CREATOR_ROLE_IDS` | хто може створювати голосування; порожньо — усі |
| `POLL_TEMPLATES_PATH` | JSON із власними шаблонами |
| `MAX_ACTIVE_POLLS` | ліміт відкритих голосувань (0 = без обмеження) |
| `POLL_CHECK_INTERVAL_SECONDS` | період перевірки прострочених (1–3600) |
| `POLL_RECREATE_DELETED` | надсилати видалене повідомлення відкритого голосування заново (типово `true`) |
| `QUEUE_PREFER_VARIANTS` | спершу записи з більшою кількістю варіантів |
| `QUEUE_MIN_VARIANTS` | мінімум варіантів у записі (0 = без обмеження) |
| `QUEUE_REPEAT_DAYS` | пауза повторного показу запису |
| `QUEUE_DEMOTE_MANUAL_REVIEW` | записи з тегом `ManualReview` — у кінці пріоритету |
| `QUEUE_DEFAULT_LIMIT` | скільки записів показує `/localization queue` |
| `AUTO_PUBLISH_MINUTES` | автопублікація наступного запису раз на N хвилин (0 = вимкнено) |
| `GAME_RESOURCES_PATH` | шлях до `Resources` для іконок прототипів |
| `LOCALIZATION_DB_CONNECTION` | рядок підключення PostgreSQL |

Запрошення бота: scopes `bot` і `applications.commands`. Привілейовані intents не потрібні.
Права в каналі: Send Messages, Embed Links, Read Message History.

## Команди

| Команда | Хто | Дія |
|---|---|---|
| `/poll create template title [options] [description] [min_voters] [percent] [hours] [subject]` | автор із правом | створити голосування |
| `/poll list` | усі | відкриті голосування |
| `/poll results id` | усі | поточні або фінальні результати |
| `/poll close id` | автор або адмін | закрити достроково |
| `/poll override id option [comment]` | адмін | затвердити варіант вручну |
| `/poll templates` | усі | шаблони й правила |
| `/poll reload-templates` | адмін | перечитати JSON-файл шаблонів |

Команди `/localization` описані в [discord-localization.md](discord-localization.md).

## Вигляд голосування

- Embed показує оригінал і варіанти, час завершення, автора, кількість голосуючих і правила списком.
- Під повідомленням — кнопки (до 5 варіантів) або меню вибору, «Мій голос», «Результати».
- Для записів перекладу додаються кнопки «Запропонувати переклад» і «Контекст».
- Після закриття кнопки зникають, embed показує результати й підсумок.
- Якщо повідомлення відкритого голосування видалили, бот надсилає його заново в той самий канал (`POLL_RECREATE_DELETED`).

## Правила голосування

`VotePolicy` фіксується в голосуванні при створенні. Зміна шаблону не впливає на вже відкриті голосування.

| Параметр | Значення |
|---|---|
| `Mode` | `SingleChoice` або `MultiChoice` |
| `Resolution` | `SingleWinner` або `AllAboveThreshold` |
| `MinVoters` | кворум |
| `ApprovalPercent` | частка голосуючих, потрібна варіанту |
| `DurationHours` | тривалість |
| `AllowChangeVote` | чи можна змінити голос |
| `AuthorCanVote` | чи голосує автор |
| `ShowLiveResults` | чи показувати проміжні результати |
| `EligibleGroups` | ID ролей, яким дозволено голосувати |

Результат — `Approved` або `NeedsReview` з причиною. Автоматичного «відхилено» немає.

## Шаблони

Вбудовані: `yes-no`, `simple-majority`, `plurality`, `approval-multi`, `translation-approval`.
Власні шаблони — JSON:

```json
[
  {
    "name": "tournament-map",
    "description": "Вибір мапи: до 2 варіантів, проходять усі з ≥40%",
    "policy": {
      "mode": "MultiChoice", "maxChoicesPerVoter": 2,
      "resolution": "AllAboveThreshold",
      "minVoters": 3, "approvalPercent": 40, "durationHours": 24
    }
  }
]
```

## Збереження

З `LOCALIZATION_DB_CONNECTION` голосування, голоси, підсумки й посилання на повідомлення пишуться в PostgreSQL до зміни стану в пам'яті.
Після перезапуску реєстр відновлюється, повідомлення оновлюються, прострочені голосування закриваються.
Без бази голосування живуть лише в пам'яті.

## Обмеження

- Один сервер на екземпляр бота.
- Кліки, зроблені, поки бот офлайн, не обробляються.
- Кожен голос редагує публічне повідомлення; для великої кількості голосувань потрібне пакетне оновлення.
