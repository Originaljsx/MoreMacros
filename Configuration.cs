using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Dalamud.Configuration;

namespace MoreMacros;

/// <summary>One game macro, stored byte for byte so auto-translate phrases and icons survive.</summary>
[Serializable]
public sealed class StoredMacro {
    public uint IconId { get; set; }
    public uint MacroIconRowId { get; set; }
    public byte[] Name { get; set; } = [];
    public byte[][] Lines { get; set; } = [];

    public bool IsEmpty => IconId == 0 && Name.Length == 0 && Array.TrueForAll(Lines, l => l.Length == 0);
}

[Serializable]
public sealed class CharacterData {
    public string CharacterName { get; set; } = string.Empty;

    /// <summary>The job whose set is currently written into the game's Individual slots. 0 = none yet.</summary>
    public uint LoadedJob { get; set; }

    /// <summary>100 Individual macros per ClassJob id.</summary>
    public Dictionary<uint, StoredMacro[]> Sets { get; set; } = [];

    /// <summary>The Individual macros as they were before More Macros first touched them.</summary>
    public StoredMacro[]? OriginalBackup { get; set; }

    /// <summary>
    /// Macros that were in the slots at login but didn't match the saved set (for example edited while the plugin
    /// was off). They are kept here instead of being saved over a job's set, so you can choose to use them.
    /// </summary>
    public StoredMacro[]? FoundAtLogin { get; set; }

    public DateTime? FoundAtLoginTime { get; set; }

    /// <summary>A copy that shares the stored sets. Sets are replaced, never changed in place, so sharing them is safe.</summary>
    public CharacterData ShallowCopy() => new() {
        CharacterName = CharacterName,
        LoadedJob = LoadedJob,
        Sets = new Dictionary<uint, StoredMacro[]>(Sets),
        OriginalBackup = OriginalBackup,
        FoundAtLogin = FoundAtLogin,
        FoundAtLoginTime = FoundAtLoginTime,
    };
}

[Serializable]
public sealed class Configuration : IPluginConfiguration {
    public int Version { get; set; } = 2;
    public bool Enabled { get; set; } = true;
    public Dictionary<ulong, CharacterData> Characters { get; set; } = [];

    // Saving writes several MB, which took 50-100 ms and made the game stutter on job change. Saves now take a copy on
    // the game thread (cheap) and write it on a background thread, one at a time and in order.
    private static readonly object QueueLock = new();
    private static Task queue = Task.CompletedTask;

    public void Save() {
        var snapshot = new Configuration {
            Version = Version,
            Enabled = Enabled,
            Characters = Characters.ToDictionary(c => c.Key, c => c.Value.ShallowCopy()),
        };
        Enqueue(() => Plugin.PluginInterface.SavePluginConfig(snapshot));
    }

    /// <summary>Runs file work in the same background queue as saves, so it never overlaps a save.</summary>
    public static void Enqueue(Action work) {
        lock (QueueLock) {
            queue = queue.ContinueWith(_ => {
                try {
                    work();
                } catch (Exception ex) {
                    Plugin.Log.Error(ex, "Saving More Macros settings failed.");
                }
            }, TaskScheduler.Default);
        }
    }

    /// <summary>Waits for queued saves to finish. Used when the plugin unloads.</summary>
    public static void WaitForSaves() {
        Task pending;
        lock (QueueLock) pending = queue;
        pending.Wait(TimeSpan.FromSeconds(10));
    }
}
