# Repository Scanner

`src/Localization.RepositoryScanner` порівнює локалі кількох Git-джерел і збирає кандидатів перекладу.

## Що робить

1. Читає `config/repositories.json` (шаблон — `config/repositories.example.json`): головне англійське джерело `main` і список `sources`.
2. Робить shallow + partial clone без checkout і sparse-checkout лише каталогів локалі та прототипів.
3. Читає FTL через FTL Reader.
4. Зіставляє кандидатів із головним джерелом за `EntryKey`.
5. Класифікує варіанти й виводить звіт у тексті або JSON.

Усе знайдене — кандидати, а не затверджені переклади.

## Запуск

```bash
dotnet run --project src/Localization.Cli -- repos compare --config config/repositories.example.json --workdir work/repos
dotnet run --project src/Localization.Cli -- repos compare --config config/repositories.example.json --source ss14-ua --format json --output compare.json
```

`--details` додає в JSON усі зіставлені записи та ключі, яких немає в головному джерелі. Потрібен `git` у `PATH`.

## Класифікація

| Клас | Умова |
|---|---|
| `IdenticalToSource` | текст збігається з англійським |
| `NotTranslated` | в оригіналі є латиниця, у кандидаті немає кирилиці |
| `StructureErrors` | перевірка структури дала помилку |
| `Usable` | усе інше |

## Покриття

Наприкінці `repos compare` показує, скільки ключів головного джерела мають хоча б одного придатного кандидата, скільки джерел його містять і який внесок кожного джерела.

## YAML-прототипи

Якщо задано `prototypesPath`, сканер додає каталог у sparse-checkout і перетворює YAML-прототипи на стандартні FTL-ключі. Деталі — [yaml-prototypes.md](yaml-prototypes.md).

## Безпека

- Дозволені лише `http(s)` URL.
- Назви, гілки та шляхи валідуються: без `..` і без початкового `-`.
- Git викликається без оболонки, з `GIT_TERMINAL_PROMPT=0` і таймаутом.
