using Localization.Core.Enums;

namespace Localization.Core.Models;

/// <summary>Коментар рівня "група" або "ресурс" (а також ізольований <c>#</c>), який не прикріплений до запису.</summary>
/// <param name="Level">1 = <c>#</c>, 2 = <c>##</c>, 3 = <c>###</c>.</param>
public sealed record FtlComment(int Level, string Text, int StartLine, int EndLine);

/// <summary>Підсумок за одним файлом. Самі записи лежать у <see cref="FtlScanResult.Entries"/>.</summary>
/// <param name="ContentHash">SHA-256 нормалізованого вмісту файла (для майбутнього інкрементального скану).</param>
public sealed record FtlFileResult(
    string RelativeFilePath,
    FtlFileStatus Status,
    string ContentHash,
    int EntryUnitCount,
    int SyntaxErrorCount,
    IReadOnlyList<FtlComment> StandaloneComments);
