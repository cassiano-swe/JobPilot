using Npgsql;

namespace SuperApp.IntegrationTests;

internal static class DatabaseMigrations
{
    public static async Task ApplyAllAsync(NpgsqlDataSource source)
    {
        foreach (var path in Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "migrations"), "*.sql").OrderBy(path => path, StringComparer.Ordinal))
        {
            await using var command = source.CreateCommand(await File.ReadAllTextAsync(path));
            await command.ExecuteNonQueryAsync();
        }
    }
}
