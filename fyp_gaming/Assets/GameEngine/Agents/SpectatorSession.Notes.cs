using System;
using System.Collections.Generic;

namespace LuanShi.Engine
{
    public sealed partial class SpectatorSession
    {
        private readonly List<DemoNoteEntry> _recordedNotes = new List<DemoNoteEntry>();

        public bool HasDeliberationNotesSupport(LlmConfig config)
            => (config != null && config.EnableDeliberation) || (_runner != null && _runner.DeliberationActive);

        /// <summary>
        /// Model-authored strategic notes written live by <paramref name="seatId"/> during this
        /// spectator session. Strictly scoped to that seat and current match.
        /// </summary>
        public List<DemoNoteEntry> VisibleNotesForSeat(string seatId)
        {
            var list = new List<DemoNoteEntry>();
            if (string.IsNullOrEmpty(seatId)) return list;
            int latestValidPos = -1;
            for (int i = 0; i < _recordedNotes.Count; i++)
            {
                DemoNoteEntry src = _recordedNotes[i];
                if (src == null || !string.Equals(src.SeatId, seatId, StringComparison.Ordinal)) continue;
                var copy = new DemoNoteEntry
                {
                    Sequence = src.Sequence,
                    Season = src.Season,
                    RequestIndex = src.RequestIndex,
                    TotalRequestsIndex = src.TotalRequestsIndex,
                    TurnToken = src.TurnToken,
                    SeatId = src.SeatId,
                    FactionName = src.FactionName,
                    Text = src.Text,
                    IsValid = src.IsValid,
                    ErrorCode = src.ErrorCode,
                    IsLatestForSeat = false,
                };
                if (copy.IsValid) latestValidPos = list.Count;
                list.Add(copy);
            }
            if (latestValidPos >= 0) list[latestValidPos].IsLatestForSeat = true;
            return list;
        }

        private void RecordLiveNoteEntry(LlmRunnerStepEvent step, string facName)
        {
            if (step == null || !step.IsStrategicNote) return;
            _recordedNotes.Add(new DemoNoteEntry
            {
                Sequence = _recordedNotes.Count + 1,
                Season = step.Season,
                RequestIndex = step.RequestIndex,
                TotalRequestsIndex = _runner != null ? _runner.TotalRequests : step.RequestIndex,
                SeatId = step.SeatId,
                FactionName = facName,
                Text = step.StrategicNoteText,
                IsValid = step.ParseOk && string.IsNullOrEmpty(step.ResultError),
                ErrorCode = step.ParseOk && string.IsNullOrEmpty(step.ResultError)
                    ? null : (step.ResultError ?? "invalid_note"),
            });
        }
    }
}
