using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace CargoHUB.Models.V2;

public sealed class Permission
{
    [Required]
    [JsonPropertyName("resource")]
    public string Resource { get; set; } = string.Empty;

    [Required]
    [JsonPropertyName("method")]
    public string Method { get; set; } = string.Empty;
}
