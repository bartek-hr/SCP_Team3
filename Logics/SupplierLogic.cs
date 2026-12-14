using CargoHUB.Access;
using CargoHUB.Models;

namespace CargoHUB.Logics;

public sealed class SupplierLogic(SupplierAccess dataAccess, ItemAccess itemAccess)
{
    public IReadOnlyList<Supplier> GetAll() => dataAccess.GetAll();

    public Supplier? GetById(int id) => id > 0 ? dataAccess.GetById(id) : null;

    public void Add(Supplier supplier)
    {
        Validate(supplier);
        Validation.NotNegative(supplier.Id, "id");

        if (supplier.Id > 0 && GetById(supplier.Id) is not null)
        {
            throw new InvalidOperationException($"A supplier with ID {supplier.Id} already exists.");
        }

        supplier.CreatedAt = DateTime.UtcNow;
        supplier.UpdatedAt = supplier.CreatedAt;
        dataAccess.Add(supplier);
    }

    public bool Update(int id, Supplier supplier)
    {
        if (id <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(id));
        }

        if (GetById(id) is null)
        {
            return false;
        }

        Validate(supplier);
        Validation.MatchesRoute(supplier.Id, id);
        supplier.UpdatedAt = DateTime.UtcNow;
        return dataAccess.Update(id, supplier);
    }

    public bool Remove(int id)
    {
        if (id <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(id));
        }

        if (GetById(id) is null)
        {
            return false;
        }

        // New in C#: Python removed the supplier even when items still pointed to it.
        if (itemAccess.AnyForSupplier(id))
        {
            throw new InvalidOperationException($"Supplier {id} still has items.");
        }

        return dataAccess.Remove(id);
    }

    private static void Validate(Supplier supplier)
    {
        ArgumentNullException.ThrowIfNull(supplier);
        Validation.Required(supplier.Code, "code");
        Validation.Required(supplier.Name, "name");
        Validation.Required(supplier.Address, "address");
        Validation.Required(supplier.City, "city");
        Validation.Required(supplier.ZipCode, "zip_code");
        Validation.Required(supplier.Province, "province");
        Validation.Required(supplier.Country, "country");
        Validation.Required(supplier.ContactName, "contact_name");
        Validation.Required(supplier.PhoneNumber, "phone_number");
        Validation.Required(supplier.Reference, "reference");
    }
}
