using System.Data.Common;
using CargoHUB.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace CargoHUB.Datasource;

public static class PersonalDataEncryptionExtensions
{
    // The migrations import the legacy data as plain text. This encrypts every personal-data
    // value that is not encrypted yet. Running it again changes nothing.
    public static async Task EncryptPersonalDataAsync(this IServiceProvider services)
    {
        await using var scope = services.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<CargoHubDbContext>();

        bool encryptedAny = false;
        var encryptedTables = new List<(string Table, string[] Columns)>();

        await using (IDbContextTransaction transaction = await dbContext.Database.BeginTransactionAsync())
        {
            DbConnection connection = dbContext.Database.GetDbConnection();
            DbTransaction dbTransaction = transaction.GetDbTransaction();

            // The columns come from the model, so this follows CargoHubDbContext automatically.
            foreach (var entityType in dbContext.Model.GetEntityTypes())
            {
                string[] columns = entityType.GetProperties()
                    .Where(property => ReferenceEquals(property.GetValueConverter(), PersonalDataCipher.Converter))
                    .Select(property => property.GetColumnName())
                    .ToArray();
                if (columns.Length > 0)
                {
                    string table = entityType.GetTableName()!;
                    encryptedTables.Add((table, columns));
                    if (await EncryptTableAsync(connection, dbTransaction, table, columns) > 0)
                    {
                        encryptedAny = true;
                    }
                }
            }

            // Fail fast before /health/ready if the configured key cannot decrypt existing data.
            foreach ((string table, string[] columns) in encryptedTables)
            {
                await VerifyReadableKeyAsync(connection, dbTransaction, table, columns[0]);
            }

            await transaction.CommitAsync();
        }

        if (encryptedAny)
        {
            await ReclaimPlaintextPagesAsync(dbContext);
        }
    }

    private static async Task<int> EncryptTableAsync(
        DbConnection connection, DbTransaction transaction, string table, string[] columns)
    {
        var rows = new List<(long Id, string?[] Values)>();
        await using (DbCommand select = connection.CreateCommand())
        {
            select.Transaction = transaction;
            select.CommandText =
                $"SELECT \"id\", {string.Join(", ", columns.Select(column => $"\"{column}\""))} FROM \"{table}\" WHERE " +
                string.Join(" OR ", columns.Select(column => $"\"{column}\" NOT GLOB '{PersonalDataCipher.Prefix}*'"));
            await using DbDataReader reader = await select.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                // Optional columns (like a user's email) may be NULL; NULL holds no personal data.
                rows.Add((reader.GetInt64(0), columns
                    .Select((_, index) => reader.IsDBNull(index + 1) ? null : reader.GetString(index + 1))
                    .ToArray()));
            }
        }

        foreach ((long id, string?[] values) in rows)
        {
            await using DbCommand update = connection.CreateCommand();
            update.Transaction = transaction;
            update.CommandText =
                $"UPDATE \"{table}\" SET {string.Join(", ", columns.Select((column, index) => $"\"{column}\" = @p{index}"))} WHERE \"id\" = @id";
            for (int index = 0; index < columns.Length; index++)
            {
                DbParameter parameter = update.CreateParameter();
                parameter.ParameterName = $"@p{index}";
                parameter.Value = values[index] switch
                {
                    null => DBNull.Value,
                    string value when PersonalDataCipher.IsEncrypted(value) => value,
                    string value => PersonalDataCipher.Encrypt(value),
                };
                update.Parameters.Add(parameter);
            }

            DbParameter idParameter = update.CreateParameter();
            idParameter.ParameterName = "@id";
            idParameter.Value = id;
            update.Parameters.Add(idParameter);
            await update.ExecuteNonQueryAsync();
        }

        return rows.Count;
    }

    private static async Task VerifyReadableKeyAsync(
        DbConnection connection, DbTransaction transaction, string table, string column)
    {
        await using DbCommand select = connection.CreateCommand();
        select.Transaction = transaction;
        select.CommandText =
            $"SELECT \"{column}\" FROM \"{table}\" WHERE \"{column}\" GLOB '{PersonalDataCipher.Prefix}*' LIMIT 1";
        object? sample = await select.ExecuteScalarAsync();
        if (sample is string encrypted)
        {
            _ = PersonalDataCipher.Decrypt(encrypted);
        }
    }

    private static async Task ReclaimPlaintextPagesAsync(CargoHubDbContext dbContext)
    {
        DbConnection connection = dbContext.Database.GetDbConnection();
        bool openedHere = connection.State != System.Data.ConnectionState.Open;
        if (openedHere)
        {
            await dbContext.Database.OpenConnectionAsync();
        }

        try
        {
            await using (DbCommand checkpoint = connection.CreateCommand())
            {
                checkpoint.CommandText = "PRAGMA wal_checkpoint(TRUNCATE);";
                await checkpoint.ExecuteNonQueryAsync();
            }

            await using (DbCommand vacuum = connection.CreateCommand())
            {
                vacuum.CommandText = "VACUUM;";
                await vacuum.ExecuteNonQueryAsync();
            }
        }
        finally
        {
            if (openedHere)
            {
                await dbContext.Database.CloseConnectionAsync();
            }
        }
    }
}
