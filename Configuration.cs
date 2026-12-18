using System;
using System.Collections.Generic;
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
}

/// <summary>Which character was logged in first in the current game process.</summary>
[Serializable]
public sealed class GameSession {
    public int ProcessId { get; set; }
    public long ProcessStartTicks { get; set; }
    public ulong FirstContentId { get; set; }
}

[Serializable]
public sealed class Configuration : IPluginConfiguration {
    public int Version { get; set; } = 2;
    public bool Enabled { get; set; } = true;
    public Dictionary<ulong, CharacterData> Characters { get; set; } = [];
    public GameSession? Session { get; set; }

    public void Save() => Plugin.PluginInterface.SavePluginConfig(this);
}
