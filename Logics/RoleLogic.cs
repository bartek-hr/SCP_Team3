using System.Text.RegularExpressions;
using CargoHUB.Access;
using CargoHUB.Models;
using CargoHUB.Security;

namespace CargoHUB.Logics;

public sealed partial class RoleLogic
{
    private readonly RoleAccess _dataAccess;

    public RoleLogic(RoleAccess dataAccess)
    {
        _dataAccess = dataAccess ?? throw new ArgumentNullException(nameof(dataAccess));
    }

    public IReadOnlyList<Role> GetAll() => _dataAccess.GetAll();

    public Role? GetById(int id) => id > 0 ? _dataAccess.GetById(id) : null;

    public Role Add(Role role)
    {
        Validate(role);

        if (_dataAccess.NameExists(role.Name))
        {
            throw new InvalidOperationException($"A role named {role.Name} already exists.");
        }

        DateTime now = DateTime.UtcNow;
        role.CreatedAt = now;
        role.UpdatedAt = now;
        _dataAccess.Add(role);
        return _dataAccess.GetById(role.Id)!;
    }

    // Replaces the role and all of its rights. Returns null when the role does not exist.
    public Role? Update(int id, Role role)
    {
        if (id <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(id));
        }

        Validate(role);

        Role? existingRole = _dataAccess.GetById(id);
        if (existingRole is null)
        {
            return null;
        }

        if (_dataAccess.NameExists(role.Name, exceptId: id))
        {
            throw new InvalidOperationException($"A role named {role.Name} already exists.");
        }

        role.CreatedAt = existingRole.CreatedAt;
        role.UpdatedAt = DateTime.UtcNow;
        _dataAccess.Update(id, role);
        return _dataAccess.GetById(id);
    }

    public void Remove(int id)
    {
        if (id <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(id));
        }

        if (_dataAccess.IsAssigned(id))
        {
            throw new InvalidOperationException($"Role {id} is still assigned to users.");
        }

        _dataAccess.Remove(id);
    }

    // Names and rights are stored lowercase, like the rights of the legacy API keys, so
    // "Orders"/"GET" and "orders"/"get" cannot end up as two different rights.
    private static void Validate(Role role)
    {
        ArgumentNullException.ThrowIfNull(role);
        Validation.Required(role.Name, "name");
        role.Name = role.Name.Trim().ToLowerInvariant();
        if (!RoleNamePattern().IsMatch(role.Name))
        {
            throw new ArgumentException("name may only contain letters, digits and '_' and must be 2 to 50 characters long.");
        }

        role.Description = string.IsNullOrWhiteSpace(role.Description) ? null : role.Description.Trim();

        if (role.Permissions is null)
        {
            throw new ArgumentException("permissions is required.");
        }

        var rights = new HashSet<(string, string)>();
        for (int index = 0; index < role.Permissions.Count; index++)
        {
            RolePermission permission = role.Permissions[index];
            Validation.Required(permission.Resource, $"permissions[{index}].resource");
            Validation.Required(permission.Method, $"permissions[{index}].method");
            permission.Resource = permission.Resource.Trim().ToLowerInvariant();
            permission.Method = permission.Method.Trim().ToLowerInvariant();

            if (!ApiResources.Names.Contains(permission.Resource))
            {
                throw new ArgumentException($"permissions[{index}].resource {permission.Resource} is not a resource of the API.");
            }

            if (!ApiResources.Methods.Contains(permission.Method))
            {
                throw new ArgumentException($"permissions[{index}].method must be one of get, post, put or delete.");
            }

            if (!rights.Add((permission.Resource, permission.Method)))
            {
                throw new ArgumentException($"{permission.Method} on {permission.Resource} appears more than once in permissions.");
            }
        }
    }

    [GeneratedRegex("^[a-z0-9_]{2,50}$")]
    private static partial Regex RoleNamePattern();
}
