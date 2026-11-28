using System;
using System.Collections.Generic;
using System.IO;

namespace LuanShi.Engine
{
    public enum ReplayProviderKind
    {
        Unknown,
        FakeOrScripted,
        Real,
    }

    /// <summary>
    /// Honest provider classification for a recorded match, derived strictly from recorded provider
    /// and model fields (Summary and per-request logs). Never guesses a provider from
    /// config_redacted or model names alone when provider evidence is missing.
    /// </summary>
    public sealed class ReplayProviderProvenance
    {
        public ReplayProviderKind Kind;
        public string Provider;
        public string Model;
        public string SummaryTag;
        public string DisplayLabel;
        public bool HasMixedProviders;

        public bool IsFakeOrScripted => Kind == ReplayProviderKind.FakeOrScripted;
        public bool IsUnknown => Kind == ReplayProviderKind.Unknown;
        public bool IsReal => Kind == ReplayProviderKind.Real;
    }

    public static class ReplayProviderProvenanceCheck
    {
        public static ReplayProviderProvenance Assess(ReplayBundle bundle)
            => Assess(bundle != null ? bundle.Summary : null, bundle != null ? bundle.Requests : null);

        public static ReplayProviderProvenance Assess(
            ReplaySummaryData summary,
            IReadOnlyList<ReplayRequestRecord> requests = null)
        {
            var providers = new List<string>();
            var models = new List<string>();

            AddDistinct(providers, NormalizeValue(summary != null ? summary.Provider : null));
            AddDistinct(models, NormalizeValue(summary != null ? summary.Model : null));

            if (requests != null)
            {
                for (int i = 0; i < requests.Count; i++)
                {
                    ReplayRequestRecord r = requests[i];
                    if (r == null) continue;
                    AddDistinct(providers, NormalizeValue(r.Provider));
                    AddDistinct(models, NormalizeValue(r.Model));
                }
            }

            bool hasFake = false;
            for (int i = 0; i < providers.Count; i++)
                if (IsFakeProviderToken(providers[i])) hasFake = true;
            for (int i = 0; i < models.Count; i++)
                if (IsFakeModelToken(models[i])) hasFake = true;

            string joinedProviders = providers.Count > 0 ? string.Join(", ", providers) : null;
            string joinedModels = models.Count > 0 ? string.Join(", ", models) : null;
            bool mixed = providers.Count > 1;

            if (hasFake)
            {
                string provText = joinedProviders ?? "fake";
                string detail = joinedModels != null ? provText + " / " + joinedModels : provText;
                return new ReplayProviderProvenance
                {
                    Kind = ReplayProviderKind.FakeOrScripted,
                    Provider = provText,
                    Model = joinedModels,
                    HasMixedProviders = mixed,
                    SummaryTag = "FAKE / SCRIPTED",
                    DisplayLabel = "FAKE / SCRIPTED (" + detail + " — synthetic responses, not a live model)",
                };
            }

            if (providers.Count > 0)
            {
                string tag = !string.IsNullOrEmpty(joinedModels) ? joinedProviders + " / " + joinedModels : joinedProviders;
                string mixedNote = mixed ? " (mixed recorded providers)" : "";
                return new ReplayProviderProvenance
                {
                    Kind = ReplayProviderKind.Real,
                    Provider = joinedProviders,
                    Model = joinedModels,
                    HasMixedProviders = mixed,
                    SummaryTag = tag,
                    DisplayLabel = "Recorded provider: " + tag + mixedNote,
                };
            }

            return new ReplayProviderProvenance
            {
                Kind = ReplayProviderKind.Unknown,
                Provider = null,
                Model = joinedModels,
                HasMixedProviders = false,
                SummaryTag = "Provider unknown",
                DisplayLabel = "Provider unknown (missing recorded provider evidence)",
            };
        }

        /// <summary>
        /// Reads only summary.json provider/model fields for chooser status without loading the full JSONL.
        /// Never throws and never inspects config_redacted.
        /// </summary>
        public static ReplayProviderProvenance AssessSummaryFile(string summaryPath)
        {
            if (string.IsNullOrEmpty(summaryPath) || !File.Exists(summaryPath)) return null;
            try
            {
                string text = File.ReadAllText(summaryPath);
                if (!StrictJson.TryParseLenientNumbers(text, out JsonNode root, out _) || !(root is JsonObject obj))
                    return null;
                string provider = obj.TryGet("provider", out JsonNode pn) && pn is JsonString ps ? ps.Value : null;
                string model = obj.TryGet("model", out JsonNode mn) && mn is JsonString ms ? ms.Value : null;
                return Assess(new ReplaySummaryData { Provider = provider, Model = model }, null);
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static bool IsFakeProviderToken(string value)
        {
            if (string.IsNullOrEmpty(value)) return false;
            return string.Equals(value, "fake", StringComparison.OrdinalIgnoreCase)
                || string.Equals(value, "scripted", StringComparison.OrdinalIgnoreCase)
                || value.StartsWith("fake-", StringComparison.OrdinalIgnoreCase)
                || value.StartsWith("scripted-", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsFakeModelToken(string value)
        {
            if (string.IsNullOrEmpty(value)) return false;
            return string.Equals(value, "fake-model", StringComparison.OrdinalIgnoreCase)
                || string.Equals(value, "fake-reasoning", StringComparison.OrdinalIgnoreCase)
                || string.Equals(value, "fake", StringComparison.OrdinalIgnoreCase)
                || string.Equals(value, "scripted", StringComparison.OrdinalIgnoreCase)
                || value.StartsWith("fake-", StringComparison.OrdinalIgnoreCase)
                || value.StartsWith("scripted-", StringComparison.OrdinalIgnoreCase);
        }

        private static string NormalizeValue(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return null;
            string trimmed = value.Trim();
            return string.Equals(trimmed, "unknown", StringComparison.OrdinalIgnoreCase) ? null : trimmed;
        }

        private static void AddDistinct(List<string> list, string value)
        {
            if (string.IsNullOrEmpty(value)) return;
            for (int i = 0; i < list.Count; i++)
                if (string.Equals(list[i], value, StringComparison.OrdinalIgnoreCase)) return;
            list.Add(value);
        }
    }
}
