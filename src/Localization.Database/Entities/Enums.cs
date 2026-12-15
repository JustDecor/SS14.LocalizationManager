namespace Localization.Database.Entities;

/// <summary>Роль джерела.</summary>
public enum RepositoryRole
{
    /// <summary>Головний англійський репозиторій: з нього формується каталог ключів.</summary>
    Main,

    /// <summary>Джерело кандидатів перекладу.</summary>
    TranslationSource,
}

/// <summary>
/// Класифікація імпортованого кандидата. Відповідає <c>CandidateClassification</c> у RepositoryScanner,
/// але винесена сюди, щоб база не залежала від сканера. Це лише кандидат, а не затверджений переклад.
/// </summary>
public enum CandidateQuality
{
    Usable,
    IdenticalToSource,
    NotTranslated,
    StructureErrors,
}
