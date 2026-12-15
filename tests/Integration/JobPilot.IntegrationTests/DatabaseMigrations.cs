using Npgsql;

namespace JobPilot.IntegrationTests;

internal static class DatabaseMigrations
{
    public static async Task ApplyAllAsync(NpgsqlDataSource source)
        => await ApplyThroughAsync(source, null);

    public static async Task ApplyThroughAsync(NpgsqlDataSource source, string? lastFileName)
    {
        foreach (var path in Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "migrations"), "*.sql").OrderBy(path => path, StringComparer.Ordinal))
        {
            await using var command = source.CreateCommand(await File.ReadAllTextAsync(path));
            await command.ExecuteNonQueryAsync();
            if (Path.GetFileName(path) == lastFileName) break;
        }
    }
}
