namespace HostPortal.Caching;

/// <summary>
/// Builds cache keys and tags in one format, <c>{system}:{area}:{id}</c>, so systems sharing one Redis never collide
/// and an admin can tell from a key who owns it.
/// </summary>
public static class CacheKeys
{
    public static string For(string system, string area, params string[] parts)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(system);
        ArgumentException.ThrowIfNullOrWhiteSpace(area);
        var suffix = parts.Length == 0 ? string.Empty : ":" + string.Join(':', parts.Select(Normalize));
        return $"{Normalize(system)}:{Normalize(area)}{suffix}";
    }

    private static string Normalize(string value) => value.Trim().ToLowerInvariant().Replace(' ', '-');
}

/// <summary>Tags group cache entries so they can be removed together, for example everything cached for one user.</summary>
public static class CacheTags
{
    public static string User(string userId) => $"user:{userId}";
    public static string System(string systemId) => $"system:{systemId}";
}
