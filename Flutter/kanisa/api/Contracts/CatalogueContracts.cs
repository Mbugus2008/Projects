using System.Text.Json.Serialization;

namespace KanisaApi.Contracts;

/// <summary>Mirrors <c>lib/models/dimensions.dart</c> (all four properties are required there).</summary>
public sealed class DimensionDto
{
    [JsonPropertyName("Key")]
    public string Key { get; set; } = string.Empty;

    [JsonPropertyName("Code")]
    public string Code { get; set; } = string.Empty;

    [JsonPropertyName("Name")]
    public string Name { get; set; } = string.Empty;

    /// <summary>"DISTRICT" or "GROUPS" — the app partitions the list on this.</summary>
    [JsonPropertyName("Dimension_Code")]
    public string DimensionCode { get; set; } = string.Empty;
}

/// <summary>
/// Mirrors the BC vote head page. The app accepts both cases; Pascal matches the legacy API.
/// </summary>
public sealed class VoteHeadDto
{
    [JsonPropertyName("Key")]
    public string? Key { get; set; }

    [JsonPropertyName("Code")]
    public string? Code { get; set; }

    [JsonPropertyName("Name")]
    public string? Name { get; set; }

    [JsonPropertyName("Description")]
    public string? Description { get; set; }

    [JsonPropertyName("IsActive")]
    public bool IsActive { get; set; } = true;

    [JsonPropertyName("DefaultAmount")]
    public decimal DefaultAmount { get; set; }

    [JsonPropertyName("AllowCustomAmount")]
    public bool AllowCustomAmount { get; set; } = true;
}

/// <summary>Lower-case keys because <c>Sermon.fromJson</c> reads <c>key/title/preacher/...</c>.</summary>
public sealed class SermonDto
{
    [JsonPropertyName("key")]
    public string? Key { get; set; }

    [JsonPropertyName("title")]
    public string? Title { get; set; }

    [JsonPropertyName("preacher")]
    public string? Preacher { get; set; }

    [JsonPropertyName("date")]
    public DateTime? Date { get; set; }

    [JsonPropertyName("duration")]
    public string? Duration { get; set; }

    [JsonPropertyName("thumbnailUrl")]
    public string? ThumbnailUrl { get; set; }
}

/// <summary>
/// Lower-case keys because <c>Event.fromJson</c> reads <c>key/title/date/time/location/...</c>.
/// <c>time</c> is "HH:mm" and <c>category</c> is one of Church | MyGroups | MyDistricts.
/// </summary>
public sealed class ChurchEventDto
{
    [JsonPropertyName("key")]
    public string? Key { get; set; }

    [JsonPropertyName("title")]
    public string? Title { get; set; }

    [JsonPropertyName("date")]
    public DateTime? Date { get; set; }

    [JsonPropertyName("time")]
    public string? Time { get; set; }

    [JsonPropertyName("location")]
    public string? Location { get; set; }

    [JsonPropertyName("imageUrl")]
    public string? ImageUrl { get; set; }

    [JsonPropertyName("description")]
    public string? Description { get; set; }

    [JsonPropertyName("category")]
    public string Category { get; set; } = "Church";
}
