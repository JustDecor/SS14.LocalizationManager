namespace Localization.FtlReader.Extraction;

public static class TextNormalizer
{
    /// <summary>
    /// Прибирає BOM і замінює CRLF на LF. Решта вмісту (у тому числі пробіли всередині) лишається без змін:
    /// пробіли у Fluent-шаблонах можуть мати значення.
    /// </summary>
    public static string Normalize(string text)
    {
        if (text.Length > 0 && text[0] == '﻿')
        {
            text = text.Substring(1);
        }

        return text.Replace("\r\n", "\n");
    }
}
