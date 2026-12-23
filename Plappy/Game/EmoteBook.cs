using Dalamud.Plugin.Services;
using Lumina.Excel.Sheets;
using Plappy.Library;
using Race = Plappy.Library.Race;

namespace Plappy.Game;

/// <summary>A timeline of the game: its row, whether it loops, and the emote that plays it (0 for a pose or none).</summary>
internal sealed record TimelineInfo(ushort Id, string Key, bool Loops, ushort Emote);

/// <summary>The game's timelines and emotes by timeline key, read once, and which file a body loads for one.</summary>
internal sealed class EmoteBook
{
    private readonly Dictionary<string, TimelineInfo> timelines = new(StringComparer.Ordinal);
    // Several rows can share a key: a pose's own, and one per emote that plays it.
    private readonly Dictionary<ushort, string> keys = [];
    private readonly PapLoadTable? table;

    public EmoteBook(IDataManager data, IPluginLog log)
    {
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        var emotes = new Dictionary<uint, ushort>();
        foreach (var emote in data.GetExcelSheet<Emote>())
        {
            var name = emote.Name.ExtractText();
            if (name.Length == 0)
                continue;
            // The standing loop, the way into it, then the sitting versions.
            for (var i = 0; i < Math.Min(4, emote.ActionTimeline.Count); i++)
                if (emote.ActionTimeline[i].RowId is > 0 and var row && emote.ActionTimeline[i].ValueNullable is { } timeline)
                {
                    emotes.TryAdd(row, (ushort)emote.RowId);
                    names.TryAdd(AnimPaths.Family(timeline.Key.ExtractText()), name);
                }
        }
        foreach (var row in data.GetExcelSheet<ActionTimeline>())
            if (row.RowId is > 0 and <= ushort.MaxValue && row.Key.ExtractText() is { Length: > 0 } key)
            {
                keys[(ushort)row.RowId] = key;
                timelines.TryAdd(key, new TimelineInfo((ushort)row.RowId, key, row.IsLoop, emotes.GetValueOrDefault(row.RowId)));
            }
        AnimPaths.EmoteNames = names;
        try
        {
            table = data.GetFile(PapLoadTable.GamePath)?.Data is { } bytes ? new PapLoadTable(bytes) : null;
        }
        catch (InvalidDataException e)
        {
            log.Warning(e, "The game's animation table couldn't be read; each race's own files are used.");
        }
    }

    /// <summary>The timeline a PAP key plays as; the standing idle's file is played by <c>normal/idle</c>.</summary>
    public TimelineInfo? Timeline(string key) => timelines.GetValueOrDefault(Played(key));

    /// <summary>Whether timeline <paramref name="id"/> plays the clip of <paramref name="key"/>, or the one leading into it.</summary>
    public bool Plays(ushort id, string key) => keys.TryGetValue(id, out var playing) && (playing == Played(key) || playing == AnimPaths.BaseKey(key) + "_start");

    /// <summary>Whether a timeline is the way into or out of a pose. The game's own loop flag is set on these too.</summary>
    public bool Leads(ushort id) => keys.TryGetValue(id, out var key) && (key.EndsWith("_start", StringComparison.Ordinal) || key.EndsWith("_end", StringComparison.Ordinal));

    private static string Played(string key) => key == "resident/idle" ? "normal/idle" : key;

    /// <summary>The emote that plays <paramref name="key"/> (its loop or the clip leading into it), 0 when none does.</summary>
    public ushort EmoteOf(string key) => Timeline(key)?.Emote is > 0 and var own ? own : Timeline(AnimPaths.BaseKey(key) + "_start")?.Emote ?? 0;

    /// <summary>The file a body of <paramref name="race"/> really loads for a PAP key: another race's when the game's table borrows one.</summary>
    public string PapPath(Race race, string key)
    {
        var path = AnimPaths.Pap(race.Code, key);
        return table?.Resolve(path) ?? path;
    }
}
