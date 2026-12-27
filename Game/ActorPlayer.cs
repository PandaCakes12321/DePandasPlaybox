using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using FFXIVClientStructs.Havok.Animation.Playback.Control.Default;
using Plappy4ALL.Library;
using Plappy4ALL.Sync;

namespace Plappy4ALL.Game;

/// <summary>
/// Timelines started, held and kept in time on actors, on this screen only. What an actor had before (its mode and base timeline) goes back
/// when it is let go. A clip that moves bones the actor hasn't crashes the game later, so <see cref="Problem"/> comes before every play and a
/// redraw takes the hold off until the new body is checked. Every call looks the actor up again. Framework thread only.
/// </summary>
internal sealed unsafe class ActorPlayer(IObjectTable objects, IPluginLog log, DiagnosticFile diagnostics)
{
    private const ushort Idle = 3;
    private const float DurationTolerance = 1e-3f;
    private const int MaxControls = 64;

    private sealed record Held(nint Address, CharacterModes Mode, byte ModeParam, ushort Base, ushort Before, (int, int) Size);

    private readonly Dictionary<int, Held> held = [];
    // Clips that go at another speed than their own: on whom, which clip, its own speed, and the one it was given.
    private readonly Dictionary<nint, (int Index, nint Binding, float Own, float Given)> paced = [];
    private readonly Dictionary<(string Path, long Size, long Written), List<ClipFacts>> facts = [];

    public Character* At(int index)
    {
        var address = objects.GetObjectAddress(index);
        return address == 0 || !((Character*)address)->GameObject.IsCharacter() ? null : (Character*)address;
    }

    /// <summary>The body skeleton's bones and float slots; null while the actor isn't drawn (a redraw takes it away for a few frames).</summary>
    public static (int Bones, int Floats)? Skeleton(Character* character)
    {
        var drawn = character == null || character->GameObject.DrawObject == null ? null : character->GetCharacterBase();
        if (drawn == null || drawn->Skeleton == null || drawn->Skeleton->PartialSkeletonCount < 1 || drawn->Skeleton->PartialSkeletons == null)
            return null;
        var animated = drawn->Skeleton->PartialSkeletons[0].GetHavokAnimatedSkeleton(0);
        if (animated == null || animated->Skeleton == null || animated->AnimationControls.Length == 0)
            return null;
        var bones = animated->Skeleton->Bones.Length;
        var floats = animated->Skeleton->FloatSlots.Length;
        return bones is > 0 and <= 4096 && floats is >= 0 and <= 4096 ? (bones, floats) : null;
    }

    /// <summary>The human body an actor is drawn with; null for anyone while they aren't drawn.</summary>
    public static Race? Body(Character* character)
    {
        var drawn = character == null || character->GameObject.DrawObject == null ? null : character->GetCharacterBase();
        if (drawn == null || drawn->GetModelType() != CharacterBase.ModelType.Human)
            return null;
        var human = (Human*)drawn;
        // The look it is drawn with, and the one it has: another may be about to be drawn. Byte 0 is the race, 2 the body type.
        var worn = human->Customize.Data;
        var own = character->DrawData.CustomizeData.Data;
        return Race.Of(human->RaceSexId);
    }

    public string DescribeBody(int index)
    {
        var character = At(index);
        if (character == null)
            return $"index={index}, character=missing";
        if (character->GameObject.DrawObject == null || character->GetCharacterBase() == null)
            return $"index={index}, character=present, draw object=missing";
        var drawn = character->GetCharacterBase();
        var model = drawn->GetModelType();
        if (model != CharacterBase.ModelType.Human)
            return $"index={index}, model type={model}";
        var human = (Human*)drawn;
        return $"index={index}, model type={model}, raceSexId={human->RaceSexId}, recognized={Race.Of(human->RaceSexId) != null}";
    }

    /// <summary>Why the actor can't play the clips of <paramref name="file"/> now, or null when they are safe on it.</summary>
    public string? Problem(int index, string file)
    {
        var character = At(index);
        if (Skeleton(character) is not { } size)
            return "They aren't drawn yet.";
        if (character->Mode is CharacterModes.Mounted or CharacterModes.RidingPillion)
            return "Get off the mount first.";
        try
        {
            var clips = Facts(file);
            if (clips.Count == 0)
                return "The animation file is empty.";
            foreach (var clip in clips)
                if (!BoneFit.Fits(clip.Bones, clip.Floats, size.Bones, size.Floats))
                {
                    var message = $"[Plappy4ALL] Skeleton mismatch at index {index}: clip needs {clip.Bones} bones and {clip.Floats} float slots, drawn skeleton has {size.Bones} and {size.Floats}.";
                    diagnostics.Write(message);
                    log.Warning(message);
                    return $"This animation needs {clip.Bones} bones and {clip.Floats} float slots. The character has {size.Bones} and {size.Floats}.";
                }
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            diagnostics.Write("Animation skeleton check failed.", e);
            log.Warning(e, $"Could not check {file}.");
            return "The animation file couldn't be read.";
        }
    }

    /// <summary>The clips of a PAP on disk, read again when it changes.</summary>
    public List<ClipFacts> Facts(string file)
    {
        var info = new FileInfo(file);
        var key = (file, info.Length, info.LastWriteTimeUtc.Ticks);
        if (facts.TryGetValue(key, out var known))
            return known;
        if (facts.Count > 256)
            facts.Clear();
        return facts[key] = Havok.Facts(File.ReadAllBytes(file));
    }

    /// <summary>Seconds the longest clip of a PAP takes; 0 when it can't be read.</summary>
    public float Length(string file)
    {
        try { return Facts(file).Select(clip => clip.Duration).DefaultIfEmpty(0).Max(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { return 0; }
    }

    /// <summary>The timeline the actor's body plays now.</summary>
    public ushort Playing(int index)
    {
        var character = At(index);
        return character == null ? (ushort)0 : character->Timeline.TimelineSequencer.TimelineIds[0];
    }

    /// <summary>Whether Plappy4ALL holds a timeline on the actor.</summary>
    public bool Holds(int index) => held.ContainsKey(index);

    /// <summary>Plays a timeline on the actor and holds it there; the caller has checked <see cref="Problem"/>.</summary>
    public void Force(int index, ushort timeline)
    {
        var character = At(index);
        if (Skeleton(character) is not { } size)
            return;
        var before = held.GetValueOrDefault(index) is { } known && known.Address == (nint)character
            ? known with { Size = size }
            : new Held((nint)character, character->Mode, character->ModeParam, character->Timeline.BaseOverride, Playing(index), size);
        held[index] = before;
        character->SetMode(CharacterModes.AnimLock, 0);
        character->Timeline.BaseOverride = timeline;
        character->Timeline.TimelineSequencer.PlayTimeline(timeline);
    }

    /// <summary>
    /// Plays an upper body timeline once over whatever the actor does, which stays as it is; the caller has checked <see cref="Problem"/>.
    /// </summary>
    public void PlayOver(int index, ushort timeline)
    {
        var character = At(index);
        if (Skeleton(character) != null)
            character->Timeline.TimelineSequencer.PlayTimeline(timeline);
    }

    /// <summary>
    /// Takes the hold off actors whose body went or changed, before the game plays the held timeline on a new body nobody checked. They are
    /// forced again by whoever holds them.
    /// </summary>
    public void Tick()
    {
        foreach (var (index, hold) in held.ToArray())
        {
            var character = At(index);
            if (character == null || (nint)character != hold.Address)
                held.Remove(index);
            else if (Skeleton(character) != hold.Size)
            {
                held.Remove(index);
                WriteBack(character, hold);
            }
        }
    }

    /// <summary>Lets an actor go: its own mode and base timeline come back, and what it played before goes on.</summary>
    public void Release(int index)
    {
        if (!held.Remove(index, out var hold))
            return;
        var character = At(index);
        if (character == null || (nint)character != hold.Address)
            return;
        WriteBack(character, hold);
        if (Skeleton(character) == hold.Size)
            character->Timeline.TimelineSequencer.PlayTimeline(hold.Base != 0 ? hold.Base : hold.Before != 0 ? hold.Before : Idle);
    }

    public void ReleaseAll()
    {
        foreach (var index in held.Keys.ToArray())
            Release(index);
    }

    /// <summary>
    /// Moves the clips of <paramref name="file"/> on the actor to where they should be <paramref name="elapsed"/> seconds after the start,
    /// when they are off by more than anyone sees, and has them go on at <paramref name="rate"/>. Whether one of them was there. A clip is known by its length.
    /// </summary>
    public bool Keep(int index, string file, double elapsed, float rate, float lead, bool loops)
    {
        var character = At(index);
        if (Skeleton(character) == null)
            return false;
        List<ClipFacts> clips;
        try { clips = Facts(file); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { return false; }
        var found = false;
        for (var buffer = 0; buffer < 2; buffer++)
        {
            var animated = character->GetCharacterBase()->Skeleton->PartialSkeletons[0].GetHavokAnimatedSkeleton(buffer);
            if (animated == null || animated->AnimationControls.Length is < 1 or > MaxControls || animated->AnimationControls.Data == null)
                continue;
            for (var i = 0; i < animated->AnimationControls.Length; i++)
            {
                var control = (hkaDefaultAnimationControl*)animated->AnimationControls[i].Value;
                if (control == null || control->Binding.ptr == null || control->Binding.ptr->Animation.ptr == null)
                    continue;
                var duration = control->Binding.ptr->Animation.ptr->Duration;
                if (!clips.Any(clip => Math.Abs(clip.Duration - duration) < DurationTolerance))
                    continue;
                found = true;
                var target = Phase.Target(elapsed, lead, duration, loops);
                // Held still, it is moved by hand: every bit of it shows.
                if (rate == 0 || Phase.Off(control->LocalTime, target, duration, loops))
                    control->LocalTime = target;
                Speed(index, control, rate);
            }
        }
        return found;
    }

    private void Speed(int index, hkaDefaultAnimationControl* control, float rate)
    {
        var (at, binding) = ((nint)control, (nint)control->Binding.ptr);
        // Another clip may have come to the same place in memory, or the game set its speed since: that one is its own.
        var known = paced.TryGetValue(at, out var before) && before.Binding == binding && before.Given == control->PlaybackSpeed;
        if (Math.Abs(rate - 1) < .005f)
        {
            if (known)
                control->PlaybackSpeed = before.Own;
            paced.Remove(at);
            return;
        }
        var own = known ? before.Own : control->PlaybackSpeed;
        control->PlaybackSpeed = own * rate;
        paced[at] = (index, binding, own, control->PlaybackSpeed);
    }

    /// <summary>Every clip at its own speed again. Only clips still on their actor are touched.</summary>
    public void UsualSpeed()
    {
        foreach (var index in paced.Values.Select(clip => clip.Index).Distinct().ToArray())
        {
            var character = At(index);
            if (Skeleton(character) == null)
                continue;
            for (var buffer = 0; buffer < 2; buffer++)
            {
                var animated = character->GetCharacterBase()->Skeleton->PartialSkeletons[0].GetHavokAnimatedSkeleton(buffer);
                if (animated == null || animated->AnimationControls.Length is < 1 or > MaxControls || animated->AnimationControls.Data == null)
                    continue;
                for (var i = 0; i < animated->AnimationControls.Length; i++)
                {
                    var control = (hkaDefaultAnimationControl*)animated->AnimationControls[i].Value;
                    if (control != null && paced.TryGetValue((nint)control, out var clip) && clip.Binding == (nint)control->Binding.ptr && clip.Given == control->PlaybackSpeed)
                        control->PlaybackSpeed = clip.Own;
                }
            }
        }
        paced.Clear();
    }

    // Through the game's own call: on you, the lock also sets a condition that blocks emotes and more until it is told of the change.
    private static void WriteBack(Character* character, Held hold)
    {
        character->Timeline.BaseOverride = hold.Base;
        character->SetMode(hold.Mode, hold.ModeParam);
    }
}
