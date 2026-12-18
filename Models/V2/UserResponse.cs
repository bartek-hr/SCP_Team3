using System.Text.Json.Serialization;

namespace CargoHUB.Models.V2;

// A user as the API returns it. The hash of the API key is never part of it.
public class UserResponse
{
    [JsonPropertyName("id")]
    public int Id { get; set; }

    [JsonPropertyName("username")]
    public string Username { get; set; } = string.Empty;

    [JsonPropertyName("display_name")]
    public string DisplayName { get; set; } = string.Empty;

    [JsonPropertyName("email")]
    public string? Email { get; set; }

    [JsonPropertyName("is_active")]
    public bool IsActive { get; set; }

    [JsonPropertyName("roles")]
    public List<UserRoleResponse> Roles { get; set; } = [];

    [JsonPropertyName("created_at")]
    public DateTime CreatedAt { get; set; }

    [JsonPropertyName("updated_at")]
    public DateTime UpdatedAt { get; set; }

    public static UserResponse From(User user) => Fill(new UserResponse(), user);

    protected static T Fill<T>(T response, User user)
        where T : UserResponse
    {
        response.Id = user.Id;
        response.Username = user.Username;
        response.DisplayName = user.DisplayName;
        response.Email = user.Email;
        response.IsActive = user.IsActive;
        response.Roles = user.Roles
            .Select(userRole => new UserRoleResponse { Id = userRole.RoleId, Name = userRole.Role?.Name ?? string.Empty })
            .ToList();
        response.CreatedAt = user.CreatedAt;
        response.UpdatedAt = user.UpdatedAt;
        return response;
    }
}

public sealed class UserRoleResponse
{
    [JsonPropertyName("id")]
    public int Id { get; set; }

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;
}

// Response of POST /api/v2/users: the new user with its personal API key. This is the only
// time the key is shown; only its hash is stored.
public sealed class CreatedUserResponse : UserResponse
{
    [JsonPropertyName("api_key")]
    public string ApiKey { get; set; } = string.Empty;

    public static CreatedUserResponse From(User user, string apiKey)
    {
        CreatedUserResponse response = Fill(new CreatedUserResponse(), user);
        response.ApiKey = apiKey;
        return response;
    }
}

// Response of POST /api/v2/users/{id}/api-key. The old key stops working.
public sealed class ApiKeyResponse
{
    [JsonPropertyName("user_id")]
    public int UserId { get; set; }

    [JsonPropertyName("api_key")]
    public string ApiKey { get; set; } = string.Empty;
}
