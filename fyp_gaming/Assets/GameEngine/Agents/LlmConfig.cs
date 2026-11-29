using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace LuanShi.Engine
{
    /// <summary>
    /// Local LLM configuration. The API key is kept in a private field and is never part of
    /// ToString/Redacted, warnings or exceptions. <see cref="LoadFromFile"/> uses the B1
    /// StrictJson parser; a missing or malformed file degrades to defaults + environment values.
    /// </summary>
    public sealed partial class LlmConfig
    {
        public string Provider = "deepseek";
        public string BaseUrl = "https://api.deepseek.com";
        public string Model = "deepseek-flash";
        public string ApiKeyEnv = "LUANSHI_LLM_API_KEY";
        public bool JsonMode = true;

        /// <summary>
        /// Optional reasoning-effort request field, empty (absent from the request) by default.
        /// Provider-scoped: only the "deepseek" provider is documented to accept it, with the values
        /// none, low, high and max (none turns thinking off). Any other value or provider is a
        /// configuration error (see <see cref="ReasoningEffortError"/>), never silently ignored or
        /// replaced. Effort is not a token cap and gives no quality guarantee.
        /// </summary>
        public string ReasoningEffort = "";

        /// <summary>Opt-in: retry one empty length-limited reply per turn, within all existing budgets.</summary>
        public bool RetryEmptyLengthOncePerTurn;

        /// <summary>
        /// Opt-in, default OFF. When true the advertised MOVEMENT OPTIONS use the diversified selection
        /// (captures first, then cells spread across directions and path costs) instead of the cheapest
        /// cells first, even with spatial context and visible-route enforcement off. The set of legal
        /// marches and the engine's rules are unchanged; only which of the legal cells are listed
        /// changes. With visible routes enforced, listed cells also require a route through seen terrain.
        /// Recorded in the redacted config and every run record when set.
        /// </summary>
        public bool DiversifiedMarchOptions;

        /// <summary>
        /// Demo-scope opt-in, default OFF. When true, a model reply shaped as an investigation
        /// request may run the read-only manual_lookup tool and its bounded result is added to the
        /// next prompt. When false, the runner, prompt text and legacy action-only path are
        /// unchanged. No other inquiry tool is enabled by this flag.
        /// </summary>
        public bool EnableManualLookup;

        /// <summary>
        /// Opt-in per-country strategic personas, default OFF. When true, the prompt appends the
        /// advisory persona for the acting seat's trusted faction and uses prompt version
        /// <see cref="PromptBuilder.PersonaPromptVersion"/>. Rules, observations and validation are unchanged.
        /// </summary>
        public bool EnablePersonas;

        /// <summary>
        /// Opt-in attack and assault orders, default OFF. When true and the host can plan attacks
        /// (<see cref="IAttackPlanningHost"/>), the prompt appends the attack rules and lists the
        /// engine-computed attack_army / attack_city candidates, and the parser accepts those two
        /// orders. When false the prompt text, version, hash and parser vocabulary are unchanged.
        /// </summary>
        public bool EnableAttack;
        public bool EnableResearch;
        /// <summary>Opt-in conversion of owned city garrisons to field armies.</summary>
        public bool EnableGarrisonConversion;

        /// <summary>
        /// Opt-in action reference, default OFF: appends rules, costs and consequences for the orders
        /// this match enables (see <see cref="PromptBuilder.ActionReferenceAddendum"/>). Planning
        /// hosts only. When false the prompt text, version and hash are unchanged.
        /// </summary>
        public bool EnableActionReference;

        /// <summary>
        /// Opt-in unit-type recruitment, default OFF. When true the planning prompt states the four
        /// recruitable types with this match's costs and gates, the candidate list offers one recruit
        /// entry per type, and the parser accepts <c>args.unit_type</c> of any of the four — the same
        /// choice the human city panel offers. The engine still applies research, garrison, gold and
        /// population rules. When false the prompt text, version, hash and parser are unchanged.
        /// </summary>
        public bool EnableUnitTypes;

        /// <summary>
        /// Opt-in diplomacy orders, default OFF. When true the prompt appends the first-slice rules
        /// (send_message, propose_treaty, respond_treaty accept/reject), the seat-safe catalogue
        /// advertises those candidates from the acting seat's own observation, and the parser accepts
        /// their strict shapes, including one bounded message/offer note. Gift, war, betrayal and
        /// counteroffers stay unavailable. When false the prompt text, version, hash, catalogue and
        /// parser vocabulary are exactly as before.
        /// </summary>
        public bool EnableDiplomacy;

        /// <summary>Use visible-only route planning and admission for LLM marches.</summary>
        public bool RequireVisibleMarchRoutes;

        /// <summary>
        /// True when visible-route planning and admission are active — either explicitly via
        /// <see cref="RequireVisibleMarchRoutes"/> or implicitly because <see cref="SpatialContext"/>
        /// is enabled (which requires fog-safe visible-only pathing).
        /// </summary>
        public bool EffectiveVisibleMarchRoutes
            => RequireVisibleMarchRoutes || (SpatialContext != null && SpatialContext.IsEnabled);

        /// <summary>
        /// Opt-in spatial map context configuration, default OFF (<see cref="SpatialDetailLevel.Off"/>).
        /// </summary>
        public SpatialContextOptions SpatialContext = new SpatialContextOptions();

        /// <summary>
        /// Opt-in production deliberation, default OFF. When true the runner accepts the four strict
        /// read-only inquiry tools (manual_lookup, inspect_entity, search_history, recall_memory) and a
        /// bounded private strategic note, and enforces one shared per-match
        /// <see cref="DeliberationBudgetLedger"/> instead of only the legacy request counters. Reads
        /// spend no command point and no accepted-action slot. When false every existing prompt,
        /// default and runner path is unchanged.
        /// </summary>
        public bool EnableDeliberation;

        // ---- deliberation-only bounds (read only when EnableDeliberation is true) ----------
        /// <summary>Read-only inquiry admissions allowed per seat turn.</summary>
        public int MaxInquiriesPerTurn = 4;

        /// <summary>Read-only inquiry admissions allowed across all seats in one ledger/session.</summary>
        public int MaxInquiriesPerSession = 20;

        /// <summary>
        /// Accepted game actions allowed across all seats in one ledger/session. Zero or negative
        /// means "no session action cap" (the per-turn accepted-action cap still applies). This is
        /// separate from <see cref="MaxActionsPerTurn"/>, which is the per-turn accepted-action cap.
        /// </summary>
        public int MaxAcceptedActionsPerSession;

        /// <summary>
        /// Optional host cap on characters in one strategic note. The default is
        /// <see cref="LlmStrategicNoteRules.Unlimited"/>: the game imposes no per-note length limit
        /// (provider output limits and the prompt budget still apply and are reported). A positive
        /// value rejects a longer note (note_too_long); zero has always meant "reject every note",
        /// not "unlimited", and still does. JSON: an integer, or the text "unlimited".
        /// </summary>
        public int MaxNoteChars = LlmStrategicNoteRules.Unlimited;

        /// <summary>True when notes have no game-imposed length limit.</summary>
        public bool NoteCharsUnlimited => MaxNoteChars == LlmStrategicNoteRules.Unlimited;

        /// <summary>How many earlier inquiry results stay in the private per-seat retention window.</summary>
        public int MaxRetainedInquiryResults = 4;

        /// <summary>Hard character cap for one serialized inquiry result before it reaches a prompt.</summary>
        public int InquiryMaxResponseChars = InvestigationOptions.Defaults().MaxResponseChars;

        /// <summary>
        /// Optional host-supplied input-token bound for one request, used only to reserve ledger
        /// budget. Zero means "no bound supplied"; request-limited policies do not require one.
        /// This is a reservation hint, NOT an enforced token cap: the runner never truncates a prompt
        /// or refuses a response because of it, and settlement records the provider's reported usage.
        /// </summary>
        public int DeliberationInputTokenBound;

        /// <summary>
        /// Optional per-turn wall-time cap in milliseconds for the deliberation ledger. Zero or
        /// negative means the ledger adds no wall-time cap; <see cref="MaxTurnSeconds"/> still
        /// bounds the runner itself. A positive value also stops the turn, including an in-flight
        /// provider request, once the turn clock reaches it (end reason TurnTimeLimit).
        /// </summary>
        public int MaxDeliberationTurnMillis;

        public int MaxRequestsPerTurn = 6;
        public int MaxActionsPerTurn = 5;
        public int MaxInvalidPerTurn = 2;
        public int MaxTurnSeconds = 60;
        public int RequestTimeoutMs = 25000;

        /// <summary>
        /// Opt-in: ask the provider to stream the reply (server-sent events) and reassemble it. A long
        /// non-streaming reply sends no bytes until it is complete, which a proxy or CDN can cut off
        /// (observed at about 60 s). Default false keeps every request and record byte-identical.
        /// </summary>
        public bool StreamResponse;
        public int MaxOutputTokens = 400;

        /// <summary>
        /// Whole-session request cap (default 60, the user-approved demo budget). This is the only
        /// spend bound when prices are not configured.
        /// </summary>
        public int MaxTotalRequests = 60;

        public double? UsdPerMTokIn;
        public double? UsdPerMTokOut;

        /// <summary>
        /// Optional hard dollar cap. When set, both per-million-token prices are required and a
        /// response with uncounted usage fails the turn closed with "usd budget unknown" instead of
        /// skipping the check. Without prices <see cref="MaxTotalRequests"/> alone bounds spend.
        /// </summary>
        public double? MaxUsd;

        private readonly Dictionary<string, string> _personaOverrides =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public IReadOnlyDictionary<string, string> PersonaOverrides => _personaOverrides;

        public void SetPersonaOverride(string factionOrSeatKey, string personaId)
        {
            if (string.IsNullOrWhiteSpace(factionOrSeatKey)) return;
            string key = factionOrSeatKey.Trim();
            if (string.IsNullOrWhiteSpace(personaId))
                _personaOverrides.Remove(key);
            else
                _personaOverrides[key] = personaId.Trim();
        }

        public bool TryGetPersonaOverride(string factionOrSeatKey, out string personaId)
        {
            personaId = null;
            if (string.IsNullOrWhiteSpace(factionOrSeatKey)) return false;
            return _personaOverrides.TryGetValue(factionOrSeatKey.Trim(), out personaId);
        }

        private string _apiKey;

        /// <summary>True when a key came from the file or an environment variable; the key is not exposed.</summary>
        public bool HasApiKey => !string.IsNullOrEmpty(_apiKey);

        /// <summary>Human-readable, secret-free diagnostic from the last load (never file contents).</summary>
        public string LoadWarning { get; private set; }

        public static LlmConfig Load()
        {
            return LoadFromFile(null);
        }

        /// <summary>
        /// File first, then environment override. Recognised snake_case keys are provider, base_url,
        /// model, api_key, api_key_env, json_mode, max_requests_per_turn, max_actions_per_turn,
        /// max_invalid_per_turn, max_turn_seconds, request_timeout_ms, max_output_tokens,
        /// max_total_requests, usd_per_mtok_in, usd_per_mtok_out, max_usd, reasoning_effort,
        /// diversified_march_options, enable_manual_lookup,
        /// enable_personas, enable_attack, enable_research, enable_garrison_conversion,
        /// enable_diplomacy, personas, and the
        /// deliberation-only keys
        /// enable_deliberation, max_inquiries_per_turn, max_inquiries_per_session,
        /// max_accepted_actions_per_session, max_note_chars, max_retained_inquiry_results,
        /// inquiry_max_response_chars, deliberation_input_token_bound,
        /// max_deliberation_turn_millis, and the opt-in experiment keys experiment_profile,
        /// max_session_seconds, max_session_input_tokens, max_session_output_tokens,
        /// max_prompt_chars, context_history_items, context_memory_chars, context_event_items,
        /// context_cross_turn_inquiry_results, context_inquiry_chars (see LlmConfig.Experiment.cs).
        /// </summary>
        public static LlmConfig LoadFromFile(string path)
        {
            var cfg = new LlmConfig();
            if (!string.IsNullOrWhiteSpace(path) && File.Exists(path))
            {
                try
                {
                    string text = File.ReadAllText(path);
                    if (StrictJson.TryParse(text, out JsonNode root, out _) && root is JsonObject obj)
                        cfg.ApplyFile(obj);
                    else
                        cfg.LoadWarning = "config file contains invalid JSON; using defaults";
                }
                catch (Exception)
                {
                    // Do not include exception text: it may contain the path or file contents.
                    cfg.LoadWarning = "config file could not be read; using defaults";
                }
            }

            cfg.ApplyEnvironment();
            return cfg;
        }

        /// <summary>Description safe for logs/UI. It contains only whether a key is present.</summary>
        public string Redacted()
        {
            var sb = new StringBuilder(256);
            sb.Append("provider=").Append(Provider);
            sb.Append("; base_url=").Append(BaseUrl);
            sb.Append("; model=").Append(Model);
            sb.Append("; api_key=").Append(HasApiKey ? "<set>" : "<missing>");
            sb.Append("; api_key_env=").Append(ApiKeyEnv);
            sb.Append("; json_mode=").Append(JsonMode ? "true" : "false");
            sb.Append("; requests/turn=").Append(MaxRequestsPerTurn.ToString(CultureInfo.InvariantCulture));
            sb.Append("; actions/turn=").Append(MaxActionsPerTurn.ToString(CultureInfo.InvariantCulture));
            sb.Append("; invalid/turn=").Append(MaxInvalidPerTurn.ToString(CultureInfo.InvariantCulture));
            sb.Append("; max_turn_seconds=").Append(MaxTurnSeconds.ToString(CultureInfo.InvariantCulture));
            sb.Append("; request_timeout_ms=").Append(RequestTimeoutMs.ToString(CultureInfo.InvariantCulture));
            if (StreamResponse) sb.Append("; stream_response=true");
            sb.Append("; max_output_tokens=").Append(MaxOutputTokens.ToString(CultureInfo.InvariantCulture));
            // Written only when set, so a default configuration keeps its exact historical text.
            if (DiversifiedMarchOptions) sb.Append("; march_options=diversified");
            if (!string.IsNullOrEmpty(ReasoningEffort))
                sb.Append("; reasoning_effort=")
                  .Append(ReasoningEffortError == null ? ReasoningEffort : "invalid");
            if (RetryEmptyLengthOncePerTurn) sb.Append("; retry_empty_length_once_per_turn=true");
            if (EnableReflectionLoop) sb.Append("; reflection_loop=true");
            sb.Append("; max_total_requests=").Append(MaxTotalRequests.ToString(CultureInfo.InvariantCulture));
            sb.Append("; usd_per_mtok_in=").Append(Number(UsdPerMTokIn));
            sb.Append("; usd_per_mtok_out=").Append(Number(UsdPerMTokOut));
            sb.Append("; max_usd=").Append(Number(MaxUsd));
            // Appending only when enabled keeps the legacy disabled diagnostic byte-for-byte unchanged.
            if (EnableManualLookup) sb.Append("; manual_lookup=true");
            if (EnablePersonas) sb.Append("; personas=true");
            if (EnableAttack) sb.Append("; attack=true");
            if (EnableResearch) sb.Append("; research=true");
            if (EnableGarrisonConversion) sb.Append("; garrison_conversion=true");
            if (EnableActionReference) sb.Append("; action_reference=true");
            if (EnableUnitTypes) sb.Append("; unit_types=true");
            if (EnableDiplomacy) sb.Append("; diplomacy=true");
            if (RequireVisibleMarchRoutes) sb.Append("; visible_march_routes=true");
            else if (EffectiveVisibleMarchRoutes) sb.Append("; visible_march_routes=enforced_by_spatial");
            if (SpatialContext != null && SpatialContext.IsEnabled)
                sb.Append("; spatial=").Append(SpatialContext.LevelKey());
            // Only enabled deliberation adds text, so the legacy diagnostic stays byte-identical.
            if (EnableDeliberation)
            {
                sb.Append("; deliberation=true");
                sb.Append("; inquiries/turn=").Append(MaxInquiriesPerTurn.ToString(CultureInfo.InvariantCulture));
                sb.Append("; inquiries/session=").Append(MaxInquiriesPerSession.ToString(CultureInfo.InvariantCulture));
                sb.Append("; accepted_actions/session=").Append(
                    MaxAcceptedActionsPerSession > 0
                        ? MaxAcceptedActionsPerSession.ToString(CultureInfo.InvariantCulture)
                        : "none");
                sb.Append("; note_chars=").Append(NoteCharsUnlimited
                    ? "unlimited" : MaxNoteChars.ToString(CultureInfo.InvariantCulture));
                sb.Append("; retained_inquiries=").Append(
                    MaxRetainedInquiryResults.ToString(CultureInfo.InvariantCulture));
            }
            AppendExperimentRedacted(sb);
            AppendPromptLimitRedacted(sb);
            return sb.ToString();
        }

        public override string ToString() => Redacted();

        internal string ApiKeyValue => _apiKey;

        private void ApplyFile(JsonObject obj)
        {
            foreach (var field in obj.Items)
            {
                switch (field.Key)
                {
                    case "provider": Provider = Text(field.Value, Provider); break;
                    case "base_url": BaseUrl = Text(field.Value, BaseUrl); break;
                    case "model": Model = Text(field.Value, Model); break;
                    case "api_key": _apiKey = CleanKey(Text(field.Value, _apiKey)); break;
                    case "api_key_env": ApiKeyEnv = Text(field.Value, ApiKeyEnv); break;
                    case "json_mode": JsonMode = Bool(field.Value, JsonMode); break;
                    case "max_requests_per_turn": MaxRequestsPerTurn = Int(field.Value, MaxRequestsPerTurn); break;
                    case "max_actions_per_turn": MaxActionsPerTurn = Int(field.Value, MaxActionsPerTurn); break;
                    case "max_invalid_per_turn": MaxInvalidPerTurn = Int(field.Value, MaxInvalidPerTurn); break;
                    case "max_turn_seconds": MaxTurnSeconds = Int(field.Value, MaxTurnSeconds); break;
                    case "diversified_march_options":
                        DiversifiedMarchOptions = Bool(field.Value, DiversifiedMarchOptions); break;
                    case "reasoning_effort":
                        // A non-string value is kept as a marker so validation refuses it explicitly.
                        ReasoningEffort = field.Value is JsonString effort
                            ? effort.Value.Trim().ToLowerInvariant() : "<non-string>";
                        break;
                    case "stream_response": StreamResponse = Bool(field.Value, StreamResponse); break;
                    case "request_timeout_ms": RequestTimeoutMs = Int(field.Value, RequestTimeoutMs); break;
                    case "max_output_tokens": MaxOutputTokens = Int(field.Value, MaxOutputTokens); break;
                    case "retry_empty_length_once_per_turn":
                        RetryEmptyLengthOncePerTurn = Bool(field.Value, RetryEmptyLengthOncePerTurn); break;
                    case "max_total_requests": MaxTotalRequests = Int(field.Value, MaxTotalRequests); break;
                    case "usd_per_mtok_in": UsdPerMTokIn = Number(field.Value, UsdPerMTokIn); break;
                    case "usd_per_mtok_out": UsdPerMTokOut = Number(field.Value, UsdPerMTokOut); break;
                    case "max_usd": MaxUsd = Number(field.Value, MaxUsd); break;
                    case "enable_manual_lookup":
                        EnableManualLookup = Bool(field.Value, EnableManualLookup); break;
                    case "enable_personas":
                        EnablePersonas = Bool(field.Value, EnablePersonas); break;
                    case "require_visible_march_routes":
                        RequireVisibleMarchRoutes = Bool(field.Value, RequireVisibleMarchRoutes); break;
                    case "enable_research":
                        EnableResearch = Bool(field.Value, EnableResearch); break;
                    case "enable_garrison_conversion":
                        EnableGarrisonConversion = Bool(field.Value, EnableGarrisonConversion); break;
                    case "enable_action_reference":
                        EnableActionReference = Bool(field.Value, EnableActionReference); break;
                    case "enable_unit_types":
                        EnableUnitTypes = Bool(field.Value, EnableUnitTypes); break;
                    case "enable_diplomacy":
                        EnableDiplomacy = Bool(field.Value, EnableDiplomacy); break;
                    case "spatial_level":
                        if (SpatialContext == null) SpatialContext = new SpatialContextOptions();
                        string lvl = Text(field.Value, null);
                        if (string.Equals(lvl, "rich", StringComparison.OrdinalIgnoreCase))
                            SpatialContext.Level = SpatialDetailLevel.Rich;
                        else if (string.Equals(lvl, "standard", StringComparison.OrdinalIgnoreCase))
                            SpatialContext.Level = SpatialDetailLevel.Standard;
                        else if (string.Equals(lvl, "off", StringComparison.OrdinalIgnoreCase))
                            SpatialContext.Level = SpatialDetailLevel.Off;
                        break;
                    case "spatial_provider_char_limit":
                        if (SpatialContext == null) SpatialContext = new SpatialContextOptions();
                        SpatialContext.ProviderCharLimit = Int(field.Value, SpatialContext.ProviderCharLimit);
                        break;
                    case "spatial_max_section_chars":
                        if (SpatialContext == null) SpatialContext = new SpatialContextOptions();
                        SpatialContext.MaxSectionChars = Int(field.Value, SpatialContext.MaxSectionChars);
                        break;
                    case "spatial_max_move_options_per_army":
                        if (SpatialContext == null) SpatialContext = new SpatialContextOptions();
                        SpatialContext.MaxMoveOptionsPerArmy = Int(field.Value, SpatialContext.MaxMoveOptionsPerArmy);
                        break;
                    case "spatial_include_visible_rows":
                        if (SpatialContext == null) SpatialContext = new SpatialContextOptions();
                        SpatialContext.IncludeVisibleCellRanges = Bool(field.Value, SpatialContext.IncludeVisibleCellRanges);
                        break;
                    case "enable_attack":
                        EnableAttack = Bool(field.Value, EnableAttack); break;
                    case "enable_deliberation":
                        EnableDeliberation = Bool(field.Value, EnableDeliberation); break;
                    case "enable_reflection_loop":
                        EnableReflectionLoop = Bool(field.Value, EnableReflectionLoop); break;
                    case "max_inquiries_per_turn":
                        MaxInquiriesPerTurn = Int(field.Value, MaxInquiriesPerTurn); break;
                    case "max_inquiries_per_session":
                        MaxInquiriesPerSession = Int(field.Value, MaxInquiriesPerSession); break;
                    case "max_accepted_actions_per_session":
                        MaxAcceptedActionsPerSession = Int(field.Value, MaxAcceptedActionsPerSession); break;
                    case "max_note_chars":
                        MaxNoteChars = NoteChars(field.Value, MaxNoteChars); break;
                    case "max_retained_inquiry_results":
                        MaxRetainedInquiryResults = Int(field.Value, MaxRetainedInquiryResults); break;
                    case "inquiry_max_response_chars":
                        InquiryMaxResponseChars = Int(field.Value, InquiryMaxResponseChars); break;
                    case "deliberation_input_token_bound":
                        DeliberationInputTokenBound = Int(field.Value, DeliberationInputTokenBound); break;
                    case "max_deliberation_turn_millis":
                        MaxDeliberationTurnMillis = Int(field.Value, MaxDeliberationTurnMillis); break;
                    case "personas":
                        if (field.Value is JsonObject personasObj)
                        {
                            foreach (var item in personasObj.Items)
                            {
                                if (item.Value is JsonString str && !string.IsNullOrWhiteSpace(str.Value))
                                    SetPersonaOverride(item.Key, str.Value);
                            }
                        }
                        break;
                    default:
                        ApplyExperimentKey(field.Key, field.Value);
                        break;
                }
            }
        }

        private void ApplyEnvironment()
        {
            string model = Environment.GetEnvironmentVariable("LUANSHI_LLM_MODEL");
            if (!string.IsNullOrEmpty(model)) Model = model.Trim();

            string baseUrl = Environment.GetEnvironmentVariable("LUANSHI_LLM_BASE_URL");
            if (!string.IsNullOrEmpty(baseUrl)) BaseUrl = baseUrl.Trim();

            string direct = Environment.GetEnvironmentVariable("LUANSHI_LLM_API_KEY");
            string named = string.IsNullOrEmpty(ApiKeyEnv)
                ? null
                : Environment.GetEnvironmentVariable(ApiKeyEnv);
            if (!string.IsNullOrEmpty(direct)) _apiKey = direct.Trim();
            else if (!string.IsNullOrEmpty(named)) _apiKey = named.Trim();
        }

        private static string CleanKey(string value)
            => string.IsNullOrEmpty(value) ? null : value.Trim();

        private static string Text(JsonNode node, string fallback)
        {
            var text = node as JsonString;
            return text == null ? fallback : text.Value;
        }

        private static bool Bool(JsonNode node, bool fallback)
        {
            var value = node as JsonBool;
            return value == null ? fallback : value.Value;
        }

        private static int NoteChars(JsonNode node, int fallback)
            => node is JsonString text && string.Equals(text.Value, "unlimited", StringComparison.Ordinal)
                ? LlmStrategicNoteRules.Unlimited
                : Int(node, fallback);

        private static int Int(JsonNode node, int fallback)
        {
            var value = node as JsonInt;
            if (value == null || value.Value < 0 || value.Value > int.MaxValue) return fallback;
            return (int)value.Value;
        }

        /// <summary>
        /// StrictJson intentionally accepts integers only. Prices may therefore be written as an
        /// integer or a decimal string (for example "0.27"); absent/invalid values stay null.
        /// </summary>
        private static double? Number(JsonNode node, double? fallback)
        {
            var integer = node as JsonInt;
            if (integer != null) return integer.Value < 0 ? fallback : (double)integer.Value;
            var text = node as JsonString;
            if (text != null
                && double.TryParse(text.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double value)
                && value >= 0)
                return value;
            return fallback;
        }

        private static string Number(double? value)
            => value.HasValue ? value.Value.ToString("0.######", CultureInfo.InvariantCulture) : "unknown";
    }
}
