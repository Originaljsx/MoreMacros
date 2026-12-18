using System;
using System.Collections.Generic;
using System.Diagnostics;
using Dalamud.Game.ClientState.Conditions;

namespace MoreMacros;

/// <summary>
/// Keeps a separate set of the game's 100 Individual macros for every job, and swaps them in when the job changes.
///
/// Two rules protect against the game's macro file not matching what was saved:
///  - Only the first character logged in since the game started is handled. After switching character without
///    restarting, the game can save the new character's macros into the first character's MACRO.DAT.
///  - At login the saved set is trusted, not the slots. If the slots differ, they are kept aside (FoundAtLogin)
///    and the saved set is written.
///
/// A swap:
///  1. waits until it is safe (macro window closed, no macro running, not in combat, a loading screen or a cutscene),
///  2. backs up MACRO.DAT and the settings file (first change of the session),
///  3. reads the slots and stores them as the old job's set,
///  4. writes the new job's set, reads it back, and puts the old macros back if they don't match,
///  5. asks the game to save its macro file.
/// Any error stops all swapping until you press "Try again" in the window.
/// </summary>
internal sealed class MacroSets {
    /// <summary>Wait this long after the game has loaded the character's macros before the first swap.</summary>
    private static readonly TimeSpan SettleTime = TimeSpan.FromSeconds(2);

    private readonly Configuration config;
    private readonly HashSet<ulong> backedUp = [];
    private readonly HashSet<ulong> checkedAtLogin = [];
    private ulong toldAboutOtherCharacter;
    private bool wasMacroWindowOpen;
    private ulong readyFor;
    private DateTime readySince;
    private uint toldAboutWaitFor;

    private static readonly int ProcessId = Environment.ProcessId;
    private static readonly long ProcessStart = Process.GetCurrentProcess().StartTime.ToUniversalTime().Ticks;

    public MacroSets(Configuration config) => this.config = config;

    /// <summary>What happened last, shown in the window.</summary>
    public string Status { get; private set; } = string.Empty;

    /// <summary>Set when something went wrong. Nothing is written while this is set.</summary>
    public string? StopReason { get; private set; }

    public static uint CurrentJob => Plugin.PlayerState.IsLoaded ? Plugin.PlayerState.ClassJob.RowId : 0;

    /// <summary>The current character's data, or null when not logged in or the game hasn't loaded its macros yet.</summary>
    public CharacterData? Current {
        get {
            if (!IsReady(out var contentId)) return null;
            if (!config.Characters.TryGetValue(contentId, out var data)) {
                data = new CharacterData();
                config.Characters[contentId] = data;
            }

            var name = Plugin.ObjectTable.LocalPlayer?.Name.TextValue;
            if (!string.IsNullOrEmpty(name)) data.CharacterName = name;
            return data;
        }
    }

    /// <summary>Copy and restore act on the loaded set, so only allow them when that is the job you are on.</summary>
    public bool CanEditSets(CharacterData data) =>
        config.Enabled && StopReason == null && data.LoadedJob != 0 && data.LoadedJob == CurrentJob &&
        IsReady(out var contentId) && checkedAtLogin.Contains(contentId) && IsFirstCharacter(contentId);

    /// <summary>False when another character was logged in first since the game started.</summary>
    public bool IsFirstCharacter(ulong contentId) {
        var session = config.Session;
        if (session == null || session.ProcessId != ProcessId || session.ProcessStartTicks != ProcessStart) {
            config.Session = new GameSession { ProcessId = ProcessId, ProcessStartTicks = ProcessStart, FirstContentId = contentId };
            config.Save();
            return true;
        }

        return session.FirstContentId == contentId;
    }

    /// <summary>Called every frame. Does nothing unless the job changed.</summary>
    public void Update() {
        if (!config.Enabled || StopReason != null) return;
        try {
            UpdateCore();
        } catch (Exception ex) {
            Stop("Swapping macros failed", ex);
        }
    }

    public void TryAgain() {
        StopReason = null;
        Status = string.Empty;
        readyFor = 0;
    }

    private void UpdateCore() {
        if (!IsReady(out var contentId)) {
            readyFor = 0;
            // Check the slots again at the next login.
            if (!Plugin.ClientState.IsLoggedIn) checkedAtLogin.Clear();
            return;
        }

        if (readyFor != contentId) {
            readyFor = contentId;
            readySince = DateTime.UtcNow;
        }

        if (DateTime.UtcNow - readySince < SettleTime) return;

        if (!IsFirstCharacter(contentId)) {
            Status = "Paused: restart the game to use More Macros on this character.";
            if (toldAboutOtherCharacter != contentId) {
                toldAboutOtherCharacter = contentId;
                Plugin.Chat.Print("[More Macros] Paused on this character. After switching character, the game can save " +
                                  "macros to the wrong character, so restart the game to use More Macros here.");
            }

            return;
        }

        var job = CurrentJob;
        var data = Current;
        if (data == null || !Jobs.Exists(job)) return;

        if (!checkedAtLogin.Contains(contentId)) {
            if (WhyWait() != null) return;
            CheckAtLogin(contentId, data, job);
            checkedAtLogin.Add(contentId);
            return;
        }

        // Save edits as soon as the game's macro window closes, so they are never mistaken for foreign macros later.
        var windowOpen = GameMacros.IsMacroWindowOpen;
        if (wasMacroWindowOpen && !windowOpen) SaveCurrent();
        wasMacroWindowOpen = windowOpen;

        if (data.LoadedJob == job) {
            toldAboutWaitFor = 0;
            return;
        }

        var wait = WhyWait();
        if (wait != null) {
            Status = wait;
            // Say once in chat why the macros haven't changed yet, so edits don't go to the wrong job by surprise.
            if (GameMacros.IsMacroWindowOpen && toldAboutWaitFor != job && data.LoadedJob != 0) {
                toldAboutWaitFor = job;
                Plugin.Chat.Print($"[More Macros] Close the macro window to load {Jobs.Name(job)}'s macros. " +
                                  $"Until then, edits are saved to {Jobs.Name(data.LoadedJob)}.");
            }

            return;
        }

        SwapTo(contentId, data, job);
    }

    /// <summary>Returns why the slots can't be changed right now, or null if they can.</summary>
    public static string? WhyWait() {
        if (GameMacros.IsMacroWindowOpen) return "Waiting for the game's macro window to close.";
        if (GameMacros.IsMacroRunning) return "Waiting for a running macro to finish.";
        var condition = Plugin.Condition;
        if (condition[ConditionFlag.InCombat]) return "Waiting until you are out of combat.";
        if (condition[ConditionFlag.BetweenAreas] || condition[ConditionFlag.BetweenAreas51]) return "Waiting for the loading screen.";
        if (condition[ConditionFlag.OccupiedInCutSceneEvent] || condition[ConditionFlag.WatchingCutscene] ||
            condition[ConditionFlag.WatchingCutscene78]) return "Waiting for the cutscene to end.";
        return null;
    }

    /// <summary>
    /// The first check after login. If the slots aren't exactly the loaded job's saved set, keep them aside and write
    /// the saved set for the current job instead of trusting them.
    /// </summary>
    private void CheckAtLogin(ulong contentId, CharacterData data, uint job) {
        if (data.LoadedJob == 0 || !data.Sets.TryGetValue(data.LoadedJob, out var loaded)) return;
        var current = GameMacros.Read();
        if (SameSet(current, loaded)) return;

        MakeBackupsOnce(contentId);
        data.FoundAtLogin = current;
        data.FoundAtLoginTime = DateTime.Now;
        if (!data.Sets.TryGetValue(job, out var next)) {
            next = Clone(loaded);
            data.Sets[job] = next;
        }

        config.Save();
        Apply(next, current);
        data.LoadedJob = job;
        config.Save();
        Status = $"Loaded {Jobs.Name(job)}'s saved macros. The different macros found at login are kept below.";
        Plugin.Chat.Print($"[More Macros] Your macros at login didn't match the saved ones, so {Jobs.Name(job)}'s saved " +
                          "macros were loaded. The ones found are kept in /moremacros if you want them.");
    }

    private void SwapTo(ulong contentId, CharacterData data, uint job) {
        var current = GameMacros.Read();
        MakeBackupsOnce(contentId);
        data.OriginalBackup ??= Clone(current);

        // Store what is in the slots now (including edits from the game's macro window) as the loaded job's set.
        // If the slots are exactly another job's set, they don't belong to the loaded job (for example the game closed
        // before saving the last swap), so leave the loaded job's set alone.
        if (data.LoadedJob != 0 && !BelongsToOtherJob(data, current)) data.Sets[data.LoadedJob] = current;

        // First time on this job: it starts with a copy of the macros you have now.
        if (!data.Sets.TryGetValue(job, out var next)) {
            next = Clone(current);
            data.Sets[job] = next;
        }

        // Save before touching the game, so the stored sets are safe even if the game closes mid-swap.
        config.Save();

        Apply(next, current);
        data.LoadedJob = job;
        config.Save();
        Status = $"Loaded {Jobs.Name(job)}'s macros.";
    }

    /// <summary>Replaces the current job's macros with a copy of another job's set.</summary>
    public void CopyFrom(uint sourceJob) => Edit(data => {
        if (!data.Sets.TryGetValue(sourceJob, out var source) || sourceJob == data.LoadedJob) return null;
        return (Clone(source), $"Copied {Jobs.Name(sourceJob)}'s macros to {Jobs.Name(data.LoadedJob)}.");
    });

    /// <summary>Writes the macros from before More Macros was installed back into the slots, for the current job.</summary>
    public void RestoreOriginal() => Edit(data => data.OriginalBackup == null
        ? null
        : (Clone(data.OriginalBackup), $"Restored your original macros on {Jobs.Name(data.LoadedJob)}."));

    /// <summary>Uses the macros found at login for the current job.</summary>
    public void UseFoundAtLogin() => Edit(data => data.FoundAtLogin == null
        ? null
        : (Clone(data.FoundAtLogin), $"Used the macros found at login on {Jobs.Name(data.LoadedJob)}."));

    public void DiscardFoundAtLogin() {
        var data = Current;
        if (data == null) return;
        data.FoundAtLogin = null;
        data.FoundAtLoginTime = null;
        config.Save();
    }

    private void Edit(Func<CharacterData, (StoredMacro[] Set, string Message)?> choose) {
        var data = Current;
        if (data == null || !CanEditSets(data) || WhyWait() != null || !IsReady(out var contentId)) return;
        var choice = choose(data);
        if (choice == null) return;

        try {
            var current = GameMacros.Read();
            MakeBackupsOnce(contentId);
            Apply(choice.Value.Set, current);
            data.Sets[data.LoadedJob] = choice.Value.Set;
            config.Save();
            Status = choice.Value.Message;
        } catch (Exception ex) {
            Stop("Changing macros failed", ex);
        }
    }

    /// <summary>Stores edits made in the game's macro window into the current job's set. Only reads the game.</summary>
    public void SaveCurrent() {
        var data = Current;
        if (data == null || !CanEditSets(data)) return;
        try {
            var current = GameMacros.Read();
            if (BelongsToOtherJob(data, current)) return;
            data.Sets[data.LoadedJob] = current;
            config.Save();
        } catch (Exception ex) {
            Plugin.Log.Warning(ex, "Could not read the game's macros to save them.");
        }
    }

    /// <summary>Writes a set, then checks the game holds exactly that. If not, puts the previous macros back.</summary>
    private static void Apply(StoredMacro[] set, StoredMacro[] previous) {
        GameMacros.Write(set);
        if (!SameSet(GameMacros.Read(), set)) {
            GameMacros.Write(previous);
            GameMacros.MarkChanged();
            throw new InvalidOperationException("The macros read back from the game did not match what was written. The previous macros were put back.");
        }

        GameMacros.MarkChanged();
    }

    private void MakeBackupsOnce(ulong contentId) {
        if (backedUp.Contains(contentId)) return;
        Backups.Make(contentId);
        backedUp.Add(contentId);
    }

    private void Stop(string what, Exception ex) {
        StopReason = $"{what}: {ex.Message}";
        Plugin.Log.Error(ex, what);
        Plugin.Chat.PrintError($"[More Macros] {what}, so it has stopped swapping macros. Open /moremacros for details.");
    }

    private static bool IsReady(out ulong contentId) {
        contentId = 0;
        if (!Plugin.ClientState.IsLoggedIn || !Plugin.PlayerState.IsLoaded) return false;
        contentId = Plugin.PlayerState.ContentId;
        return GameMacros.IsLoadedFor(contentId);
    }

    private static bool BelongsToOtherJob(CharacterData data, StoredMacro[] current) {
        if (data.Sets.TryGetValue(data.LoadedJob, out var loaded) && SameSet(loaded, current)) return false;
        foreach (var (job, set) in data.Sets) {
            if (job != data.LoadedJob && SameSet(set, current)) {
                Plugin.Log.Warning($"Macro slots match {Jobs.Name(job)}'s set, not {Jobs.Name(data.LoadedJob)}'s; not saving them over {Jobs.Name(data.LoadedJob)}.");
                return true;
            }
        }

        return false;
    }

    private static bool SameSet(StoredMacro[] a, StoredMacro[] b) {
        if (a.Length != b.Length) return false;
        for (var i = 0; i < a.Length; i++) {
            var x = a[i];
            var y = b[i];
            if (x.IconId != y.IconId || x.MacroIconRowId != y.MacroIconRowId) return false;
            if (!x.Name.AsSpan().SequenceEqual(y.Name) || x.Lines.Length != y.Lines.Length) return false;
            for (var l = 0; l < x.Lines.Length; l++) {
                if (!x.Lines[l].AsSpan().SequenceEqual(y.Lines[l])) return false;
            }
        }

        return true;
    }

    public static int CountUsed(StoredMacro[] set) => Array.FindAll(set, m => !m.IsEmpty).Length;

    private static StoredMacro[] Clone(StoredMacro[] set) =>
        Array.ConvertAll(set, m => new StoredMacro {
            IconId = m.IconId,
            MacroIconRowId = m.MacroIconRowId,
            Name = (byte[])m.Name.Clone(),
            Lines = Array.ConvertAll(m.Lines, l => (byte[])l.Clone()),
        });
}
