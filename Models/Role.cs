namespace CargoHUB.Models;

public sealed class Role
{
    public int Id { get; set; }

    public string Name { get; set; } = string.Empty;

    public string? Description { get; set; }

    public DateTime CreatedAt { get; set; }

    public DateTime UpdatedAt { get; set; }

    public List<RolePermission> Permissions { get; set; } = [];
}

public sealed class RolePermission
{
    public int Id { get; set; }

    public int RoleId { get; set; }

    public string Resource { get; set; } = string.Empty;

    public string Method { get; set; } = string.Empty;
}
