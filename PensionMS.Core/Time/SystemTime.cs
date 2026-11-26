namespace PensionMS.Core.Time;

/// <summary>
/// Single source for current UTC time.
/// </summary>
public static class SystemTime
{
    public static DateTimeOffset UtcNowOffset => TimeProvider.System.GetUtcNow();

    public static DateTime UtcNow => UtcNowOffset.UtcDateTime;
}
