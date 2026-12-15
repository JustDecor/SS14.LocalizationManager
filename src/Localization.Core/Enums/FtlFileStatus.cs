namespace Localization.Core.Enums;

public enum FtlFileStatus
{
    /// <summary>Файл розібрано без синтаксичних помилок.</summary>
    Parsed,

    /// <summary>Частину записів розібрано, але є синтаксичні помилки.</summary>
    ParsedWithErrors,

    /// <summary>Файл не вдалося прочитати або розібрати (I/O, кодування, збій парсера).</summary>
    Failed,
}
