using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using LuanShi.Engine;

// [PROMPT-LIMIT] Effective prompt ceilings through the real config loader, the real spectator session
// and the real turn runner, with a fake provider and a growing late-game context (many armies, a long
// event log, durable memory). Reproduces run-20261128140423144-14ee9ce5: max_prompt_chars/80000 was
// set without the rich profile, so the standard 40000 ceiling applied and legal movement was cut.
internal static partial class Harness
{
    private sealed class GrowthTransport : ILlmTransport
    {
        private readonly object _gate = new object();
        public readonly List<int> Totals = new List<int>();
        public readonly List<string> Users = new List<string>();
        public readonly List<string> Systems = new List<string>();
        private readonly Dictionary<string, int> _turnCalls = new Dictionary<string, int>();
        public string Provider => "fake";
        public string Model => "fake-growth";

        public System.Threading.Tasks.Task<LlmResponse> SendAsync(LlmRequest req, CancellationToken ct)
        {
            string reply;
            lock (_gate)
            {
                Totals.Add((req.System?.Length ?? 0) + (req.User?.Length ?? 0));
                Users.Add(req.User ?? "");
                Systems.Add(req.System ?? "");
                string seat = SeatOf(req.User);
                string turn = seat + "|" + SeasonOf(req.User);
                _turnCalls.TryGetValue(turn, out int n);
                _turnCalls[turn] = n + 1;
                reply = ReplyFor(seat, n);
            }
            int inTok = ((req.System?.Length ?? 0) + (req.User?.Length ?? 0)) / 4 + 10;
            return System.Threading.Tasks.Task.FromResult(
                LlmResponse.Success(reply, 5, inTok, reply.Length / 4 + 5, "g-" + Totals.Count, "stop",
                    null, inTok + reply.Length / 4 + 5, null, null, 200));
        }

        /// <summary>The acting seat: the observation's own first seat_id (other seats appear later).</summary>
        public static string SeatOf(string user)
        {
            int begin = user == null ? -1 : user.IndexOf("<<<BEGIN_UNTRUSTED_OBSERVATION_JSON>>>", StringComparison.Ordinal);
            int i = begin < 0 ? -1 : user.IndexOf("\"seat_id\":\"", begin, StringComparison.Ordinal);
            if (i < 0) return "seat-0";
            int j = i + 11, k = user.IndexOf('"', j);
            return k < 0 ? "seat-0" : user.Substring(j, k - j);
        }

        private static string SeasonOf(string user)
        {
            int i = user == null ? -1 : user.IndexOf("\"season\":", StringComparison.Ordinal);
            if (i < 0) return "?";
            int j = i + 9, k = j;
            while (k < user.Length && char.IsDigit(user[k])) k++;
            return user.Substring(j, k - j);
        }

        private string ReplyFor(string seat, int n)
        {
            string city = seat == "seat-0" ? "city-wei" : "city-shu";
            // Reasons are as long as a real model's (a few hundred characters), so history and durable
            // memory grow the way they did in the live match.
            int call = ++_replies;
            if (EndTurnOnly) return "{\"type\":\"end_turn\"}";
            if (NoteChars > 0 && seat == "seat-0" && !_noteSent)
            {
                _noteSent = true;
                return "{\"note\":\"" + new string('n', NoteChars) + "\"}";
            }
            if (Messages && n == 1)
                return "{\"type\":\"send_message\",\"target_id\":\"" + (seat == "seat-0" ? "seat-1" : "seat-0")
                    + "\",\"text\":\"Greetings " + call + ": I keep the peace on the river and ask that you do the same.\"}";
            string why = "Call " + call + ": I will " + (n % 5) + " step toward the long campaign because food and gold "
                + "are healthy, the garrison can spare men, and the neighbouring armies have not moved; this keeps "
                + "options open for the westward push while protecting the capital against a surprise assault "
                + "from the unseen frontier, and it keeps the harvest bonus rising towards its cap.";
            string[] plan =
            {
                "{\"type\":\"reclaim\",\"target_id\":\"" + city + "\",\"reason\":\"" + why + "\",\"summary\":\"Reclaim land at the capital " + call + "\"}",
                "{\"type\":\"train\",\"target_id\":\"" + city + "\",\"reason\":\"" + why + "\",\"summary\":\"Train the garrison " + call + "\"}",
                "{\"type\":\"fortify\",\"target_id\":\"" + city + "\",\"reason\":\"" + why + "\",\"summary\":\"Fortify the capital " + call + "\"}",
                "{\"type\":\"research\",\"args\":{\"line\":\"agri\"},\"reason\":\"" + why + "\",\"summary\":\"Research agriculture " + call + "\"}",
                "{\"type\":\"end_turn\",\"summary\":\"done\"}",
            };
            return plan[n % plan.Length];
        }

        private int _replies;
        private bool _noteSent;
        /// <summary>When positive, seat-0's first reply saves a private note of this many characters.</summary>
        public int NoteChars;
        /// <summary>When set, each seat sends one diplomatic message per turn.</summary>
        public bool Messages;
        /// <summary>When set, every reply ends the turn, so each seat sends exactly one request per season.</summary>
        public bool EndTurnOnly;
    }

    private static GameEngine BuildLateGameEngine(int armiesPerSeat)
    {
        GameEngine engine = new GameEngine(12345, "prompt-limit-game", BalanceProfile.FoodEasy);
        engine.State.Map = ReplaySession.BuildDefaultStaggeredHexMap(26, 17);
        engine.State.Factions.Add(new FactionState { SeatId = "seat-0", Name = "Wei", Controller = ControllerType.Llm, Prestige = 50, ResearchPoints = 25 });
        engine.State.Factions.Add(new FactionState { SeatId = "seat-1", Name = "Shu", Controller = ControllerType.Llm, Prestige = 50, ResearchPoints = 25 });
        engine.State.Cities.Add(new CityState { Id = "city-wei", Name = "Wei Capital", X = 3, Z = 8, OwnerSeatId = "seat-0", Population = 10000, Food = 3000, Gold = 900, Garrison = 5000 });
        engine.State.Cities.Add(new CityState { Id = "city-shu", Name = "Chengdu", X = 22, Z = 8, OwnerSeatId = "seat-1", Population = 10000, Food = 3000, Gold = 900, Garrison = 5000 });
        engine.State.Cities.Add(new CityState { Id = "city-south", Name = "Southern City", X = 12, Z = 2, OwnerSeatId = null, Population = 3000, Food = 200, Gold = 100 });
        engine.State.Cities.Add(new CityState { Id = "city-north", Name = "Northern City", X = 12, Z = 14, OwnerSeatId = null, Population = 3000, Food = 200, Gold = 100 });
        for (int i = 0; i < armiesPerSeat; i++)
        {
            engine.State.Armies.Add(new ArmyState { Id = "army-wei-" + (i + 1), Name = "Wei Army", OwnerSeatId = "seat-0", Troops = 2000, X = 2 + i % 2, Z = 5 + i });
            engine.State.Armies.Add(new ArmyState { Id = "army-shu-" + (i + 1), Name = "Shu Army", OwnerSeatId = "seat-1", Troops = 2000, X = 23 - i % 2, Z = 5 + i });
        }
        engine.BeginSeason();
        return engine;
    }

    private sealed class LongMatchResult
    {
        public GrowthTransport Fake;
        public LlmTurnRunner Runner;
        public SpectatorSession Session;
        public LlmConfig Config;
        public int Over;            // requests sent above the effective ceiling
        public int Max;             // largest sent request
        public string Prompt;       // last user prompt
    }

    private const string LongMatchFeatures =
        "\"provider\":\"fake\",\"enable_deliberation\":true,\"enable_attack\":true,\"enable_research\":true,"
        + "\"enable_diplomacy\":true,\"enable_garrison_conversion\":true,\"enable_action_reference\":true,"
        + "\"enable_unit_types\":true,\"enable_personas\":true,\"require_visible_march_routes\":true,"
        + "\"spatial_level\":\"rich\",\"max_requests_per_turn\":8,\"max_actions_per_turn\":5,"
        + "\"max_invalid_per_turn\":3,\"max_total_requests\":400,\"max_output_tokens\":8000";

    /// <summary>Test switches for RunLongMatch: drop spatial context, and adjust the engine before the match.</summary>
    private static bool LongMatchSpatialOff;
    private static Action<GameEngine, LlmConfig> LongMatchEngineHook;
    private static bool LongMatchEndTurnOnly;

    private static LongMatchResult RunLongMatch(string extraConfig, int seasons, int armiesPerSeat, int preloadedMemories = 0,
        int noteChars = 0, bool messages = false)
    {
        string dir = LlmTempDir("prompt-limit");
        try
        {
            string path = Path.Combine(dir, "cfg.json");
            string features = LongMatchSpatialOff
                ? LongMatchFeatures.Replace("\"spatial_level\":\"rich\"", "\"spatial_level\":\"off\"") : LongMatchFeatures;
            File.WriteAllText(path, "{" + features + (extraConfig.Length > 0 ? "," + extraConfig : "") + "}");
            LlmConfig cfg = LlmConfig.LoadFromFile(path);
            GameEngine engine = BuildLateGameEngine(armiesPerSeat);
            LongMatchEngineHook?.Invoke(engine, cfg);
            var fake = new GrowthTransport { NoteChars = noteChars, Messages = messages, EndTurnOnly = LongMatchEndTurnOnly };
            var memoryStore = new LocalLlmMemoryStore(Path.Combine(dir, "mem"));
            // Durable memory a long match has already accumulated: bounded by the retriever to 3000 chars.
            for (int i = 0; i < preloadedMemories; i++)
                foreach (string seat in new[] { "seat-0", "seat-1" })
                    memoryStore.Append(new LlmMemory
                    {
                        Id = "pre-" + seat + "-" + i, GameId = "prompt-limit-game", SeatId = seat,
                        Type = LlmMemoryType.Fact, Season = 1 + i / 3, Importance = 2, Confidence = 2,
                        Source = "test", Content = "Season " + (1 + i / 3) + " fact " + i + ": the western road past the river "
                            + "stayed quiet, food held above 4000, and the neighbouring faction kept four armies near its "
                            + "capital without marching; a later attack there would meet a garrison of about 5000 men.",
                    });
            var runner = new LlmTurnRunner(fake, cfg, null, memoryStore, new MemoryLlmStrategicNoteStore());
            var session = new SpectatorSession(engine, runner, seasons, 12345, null);
            session.Start();
            for (int i = 0; i < 20000 && session.State == SpectatorState.Running; i++) session.Tick();
            var r = new LongMatchResult { Fake = fake, Runner = runner, Session = session, Config = cfg };
            r.Max = fake.Totals.Count == 0 ? 0 : fake.Totals.Max();
            r.Prompt = fake.Users.Count == 0 ? "" : fake.Users[fake.Users.Count - 1];
            return r;
        }
        finally { LlmDelete(dir); }
    }

    private static string LongMatchDump(LongMatchResult r)
        => "state=" + r.Session.State + " stop=" + r.Session.StopReason + " requests=" + r.Fake.Totals.Count
           + " max=" + r.Max + " effective=" + r.Config.EffectiveMaxPromptChars;

    private const string RichProfileKeys =
        "\"experiment_profile\":\"rich-deliberation-v1\",\"max_accepted_actions_per_session\":400,"
        + "\"max_session_seconds\":5400,\"max_session_input_tokens\":12000000,\"max_session_output_tokens\":2000000,"
        + "\"max_inquiries_per_turn\":4,\"max_inquiries_per_session\":40";

    private const string Mistaken = "\"max_prompt_chars\":80000,\"spatial_provider_char_limit\":80000";
    private const string Correct = RichProfileKeys + "," + Mistaken;

    private static string MovementSectionOf(string user)
    {
        int a = user.IndexOf("MOVEMENT OPTIONS", StringComparison.Ordinal);
        int b = user.IndexOf("CURRENT SEAT-FILTERED OBSERVATION", StringComparison.Ordinal);
        return a < 0 || b < a ? "" : user.Substring(a, b - a);
    }

    private static int MovementOptionLines(string user)
        => MovementSectionOf(user).Split((char)10).Count(l => l.StartsWith("  ", StringComparison.Ordinal)
            || l.StartsWith("- ", StringComparison.Ordinal));

    private static bool PromptLimitNotice(string user)
        => user.Contains("CONTEXT LEFT OUT OF THIS PROMPT", StringComparison.Ordinal);

    private static bool AllWithin(LongMatchResult r, int limit) => r.Fake.Totals.All(t => t <= limit);

    private static bool TooLarge(LongMatchResult r)
        => r.Session.State == SpectatorState.Paused
           && (r.Session.StopReason ?? "").Contains("prompt too large", StringComparison.Ordinal);

    /// <summary>Smallest limit in [lo, hi] for which the fake match completes (assumes monotonic).</summary>
    private static int FirstCompletingLimit(Func<int, LongMatchResult> run, int lo, int hi)
    {
        while (lo < hi)
        {
            int mid = lo + (hi - lo) / 2;
            if (run(mid).Session.State == SpectatorState.Completed) hi = mid; else lo = mid + 1;
        }
        return lo;
    }

    private static void RunLlmPromptLimit()
    {
        Section("[PROMPT-LIMIT] effective 40k and 80k ceilings through the real runner (late-game growth)");

        // 1. What limit is really in force: traced from the config the host loads.
        string dir = LlmTempDir("prompt-limit-cfg");
        try
        {
            LlmConfig Load(string extra)
            {
                string path = Path.Combine(dir, "c" + Math.Abs(extra.GetHashCode()) + ".json");
                File.WriteAllText(path, "{" + LongMatchFeatures + (extra.Length > 0 ? "," + extra : "") + "}");
                return LlmConfig.LoadFromFile(path);
            }
            LlmConfig plain = Load("");
            LlmConfig mistaken = Load(Mistaken);
            LlmConfig spatialOnly = Load("\"spatial_provider_char_limit\":80000");
            LlmConfig correct = Load(Correct);
            LlmConfig tight = Load("\"spatial_provider_char_limit\":30000");
            Check(plain.EffectivePromptCeiling == 40000 && !plain.Redacted().Contains("effective_prompt_limit"),
                "[PROMPT-LIMIT] a default config is held to 40000 and its summary text is unchanged");
            Check(!mistaken.ExperimentActive && mistaken.EffectivePromptCeiling == 40000
                  && mistaken.Redacted().Contains("effective_prompt_limit=40000")
                  && mistaken.Redacted().Contains("max_prompt_chars_ignored=no_active_experiment_profile"),
                "[PROMPT-LIMIT] max_prompt_chars/spatial 80000 without the experiment profile stay at 40000 and the summary says so");
            Check(spatialOnly.EffectivePromptCeiling == 40000 && spatialOnly.Redacted().Contains("effective_prompt_limit=40000"),
                "[PROMPT-LIMIT] a spatial limit alone cannot raise the ceiling above 40000");
            Check(correct.ExperimentActive && correct.EffectivePromptCeiling == 80000
                  && correct.Redacted().Contains("effective_prompt_limit=80000")
                  && !correct.Redacted().Contains("max_prompt_chars_ignored"),
                "[PROMPT-LIMIT] the active rich profile with both 80000 fields is held to 80000");
            Check(tight.EffectivePromptCeiling == 30000, "[PROMPT-LIMIT] a spatial limit below 40000 lowers the ceiling");
        }
        finally { LlmDelete(dir); }

        // 2. The live failure, offline: the standard ceiling with a late-game load. The original
        // assembler cut every army's march options (and paused on "prompt too large") while 3000
        // characters of memory stayed in the prompt.
        LongMatchResult stdRun = RunLongMatch(Mistaken, 6, 28, 14);
        Check(stdRun.Config.EffectivePromptCeiling == 40000 && stdRun.Session.State == SpectatorState.Completed
              && AllWithin(stdRun, 40000) && stdRun.Fake.Totals.Count >= 30,
            "[PROMPT-LIMIT] 40k: a 28-army late-game match completes every request within 40000 (" + LongMatchDump(stdRun) + ")");
        Check(stdRun.Fake.Users.All(u => MovementOptionLines(u) > 0),
            "[PROMPT-LIMIT] 40k: every prompt still carries legal march options");
        int noticed = stdRun.Fake.Users.Count(PromptLimitNotice);
        Check(noticed > 0 && stdRun.Fake.Users.Where(PromptLimitNotice).All(u =>
                u.Contains("long-term memory", StringComparison.Ordinal)
                && u.Contains("size limit", StringComparison.Ordinal)),
            "[PROMPT-LIMIT] 40k: when memory is left out the prompt says so (" + noticed + " prompts)");
        Check(stdRun.Fake.Users.Where(u => !PromptLimitNotice(u)).All(u =>
                !u.Contains("[truncated", StringComparison.Ordinal) || u.Contains("RELEVANT LONG-TERM MEMORY", StringComparison.Ordinal)),
            "[PROMPT-LIMIT] 40k: a prompt without the notice keeps its memory section");

        // 3. Not enough room for even one legal march option per army: fail closed, send nothing over.
        LongMatchResult closed = RunLongMatch("\"spatial_provider_char_limit\":" + 22000, 3, 6, 14);
        Check(TooLarge(closed) && AllWithin(closed, 22000) && closed.Fake.Users.All(u => MovementOptionLines(u) > 0),
            "[PROMPT-LIMIT] a ceiling too small for the essentials fails closed and never sends a prompt without legal movement ("
            + LongMatchDump(closed) + ")");

        // 4. The correctly enabled 80k profile really gets the larger budget and needs no omission.
        LongMatchResult rich = RunLongMatch(Correct, 6, 28, 14);
        Check(rich.Config.EffectivePromptCeiling == 80000 && rich.Session.State == SpectatorState.Completed
              && AllWithin(rich, 80000) && rich.Max > 40000,
            "[PROMPT-LIMIT] 80k: the rich profile completes and uses more than 40000 characters (max " + rich.Max + ")");
        Check(!rich.Fake.Users.Any(PromptLimitNotice),
            "[PROMPT-LIMIT] 80k: nothing is left out when the prompt fits");

        // 5. Exact boundaries through the real runner. Below the first completing ceiling the match fails
        // closed; at it, nothing is over. 40k side: spatial limit with no profile. 80k side: the profile's limit.
        int std = FirstCompletingLimit(l => RunLongMatch("\"spatial_provider_char_limit\":" + l, 2, 8, 14), 21000, 40000);
        LongMatchResult atStd = RunLongMatch("\"spatial_provider_char_limit\":" + std, 2, 8, 14);
        LongMatchResult belowStd = RunLongMatch("\"spatial_provider_char_limit\":" + (std - 1), 2, 8, 14);
        Check(atStd.Session.State == SpectatorState.Completed && AllWithin(atStd, std)
              && TooLarge(belowStd) && AllWithin(belowStd, std - 1),
            "[PROMPT-LIMIT] 40k boundary: completes at " + std + ", fails closed at " + (std - 1) + " with nothing sent over");
        int richBoundary = FirstCompletingLimit(l => RunLongMatch(RichProfileKeys + ",\"max_prompt_chars\":" + l
            + ",\"spatial_provider_char_limit\":" + l, 2, 8, 14), 30000, 80000);
        LongMatchResult atRich = RunLongMatch(RichProfileKeys + ",\"max_prompt_chars\":" + richBoundary
            + ",\"spatial_provider_char_limit\":" + richBoundary, 2, 8, 14);
        LongMatchResult belowRich = RunLongMatch(RichProfileKeys + ",\"max_prompt_chars\":" + (richBoundary - 1)
            + ",\"spatial_provider_char_limit\":" + (richBoundary - 1), 2, 8, 14);
        Check(atRich.Session.State == SpectatorState.Completed && AllWithin(atRich, richBoundary)
              && TooLarge(belowRich) && AllWithin(belowRich, richBoundary - 1),
            "[PROMPT-LIMIT] 80k profile boundary: completes at " + richBoundary + ", fails closed at " + (richBoundary - 1));

        // 6. Diplomacy text and a long saved note together, across the 40k boundary: no prompt is over, a note
        // is carried whole or replaced by the promised notice, never silently absent.
        int over = 0, silent = 0, completedRuns = 0, paused = 0, withDiplomacy = 0;
        foreach (int limit in new[] { std, std + 250, std + 500, std + 1000, std + 2000, std + 4000, 40000 })
        {
            LongMatchResult r = RunLongMatch("\"spatial_provider_char_limit\":" + limit, 3, 8, 14, 30000, true);
            if (!AllWithin(r, limit)) over++;
            if (r.Session.State == SpectatorState.Completed) completedRuns++; else if (TooLarge(r)) paused++;
            // seat-0 prompts after its first request: whole note XOR notice
            List<string> seat0 = r.Fake.Users.Where(u => GrowthTransport.SeatOf(u) == "seat-0").Skip(1).ToList();
            foreach (string u in seat0)
            {
                bool block = u.Contains(PromptBuilder.StrategicNoteBeginMarker, StringComparison.Ordinal);
                bool notice = u.Contains(PromptBuilder.StrategicNoteOmittedMarker, StringComparison.Ordinal);
                if (block == notice) silent++;
            }
            if (r.Fake.Users.Any(u => u.Contains("message=\"", StringComparison.Ordinal))) withDiplomacy++;
        }
        Check(over == 0 && silent == 0 && withDiplomacy > 0 && completedRuns > 0,
            "[PROMPT-LIMIT] diplomacy + 30000-char note: " + completedRuns + " runs completed, " + paused
            + " failed closed, none over its ceiling (" + over + "), none with the note silently missing (" + silent
            + "), diplomacy text present in " + withDiplomacy);

        RunPromptLimitGiveUpOrder();
        foreach (bool isRich in new[] { false, true })
            foreach (bool research in new[] { false, true })
            {
                string sys = PromptBuilder.CombinedSystemPromptFor(true, false, null, true, true, isRich, research, true, true);
                string ver = PromptBuilder.CombinedVersionFor(true, false, null, true, true, isRich, research, true, true);
                Check(ver.StartsWith("demo-slice-", StringComparison.Ordinal) && ver.Contains("-3+", StringComparison.Ordinal)
                      && sys.Contains("carry forward earlier details that still matter", StringComparison.Ordinal)
                      && sys.Contains("distinguish observations from uncertainties", StringComparison.Ordinal)
                      && sys.Contains("It replaces your previous note", StringComparison.Ordinal),
                    "[PROMPT-LIMIT] note-replacement guidance (rich=" + isRich + ", research=" + research
                    + ") is in the system text and its identity is revision 3 (" + ver + ")");
            }
        Check(new[]
              {
                  PromptBuilder.PreviousDeliberationResearchPromptVersion, PromptBuilder.PreviousRichResearchPromptVersion,
                  PromptBuilder.PreviousDeliberationResearchPromptVersion + "+spatial+diplomacy-2",
                  PromptBuilder.PreviousRichResearchPromptVersion + "+spatial+diplomacy-2" + PromptBuilder.ActionReferenceVersionSuffix,
              }.All(v => PromptBuilder.IsResearchPromptVersion(v) && PromptBuilder.HasNoAssaultRatioPromptVersion(v)
                         && !PromptBuilder.HasLegacyAssaultRatioPromptVersion(v))
              && PromptBuilder.PreviousDeliberationResearchPromptVersion == "demo-slice-8-deliberation-research-2"
              && PromptBuilder.PreviousRichResearchPromptVersion == "demo-slice-8-rich-research-2"
              && PromptBuilder.LegacyDeliberationResearchPromptVersion == "demo-slice-8-deliberation-research-1",
            "[PROMPT-LIMIT] recordings made with the revision-2 research identities are still read as research with the same assault rule");
    }

    /// <summary>
    /// What is left out as the ceiling tightens, shown through the real builder: earlier retained results
    /// first, then memory, then older history (newest entries always kept), and legal movement last.
    /// </summary>
    private static void RunPromptLimitGiveUpOrder()
    {
        GameEngine engine = BuildLateGameEngine(4);
        Observation obs = engine.Observe("seat-0");
        MovementView movement = MovementPlanner.Build(engine, "seat-0");
        List<ActionOption> options = ActionCatalogue.Build(obs);
        var history = new List<string>();
        for (int i = 0; i < 12; i++) history.Add("H" + i + "x accepted order number " + i + " " + new string('h', 120));
        var memories = new List<LlmMemory>();
        for (int i = 0; i < 14; i++)
            memories.Add(new LlmMemory { Id = "m" + i, Type = LlmMemoryType.Fact, Content = "M" + i + "x " + new string('m', 260) });
        var retained = new List<string> { "R0x " + new string('r', 300), "R1x " + new string('r', 300), "R2x " + new string('r', 300) };
        const int sys = 20000;

        string Build(int limit) => PromptBuilder.UserPromptWithFinalBudget(obs, options, history, 5, 5, movement,
            null, null, limit, "v", sys, 0, memories, null, null, false, null, null, retained, out _);
        int Count(string p, string tag, int max) { int n = 0; for (int i = 0; i < max; i++) if (p.Contains(tag + i + "x ", StringComparison.Ordinal)) n++; return n; }

        string full = Build(int.MaxValue / 2);
        int fullLines = MovementOptionLines(full);
        Check(Count(full, "H", 12) == 12 && Count(full, "M", 14) == 14 && Count(full, "R", 3) == 3
              && !PromptLimitNotice(full) && fullLines > 4,
            "[PROMPT-LIMIT] with room nothing is left out and there is no notice (" + fullLines + " movement lines)");

        int prevR = 3, prevM = 14, prevH = 12, prevLines = fullLines;
        int badMonotone = 0, badOrder = 0, badNotice = 0, badHistory = 0, noMovement = 0, sawRetained = 0, sawMemory = 0,
            sawHistory = 0, sawMovementCut = 0;
        for (int limit = sys + full.Length; limit >= sys + 600; limit -= 100)
        {
            string p = Build(limit);
            int r = Count(p, "R", 3), m = Count(p, "M", 14), h = Count(p, "H", 12), lines = MovementOptionLines(p);
            if (r > prevR || m > prevM || h > prevH || lines > prevLines) badMonotone++;
            if (m < 14 && r > 0) badOrder++;
            if (h < 12 && m > 0) badOrder++;
            if (lines < fullLines && (h > 3 || m > 0 || r > 0)) badOrder++;
            if (h < 12 && !p.Contains("H11x ", StringComparison.Ordinal)) badHistory++;
            if (lines == 0) noMovement++;
            bool trimmed = r < 3 || m < 14 || h < 12;
            if (trimmed != PromptLimitNotice(p)) badNotice++;
            else if (trimmed)
            {
                if (r < 3 && !p.Contains((3 - r) + " earlier inquiry result", StringComparison.Ordinal)) badNotice++;
                if (m < 14 && !p.Contains((14 - m) + " long-term memory ", StringComparison.Ordinal)) badNotice++;
                if (h < 12 && !p.Contains((12 - h) + " older seat-history ", StringComparison.Ordinal)) badNotice++;
            }
            if (r < 3) sawRetained++;
            if (m < 14) sawMemory++;
            if (h < 12) sawHistory++;
            if (lines < fullLines) sawMovementCut++;
            prevR = r; prevM = m; prevH = h; prevLines = lines;
        }
        Check(badMonotone == 0 && badOrder == 0,
            "[PROMPT-LIMIT] as the ceiling tightens retained results go first, then memory, then older history, then movement (" + badMonotone + " non-monotone, " + badOrder + " out of order)");
        Check(sawRetained > 0 && sawMemory > 0 && sawHistory > 0 && sawMovementCut > 0,
            "[PROMPT-LIMIT] the sweep crosses every stage (retained " + sawRetained + ", memory " + sawMemory
            + ", history " + sawHistory + ", movement " + sawMovementCut + " steps)");
        Check(badNotice == 0, "[PROMPT-LIMIT] the omission notice appears exactly when something is left out and its counts are exact");
        Check(badHistory == 0, "[PROMPT-LIMIT] the newest seat-history entry (the feedback on the last order) is never left out");
        Check(noMovement == 0, "[PROMPT-LIMIT] no prompt, fitting or not, is built without a legal march option");
    }
}
