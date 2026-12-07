// KingdomDemo (partial) — projector-clear Result Card ("What changed" hero layout).
//
// Owns the replay card visuals inside DrawReplayPanel:
//   - "What changed" is the centerpiece: semantic badge, bold 16pt headline, faction colour swatches,
//     and 2-3 short lines for actual consequences (march direction/endpoints, two-side battle losses
//     with routed/destroyed/out-of-sight status, capture colour-reveal gate, and memory/inquiry no-op clarity).
//   - Model-authored explanation renders smaller and muted below the engine result.

using System;
using System.Collections.Generic;
using UnityEngine;
using LuanShi.Engine;

namespace LuanShi
{
    public partial class KingdomDemo : MonoBehaviour
    {
        private Vector2 _replayResultCardScroll;
        private int _replayResultCardLastStep = -1;
        private GUIStyle _rcBadgeStyle;
        private GUIStyle _rcSectionTagStyle;
        private GUIStyle _rcAttrStyle;
        private GUIStyle _rcHeadlineStyle;
        private GUIStyle _rcLineStyle;
        private GUIStyle _rcMutedTinyStyle;
        private GUIStyle _rcMutedBodyStyle;

        void EnsureResultCardStyles()
        {
            if (_rcHeadlineStyle != null) return;

            _rcAttrStyle = LabelStyle(11, MutedInk, FontStyle.Bold);
            _rcAttrStyle.clipping = TextClipping.Clip;

            _rcSectionTagStyle = LabelStyle(10, MutedInk, FontStyle.Bold, wrap: false);

            _rcBadgeStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 10,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleCenter,
                wordWrap = false,
                richText = false,
                padding = new RectOffset(5, 5, 1, 1),
            };
            _rcBadgeStyle.normal.textColor = Color.white;

            _rcHeadlineStyle = LabelStyle(16, Ink, FontStyle.Bold, wrap: true);
            _rcLineStyle = LabelStyle(13, Ink, FontStyle.Normal, wrap: true);
            _rcMutedTinyStyle = LabelStyle(10, MutedInk, FontStyle.Normal, wrap: true);
            _rcMutedBodyStyle = LabelStyle(11, MutedInk, FontStyle.Normal, wrap: true);
        }

        bool AnyCaptureColourHoldActive()
            => replayMode && _fxCityOwnerHold.Count > 0;

        bool IsCaptureColourHoldActive(ReplayCardResult card)
            => card != null && card.IsCapture && !string.IsNullOrEmpty(card.CaptureCityId)
               && _fxCityOwnerHold.ContainsKey(card.CaptureCityId);

        void DrawReplayResultCard(float x, float y, float width, float height)
        {
            EnsureResultCardStyles();

            var cardRect = new Rect(x, y, width, height);
            FillRect(cardRect, PanelEdge);
            FillRect(new Rect(x + 1f, y + 1f, width - 2f, height - 2f), ParchmentPanel);

            ReplayFeedEvent lastEvt = _replaySession.LastAppliedFeedEvent;
            ReplayRequestRecord appliedRec = _replaySession.LastAppliedRecord;
            ReplayRequestRecord nextRec = _replaySession.NextQueuedRecord;

            int curStep = lastEvt != null ? lastEvt.TotalRequestsIndex : 0;
            if (curStep != _replayResultCardLastStep)
            {
                _replayResultCardLastStep = curStep;
                _replayResultCardScroll = Vector2.zero;
            }

            string winnerId = engine?.State?.WinnerSeatId;
            string winnerName = !string.IsNullOrEmpty(winnerId) && !ReplayEffectsHoldVictory()
                ? (engine?.State?.FindFaction(winnerId)?.Name ?? winnerId) : null;
            string upNext = ReplayPanelNavigation.FormatPlainNextHint(
                appliedRec, nextRec, _replaySession.IsCompleted, winnerName,
                seat => engine?.State?.FindFaction(seat)?.Name ?? seat);

            if (lastEvt == null)
            {
                DrawOpeningReplayCard(x, y, width, height, upNext);
                return;
            }

            bool maskForeign = IsForeignSeatHiddenInView(lastEvt.SeatId);
            ReplayCardResult card = lastEvt.CardResultForPerspective(_demoPerspectiveSeat);
            if (card == null)
            {
                card = new ReplayCardResult
                {
                    PrimarySeatId = lastEvt.SeatId,
                    Tone = ReplayResultTone.Neutral,
                    BadgeLabel = "STEP RECORDED",
                    Headline = ReplayPanelNavigation.FormatPlainConsequence(lastEvt, _demoPerspectiveSeat),
                };
            }

            bool capturePending = IsCaptureColourHoldActive(card);
            float pad = 6f;
            float innerFullW = Mathf.Max(60f, width - pad * 2f - 2f);

            // Compact top attribution bar with faction colour stripe
            Color actorAccent = OwnerColor(lastEvt.SeatId);
            FillRect(new Rect(x + 1f, y + 1f, 4f, 20f), actorAccent);
            FillRect(new Rect(x + 5f, y + 1f, width - 6f, 20f), new Color(0.89f, 0.84f, 0.72f, 1f));
            string stepAction = maskForeign
                ? "Opponent turn"
                : (lastEvt.IsStrategicNote ? "Model Memory" : lastEvt.PlainActionOrSummary());
            string attrText = $"Step {lastEvt.TotalRequestsIndex} (S{lastEvt.Season}) · {lastEvt.Faction} — {stepAction}";
            GUI.Label(new Rect(x + 9f, y + 3f, width - 16f, 16f), EllipsizeToWidth(_rcAttrStyle, attrText, width - 16f), _rcAttrStyle);
            FillRect(new Rect(x + 1f, y + 21f, width - 2f, 1f), PanelEdge);

            // Pinned bottom strip: Up next hint
            float footH = 0f;
            if (!string.IsNullOrEmpty(upNext))
            {
                float hF = Mathf.Max(13f, _rcMutedTinyStyle.CalcHeight(new GUIContent(upNext), innerFullW));
                footH = hF + 7f;
                float fy = y + height - 1f - footH;
                FillRect(new Rect(x + 1f, fy, width - 2f, footH), new Color(0.88f, 0.84f, 0.75f, 1f));
                FillRect(new Rect(x + 1f, fy, width - 2f, 1f), PanelEdge);
                GUI.Label(new Rect(x + pad, fy + 3f, innerFullW, hF), upNext, _rcMutedTinyStyle);
            }

            // Middle scrollable body: Prominent WHAT CHANGED hero box first, smaller Model Explanation below
            float midY = y + 23f;
            float midH = Mathf.Max(40f, (y + height - 2f - footH) - midY);
            Rect viewRect = new Rect(x + pad, midY, width - pad * 2f, midH);

            ResolveResultCardPalette(card, capturePending, out Color accentCol, out Color boxBg, out Color badgeCol);
            string displayBadge = capturePending ? "SIEGE IN PROGRESS" : (card.BadgeLabel ?? "WHAT CHANGED");
            string displayHeadline = capturePending
                ? (!string.IsNullOrEmpty(card.CapturePendingHeadline) ? card.CapturePendingHeadline : "Assaulting city...")
                : (card.Headline ?? "Recorded step");
            string[] lines = BuildDisplayLines(card, capturePending);

            ReplayPanelNavigation.ResolvePlainStatement(lastEvt, maskForeign, out string stmtHeader, out string stmtBody);
            string secHeader = maskForeign
                ? "Model explanation (hidden):"
                : (lastEvt.IsStrategicNote
                    ? "Saved memory text:"
                    : (stmtHeader.StartsWith("Treaty offer", StringComparison.Ordinal)
                        ? "Treaty offer text:" : "Model's own words (not verified reasoning):"));
            string safeSecBody = string.IsNullOrEmpty(stmtBody) ? DemoDisclosurePolicy.NoExplanationRecorded : stmtBody;
            // A saved Model Memory note is one long paragraph; show its labelled parts with the plan first.
            // Null when the note has no plan label, in which case the plain text below is used unchanged.
            IReadOnlyList<ReplayNoteSection> noteParts =
                (!maskForeign && lastEvt.IsStrategicNote) ? ReplayNoteSections.Split(stmtBody) : null;
            if (noteParts != null) secHeader = "Saved memory, split into parts (full text, nothing removed):";

            // A treaty proposal carries the message the model wrote to the other faction (saved as "text" in the run
            // file). It used to appear only when the model gave no explanation; now it always gets its own block,
            // so a proposal with an explanation still shows what was actually sent. Null when there is nothing to show.
            string offerHeader = null, offerBody = null;
            if (!maskForeign && !lastEvt.IsStrategicNote && lastEvt.HasRecordedProposalText
                && !stmtHeader.StartsWith("Treaty offer", StringComparison.Ordinal))
            {
                offerHeader = $"{DemoDisclosurePolicy.ProposalOfferLabel} — the message sent to the other faction:";
                offerBody = DemoDisclosurePolicy.FormatProposalOfferText(lastEvt.ProposalText);
            }
            const float OfferPad = 6f;
            float OfferBlockHeight(float w)
            {
                if (offerBody == null) return 0f;
                float bodyW = Mathf.Max(40f, w - OfferPad * 2f - 4f);
                return OfferPad + NotePartTitleH + Mathf.Max(14f, _rcLineStyle.CalcHeight(new GUIContent(offerBody), bodyW))
                    + OfferPad + NotePartGap;
            }

            float MeasureBody(float w, out float heroH, out float headH, out float[] lineHs, out float chipRowH, out float expHdrH, out float expBodyH)
            {
                float heroInnerW = Mathf.Max(50f, w - 14f);
                bool showChips = !capturePending && ((card.IsCapture && !string.IsNullOrEmpty(card.CaptureNewOwnerName))
                    || (!string.IsNullOrEmpty(card.AttackerSeatId) && !string.IsNullOrEmpty(card.DefenderSeatId)));
                chipRowH = showChips ? 20f : 0f;
                headH = Mathf.Max(20f, _rcHeadlineStyle.CalcHeight(new GUIContent(displayHeadline), heroInnerW));
                lineHs = new float[lines.Length];
                float linesSum = 0f;
                for (int i = 0; i < lines.Length; i++)
                {
                    float textW = HasSideColorDot(card, i, lines[i]) ? heroInnerW - 12f : heroInnerW;
                    lineHs[i] = Mathf.Max(15f, _rcLineStyle.CalcHeight(new GUIContent(lines[i]), textW));
                    linesSum += lineHs[i] + 2f;
                }
                heroH = 6f + 18f + 4f + headH + 4f + (chipRowH > 0f ? chipRowH + 4f : 0f) + linesSum + 4f;
                expHdrH = Mathf.Max(13f, _rcMutedTinyStyle.CalcHeight(new GUIContent(secHeader), w));
                expBodyH = noteParts != null
                    ? NotePartsHeight(noteParts, w)
                    : Mathf.Max(14f, _rcMutedBodyStyle.CalcHeight(new GUIContent(safeSecBody), w));
                return heroH + 6f + OfferBlockHeight(w) + expHdrH + 1f + expBodyH + 4f;
            }

            float scrollW = innerFullW;
            float totalH = MeasureBody(scrollW, out float heroH, out float headH, out float[] lineHs, out float chipRowH, out float expHdrH, out float expBodyH);
            if (totalH > viewRect.height)
            {
                scrollW = Mathf.Max(50f, viewRect.width - 16f);
                totalH = MeasureBody(scrollW, out heroH, out headH, out lineHs, out chipRowH, out expHdrH, out expBodyH);
            }

            _replayResultCardScroll = GUI.BeginScrollView(
                viewRect, _replayResultCardScroll, new Rect(0f, 0f, scrollW, Mathf.Max(viewRect.height, totalH)));

            // Hero "WHAT CHANGED" container
            FillRect(new Rect(0f, 1f, scrollW, heroH), new Color(accentCol.r, accentCol.g, accentCol.b, 0.35f));
            FillRect(new Rect(1f, 2f, scrollW - 2f, heroH - 2f), boxBg);
            FillRect(new Rect(1f, 2f, 5f, heroH - 2f), accentCol);

            float hy = 6f;
            float heroX = 10f;
            float heroW = Mathf.Max(40f, scrollW - 14f);

            // Badge + section tag row
            GUI.Label(new Rect(heroX, hy + 1f, 104f, 16f), "WHAT CHANGED", _rcSectionTagStyle);
            float pillW = Mathf.Min(heroW - 108f, Mathf.Max(80f, _rcBadgeStyle.CalcSize(new GUIContent(displayBadge)).x + 12f));
            DrawBadgePill(new Rect(heroX + heroW - pillW, hy, pillW, 17f), displayBadge, badgeCol);
            hy += 20f;

            // Prominent Headline
            GUI.Label(new Rect(heroX, hy, heroW, headH), displayHeadline, _rcHeadlineStyle);
            hy += headH + 4f;

            // Optional faction-colour ownership/vs badges (always paired with text labels!)
            if (chipRowH > 0f)
            {
                if (card.IsCapture && !capturePending)
                    DrawOwnershipChips(heroX, hy, heroW, card);
                else
                    DrawVersusChips(heroX, hy, heroW, card);
                hy += chipRowH + 4f;
            }

            // 2-3 short factual consequence lines
            for (int i = 0; i < lines.Length; i++)
            {
                bool hasDot = HasSideColorDot(card, i, lines[i]);
                if (hasDot)
                {
                    Color dotCol = LineFactionColor(card, i, lines[i]);
                    FillRect(new Rect(heroX, hy + 4f, 7f, 9f), DarkenForProjector(dotCol, 0.10f));
                    GUI.Label(new Rect(heroX + 11f, hy, heroW - 11f, lineHs[i]), lines[i], _rcLineStyle);
                }
                else
                {
                    GUI.Label(new Rect(heroX, hy, heroW, lineHs[i]), "• " + lines[i], _rcLineStyle);
                }
                hy += lineHs[i] + 2f;
            }

            // Secondary model explanation below (noticeably smaller and muted)
            float ey = heroH + 6f;
            if (offerBody != null)
            {
                float boxH = OfferBlockHeight(scrollW) - NotePartGap;
                FillRect(new Rect(0f, ey, scrollW, boxH), new Color(AccentGold.r, AccentGold.g, AccentGold.b, 0.30f));
                FillRect(new Rect(0f, ey, 4f, boxH), AccentGold);
                GUI.Label(new Rect(OfferPad + 4f, ey + OfferPad, scrollW - OfferPad * 2f, NotePartTitleH), offerHeader, _rcSectionTagStyle);
                GUI.Label(new Rect(OfferPad + 4f, ey + OfferPad + NotePartTitleH, scrollW - OfferPad * 2f - 4f,
                    boxH - OfferPad * 2f - NotePartTitleH), offerBody, _rcLineStyle);
                ey += boxH + NotePartGap;
            }
            GUI.Label(new Rect(2f, ey, scrollW - 4f, expHdrH), secHeader, _rcMutedTinyStyle);
            ey += expHdrH + 1f;
            if (noteParts != null) DrawNoteParts(noteParts, 2f, ey, scrollW - 4f);
            else GUI.Label(new Rect(2f, ey, scrollW - 4f, expBodyH), safeSecBody, _rcMutedBodyStyle);

            GUI.EndScrollView();
        }

        // ---- Model Memory note parts -------------------------------------------------------------------
        const float NotePartGap = 6f;
        const float NotePartTitleH = 14f;
        const float NotePlanPad = 6f;

        float NotePartTextHeight(ReplayNoteSection part, float width)
        {
            bool plan = part.Kind == ReplayNoteSectionKind.Plan;
            GUIStyle style = plan ? _rcLineStyle : _rcMutedBodyStyle;
            float textW = plan ? width - NotePlanPad * 2f - 4f : width;
            return Mathf.Max(14f, style.CalcHeight(new GUIContent(part.Text), textW));
        }

        float NotePartsHeight(IReadOnlyList<ReplayNoteSection> parts, float width)
        {
            float h = 0f;
            foreach (ReplayNoteSection part in parts)
            {
                float text = NotePartTextHeight(part, width);
                h += part.Kind == ReplayNoteSectionKind.Plan
                    ? NotePlanPad + NotePartTitleH + text + NotePlanPad + NotePartGap
                    : NotePartTitleH + text + NotePartGap;
            }
            return h;
        }

        void DrawNoteParts(IReadOnlyList<ReplayNoteSection> parts, float x, float y, float width)
        {
            foreach (ReplayNoteSection part in parts)
            {
                float text = NotePartTextHeight(part, width);
                if (part.Kind == ReplayNoteSectionKind.Plan)
                {
                    float boxH = NotePlanPad + NotePartTitleH + text + NotePlanPad;
                    FillRect(new Rect(x, y, width, boxH), new Color(AccentGold.r, AccentGold.g, AccentGold.b, 0.30f));
                    FillRect(new Rect(x, y, 4f, boxH), AccentGold);
                    GUI.Label(new Rect(x + NotePlanPad + 4f, y + NotePlanPad, width - NotePlanPad * 2f, NotePartTitleH),
                        ReplayNoteSections.TitleOf(part.Kind), _rcSectionTagStyle);
                    GUI.Label(new Rect(x + NotePlanPad + 4f, y + NotePlanPad + NotePartTitleH, width - NotePlanPad * 2f - 4f, text),
                        part.Text, _rcLineStyle);
                    y += boxH + NotePartGap;
                }
                else
                {
                    GUI.Label(new Rect(x, y, width, NotePartTitleH), ReplayNoteSections.TitleOf(part.Kind), _rcSectionTagStyle);
                    GUI.Label(new Rect(x, y + NotePartTitleH, width, text), part.Text, _rcMutedBodyStyle);
                    y += NotePartTitleH + text + NotePartGap;
                }
            }
        }

        void DrawOpeningReplayCard(float x, float y, float width, float height, string upNext)
        {
            float pad = 6f;
            float w = width - pad * 2f;
            FillRect(new Rect(x + 1f, y + 1f, 4f, height - 2f), AccentGold);
            GUI.Label(new Rect(x + 10f, y + 6f, w - 6f, 16f), "WHAT CHANGED — Opening Board", _rcAttrStyle);
            GUI.Label(new Rect(x + 10f, y + 26f, w - 6f, 24f), "Ready to replay", _rcHeadlineStyle);
            GUI.Label(new Rect(x + 10f, y + 54f, w - 6f, 44f),
                "Press Play, Step, or a Demo cue above to watch moves, battles, captures, and Model Memory.",
                _rcLineStyle);
            GUI.Label(new Rect(x + 10f, y + 106f, w - 6f, 34f),
                "Note: Model explanations appear below each board change and reflect what the model wrote, not verified reasoning.",
                _rcMutedBodyStyle);

            if (!string.IsNullOrEmpty(upNext))
            {
                float hF = Mathf.Max(14f, _rcMutedTinyStyle.CalcHeight(new GUIContent(upNext), w));
                float fy = y + height - hF - 8f;
                FillRect(new Rect(x + 1f, fy - 2f, width - 2f, hF + 9f), new Color(0.88f, 0.84f, 0.75f, 1f));
                FillRect(new Rect(x + 1f, fy - 2f, width - 2f, 1f), PanelEdge);
                GUI.Label(new Rect(x + pad, fy + 2f, w, hF), upNext, _rcMutedTinyStyle);
            }
        }

        void ResolveResultCardPalette(ReplayCardResult card, bool capturePending,
            out Color accent, out Color bg, out Color badge)
        {
            if (capturePending)
            {
                accent = new Color(0.76f, 0.45f, 0.10f, 1f);
                bg = new Color(0.97f, 0.91f, 0.78f, 1f);
                badge = new Color(0.65f, 0.36f, 0.06f, 1f);
                return;
            }
            switch (card.Tone)
            {
                case ReplayResultTone.VictoryOrCapture:
                    accent = OwnerColor(card.CaptureNewOwnerSeatId ?? card.PrimarySeatId);
                    bg = Color.Lerp(new Color(0.97f, 0.95f, 0.89f, 1f), accent, 0.14f);
                    badge = DarkenForProjector(accent, 0.28f);
                    return;
                case ReplayResultTone.Battle:
                    bool isDestr = card.BadgeLabel != null && card.BadgeLabel.Contains("DESTROY");
                    accent = isDestr ? new Color(0.72f, 0.16f, 0.14f, 1f) : new Color(0.76f, 0.42f, 0.08f, 1f);
                    bg = new Color(0.97f, 0.92f, 0.83f, 1f);
                    badge = DarkenForProjector(accent, 0.16f);
                    return;
                case ReplayResultTone.March:
                    accent = OwnerColor(card.PrimarySeatId);
                    bg = Color.Lerp(new Color(0.97f, 0.94f, 0.86f, 1f), accent, 0.10f);
                    badge = DarkenForProjector(accent, 0.25f);
                    return;
                case ReplayResultTone.MemorySaved:
                    accent = new Color(0.24f, 0.35f, 0.60f, 1f);
                    bg = new Color(0.91f, 0.92f, 0.95f, 1f);
                    badge = new Color(0.20f, 0.30f, 0.54f, 1f);
                    return;
                case ReplayResultTone.Inquiry:
                    accent = new Color(0.16f, 0.46f, 0.46f, 1f);
                    bg = new Color(0.90f, 0.94f, 0.93f, 1f);
                    badge = new Color(0.12f, 0.40f, 0.40f, 1f);
                    return;
                case ReplayResultTone.WarningOrRejected:
                    accent = new Color(0.66f, 0.16f, 0.14f, 1f);
                    bg = new Color(0.97f, 0.89f, 0.86f, 1f);
                    badge = new Color(0.58f, 0.13f, 0.12f, 1f);
                    return;
                case ReplayResultTone.ForeignMasked:
                    accent = new Color(0.42f, 0.40f, 0.38f, 1f);
                    bg = new Color(0.90f, 0.88f, 0.83f, 1f);
                    badge = new Color(0.35f, 0.33f, 0.31f, 1f);
                    return;
                default:
                    accent = AccentGold;
                    bg = new Color(0.96f, 0.93f, 0.84f, 1f);
                    badge = new Color(0.44f, 0.34f, 0.16f, 1f);
                    return;
            }
        }

        static string[] BuildDisplayLines(ReplayCardResult card, bool capturePending)
        {
            if (capturePending)
            {
                return new[]
                {
                    "Attacking force assaulting city defenses.",
                    "Awaiting city capture completion..."
                };
            }
            if (card.Lines == null || card.Lines.Count == 0)
                return new[] { "No additional changes recorded." };
            int n = Mathf.Min(3, card.Lines.Count);
            var arr = new string[n];
            for (int i = 0; i < n; i++) arr[i] = card.Lines[i];
            return arr;
        }

        void DrawOwnershipChips(float x, float y, float maxW, ReplayCardResult card)
        {
            string oldName = string.IsNullOrEmpty(card.CaptureOldOwnerName) ? "Neutral" : card.CaptureOldOwnerName;
            string newName = card.CaptureNewOwnerName ?? "Winner";
            Color oldCol = string.IsNullOrEmpty(card.CaptureOldOwnerSeatId)
                ? NeutralColor : DarkenForProjector(OwnerColor(card.CaptureOldOwnerSeatId), 0.22f);
            Color newCol = DarkenForProjector(OwnerColor(card.CaptureNewOwnerSeatId), 0.25f);

            float w1 = Mathf.Clamp(_rcBadgeStyle.CalcSize(new GUIContent(oldName)).x + 12f, 44f, maxW * 0.40f);
            float w2 = Mathf.Clamp(_rcBadgeStyle.CalcSize(new GUIContent(newName)).x + 12f, 44f, maxW * 0.40f);
            DrawBadgePill(new Rect(x, y + 1f, w1, 18f), oldName, oldCol);
            GUI.Label(new Rect(x + w1 + 4f, y + 1f, 22f, 18f), "->", _rcAttrStyle);
            DrawBadgePill(new Rect(x + w1 + 26f, y + 1f, w2, 18f), newName, newCol);
        }

        void DrawVersusChips(float x, float y, float maxW, ReplayCardResult card)
        {
            string attName = engine?.State?.FindFaction(card.AttackerSeatId)?.Name ?? "Attacker";
            string defName = engine?.State?.FindFaction(card.DefenderSeatId)?.Name ?? "Defender";
            Color attCol = DarkenForProjector(OwnerColor(card.AttackerSeatId), 0.25f);
            Color defCol = DarkenForProjector(OwnerColor(card.DefenderSeatId), 0.22f);

            float w1 = Mathf.Clamp(_rcBadgeStyle.CalcSize(new GUIContent(attName)).x + 12f, 42f, maxW * 0.36f);
            float w2 = Mathf.Clamp(_rcBadgeStyle.CalcSize(new GUIContent(defName)).x + 12f, 42f, maxW * 0.36f);
            DrawBadgePill(new Rect(x, y + 1f, w1, 18f), attName, attCol);
            GUI.Label(new Rect(x + w1 + 4f, y + 1f, 20f, 18f), "vs", _rcAttrStyle);
            DrawBadgePill(new Rect(x + w1 + 24f, y + 1f, w2, 18f), defName, defCol);
        }

        void DrawBadgePill(Rect rect, string text, Color fill)
        {
            FillRect(rect, fill);
            GUI.Label(rect, text, _rcBadgeStyle);
        }

        bool HasSideColorDot(ReplayCardResult card, int lineIdx, string text)
        {
            if (card == null || card.Tone != ReplayResultTone.Battle || lineIdx > 1 || string.IsNullOrEmpty(text))
                return false;
            return !string.IsNullOrEmpty(card.AttackerSeatId) && !string.IsNullOrEmpty(card.DefenderSeatId);
        }

        Color LineFactionColor(ReplayCardResult card, int lineIdx, string text)
            => lineIdx == 0 ? OwnerColor(card.AttackerSeatId) : OwnerColor(card.DefenderSeatId);

        static Color DarkenForProjector(Color c, float amount)
            => Color.Lerp(new Color(c.r, c.g, c.b, 1f), Color.black, Mathf.Clamp01(amount));
    }
}
