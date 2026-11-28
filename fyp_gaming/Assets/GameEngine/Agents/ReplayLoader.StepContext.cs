using System;
using System.Collections.Generic;

namespace LuanShi.Engine
{
    public static partial class ReplayLoader
    {
        private static void PopulateStepContextMetadata(ReplayRequestRecord rec)
        {
            if (rec == null) return;
            string replySource = !string.IsNullOrEmpty(rec.ResponseContentText)
                ? rec.ResponseContentText
                : rec.RawModelText;

            if (!string.IsNullOrEmpty(rec.InquiryTool))
            {
                rec.InquiryQuerySummary = DemoInspectionExtractor.ExtractInquiryQuerySummary(
                    replySource, rec.InquiryTool);
            }

            if (DemoInspectionExtractor.TryExtractStrategicNote(replySource, out string noteText, out bool isNoteShape))
            {
                rec.IsStrategicNote = isNoteShape;
                rec.RecordedNoteText = SanitizePromptText(noteText);
                rec.NoteSavedOk = rec.ParseOk && !rec.ResultRecorded && string.IsNullOrEmpty(rec.ResultError);
            }
            else if (isNoteShape)
            {
                rec.IsStrategicNote = true;
                rec.NoteSavedOk = false;
            }

            rec.RecordedContextSummary = DemoInspectionExtractor.BuildRecordedContextSummary(
                rec.SeatId,
                rec.ObservationJson,
                rec.ContextReportJson,
                rec.SpatialTruncationJson,
                rec.RecordedObservationEventsIncluded,
                rec.RecordedObservationEventsAvailable);
        }

        private static void LinkSubsequentPromptContext(List<ReplayRequestRecord> requests)
        {
            if (requests == null || requests.Count < 2) return;
            for (int i = 0; i < requests.Count - 1; i++)
            {
                ReplayRequestRecord cur = requests[i];
                if (cur == null) continue;

                // Read-only inquiry result can only enter the immediately following request of the same turn.
                if (!string.IsNullOrEmpty(cur.InquiryTool))
                {
                    ReplayRequestRecord next = requests[i + 1];
                    if (next != null
                        && cur.Season == next.Season
                        && cur.TurnToken == next.TurnToken
                        && string.Equals(cur.SeatId, next.SeatId, StringComparison.Ordinal)
                        && !string.IsNullOrEmpty(next.UserPrompt))
                    {
                        string extracted = DemoInspectionExtractor.ExtractBetweenMarkers(
                            next.UserPrompt,
                            PromptBuilder.InquiryResultBeginMarker,
                            PromptBuilder.InquiryResultEndMarker);
                        if (!string.IsNullOrEmpty(extracted))
                        {
                            cur.LinkedInquiryResultText = SanitizePromptText(extracted);
                            cur.LinkedInquiryDeliveredToNextPrompt = true;
                            cur.LinkedNextRequestNumber = next.TotalRequests > 0 ? next.TotalRequests : (i + 2);
                        }
                    }
                    continue;
                }

                // Strategic note applies to the same seat's subsequent prompts until a newer valid note saves.
                // A note whose text or seat was not recorded cannot be matched to any later prompt, so its
                // delivery stays unknown (neither flag set) rather than being guessed.
                if (cur.IsStrategicNote && cur.NoteSavedOk
                    && !string.IsNullOrEmpty(cur.SeatId) && !string.IsNullOrEmpty(cur.RecordedNoteText))
                {
                    for (int j = i + 1; j < requests.Count; j++)
                    {
                        ReplayRequestRecord nextForSeat = requests[j];
                        if (nextForSeat == null
                            || !string.Equals(nextForSeat.SeatId, cur.SeatId, StringComparison.Ordinal))
                            continue;

                        int nextNum = nextForSeat.TotalRequests > 0 ? nextForSeat.TotalRequests : (j + 1);
                        if (!string.IsNullOrEmpty(nextForSeat.UserPrompt))
                        {
                            string extractedNote = DemoInspectionExtractor.ExtractBetweenMarkers(
                                nextForSeat.UserPrompt,
                                PromptBuilder.StrategicNoteBeginMarker,
                                PromptBuilder.StrategicNoteEndMarker);
                            // Delivered only if the exact prompt carries this note's text. A different
                            // block (not this note) is unknown, never "carried". A recorded prompt with
                            // no note block at all did not deliver it, whether or not it said so (older
                            // recordings dropped the note silently).
                            bool hasBlock = nextForSeat.UserPrompt.IndexOf(PromptBuilder.StrategicNoteBeginMarker,
                                StringComparison.Ordinal) >= 0;
                            if (!string.IsNullOrEmpty(extractedNote))
                            {
                                if (string.Equals(SanitizePromptText(extractedNote), cur.RecordedNoteText,
                                        StringComparison.Ordinal))
                                {
                                    cur.LinkedNoteInNextPrompt = true;
                                    cur.LinkedNextRequestNumber = nextNum;
                                }
                            }
                            else if (!hasBlock
                                     || IsNoteSectionTruncated(nextForSeat.ContextReportJson)
                                     || nextForSeat.UserPrompt.IndexOf(PromptBuilder.StrategicNoteOmittedMarker,
                                         StringComparison.Ordinal) >= 0)
                            {
                                cur.LinkedNoteTrimmedInNextPrompt = true;
                                cur.LinkedNextRequestNumber = nextNum;
                            }
                        }
                        break;
                    }
                }
            }
        }

        private static bool IsNoteSectionTruncated(string contextReportJson)
        {
            if (string.IsNullOrEmpty(contextReportJson)) return false;
            if (!StrictJson.TryParseLenientNumbers(contextReportJson, out JsonNode root, out _)
                || !(root is JsonObject obj))
                return false;
            if (!obj.TryGet("sections", out JsonNode sNode) || !(sNode is JsonArray sArr)) return false;
            foreach (JsonNode item in sArr.Items)
            {
                if (!(item is JsonObject so)) continue;
                string name = GetString(so, "name", "");
                if (string.Equals(name, "strategic note", StringComparison.OrdinalIgnoreCase)
                    && GetBool(so, "truncated", false))
                    return true;
            }
            return false;
        }
    }
}
