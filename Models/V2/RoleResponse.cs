using System.Text.Json.Serialization;

namespace CargoHUB.Models.V2;

public sealed class RoleResponse
{
    [JsonPropertyName("id")]
    public int Id { get; set; }

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("description")]
    public string? Description { get; set; }

    [JsonPropertyName("permissions")]
    public List<Permission> Permissions { get; set; } = [];

    [JsonPropertyName("created_at")]
    public DateTime CreatedAt { get; set; }

    [JsonPropertyName("updated_at")]
    public DateTime UpdatedAt { get; set; }

    public static RoleResponse From(Role role) => new()
    {
        Id = role.Id,
        Name = role.Name,
        Description = role.Description,
        Permissions = role.Permissions
            .Select(permission => new Permission { Resource = permission.Resource, Method = permission.Method })
            .ToList(),
        CreatedAt = role.CreatedAt,
        UpdatedAt = role.UpdatedAt,
    };
}
