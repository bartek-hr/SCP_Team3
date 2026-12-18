namespace CargoHUB.Models;

public sealed class User
{
    public int Id { get; set; }

    public string Username { get; set; } = string.Empty;

    public string DisplayName { get; set; } = string.Empty;

    public string? Email { get; set; }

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
