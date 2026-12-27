namespace Plappy4ALL.Sync;

/// <summary>
/// How fast an animation goes by Slappy's DPS speed and climax. Slappy tells how many seconds ahead of its usual time it is; only what changes
/// after the start counts. A Slappy that doesn't tell leaves everything at its usual speed. No game access: the offline tests compile this file.
/// </summary>
internal sealed class Pace
{
    private double? told;
    private double ahead;

    /// <summary>The speed now: 1 as authored, 0 held still (<see cref="Elapsed"/> then says where, every frame).</summary>
    public float Rate { get; private set; } = 1;

    public void Begin() => (told, ahead, Rate) = (null, 0, 1);

    /// <summary>What Slappy says now; null when it says nothing.</summary>
    public void Tell((double Ahead, float Rate)? now)
    {
        if (now is not { } heard || !double.IsFinite(heard.Ahead) || !float.IsFinite(heard.Rate))
        {
            (told, Rate) = (null, 1);
            return;
        }
        if (told is { } before)
            ahead += heard.Ahead - before;
        (told, Rate) = (heard.Ahead, Math.Clamp(heard.Rate, 0, 5));
    }

    /// <summary>Seconds into the animation, <paramref name="passed"/> seconds after its start.</summary>
    public double Elapsed(double passed) => Math.Max(0, passed + ahead);
}
