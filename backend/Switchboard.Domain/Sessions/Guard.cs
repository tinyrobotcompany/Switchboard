namespace Switchboard.Domain.Sessions;

/// <summary>Construction-time checks, so a malformed event fails where a reader builds it.</summary>
internal static class Guard
{
    public static string Text(string value, string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value, name);
        return value;
    }

    /// <summary>An optional value may be missing, but not blank.</summary>
    public static string? OptionalText(string? value, string name)
    {
        if (value is not null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(value, name);
        }

        return value;
    }

    public static string NotNull(string value, string name)
    {
        ArgumentNullException.ThrowIfNull(value, name);
        return value;
    }

    public static T Defined<T>(T value, string name) where T : struct, Enum =>
        Enum.IsDefined(value) ? value : throw new ArgumentOutOfRangeException(name, value, $"Unknown {typeof(T).Name}.");
}
