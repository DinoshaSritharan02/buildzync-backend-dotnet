namespace BuildZync.Domain.Modules.Shared;

/// <summary>
/// Application-owned concurrency step. The BIGINT database default starts at 1 and does not increment the token.
/// </summary>
public static class RecordVersion
{
    public const long Initial = 1;

    public static long RequireNext(long current)
    {
        if (current < Initial)
        {
            throw new InvalidOperationException("row_version must be at least 1 before it can advance.");
        }

        return checked(current + 1);
    }

    public static bool IsCurrent(long expected, long stored) => expected == stored;

    public static void RequireCurrent(long expected, long stored)
    {
        if (!IsCurrent(expected, stored))
        {
            throw new InvalidOperationException("The record version is stale. PostgreSQL does not increment row_version.");
        }
    }
}
