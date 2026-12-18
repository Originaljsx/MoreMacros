using System;
using System.IO;
using System.Linq;

namespace MoreMacros;

/// <summary>
/// Before the first change each session, copies the game's MACRO.DAT and the plugin's own settings file into
/// pluginConfigs\MoreMacros\Backups. A MACRO.DAT copy can be put back by hand without the plugin.
/// </summary>
internal static unsafe class Backups {
    private const int Keep = 10;

    public static string Folder => Path.Combine(Plugin.PluginInterface.GetPluginConfigDirectory(), "Backups");

    /// <summary>Throws if the MACRO.DAT backup could not be made.</summary>
    public static void Make(ulong contentId) {
        var stamp = DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss");

        var framework = FFXIVClientStructs.FFXIV.Client.System.Framework.Framework.Instance();
        if (framework == null) throw new InvalidOperationException("Could not find the game's settings folder.");
        var characterFolder = $"FFXIV_CHR{contentId:X16}";
        var macroFile = Path.Combine(framework->UserPathString, characterFolder, "MACRO.DAT");
        if (File.Exists(macroFile)) Copy(macroFile, Path.Combine(Folder, characterFolder), $"MACRO_{stamp}.DAT");

        // Copy the settings file in the save queue, so it is never copied halfway through a save.
        var config = Plugin.PluginInterface.ConfigFile;
        Configuration.Enqueue(() => {
            if (File.Exists(config.FullName)) Copy(config.FullName, Path.Combine(Folder, "Settings"), $"MoreMacros_{stamp}.json");
        });
    }

    private static void Copy(string source, string folder, string name) {
        Directory.CreateDirectory(folder);
        File.Copy(source, Path.Combine(folder, name), overwrite: true);

        // Keep only the newest few. Sort by the date in the name: a copy keeps the original file's modified time.
        foreach (var old in new DirectoryInfo(folder).GetFiles().OrderByDescending(f => f.Name, StringComparer.Ordinal).Skip(Keep)) {
            old.Delete();
        }
    }
}
