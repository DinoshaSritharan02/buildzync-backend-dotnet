namespace BuildZync.Infrastructure.Persistence;

public static class BuildZyncConnection
{
    public const string Name = "BuildZyncDb";

    public static string Require(string? connectionString)
    {
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException(
                "Connection string 'BuildZyncDb' is not configured. Set ConnectionStrings:BuildZyncDb through user secrets or an environment variable. Do not commit the database password.");
        }

        return connectionString;
    }
}
