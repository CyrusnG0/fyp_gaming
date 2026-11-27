using System.Collections.Generic;

namespace LuanShi.Engine
{
    public enum SpectatorState
    {
        NotStarted,
        Running,
        Paused,
        Completed,
        Failed,
    }

    /// <summary>One completed (or stopped) seat turn in a spectator pilot.</summary>
    public sealed class SpectatorTurnRecord
    {
        public int Season { get; internal set; }
        public string SeatId { get; internal set; }
        public string FactionName { get; internal set; }
        public string PersonaId { get; internal set; }
        public int Requests { get; internal set; }
        public int Actions { get; internal set; }
        public int Accepted { get; internal set; }
        public int Rejected { get; internal set; }
        public int Invalid { get; internal set; }
        public string LastSummary { get; internal set; }
        public string LastCommandJson { get; internal set; }
        public string LastResult { get; internal set; }
        public string EndedBy { get; internal set; }
        public EndReason EndReason { get; internal set; }
        public string EndReasonText { get; internal set; }
        /// <summary>Counts-only prompt-size failure report, or null when no size failure occurred.</summary>
        public string PromptSizeJson { get; internal set; }
    }

    /// <summary>
    /// Researcher/spectator-only aggregate read directly from canonical state.
    /// This value is NEVER passed into a model prompt; only the seat-filtered
    /// <see cref="Observation"/> built by <see cref="GameEngine.Observe"/> may enter a prompt.
    /// </summary>
    public sealed class SpectatorScore
    {
        public string SeatId { get; internal set; }
        public string FactionName { get; internal set; }
        public int Gold { get; internal set; }
        public int Food { get; internal set; }
        public int Population { get; internal set; }
        public int Garrison { get; internal set; }
        public int Cities { get; internal set; }
    }

    /// <summary>Researcher-only scoreboard captured immediately after one season resolves.</summary>
    public sealed class SpectatorSeasonScore
    {
        public int Season { get; internal set; }
        public IReadOnlyList<SpectatorScore> Scores { get; internal set; }
    }

    /// <summary>Aligned per-step spectator story &amp; evidence entry.</summary>
    public sealed class SpectatorActionEntry
    {
        public int Sequence { get; internal set; }
        public int Season { get; internal set; }
        public int RequestIndex { get; internal set; }
        public string SeatId { get; internal set; }
        public string FactionName { get; internal set; }
        public string PersonaId { get; internal set; }
        public string PlainAction { get; internal set; }
        public string CommandJson { get; internal set; }
        public bool ParseOk { get; internal set; }
        public bool ResultOk { get; internal set; }
        public bool ResultRecorded { get; internal set; }
        public string OutcomeLabel { get; internal set; }
        public string WrittenSummary { get; internal set; }
        public string WrittenReason { get; internal set; }
        public string ConsequencesSummary { get; internal set; }
        public Dictionary<string, string> ConsequencesBySeat { get; internal set; }
        public string PromptVersion { get; internal set; }
        public string ObservationHash { get; internal set; }
        public int? ObservationJsonChars { get; internal set; }
        public string SystemPrompt { get; internal set; }
        public string UserPrompt { get; internal set; }
        public string PromptExcerpt { get; internal set; }
        public string ResponseText { get; internal set; }
        public string ContextReportJson { get; internal set; }
        public string SpatialTruncationJson { get; internal set; }
        public string RecordedContextSummary { get; internal set; }
        public string InquiryQuerySummary { get; internal set; }
        public string InquiryResultPreview { get; internal set; }
        public bool IsStrategicNote { get; internal set; }
        public string StrategicNoteText { get; internal set; }
        public int? InputTokens { get; internal set; }
        public int? OutputTokens { get; internal set; }
        public int? ReasoningTokens { get; internal set; }
        public int? LatencyMs { get; internal set; }

        public string ExplanationOrNone()
            => DemoDisclosurePolicy.FormatModelExplanation(WrittenSummary, WrittenReason, null);

        public string ConsequenceForPerspective(string pinnedSeatId)
        {
            if (!string.IsNullOrEmpty(pinnedSeatId)
                && ConsequencesBySeat != null
                && ConsequencesBySeat.TryGetValue(pinnedSeatId, out string seatText))
            {
                return seatText;
            }
            return !string.IsNullOrEmpty(ConsequencesSummary) ? ConsequencesSummary : "Delta unavailable.";
        }
    }

    /// <summary>Observer-only snapshot of a completed runner request step for live spectator cards.</summary>
    internal sealed class LlmRunnerStepEvent
    {
        public int Season;
        public int RequestIndex;
        public string SeatId;
        public string FactionName;
        public string PersonaId;
        public string PromptVersion;
        public string ObservationHash;
        public int? ObservationJsonChars;
        public string SystemPrompt;
        public string UserPrompt;
        public string PromptExcerpt;
        public string ResponseText;
        public string ContextReportJson;
        public string SpatialTruncationJson;
        public bool ParseOk;
        public string CommandJson;
        public bool? ResultOk;
        public string ResultError;
        public string InquiryTool;
        public int? InquiryResultChars;
        public string InquiryQuerySummary;
        public string InquiryResultPreview;
        public bool IsStrategicNote;
        public string StrategicNoteText;
        public string ContextObsJson;
        public bool IsEndTurn;
        public bool IsProviderFailure;
        public bool IsCancelled;
        public bool IsEmptyResponse;
        public string ErrorKind;
        public string WrittenSummary;
        public string WrittenReason;
        public int? InputTokens;
        public int? OutputTokens;
        public int? ReasoningTokens;
        public int? LatencyMs;
    }
}
