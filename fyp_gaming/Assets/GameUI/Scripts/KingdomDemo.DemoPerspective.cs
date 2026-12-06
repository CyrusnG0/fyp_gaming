// KingdomDemo (partial) — shared perspective selector, disclosure policy labels, and plain
// Action / Explanation / Consequence card shared by Spectator and Replay modes.

using System;
using System.Collections.Generic;
using UnityEngine;
using LuanShi.Engine;

namespace LuanShi
{
    public partial class KingdomDemo : MonoBehaviour
    {
        private string _demoPerspectiveSeat;
        private Vector2 _demoActionCardScroll;

        string EffectiveDemoSeat(string actingSeatId)
            => !string.IsNullOrEmpty(_demoPerspectiveSeat) ? _demoPerspectiveSeat : actingSeatId;

        bool IsForeignSeatHiddenInView(string seatId)
            => !string.IsNullOrEmpty(_demoPerspectiveSeat)
               && !string.Equals(_demoPerspectiveSeat, seatId, StringComparison.Ordinal);

        string EnabledCapabilitiesSummary()
        {
            if (agentConfig == null) return "Rules: unknown config";
            var enabled = new List<string>();
            if (agentConfig.EnableAttack) enabled.Add("attack");
            if (agentConfig.EnableResearch) enabled.Add("research");
            if (agentConfig.EnableDiplomacy) enabled.Add("diplomacy");
            if (agentConfig.EnableGarrisonConversion) enabled.Add("garrison");
            if (agentConfig.EnableManualLookup) enabled.Add("lookup");
            if (agentConfig.EnableDeliberation) enabled.Add("deliberation");
            return enabled.Count == 0
                ? "Domestic & movement"
                : "Enabled: " + string.Join(", ", enabled);
        }

        private static GUIStyle CompactButtonStyle(GUIStyle src)
            => src == null ? null : new GUIStyle(src) { fontSize = 12, padding = new RectOffset(4, 4, 1, 1) };

        void DrawDemoPerspectiveBar(float x, ref float y, float width, string actingSeatId, Action onPerspectiveChanged)
        {
            float labelW = 42f;
            GUI.Label(new Rect(x, y + 1f, labelW, 18f), "View:", uiSmall);
            float btnAreaW = width - labelW;
            var seats = engine != null && engine.State != null ? engine.State.Factions : null;
            int optionCount = 1 + (seats != null ? Mathf.Min(2, seats.Count) : 0);
            float gap = 4f;
            float btnW = (btnAreaW - gap * Math.Max(0, optionCount - 1)) / Math.Max(1, optionCount);

            GUIStyle btnAct = CompactButtonStyle(uiTabActive);
            GUIStyle btnIdle = CompactButtonStyle(uiButton);
            bool followSelected = string.IsNullOrEmpty(_demoPerspectiveSeat);
            if (GUI.Button(new Rect(x + labelW, y, btnW, 20f), "Acting", followSelected ? btnAct : btnIdle))
            {
                if (!followSelected)
                {
                    _demoPerspectiveSeat = null;
                    onPerspectiveChanged?.Invoke();
                }
            }

            if (seats != null)
            {
                for (int i = 0; i < Mathf.Min(2, seats.Count); i++)
                {
                    FactionState fac = seats[i];
                    if (fac == null) continue;
                    bool selected = string.Equals(_demoPerspectiveSeat, fac.SeatId, StringComparison.Ordinal);
                    float bx = x + labelW + (i + 1) * (btnW + gap);
                    if (GUI.Button(new Rect(bx, y, btnW, 20f), EllipsizeToWidth(uiSmall, fac.Name, btnW - 6f),
                        selected ? btnAct : btnIdle))
                    {
                        if (!selected)
                        {
                            _demoPerspectiveSeat = fac.SeatId;
                            onPerspectiveChanged?.Invoke();
                        }
                    }
                }
            }
            y += 22f;

            string viewedName = ViewedFactionNameFromObservation();
            string line1 = DemoDisclosurePolicy.SeatObservationLabel(viewedName);
            string line2 = string.IsNullOrEmpty(_demoPerspectiveSeat)
                ? DemoDisclosurePolicy.AudienceOverviewPolicy
                : DemoDisclosurePolicy.SeatOverviewPolicy(viewedName);
            var tinyWrap = new GUIStyle(uiMonoTiny) { wordWrap = true, clipping = TextClipping.Clip };
            float h1 = Mathf.Max(13f, tinyWrap.CalcHeight(new GUIContent(line1), width));
            GUI.Label(new Rect(x, y, width, h1), line1, tinyWrap);
            y += h1 + 1f;
            float h2 = Mathf.Max(12f, tinyWrap.CalcHeight(new GUIContent(line2), width));
            GUI.Label(new Rect(x, y, width, h2), line2, tinyWrap);
            y += h2 + 3f;
        }

        void DrawActionExplanationCard(
            float x, float y, float width, float height,
            string headerText,
            string outcomeText,
            bool outcomeOk,
            string explanationText,
            string consequenceText,
            string footerHint,
            string recordedContextText = null,
            string explanationHeaderOverride = null,
            string consequenceHeaderOverride = null)
        {
            var cardRect = new Rect(x, y, width, height);
            FillRect(cardRect, PanelEdge);
            FillRect(new Rect(x + 1f, y + 1f, width - 2f, height - 2f), ParchmentPanel);

            float pad = 6f;
            float topFullW = Mathf.Max(40f, width - pad * 2f - 2f);
            var tinyWrap = new GUIStyle(uiMonoTiny) { wordWrap = true, clipping = TextClipping.Clip };
            var boldSmall = new GUIStyle(uiSmallWrap) { fontStyle = FontStyle.Bold };
            boldSmall.normal.textColor = Ink;
            GUIStyle outStyle = outcomeOk ? uiSmallWrap : uiReasonWrap;

            // Pinned top strip: Last applied step + outcome (never scrolls off)
            float hHead = Mathf.Max(15f, boldSmall.CalcHeight(new GUIContent(headerText ?? ""), topFullW));
            float hOut = Mathf.Max(14f, outStyle.CalcHeight(new GUIContent(outcomeText ?? ""), topFullW));
            float topStripH = hHead + 1f + hOut + 4f;
            GUI.Label(new Rect(x + pad, y + 3f, topFullW, hHead), headerText ?? "", boldSmall);
            GUI.Label(new Rect(x + pad, y + 4f + hHead, topFullW, hOut), outcomeText ?? "", outStyle);
            FillRect(new Rect(x + 2f, y + 3f + topStripH, width - 4f, 1f), PanelEdge);

            // Pinned bottom strip: Up next / next-seat boundary hint (always visible without scrolling)
            bool hasFoot = !string.IsNullOrEmpty(footerHint);
            float hFoot = hasFoot ? Mathf.Max(14f, tinyWrap.CalcHeight(new GUIContent(footerHint), topFullW)) : 0f;
            float footStripH = hasFoot ? (hFoot + 8f) : 0f;
            if (hasFoot)
            {
                float fy = y + height - 1f - footStripH;
                FillRect(new Rect(x + 1f, fy, width - 2f, footStripH), new Color(0.88f, 0.84f, 0.75f, 1f));
                FillRect(new Rect(x + 1f, fy, width - 2f, 1f), PanelEdge);
                GUI.Label(new Rect(x + pad, fy + 4f, topFullW, hFoot), footerHint, tinyWrap);
            }

            // Middle scrollable body: Result & deltas first (so inquiry outcomes read immediately),
            // then Model-authored explanation, then Context seen.
            float midY = y + 3f + topStripH + 3f;
            float midH = Mathf.Max(28f, (y + height - 2f - footStripH) - midY);
            Rect viewRect = new Rect(x + pad, midY, width - pad * 2f, midH);

            string consHeader = !string.IsNullOrEmpty(consequenceHeaderOverride)
                ? consequenceHeaderOverride
                : "Result & deltas (replayed / observed):";
            string expHeader = !string.IsNullOrEmpty(explanationHeaderOverride)
                ? explanationHeaderOverride
                : $"{DemoDisclosurePolicy.ExplanationLabel} ({DemoDisclosurePolicy.ExplanationDisclaimer}):";
            string safeExp = string.IsNullOrEmpty(explanationText) ? DemoDisclosurePolicy.NoExplanationRecorded : explanationText;
            string safeConseq = string.IsNullOrEmpty(consequenceText) ? "Delta unavailable." : consequenceText;
            bool hasCtx = !string.IsNullOrEmpty(recordedContextText);
            float hConsLbl = 13f;
            float hCtxLbl = hasCtx ? 13f : 0f;

            float MeasureMiddle(float w, out float hCons, out float hExp, out float hCtx, out float hExpLbl)
            {
                hExpLbl = Mathf.Max(13f, tinyWrap.CalcHeight(new GUIContent(expHeader), w));
                hCons = Mathf.Max(15f, uiSmallWrap.CalcHeight(new GUIContent(safeConseq), w));
                hExp = Mathf.Max(15f, uiSmallWrap.CalcHeight(new GUIContent(safeExp), w));
                hCtx = hasCtx ? Mathf.Max(13f, tinyWrap.CalcHeight(new GUIContent(recordedContextText), w)) : 0f;
                return hConsLbl + hCons + 3f + hExpLbl + hExp + (hasCtx ? 3f + hCtxLbl + hCtx : 0f) + 6f;
            }

            float scrollW = topFullW;
            float bodyH = MeasureMiddle(scrollW, out float hConsM, out float hExpM, out float hCtxM, out float hExpLblM);
            if (bodyH > viewRect.height)
            {
                scrollW = Mathf.Max(40f, viewRect.width - 18f);
                bodyH = MeasureMiddle(scrollW, out hConsM, out hExpM, out float hCtxM2, out float hExpLblM2);
                hCtxM = hCtxM2;
                hExpLblM = hExpLblM2;
            }

            _demoActionCardScroll = GUI.BeginScrollView(viewRect, _demoActionCardScroll,
                new Rect(0f, 0f, scrollW, Mathf.Max(viewRect.height, bodyH)));

            float cy = 0f;
            GUI.Label(new Rect(0f, cy, scrollW, hConsLbl), consHeader, tinyWrap);
            cy += hConsLbl;
            GUI.Label(new Rect(0f, cy, scrollW, hConsM), safeConseq, uiSmallWrap);
            cy += hConsM + 3f;

            GUI.Label(new Rect(0f, cy, scrollW, hExpLblM), expHeader, tinyWrap);
            cy += hExpLblM;
            GUI.Label(new Rect(0f, cy, scrollW, hExpM), safeExp, uiSmallWrap);
            cy += hExpM;

            if (hasCtx)
            {
                cy += 3f;
                GUI.Label(new Rect(0f, cy, scrollW, hCtxLbl), "Context seen (recorded snapshot — not full prompt):", tinyWrap);
                cy += hCtxLbl;
                GUI.Label(new Rect(0f, cy, scrollW, hCtxM), recordedContextText, tinyWrap);
            }

            GUI.EndScrollView();
        }
    }
}
