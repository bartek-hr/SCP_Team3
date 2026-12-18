using System.Text.RegularExpressions;
using CargoHUB.Access;
using CargoHUB.Models;
using CargoHUB.Security;

namespace CargoHUB.Logics;

public sealed partial class UserLogic
{
    private const int MaxDisplayNameLength = 100;
    private const int MaxEmailLength = 254;

    private readonly UserAccess _dataAccess;
    private readonly RoleAccess _roleAccess;

    public UserLogic(UserAccess dataAccess, RoleAccess roleAccess)
    {
        _dataAccess = dataAccess ?? throw new ArgumentNullException(nameof(dataAccess));
        _roleAccess = roleAccess ?? throw new ArgumentNullException(nameof(roleAccess));
    }

    public IReadOnlyList<User> GetAll() => _dataAccess.GetAll();

    public User? GetById(int id) => id > 0 ? _dataAccess.GetById(id) : null;

    // Creates the user with a new personal API key. The key is returned once and only its hash is stored.
    public (User User, string ApiKey) Add(User user)
    {
        Validate(user);

        if (_dataAccess.UsernameExists(user.Username))
        {
            throw new InvalidOperationException($"A user with username {user.Username} already exists.");
        }

        string apiKey = ApiKeyGenerator.Create();
        user.ApiKeyHash = ApiKeyHasher.Hash(apiKey);
        DateTime now = DateTime.UtcNow;
        user.CreatedAt = now;
        user.UpdatedAt = now;
        _dataAccess.Add(user);
        return (_dataAccess.GetById(user.Id)!, apiKey);
    }

    // Replaces the user and all of its roles; the API key stays the same. Without isActive the
    // user keeps its current state. Returns null when the user does not exist.
    public User? Update(int id, User user, bool? isActive = null)
    {
        if (id <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(id));
        }

        Validate(user);

        User? existingUser = _dataAccess.GetById(id);
        if (existingUser is null)
        {
            return null;
        }

        if (_dataAccess.UsernameExists(user.Username, exceptId: id))
        {
            throw new InvalidOperationException($"A user with username {user.Username} already exists.");
        }

        user.IsActive = isActive ?? existingUser.IsActive;
        user.CreatedAt = existingUser.CreatedAt;
        user.UpdatedAt = DateTime.UtcNow;
        _dataAccess.Update(id, user);
        return _dataAccess.GetById(id);
    }

    // Gives the user a new API key; the old one stops working. Returns null when the user does not exist.
    public string? RotateApiKey(int id)
    {
        if (id <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(id));
        }

        string apiKey = ApiKeyGenerator.Create();
        return _dataAccess.UpdateApiKeyHash(id, ApiKeyHasher.Hash(apiKey), DateTime.UtcNow) ? apiKey : null;
    }

    // Removes the user with its personal data. To only block a user, set is_active to false instead.
    public void Remove(int id)
    {
        if (id <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(id));
        }

        _dataAccess.Remove(id);
    }

    private void Validate(User user)
    {
        ArgumentNullException.ThrowIfNull(user);

        Validation.Required(user.Username, "username");
        user.Username = user.Username.Trim().ToLowerInvariant();
        if (!UsernamePattern().IsMatch(user.Username))
        {
            throw new ArgumentException(
                "username may only contain letters, digits, '.', '_' and '-' and must be 3 to 50 characters long.");
        }

        Validation.Required(user.DisplayName, "display_name");
        user.DisplayName = user.DisplayName.Trim();
        if (user.DisplayName.Length > MaxDisplayNameLength)
        {
            throw new ArgumentException($"display_name cannot be longer than {MaxDisplayNameLength} characters.");
        }

        // Optional. Not unique: it is contact information, not a way to log in.
        user.Email = string.IsNullOrWhiteSpace(user.Email) ? null : user.Email.Trim();
        if (user.Email is not null)
        {
            Validation.Email(user.Email, "email");
            if (user.Email.Length > MaxEmailLength)
            {
                throw new ArgumentException($"email cannot be longer than {MaxEmailLength} characters.");
            }
        }

        if (user.Roles is null)
        {
            throw new ArgumentException("role_ids is required.");
        }

        IReadOnlySet<int> existingRoleIds = _roleAccess.ExistingIds(user.Roles.Select(userRole => userRole.RoleId));
        var roleIds = new HashSet<int>();
        for (int index = 0; index < user.Roles.Count; index++)
        {
            int roleId = user.Roles[index].RoleId;
            Validation.Reference(roleId, $"role_ids[{index}]", existingRoleIds.Contains);
            if (!roleIds.Add(roleId))
            {
                throw new ArgumentException($"role {roleId} appears more than once in role_ids.");
            }
        }
    }

    [GeneratedRegex("^[a-z0-9._-]{3,50}$")]
    private static partial Regex UsernamePattern();
}
