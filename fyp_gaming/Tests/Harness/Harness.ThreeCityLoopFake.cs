using System;
using System.IO;
using System.Linq;
using System.Threading;
using LuanShi.Engine;

// The host's FAKE loop script (FakeLoopReplies): stage- and seat-specific replies on three-cities-v1,
// with no provider and no HTTP. Proves the markers differ per seat and never cross into the other seat's prompt.
internal static partial class Harness
{
    private static void RunThreeCityLoopFake()
    {
        Section("[THREE-LOOP-FAKE] seat-specific THINK/CLOSE notes through the fake transport");
        var probe = new LlmRequest("sys", "{\"x\":{\"seat_id\":\"seat-1\",\"season\":7,\"phase\":\"p\"},\"o\":{\"owner_seat_id\":\"seat-0\"}} TURN STAGE: THINK", 10, 10);
        Check(FakeLoopReplies.SeatOf(probe) == "seat-1" && FakeLoopReplies.SeasonOf(probe) == "7"
              && FakeLoopReplies.StageOf(probe) == "think",
            "the script reads the acting seat and season from the observation, not from a later owner_seat_id");

        string dir = LlmTempDir("three-loop-fake");
        try
        {
            var engine = new GameEngine(12345, "three-loop-fake", BalanceProfile.Standard);
            engine.State.Map = DemoMapWithAllNeighborArrays();
            CompactScenario.ThreeCities.Apply(engine);
            engine.BeginSeason();
            string cfgPath = Path.Combine(dir, "llm.test.json");
            File.WriteAllText(cfgPath, "{\"provider\":\"deepseek\",\"model\":\"deepseek-flash\",\"api_key\":\"" + LlmFakeKey
                + "\",\"json_mode\":true,\"reasoning_effort\":\"low\",\"max_total_requests\":60,\"max_requests_per_turn\":8,"
                + "\"max_actions_per_turn\":5,\"max_invalid_per_turn\":3,\"max_turn_seconds\":900,\"max_session_seconds\":10800,"
                + "\"enable_attack\":true,\"enable_research\":true,\"enable_garrison_conversion\":true,\"enable_action_reference\":true,"
                + "\"enable_unit_types\":true,\"enable_diplomacy\":true,\"require_visible_march_routes\":true,\"spatial_level\":\"rich\","
                + "\"enable_deliberation\":true,\"experiment_profile\":\"rich-deliberation-v1\",\"max_inquiries_per_turn\":4,"
                + "\"max_inquiries_per_session\":60,\"max_accepted_actions_per_session\":300,\"max_retained_inquiry_results\":4,"
                + "\"max_prompt_chars\":80000,\"max_session_input_tokens\":8000000,\"max_session_output_tokens\":4800000,"
                + "\"max_unknown_transport_requests\":3,\"enable_reflection_loop\":true}");
            LlmConfig cfg = LlmConfig.LoadFromFile(cfgPath);
            var fake = new FakeLlmTransport();
            var replies = new FakeLoopReplies(engine);
            for (int i = 0; i < 4; i++) replies.Enqueue(fake, FakeLoopReplies.SlotsPerSeatTurn);
            var recorder = new LlmRunRecorder(dir);
            var runner = new LlmTurnRunner(fake, cfg, recorder);
            var spectator = new SpectatorSession(engine, runner, 2, 12345, recorder);
            recorder.WriteReplayBootstrap(engine, 12345, cfg, "three-loop-fake", "spectator", 2);
            spectator.Start();
            for (int n = 0; spectator.State == SpectatorState.Running && n < 60000; n++) { spectator.Tick(); Thread.Sleep(1); }

            SpectatorSummary.Write(dir, spectator, cfg, fake, runner);
            var reqs = fake.Requests;
            string stages = string.Join(",", reqs.Select(r => FakeLoopReplies.StageOf(r)));
            Check(spectator.State == SpectatorState.Completed && reqs.Count == 16
                  && stages == "think,act,act,close,think,act,act,close,think,act,act,close,think,act,act,close",
                "both seats run THINK, ACT, ACT, CLOSE in each of two seasons (16 fake requests)");

            string records = LoopReadAll(dir);
            string[] markers = { "TN-seat-0-s1", "TN-seat-1-s1", "CN-seat-0-s1", "CN-seat-1-s1",
                                 "TN-seat-0-s2", "TN-seat-1-s2", "CN-seat-0-s2", "CN-seat-1-s2" };
            Check(markers.All(m => records.Contains(m)),
                "each seat writes its own distinct THINK and CLOSE marker in every season");

            bool noLeak = reqs.All(r =>
            {
                string seat = FakeLoopReplies.SeatOf(r);
                string other = seat == "seat-0" ? "seat-1" : "seat-0";
                string text = (r.User ?? "") + (r.System ?? "");
                return seat != "" && !text.Contains("N-" + other + "-s");
            });
            bool ownCarried = reqs.Skip(1).Any(r => (r.User ?? "").Contains("TN-" + FakeLoopReplies.SeatOf(r) + "-s1"));
            Check(noLeak && ownCarried,
                "a seat's prompts carry its own markers and never the other seat's");

            var opened = ReplayCatalog.Open(runner.RunId, new[] { dir }, DemoMapWithAllNeighborArrays());
            if (opened.Ok) opened.Session.RunToCompletion();
            Check(opened.Ok && opened.Session.IsCompleted && !opened.Session.HasDivergence
                  && opened.Session.ObservationHashesMatched == 16 && opened.Session.ActionOutcomeMismatches == 0,
                "the fake loop recording replays: 16/16 observations match, no outcome mismatch");
        }
        finally { LlmDelete(dir); }
    }
}
