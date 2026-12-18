namespace OpenMemeProtocol.Abstractions;

public enum OmpProfile
{
    Shared = 0,
    Backup = 1
}

public static class OmpProfileExtensions
{
    public static string ToWireValue(this OmpProfile profile) => profile switch
    {
        OmpProfile.Backup => "backup",
        _ => "shared"
    };

    public static bool TryParse(string? value, out OmpProfile profile)
    {
        if (string.Equals(value, "backup", StringComparison.Ordinal))
        {
            profile = OmpProfile.Backup;
            return true;
        }

        if (string.Equals(value, "shared", StringComparison.Ordinal))
        {
            profile = OmpProfile.Shared;
            return true;
        }

        profile = OmpProfile.Shared;
        return false;
    }
}
