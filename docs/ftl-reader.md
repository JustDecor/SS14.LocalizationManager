# FTL Reader

`src/Localization.FtlReader` читає FTL-файли, витягує перекладні одиниці й перевіряє структуру перекладу.

## Що робить

- Сегментує джерело й зіставляє межі записів із AST Linguini.
- Витягує `Message`, `MessageAttribute`, `Term`, `TermAttribute`.
- Обчислює стабільний хеш оригіналу (`FTLHASH1`), незалежний від CRLF/LF, відступів і коментарів.
- Перевіряє змінні, функції, теги й селектори перекладу проти оригіналу.
- Позначає дублікати й синтаксичні помилки.

## Ключі

- `Message:id`
- `MessageAttribute:id:attr`
- `Term:id`
- `TermAttribute:id:attr`

## CLI

```bash
dotnet run --project src/Localization.Cli -- scan path/to/en-US
dotnet run --project src/Localization.Cli -- scan path/to/en-US --format json --output scan.json
dotnet run --project src/Localization.Cli -- inspect path/to/en-US --id ent-RedOxygenTank
dotnet run --project src/Localization.Cli -- validate path/to/uk-UA --against path/to/en-US
```

Коди завершення: `0` — успіх, `1` — завершено з помилками, `2` — помилка використання, `3` — збій.

## Особливості

- SS14 приймає змінні в іменованих аргументах термів. Для таких записів Reader повторює розбір у сумісному режимі Linguini.
- Junk, що починається з `#` без пробілу, вважається закоментованим записом (`FTL102`), а не синтаксичною помилкою.
- Коментарі прив'язуються за правилом суміжності Fluent.
