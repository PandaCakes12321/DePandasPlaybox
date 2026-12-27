using System.Numerics;
using Dalamud.Game.Command;
using Dalamud.Interface;
using Dalamud.Interface.ImGuiNotification;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using LinkUi;
using Plappy4ALL.Game;
using Plappy4ALL.Library;
using Plappy4ALL.Windows;

namespace Plappy4ALL;

public sealed class Plugin : IDalamudPlugin
{
    private const string Command = "/plap";
    private const string LegacyCommand = "/plappy4all";
    // The original's: every Slappy opens it with this, and sends "/plappy stop" from its Stop button.
    private const string OriginalCommand = "/plappy";
    private static readonly Vector4 Accent = new(.93f, .45f, .62f, 1);

    private readonly IDalamudPluginInterface pi;
    private readonly ICommandManager commands;
    private readonly IFramework framework;
    private readonly INotificationManager notifications;
    private readonly IPluginLog log;
    private readonly DiagnosticFile diagnostics;
    private readonly LinkUiHost host;
    private readonly WindowSystem windows = new("Plappy4ALL");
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
    private readonly bool answersOriginal;
    private bool toldTwice;
    private long nextStatus;
    private long nextTickError;
    private (bool Penumbra, bool Folder, bool Slappy, bool Connected, string? Problem)? lastStatus;

    public Plugin(IDalamudPluginInterface pi, ICommandManager commands, IFramework framework, IClientState client, IObjectTable objects, IDataManager data, IGameInteropProvider interop,
        ITargetManager targets, IGamepadState gamepad, ITextureProvider textures, ITextureReadbackProvider readback, IGameGui gui,
        ICondition conditions, INotificationManager notifications, IPluginLog log)
    {
        (this.pi, this.commands, this.framework, this.notifications, this.log) = (pi, commands, framework, notifications, log);
        if (OldOneRuns)
        {
            TellTwice();
            throw new InvalidOperationException("The separate testing Plappy4ALL is still running. Turn it off, then turn this one on.");
        }
        var moved = OldHome.Move(pi.ConfigDirectory.Parent!.FullName);
        diagnostics = new DiagnosticFile(pi.ConfigDirectory.FullName, log);
        diagnostics.Write("Plugin startup.");
        try
        {
            if (moved)
                Info("[Plappy4ALL] Settings and library brought over from the separate testing build.");
            Info("[Plappy4ALL] Startup: loading configuration.");
            var config = pi.GetPluginConfig() as Configuration ?? new Configuration();
            var folder = pi.ConfigDirectory.FullName;
            void Save() => pi.SavePluginConfig(config);

            Info("[Plappy4ALL] Startup: loading library.");
            var store = new LibraryStore(Path.Combine(folder, "library.json"));
            store.Load();
            var book = new EmoteBook(data, log);
            Info("[Plappy4ALL] Startup: connecting to Penumbra and other plugins.");
            penumbra = new PenumbraLink(pi, log);
            mods = new ModLibrary(config, penumbra, framework, log, diagnostics);
            slappy = new SlappyLink(pi, log);
            var heels = new HeelsLink(pi, commands);
            var glamourer = new GlamourerLink(pi, log);
            Info($"[Plappy4ALL] Penumbra ready: {penumbra.Ready}.");
            player = new ActorPlayer(objects, log, diagnostics);
            spawner = new PartnerSpawner(client, interop, log, diagnostics);
            var looks = new PartnerLook(config, penumbra, mods, glamourer, new SizesLink(pi, log));
            director = new Director(config, store, book, penumbra, mods, slappy, heels, looks, player, spawner, new GroundSit(book, penumbra, data, log), new MoveKeys(gamepad), objects, client, conditions, targets, log, diagnostics);
            wires = new WireMaker(Path.Combine(folder, "wireframes"), director, penumbra, mods, data, player, log);
            pictures = new Pictures(Path.Combine(folder, "pictures"), textures);
            job = new PictureJob(config, director, wires, player, pictures, store, gui, textures, readback, client, log);

            Info("[Plappy4ALL] Startup: creating windows and registering commands.");
            host = new LinkUiHost(pi, log, new LinkUiOptions(Accent, FontAwesomeIcon.UserFriends));
            settings = new SettingsWindow(config, Save, mods.Changed, mods, glamourer, slappy, heels);
            position = new PositionWindow(director);
            var changelog = new ChangelogWindow();
            library = new LibraryWindow(config, Save, settings, position, changelog, store, mods, director, slappy, penumbra, wires, pictures, job, () => client.IsGPosing, log);
            windows.AddWindow(library);
            windows.AddWindow(settings);
            windows.AddWindow(position);
            windows.AddWindow(changelog);
            host.Draw += windows.Draw;
            // GPose is where the pictures are taken; the job hides the game's UI, which would take Plappy4ALL's windows with it.
            pi.UiBuilder.DisableGposeUiHide = true;
            pi.UiBuilder.DisableUserUiHide = true;
            pi.UiBuilder.OpenMainUi += library.Toggle;
            pi.UiBuilder.OpenConfigUi += settings.Toggle;

            penumbra.LibraryChanged += mods.Changed;
            mods.InUse = store.ModsInUse;
            mods.Scanned += found =>
            {
                Info($"[Plappy4ALL] Scan completed: {(found == null ? "nothing changed" : $"{found.Count} animations")}, {mods.Skipped.Count} mods skipped as no animation packs.");
                var migrated = config.ScanCatalogVersion < 1;
                if (migrated)
                {
                    config.KnownScanMods = [];
                    config.ScanCatalogVersion = 1;
                }
                var installed = mods.Installed.ToHashSet(StringComparer.OrdinalIgnoreCase);
                var animated = mods.Available.ToHashSet(StringComparer.OrdinalIgnoreCase);
                var removed = config.KnownScanMods.RemoveAll(name => installed.Contains(name) && !animated.Contains(name));
                var known = config.KnownScanMods.ToHashSet(StringComparer.OrdinalIgnoreCase);
                var added = mods.Available.Where(known.Add).ToList();
                if (added.Count > 0 || removed > 0 || migrated)
                {
                    config.KnownScanMods.AddRange(added);
                    Save();
                }
                if (found == null)
                    return;
                store.SetFound(found);
                wires.Forget();
            };
            penumbra.FolderRenamed += (from, to) => framework.RunOnFrameworkThread(() =>
            {
                config.RenameScanMod(from, to);
                Save();
                store.MoveMod(from, to);
                store.Save();
            });
            slappy.Received += director.Receive;
            director.Notice += Tell;
            framework.Update += Tick;
            var commandInfo = new CommandInfo((_, arguments) =>
            {
                switch (arguments.Trim().ToLowerInvariant())
                {
                    case "debug": WriteDiagnostics(); break;
                    case "stop": director.Stop(); break;
                    case "settings": settings.Toggle(); break;
                    case "move": position.Toggle(); break;
                    default: library.Toggle(); break;
                }
            }) { HelpMessage = "Open the partner animation library. /plap stop ends playback, /plap move opens positioning, and /plap debug writes diagnostics." };
            commands.AddHandler(Command, commandInfo);
            commands.AddHandler(LegacyCommand, new CommandInfo(commandInfo.Handler) { ShowInHelp = false });
            answersOriginal = !commands.Commands.ContainsKey(OriginalCommand)
                && commands.AddHandler(OriginalCommand, new CommandInfo(commandInfo.Handler) { ShowInHelp = false });
            mods.Changed();
            Info("[Plappy4ALL] Startup complete. Diagnostics are enabled automatically.");
        }
        catch (Exception e)
        {
            diagnostics.Write("Startup failed.", e);
            diagnostics.Dispose();
            log.Error(e, "[Plappy4ALL] Startup failed.");
            throw;
        }
    }

    /// <summary>Whether a testing build with the other internal name runs too: both would answer the same invitations and commands. The original Plappy shares that name, not the shown one.</summary>
    private bool OldOneRuns => pi.InstalledPlugins.Any(plugin => plugin is { InternalName: OldHome.OldName, Name: "Plappy4ALL", IsLoaded: true });

    private void TellTwice()
    {
        toldTwice = true;
        notifications.AddNotification(new Notification { Title = "Plappy4ALL", Content = "Two Plappy4ALLs are turned on. Turn the separate testing one off in the plugin installer, then turn this one off and on again. Your library comes along.", Type = NotificationType.Warning, InitialDuration = TimeSpan.FromSeconds(30) });
    }

    /// <summary>For someone who only said yes at Slappy's prompt, and has no window of Plappy4ALL's open to read it in.</summary>
    private void Tell(string text, bool problem)
    {
        if (!library.IsOpen)
            notifications.AddNotification(new Notification { Title = "Plappy4ALL", Content = text, Type = problem ? NotificationType.Warning : NotificationType.Info });
    }

    private void Info(string message)
    {
        diagnostics.Write(message);
        log.Information(message);
    }

    private void WriteDiagnostics()
    {
        Info($"[Plappy4ALL] Slappy heartbeat snapshot: {slappy.HeartbeatSnapshot()}");
        Info($"[Plappy4ALL] Status: Penumbra ready={penumbra.Ready}, mod folder available={mods.Root != null}, scanning={mods.Scanning}, scan problem={mods.Problem ?? "none"}, Slappy ready={slappy.Ready}, Slappy connected={slappy.Self != null}, GPose spawning={spawner.Problem ?? "ready"}.");
        notifications.AddNotification(new Notification { Title = "Plappy4ALL", Content = "Diagnostics written to /xllog.", Type = NotificationType.Info });
    }

    private void Tick(IFramework _)
    {
        try
        {
            mods.Tick();
            director.Tick();
            wires.Tick();
            job.Tick();
            var now = Environment.TickCount64;
            if (now >= nextStatus)
            {
                nextStatus = now + 1000;
                if (!toldTwice && OldOneRuns)
                    TellTwice();
                var status = (penumbra.Ready, mods.Root != null, slappy.Ready, slappy.Self != null, mods.Problem);
                if (lastStatus != status)
                {
                    lastStatus = status;
                    Info($"[Plappy4ALL] Dependency status: Penumbra={status.Item1}, mod folder={status.Item2}, Slappy={status.Item3}, connected={status.Item4}, scan problem={status.Item5 ?? "none"}.");
                }
            }
        }
        catch (Exception e)
        {
            var now = Environment.TickCount64;
            if (now >= nextTickError)
            {
                nextTickError = now + 30000;
                diagnostics.Write("Framework update failed.", e);
                log.Error(e, "Plappy4ALL's tick failed.");
            }
        }
    }

    public void Dispose()
    {
        diagnostics.Write("Plugin unloading.");
        log.Information("[Plappy4ALL] Unloading.");
        commands.RemoveHandler(Command);
        commands.RemoveHandler(LegacyCommand);
        if (answersOriginal)
            commands.RemoveHandler(OriginalCommand);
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
        diagnostics.Dispose();
    }
}
