# SS14 Localization Manager

Інструменти для українського перекладу Space Station 14: читання FTL, пошук перекладів у чужих репозиторіях, каталог у PostgreSQL і Discord-бот для голосування за варіанти.

## Можливості

- **FTL Reader** — розбір FTL, перевірка структури перекладу, стабільні ключі й хеші.
- **FTL Cleaner** — пошук і безпечне очищення записів, що ламають файл.
- **Repository Scanner** — порівняння локалей кількох Git-джерел і збирання кандидатів перекладу.
- **YAML-прототипи** — генерація стандартних FTL-ключів з `Resources/Prototypes` без зміни YAML.
- **Каталог у PostgreSQL** — записи, кандидати, рішення, історія сканувань.
- **Discord-бот** — публікація записів, голосування, картки з іконками прототипів, черга перекладу.

## Вимоги

- .NET SDK 10
- Git у `PATH` (для сканера репозиторіїв)
- PostgreSQL 17 (необов'язково; без нього бот працює лише в пам'яті)

## Швидкий старт

```bash
dotnet restore
dotnet build -c Release
dotnet test -c Release
```

CLI:

```bash
# Скан FTL-каталогу
dotnet run --project src/Localization.Cli -- scan path/to/Resources/Locale/en-US

# Порівняння джерел (шаблон конфігурації — config/repositories.example.json)
dotnet run --project src/Localization.Cli -- repos compare --config config/repositories.example.json --workdir work/repos

# YAML-прототипи → FTL-ключі
dotnet run --project src/Localization.Cli -- prototypes path/to/Resources/Prototypes --against path/to/Resources/Locale/en-US

# Очищення FTL (за замовчуванням dry-run)
dotnet run --project src/Localization.Cli -- clean path/to/uk-UA --against path/to/en-US
```

Бот:

```bash
cp .env.example .env      # заповніть токен, ID і рядок підключення
dotnet run --project src/Localization.Cli -- db migrate
dotnet run --project src/Localization.DiscordBot
```

Детальніше — [docs/voting-and-discord-bot.md](docs/voting-and-discord-bot.md).

## Структура

```text
src/Localization.Core              спільні моделі, AST, хешування
src/Localization.FtlReader         розбір FTL і витягування записів
src/Localization.FtlCleaner        очищення FTL
src/Localization.RepositoryScanner сканування Git-джерел і YAML-прототипів
src/Localization.Database          EF Core / PostgreSQL
src/Localization.Manager           голосування, черга, рішення
src/Localization.DiscordBot        Discord-бот
src/Localization.Cli               консольний інструмент
tests/                             xUnit-тести
```

## Документація

- [FTL Reader](docs/ftl-reader.md)
- [FTL Cleaner](docs/ftl-cleaner.md)
- [Repository Scanner](docs/repository-scanner.md)
- [YAML-прототипи](docs/yaml-prototypes.md)
- [База даних](docs/database.md)
- [Голосування й Discord-бот](docs/voting-and-discord-bot.md)
- [Discord: /localization](docs/discord-localization.md)
- [Translation Manager](docs/translation-manager.md)
- [Аналіз синтаксису FTL](docs/ftl-syntax-analysis.md)

## Тести

Тести бази даних працюють на SQLite in-memory. PostgreSQL і живий Discord автоматичними тестами не покриті.
