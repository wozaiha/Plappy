using System.Security.Cryptography;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using Plappy.Library;

namespace Plappy.Game;

/// <summary>
/// The way for everyone around to see a clip its player can't really play: a chair's or a bed's without one, or an emote they don't have. They
/// sit on the ground, which anyone can, and the ground pose's file is a copy of the clip under that pose's name. Nobody has to be told: every
/// screen makes the same copy of the same file. Framework thread only.
/// </summary>
internal sealed unsafe class GroundSit(EmoteBook book, PenumbraLink penumbra, IDataManager data, IPluginLog log)
{
    /// <summary>The pose that carries them.</summary>
    public const string Key = "emote/j_pose01_loop";

    // The sync plugins send files from Penumbra's folder only. Without a meta.json, Penumbra takes this for no mod.
    private const string Folder = ".plappy";

    private readonly Dictionary<(string File, long Size, long Written), string?> copies = [];
    private string? name;
    private bool swept;

    /// <summary>
    /// Whether someone has to sit on the ground for <paramref name="key"/>. Which emotes others have can't be seen, so for them it may be.
    /// </summary>
    public bool Needed(Character* character, string key, bool you)
    {
        switch (AnimPaths.PoseOf(key).Posture)
        {
            case Posture.Chair or Posture.Doze:
                return OwnEmote.Current(character) != AnimPaths.PoseOf(key).Posture;
            case Posture.Emote:
                return !you || book.EmoteOf(key) is var emote && (emote == 0 || !AgentEmote.Instance()->CanUseEmote(emote));
            default:
                return false;
        }
    }

    /// <summary>The copy of a clip that plays as the ground pose; null when there can't be one, as for a clip that moves the upper body only.</summary>
    public string? Copy(string file)
    {
        try
        {
            var info = new FileInfo(file);
            var stamp = (file, info.Length, info.LastWriteTimeUtc.Ticks);
            if (copies.TryGetValue(stamp, out var known) && (known == null || File.Exists(known)))
                return known;
            name ??= data.GetFile(AnimPaths.Pap("c0101", Key))?.Data is { } own ? ClipMove.Name(own) : null;
            if (name == null || penumbra.Root is not { } root)
                return null;
            if (ClipMove.To(File.ReadAllBytes(file), name) is not { } moved)
                return copies[stamp] = null;
            var folder = Directory.CreateDirectory(Path.Combine(root, Folder));
            folder.Attributes |= FileAttributes.Hidden;
            Sweep(folder);
            // Named by what is in it: the game keeps a file it has loaded by its name.
            var copy = Path.Combine(folder.FullName, Convert.ToHexString(SHA1.HashData(moved)) + ".pap");
            if (!File.Exists(copy))
                File.WriteAllBytes(copy, moved);
            return copies[stamp] = copy;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            log.Warning(e, $"Could not make a ground sit of {file}.");
            return null;
        }
    }

    /// <summary>Deletes what earlier sessions left, once.</summary>
    private void Sweep(DirectoryInfo folder)
    {
        if (swept)
            return;
        swept = true;
        foreach (var old in folder.EnumerateFiles("*.pap"))
            if (Path.GetFileNameWithoutExtension(old.Name) is { Length: 40 } hash && hash.All(char.IsAsciiHexDigitUpper))
                old.Delete();
    }
}
