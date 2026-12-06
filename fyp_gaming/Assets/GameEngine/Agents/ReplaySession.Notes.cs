using System;
using System.Collections.Generic;

namespace LuanShi.Engine
{
    public sealed partial class ReplaySession
    {
        public bool HasDeliberationNotesSupport()
        {
            if (_bundle?.Bootstrap?.Features != null && _bundle.Bootstrap.Features.Deliberation)
                return true;
            if (_bundle?.Requests != null)
            {
                for (int i = 0; i < _bundle.Requests.Count; i++)
                {
                    ReplayRequestRecord r = _bundle.Requests[i];
                    if (r == null) continue;
                    if (r.IsStrategicNote || !string.IsNullOrEmpty(r.ContextReportJson)) return true;
                    if (!string.IsNullOrEmpty(r.PromptVersion)
                        && r.PromptVersion.IndexOf("deliberation", StringComparison.OrdinalIgnoreCase) >= 0)
                        return true;
                }
            }
            return false;
        }

        public bool HasHistoricalNotesCaptureUnavailable()
        {
            if (HasDeliberationNotesSupport()) return false;
            if (_bundle?.Requests == null || _bundle.Requests.Count == 0) return true;
            for (int i = 0; i < _bundle.Requests.Count; i++)
            {
                ReplayRequestRecord r = _bundle.Requests[i];
                if (r != null && string.IsNullOrEmpty(r.ResponseContentText) && string.IsNullOrEmpty(r.RawModelText))
                    return true;
            }
            return false;
        }

        /// <summary>
        /// Model-authored strategic notes written by <paramref name="seatId"/> up to the last
        /// applied replay step. Strictly scoped to that seat and current playback progress;
        /// never returns another seat's notes or future unstepped notes.
        /// </summary>
        public List<DemoNoteEntry> VisibleNotesForSeat(string seatId)
        {
            var list = new List<DemoNoteEntry>();
            if (string.IsNullOrEmpty(seatId) || _bundle?.Requests == null || _lastAppliedRequestIndex < 0)
                return list;

            int maxIdx = Math.Min(_lastAppliedRequestIndex, _bundle.Requests.Count - 1);
            int latestValidPos = -1;
            for (int i = 0; i <= maxIdx; i++)
            {
                ReplayRequestRecord r = _bundle.Requests[i];
                if (r == null || !r.IsStrategicNote) continue;
                if (!string.Equals(r.SeatId, seatId, StringComparison.Ordinal)) continue;

                string fac = ResolveSeatName(r.SeatId);
                bool valid = r.ParseOk && r.NoteSavedOk;
                var entry = new DemoNoteEntry
                {
                    Sequence = i + 1,
                    Season = r.Season,
                    RequestIndex = r.RequestIndex,
                    TotalRequestsIndex = r.TotalRequests > 0 ? r.TotalRequests : (i + 1),
                    TurnToken = r.TurnToken,
                    SeatId = r.SeatId,
                    FactionName = fac,
                    Text = r.RecordedNoteText,
                    IsValid = valid,
                    ErrorCode = valid ? null : (r.ResultError ?? "invalid_note"),
                    IsLatestForSeat = false,
                    LinkedToNextPrompt = r.LinkedNoteInNextPrompt,
                    TrimmedByPromptAssembly = r.LinkedNoteTrimmedInNextPrompt,
                    NextPromptRequestNumber = r.LinkedNextRequestNumber,
                };
                if (valid) latestValidPos = list.Count;
                list.Add(entry);
            }
            if (latestValidPos >= 0) list[latestValidPos].IsLatestForSeat = true;
            return list;
        }

        private void AttachStepContextAndBoundary(ReplayFeedEvent evt, ReplayRequestRecord req,
            ReplayRequestRecord nextReq, bool isNote)
        {
            if (evt == null || req == null) return;
            evt.RecordedContextSummary = req.RecordedContextSummary;
            evt.IsInquiry = !string.IsNullOrEmpty(req.InquiryTool);
            evt.InquiryTool = req.InquiryTool;
            evt.InquiryResultChars = req.InquiryResultChars;
            evt.InquiryQuerySummary = req.InquiryQuerySummary;
            evt.LinkedInquiryResultText = req.LinkedInquiryResultText;
            evt.LinkedInquiryDeliveredToNextPrompt = req.LinkedInquiryDeliveredToNextPrompt;
            evt.IsStrategicNote = isNote || req.IsStrategicNote;
            evt.NoteSavedOk = req.NoteSavedOk;
            evt.RecordedNoteText = req.RecordedNoteText;
            evt.LinkedNoteInNextPrompt = req.LinkedNoteInNextPrompt;
            evt.LinkedNoteTrimmedInNextPrompt = req.LinkedNoteTrimmedInNextPrompt;
            evt.LinkedNextRequestNumber = req.LinkedNextRequestNumber;

            string viewedSeat = _currentSeatId ?? req.SeatId;
            evt.NextBoundarySummary = DemoInspectionFormatter.BuildNextBoundaryHint(
                req, nextReq, nextReq == null, ResolveSeatName(viewedSeat), null, ResolveSeatName);
        }
    }
}
