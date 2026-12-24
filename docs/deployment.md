# Розгортання на VM і хостингу

Бот — звичайний консольний процес .NET 10. Він читає налаштування зі змінних середовища (або `.env`), пише в PostgreSQL і зупиняється по SIGTERM чи Ctrl+C. Цього достатньо для контейнера, віртуальної машини й панелі хостингу.

## Що потрібно боту

| Що | Навіщо |
|---|---|
| `DISCORD_BOT_TOKEN`, `DISCORD_ADMIN_ROLE_IDS` або `DISCORD_ADMIN_USER_IDS` | вхід у Discord і права адміністратора |
| PostgreSQL 17 і `LOCALIZATION_DB_CONNECTION` | голосування, каталог записів, налаштування |
| Диск для `POINTS_FILE` | бали активності між перезапусками |
| `DISCORD_POLL_CHANNEL_ID` | якщо ввімкнено `AUTO_PUBLISH_MINUTES` |
| `GAME_RESOURCES_PATH` | іконки прототипів (необов'язково; порожньо — автоклон Panta-Rhei, якщо є git) |

Бот не потребує привілейованих intents, доступу до файлів гри чи прав root. Запускайте **один екземпляр** на бота: два процеси з одним токеном конфліктують у Discord.

## Варіант 1: Docker Compose (рекомендовано)

У корені є `Dockerfile` (етапи `bot` і `cli`) і `docker-compose.yml` (бот, PostgreSQL 17, том для балів).

```bash
cp .env.example .env
# відредагуйте .env: DISCORD_BOT_TOKEN, DISCORD_ADMIN_*, POSTGRES_PASSWORD та інші
docker compose up -d --build
docker compose logs -f bot
```

Що робить compose:

- `db` — PostgreSQL 17 із томом `pgdata`; бот чекає, поки база стане healthy.
- `bot` — збирає образ із `Dockerfile` (етап `bot`), читає `.env`, сам застосовує міграції при старті, пише бали в `/data/points.json` (том `botdata`). Рядок `LOCALIZATION_DB_CONNECTION` compose задає сам — у `.env` його вказувати не треба.
- `cli` — сервіс із профілю `tools`, запускається лише вручну:

```bash
docker compose run --rm cli db summary
docker compose run --rm cli repos import --config /config/repositories.json --workdir /work
docker compose run --rm cli export /work/out --lang uk-UA
```

Для `repos import` покладіть свій список у `config/repositories.json` (зразок — `config/repositories.example.json`).

Іконки прототипів: розкоментуйте том у `docker-compose.yml` і задайте `GAME_RESOURCES_PATH=/game/Resources` у `.env`.

Оновити бота після змін коду: `git pull && docker compose up -d --build`.

## Варіант 2: віртуальна машина з systemd (без Docker)

1. Встановіть .NET SDK 10 (для збірки) і PostgreSQL 17.

```bash
sudo apt-get install -y postgresql git
```

2. Створіть користувача й каталоги.

```bash
sudo useradd --system --no-create-home --shell /usr/sbin/nologin ss14-bot
sudo mkdir -p /opt/ss14-bot /var/lib/ss14-bot
sudo chown ss14-bot:ss14-bot /var/lib/ss14-bot
```

3. Зберіть самодостатній варіант (не потребує .NET на цільовій машині).

```bash
dotnet publish src/Localization.DiscordBot -c Release -r linux-x64 --self-contained true -o publish/bot
sudo cp -r publish/bot/. /opt/ss14-bot/
```

4. Створіть базу й користувача PostgreSQL, потім покладіть `.env` у `/opt/ss14-bot/.env`:

```ini
DISCORD_BOT_TOKEN=...
DISCORD_ADMIN_USER_IDS=...
DISCORD_POLL_CHANNEL_ID=...
LOCALIZATION_DB_CONNECTION=Host=localhost;Port=5432;Database=ss14loc;Username=ss14;Password=...
POINTS_FILE=/var/lib/ss14-bot/points.json
```

```bash
sudo chown ss14-bot:ss14-bot /opt/ss14-bot/.env
sudo chmod 600 /opt/ss14-bot/.env
```

Схему створює сам бот при старті (`LOCALIZATION_DB_AUTO_MIGRATE=true`). Якщо бот не має прав змінювати схему, вимкніть це й застосуйте міграції вручну через CLI.

5. Встановіть unit і запустіть.

```bash
sudo cp deploy/ss14-localization-bot.service /etc/systemd/system/
sudo systemctl daemon-reload
sudo systemctl enable --now ss14-localization-bot
sudo journalctl -u ss14-localization-bot -f
```

CLI на VM:

```bash
dotnet publish src/Localization.Cli -c Release -r linux-x64 --self-contained true -o publish/cli
./publish/cli/localization db summary
```

## Варіант 3: панель хостингу або зовнішня база

- Змінні середовища задайте в панелі; файл `.env` не потрібен. Справжні змінні середовища мають приоритет над `.env`.
- Рядок підключення вкажіть у форматі Npgsql (не URL `postgres://`):
  `Host=db.example.com;Port=5432;Database=ss14loc;Username=ss14;Password=...;SSL Mode=Require`.
- Для керованих баз (Neon, Supabase, RDS) потрібне IPv4-підключення, якщо на хостингу немає IPv6.
- Команда запуску: `dotnet Localization.DiscordBot.dll` або `./Localization.DiscordBot` (самодостатня збірка). Робочий каталог має бути доступним для запису, якщо `POINTS_FILE` відносний.
- Порт бот не відкриває: вхідних з'єднань немає.

## Змінні для розгортання

| Змінна | Типово | Призначення |
|---|---|---|
| `LOCALIZATION_DB_CONNECTION` | — | рядок підключення PostgreSQL |
| `LOCALIZATION_DB_AUTO_MIGRATE` | `true` | застосовувати міграції при старті бота |
| `POINTS_FILE` | — | файл балів; у контейнері — `/data/points.json` |
| `LOCALIZATION_ENV_FILE` | — | інший шлях до `.env` |

Решта змінних — у [voting-and-discord-bot.md](voting-and-discord-bot.md) і `.env.example`.

## Перевірка після запуску

1. У логах є `[bot] Запущено.` і `[bot] Команди зареєстровано.`.
2. Немає попереджень `LOCALIZATION_DB_CONNECTION не задано` і `УВАГА: без бази даних`.
3. У Discord відповідає `/localization queue` і `/localization leaderboard`.
4. `docker compose restart bot` (або `systemctl restart`) не втрачає голосування й бали.
