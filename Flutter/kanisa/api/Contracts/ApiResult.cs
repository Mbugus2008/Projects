using System.Text.Json.Serialization;

namespace KanisaApi.Contracts;

/// <summary>
/// Wire-compatible with the legacy S_Mobile <c>Results&lt;T&gt;</c> envelope
/// (<c>{"Code":0,"Desc":"Successful","Contents":...}</c>) that the Flutter app parses.
/// </summary>
public sealed class ApiResult<T>
{
    [JsonPropertyName("Code")]
    public int Code { get; set; }

    [JsonPropertyName("Desc")]
    public string Desc { get; set; } = "Successful";

    [JsonPropertyName("Contents")]
    public T? Contents { get; set; }

    public static ApiResult<T> Ok(T? contents) => new() { Code = 0, Desc = "Successful", Contents = contents };

    public static ApiResult<T> Fail(string desc, int code = -1) => new() { Code = code, Desc = desc };
}
