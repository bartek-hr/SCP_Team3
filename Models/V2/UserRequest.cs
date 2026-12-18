using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace CargoHUB.Models.V2;

// Body of POST and PUT /api/v2/users. PUT replaces the user, including all of its roles.
// The API key is never part of the body: the server creates it (see UserHandler).
public sealed class UserRequest
{
    [Required]
    [JsonPropertyName("username")]
    public string Username { get; set; } = string.Empty;

    [Required]
    [JsonPropertyName("display_name")]
    public string DisplayName { get; set; } = string.Empty;

    [JsonPropertyName("email")]
    public string? Email { get; set; }

    // Left out: a new user is active and an existing user keeps its state.
    [JsonPropertyName("is_active")]
    public bool? IsActive { get; set; }

    [Required]
    [JsonPropertyName("role_ids")]
    public List<int>? RoleIds { get; set; }

    // A missing list stays null, so the logic can report that role_ids is required.
    public User ToUser() => new()
    {
        Username = Username,
        DisplayName = DisplayName,
        Email = Email,
        IsActive = IsActive ?? true,
        Roles = RoleIds?.Select(roleId => new UserRole { RoleId = roleId }).ToList()!,
    };
}
