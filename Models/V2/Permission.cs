using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace CargoHUB.Models.V2;

// One right of a role: an HTTP method on a resource, e.g. "put" on "orders".
public sealed class Permission
{
    [Required]
    [JsonPropertyName("resource")]
    public string Resource { get; set; } = string.Empty;

    [Required]
    [JsonPropertyName("method")]
    public string Method { get; set; } = string.Empty;
}
