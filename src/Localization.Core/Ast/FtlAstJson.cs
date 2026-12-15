using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Localization.Core.Ast;

/// <summary>
/// Серіалізація <see cref="FtlPattern"/> у JSON (поле <c>AstJson</c>).
/// Лише запис: десеріалізація з'явиться, коли її потребуватиме база даних.
/// </summary>
public static class FtlAstJson
{
    private static readonly JsonSerializerOptions Options = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        WriteIndented = false,
    };

    public static string Serialize(FtlPattern pattern) => JsonSerializer.Serialize(pattern, Options);
}
