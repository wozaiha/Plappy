using System.Runtime.CompilerServices;
using System.Xml.Linq;
using Plappy.Windows;
using static Plappy.Tests.Support;

namespace Plappy.Tests;

internal static class ChangelogScenarios
{
    public static void Releases()
    {
        var versions = Changelog.Releases.Select(release => Version.Parse(release.Version)).ToList();
        Check(versions.SequenceEqual(versions.Distinct().OrderDescending()), "newest first, each version once");
        Check(Changelog.Releases.All(release => release.Entries.Count > 0), "every release has its notes");
        var version = Version.Parse(XDocument.Load(Project()).Descendants("Version").Single().Value);
        Same(version.ToString(version.Revision > 0 ? 4 : 3), Changelog.Releases[0].Version, "a new version needs its notes");
    }

    private static string Project([CallerFilePath] string here = "") => Path.Combine(Path.GetDirectoryName(here)!, "..", "Plappy", "Plappy.csproj");
}
