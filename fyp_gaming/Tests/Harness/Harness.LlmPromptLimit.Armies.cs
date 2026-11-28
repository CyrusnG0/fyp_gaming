using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using LuanShi.Engine;

// [PROMPT-LIMIT-ARMIES] The army-trimming boundary of the bounded movement section, through the real
// runner. When army trimming keeps only the first N armies, a leading army with no offered destinations
// must not leave the prompt without any destination: the rendered text must list a destination the host
// really offered, or dispatch must fail closed. And a match in which no army has any destination must
// not fail on that account.
internal static partial class Harness
{
    private sealed class ArmyBoundaryRun
    {
        public LongMatchResult Run;
        public MovementView Offered;       // what the host offered seat-0 at its first request
        public string Outcome;             // closed | ok | bad:<why>
        public bool ArmiesTrimmed;         // the prompt itself says armies were left out
    }

    private static void BlockLeadingSeat0Armies(GameEngine engine, int count)
    {
        foreach (ArmyState army in engine.State.Armies
                     .Where(a => a.OwnerSeatId == "seat-0")
                     .OrderBy(a => a.Id, StringComparer.Ordinal).Take(count))
        {
            army.MarchedThisSeason = true;
            army.MarchCountThisSeason = 99;
        }
    }

    /// <summary>Every (army, x, z) destination the rendered movement section lists.</summary>
    private static List<(string Army, int X, int Z)> RenderedDestinations(string user)
    {
        var found = new List<(string, int, int)>();
        string section = MovementSectionOf(user);
        string army = null;
        foreach (string line in section.Split((char)10))
        {
            Match head = Regex.Match(line, "^- army_id=(\\S+)");
            if (head.Success) { army = head.Groups[1].Value; continue; }
            if (!line.StartsWith("  options:", StringComparison.Ordinal)) continue;
            foreach (Match m in Regex.Matches(line, "(\\d+),(\\d+) cost=\\d+"))
                found.Add((army, int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value)));
        }
        return found;
    }

    private static int OfferedCount(MovementView view)
        => view?.Armies == null ? 0 : view.Armies.Sum(a => a?.Options == null ? 0 : a.Options.Count);

    private static ArmyBoundaryRun RunArmyBoundary(string extraConfig, int armies, int blockedLead, bool spatialOff,
        bool blockAll = false)
    {
        var result = new ArmyBoundaryRun();
        LongMatchSpatialOff = spatialOff;
        LongMatchEndTurnOnly = true;
        LongMatchEngineHook = (engine, cfg) =>
        {
            BlockLeadingSeat0Armies(engine, blockAll ? int.MaxValue : blockedLead);
            result.Offered = MovementPlanner.BuildDiversified(engine, "seat-0", MovementPlanner.DefaultMaxOptionsPerArmy,
                null, cfg.SpatialContext);
        };
        try { result.Run = RunLongMatch(extraConfig, 1, armies, 14); }
        finally { LongMatchSpatialOff = false; LongMatchEndTurnOnly = false; LongMatchEngineHook = null; }

        LongMatchResult r = result.Run;
        string user = r.Fake.Users.FirstOrDefault(u => GrowthTransport.SeatOf(u) == "seat-0");
        if (user == null)
        {
            // Seat-0 sent nothing: that is only acceptable if its own turn failed closed on size.
            SpectatorTurnRecord turn = r.Session.TurnRecords.FirstOrDefault(t => t.SeatId == "seat-0");
            string said = turn == null ? "" : (turn.EndedBy + " " + turn.LastResult + " " + r.Session.StopReason);
            result.Outcome = said.Contains("too large", StringComparison.OrdinalIgnoreCase)
                ? "closed" : "bad:seat-0 sent nothing and did not fail closed (" + said.Trim() + ")";
            return result;
        }
        result.ArmiesTrimmed = user.Contains("more armies]", StringComparison.Ordinal);
        List<(string Army, int X, int Z)> listed = RenderedDestinations(user);
        if (OfferedCount(result.Offered) == 0)
        {
            result.Outcome = listed.Count == 0 ? "ok" : "bad:destinations listed that the host never offered";
            return result;
        }
        if (listed.Count == 0) { result.Outcome = "bad:prompt lists no destination although the host offered some"; return result; }
        foreach (var d in listed)
        {
            ArmyMovePlan plan = result.Offered.Armies.FirstOrDefault(a => a.ArmyId == d.Army);
            if (plan == null || plan.Options == null || !plan.Options.Any(o => o.X == d.X && o.Z == d.Z))
            { result.Outcome = "bad:listed destination " + d.Army + " " + d.X + "," + d.Z + " was not host-offered"; return result; }
        }
        result.Outcome = "ok";
        return result;
    }

    private static void RunPromptLimitArmyBoundary()
    {
        Section("[PROMPT-LIMIT-ARMIES] army trimming with leading armies that offer no destination");
        foreach (bool spatialOff in new[] { false, true })
        {
            string path = spatialOff ? "non-spatial final-budget" : "spatial final-budget";
            int bad = 0, closed = 0, ok = 0, trimmedOk = 0, runs = 0;
            string firstBad = null;
            IEnumerable<int> sweep = spatialOff
                ? Enumerable.Range(0, 30).Select(i => 20 + 6 * i)                       // armies per seat
                : Enumerable.Range(0, 60).Select(i => 36000 - 250 * i);               // spatial limit
            foreach (int v in sweep)
            {
                ArmyBoundaryRun a = spatialOff
                    ? RunArmyBoundary("", v, 4, true)
                    : RunArmyBoundary("\"spatial_provider_char_limit\":" + v, 12, 5, false);
                runs++;
                if (a.Outcome.StartsWith("bad", StringComparison.Ordinal)) { bad++; firstBad = firstBad ?? (v + ": " + a.Outcome); }
                else if (a.Outcome == "closed") closed++;
                else { ok++; if (a.ArmiesTrimmed) trimmedOk++; }
            }
            Check(bad == 0 && trimmedOk > 0 && ok > 0 && (spatialOff || closed > 0),
                "[PROMPT-LIMIT-ARMIES] " + path + ": over " + runs + " runs every prompt lists a host-offered destination or fails closed ("
                + ok + " ok of which " + trimmedOk + " with armies left out, " + closed + " closed, " + bad + " bad"
                + (firstBad == null ? "" : "; first: " + firstBad) + ")");
        }

        // No army has any offered destination: nothing to keep, so the prompt must not fail on that account.
        foreach (bool spatialOff in new[] { false, true })
        {
            string path = spatialOff ? "non-spatial" : "spatial";
            ArmyBoundaryRun none = RunArmyBoundary(spatialOff ? "" : "\"spatial_provider_char_limit\":40000", 12, 0, spatialOff, true);
            // The same match with destinations needs more room: the no-destination match must complete at
            // every ceiling where the with-destination match does, and at least one ceiling below it.
            int lo = 21000, hi = 40000;
            int FirstOk(bool blockedAll)
            {
                int a = lo, b = hi;
                while (a < b)
                {
                    int mid = a + (b - a) / 2;
                    ArmyBoundaryRun t = RunArmyBoundary("\"spatial_provider_char_limit\":" + mid, 12, 0, false, blockedAll);
                    if (t.Outcome == "ok") b = mid; else a = mid + 1;
                }
                return a;
            }
            if (spatialOff)
            {
                Check(none.Outcome == "ok" && none.Run.Session.State == SpectatorState.Completed && OfferedCount(none.Offered) == 0,
                    "[PROMPT-LIMIT-ARMIES] " + path + ": with no offered destination the match completes (" + none.Outcome + ")");
                continue;
            }
            int withDest = FirstOk(false), withoutDest = FirstOk(true);
            ArmyBoundaryRun atNone = RunArmyBoundary("\"spatial_provider_char_limit\":" + withoutDest, 12, 0, false, true);
            ArmyBoundaryRun belowNone = RunArmyBoundary("\"spatial_provider_char_limit\":" + (withoutDest - 1), 12, 0, false, true);
            Check(none.Outcome == "ok" && OfferedCount(none.Offered) == 0 && withoutDest <= withDest
                  && atNone.Outcome == "ok" && belowNone.Outcome == "closed",
                "[PROMPT-LIMIT-ARMIES] " + path + ": with no offered destination the match completes down to " + withoutDest
                + " (with destinations " + withDest + ") and only fails closed below that");
        }

        RunArmyBoundaryBuilder(true);
        RunArmyBoundaryBuilder(false);
    }

    /// <summary>
    /// The builder alone, swept from "everything fits" down to far below the floor, with the first four of
    /// eight armies offering nothing. Every prompt, including those over the ceiling that the runner would
    /// refuse, must still list a destination the host offered, taken from a later army.
    /// </summary>
    private static void RunArmyBoundaryBuilder(bool spatial)
    {
        GameEngine engine = BuildLateGameEngine(8);
        BlockLeadingSeat0Armies(engine, 4);
        Observation obs = engine.Observe("seat-0");
        var spatialOptions = new SpatialContextOptions { Level = SpatialDetailLevel.Rich };
        MovementView movement = spatial
            ? MovementPlanner.BuildDiversified(engine, "seat-0", MovementPlanner.DefaultMaxOptionsPerArmy, null, spatialOptions)
            : MovementPlanner.Build(engine, "seat-0");
        List<ActionOption> options = ActionCatalogue.Build(obs);
        var memories = new List<LlmMemory>();
        for (int i = 0; i < 14; i++)
            memories.Add(new LlmMemory { Id = "m" + i, Type = LlmMemoryType.Fact, Content = "M" + i + "x " + new string('m', 260) });
        const int sys = 20000;
        string Build(int limit) => PromptBuilder.UserPromptWithFinalBudget(obs, options, new List<string> { "H0x ok" }, 5, 5,
            movement, spatial ? movement.SpatialContext : null, spatial ? spatialOptions : null, limit, "v", sys, 0,
            memories, null, null, false, null, null, null, out _);

        List<string> blocked = movement.Armies.Where(a => a.Options == null || a.Options.Count == 0).Select(a => a.ArmyId).ToList();
        string full = Build(int.MaxValue / 2);
        int bad = 0, trimmed = 0, fromLaterArmy = 0, overLimit = 0, fits = 0;
        for (int limit = sys + full.Length; limit >= sys + 2500; limit -= 40)
        {
            string p = Build(limit);
            List<(string Army, int X, int Z)> listed = RenderedDestinations(p);
            bool offered = listed.Count > 0 && listed.All(d =>
                movement.Armies.First(a => a.ArmyId == d.Army).Options.Any(o => o.X == d.X && o.Z == d.Z));
            if (!offered) bad++;
            if (p.Contains("more armies]", StringComparison.Ordinal))
            {
                trimmed++;
                if (listed.Count > 0 && listed.All(d => !blocked.Contains(d.Army))) fromLaterArmy++;
            }
            if (sys + p.Length > limit) overLimit++; else fits++;
        }
        Check(bad == 0 && blocked.Count == 4 && trimmed > 0 && fromLaterArmy == trimmed && overLimit > 0 && fits > 0,
            "[PROMPT-LIMIT-ARMIES] builder, " + (spatial ? "spatial" : "non-spatial") + ": with four leading armies offering nothing, every prompt lists a host-offered destination ("
            + trimmed + " with armies left out, all from a later army; " + overLimit + " over the ceiling so the runner fails closed; "
            + fits + " fit; " + bad + " bad)");
    }
}
