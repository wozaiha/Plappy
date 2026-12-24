using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Textures.TextureWraps;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.UI;
using Plappy.Library;
using Plappy.Windows;

namespace Plappy.Game;

/// <summary>
/// Takes preview pictures in GPose, one animation after another: played on your copy and spawned partners, moved to the part of the clip the
/// settings name, left to settle, then a square of the screen around everyone's bones, taken before any plugin window draws. The game's own
/// UI is hidden meanwhile and the camera is left where the user put it. Framework thread only, but for saving the picture.
/// </summary>
internal sealed class PictureJob(Configuration config, Director director, WireMaker wires, ActorPlayer player, Pictures pictures, LibraryStore library, IGameGui gui, ITextureProvider textures,
    ITextureReadbackProvider readback, IClientState client, IPluginLog log) : IDisposable
{
    // PNG's WIC container (GUID_ContainerFormatPng).
    private static readonly Guid Png = new("1b7cfaf4-713f-473c-bbcd-6137425faeaf");
    private const long StartLimit = 25_000, ShotLimit = 6000;
    private const float Margin = .08f;

    private List<string> queue = [];
    private int at;
    private bool playing, looked;
    private long since;
    private long shootAt;
    private Task<string>? shot;
    private CancellationTokenSource? cancel;
    private bool uiHidden;

    public bool Running { get; private set; }

    public int Total => queue.Count;

    public int Done => at;

    public int Made { get; private set; }

    /// <summary>How the last run went.</summary>
    public string Message { get; private set; } = string.Empty;

    /// <summary>The animations that got no picture, with why.</summary>
    public List<(string Name, string Why)> Skipped { get; } = [];

    public string? Start(IEnumerable<string> animations)
    {
        if (!client.IsGPosing)
            return "Enter GPose first, and point the camera at your character.";
        if (Running)
            return "Already taking pictures.";
        queue = [.. animations];
        if (queue.Count == 0)
            return "Nothing here needs a picture.";
        (at, Made, playing, looked, since, Message) = (0, 0, false, false, Environment.TickCount64, string.Empty);
        Skipped.Clear();
        Running = true;
        HideUi(true);
        return null;
    }

    public void Stop() => End("Stopped. ");

    public void Tick()
    {
        if (!Running)
            return;
        // Whatever goes wrong, the game's UI comes back.
        try { Step(); }
        catch (Exception e)
        {
            log.Error(e, "Taking preview pictures stopped.");
            End("Something went wrong; see the log. ");
        }
    }

    private void Step()
    {
        if (!client.IsGPosing)
        {
            End("GPose ended. ");
            return;
        }
        var now = Environment.TickCount64;
        if (shot is { } saving)
        {
            if (!saving.IsCompleted)
            {
                if (now - since > ShotLimit)
                    Skip("the picture couldn't be taken");
                return;
            }
            if (saving.IsCompletedSuccessfully)
            {
                var old = library.Note(queue[at])?.Picture;
                library.Edit(queue[at], note => note.Picture = saving.Result);
                library.Save();
                if (old != null)
                    pictures.Delete(old);
                Made++;
                Next();
            }
            else
            {
                log.Warning(saving.Exception?.InnerException, "A preview picture couldn't be saved.");
                Skip("the picture couldn't be saved");
            }
            return;
        }
        if (at >= queue.Count)
        {
            End(string.Empty);
            return;
        }
        if (!playing)
        {
            if (library.Find(queue[at]) is not { } animation)
            {
                Skip("it is gone");
                return;
            }
            // Its files are read first, to see who has to be turned round; the ones it has now, in case an option was switched since.
            if (!looked)
                wires.Forget(animation.Id);
            looked = true;
            if (wires.Placed(animation) is not { } placed)
            {
                if (now - since > StartLimit)
                    Skip("its files couldn't be read");
                return;
            }
            if (director.PlayInGPose(placed, 0, null) is { } why)
            {
                Skip(why);
                return;
            }
            (playing, since, shootAt) = (true, now, 0);
            return;
        }
        if (!director.Active)
        {
            Skip(director.Status);
            return;
        }
        if (!director.Started)
        {
            if (now - since > StartLimit)
                Skip("it never started");
            return;
        }
        if (shootAt == 0)
        {
            // It runs through the settling time and is at the wanted part when the picture is taken.
            var length = director.People.Where(person => person.Files != null).Select(person => player.Facts(person.Files!.Main).Max(clip => clip.Duration)).DefaultIfEmpty(0).Max();
            director.SkipTo(length * Math.Clamp(config.PictureAt, 0, 1) - config.PictureWait);
            shootAt = now + (long)(Math.Clamp(config.PictureWait, .2f, 5) * 1000);
            return;
        }
        if (now < shootAt)
            return;
        if (Crop() is not { } crop)
        {
            Skip("someone is outside the picture; move the camera");
            return;
        }
        cancel = new CancellationTokenSource();
        since = now;
        shot = Shoot(ImGui.GetMainViewport().ID, crop.From, crop.To, pictures.NewName(".png"), cancel.Token);
    }

    /// <summary>The square of the screen around everybody, as parts of it; null when somebody is off it.</summary>
    private unsafe (Vector2 From, Vector2 To)? Crop()
    {
        var size = ImGui.GetMainViewport().Size;
        var min = new Vector2(float.MaxValue);
        var max = new Vector2(float.MinValue);
        foreach (var person in director.People)
        {
            var character = player.At(person.Index);
            if (ActorPlayer.Skeleton(character) == null)
                return null;
            var drawn = character->GetCharacterBase();
            var pose = drawn->Skeleton->PartialSkeletons[0].GetHavokPose(0);
            if (pose == null)
                return null;
            for (var i = 0; i < pose->ModelPose.Length; i++)
            {
                var bone = pose->ModelPose[i].Translation;
                Vector3 place = drawn->Skeleton->Transform.Position;
                Quaternion turn = drawn->Skeleton->Transform.Rotation;
                Vector3 scale = drawn->Skeleton->Transform.Scale;
                var world = place + Vector3.Transform(new Vector3(bone.X, bone.Y, bone.Z) * scale, turn);
                if (!gui.WorldToScreen(world, out var screen, out _))
                    return null;
                screen -= ImGui.GetMainViewport().Pos;
                min = Vector2.Min(min, screen);
                max = Vector2.Max(max, screen);
            }
        }
        if (min.X > max.X || max.X < 0 || max.Y < 0 || min.X > size.X || min.Y > size.Y)
            return null;
        var side = Math.Min(Math.Max(max.X - min.X, max.Y - min.Y) / (1 - 2 * Margin), Math.Min(size.X, size.Y));
        if (side < 48)
            return null;
        var corner = (min + max) / 2 - new Vector2(side / 2);
        corner = new Vector2(Math.Clamp(corner.X, 0, size.X - side), Math.Clamp(corner.Y, 0, size.Y - side));
        return (corner / size, (corner + new Vector2(side)) / size);
    }

    private async Task<string> Shoot(uint viewport, Vector2 from, Vector2 to, string name, CancellationToken token)
    {
        using var full = await textures.CreateFromImGuiViewportAsync(
            new ImGuiViewportTextureArgs { ViewportId = viewport, TakeBeforeImGuiRender = true, KeepTransparency = false, Uv0 = from, Uv1 = to }, "Plappy", token).ConfigureAwait(false);
        var scale = Math.Min(1f, (float)Pictures.Edge / Math.Max(full.Width, full.Height));
        using IDalamudTextureWrap? small = scale < 1
            ? await textures.CreateFromExistingTextureAsync(full, new TextureModificationArgs { NewWidth = Math.Max(1, (int)(full.Width * scale)), NewHeight = Math.Max(1, (int)(full.Height * scale)) },
                true, "Plappy", token).ConfigureAwait(false)
            : null;
        await readback.SaveToFileAsync(small ?? full, Png, pictures.PathOf(name), null, true, token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        return name;
    }

    private void Skip(string why)
    {
        Skipped.Add((library.Find(queue[at])?.Name ?? queue[at], why));
        Next();
    }

    private void Next()
    {
        cancel?.Cancel();
        cancel?.Dispose();
        (cancel, shot, playing, looked, since) = (null, null, false, false, Environment.TickCount64);
        director.Stop();
        at++;
    }

    private void End(string why)
    {
        if (!Running)
            return;
        cancel?.Cancel();
        cancel?.Dispose();
        (cancel, shot, playing) = (null, null, false);
        Running = false;
        director.Stop();
        HideUi(false);
        Message = $"{why}{Made} of {Total} pictures taken.";
    }

    /// <summary>Hides the game's UI for the pictures, unless the user has already; only what this hid comes back.</summary>
    private unsafe void HideUi(bool hide)
    {
        var module = RaptureAtkModule.Instance();
        if (module == null || hide == uiHidden || hide && !module->IsUiVisible)
            return;
        module->IsUiVisible = !hide;
        uiHidden = hide;
    }

    public void Dispose() => End(string.Empty);
}
