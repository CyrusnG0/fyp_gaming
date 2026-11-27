using System;
using System.IO;
using System.Linq;
using LuanShi.Engine;

// [PR7-S3] Opt-in diversified march options (diversified_march_options, default off).
// Default behaviour must stay byte-identical; when on, every advertised cell must be legal, in the seat's
// sight, priced as the engine prices it, captures-first, and carry no unseen information.

internal static partial class Harness
{
    private static void RunLlmMarchOptions()
    {
        Section("[PR7-S3] opt-in diversified march options: legality, fog, identity");
        const string seat = "seat-shu";

        LlmConfig off = new LlmConfig { Provider = "fake" };
        LlmConfig on = new LlmConfig { Provider = "fake", DiversifiedMarchOptions = true };
        Check(!off.DiversifiedMarchOptions && !off.Redacted().Contains("march_options"),
            "default: the option is off and absent from the redacted config text");
        Check(on.Redacted().Contains("march_options=diversified"),
            "opt-in is visible in the redacted config text");

        GameEngine e = SpatialDemoWorld(701, true);
        var hostOff = new SingleLlmTurnHost(e, off, seat, null, null, null);
        var hostOn = new SingleLlmTurnHost(e, on, seat, null, null, null);
        string legacyText = PromptBuilder.MovementOptionsText(MovementPlanner.Build(e, seat));
        string divText = PromptBuilder.MovementOptionsText(
            MovementPlanner.BuildDiversified(e, seat, MovementPlanner.DefaultMaxOptionsPerArmy, null, null));
        Check(PromptBuilder.MovementOptionsText(hostOff.PlanMovement()) == legacyText,
            "SingleLlmTurnHost default: advertised options are exactly the legacy cheapest-first set");
        Check(PromptBuilder.MovementOptionsText(hostOn.PlanMovement()) == divText && divText != legacyText,
            "SingleLlmTurnHost opt-in: advertised options are the diversified set (and differ from legacy)");

        // Legal, in sight, engine-priced, captures first, farther than the legacy cells.
        MovementView view = hostOn.PlanMovement();
        bool legal = true, sighted = true, priced = true, captureFirst = true, farther = false;
        foreach (ArmyMovePlan plan in view.Armies)
        {
            MovementView legacyView = MovementPlanner.Build(e, seat);
            int legacyMax = legacyView.Armies.First(a => a.ArmyId == plan.ArmyId).Options.Max(o => o.PathCost);
            if (plan.Options.Count > 0 && plan.Options.Max(o => o.PathCost) > legacyMax) farther = true;
            bool sawMove = false;
            foreach (MoveOption o in plan.Options)
            {
                GameEngine c = SpatialDemoWorld(701, true);
                legal &= c.Submit(SpatialMarchCmd(seat, o.ArmyId, o.X, o.Z)).Ok;
                sighted &= e.InSight(seat, o.X, o.Z);
                ArmyState a = e.State.FindArmy(o.ArmyId);
                priced &= e.MarchPathCost(seat, a.X, a.Z, o.X, o.Z, plan.Budget) == o.PathCost;
                if (o.Kind == "move") sawMove = true;
                else if (sawMove) captureFirst = false;
            }
        }
        Check(legal && sighted && priced && captureFirst && farther,
            "every opt-in option is accepted by the engine, in sight, priced by the engine, captures-first, and reaches farther");
        Check(!divText.Contains("seat-wei") && !divText.Contains("army-wei") && !divText.Contains("city-wei"),
            "the opt-in options name no unseen enemy seat, army or city");

        // With the engine's visible-route rule on, opt-in cells are still all legal.
        var visible = new LlmConfig { Provider = "fake", DiversifiedMarchOptions = true, RequireVisibleMarchRoutes = true };
        bool visibleLegal = true;
        GameEngine ve = SpatialDemoWorld(701, true);
        var vh = new SingleLlmTurnHost(ve, visible, seat, null, null, null);
        foreach (ArmyMovePlan plan in vh.PlanMovement().Armies)
            foreach (MoveOption o in plan.Options)
            {
                GameEngine c = SpatialDemoWorld(701, true);
                c.State.RequireVisibleMarchRoutes = true;
                visibleLegal &= c.Submit(SpatialMarchCmd(seat, o.ArmyId, o.X, o.Z)).Ok;
            }
        Check(visibleLegal, "with visible routes enforced, every opt-in option is accepted by the engine");

        // Walls force fog routes: the diversified set may list fewer cells but never an illegal or unseen one.
        GameEngine we = SpatialDemoWorld(701, true);
        Func<GameEngine> makeWalled = () =>
        {
            GameEngine w = SpatialDemoWorld(701, true);
            for (int z = 3; z <= 7; z++) w.State.Map.Walkable[w.State.Map.Index(5, z + 4)] = false;
            return w;
        };
        we = makeWalled();
        bool wallLegal = true, wallSight = true;
        foreach (ArmyMovePlan plan in new SingleLlmTurnHost(we, on, "seat-wei", null, null, null).PlanMovement().Armies)
            foreach (MoveOption o in plan.Options)
            {
                wallLegal &= makeWalled().Submit(SpatialMarchCmd("seat-wei", o.ArmyId, o.X, o.Z)).Ok;
                wallSight &= we.InSight("seat-wei", o.X, o.Z);
            }
        Check(wallLegal && wallSight, "with fog-only routes present, opt-in options stay legal and in sight");

        // SpectatorSession host: same default/opt-in contract through the real session and fake provider.
        string offPrompt = SpectatorFirstPrompt(off, out string firstSeat);
        string onPrompt = SpectatorFirstPrompt(on, out _);
        GameEngine se = SpatialDemoWorld(701, true);
        string sLegacy = PromptBuilder.MovementOptionsText(MovementPlanner.Build(se, firstSeat));
        string sDiv = PromptBuilder.MovementOptionsText(MovementPlanner.BuildDiversified(se, firstSeat,
            MovementPlanner.DefaultMaxOptionsPerArmy, null, null));
        Check(offPrompt.Contains(sLegacy) && !onPrompt.Contains(sLegacy) && onPrompt.Contains(sDiv),
            "SpectatorSession: default lists the legacy set, opt-in lists the diversified set");
        Check(PromptBuilder.SchemaHashFor(true) == PromptBuilder.CombinedSchemaHashFor(true, false, null,
                false, false, false, false, false, false),
            "the system prompt (version and schema hash) is untouched by the option");

        // Provenance: the run record names the option only when it is on.
        string dir = LlmTempDir("march");
        try
        {
            foreach (bool enabled in new[] { false, true })
            {
                string runDir = Path.Combine(dir, enabled ? "on" : "off");
                Directory.CreateDirectory(runDir);
                var cfg = new LlmConfig { Provider = "fake", DiversifiedMarchOptions = enabled };
                var fake = new FakeLlmTransport();
                fake.EnqueueSuccess("{\"type\":\"end_turn\"}");
                var runner = new LlmTurnRunner(fake, cfg, new LlmRunRecorder(runDir));
                var host = new LlmHarnessHost(LlmEngine(), "seat-a");
                runner.Begin(host, host.Token, "seat-a", 5);
                LlmDrain(runner);
                string line = File.ReadAllLines(Directory.GetFiles(runDir, "*.jsonl")[0])[0];
                Check(line.Contains("\"march_options\":\"diversified\"") == enabled,
                    "run record " + (enabled ? "names" : "omits") + " march_options when " + (enabled ? "on" : "off"));
            }
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch (Exception) { }
        }
    }

    private static string SpectatorFirstPrompt(LlmConfig config, out string firstSeat)
    {
        GameEngine engine = SpatialDemoWorld(701, true);
        var fake = new FakeLlmTransport();
        fake.EnqueueSuccess("{\"type\":\"end_turn\"}", inputTokens: 100, outputTokens: 10);
        fake.EnqueueSuccess("{\"type\":\"end_turn\"}", inputTokens: 100, outputTokens: 10);
        var runner = new LlmTurnRunner(fake, config, null, null, new MemoryLlmStrategicNoteStore());
        var session = new SpectatorSession(engine, runner, 1, 701);
        session.Start();
        firstSeat = session.ActiveSeatId;
        SpectatorDrain(session);
        return fake.Requests.Count > 0 ? fake.Requests[0].User : "";
    }
}
