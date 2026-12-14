using CargoHUB.Access;
using CargoHUB.Models;

namespace CargoHUB.Logics;

public sealed class ClientLogic
{
    private readonly ClientAccess _dataAccess;
    private readonly OrderDataAccess _orderAccess;

    public ClientLogic(ClientAccess dataAccess, OrderDataAccess orderAccess)
    {
        _dataAccess = dataAccess ?? throw new ArgumentNullException(nameof(dataAccess));
        _orderAccess = orderAccess ?? throw new ArgumentNullException(nameof(orderAccess));
    }

    public IReadOnlyList<Client> GetAll() => _dataAccess.GetAll();

    public Client? GetById(int id) => id > 0 ? _dataAccess.GetById(id) : null;

    public void Add(Client client)
    {
        Validate(client);
        Validation.NotNegative(client.Id, "id");

        if (client.Id > 0 && _dataAccess.GetById(client.Id) is not null)
        {
            throw new InvalidOperationException($"A client with ID {client.Id} already exists.");
        }

        DateTime now = DateTime.UtcNow;
        client.CreatedAt = now;
        client.UpdatedAt = now;
        _dataAccess.Add(client);
    }

    public void Update(int id, Client client)
    {
        if (id <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(id));
        }

        Validate(client);
        Validation.MatchesRoute(client.Id, id);

        Client? existingClient = _dataAccess.GetById(id);
        if (existingClient is null)
        {
            return;
        }

        client.CreatedAt = existingClient.CreatedAt;
        client.UpdatedAt = DateTime.UtcNow;
        _dataAccess.Update(id, client);
    }

    public void Remove(int id)
    {
        if (id <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(id));
        }

        // New in C#: Python removed the client even when orders still pointed to it.
        if (_orderAccess.AnyForClient(id))
        {
            throw new InvalidOperationException($"Client {id} is still used by orders.");
        }

        _dataAccess.Remove(id);
    }

    private static void Validate(Client client)
    {
        ArgumentNullException.ThrowIfNull(client);
        Validation.Required(client.Name, "name");
        Validation.Required(client.Address, "address");
        Validation.Required(client.City, "city");
        Validation.Required(client.ZipCode, "zip_code");
        Validation.Required(client.Province, "province");
        Validation.Required(client.Country, "country");
        Validation.Required(client.ContactName, "contact_name");
        Validation.Required(client.ContactPhone, "contact_phone");
        Validation.Required(client.ContactEmail, "contact_email");
        Validation.Email(client.ContactEmail, "contact_email");
    }
}
