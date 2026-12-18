using System;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace MoreMacros;

/// <summary>
/// Support for the official Character Sync plugin. With its "Sync Macros" option on, every character reads and writes
/// the main character's MACRO.DAT, so all characters share one set of macro slots. More Macros then keeps one set of
/// job macros for that main character, shared by all characters, instead of one per character.
/// </summary>
internal static class CharacterSync {
    private const string InternalName = "Dalamud.CharacterSync";
    private static readonly TimeSpan CheckInterval = TimeSpan.FromSeconds(5);

    private static ulong cachedMain;
    private static DateTime checkedAt = DateTime.MinValue;

    /// <summary>The character whose macro file the game uses for this character.</summary>
    public static ulong MacroOwner(ulong contentId) {
        var main = SyncedMain();
        return main != 0 ? main : contentId;
    }

    /// <summary>The main character when Character Sync is loaded and syncs macros, otherwise 0.</summary>
    public static ulong SyncedMain() {
        if (DateTime.UtcNow - checkedAt < CheckInterval) return cachedMain;
        checkedAt = DateTime.UtcNow;
        cachedMain = ReadSyncedMain();
        return cachedMain;
    }

    private static ulong ReadSyncedMain() {
        try {
            var loaded = Plugin.PluginInterface.InstalledPlugins.Any(p => p.InternalName == InternalName && p.IsLoaded);
            if (!loaded) return 0;

            // Character Sync has no API for this, so read its settings file (read only).
            var folder = Plugin.PluginInterface.ConfigFile.DirectoryName;
            if (folder == null) return 0;
            var file = Path.Combine(folder, InternalName + ".json");
            if (!File.Exists(file)) return 0;

            using var json = JsonDocument.Parse(File.ReadAllText(file));
            var root = json.RootElement;
            var syncMacro = root.TryGetProperty("SyncMacro", out var sync) && sync.ValueKind == JsonValueKind.True;
            var main = root.TryGetProperty("Cid", out var cid) && cid.TryGetUInt64(out var value) ? value : 0;
            return syncMacro ? main : 0;
        } catch (Exception ex) {
            Plugin.Log.Warning(ex, "Could not read Character Sync's settings.");
            return 0;
        }
    }
}
