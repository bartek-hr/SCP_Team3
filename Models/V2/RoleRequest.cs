using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace CargoHUB.Models.V2;

// Body of POST and PUT /api/v2/roles. PUT replaces the role, including all of its rights.
public sealed class RoleRequest
{
    [Required]
    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("description")]
    public string? Description { get; set; }

    [Required]
    [JsonPropertyName("permissions")]
    public List<Permission>? Permissions { get; set; }

    // A missing list stays null, so the logic can report that permissions is required.
    public Role ToRole() => new()
    {
        Name = Name,
        Description = Description,
        Permissions = Permissions?
            .Select(permission => new RolePermission
            {
                Resource = permission?.Resource ?? string.Empty,
                Method = permission?.Method ?? string.Empty,
            })
            .ToList()!,
    };
}
