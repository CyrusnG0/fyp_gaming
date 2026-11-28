using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using LuanShi.Engine;

// [PR7-ID] Prompt identity of the diplomacy prompt revision. The revision-2 wording changed the system
// prompt of every diplomacy-enabled configuration, so the combined ones carry the "+diplomacy-2"
// suffix. The identity is checked where it is produced for real: the production runner (the
// "Prompt version:" line it sends and the system text it sends) against the spectator summary that
// reports it, for feature-on and feature-off combinations. Older identities stay recognised.

internal static partial class Harness
{
    private static LlmConfig IdSpatial(LlmConfig c)
    {
        c.MaxPromptChars = 80000;
        c.RequireVisibleMarchRoutes = true;
        c.SpatialContext = new SpatialContextOptions { Level = SpatialDetailLevel.Rich, ProviderCharLimit = 40000 };
        return c;
    }

    private static void RunLlmPromptIdentity()
    {
        Section("[PR7-ID] combined diplomacy prompt identity: runner vs spectator summary, old labels kept");
        string d2 = PromptBuilder.DiplomacyVersionSuffix;
        Check(d2 == "+diplomacy-2" && PromptBuilder.LegacyDiplomacyVersionSuffix == "+diplomacy",
            "the new combined suffix is +diplomacy-2 and the revision-1 suffix is still named");

        string offBase = PromptBuilder.CombinedVersionFor(true, false, null, true, true, true, true, true, false);
        string onBase = PromptBuilder.CombinedVersionFor(true, false, null, true, true, true, true, true, true);
        Check(onBase == offBase + d2,
            "composite diplomacy label is the feature-off label plus +diplomacy-2 (" + offBase + " -> " + onBase + ")");
        Check(PromptBuilder.CombinedVersionFor(true, false, null, false, false, false, false, false, true)
              == PromptBuilder.DiplomacyPromptVersion,
            "diplomacy alone keeps its dedicated revision-2 label");

        // Old recordings: revision-1 labels and the old suffix replay exactly as before.
        string[] old =
        {
            "demo-slice-9-diplomacy-1",
            "demo-slice-8-rich-research-2+spatial+diplomacy",
            "demo-slice-6-attack-1+spatial+diplomacy+actions-1" + PromptBuilder.GarrisonConversionVersionSuffix,
            "demo-slice-7-spatial-1+diplomacy",
        };
        Check(old.All(PromptBuilder.IsDiplomacyPromptVersion)
              && PromptBuilder.IsSpatialPromptVersion(old[1]) && PromptBuilder.IsSpatialPromptVersion(old[2])
              && PromptBuilder.IsResearchPromptVersion(old[1]),
            "old +diplomacy and diplomacy-1 identities are still diplomacy (and spatial/research) identities");
        string[] fresh =
        {
            PromptBuilder.DiplomacyPromptVersion,
            onBase,
            onBase + PromptBuilder.ActionReferenceVersionSuffix + PromptBuilder.AssaultTextVersionSuffix
                + PromptBuilder.GarrisonConversionVersionSuffix,
            "demo-slice-7-spatial-1" + d2,
        };
        Check(fresh.All(PromptBuilder.IsDiplomacyPromptVersion)
              && PromptBuilder.IsSpatialPromptVersion(fresh[1]) && PromptBuilder.IsSpatialPromptVersion(fresh[2])
              && PromptBuilder.IsResearchPromptVersion(fresh[1]) && PromptBuilder.IsResearchPromptVersion(fresh[2])
              && PromptBuilder.IsActionReferencePromptVersion(fresh[2])
              && PromptBuilder.IsGarrisonConversionPromptVersion(fresh[2]),
            "new +diplomacy-2 identities read as diplomacy, spatial, research, action-reference and garrison");
        string[] near =
        {
            "+diplomacy-2", PromptBuilder.PromptVersion + "+diplomacy-3", PromptBuilder.PromptVersion + "+diplomacy-2x",
            PromptBuilder.PromptVersion + "+diplomacy-", PromptBuilder.PromptVersion + "+Diplomacy-2",
            PromptBuilder.PromptVersion + "+diplomacy-2+x",
        };
        Check(near.All(v => !PromptBuilder.IsDiplomacyPromptVersion(v)),
            "near misses of the new suffix are not diplomacy identities (" + near.Length + " rejected)");

        // Runner and spectator summary must report the same identity for every combination.
        var matrix = new List<KeyValuePair<string, Func<LlmConfig>>>
        {
            Pair("plain", () => new LlmConfig()),
            Pair("attack", () => new LlmConfig { EnableAttack = true }),
            Pair("research", () => new LlmConfig { EnableResearch = true }),
            Pair("deliberation", () => new LlmConfig { EnableDeliberation = true }),
            Pair("rich deliberation", () => LlmConfig.RichDeliberation()),
            Pair("spatial", () => IdSpatial(LlmConfig.RichDeliberation())),
            Pair("treaty set: rich+attack+research+spatial", () =>
            {
                LlmConfig c = IdSpatial(LlmConfig.RichDeliberation());
                c.EnableAttack = true; c.EnableResearch = true;
                return c;
            }),
            Pair("everything + action reference + garrison", () =>
            {
                LlmConfig c = IdSpatial(LlmConfig.RichDeliberation());
                c.EnableAttack = true; c.EnableResearch = true;
                c.EnableGarrisonConversion = true; c.EnableActionReference = true;
                return c;
            }),
        };
        foreach (var entry in matrix)
        {
            string offVersion = null, onVersion = null, offHash = null, onHash = null;
            foreach (bool diplomacy in new[] { false, true })
            {
                PromptIdentityRun(entry.Value, diplomacy, out string runnerVersion, out string runnerHash,
                    out string summaryVersion, out string summaryHash, out bool diplomacyBlockSent,
                    out string userLineVersion);
                string tag = "[" + entry.Key + " dip=" + diplomacy + "] ";
                Check(runnerVersion.Length > 0 && runnerVersion == summaryVersion,
                    tag + "runner and summary report the same prompt_version (" + runnerVersion + " vs " + summaryVersion + ")");
                Check(runnerHash.Length > 0 && runnerHash == summaryHash,
                    tag + "the system text the runner sent hashes to the summary schema_hash (" + runnerHash + " vs " + summaryHash + ")");
                Check(diplomacyBlockSent == diplomacy && PromptBuilder.IsDiplomacyPromptVersion(runnerVersion) == diplomacy,
                    tag + "the diplomacy block and the diplomacy identity appear together or not at all");
                if (diplomacy)
                    Check(userLineVersion == runnerVersion,
                        tag + "the version line the model reads is the recorded identity (" + userLineVersion + ")");
                if (diplomacy) { onVersion = runnerVersion; onHash = runnerHash; }
                else { offVersion = runnerVersion; offHash = runnerHash; }
            }
            Check(onVersion != null && offVersion != null && onVersion != offVersion && onHash != offHash
                  && onVersion.Contains("diplomacy-2"),
                "[" + entry.Key + "] the diplomacy-enabled identity differs from the feature-off one in version and hash");
        }
    }

    private static KeyValuePair<string, Func<LlmConfig>> Pair(string key, Func<LlmConfig> make)
        => new KeyValuePair<string, Func<LlmConfig>>(key, make);

    private static void PromptIdentityRun(Func<LlmConfig> make, bool diplomacy,
        out string runnerVersion, out string runnerHash, out string summaryVersion, out string summaryHash,
        out bool diplomacyBlockSent, out string userLineVersion)
    {
        LlmConfig config = make();
        config.EnableDiplomacy = diplomacy;
        GameEngine engine = ScenarioEngine(CompactScenario.CompactContact, BalanceProfile.Standard);
        var fake = new FakeLlmTransport();
        for (int i = 0; i < 6; i++)
            fake.EnqueueSuccess("{\"type\":\"end_turn\"}", inputTokens: 100, outputTokens: 10);
        var runner = new LlmTurnRunner(fake, config, null, null, new MemoryLlmStrategicNoteStore());
        var session = new SpectatorSession(engine, runner, 1, 909);
        session.Start();
        SpectatorDrain(session);

        runnerVersion = runnerHash = summaryVersion = summaryHash = userLineVersion = "";
        diplomacyBlockSent = false;
        if (fake.Requests.Count == 0) return;
        LlmRequest first = fake.Requests[0];
        const string line = "Prompt version: ";
        int at = first.User.IndexOf(line, StringComparison.Ordinal);
        if (at >= 0)
            userLineVersion = first.User.Substring(at + line.Length, first.User.IndexOf('\n', at) - at - line.Length);
        // The identity the production runner records with every request (LastPromptVersion is what the
        // run record and the transcript carry).
        runnerVersion = runner.LastPromptVersion ?? "";
        runnerHash = PromptBuilder.ActionReferenceHash(first.System);
        diplomacyBlockSent = first.System.Contains("DIPLOMACY ORDERS");

        string dir = LlmTempDir("pr7-id");
        try
        {
            string path = SpectatorSummary.Write(dir, session, config, fake, runner);
            if (StrictJson.TryParse(File.Exists(path) ? File.ReadAllText(path) : "", out JsonNode root, out _)
                && root is JsonObject obj)
            {
                summaryVersion = LlmStr(obj, "prompt_version") ?? "";
                summaryHash = LlmStr(obj, "schema_hash") ?? "";
            }
        }
        finally { LlmDelete(dir); }
    }
}
