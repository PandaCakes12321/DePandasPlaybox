namespace Plappy4ALL.Library;

/// <summary>
/// Plappy4ALL's internal name is "Plappy", the one every Slappy looks for; it was "Plappy4ALL" before 1.0.4, and Dalamud keeps settings by that
/// name. This brings them over, once. The old ones stay as they are, and what the original Plappy left under the name is put aside. No game
/// access: the offline tests compile this file.
/// </summary>
internal static class OldHome
{
    public const string OldName = "Plappy4ALL", Name = "Plappy", Aside = "Plappy-original";
    private const string Done = "moved-from-plappy4all";

    /// <summary>Brings them over within Dalamud's folder of plugin settings; whether there was something to bring. Throws when it couldn't: the next start tries again.</summary>
    public static bool Move(string root)
    {
        string At(string name) => Path.Combine(root, name);
        var done = Path.Combine(At(Name), Done);
        if (File.Exists(done) || !Directory.Exists(At(OldName)) && !File.Exists(At(OldName + ".json")))
            return false;
        // Complete only once it has its final name, so a try that broke off doesn't pass for it.
        if (!Directory.Exists(At(Aside)) && (File.Exists(At(Name + ".json")) || Directory.Exists(At(Name)) && Directory.EnumerateFileSystemEntries(At(Name)).Any()))
        {
            var partly = At(Aside + ".part");
            Copy(root, Name, partly, partly);
            Directory.Move(partly, At(Aside));
        }
        Copy(root, OldName, At(Name), root);
        File.WriteAllText(done, string.Empty);
        return true;
    }

    private static void Copy(string root, string name, string folder, string settings)
    {
        Directory.CreateDirectory(folder);
        var from = Path.Combine(root, name);
        if (Directory.Exists(from))
            foreach (var file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
            {
                var local = Path.GetRelativePath(from, file);
                if (local == "diagnostics.log")
                    continue;
                var to = Path.Combine(folder, local);
                Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                File.Copy(file, to, true);
            }
        if (File.Exists(from + ".json"))
            File.Copy(from + ".json", Path.Combine(settings, Name + ".json"), true);
    }
}
