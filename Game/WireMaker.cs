using System.Collections.Concurrent;
using Dalamud.Plugin.Services;
using Plappy4ALL.Library;
using Plappy4ALL.Sync;

namespace Plappy4ALL.Game;

/// <summary>
/// The figures of one animation, with how they are framed, the DPS their clips look like and the degrees each role was turned by for it (none when
/// a figure is missing); or why there are none.
/// </summary>
internal sealed record Wire(IReadOnlyList<WireActor> Actors, (System.Numerics.Vector2 Centre, float Side) Fit, DpsGuess.Seen Dps, IReadOnlyList<float> Turns, string Problem)
{
    // The clips are kept at 12 frames a second: more pictures than this of one look the same.
    private const float Rate = 30;

    private (float Time, System.Numerics.Vector2[][] Points)? last;

    /// <summary>The moment shown while it doesn't move.</summary>
    public float Still { get; } = Actors.Select(actor => actor.Clip.Duration).DefaultIfEmpty(0).Max() * .35f;

    /// <summary>Every actor's joints at <paramref name="time"/> in a square of 1 by 1. Kept until the picture changes. Drawing thread only.</summary>
    public System.Numerics.Vector2[][] Points(float time)
    {
        time = MathF.Floor(time * Rate) / Rate;
        if (last is not { } known || known.Time != time)
            last = known = (time, [.. Actors.Select(actor => WireView.Points(actor, time, WireMaker.Yaw, Fit))]);
        return known.Points;
    }
}

/// <summary>
/// Turns animation files into stick figures: reads them on a task, samples one per tick with the game's Havok on the framework thread, and
/// keeps the result by the file's content, so each file is sampled once ever. Only for tiles on screen. Framework thread only.
/// </summary>
internal sealed class WireMaker(string folder, Director director, PenumbraLink penumbra, ModLibrary mods, IDataManager data, ActorPlayer player, IPluginLog log) : IDisposable
{
    /// <summary>The figures are seen from this side: a little to the right of the front.</summary>
    public const float Yaw = -.7f;
    private const int Reading = 3;
    // Times what a clip took, and at most this many milliseconds.
    private const int PauseFor = 10, MaxPause = 250;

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
    private readonly Dictionary<string, (PairAnimation Of, Task<Wire> Wire)> making = [];
    private readonly ConcurrentQueue<(Clip Clip, byte[] Pap, ushort Race)> waiting = new();
    private readonly Dictionary<ushort, Task<Rig?>> skeletons = [];
    private long nextCheck, nextSample;

    /// <summary>A race's skeleton. <paramref name="Shaft"/> says whether it has the bones a DPS is seen by, <paramref name="Own"/> is yours when it is another mod's.</summary>
    private sealed record Rig(byte[] Data, bool Shaft, byte[]? Own);

    /// <summary>The animation's figures; null while they are being made.</summary>
    public Wire? Get(PairAnimation animation)
    {
        if (made.TryGetValue(animation.Id, out var known) && ReferenceEquals(known.Of, animation))
            return known.Wire;
        if (making.TryGetValue(animation.Id, out var started) && ReferenceEquals(started.Of, animation))
        {
            if (!started.Wire.IsCompleted)
                return null;
            making.Remove(animation.Id);
            if (started.Wire.Exception is { } failed)
                log.Warning(failed.InnerException ?? failed, $"The preview of {animation.Name} couldn't be made.");
            var ready = started.Wire.IsCompletedSuccessfully ? started.Wire.Result : new Wire([], (default, 1), DpsGuess.Seen.Nothing, [], "The animation couldn't be read.");
            made[animation.Id] = (animation, ready);
            return ready;
        }
        if (!looked.TryGetValue(animation.Id, out var found) || !ReferenceEquals(found.Of, animation))
        {
            // Reads the mod and asks Penumbra: one a frame, however many tiles just came into view.
            if (lookedNow)
                return null;
            lookedNow = true;
            looked[animation.Id] = found = (animation, Look(animation));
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
        // Comparing the bodies over the whole clip is only sums, but many of them: not in a frame.
        var copy = animation.Clone();
        making[animation.Id] = (animation, Task.Run(() => Compose(copy, actors, found.Roles, problem)));
        return null;
    }

    private static Wire Compose(PairAnimation animation, List<WireActor> actors, List<(RoleFiles? Files, string Problem)> roles, string problem)
    {
        IReadOnlyList<float> turns = [];
        var dps = DpsGuess.Seen.Nothing;
        // With a figure missing, the others aren't the roles in order.
        if (actors.Count == animation.Roles.Count)
        {
            turns = FacingGuess.Find(actors, animation.FacingHeld);
            actors = [.. actors.Zip(FacingGuess.Put(animation, turns).Roles, (actor, role) => actor with { Place = Placement.Of(role) })];
            dps = DpsGuess.See(actors, DpsGuess.Words(animation, roles.Select(role => role.Files!)), SideNames.Of(animation));
        }
        return new Wire(actors, WireView.Fit(actors, Yaw), dps, turns, actors.Count > 0 ? string.Empty : problem);
    }

    /// <summary>The animation as it is played, with the roles turned round that face the wrong way; null while its figures are being made.</summary>
    public PairAnimation? Placed(PairAnimation animation) => Get(animation) is { } wire ? FacingGuess.Put(animation, wire.Turns) : null;

    /// <summary>
    /// Looks once a second whether the animation still has the files it was made from: an option switched in Penumbra changes them, and with them
    /// the DPS it starts with. For the one that is picked.
    /// </summary>
    public void Recheck(PairAnimation animation)
    {
        var now = Environment.TickCount64;
        if (now < nextCheck || !looked.TryGetValue(animation.Id, out var found))
            return;
        nextCheck = now + 1000;
        if (!Look(animation).Select(Main).SequenceEqual(found.Roles.Select(Main)))
            Forget(animation.Id);

        static (string?, string?) Main((RoleFiles? Files, string) role) => (role.Files?.Main, role.Files?.Picked);
    }

    /// <summary>Every role's files. Your own body picks the options, as it would when you play it.</summary>
    private List<(RoleFiles? Files, string Problem)> Look(PairAnimation animation)
    {
        var race = YourBody() ?? Race.Of("c0101")!;
        return [.. animation.Roles.Select(role => director.FilesFor(role, race, null))];
    }

    private unsafe Race? YourBody() => ActorPlayer.Body(player.At(0));

    /// <summary>The mods or a role changed: everything is looked up again (from the kept clips).</summary>
    public void Forget()
    {
        made.Clear();
        making.Clear();
        looked.Clear();
        clips.Clear();
        // Nobody shows those any more, and sampling them would hold up the new ones.
        waiting.Clear();
        skeletons.Clear();
    }

    public void Forget(string id)
    {
        made.Remove(id);
        making.Remove(id);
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
                // One sampled without a shaft is sampled again once there is a skeleton with it.
                if (clip.Made is { Rigged: true })
                    clip.Done = true;
                else
                {
                    var pap = File.ReadAllBytes(file);
                    waiting.Enqueue((clip, pap, Havok.PapRace(pap)));
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                clip.Problem = e.Message;
                clip.Done = true;
            }
            catch (Exception e)
            {
                log.Warning(e, "An animation file couldn't be read.");
                clip.Problem = "The animation couldn't be read.";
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
                making.Clear();
                looked.Clear();
            }
            body = now;
        }
        // The game's Havok only works here, so its share of the time is kept small: after each clip, a pause many times as long.
        if (Environment.TickCount64 < nextSample || !waiting.TryPeek(out var next))
            return;
        var skeleton = Skeleton(next.Race);
        if (!skeleton.IsCompleted || !waiting.TryDequeue(out next))
            return;
        var (clip, pap, _) = next;
        var began = System.Diagnostics.Stopwatch.GetTimestamp();
        try
        {
            var rig = skeleton.GetAwaiter().GetResult() ?? throw new InvalidDataException("The animation is for a body the game doesn't have.");
            if (clip.Made != null && !rig.Shaft)
            {
                clip.Done = true;
                return;
            }
            try { clip.Made = Havok.Sample(pap, rig.Data); }
            catch (InvalidDataException) when (rig.Own != null) { clip.Made = Havok.Sample(pap, rig.Own); }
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
        catch (Exception e)
        {
            log.Warning(e, "An animation couldn't be sampled.");
            clip.Problem = "The animation couldn't be read.";
        }
        clip.Done = true;
        nextSample = Environment.TickCount64 + (long)Math.Min(MaxPause, System.Diagnostics.Stopwatch.GetElapsedTime(began).TotalMilliseconds * PauseFor);
    }

    /// <summary>
    /// The skeleton of a race as your mods have it, since animations may move bones only a skeleton mod adds. When yours has no shaft, as when you
    /// only use the mod for your own body, another mod's that has one: the clips can't say what goes where without it.
    /// </summary>
    private Task<Rig?> Skeleton(ushort race)
    {
        if (skeletons.TryGetValue(race, out var known))
            return known;
        // Penumbra and the game's files are asked here; the mods' files, which may be many, are read on a task.
        var path = AnimPaths.Skeleton($"c{race:D4}");
        string file;
        byte[]? own;
        try { (file, own) = (penumbra.ResolvePlayer(path), data.GetFile(path)?.Data); }
        // Kept like any other answer, or every tick would ask again.
        catch (Exception e) { return skeletons[race] = Task.FromException<Rig?>(e); }
        string[] others = [.. mods.Skeletons(path)];
        return skeletons[race] = Task.Run(() =>
        {
            var yours = (Path.IsPathRooted(file) ? Read(file) : null) ?? own;
            if (yours == null || HasShaft(yours))
                return yours == null ? null : new Rig(yours, true, null);
            return others.Select(Read).FirstOrDefault(other => other != null && HasShaft(other)) is { } theirs ? new Rig(theirs, true, yours) : new Rig(yours, false, null);
        });

        static bool HasShaft(byte[] sklb) => sklb.AsSpan().IndexOf("iv_ochinko_a"u8) >= 0;

        byte[]? Read(string from)
        {
            try { return File.ReadAllBytes(from); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                log.Warning(e, $"Could not read {from}.");
                return null;
            }
        }
    }

    public void Dispose() => waiting.Clear();
}
