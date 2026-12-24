# База даних: PostgreSQL + EF Core

Проєкт `src/Localization.Database` зберігає каталог англійських записів, кандидатів перекладу, рішення, знімки прогресу й журнал голосувань.

## Таблиці

| Таблиця | Призначення |
|---|---|
| `Repositories` | Налаштовані Git-джерела |
| `RepositoryScans` | Історія сканувань: статус, commit, статистика |
| `LocalizationEntries` | Каталог англійських записів за `EntryKey` |
| `EntrySourceRevisions` | Історія змін оригіналу |
| `ServerTranslationCandidates` | Кандидати перекладу з репозиторіїв |
| `TranslationTags`, `LocalizationEntryTags` | Теги |
| `TranslationDecisions` | Затверджені переклади (лише додаються) |
| `ProgressSnapshots` | Знімки прогресу для звітів |
| `Polls`, `PollBallots`, `PollResults`, `PollMetadata` | Голосування, голоси, підсумки, дані Discord |

Enum-и зберігаються рядками, час — UTC `DateTimeOffset`. Записи не видаляються: зникнення з джерела ставить `IsCurrent=false`.

## Запуск

```bash
dotnet restore
dotnet build -c Release
dotnet test -c Release --no-build

# .env: LOCALIZATION_DB_CONNECTION=Host=...;Database=...;Username=...;Password=...
dotnet run --project src/Localization.Cli -- db migrate
dotnet run --project src/Localization.Cli -- repos import --config config/repositories.json --workdir work
dotnet run --project src/Localization.Cli -- db summary
dotnet run --project src/Localization.Cli -- db queue --kind Untranslated --skip 0 --take 20
dotnet run --project src/Localization.Cli -- db candidates --key "Message:some-id"
```

`repos import --migrate` застосовує міграції перед імпортом. Рядок підключення можна передати через `--connection`, змінну середовища або `.env`.

Бот сам застосовує міграції при старті, якщо задано `LOCALIZATION_DB_CONNECTION` (вимкнути: `LOCALIZATION_DB_AUTO_MIGRATE=false`).

## Міграції

У репозиторії є `InitialCreate` і `AddTranslationProposals`. Після зміни моделі створіть нову міграцію:

```bash
dotnet ef migrations add <Name> --project src/Localization.Database --startup-project src/Localization.Database
```

## Обмеження

- Тести використовують SQLite in-memory і не перевіряють особливості PostgreSQL.
- Імпортери очищають `ChangeTracker`; для них потрібен окремий `DbContext`.
