using System.Collections.Concurrent;
using Dalamud.Plugin.Services;
using Plappy.Library;
using Plappy.Sync;

namespace Plappy.Game;

/// <summary>The figures of one animation, with how they are framed; or why there are none.</summary>
internal sealed record Wire(IReadOnlyList<WireActor> Actors, (System.Numerics.Vector2 Centre, float Side) Fit, string Problem);

/// <summary>
/// Turns animation files into stick figures: reads them on a task, samples one per tick with the game's Havok on the framework thread, and
/// keeps the result by the file's content, so each file is sampled once ever. Only for tiles on screen. Framework thread only.
/// </summary>
internal sealed class WireMaker(string folder, Director director, PenumbraLink penumbra, IDataManager data, ActorPlayer player, IPluginLog log) : IDisposable
{
    /// <summary>The figures are seen from this side: a little to the right of the front.</summary>
    public const float Yaw = -.7f;
    private const int Reading = 3;

    private sealed class Clip
    {
        public Task? Read;
        public WireClip? Made;
        public string Problem = string.Empty;
        public string Cache = string.Empty;
        public bool Done;
    }

    private readonly Dictionary<string, Clip> clips = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, (PairAnimation Of, Wire Wire)> made = [];
    private readonly Dictionary<string, (PairAnimation Of, List<(RoleFiles? Files, string Problem)> Roles)> looked = [];
    private bool lookedNow;
    private Race? body;
    private readonly ConcurrentQueue<(Clip Clip, byte[] Pap)> waiting = new();
    private readonly Dictionary<ushort, byte[]?> skeletons = [];

    /// <summary>The animation's figures; null while they are being made.</summary>
    public Wire? Get(PairAnimation animation)
    {
        if (made.TryGetValue(animation.Id, out var known) && ReferenceEquals(known.Of, animation))
            return known.Wire;
        if (!looked.TryGetValue(animation.Id, out var found) || !ReferenceEquals(found.Of, animation))
        {
            // Reads the mod and asks Penumbra: one a frame, however many tiles just came into view.
            if (lookedNow)
                return null;
            lookedNow = true;
            // Your own body picks the options, as it would when you play it.
            var race = YourBody() ?? Race.Of("c0101")!;
            looked[animation.Id] = found = (animation, [.. animation.Roles.Select(role => director.FilesFor(role, race, null))]);
        }
        var actors = new List<WireActor>();
        var problem = string.Empty;
        foreach (var (role, (files, why)) in animation.Roles.Zip(found.Roles))
        {
            if (files == null)
            {
                problem = why;
                continue;
            }
            if (Load(files.Main) is not { } clip)
                return null;
            if (clip.Made is { } figure)
                actors.Add(new WireActor(figure, Placement.Of(role), role.Lead));
            else
                problem = clip.Problem;
        }
        var wire = new Wire(actors, WireView.Fit(actors, Yaw), actors.Count > 0 ? string.Empty : problem);
        made[animation.Id] = (animation, wire);
        return wire;
    }

    private unsafe Race? YourBody() => ActorPlayer.Body(player.At(0));

    /// <summary>The mods or a role changed: everything is looked up again (from the kept clips).</summary>
    public void Forget()
    {
        made.Clear();
        looked.Clear();
        clips.Clear();
        skeletons.Clear();
    }

    public void Forget(string id)
    {
        made.Remove(id);
        looked.Remove(id);
    }

    private Clip? Load(string file)
    {
        if (clips.TryGetValue(file, out var clip))
            return clip.Done ? clip : null;
        if (clips.Values.Count(each => each.Read is { IsCompleted: false }) >= Reading)
            return null;
        clips[file] = clip = new Clip();
        clip.Read = Task.Run(() =>
        {
            try
            {
                if (ModLibrary.Hash(file) is not { } hash)
                    throw new IOException("The animation file couldn't be read.");
                clip.Cache = Path.Combine(folder, hash + ".plw");
                if (File.Exists(clip.Cache))
                {
                    using var stream = File.OpenRead(clip.Cache);
                    clip.Made = WireClip.Read(stream);
                }
                if (clip.Made != null)
                    clip.Done = true;
                else
                    waiting.Enqueue((clip, File.ReadAllBytes(file)));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                clip.Problem = e.Message;
                clip.Done = true;
            }
        });
        return null;
    }

    public void Tick()
    {
        lookedNow = false;
        // Another character, or another race: the options that fit are others.
        if (YourBody() is { } now && now != body)
        {
            if (body != null || looked.Count > 0)
            {
                made.Clear();
                looked.Clear();
            }
            body = now;
        }
        if (!waiting.TryDequeue(out var next))
            return;
        var (clip, pap) = next;
        try
        {
            var race = Havok.PapRace(pap);
            clip.Made = Havok.Sample(pap, Skeleton(race) ?? throw new InvalidDataException("The animation is for a body the game doesn't have."));
            _ = Task.Run(() =>
            {
                try
                {
                    Directory.CreateDirectory(folder);
                    using var stream = File.Create(clip.Cache);
                    clip.Made.Write(stream);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    log.Debug($"A wireframe couldn't be kept: {e.Message}");
                }
            });
        }
        catch (InvalidDataException e)
        {
            clip.Problem = e.Message;
        }
        clip.Done = true;
    }

    /// <summary>The skeleton of a race as your mods have it, since animations may move bones only a skeleton mod adds.</summary>
    private byte[]? Skeleton(ushort race)
    {
        if (skeletons.TryGetValue(race, out var known))
            return known;
        var path = $"chara/human/c{race:D4}/skeleton/base/b0001/skl_c{race:D4}b0001.sklb";
        var file = penumbra.ResolvePlayer(path);
        try
        {
            return skeletons[race] = Path.IsPathRooted(file) ? File.ReadAllBytes(file) : data.GetFile(path)?.Data;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            log.Warning(e, $"Could not read {file}.");
            return skeletons[race] = data.GetFile(path)?.Data;
        }
    }

    public void Dispose() => waiting.Clear();
}
