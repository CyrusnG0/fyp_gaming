using System.Collections.Generic;

namespace LuanShi.Engine
{
    /// <summary>
    /// Opt-in THINK -> ACT -> CLOSE reflection loop. Default OFF: with the flag unset the runner sends
    /// no THINK or CLOSE request, adds no prompt text and writes no loop record field.
    /// </summary>
    public sealed partial class LlmConfig
    {
        /// <summary>Key <c>enable_reflection_loop</c>. Requires <see cref="EnableDeliberation"/>.</summary>
        public bool EnableReflectionLoop;

        /// <summary>True only when the loop is requested and its deliberation prerequisite is on.</summary>
        public bool ReflectionLoopActive => EnableReflectionLoop && EnableDeliberation;

        /// <summary>
        /// Stable error codes when the configured caps cannot fit THINK + at least one action + CLOSE
        /// in one turn. Empty when the loop is off or the caps fit. A silently truncated loop would
        /// corrupt an ON/OFF comparison, so the runner refuses to start instead of repairing a value.
        /// The time checks are worst case: three requests that each run to the request timeout.
        /// </summary>
        public IReadOnlyList<string> ReflectionLoopStartupErrors()
        {
            var errors = new List<string>();
            if (!EnableReflectionLoop) return errors;
            if (!EnableDeliberation) errors.Add("reflection_loop_requires_deliberation");
            if (MaxRequestsPerTurn < 3) errors.Add("reflection_loop_requests_per_turn_below_3");
            if (MaxActionsPerTurn < 1) errors.Add("reflection_loop_actions_per_turn_below_1");
            if (MaxTotalRequests < 3) errors.Add("reflection_loop_total_requests_below_3");
            if (MaxInvalidPerTurn < 2) errors.Add("reflection_loop_invalid_per_turn_below_2");
            int perReply = MaxOutputTokens > 0 ? MaxOutputTokens : 400;
            if (MaxSessionOutputTokens > 0 && (long)MaxSessionOutputTokens < 3L * perReply)
                errors.Add("reflection_loop_session_output_tokens_too_small");
            if (RequestTimeoutMs > 0)
            {
                long worstCaseMs = 3L * RequestTimeoutMs;
                if (MaxTurnSeconds > 0 && MaxTurnSeconds * 1000L < worstCaseMs)
                    errors.Add("reflection_loop_turn_seconds_too_small");
                if (MaxSessionSeconds > 0 && MaxSessionSeconds * 1000L < worstCaseMs)
                    errors.Add("reflection_loop_session_seconds_too_small");
                if (MaxDeliberationTurnMillis > 0 && MaxDeliberationTurnMillis < worstCaseMs)
                    errors.Add("reflection_loop_deliberation_turn_millis_too_small");
            }
            return errors;
        }
    }
}
