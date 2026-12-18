using System;

namespace MoreMacros;

/// <summary>
/// Undoes damage from version 0.4.0, which could add junk after names and lines whose length was a multiple of 8.
/// A text is treated as damaged when it is the text from the original backup with extra bytes after it.
/// </summary>
internal static class Legacy {
    /// <summary>Returns the number of texts repaired.</summary>
    public static int Repair(StoredMacro[] set, StoredMacro[]? original) {
        if (original == null) return 0;
        var repaired = 0;
        for (var i = 0; i < set.Length && i < original.Length; i++) {
            var macro = set[i];
            var before = original[i];
            if (TryRepair(macro.Name, before.Name, out var name)) {
                macro.Name = name;
                repaired++;
            }

            for (var l = 0; l < macro.Lines.Length && l < before.Lines.Length; l++) {
                if (!TryRepair(macro.Lines[l], before.Lines[l], out var line)) continue;
                macro.Lines[l] = line;
                repaired++;
            }
        }

        return repaired;
    }

    public static int RepairAll(Configuration config) {
        var total = 0;
        foreach (var data in config.Characters.Values) {
            foreach (var set in data.Sets.Values) total += Repair(set, data.OriginalBackup);
        }

        return total;
    }

    private static bool TryRepair(byte[] text, byte[] original, out byte[] fixedText) {
        fixedText = text;
        if (original.Length == 0 || original.Length % 8 != 0 || text.Length <= original.Length) return false;
        if (!text.AsSpan(0, original.Length).SequenceEqual(original)) return false;
        fixedText = (byte[])original.Clone();
        return true;
    }
}
