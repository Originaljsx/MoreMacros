using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;

namespace MoreMacros;

internal sealed class MainWindow : Window {
    private static readonly Vector4 Warning = new(1, 0.8f, 0.3f, 1);
    private static readonly Vector4 Error = new(1, 0.4f, 0.4f, 1);

    private readonly Plugin plugin;

    public MainWindow(Plugin plugin) : base("More Macros##MoreMacrosMain") {
        this.plugin = plugin;
        Size = new Vector2(440, 440);
        SizeCondition = ImGuiCond.FirstUseEver;
    }

    public override void Draw() {
        var config = plugin.Config;
        var sets = plugin.Sets;

        var enabled = config.Enabled;
        if (ImGui.Checkbox("Separate Individual macros for each job", ref enabled)) {
            config.Enabled = enabled;
            config.Save();
        }

        ImGui.TextWrapped(
            "Each job gets its own 100 Individual macros, swapped in when you change job. " +
            "Edit them in the game's own macro window. Shared macros are not touched.");

        if (sets.StopReason != null) {
            ImGui.Separator();
            ImGui.TextColored(Error, "Stopped. Your macros are not being swapped.");
            ImGui.TextWrapped(sets.StopReason);
            ImGui.TextWrapped($"Backups: {Backups.Folder}");
            if (ImGui.Button("Try again")) sets.TryAgain();
        }

        ImGui.Separator();

        var data = sets.Current;
        if (data == null) {
            ImGui.TextDisabled("Log in to a character to see its macro sets.");
            return;
        }

        ImGui.TextUnformatted(data.LoadedJob == 0
            ? "No set loaded yet. It loads a couple of seconds after login."
            : $"Loaded set: {Jobs.Name(data.LoadedJob)}");
        if (CharacterSync.SyncedMain() != 0) {
            var main = data.CharacterName.Length > 0 ? data.CharacterName : "the main character";
            ImGui.TextDisabled($"Character Sync is syncing macros, so all characters share {main}'s sets.");
        }

        if (sets.Status.Length > 0) ImGui.TextDisabled(sets.Status);

        // Keep the list current with edits made in the game's macro window. This only reads the game.
        if (ImGui.IsWindowAppearing()) sets.SaveCurrent();

        var wait = MacroSets.WhyWait();
        var blocked = wait != null || !sets.CanEditSets(data);
        if (wait != null) {
            ImGui.TextColored(Warning, $"Copy and restore are off: {wait}");
        } else if (!sets.CanEditSets(data)) {
            ImGui.TextColored(Warning, "Copy and restore are off until your current job's set is loaded on this character.");
        }

        ImGui.Spacing();
        var ctrl = ImGui.GetIO().KeyCtrl;
        if (ImGui.BeginTable("##sets", 3, ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerH)) {
            ImGui.TableSetupColumn("Job");
            ImGui.TableSetupColumn("Macros");
            ImGui.TableSetupColumn("##actions", ImGuiTableColumnFlags.WidthFixed);
            ImGui.TableHeadersRow();

            foreach (var (job, set) in data.Sets.OrderBy(s => Jobs.Name(s.Key)).ToList()) {
                ImGui.TableNextRow();
                ImGui.TableNextColumn();
                ImGui.TextUnformatted(job == data.LoadedJob ? $"{Jobs.Name(job)} (current)" : Jobs.Name(job));
                ImGui.TableNextColumn();
                ImGui.TextUnformatted($"{MacroSets.CountUsed(set)} / {GameMacros.Slots}");
                ImGui.TableNextColumn();
                if (job == data.LoadedJob) continue;

                ImGui.BeginDisabled(!ctrl || blocked);
                if (ImGui.SmallButton($"Copy to current##{job}")) sets.CopyFrom(job);
                ImGui.EndDisabled();
                if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) {
                    ImGui.SetTooltip($"Hold Ctrl and click to replace {Jobs.Name(data.LoadedJob)}'s macros with {Jobs.Name(job)}'s.");
                }
            }

            ImGui.EndTable();
        }

        if (data.FoundAtLogin != null) {
            ImGui.Spacing();
            ImGui.TextColored(Warning, $"Macros found at login that didn't match the saved ones ({data.FoundAtLoginTime:g}, {MacroSets.CountUsed(data.FoundAtLogin)} used).");
            ImGui.TextWrapped("For example edits made while the plugin was off. They were not saved over any job.");
            ImGui.BeginDisabled(!ctrl || blocked);
            if (ImGui.Button("Use them for current job")) sets.UseFoundAtLogin();
            ImGui.EndDisabled();
            if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) {
                ImGui.SetTooltip($"Hold Ctrl and click to replace {Jobs.Name(data.LoadedJob)}'s macros with the ones found at login.");
            }

            ImGui.SameLine();
            ImGui.BeginDisabled(!ctrl);
            if (ImGui.Button("Discard")) sets.DiscardFoundAtLogin();
            ImGui.EndDisabled();
            if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) ImGui.SetTooltip("Hold Ctrl and click to forget them.");
        }

        ImGui.Spacing();
        ImGui.BeginDisabled(!ctrl || blocked || data.OriginalBackup == null);
        if (ImGui.Button("Restore original macros to current job")) sets.RestoreOriginal();
        ImGui.EndDisabled();
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) {
            ImGui.SetTooltip("Hold Ctrl and click to put back the Individual macros you had before installing More Macros.");
        }

        ImGui.Spacing();
        ImGui.TextDisabled($"A copy of MACRO.DAT is saved before the first change each session, in {Backups.Folder}");
    }
}
