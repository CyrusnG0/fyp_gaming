using System;
using System.Globalization;

namespace LuanShi.Engine
{
    /// <summary>
    /// Prompt material for the opt-in THINK -> ACT -> CLOSE reflection loop. Everything here is used
    /// only when <see cref="LlmConfig.ReflectionLoopActive"/>; with the loop off no byte of it
    /// reaches a prompt, a version string or a schema hash. Both seats receive identical text.
    /// </summary>
    public static partial class PromptBuilder
    {
        public const string LoopVersionSuffix = "+loop-1";

        /// <summary>Marker that starts every stage block, so a record or a test can find the stage.</summary>
        public const string LoopStageMarker = "TURN STAGE: ";

        private const string LoopAddendum =
            "\n\nREFLECTION LOOP (each of your turns has three stages):\n" +
            "- THINK: your first request of the turn. No order is executed. Reply with one note object " +
            "{\"note\":\"<text>\"} that refreshes your private strategic note, answering: (1) what changed " +
            "since your last turn, (2) your current plan and its next milestone, (3) what you do not know " +
            "but might matter. You may state your first intended action in the note; it is not executed " +
            "there. One read-only inquiry may come first if you need it.\n" +
            "- ACT: choose orders as usual. After an order the next request opens with the engine-confirmed " +
            "result and what changed in your own view. Anything outside your view is unknown, and an " +
            "entity that is no longer visible has not necessarily been destroyed.\n" +
            "- CLOSE: after your last order (or end_turn) one more request may be offered. No order is " +
            "executed in it. Reply with one note object, or end_turn to skip. A note is saved only if that " +
            "request is made and completes; it is not guaranteed.\n" +
            "- Every stage uses a counted request. THINK and CLOSE are not free and do not make an order " +
            "more or less likely to succeed.";

        public static string ReflectionLoopAddendum => LoopAddendum;

        /// <summary>Appends the loop identity to the system prompt and version (loop on only).</summary>
        public static void ApplyReflectionLoop(ref string system, ref string version)
        {
            system += LoopAddendum;
            version += LoopVersionSuffix;
        }

        public static string ThinkStageSection(int requestsLeft)
            => "\n" + LoopStageMarker + "THINK. Requests left this turn: "
               + Math.Max(0, requestsLeft).ToString(CultureInfo.InvariantCulture)
               + ". No order or end_turn is executed in this stage.\n"
               + "Reply with exactly one object {\"note\":\"<text>\"}. Start from your previous note if you "
               + "have one (what still holds, what changed), then answer: (1) what changed since your last "
               + "turn, (2) your current plan and its next milestone, (3) what you do not know but might "
               + "matter. Plain text, no line breaks. Your ACT stage follows once the note is saved.\n";

        public static string ActStageSection()
            => "\n" + LoopStageMarker + "ACT. Choose your order(s) as usual. After the last order, or "
               + "end_turn, a CLOSE request may follow; it executes nothing.\n";

        public static string CloseStageSection(string why)
            => "\n" + LoopStageMarker + "CLOSE. Your orders for this turn are finished (" + (why ?? "turn ended")
               + "). No order is executed in this request. Reply with one object {\"note\":\"<text>\"} "
               + "to carry forward what matters for your next turn, or {\"type\":\"end_turn\"} to skip. "
               + "A note is saved only if this request completes; it is not guaranteed.\n";
    }
}
