namespace LuanShi.Engine
{
    public sealed partial class LlmConfig
    {
        /// <summary>The effort values DeepSeek's chat-completions schema lists (api-docs.deepseek.com).</summary>
        public static readonly string[] DeepSeekReasoningEfforts = { "none", "low", "high", "max" };

        /// <summary>
        /// Stable error code when <see cref="ReasoningEffort"/> is set but cannot be sent as written;
        /// null when it is unset or valid for the configured provider. DeepSeek's server also maps
        /// minimal/medium/xhigh/ultra onto other levels, so those are refused here: the recorded value
        /// must be the level that actually ran. Other providers have no documented support, so any value
        /// is refused rather than guessed.
        /// </summary>
        public string ReasoningEffortError
        {
            get
            {
                if (string.IsNullOrEmpty(ReasoningEffort)) return null;
                string provider = string.IsNullOrEmpty(Provider) ? "deepseek" : Provider.Trim().ToLowerInvariant();
                if (provider != "deepseek") return "reasoning_effort_unsupported_provider";
                foreach (string value in DeepSeekReasoningEfforts)
                    if (value == ReasoningEffort) return null;
                return "reasoning_effort_invalid_value";
            }
        }

        /// <summary>The effort actually sent with each request, or "" when none is.</summary>
        public string EffectiveReasoningEffort
            => !string.IsNullOrEmpty(ReasoningEffort) && ReasoningEffortError == null ? ReasoningEffort : "";
    }
}
