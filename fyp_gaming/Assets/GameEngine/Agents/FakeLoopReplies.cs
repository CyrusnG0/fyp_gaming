using System;

namespace LuanShi.Engine
{
    /// <summary>
    /// FAKE reply script for a THINK -> ACT -> CLOSE rehearsal. Every reply is computed when the request
    /// arrives and depends only on the stage named in the prompt and the seat that is acting, so the
    /// slots are interchangeable between seats. Each seat's notes carry that seat's own marker
    /// (TN-seat-N-sS for THINK, CN-seat-N-sS for CLOSE), which lets a rehearsal prove that one seat's
    /// private note never reaches the other seat's prompt. Provider traffic is never involved.
    /// </summary>
    public sealed class FakeLoopReplies
    {
        public const string ThinkMarker = "TN-";
        public const string CloseMarker = "CN-";
        /// <summary>THINK + order + end_turn + CLOSE is four; two spare slots absorb a retry.</summary>
        public const int SlotsPerSeatTurn = 6;

        private readonly GameEngine _engine;

        public FakeLoopReplies(GameEngine engine)
        {
            _engine = engine ?? throw new ArgumentNullException(nameof(engine));
        }

        public static string StageOf(LlmRequest req)
        {
            string text = (req.User ?? "") + "\n" + (req.System ?? "");
            if (text.Contains("TURN STAGE: THINK")) return "think";
            if (text.Contains("TURN STAGE: CLOSE")) return "close";
            return "act";
        }

        /// <summary>The acting seat: the observation's own seat_id, the first one in the user text.</summary>
        public static string SeatOf(LlmRequest req)
        {
            string text = req.User ?? "";
            const string key = "\"seat_id\":\"";
            int at = text.IndexOf(key, StringComparison.Ordinal);
            if (at < 0) return "";
            int start = at + key.Length;
            int end = text.IndexOf('"', start);
            return end < 0 ? "" : text.Substring(start, end - start);
        }

        /// <summary>The season of that same observation, read right after its seat_id.</summary>
        public static string SeasonOf(LlmRequest req)
        {
            string text = req.User ?? "";
            int at = text.IndexOf("\"seat_id\":\"", StringComparison.Ordinal);
            if (at < 0) return "";
            const string key = "\"season\":";
            int k = text.IndexOf(key, at, StringComparison.Ordinal);
            if (k < 0) return "";
            int start = k + key.Length, end = start;
            while (end < text.Length && char.IsDigit(text[end])) end++;
            return text.Substring(start, end - start);
        }

        public string Reply(LlmRequest req)
        {
            string seat = SeatOf(req);
            string season = SeasonOf(req);
            switch (StageOf(req))
            {
                case "think":
                    return "{\"note\":\"" + ThinkMarker + seat + "-s" + season + ": plan to train at home, then close\"}";
                case "close":
                    return "{\"note\":\"" + CloseMarker + seat + "-s" + season + ": trained, ending the turn\"}";
            }
            if ((req.User ?? "").Contains("LAST ACTION RESULT")) return "{\"type\":\"end_turn\"}";
            CityState own = string.IsNullOrEmpty(seat) ? null : _engine.State.Cities.Find(c => c.OwnerSeatId == seat);
            return own == null
                ? "{\"type\":\"end_turn\"}"
                : "{\"type\":\"train\",\"target_id\":\"" + own.Id + "\"}";
        }

        public void Enqueue(FakeLlmTransport fake, int slots, int delayMs = 0)
        {
            if (fake == null) throw new ArgumentNullException(nameof(fake));
            for (int i = 0; i < slots; i++) fake.EnqueueDynamic(Reply, delayMs, 120, 20);
        }
    }
}
