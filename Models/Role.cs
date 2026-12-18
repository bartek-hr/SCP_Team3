namespace CargoHUB.Models;

// A set of rights that can be given to users. The rights have the same shape as the rights
// of an API key: one resource and one HTTP method per row.
public sealed class Role
{
    public int Id { get; set; }

    // Unique, stored lowercase.
    public string Name { get; set; } = string.Empty;

    public string? Description { get; set; }

    public DateTime CreatedAt { get; set; }

    public DateTime UpdatedAt { get; set; }

    public List<RolePermission> Permissions { get; set; } = [];
}

// One allowed combination of resource and HTTP method, e.g. "orders" + "put".
public sealed class RolePermission
{
    public int Id { get; set; }

    public int RoleId { get; set; }

    public string Resource { get; set; } = string.Empty;

    public string Method { get; set; } = string.Empty;
}
