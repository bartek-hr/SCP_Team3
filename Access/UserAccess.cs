using CargoHUB.Datasource;
using CargoHUB.Models;
using Microsoft.EntityFrameworkCore;

namespace CargoHUB.Access;

public sealed class UserAccess
{
    private readonly CargoHubDbContext _context;

    public UserAccess(CargoHubDbContext context)
    {
        _context = context ?? throw new ArgumentNullException(nameof(context));
    }

    public IReadOnlyList<User> GetAll() =>
        _context.Users
            .AsNoTracking()
            .Include(user => user.Roles.OrderBy(userRole => userRole.RoleId))
            .ThenInclude(userRole => userRole.Role)
            .OrderBy(user => user.Id)
            .ToList();

    public User? GetById(int id) =>
        _context.Users
            .AsNoTracking()
            .Include(user => user.Roles.OrderBy(userRole => userRole.RoleId))
            .ThenInclude(userRole => userRole.Role)
            .SingleOrDefault(user => user.Id == id);

    // Usernames are stored lowercase, so this comparison is case-insensitive in practice.
    public bool UsernameExists(string username, int exceptId = 0) =>
        _context.Users.Any(user => user.Username == username && user.Id != exceptId);

    public void Add(User user)
    {
        _context.Users.Add(user);
        _context.SaveChanges();
    }

    // The API key hash is left alone; it only changes through UpdateApiKeyHash.
    public void Update(int id, User user)
    {
        User? existingUser = _context.Users
            .Include(stored => stored.Roles)
            .SingleOrDefault(stored => stored.Id == id);
        if (existingUser is null)
        {
            return;
        }

        existingUser.Username = user.Username;
        existingUser.DisplayName = user.DisplayName;
        existingUser.Email = user.Email;
        existingUser.IsActive = user.IsActive;
        existingUser.CreatedAt = user.CreatedAt;
        existingUser.UpdatedAt = user.UpdatedAt;

        existingUser.Roles.RemoveAll(stored => user.Roles.All(userRole => userRole.RoleId != stored.RoleId));
        foreach (UserRole userRole in user.Roles)
        {
            if (existingUser.Roles.All(stored => stored.RoleId != userRole.RoleId))
            {
                existingUser.Roles.Add(new UserRole { RoleId = userRole.RoleId });
            }
        }

        _context.SaveChanges();
    }

    public bool UpdateApiKeyHash(int id, string apiKeyHash, DateTime updatedAt)
    {
        User? user = _context.Users.Find(id);
        if (user is null)
        {
            return false;
        }

        user.ApiKeyHash = apiKeyHash;
        user.UpdatedAt = updatedAt;
        _context.SaveChanges();
        return true;
    }

    public void Remove(int id)
    {
        User? user = _context.Users.Find(id);
        if (user is null)
        {
            return;
        }

        _context.Users.Remove(user);
        _context.SaveChanges();
    }
}
