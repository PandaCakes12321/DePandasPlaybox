namespace Plappy4ALL.Library;

/// <summary>
/// The testing builds 1.0.4.0 to 1.0.5.0 had the internal name "Plappy", and Dalamud keeps settings by that name. This brings theirs over, once.
/// Those stay as they are, and what was here before is put aside. The original Plappy has the same name: only a folder with the mark those builds
/// left is taken for theirs. No game access: the offline tests compile this file.
/// </summary>
internal static class OldHome
{
    public const string OldName = "Plappy", Name = "Plappy4ALL", Aside = "Plappy4ALL-before-testing";
    private const string Done = "moved-from-plappy", Ours = "moved-from-plappy4all";

    /// <summary>Brings them over within Dalamud's folder of plugin settings; whether there was something to bring. Throws when it couldn't: the next start tries again.</summary>
    public static bool Move(string root)
    {
        string At(string name) => Path.Combine(root, name);
        var done = Path.Combine(At(Name), Done);
        if (File.Exists(done) || !File.Exists(Path.Combine(At(OldName), Ours)))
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
                if (local is "diagnostics.log" or Ours)
                    continue;
                var to = Path.Combine(folder, local);
                Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                File.Copy(file, to, true);
            }
        if (File.Exists(from + ".json"))
            File.Copy(from + ".json", Path.Combine(settings, Name + ".json"), true);
    }
}
