using System.Numerics;
using Dalamud.Game.Command;
using Dalamud.Interface;
using Dalamud.Interface.ImGuiNotification;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using LinkUi;
using Plappy.Game;
using Plappy.Library;
using Plappy.Windows;

namespace Plappy;

public sealed class Plugin : IDalamudPlugin
{
    private const string Command = "/plappy";
    private static readonly Vector4 Accent = new(.93f, .45f, .62f, 1);

    private readonly IDalamudPluginInterface pi;
    private readonly ICommandManager commands;
    private readonly IFramework framework;
    private readonly INotificationManager notifications;
    private readonly IPluginLog log;
    private readonly LinkUiHost host;
    private readonly WindowSystem windows = new("Plappy");
    private readonly PenumbraLink penumbra;
    private readonly ModLibrary mods;
    private readonly SlappyLink slappy;
    private readonly ActorPlayer player;
    private readonly PartnerSpawner spawner;
    private readonly Director director;
    private readonly WireMaker wires;
    private readonly Pictures pictures;
    private readonly PictureJob job;
    private readonly LibraryWindow library;
    private readonly SettingsWindow settings;
    private readonly PositionWindow position;

    public Plugin(IDalamudPluginInterface pi, ICommandManager commands, IFramework framework, IClientState client, IObjectTable objects, IDataManager data, IGameInteropProvider interop,
        ITargetManager targets, IGamepadState gamepad, ITextureProvider textures, ITextureReadbackProvider readback, IGameGui gui,
        ICondition conditions, INotificationManager notifications, IPluginLog log)
    {
        (this.pi, this.commands, this.framework, this.notifications, this.log) = (pi, commands, framework, notifications, log);
        var config = pi.GetPluginConfig() as Configuration ?? new Configuration();
        var folder = pi.ConfigDirectory.FullName;
        void Save() => pi.SavePluginConfig(config);

        var store = new LibraryStore(Path.Combine(folder, "library.json"));
        store.Load();
        var book = new EmoteBook(data, log);
        penumbra = new PenumbraLink(pi, log);
        mods = new ModLibrary(config, penumbra, framework, log);
        slappy = new SlappyLink(pi, log);
        var heels = new HeelsLink(pi, commands);
        var glamourer = new GlamourerLink(pi, log);
        player = new ActorPlayer(objects, log);
        spawner = new PartnerSpawner(client, interop, log);
        var looks = new PartnerLook(config, penumbra, mods, glamourer, new SizesLink(pi, log));
        director = new Director(config, store, book, penumbra, mods, slappy, heels, looks, player, spawner, new GroundSit(book, penumbra, data, log), new MoveKeys(gamepad), objects, client, conditions, targets, log);
        wires = new WireMaker(Path.Combine(folder, "wireframes"), director, penumbra, mods, data, player, log);
        pictures = new Pictures(Path.Combine(folder, "pictures"), textures);
        job = new PictureJob(config, director, wires, player, pictures, store, gui, textures, readback, client, log);

        host = new LinkUiHost(pi, log, new LinkUiOptions(Accent, FontAwesomeIcon.UserFriends));
        settings = new SettingsWindow(config, Save, mods.Changed, glamourer, slappy, heels);
        position = new PositionWindow(director);
        var changelog = new ChangelogWindow();
        library = new LibraryWindow(config, Save, settings, position, changelog, store, mods, director, slappy, penumbra, wires, pictures, job, () => client.IsGPosing, log);
        windows.AddWindow(library);
        windows.AddWindow(settings);
        windows.AddWindow(position);
        windows.AddWindow(changelog);
        host.Draw += windows.Draw;
        // GPose is where the pictures are taken; the job hides the game's UI, which would take Plappy's windows with it.
        pi.UiBuilder.DisableGposeUiHide = true;
        pi.UiBuilder.DisableUserUiHide = true;
        pi.UiBuilder.OpenMainUi += library.Toggle;
        pi.UiBuilder.OpenConfigUi += settings.Toggle;

        penumbra.LibraryChanged += mods.Changed;
        mods.Scanned += found =>
        {
            store.SetFound(found);
            wires.Forget();
        };
        penumbra.FolderRenamed += (from, to) => framework.RunOnFrameworkThread(() =>
        {
            store.MoveMod(from, to);
            store.Save();
        });
        slappy.Received += director.Receive;
        director.Notice += Tell;
        framework.Update += Tick;
        commands.AddHandler(Command, new CommandInfo((_, arguments) =>
        {
            switch (arguments.Trim().ToLowerInvariant())
            {
                case "stop": director.Stop(); break;
                case "settings": settings.Toggle(); break;
                case "move": position.Toggle(); break;
                default: library.Toggle(); break;
            }
        }) { HelpMessage = "Open the partner animation library. \"/plappy stop\" ends what plays, \"/plappy move\" moves your character." });
        mods.Changed();
    }

    /// <summary>For someone who only said yes at Slappy's prompt, and has no window of Plappy's open to read it in.</summary>
    private void Tell(string text, bool problem)
    {
        if (!library.IsOpen)
            notifications.AddNotification(new Notification { Title = "Plappy", Content = text, Type = problem ? NotificationType.Warning : NotificationType.Info });
    }

    private void Tick(IFramework _)
    {
        try
        {
            mods.Tick();
            director.Tick();
            wires.Tick();
            job.Tick();
        }
        catch (Exception e)
        {
            log.Error(e, "Plappy's tick failed.");
        }
    }

    public void Dispose()
    {
        commands.RemoveHandler(Command);
        framework.Update -= Tick;
        slappy.Received -= director.Receive;
        director.Notice -= Tell;
        penumbra.LibraryChanged -= mods.Changed;
        pi.UiBuilder.OpenMainUi -= library.Toggle;
        pi.UiBuilder.OpenConfigUi -= settings.Toggle;
        host.Draw -= windows.Draw;
        windows.RemoveAllWindows();
        job.Dispose();
        director.Stop();
        player.ReleaseAll();
        spawner.Dispose();
        slappy.Dispose();
        mods.Dispose();
        wires.Dispose();
        pictures.Dispose();
        penumbra.Dispose();
        host.Dispose();
    }
}
