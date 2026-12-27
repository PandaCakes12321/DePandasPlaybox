using System.Text.RegularExpressions;

namespace Plappy4ALL.Library;

/// <summary>Which side a name puts someone on. <see cref="FDom"/> leads as well, but is as often the one who receives.</summary>
internal enum RoleSide
{
    Unknown,
    Dom,
    FDom,
    Sub,
}

/// <summary>
/// Reads who is who from names that list the emotes by side: "Hard Dog (Dom-Sweep,S,Tdances/Sub-H,G,Bdances)". The words are how the packs write
/// the game's emotes and poses. No game access: the offline tests compile this file.
/// </summary>
internal static partial class SideNames
{
    private const string Emote =
        @"(?:(?:step|ball|harvest|gold)\s?dance|[gtshb](?:\s*,\s*[gtshb])*\s*,?\s*dances?|(?:c|g|chair|ground)\s?sit[\s-]*\d|(?:chair|bed|doze)\s?(?:pose|sit)?[\s-]*\d|" +
        @"bee[sk]+n?e+s*\b|wring\s?hands|confirm|shiver|sweep|scheme|lean|guard|malevolence|hum\b|blush)";

    // A side, then its emotes up to the next slash or bracket. "[Dom&Sub]" only says there are both.
    [GeneratedRegex(@"(?<end>[/()\[\]])|(?<![a-z&])(?:(?<f>f)?(?<dom>dom)|m(?<dom>dom)|(?<dom>d)(?=top|bot|oral|pussy|anus|hole|hand)|(?<sub>sub)|(?<dom>top)|(?<sub>bot))(?:[a-z]*\d*(?:,\d)*\s*-\s*|(?=\s?" + Emote + "))|" +
        @"(?:\G|(?<![a-z]))(?:(?<long>step|ball|harvest|gold)\s?dance|(?<short>[gtshb](?:\s*,\s*[gtshb])*)\s*,?\s*dances?|(?:(?<chair>c|chair)|(?<ground>g|ground))\s?sit[\s-]*(?<n>\d+(?:\s*[,_-]\s*\d+)*)|" +
        @"(?:(?<chair>chair)|(?<bed>bed|doze))\s?(?:pose|sit)?[\s-]*(?<n>\d+(?:\s*[,_-]\s*\d+)*)|(?<word>bee[sk]+n?e+s*\b|wring\s?hands|confirm|shiver|sweep|scheme|lean|guard|malevolence|hum\b|blush))", RegexOptions.IgnoreCase)]
    private static partial Regex Piece();

    [GeneratedRegex(@"\bfdom", RegexOptions.IgnoreCase)]
    private static partial Regex Female();

    [GeneratedRegex(@"\d+")]
    private static partial Regex Number();

    /// <summary>Every role's side, by the animation's name.</summary>
    public static List<RoleSide> Of(PairAnimation animation)
    {
        var said = Read(animation.Name);
        var sides = animation.Roles.Select(role => said.GetValueOrDefault(Same(role.Key))).ToList();
        if (sides.TrueForAll(side => side == RoleSide.Unknown))
            return sides;
        // "(Dom-Gsit1/Gsit-2)": of two, the other one is the other side.
        if (sides.Count == 2 && sides.IndexOf(RoleSide.Unknown) is >= 0 and var other)
            sides[other] = sides[1 - other] == RoleSide.Sub ? RoleSide.Dom : RoleSide.Sub;
        // "[FDom&Sub] Face Sitting (Dom-GroundSit1/...)" says it once.
        return Female().IsMatch(animation.Name) ? [.. sides.Select(side => side == RoleSide.Dom ? RoleSide.FDom : side)] : sides;
    }

    /// <summary>The sides a name gives, by emote; one on both sides has none.</summary>
    internal static Dictionary<string, RoleSide> Read(string name)
    {
        var said = new Dictionary<string, RoleSide>();
        var side = RoleSide.Unknown;
        foreach (Match piece in Piece().Matches(name))
        {
            if (piece.Groups["end"].Success)
                side = RoleSide.Unknown;
            else if (piece.Groups["dom"].Success)
                side = piece.Groups["f"].Success ? RoleSide.FDom : RoleSide.Dom;
            else if (piece.Groups["sub"].Success)
                side = RoleSide.Sub;
            else if (side != RoleSide.Unknown)
                foreach (var key in Keys(piece))
                    said[key] = said.TryGetValue(key, out var before) && before != side ? RoleSide.Unknown : side;
        }
        return said;
    }

    private static IEnumerable<string> Keys(Match piece)
    {
        if (piece.Groups["long"] is { Success: true } dance)
            return [Dance(dance.Value[0])];
        if (piece.Groups["short"] is { Success: true } dances)
            return dances.Value.Where(char.IsLetter).Select(Dance);
        if (piece.Groups["word"] is { Success: true } word)
            return [Word(word.Value.ToLowerInvariant())];
        var (idle, pose) = piece.Groups["chair"].Success ? ("emote/sit", "s") : piece.Groups["ground"].Success ? ("emote/jmn", "j") : ("emote/bed_liedown", "l");
        // "CSit1-3" beside "CSit2-4" is one and three.
        return Number().Matches(piece.Groups["n"].Value).Select(number => int.Parse(number.Value) is > 0 and var n ? $"emote/{pose}_pose{n:00}" : idle);
    }

    private static string Dance(char letter) => char.ToLowerInvariant(letter) switch
    {
        'g' => "emote/dance04",
        't' => "emote/dance03",
        's' => "emote/dance_male",
        'b' => "emote/dance_elezen",
        _ => "emote/dance_female",
    };

    private static string Word(string word) => word switch
    {
        "shiver" => "emote/loop_emot18",
        "hum" => "emote/loop_emot19",
        "confirm" => "emote/loop_emot20",
        "scheme" => "emote/loop_emot21",
        "lean" => "emote/loop_emot23",
        "guard" => "emote/loop_emot25",
        "malevolence" => "emote/loop_emot26",
        "sweep" => "emote_sp/sp32",
        "blush" => "emote/blush",
        _ => word.StartsWith("wring", StringComparison.Ordinal) ? "emote/loop_emot24" : "emote/dance16",
    };

    private static string Same(string key) => AnimPaths.Family(key);
}
