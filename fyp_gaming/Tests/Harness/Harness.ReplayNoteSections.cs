using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using LuanShi.Engine;

internal static partial class Harness
{
    private static void RnsCheck(bool ok, string name) => Check(ok, "[NOTE-PARTS] " + name);

    private static string StripSpace(string s) => Regex.Replace(s ?? "", @"\s+", "");

    private static void RunReplayNoteSections()
    {
        Section("[NOTE-PARTS] Model Memory note is split into labelled parts, plan first, nothing removed");

        // Wei's season-1 note from the short-win recording (run-20261130155425779-38a4f5e9, step 8).
        const string weiNote =
            "Season 1 Spring end, Wei (seat-0), 0 CP. Luoyang (city-wei, 6,8): pop 10000, food 500, gold 300. "
            + "Armies: Wei Vanguard army-wei-1 (2000 infantry) at 10,9; Wei Main Host army-wei-2 (2000 infantry) at 12,8 "
            + "— both already marched this season (0 marches left). KEY: neutral Wancheng (city-neutral-east) at 13,8, "
            + "pop 6000, garrison 300 infantry — currently VISIBLE and adjacent (1 hex E) to army-wei-2. "
            + "Plan next turn (Season 2, +5 CP): FIRST march army-wei-2 east into 13,8 to capture Wancheng "
            + "(march into neutral city captures it; 300 defender vs 2000 troops, likely fine). Also army-wei-1 can march E/SE "
            + "toward center. Then spend remaining CP on reclaim at Luoyang. RESEARCH: rejected agri 1 last turn — needs 20 "
            + "points, had 15. Avoid recruit for now. Untested: whether capturing Wancheng adds its pop to me. "
            + "Unknown: Shu's location/forces.";

        IReadOnlyList<ReplayNoteSection> parts = ReplayNoteSections.Split(weiNote);
        RnsCheck(parts != null && parts.Count >= 4, "a note with a plan label is split into several parts");
        RnsCheck(parts != null && parts[0].Kind == ReplayNoteSectionKind.Plan, "the plan part is shown first");
        RnsCheck(parts != null && parts[0].Text.StartsWith("Plan next turn (Season 2, +5 CP):")
                 && parts[0].Text.Contains("capture Wancheng") && !parts[0].Text.Contains("RESEARCH:"),
            "the plan part holds the Wancheng capture and stops at the next label");
        RnsCheck(parts != null && parts.Any(p => p.Kind == ReplayNoteSectionKind.Research && p.Text.StartsWith("RESEARCH:")),
            "RESEARCH becomes its own part");
        RnsCheck(parts != null && parts.Any(p => p.Kind == ReplayNoteSectionKind.Situation && p.Text.Contains("KEY: neutral Wancheng")),
            "the situation part keeps the KEY sentence");
        RnsCheck(parts != null && parts.Any(p => p.Kind == ReplayNoteSectionKind.Unknowns && p.Text.StartsWith("Untested:")),
            "Untested is shown with the unknowns");
        string rejoined = "";
        if (parts != null) foreach (ReplayNoteSection p in parts) rejoined += p.Text;
        RnsCheck(StripSpace(rejoined).Length == StripSpace(weiNote).Length
                 && StripSpace(rejoined).Length > 0,
            "the parts hold every character of the recorded note (only whitespace between parts differs)");
        RnsCheck(parts != null && (new HashSet<char>(StripSpace(rejoined)).SetEquals(StripSpace(weiNote))),
            "no text is added or reworded");

        // Other labels used in the recordings.
        IReadOnlyList<ReplayNoteSection> thinkAct = ReplayNoteSections.Split(
            "Season 2 Summer start (THINK). Armies: Vanguard at 16,8. Plan this ACT: reclaim Chengdu again, research agri level 1. "
            + "Milestone: own a second city before autumn. Unknowns: where the other neutral cities are.");
        RnsCheck(thinkAct != null && thinkAct[0].Kind == ReplayNoteSectionKind.Plan && thinkAct[0].Text.StartsWith("Plan this ACT:")
                 && thinkAct[1].Kind == ReplayNoteSectionKind.Goal && thinkAct[1].Text.StartsWith("Milestone:"),
            "'Plan this ACT' and 'Milestone' are recognised");

        IReadOnlyList<ReplayNoteSection> upper = ReplayNoteSections.Split(
            "S5 Spring. WHAT CHANGED: winter resolved. PLAN THIS TURN (5 CP): 1) reclaim Wancheng 45->60%; 2) march wei-1 east. "
            + "NEXT MILESTONE: locate and capture a neutral city. Unknowns: terrain east of x=19.");
        RnsCheck(upper != null && upper[0].Kind == ReplayNoteSectionKind.Plan && upper[0].Text.StartsWith("PLAN THIS TURN (5 CP):")
                 && upper[1].Kind == ReplayNoteSectionKind.Goal,
            "upper-case 'PLAN THIS TURN (5 CP)' and 'NEXT MILESTONE' are recognised");

        // Fall back to the plain text when there is no plan label, or nothing to split.
        RnsCheck(ReplayNoteSections.Split("Season 3. Luoyang food 40. Armies at 10,9 and 12,8. Unknowns: where Shu is.") == null,
            "a note without a plan label is left as plain text");
        RnsCheck(ReplayNoteSections.Split("") == null && ReplayNoteSections.Split(null) == null && ReplayNoteSections.Split("   ") == null,
            "an empty note is left alone");
        RnsCheck(ReplayNoteSections.Split("We plan to capture Wancheng: it is adjacent.") == null,
            "'plan' in the middle of a sentence is not a label");
    }
}
