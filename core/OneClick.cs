using System.Text.RegularExpressions;

namespace MountZantas;

/// <summary>
/// GameBanana's Celeste "1-Click install" links. GameBanana opens them as
/// <c>everest:https://gamebanana.com/mmdl/&lt;fileId&gt;,Mod,&lt;modId&gt;</c> (the scheme Olympus registers).
/// Only gamebanana.com file links are accepted; the file is looked up on its mod page through the public API so
/// that its published MD5 can be checked before anything is installed.
/// </summary>
record OneClickLink(long FileId, string ItemType, int ItemId, string Raw);

static class OneClick {
    public const string Scheme = "everest";

    /// <summary>Parses a 1-Click link; null when it isn't one this app can install from.</summary>
    public static OneClickLink Parse(string arg) {
        if (string.IsNullOrWhiteSpace(arg)) return null;
        var s = arg.Trim().Trim('"');
        if (!s.StartsWith(Scheme + ":", StringComparison.OrdinalIgnoreCase)) return null;
        s = Uri.UnescapeDataString(s.Substring(Scheme.Length + 1)).Trim();
        if (s.StartsWith("//")) s = "https:" + s;   // some browsers pass everest://...
        var parts = s.Split(',');
        var m = Regex.Match(parts[0], @"^https://(?:www\.)?gamebanana\.com/(?:mmdl|dl)/(\d+)/?$", RegexOptions.IgnoreCase);
        if (!m.Success || !long.TryParse(m.Groups[1].Value, out var fileId)) return null;
        string type = parts.Length > 1 ? parts[1].Trim() : "";
        int item = parts.Length > 2 && int.TryParse(parts[2].Trim(), out var id) ? id : 0;
        return new OneClickLink(fileId, type, item, arg);
    }

    /// <summary>
    /// Installs the linked file into <paramref name="inst"/>'s Mods folder (MD5-verified), with any missing required
    /// helpers from the mod database. An older zip of the same mod under another file name is handed to
    /// <paramref name="removeOld"/> (the Windows app sends it to the Recycle Bin).
    /// </summary>
    public static async Task Install(OneClickLink link, Install inst, Config cfg, Action<string> log, IProgress<int> prog, Action<string> removeOld) {
        if (inst == null) throw new Exception("No Celeste install is selected in Mount Zantas.");
        if (EverestSvc.EverestVersion(inst) == null) throw new Exception($"Everest is not installed in {inst.Name}. Install it from the Everest page first.");
        if (link.ItemId <= 0 || !link.ItemType.Equals("Mod", StringComparison.OrdinalIgnoreCase))
            throw new Exception("Only GameBanana mod files can be installed with 1-Click (this link is for a " + (link.ItemType.Length > 0 ? link.ItemType : "page of unknown type") + ").");

        log($"Looking up file {link.FileId} on GameBanana mod {link.ItemId}...");
        var profile = await GameBanana.Profile(link.ItemId);
        var file = profile.Files.FirstOrDefault(f => f.Id == link.FileId)
                   ?? throw new Exception($"File {link.FileId} is not on \"{profile.Name}\" any more (it may have been replaced by a newer upload).");
        log($"{profile.Name} by {profile.Submitter}: {file.Name}");

        var before = Mods.Scan(inst).Where(m => !m.IsDir).ToList();
        await GameBanana.InstallFile(inst, file, cfg, log, prog);

        // Replace an older copy of the same mod that was installed under a different file name (like Olympus does).
        var safe = Path.GetFileName(file.Name);
        var name = Mods.ParseYaml(Mods.YamlOfZip(Path.Combine(Mods.Dir(inst), safe))).name;
        if (name != null)
            foreach (var old in before.Where(m => m.Name.Equals(name, StringComparison.OrdinalIgnoreCase) && !m.File.Equals(safe, StringComparison.OrdinalIgnoreCase))) {
                removeOld(Path.Combine(Mods.Dir(inst), old.File));
                log($"Removed the older copy {old.File} ({old.Version}).");
            }
        log("Done. Restart Celeste if it is running to load the mod.");
    }
}
