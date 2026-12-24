using System.Text.RegularExpressions;

namespace Plappy.Library;

/// <summary>
/// What a mod's folder in Penumbra's mod list says about it: whether it is a partner animation, and for how many. The user sorted it there, so
/// it counts more than the mod's name. No game access: the offline tests compile this file.
/// </summary>
/// <param name="People">How many take part; 0 when the folder doesn't say.</param>
internal sealed record PeopleHint(bool Paired, int People)
{
    /// <summary>Folders called 2P, 3P and so on; 1P is for one person.</summary>
    public const string Default = "#P";

    /// <summary>The hint of the innermost folder that is one of <paramref name="folders"/>, or null.</summary>
    /// <param name="path">The mod's place in the list, its own name last: <c>Animations/Sex/2P/A mod</c>.</param>
    /// <param name="folders">Folder names with commas between them, a # where the number of people is.</param>
    public static PeopleHint? Of(string? path, string folders)
    {
        var names = folders.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (var folder in (path ?? string.Empty).Split('/').SkipLast(1).Reverse())
            foreach (var name in names)
            {
                var match = Regex.Match(folder, $@"(?<!\w){Regex.Escape(name).Replace(@"\#", "(?<people>[1-9])")}(?!\w)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
                if (!match.Success)
                    continue;
                var people = match.Groups["people"].Success ? match.Groups["people"].Value[0] - '0' : 0;
                return new PeopleHint(people != 1, people is >= 2 and <= RoleGuess.MaxRoles ? people : 0);
            }
        return null;
    }
}
