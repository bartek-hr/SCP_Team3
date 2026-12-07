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

        await using IDbContextTransaction transaction = await dbContext.Database.BeginTransactionAsync();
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
                await EncryptTableAsync(connection, dbTransaction, entityType.GetTableName()!, columns);
            }
        }

        await transaction.CommitAsync();
    }

    private static async Task EncryptTableAsync(
        DbConnection connection, DbTransaction transaction, string table, string[] columns)
    {
        var rows = new List<(long Id, string[] Values)>();
        await using (DbCommand select = connection.CreateCommand())
        {
            select.Transaction = transaction;
            select.CommandText =
                $"SELECT \"id\", {string.Join(", ", columns.Select(column => $"\"{column}\""))} FROM \"{table}\" WHERE " +
                string.Join(" OR ", columns.Select(column => $"\"{column}\" NOT LIKE '{PersonalDataCipher.Prefix}%'"));
            await using DbDataReader reader = await select.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                rows.Add((reader.GetInt64(0), columns.Select((_, index) => reader.GetString(index + 1)).ToArray()));
            }
        }

        foreach ((long id, string[] values) in rows)
        {
            await using DbCommand update = connection.CreateCommand();
            update.Transaction = transaction;
            update.CommandText =
                $"UPDATE \"{table}\" SET {string.Join(", ", columns.Select((column, index) => $"\"{column}\" = @p{index}"))} WHERE \"id\" = @id";
            for (int index = 0; index < columns.Length; index++)
            {
                DbParameter parameter = update.CreateParameter();
                parameter.ParameterName = $"@p{index}";
                parameter.Value = PersonalDataCipher.IsEncrypted(values[index])
                    ? values[index]
                    : PersonalDataCipher.Encrypt(values[index]);
                update.Parameters.Add(parameter);
            }

            DbParameter idParameter = update.CreateParameter();
            idParameter.ParameterName = "@id";
            idParameter.Value = id;
            update.Parameters.Add(idParameter);
            await update.ExecuteNonQueryAsync();
        }
    }
}
