namespace PitchWise.Foosball.Host;

/// <summary>
/// The rules for a nick. A guest types it and everyone in the bar sees it, so only plain visible text passes: letters
/// of the Latin, Greek and Cyrillic alphabets, digits, single spaces and <c>- _ .</c>
/// </summary>
public static class Nick
{
    public const int MaxLength = 16;

    /// <summary>Ala and ala are one person.</summary>
    public static StringComparer Comparer => StringComparer.OrdinalIgnoreCase;

    /// <returns>The nick without needless spaces, or null when it is not allowed.</returns>
    public static string? Clean(string? text)
    {
        if (text is null || text.Length > 10 * MaxLength) return null; // no work for a text that is far too long
        var nick = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        try
        {
            nick = nick.Normalize(); // an ó typed as two characters is the same ó
        }
        catch (ArgumentException) // broken Unicode
        {
            return null;
        }
        return nick.Length <= MaxLength && nick.Any(IsLetterOrDigit) && nick.All(c => IsLetterOrDigit(c) || c is ' ' or '-' or '_' or '.') ? nick : null;
    }

    /// <summary>Not every alphabet: some have letters that are invisible or turn the text around.</summary>
    private static bool IsLetterOrDigit(char c) => char.IsLetterOrDigit(c) && c is < '\u0530' or (>= '\u1E00' and <= '\u1EFF');
}
