# YAML-прототипи ↔ FTL та іконки

Мета — перекладати рядки з `Resources/Prototypes/**/*.yml` через стандартні FTL-ключі SS14 без зміни YAML-файлів.

## Конвертація YAML → FTL-ключі

Класи в `src/Localization.RepositoryScanner/Prototypes/`:

| Клас | Призначення |
|---|---|
| `PrototypeScanner` | читає YAML: `id`, `type`, `parent`, `abstract`, скалярні поля, `Sprite` |
| `PrototypeKeyMapper` | відрізняє посилання на ключ від звичайного тексту й будує ключ |
| `PrototypeFtlConverter` | збирає FTL-блоки й розбирає їх справжнім `FtlFileReader` |

| `type` | Поле YAML | FTL-ключ |
|---|---|---|
| `entity` | `name` | `ent-<Id>` |
| `entity` | `description` | `ent-<Id>.desc` |
| `entity` | `suffix` | `ent-<Id>.suffix` |
| `seed` | `name` | `seeds-<id>-name` |
| `seed` | `displayName` | `seeds-<id>-display-name` |
| `reagent` | `name` / `desc` | `reagent-name-<id>` / `reagent-desc-<id>` |
| `job` | `name` / `description` | `job-name-<id>` / `job-description-<id>` |
| `species` | `name` | `species-name-<id>` |

- Якщо в YAML уже стоїть локалізаційний ключ (`seeds-holymelon-name`, `ent-ActionX.desc`), новий ключ не створюється.
- Наявний FTL-ключ має приоритет над згенерованим текстом.
- `abstract: true` пропускаються. `id` з недопустимими для Fluent символами не стає ключем.
- Пошкоджений YAML не зупиняє скан; він потрапляє в діагностику.

## Інтеграція

У `config/repositories.json` джерелу можна задати `"prototypesPath": "Resources/Prototypes"`.
`GitClient` додає каталог у sparse-checkout.

- Головне джерело: згенеровані одиниці додаються до каталогу.
- Інші джерела: український текст із YAML стає кандидатом для тих самих ключів.
- YAML-файли не змінюються.

Перевірка без бази:

```bash
localization prototypes <Prototypes> [--against <en-US>] [--export <file.ftl>] [--format text|json]
```

## Іконки прототипів

`PrototypeIconCatalog` читає `Prototypes/**/*.yml`, успадковує `Sprite` від `parent`, вибирає стан і шукає PNG у `Textures`.
`EntryIconProvider` віддає байти для Discord.

- Підтримуються `ent-*`, `seeds-*`, `job-*`, `species-*`, `reagent-*`.
- Якщо `Textures` неповні, а шлях указує на git-копію, відсутні файли читаються з `HEAD` через `git show`.
- Іконка збільшується до 256×256 без розмиття (nearest-neighbor).
- `PollMessagePublisher` додає PNG як вкладення й ставить велике зображення `attachment://icon.png`.
- Картка `/localization entry` і кнопка «Контекст» також показують іконку.
- Перевірка: `localization prototypes <Prototypes> --icon "Message:seeds-holymelon-name" [--textures <Textures>]`.

Налаштування: `GAME_RESOURCES_PATH` у `.env`. Порожньо = іконки вимкнено.

Обмеження: підтримуються лише поля верхнього рівня; для іконок потрібні `Textures` локально або в git-копії.
