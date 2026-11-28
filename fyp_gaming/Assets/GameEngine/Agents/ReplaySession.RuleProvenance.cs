using System;
using System.Collections.Generic;

namespace LuanShi.Engine
{
    public sealed partial class ReplaySession
    {
        private readonly struct VisibleMarchRuleResolution
        {
            public readonly bool SharedEngineRule;
            public readonly bool LlmHostVisibleRoutes;
            public readonly bool? EstablishedSharedRule;
            public readonly VisibleMarchRuleProvenance Provenance;
            public readonly bool RuleEstablished;
            public readonly string Note;

            public VisibleMarchRuleResolution(bool sharedEngineRule, bool llmHostVisibleRoutes,
                bool? establishedSharedRule, VisibleMarchRuleProvenance provenance,
                bool ruleEstablished, string note)
            {
                SharedEngineRule = sharedEngineRule;
                LlmHostVisibleRoutes = llmHostVisibleRoutes;
                EstablishedSharedRule = establishedSharedRule;
                Provenance = provenance;
                RuleEstablished = ruleEstablished;
                Note = note;
            }
        }

        /// <summary>
        /// Returns true only when recorded bootstrap evidence explicitly establishes that the shared
        /// engine rule (<see cref="GameState.RequireVisibleMarchRoutes"/>) was enabled for all controllers.
        /// Historical spatial runs without <c>initial_world.require_visible_march_routes</c> return false
        /// here and instead enforce visible routes at the replay LLM host only.
        /// </summary>
        public static bool ResolveVisibleMarchRoutesRule(ReplayBundle bundle)
            => ResolveVisibleMarchRuleInfo(bundle).SharedEngineRule;

        private static VisibleMarchRuleResolution ResolveVisibleMarchRuleInfo(ReplayBundle bundle)
        {
            if (bundle == null)
                return new VisibleMarchRuleResolution(false, false, false,
                    VisibleMarchRuleProvenance.LegacyUnenforced, true, null);

            bool? stateFlag = bundle.BootstrapStateRequireVisibleMarchRoutes;
            bool? bootFlag = bundle.BootstrapVisibleMarchRoutes;
            bool? sumFlag = bundle.Summary != null ? bundle.Summary.VisibleMarchRoutesEnforced : null;

            bool? explicitRule = null;
            void CheckSource(bool? next, string name)
            {
                if (!next.HasValue) return;
                if (explicitRule.HasValue && explicitRule.Value != next.Value)
                    throw new InvalidOperationException(
                        $"Recorded visible_march_routes rule diverges at {name}: expected {explicitRule.Value}, got {next.Value}.");
                explicitRule = next.Value;
            }
            CheckSource(stateFlag, "bootstrap.initial_world");
            CheckSource(bootFlag, "bootstrap.features");
            CheckSource(sumFlag, "summary.visible_march_routes_enforced");

            bool spatialActive = false;
            if (bundle.Summary != null)
            {
                string lvl = bundle.Summary.SpatialContextLevel;
                if (string.Equals(lvl, "standard", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(lvl, "rich", StringComparison.OrdinalIgnoreCase))
                    spatialActive = true;
            }
            bool hasNonLlmAction = false;
            if (bundle.Requests != null)
            {
                for (int i = 0; i < bundle.Requests.Count; i++)
                {
                    ReplayRequestRecord req = bundle.Requests[i];
                    if (req == null) continue;
                    if (!spatialActive && PromptBuilder.IsSpatialPromptVersion(req.PromptVersion))
                        spatialActive = true;
                    if (IsNonLlmRecord(req))
                        hasNonLlmAction = true;
                }
            }

            if (explicitRule.HasValue && !explicitRule.Value && spatialActive)
                throw new InvalidOperationException(
                    "Recorded visible_march_routes=false diverges from recorded spatial context.");

            if (stateFlag.HasValue)
                return new VisibleMarchRuleResolution(
                    stateFlag.Value, stateFlag.Value, stateFlag.Value,
                    VisibleMarchRuleProvenance.SharedEngineEstablished, true, null);

            if (spatialActive || bootFlag == true || sumFlag == true)
            {
                if (hasNonLlmAction)
                    return new VisibleMarchRuleResolution(
                        false, true, null,
                        VisibleMarchRuleProvenance.Unestablished, false,
                        "Recorded evidence shows LLM spatial/visible-route flags without initial_world.require_visible_march_routes; the shared-engine rule governing recorded non-LLM (human) actions cannot be established.");

                return new VisibleMarchRuleResolution(
                    false, true, null,
                    VisibleMarchRuleProvenance.LlmHostOnlyHistorical, true,
                    "Historical spatial run: LLM-host visible_march_routes=true established for LLM actions, but bootstrap lacks initial_world.require_visible_march_routes so shared-engine rule for human actions is unestablished.");
            }

            if (hasNonLlmAction)
                return new VisibleMarchRuleResolution(
                    false, false, null,
                    VisibleMarchRuleProvenance.Unestablished, false,
                    "Recorded evidence lacks initial_world.require_visible_march_routes; the shared-engine movement rule governing recorded non-LLM (human) actions cannot be established.");

            return new VisibleMarchRuleResolution(
                false, false, false,
                VisibleMarchRuleProvenance.LegacyUnenforced, true, null);
        }

        private readonly struct AssaultRatioRuleResolution
        {
            public readonly bool SharedEngineRule;
            public readonly bool? EstablishedRule;
            public readonly AssaultTroopRatioRuleProvenance Provenance;
            public readonly bool RuleEstablished;
            public readonly string Note;

            public AssaultRatioRuleResolution(bool sharedEngineRule, bool? establishedRule,
                AssaultTroopRatioRuleProvenance provenance, bool ruleEstablished, string note)
            {
                SharedEngineRule = sharedEngineRule;
                EstablishedRule = establishedRule;
                Provenance = provenance;
                RuleEstablished = ruleEstablished;
                Note = note;
            }
        }

        private static AssaultRatioRuleResolution ResolveAssaultRatioRuleInfo(ReplayBundle bundle)
        {
            if (bundle == null)
                return new AssaultRatioRuleResolution(false, false,
                    AssaultTroopRatioRuleProvenance.Established, true, null);

            bool? stateFlag = bundle.BootstrapStateRequireAssaultTroopRatio;
            bool? bootFlag = bundle.BootstrapAssaultTroopRatio;
            bool? sumFlag = bundle.Summary != null ? bundle.Summary.AssaultTroopRatioEnforced : null;

            bool? explicitRule = null;
            void CheckSource(bool? next, string name)
            {
                if (!next.HasValue) return;
                if (explicitRule.HasValue && explicitRule.Value != next.Value)
                    throw new InvalidOperationException(
                        $"Recorded assault_troop_ratio rule diverges at {name}: expected {explicitRule.Value}, got {next.Value}.");
                explicitRule = next.Value;
            }
            CheckSource(stateFlag, "bootstrap.initial_world");
            CheckSource(bootFlag, "bootstrap.features");
            CheckSource(sumFlag, "summary.assault_troop_ratio_enforced");

            bool hasLegacyPrompt = false, hasNewPrompt = false, hasNonLlmAction = false;
            if (bundle.Requests != null)
            {
                for (int i = 0; i < bundle.Requests.Count; i++)
                {
                    ReplayRequestRecord req = bundle.Requests[i];
                    if (req == null) continue;
                    if (PromptBuilder.HasLegacyAssaultRatioPromptVersion(req.PromptVersion))
                        hasLegacyPrompt = true;
                    if (PromptBuilder.HasNoAssaultRatioPromptVersion(req.PromptVersion))
                        hasNewPrompt = true;
                    if (IsNonLlmRecord(req))
                        hasNonLlmAction = true;
                }
            }

            if (hasLegacyPrompt && hasNewPrompt)
                throw new InvalidOperationException(
                    "Recorded prompt versions mix pre-removal and post-removal city assault rules.");
            if (explicitRule.HasValue && !explicitRule.Value && hasLegacyPrompt)
                throw new InvalidOperationException(
                    "Recorded assault_troop_ratio=false diverges from legacy 3:1 prompt version.");
            if (explicitRule.HasValue && explicitRule.Value && hasNewPrompt)
                throw new InvalidOperationException(
                    "Recorded assault_troop_ratio=true diverges from post-removal prompt version.");

            if (stateFlag.HasValue)
            {
                string note = stateFlag.Value
                    ? "Established from bootstrap initial_world.require_assault_troop_ratio=true (3:1 city assault ratio preserved)."
                    : null;
                return new AssaultRatioRuleResolution(
                    stateFlag.Value, stateFlag.Value,
                    AssaultTroopRatioRuleProvenance.Established, true, note);
            }

            if (explicitRule.HasValue)
            {
                if (hasNonLlmAction)
                    return new AssaultRatioRuleResolution(
                        explicitRule.Value, null,
                        AssaultTroopRatioRuleProvenance.Unestablished, false,
                        "Recorded evidence lacks initial_world.require_assault_troop_ratio for non-LLM (human) actions; cannot establish exact shared-engine assault rule.");

                return new AssaultRatioRuleResolution(
                    explicitRule.Value, explicitRule.Value,
                    explicitRule.Value
                        ? AssaultTroopRatioRuleProvenance.HistoricalOldRulePreserved
                        : AssaultTroopRatioRuleProvenance.Established,
                    true,
                    explicitRule.Value
                        ? "Historical recording: old 3:1 city assault ratio preserved during replay."
                        : null);
            }

            if (hasNewPrompt)
                return new AssaultRatioRuleResolution(
                    false, null,
                    AssaultTroopRatioRuleProvenance.Unestablished, false,
                    "Post-removal prompt version recorded without initial_world.require_assault_troop_ratio; rule provenance is unestablished.");

            if (hasNonLlmAction)
                return new AssaultRatioRuleResolution(
                    true, null,
                    AssaultTroopRatioRuleProvenance.Unestablished, false,
                    "Historical recording without initial_world.require_assault_troop_ratio: preserving old 3:1 city assault rule, but non-LLM (human) rule provenance is unestablished.");

            if (hasLegacyPrompt)
                return new AssaultRatioRuleResolution(
                    true, true,
                    AssaultTroopRatioRuleProvenance.HistoricalOldRulePreserved, true,
                    "Historical recording without initial_world.require_assault_troop_ratio: its pre-removal prompt version supports the old 3:1 city assault rule, preserved during replay.");

            // No flag, no summary field and no prompt identity that names either rule: nothing supports
            // either reading. Replay still runs under the old rule (the only rule such a recording could
            // have predated), but it must not be labelled as established 3:1 nor claim an exact match.
            return new AssaultRatioRuleResolution(
                true, null,
                AssaultTroopRatioRuleProvenance.Unestablished, false,
                "Recording carries no evidence of its city assault rule (no bootstrap flag, summary field or attack-rule prompt version); replaying under the old 3:1 rule as a best effort, provenance unestablished.");
        }

        public static string DescribeRequestAction(ReplayRequestRecord rec)
        {
            if (rec == null) return "unknown";
            if (rec.IsCancelled)
            {
                string detail = !string.IsNullOrEmpty(rec.ErrorDetail) ? rec.ErrorDetail : rec.ResultError;
                return string.IsNullOrEmpty(detail)
                    ? "Interrupted / cancelled (not executed)"
                    : $"Interrupted / cancelled (not executed): {detail}";
            }
            if (rec.IsProviderFailure)
            {
                string detail = !string.IsNullOrEmpty(rec.ErrorDetail) ? rec.ErrorDetail : rec.ResultError;
                return string.IsNullOrEmpty(detail)
                    ? $"Provider failure ({rec.ErrorKind})"
                    : $"Provider failure ({rec.ErrorKind}): {detail}";
            }
            if (rec.IsEmptyResponse)
            {
                if (!string.IsNullOrEmpty(rec.ResultError)) return rec.ResultError;
                return string.IsNullOrEmpty(rec.FinishReason)
                    ? "Empty model response"
                    : $"Empty model response (finish_reason={rec.FinishReason})";
            }
            if (!string.IsNullOrEmpty(rec.InquiryTool))
            {
                if (!rec.ParseOk)
                {
                    string err = !string.IsNullOrEmpty(rec.ResultError) ? rec.ResultError : "invalid inquiry";
                    return $"Invalid inquiry request (not an order; {err})";
                }
                string qLbl = !string.IsNullOrEmpty(rec.InquiryQuerySummary) ? rec.InquiryQuerySummary : rec.InquiryTool;
                return $"Read-only inquiry (not an order): {qLbl}";
            }
            if (rec.IsStrategicNote)
            {
                return rec.ParseOk && string.IsNullOrEmpty(rec.ResultError)
                    ? $"Saved private strategic note (not an order; {rec.RecordedNoteText?.Length ?? 0} chars)"
                    : $"Invalid strategic note (not an order; {rec.ResultError ?? "rejected"})";
            }
            if (!rec.ParseOk)
            {
                string reason = !string.IsNullOrEmpty(rec.ResultError) ? rec.ResultError : "parse failure";
                return $"Invalid model reply (not an order; {reason})";
            }
            if (!string.IsNullOrEmpty(rec.RawModelText)) return rec.RawModelText;
            if (!string.IsNullOrEmpty(rec.CommandJson)) return rec.CommandJson;
            return "unknown";
        }

        private static bool IsNonLlmRecord(ReplayRequestRecord req)
            => req != null
               && !string.IsNullOrEmpty(req.ControllerType)
               && !string.Equals(req.ControllerType, ControllerType.Llm, StringComparison.Ordinal);

        private static string EffectiveControllerType(ReplayRequestRecord req)
            => req != null && !string.IsNullOrEmpty(req.ControllerType)
                ? req.ControllerType
                : ControllerType.Llm;

        private static void ParseReplayRecordAction(ReplayRequestRecord req,
            bool allowAttack, bool allowResearch, bool allowDiplomacy, bool allowGarrisonConversion,
            bool isLlmController,
            out ActionCommand cmd, out bool isEndTurn, out bool replayedParseOk, out string parseError,
            out string actType, out string actSummary)
        {
            cmd = null;
            isEndTurn = false;
            replayedParseOk = false;
            parseError = null;

            if (!isLlmController && !string.IsNullOrEmpty(req.CommandJson))
            {
                if (!req.ParseOk)
                {
                    parseError = req.ResultError ?? "recorded invalid response";
                }
                else if (TryParseCommandJson(req.CommandJson, out ActionCommand parsedCmd, out string cmdErr))
                {
                    replayedParseOk = true;
                    isEndTurn = string.Equals(parsedCmd.Type, "end_turn", StringComparison.Ordinal);
                    cmd = parsedCmd;
                }
                else
                {
                    parseError = cmdErr;
                }

                actType = isEndTurn ? "end_turn" : (replayedParseOk && cmd != null ? cmd.Type : "unknown");
                actSummary = isEndTurn
                    ? "Voluntary end of turn"
                    : (replayedParseOk && cmd != null
                        ? FormatActionSummary(cmd.Type, cmd.TargetId, cmd.ParamA, cmd.ParamB, cmd.Args)
                        : (!string.IsNullOrEmpty(req.CommandJson) ? req.CommandJson : "unknown"));
                return;
            }

            if (req.IsCancelled)
            {
                parseError = req.ResultError ?? req.ErrorDetail ?? "cancelled";
                actType = "cancelled";
                actSummary = DescribeRequestAction(req);
                return;
            }
            if (req.IsProviderFailure)
            {
                parseError = req.ResultError ?? req.ErrorDetail ?? "provider error";
                actType = "provider_error";
                actSummary = DescribeRequestAction(req);
                return;
            }

            // Never execute a reply the original runner rejected as invalid, even if a later
            // parser accepts it. The recorded outcome, not today's parser, defines replay.
            ParseResult parsed = !req.ParseOk
                ? ParseResult.Failure(req.ResultError ?? "recorded invalid response")
                : LlmActionParser.Parse(req.RawModelText, allowAttack, allowResearch,
                    allowDiplomacy, allowGarrisonConversion,
                    PromptBuilder.IsUnitTypesPromptVersion(req.PromptVersion));
            isEndTurn = parsed.Ok && parsed.Action != null && parsed.Action.EndTurn;
            replayedParseOk = parsed.Ok && parsed.Action != null;
            parseError = replayedParseOk ? null : (parsed.Error ?? "parse_failure");
            if (replayedParseOk && !isEndTurn)
                cmd = LlmActionParser.ToCommand(parsed.Action);

            actType = isEndTurn ? "end_turn" : (replayedParseOk ? parsed.Action.Type : (req.IsEmptyResponse ? "empty_response" : "invalid_response"));
            actSummary = isEndTurn
                ? "Voluntary end of turn"
                : (replayedParseOk
                    ? FormatActionSummary(parsed.Action.Type, parsed.Action.TargetId,
                        parsed.Action.ParamA, parsed.Action.ParamB, parsed.Action.Args)
                    : (!req.ParseOk || req.IsEmptyResponse
                        ? DescribeRequestAction(req)
                        : $"Invalid model reply (not an order; {parseError ?? "parse failure"})"));
        }

        private static string FormatActionSummary(string type, string targetId, int paramA, int paramB,
            IReadOnlyDictionary<string, string> args)
        {
            string head = $"{type} {targetId ?? ""}".Trim();
            if (string.Equals(type, ActionType.ProposeTreaty, StringComparison.Ordinal))
            {
                string treaty = args != null && args.TryGetValue("treaty_type", out string tt) ? tt : null;
                string dur = args != null && args.TryGetValue("duration", out string ds) ? ds : null;
                if (!string.IsNullOrEmpty(treaty))
                    return string.IsNullOrEmpty(dur) ? $"{head} ({treaty})" : $"{head} ({treaty}, {dur}s)";
            }
            if (string.Equals(type, ActionType.RespondTreaty, StringComparison.Ordinal))
            {
                if (args != null && args.TryGetValue("response", out string resp) && !string.IsNullOrEmpty(resp))
                    return $"{head} ({resp})";
            }
            if (string.Equals(type, ActionType.March, StringComparison.Ordinal)
                || string.Equals(type, ActionType.AttackArmy, StringComparison.Ordinal)
                || string.Equals(type, ActionType.AttackCity, StringComparison.Ordinal))
            {
                return $"{head} -> ({paramA},{paramB})";
            }
            if (string.Equals(type, ActionType.Research, StringComparison.Ordinal))
            {
                if (args != null && args.TryGetValue("line", out string line) && !string.IsNullOrEmpty(line))
                    return $"{head} {line}".Trim();
            }
            if ((string.Equals(type, ActionType.ConvertGarrison, StringComparison.Ordinal)
                 || string.Equals(type, ActionType.GarrisonArmy, StringComparison.Ordinal))
                && paramA > 0)
            {
                return $"{head} ({paramA})";
            }
            return head;
        }

        private static bool TryParseCommandJson(string json, out ActionCommand cmd, out string error)
        {
            cmd = null;
            error = null;
            if (!StrictJson.TryParseLenientNumbers(json, out JsonNode root, out string err) || !(root is JsonObject obj))
            {
                error = err ?? "invalid command JSON";
                return false;
            }
            string type = obj.TryGet("type", out JsonNode tNode) && tNode is JsonString ts ? ts.Value : null;
            if (string.IsNullOrEmpty(type))
            {
                error = "command JSON missing type";
                return false;
            }
            Dictionary<string, string> args = null;
            if (obj.TryGet("args", out JsonNode aNode) && aNode is JsonObject aObj)
            {
                args = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (var kv in aObj.Items)
                    if (kv.Value is JsonString vs) args[kv.Key] = vs.Value;
            }
            cmd = new ActionCommand
            {
                Type = type,
                TargetId = obj.TryGet("target_id", out JsonNode tgNode) && tgNode is JsonString tgs ? tgs.Value : null,
                ParamA = obj.TryGet("param_a", out JsonNode paNode) && paNode is JsonInt pai ? (int)pai.Value : 0,
                ParamB = obj.TryGet("param_b", out JsonNode pbNode) && pbNode is JsonInt pbi ? (int)pbi.Value : 0,
                Args = args,
                Text = obj.TryGet("text", out JsonNode txNode) && txNode is JsonString txs ? txs.Value : null,
                Reason = obj.TryGet("reason", out JsonNode rsNode) && rsNode is JsonString rss ? rss.Value : null,
            };
            return true;
        }
    }
}
