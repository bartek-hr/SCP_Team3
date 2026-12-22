using System.Security.Cryptography;
using CargoHUB.Access;
using CargoHUB.Datasource;
using CargoHUB.Models;
using CargoHUB.Security;
using CargoHUB.Tests.Infrastructure;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CargoHUB.Tests.Security;

[TestClass]
public sealed class PersonalDataEncryptionTests : DatabaseTest
{
    [TestCleanup]
    public void RestoreKey() => PersonalDataCipher.UseDevelopmentKey();

    [TestMethod]
    public void ClientPersonalDataIsUnreadableInTheDatabaseAndUnchangedThroughTheApiLayer()
    {
        Client client = TestData.CreateClient();
        new ClientAccess(Context).Add(client);
        Context.ChangeTracker.Clear();

        Dictionary<string, string> row = ReadRow(Context, "Clients", client.Id);
        foreach (string column in new[] { "address", "zip_code", "contact_name", "contact_phone", "contact_email" })
        {
            AssertEncrypted(row[column], column);
        }

        CollectionAssert.DoesNotContain(row.Values, "Klantstraat 1");
        CollectionAssert.DoesNotContain(row.Values, "test-client@example.com");
        Assert.AreEqual("Test Client", row["name"]);
        Assert.AreEqual("Rotterdam", row["city"]);

        Client stored = new ClientAccess(Context).GetById(client.Id)!;
        Assert.AreEqual("Klantstraat 1", stored.Address);
        Assert.AreEqual("3011 AB", stored.ZipCode);
        Assert.AreEqual("Test Klant", stored.ContactName);
        Assert.AreEqual("(010) 7654321", stored.ContactPhone);
        Assert.AreEqual("test-client@example.com", stored.ContactEmail);
    }

    [TestMethod]
    public void SupplierPersonalDataIsUnreadableInTheDatabaseAndUnchangedThroughTheApiLayer()
    {
        var supplier = new Supplier
        {
            Code = "SUP-TEST",
            Name = "Test Leverancier B.V.",
            Address = "Leverweg 5",
            City = "Utrecht",
            ZipCode = "3511 AA",
            Province = "Utrecht",
            Country = "Netherlands",
            ContactName = "Joëlle Test",
            PhoneNumber = "+31 30 1234567",
            Reference = "REF-1",
            CreatedAt = TestData.CreatedAt,
            UpdatedAt = TestData.UpdatedAt,
        };
        new SupplierAccess(Context).Add(supplier);
        Context.ChangeTracker.Clear();

        Dictionary<string, string> row = ReadRow(Context, "Suppliers", supplier.Id);
        foreach (string column in new[] { "address", "zip_code", "contact_name", "phone_number" })
        {
            AssertEncrypted(row[column], column);
        }

        Assert.AreEqual("Test Leverancier B.V.", row["name"]);
        Assert.AreEqual("SUP-TEST", row["code"]);

        Supplier stored = new SupplierAccess(Context).GetById(supplier.Id)!;
        Assert.AreEqual("Leverweg 5", stored.Address);
        Assert.AreEqual("3511 AA", stored.ZipCode);
        Assert.AreEqual("Joëlle Test", stored.ContactName);
        Assert.AreEqual("+31 30 1234567", stored.PhoneNumber);
    }

    [TestMethod]
    public void UserPersonalDataIsUnreadableInTheDatabase()
    {
        var user = new User
        {
            Username = "j.jansen",
            DisplayName = "Jan Jansen",
            Email = "j.jansen@example.com",
            ApiKeyHash = ApiKeyHasher.Hash("personal-key"),
            CreatedAt = TestData.CreatedAt,
            UpdatedAt = TestData.UpdatedAt,
        };
        Context.Users.Add(user);
        Context.SaveChanges();
        Context.ChangeTracker.Clear();

        Dictionary<string, string> row = ReadRow(Context, "Users", user.Id);
        AssertEncrypted(row["display_name"], "display_name");
        AssertEncrypted(row["email"], "email");
        Assert.AreEqual("j.jansen", row["username"]);

        User stored = Context.Users.AsNoTracking().Single(stored => stored.Id == user.Id);
        Assert.AreEqual("Jan Jansen", stored.DisplayName);
        Assert.AreEqual("j.jansen@example.com", stored.Email);
    }

    // The email of a user is optional. The startup step must skip NULL instead of failing on it.
    [TestMethod]
    public async Task StartupEncryptsUsersWithoutAnEmailAsync()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using ServiceProvider services = new ServiceCollection()
            .AddDbContext<CargoHubDbContext>(options => options.UseSqlite(connection))
            .BuildServiceProvider();
        await services.ApplyMigrationsAsync();
        await using AsyncServiceScope scope = services.CreateAsyncScope();
        CargoHubDbContext context = scope.ServiceProvider.GetRequiredService<CargoHubDbContext>();
        await context.Database.ExecuteSqlRawAsync(
            "INSERT INTO \"Users\" (\"username\", \"display_name\", \"email\", \"api_key_hash\", \"is_active\", \"created_at\", \"updated_at\") " +
            "VALUES ('p.pieters', 'Piet Pieters', NULL, 'hash', 1, '2024-01-01', '2024-01-01')");

        await services.EncryptPersonalDataAsync();

        Dictionary<string, string> row = ReadRow(context, "Users", 1);
        AssertEncrypted(row["display_name"], "display_name");
        Assert.AreEqual(string.Empty, row["email"]);
        User user = await context.Users.AsNoTracking().SingleAsync();
        Assert.AreEqual("Piet Pieters", user.DisplayName);
        Assert.IsNull(user.Email);
    }

    [TestMethod]
    public void EqualValuesGetDifferentCiphertexts()
    {
        string first = PersonalDataCipher.Encrypt("same value");
        string second = PersonalDataCipher.Encrypt("same value");

        Assert.AreNotEqual(first, second);
        Assert.AreEqual("same value", PersonalDataCipher.Decrypt(first));
        Assert.AreEqual("same value", PersonalDataCipher.Decrypt(second));
    }

    [TestMethod]
    public void AValueCannotBeReadWithAnotherKey()
    {
        string stored = PersonalDataCipher.Encrypt("Thomas Spruyt");

        PersonalDataCipher.UseKey(Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)));

        Assert.ThrowsException<AuthenticationTagMismatchException>(() => PersonalDataCipher.Decrypt(stored));
    }

    [TestMethod]
    public void TheKeyFromTheEnvironmentIsUsed()
    {
        string key = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        string withDevelopmentKey = PersonalDataCipher.Encrypt("value");

        PersonalDataCipher.Configure(key, isDevelopment: false);

        Assert.AreEqual("value", PersonalDataCipher.Decrypt(PersonalDataCipher.Encrypt("value")));
        Assert.ThrowsException<AuthenticationTagMismatchException>(() => PersonalDataCipher.Decrypt(withDevelopmentKey));
    }

    [DataTestMethod]
    [DataRow(null)]
    [DataRow("")]
    [DataRow("   ")]
    public void ProductionRefusesToStartWithoutAKey(string? key)
    {
        InvalidOperationException exception = Assert.ThrowsException<InvalidOperationException>(
            () => PersonalDataCipher.Configure(key, isDevelopment: false));

        StringAssert.Contains(exception.Message, PersonalDataCipher.EnvironmentVariable);
    }

    [DataTestMethod]
    [DataRow("not base64!")]
    [DataRow("dG9vIHNob3J0")]
    public void AnInvalidKeyIsRejected(string key)
    {
        Assert.ThrowsException<InvalidOperationException>(() => PersonalDataCipher.Configure(key, isDevelopment: true));
    }

    // The migrations import the legacy data as plain text; the startup step encrypts it.
    [TestMethod]
    public async Task ExistingRowsAreEncryptedAtStartupAndStayReadableAsync()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using ServiceProvider services = new ServiceCollection()
            .AddDbContext<CargoHubDbContext>(options => options.UseSqlite(connection))
            .BuildServiceProvider();
        await services.ApplyMigrationsAsync();
        await using AsyncServiceScope scope = services.CreateAsyncScope();
        CargoHubDbContext context = scope.ServiceProvider.GetRequiredService<CargoHubDbContext>();
        Assert.AreEqual("Thomas Spruyt", ReadRow(context, "Clients", 1)["contact_name"]);

        await services.EncryptPersonalDataAsync();

        Assert.AreEqual(0, CountPlainValues(context, "Clients", "address", "zip_code", "contact_name", "contact_phone", "contact_email"));
        Assert.AreEqual(0, CountPlainValues(context, "Suppliers", "address", "zip_code", "contact_name", "phone_number"));
        Dictionary<string, string> row = ReadRow(context, "Clients", 1);
        Assert.AreEqual("Jumbo Amersfoort Leusderweg", row["name"]);

        Client client = await context.Clients.AsNoTracking().SingleAsync(stored => stored.Id == 1);
        Assert.AreEqual("Leusderweg 152", client.Address);
        Assert.AreEqual("9704WL", client.ZipCode);
        Assert.AreEqual("Thomas Spruyt", client.ContactName);
        Assert.AreEqual("(0252) 880957", client.ContactPhone);
        Assert.AreEqual("heerkenssofia@koninklijke.com", client.ContactEmail);
        Supplier supplier = await context.Suppliers.AsNoTracking().SingleAsync(stored => stored.Id == 1);
        Assert.AreEqual("Joëlle Huijbrechts", supplier.ContactName);
        Assert.AreEqual("+31459-606339", supplier.PhoneNumber);

        // A second start must leave the encrypted values alone.
        await services.EncryptPersonalDataAsync();
        CollectionAssert.AreEqual(row.Values, ReadRow(context, "Clients", 1).Values);
    }

    [TestMethod]
    public async Task StartupRejectsWrongKeyOnAlreadyEncryptedDatabaseAsync()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using ServiceProvider services = new ServiceCollection()
            .AddDbContext<CargoHubDbContext>(options => options.UseSqlite(connection))
            .BuildServiceProvider();
        await services.ApplyMigrationsAsync();
        await services.EncryptPersonalDataAsync();

        PersonalDataCipher.UseKey(Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)));

        await Assert.ThrowsExceptionAsync<AuthenticationTagMismatchException>(
            () => services.EncryptPersonalDataAsync());
    }

    [TestMethod]
    public async Task BackfillUsesCaseSensitivePrefixCheckAndScrubsPlaintextOnDiskAsync()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"cargohub-enc-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string dbPath = Path.Combine(tempDir, "test.sqlite");
        string connectionString = $"Data Source={dbPath};Pooling=False";

        try
        {
            await using (ServiceProvider services = new ServiceCollection()
                .AddDbContext<CargoHubDbContext>(options => options.UseSqlite(connectionString))
                .BuildServiceProvider())
            {
                await services.ApplyMigrationsAsync();

                // Insert an uppercase prefix plaintext value to prove GLOB is case-sensitive.
                await using (AsyncServiceScope seedScope = services.CreateAsyncScope())
                {
                    CargoHubDbContext seedContext = seedScope.ServiceProvider.GetRequiredService<CargoHubDbContext>();
                    await seedContext.Database.ExecuteSqlRawAsync(
                        "UPDATE \"Clients\" SET \"address\" = 'ENC:V1:NotEncryptedYet-SecretStreet' WHERE \"id\" = 1");
                }

                await services.EncryptPersonalDataAsync();

                await using AsyncServiceScope readScope = services.CreateAsyncScope();
                CargoHubDbContext readContext = readScope.ServiceProvider.GetRequiredService<CargoHubDbContext>();
                Client client = await readContext.Clients.AsNoTracking().SingleAsync(c => c.Id == 1);
                Assert.AreEqual("ENC:V1:NotEncryptedYet-SecretStreet", client.Address);
            }

            string rawBytes = System.Text.Encoding.Latin1.GetString(await File.ReadAllBytesAsync(dbPath));
            StringAssert.DoesNotMatch(rawBytes, new System.Text.RegularExpressions.Regex("NotEncryptedYet-SecretStreet"));
            StringAssert.DoesNotMatch(rawBytes, new System.Text.RegularExpressions.Regex("heerkenssofia@koninklijke\\.com"));
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    private static void AssertEncrypted(string stored, string column) =>
        Assert.IsTrue(PersonalDataCipher.IsEncrypted(stored), $"Column {column} holds '{stored}'.");

    // Reads the raw column values, without the decryption of the DbContext.
    private static Dictionary<string, string> ReadRow(CargoHubDbContext context, string table, int id)
    {
        using var command = context.Database.GetDbConnection().CreateCommand();
        command.CommandText = $"SELECT * FROM \"{table}\" WHERE \"id\" = {id}";
        using var reader = command.ExecuteReader();
        Assert.IsTrue(reader.Read(), $"{table} has no row {id}.");
        return Enumerable.Range(0, reader.FieldCount)
            .ToDictionary(reader.GetName, index => reader.GetValue(index).ToString()!);
    }

    private static long CountPlainValues(CargoHubDbContext context, string table, params string[] columns)
    {
        using var command = context.Database.GetDbConnection().CreateCommand();
        command.CommandText = $"SELECT COUNT(*) FROM \"{table}\" WHERE " +
            string.Join(" OR ", columns.Select(column => $"\"{column}\" NOT LIKE '{PersonalDataCipher.Prefix}%'"));
        return (long)command.ExecuteScalar()!;
    }
}
