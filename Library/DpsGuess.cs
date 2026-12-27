using System.Numerics;
using System.Text.RegularExpressions;
using Plappy4ALL.Sync;

namespace Plappy4ALL.Library;

/// <summary>
/// Picks the DPS that goes with an animation from how the bodies are to each other over the clip. A clip that poses the shaft says it all: whatever
/// the shaft goes through is the spot. Without one, two pelvises have to be close, face each other the right way and move; a mouth has to be on a
/// crotch. The name only settles what that leaves open. In doubt there is none: a wrong one asks a partner for something nobody meant.
/// The numbers come from the author's own library: 304 animations, in 145 of which a posed shaft shows the spot. No game access: the offline tests
/// compile this file.
/// </summary>
internal static partial class DpsGuess
{
    private const int Samples = 24;
    private const int Pussy = 0, Butthole = 1, Mouth = 2, LeftHand = 3, RightHand = 4, Breasts = 5;

    // Metres. A hand or a chest near a shaft is often only near it, so either comes after anything else the shaft could be in.
    private const float Through = .06f, SecondThrough = .09f, InHand = .05f, OnCrotch = .07f, Named = .1f, NamedBreasts = .14f, Aside = .06f, Unposed = .1f;
    private const float FrontFirst = .01f, NearDom = .15f;

    /// <param name="Second">Too far to say anything alone: it only counts beside another shaft in the same person.</param>
    internal readonly record struct Match(int Giver, int Receiver, int Spot, float Cost, bool Second = false);

    [GeneratedRegex(@"\b(anal|anus|butthole|buttsex|sodomy)\b", RegexOptions.IgnoreCase)]
    private static partial Regex AnalWord();

    [GeneratedRegex(@"\b(hand ?jobs?|hj|wank\w*|jerk\w*|strok(e|es|ing)|milking)\b", RegexOptions.IgnoreCase)]
    private static partial Regex HandWord();

    [GeneratedRegex(@"\b(finger(ing|ed|s)?|fingerbang\w*|fisting)\b", RegexOptions.IgnoreCase)]
    private static partial Regex FingerWord();

    [GeneratedRegex(@"\b(boob ?jobs?|tit ?jobs?|tit ?fuck\w*|titty ?fuck\w*|paizuri|breast ?sex)\b", RegexOptions.IgnoreCase)]
    private static partial Regex BreastWord();

    [GeneratedRegex(@"\b(thigh ?(job|sex|fuck)\w*|foot ?jobs?|scissor\w*|tribb?\w*|hot ?dog\w*|grind(ing)?|frott\w*)\b", RegexOptions.IgnoreCase)]
    private static partial Regex OutsideWord();

    [GeneratedRegex(@"\b(sex\w*|fuck\w*|nsfw|doggy\w*|cowgirl|cowboy|missionary|bronco|riding|ride|plap\w*|pound\w*|breed\w*|mating|blow ?job|bj|creampie|penetrat\w*|anal|dp|threesome)\b|cuddlesex", RegexOptions.IgnoreCase)]
    private static partial Regex SexWord();

    [GeneratedRegex(@"\b(cuddl\w*|hug\w*|snuggl\w*|kiss\w*|mak(e|ing) ?out|spoon\w*|sfw|pillow|lap ?dog|embrac\w*|massag\w*|nap\w*|sleep\w*|danc(e|ing)|carry|piggyback)\b", RegexOptions.IgnoreCase)]
    private static partial Regex SoftWord();

    /// <summary>The words of an animation that may say what it is: its name, its roles', the options set for them and those its <paramref name="files"/> came from.</summary>
    public static string Words(PairAnimation animation, IEnumerable<RoleFiles> files) =>
        string.Join(' ', animation.Roles.SelectMany(role => role.Options.Values.SelectMany(picks => picks).Prepend(role.Name)).Prepend(animation.Name)
            // Without the group's name: it may list what the other options are.
            .Concat(files.Select(each => each.Picked[(each.Picked.IndexOf(": ", StringComparison.Ordinal) is >= 0 and var at ? at + 2 : 0)..]))).Replace('_', ' ');

    /// <summary>
    /// What an animation's clips show: the spots that fit, how near everyone's holes are to everyone's shaft whether it fits or not, nearest
    /// first, and the roles the name makes a Dom whose shaft the clip poses.
    /// </summary>
    internal sealed record Seen(IReadOnlyList<Match> Matches, IReadOnlyList<Match> Nearest, IReadOnlyList<RoleSide> Sides, IReadOnlySet<int> Leads)
    {
        public static Seen Nothing { get; } = new([], [], [], new HashSet<int>());
    }

    /// <summary>The links between <paramref name="actors"/>, who are the animation's roles in order, every one of them.</summary>
    public static List<DpsLink> Find(IReadOnlyList<WireActor> actors, string words) => Pick(See(actors, words, []), _ => DpsPart.Automatic, _ => true);

    /// <summary>Compares all the bodies over the whole clip: not in a frame.</summary>
    public static Seen See(IReadOnlyList<WireActor> actors, string words, IReadOnlyList<RoleSide> sides)
    {
        // A clip made for a body Plappy4ALL doesn't play on is nobody's here.
        if (actors.Count < 2 || actors.Any(actor => Race.Of(actor.Clip.Race) == null))
            return Seen.Nothing;
        var nearest = new List<Match>();
        var anal = AnalWord().IsMatch(words);
        var matches = new List<Match>();
        for (var giver = 0; giver < actors.Count; giver++)
            for (var receiver = 0; receiver < actors.Count; receiver++)
                if (giver != receiver)
                {
                    var pair = new Pair(actors[giver], actors[receiver]);
                    Between(pair, giver, receiver, words, matches);
                    nearest.Add(new Match(giver, receiver, Pussy, pair.Shaft(Mark.Pussy).Off + (anal ? Aside : 0)));
                    nearest.Add(new Match(giver, receiver, Butthole, pair.Shaft(Mark.Butthole).Off + (anal ? 0 : FrontFirst)));
                    nearest.Add(new Match(giver, receiver, Mouth, pair.Shaft(Mark.Mouth).Off));
                }
        // In 145 of 153 animations whose name says who the Dom is and whose clip shows a DPS, it is the Dom who gives. An FDom receives as a rule.
        var leads = OutsideWord().IsMatch(words) || SoftWord().IsMatch(words) && !SexWord().IsMatch(words) ? []
            : Enumerable.Range(0, actors.Count).Where(role => sides.ElementAtOrDefault(role) == RoleSide.Dom && actors[role].Clip.Posed).ToHashSet();
        return new Seen([.. matches.OrderBy(match => match.Cost)], [.. nearest.OrderBy(match => match.Cost)], sides, leads);
    }

    /// <summary>
    /// The links between those of the roles that are <paramref name="taken"/>. What the user said a role does holds: someone who gives gets the
    /// nearest hole, however far, and someone who receives the nearest shaft. A Dom by name gets a hole that is near when the clip leaves it open.
    /// </summary>
    public static List<DpsLink> Pick(Seen seen, Func<int, DpsPart> part, Func<int, bool> taken)
    {
        var picked = Pick(seen.Matches.Where(Allowed));
        var roles = seen.Nearest.SelectMany(match => new[] { match.Giver, match.Receiver }).Distinct().Where(taken).Order().ToList();
        foreach (var role in roles.Where(role => part(role) == DpsPart.Gives && !picked.Exists(link => link.Giver == role)))
            Add(match => match.Giver == role);
        foreach (var role in roles.Where(role => part(role) == DpsPart.Receives && !picked.Exists(link => link.Receiver == role)))
            Add(match => match.Receiver == role && !picked.Exists(link => link.Giver == match.Giver));
        foreach (var role in roles.Where(role => part(role) == DpsPart.Automatic && seen.Leads.Contains(role) && !picked.Exists(link => link.Giver == role || link.Receiver == role)))
            Add(match => match.Giver == role && match.Cost < NearDom && seen.Sides[match.Receiver] == RoleSide.Sub);
        return picked;

        bool Allowed(Match match) => taken(match.Giver) && taken(match.Receiver) &&
            part(match.Giver) is DpsPart.Automatic or DpsPart.Gives && part(match.Receiver) is DpsPart.Automatic or DpsPart.Receives;

        void Add(Func<Match, bool> fits)
        {
            foreach (var match in seen.Nearest)
                if (picked.Count < DpsLink.Most && Allowed(match) && fits(match) && !picked.Exists(link => link.Receiver == match.Receiver && link.Spot == match.Spot ||
                        link.Giver == match.Receiver && link.Receiver == match.Giver))
                {
                    picked.Add(new DpsLink(match.Giver, match.Receiver, match.Spot));
                    return;
                }
        }
    }

    /// <summary>What a guess comes to on the bodies that play it: a male one takes in the butthole what the clip has a pussy for.</summary>
    public static IEnumerable<DpsLink> OnBodies(IEnumerable<DpsLink> links, Func<int, bool> female) =>
        links.Select(link => link.Spot == Pussy && !female(link.Receiver) ? link with { Spot = Butthole } : link).DistinctBy(link => (link.Receiver, link.Spot));

    /// <summary>The best first; one place for each shaft (two hands of one person are one place) and one shaft for each spot.</summary>
    private static List<DpsLink> Pick(IEnumerable<Match> matches)
    {
        var picked = new List<DpsLink>();
        foreach (var match in matches)
        {
            if (picked.Count == DpsLink.Most)
                break;
            var hand = match.Spot is LeftHand or RightHand;
            if (picked.Exists(link => link.Receiver == match.Receiver && link.Spot == match.Spot) ||
                picked.Exists(link => link.Giver == match.Giver && !(hand && link.Receiver == match.Receiver && link.Spot is LeftHand or RightHand)) ||
                // Two pelvises join one way round.
                match.Spot is Pussy or Butthole && picked.Exists(link => link.Giver == match.Receiver && link.Receiver == match.Giver && link.Spot is Pussy or Butthole) ||
                match.Second && !picked.Exists(link => link.Receiver == match.Receiver && link.Spot is Pussy or Butthole))
                continue;
            picked.Add(new DpsLink(match.Giver, match.Receiver, match.Spot));
        }
        return picked;
    }

    private static void Between(Pair pair, int giver, int receiver, string words, List<Match> matches)
    {
        var posed = pair.Giver.Clip.Posed;
        var outside = OutsideWord().IsMatch(words);
        var anal = AnalWord().IsMatch(words);
        if (posed)
        {
            if (!outside)
            {
                Add(Pussy, pair.Shaft(Mark.Pussy), SecondThrough, .15f, 1, anal ? Aside : 0);
                Add(Butthole, pair.Shaft(Mark.Butthole), SecondThrough, .15f, 1, anal ? 0 : FrontFirst);
            }
            Add(Mouth, pair.Shaft(Mark.Mouth), Through, .15f, 1, 0);
        }
        // Also for a posed one that goes through nothing: the pose may be for another body. Someone whose shaft isn't posed doesn't give to someone
        // whose is.
        if (!outside && (posed || !pair.Receiver.Clip.Posed) && pair.Joined(SexWord().IsMatch(words), SoftWord().IsMatch(words)) is { } apart)
        {
            matches.Add(new Match(giver, receiver, anal ? Butthole : Pussy, Unposed + apart));
            // The other one is there for a second person.
            matches.Add(new Match(giver, receiver, anal ? Pussy : Butthole, Unposed + apart + .05f));
        }

        var crotch = pair.Crotch(Mark.Mouth);
        if (crotch < OnCrotch)
            matches.Add(new Match(giver, receiver, Mouth, crotch));

        var (hands, fingers, breasts) = (HandWord().IsMatch(words), FingerWord().IsMatch(words), BreastWord().IsMatch(words));
        foreach (var (spot, mark) in new[] { (LeftHand, Mark.LeftHand), (RightHand, Mark.RightHand) })
        {
            if (posed || hands)
                Add(spot, pair.Shaft(mark), hands ? Named : InHand, .15f, .95f, hands ? 0 : Aside);
            if (fingers && pair.Crotch(mark) is < Named and var reach)
                matches.Add(new Match(giver, receiver, spot, reach));
        }
        if (posed || breasts)
            Add(Breasts, pair.Shaft(Mark.Chest), breasts ? NamedBreasts : InHand, .2f, .95f, breasts ? 0 : Aside);

        void Add(int spot, (float Off, float Along) shaft, float within, float from, float to, float later)
        {
            if (shaft.Off < within && shaft.Along >= from && shaft.Along <= to)
                matches.Add(new Match(giver, receiver, spot, shaft.Off + later, shaft.Off >= Through && spot is Pussy or Butthole));
        }
    }

    /// <summary>Two of the actors over one round of the giver's clip.</summary>
    internal sealed class Pair(WireActor giver, WireActor receiver)
    {
        public WireActor Giver => giver;

        public WireActor Receiver => receiver;

        /// <summary>How far a mark of the receiver is from the giver's shaft, and how far along it, from 0 at its base to 1. The shaft goes on a little past its last bone.</summary>
        public (float Off, float Along) Shaft(Mark mark)
        {
            var (off, along) = (new float[Samples], new float[Samples]);
            var points = new Vector3[(int)Mark.ShaftEnd + 2];
            for (var i = 0; i < Samples; i++)
            {
                var at = receiver.At(mark, Time(i));
                for (var j = 0; j <= (int)Mark.ShaftEnd; j++)
                    points[j] = giver.At((Mark)j, Time(i));
                points[^1] = points[^2] * 2 - points[^3];
                var (best, length) = (float.MaxValue, 0f);
                for (var j = 0; j + 1 < points.Length; j++)
                {
                    var step = points[j + 1] - points[j];
                    var part = Math.Clamp(Vector3.Dot(at - points[j], step) / Math.Max(step.LengthSquared(), 1e-9f), 0, 1);
                    var distance = Vector3.Distance(at, points[j] + step * part);
                    if (distance < best)
                        (best, along[i]) = (distance, length + step.Length() * part);
                    length += step.Length();
                }
                off[i] = best;
                along[i] /= Math.Max(length, 1e-6f);
            }
            return (Median(off), Median(along));
        }

        /// <summary>How far a mark of the receiver is from the giver's crotch, whichever they have.</summary>
        public float Crotch(Mark mark) => Median([.. Enumerable.Range(0, Samples).Select(i =>
        {
            var at = receiver.At(mark, Time(i));
            return Math.Min(Vector3.Distance(at, giver.At(Mark.Shaft, Time(i))), Vector3.Distance(at, giver.At(Mark.Pussy, Time(i))));
        })]);

        /// <summary>Whether the two pelvises are joined, by posture alone: near, in front of the giver, open to them, and moving. How far apart, or null.</summary>
        public float? Joined(bool named, bool soft)
        {
            if (soft && !named)
                return null;
            var (apart, line, way, travel) = Posture(Mark.Pussy, Mark.PussyOut);
            return travel >= (named ? .015f : .03f) && apart <= (named ? .18f : .15f) && line <= 45 && way <= (named ? 65 : 50) ? apart : null;
        }

        /// <summary>
        /// How an opening of the receiver is to the base of the giver's shaft: how far, how many degrees off the shaft's way it is, how many degrees
        /// the shaft is off the way it faces, and by how much the distance changes.
        /// </summary>
        public (float Apart, float Line, float Way, float Travel) Posture(Mark opening, Mark outOf)
        {
            var (near, line, way) = (new float[Samples], new float[Samples], new float[Samples]);
            for (var i = 0; i < Samples; i++)
            {
                var from = giver.At(Mark.Shaft, Time(i));
                var to = receiver.At(opening, Time(i));
                near[i] = Vector3.Distance(from, to);
                line[i] = Angle(to - from, giver.At(Mark.ShaftEnd, Time(i)) - from);
                way[i] = Angle(from - to, receiver.At(outOf, Time(i)) - to);
            }
            return (Median(near), Median(line), Median(way), near.Max() - near.Min());
        }

        private float Time(int sample) => giver.Clip.Duration * sample / Samples;

        private static float Angle(Vector3 a, Vector3 b) => MathF.Acos(Math.Clamp(Vector3.Dot(a, b) / Math.Max(a.Length() * b.Length(), 1e-9f), -1, 1)) * 180 / MathF.PI;

        private static float Median(float[] values)
        {
            Array.Sort(values);
            return (values[(values.Length - 1) / 2] + values[values.Length / 2]) / 2;
        }
    }
}
