using CargoHUB.Datasource;
using CargoHUB.Models;
using Microsoft.EntityFrameworkCore;

namespace CargoHUB.Access;

public sealed class RoleAccess
{
    private readonly CargoHubDbContext _context;

    public RoleAccess(CargoHubDbContext context)
    {
        _context = context ?? throw new ArgumentNullException(nameof(context));
    }

    public IReadOnlyList<Role> GetAll() =>
        _context.Roles
            .AsNoTracking()
            .Include(role => role.Permissions.OrderBy(permission => permission.Id))
            .OrderBy(role => role.Id)
            .ToList();

    public Role? GetById(int id) =>
        _context.Roles
            .AsNoTracking()
            .Include(role => role.Permissions.OrderBy(permission => permission.Id))
            .SingleOrDefault(role => role.Id == id);

    public bool NameExists(string name, int exceptId = 0) =>
        _context.Roles.Any(role => role.Name == name && role.Id != exceptId);

    // Looks up all ids in one query, so a long list does not cost one query per role.
    public IReadOnlySet<int> ExistingIds(IEnumerable<int> ids)
    {
        int[] wanted = ids.Distinct().ToArray();
        return _context.Roles
            .Where(role => wanted.Contains(role.Id))
            .Select(role => role.Id)
            .ToHashSet();
    }

    public bool IsAssigned(int id) =>
        _context.Set<UserRole>().Any(userRole => userRole.RoleId == id);

    public void Add(Role role)
    {
        _context.Roles.Add(role);
        _context.SaveChanges();
    }

    public void Update(int id, Role role)
    {
        Role? existingRole = _context.Roles
            .Include(stored => stored.Permissions)
            .SingleOrDefault(stored => stored.Id == id);
        if (existingRole is null)
        {
            return;
        }

        existingRole.Name = role.Name;
        existingRole.Description = role.Description;
        existingRole.CreatedAt = role.CreatedAt;
        existingRole.UpdatedAt = role.UpdatedAt;

        // Only add and remove the differences: deleting and inserting the same right in one
        // save would hit the unique index on (role_id, resource, method).
        existingRole.Permissions.RemoveAll(stored => !role.Permissions.Any(permission =>
            permission.Resource == stored.Resource && permission.Method == stored.Method));
        foreach (RolePermission permission in role.Permissions)
        {
            if (!existingRole.Permissions.Any(stored =>
                    stored.Resource == permission.Resource && stored.Method == permission.Method))
            {
                existingRole.Permissions.Add(new RolePermission { Resource = permission.Resource, Method = permission.Method });
            }
        }

        _context.SaveChanges();
    }

    public void Remove(int id)
    {
        Role? role = _context.Roles.Find(id);
        if (role is null)
        {
            return;
        }

        _context.Roles.Remove(role);
        _context.SaveChanges();
    }
}
