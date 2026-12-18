namespace CargoHUB.Models;

// A person who works with CargoHUB. Users are managed through the V2 API, whose JSON
// contract lives in Models/V2, so this entity never reaches a client directly.
public sealed class User
{
    public int Id { get; set; }

    // Unique, stored lowercase.
    public string Username { get; set; } = string.Empty;

    // Display name and email are personal data and are stored encrypted (see CargoHubDbContext).
    public string DisplayName { get; set; } = string.Empty;

    public string? Email { get; set; }

    // SHA-256 of the personal API key. The key itself is shown once and never stored.
    public string ApiKeyHash { get; set; } = string.Empty;

    public bool IsActive { get; set; } = true;

    public DateTime CreatedAt { get; set; }

    public DateTime UpdatedAt { get; set; }

    public List<UserRole> Roles { get; set; } = [];
}

public sealed class UserRole
{
    public int UserId { get; set; }

    public int RoleId { get; set; }

    public Role? Role { get; set; }
}
