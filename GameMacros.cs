using System;
using System.IO;
using FFXIVClientStructs.FFXIV.Client.System.String;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;
using FFXIVClientStructs.FFXIV.Client.UI.Shell;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace MoreMacros;

/// <summary>
/// Every read and write of game memory happens in this file. It only touches the game's Individual macros
/// (macro set 0); Shared macros are never read or written.
/// </summary>
internal static unsafe class GameMacros {
    public const int Slots = 100;
    public const int LinesPerMacro = 15;
    private const uint IndividualSet = 0;

    // The game allows 20 characters per name and 180 per line. These limits leave room for multi-byte characters
    // and auto-translate phrases, and exist to catch garbage (for example after a game update moves things around).
    private const int MaxNameBytes = 256;
    private const int MaxLineBytes = 1024;
    private const uint MaxIconId = 1_000_000;

    /// <summary>True when the game has loaded the macro file of this character.</summary>
    public static bool IsLoadedFor(ulong contentId) {
        var module = RaptureMacroModule.Instance();
        return contentId != 0 && module != null && module->CharacterContentId == contentId;
    }

    /// <summary>The game's macro window keeps its own copy of the macro being edited, so never write while it is open.</summary>
    public static bool IsMacroWindowOpen {
        get {
            var addon = (AtkUnitBase*)Plugin.GameGui.GetAddonByName("Macro").Address;
            return addon != null && addon->IsVisible;
        }
    }

    /// <summary>True while the game is running a macro, for example one that changes gearset.</summary>
    public static bool IsMacroRunning {
        get {
            var shell = RaptureShellModule.Instance();
            return shell != null && shell->MacroCurrentLine >= 0;
        }
    }

    /// <summary>Copies the 100 Individual macros out of the game. Throws if anything looks wrong.</summary>
    public static StoredMacro[] Read() {
        var module = RaptureMacroModule.Instance();
        if (module == null) throw new InvalidOperationException("The game's macro module is not available.");

        var result = new StoredMacro[Slots];
        for (uint i = 0; i < Slots; i++) {
            var macro = module->GetMacro(IndividualSet, i);
            if (macro == null) throw new InvalidOperationException($"Macro slot {i} is not available.");

            var lines = new byte[LinesPerMacro][];
            for (var l = 0; l < LinesPerMacro; l++) lines[l] = ReadText(ref macro->Lines[l], MaxLineBytes, i);

            result[i] = new StoredMacro {
                IconId = macro->IconId,
                MacroIconRowId = macro->MacroIconRowId,
                Name = ReadText(ref macro->Name, MaxNameBytes, i),
                Lines = lines,
            };
        }

        var error = Validate(result);
        if (error != null) throw new InvalidDataException($"The game's macros look wrong ({error}).");
        return result;
    }

    /// <summary>Writes 100 macros into the game's Individual slots. Throws, without writing, if the set is not valid.</summary>
    public static void Write(StoredMacro[] set) {
        var error = Validate(set);
        if (error != null) throw new InvalidDataException($"Refusing to write a damaged macro set ({error}).");

        var module = RaptureMacroModule.Instance();
        if (module == null) throw new InvalidOperationException("The game's macro module is not available.");

        for (uint i = 0; i < Slots; i++) {
            var macro = module->GetMacro(IndividualSet, i);
            if (macro == null) throw new InvalidOperationException($"Macro slot {i} is not available.");

            var stored = set[i];
            macro->IconId = stored.IconId;
            macro->MacroIconRowId = stored.MacroIconRowId;
            WriteText(ref macro->Name, stored.Name);
            for (var l = 0; l < LinesPerMacro; l++) WriteText(ref macro->Lines[l], stored.Lines[l]);
        }
    }

    /// <summary>Tells the game to save its macro file and refresh hotbar buttons that point at macros.</summary>
    public static void MarkChanged() {
        var module = RaptureMacroModule.Instance();
        if (module != null) module->SetSavePendingFlag(true, IndividualSet);

        var hotbars = RaptureHotbarModule.Instance();
        if (hotbars != null) hotbars->ReloadAllMacroSlots();
    }

    /// <summary>Returns why a set can't be written, or null if it is fine.</summary>
    public static string? Validate(StoredMacro[]? set) {
        if (set == null) return "missing";
        if (set.Length != Slots) return $"{set.Length} macros instead of {Slots}";
        for (var i = 0; i < set.Length; i++) {
            var macro = set[i];
            if (macro == null) return $"slot {i} is missing";
            if (macro.IconId > MaxIconId) return $"slot {i} has icon {macro.IconId}";
            if (!IsValidText(macro.Name, MaxNameBytes)) return $"slot {i} has a bad name";
            if (macro.Lines == null || macro.Lines.Length != LinesPerMacro) return $"slot {i} does not have {LinesPerMacro} lines";
            for (var l = 0; l < LinesPerMacro; l++) {
                if (!IsValidText(macro.Lines[l], MaxLineBytes)) return $"slot {i} line {l + 1} is bad";
            }
        }

        return null;
    }

    private static bool IsValidText(byte[]? text, int maxBytes) =>
        text != null && text.Length <= maxBytes && Array.IndexOf(text, (byte)0) < 0;

    private static byte[] ReadText(ref Utf8String text, int maxBytes, uint slot) {
        if (text.StringLength < 0 || text.StringLength > maxBytes) {
            throw new InvalidDataException($"Macro slot {slot} has text of length {text.StringLength}.");
        }

        return text.AsSpan().ToArray();
    }

    /// <summary>
    /// The game reads text up to a zero byte, so copy it into a buffer that ends in one. (Passing the bytes without
    /// it let the game read past the end into other memory, which crashed version 0.4.0.)
    /// </summary>
    private static void WriteText(ref Utf8String target, byte[] text) {
        var buffer = new byte[text.Length + 1];
        text.CopyTo(buffer, 0);
        fixed (byte* p = buffer) target.SetString(p);
    }
}
