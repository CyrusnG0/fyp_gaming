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
            string recordedContextText = null)
        {
            var cardRect = new Rect(x, y, width, height);
            FillRect(cardRect, PanelEdge);
            FillRect(new Rect(x + 1f, y + 1f, width - 2f, height - 2f), ParchmentPanel);

            float pad = 6f;
            float innerW = width - pad * 2f - 18f;
            var tinyWrap = new GUIStyle(uiMonoTiny) { wordWrap = true, clipping = TextClipping.Clip };

            string expHeader = $"{DemoDisclosurePolicy.ExplanationLabel} ({DemoDisclosurePolicy.ExplanationDisclaimer}):";
            string safeExp = string.IsNullOrEmpty(explanationText) ? DemoDisclosurePolicy.NoExplanationRecorded : explanationText;
            string safeConseq = string.IsNullOrEmpty(consequenceText) ? "Delta unavailable." : consequenceText;
            bool hasCtx = !string.IsNullOrEmpty(recordedContextText);

            float hHead = Mathf.Max(16f, uiSmallWrap.CalcHeight(new GUIContent(headerText ?? ""), innerW));
            float hOut = Mathf.Max(15f, uiSmallWrap.CalcHeight(new GUIContent(outcomeText ?? ""), innerW));
            float hCtxLbl = hasCtx ? 13f : 0f;
            float hCtx = hasCtx ? Mathf.Max(13f, tinyWrap.CalcHeight(new GUIContent(recordedContextText), innerW)) : 0f;
            float hExpLbl = Mathf.Max(13f, tinyWrap.CalcHeight(new GUIContent(expHeader), innerW));
            float hExp = Mathf.Max(15f, uiSmallWrap.CalcHeight(new GUIContent(safeExp), innerW));
            float hConsLbl = 13f;
            float hCons = Mathf.Max(15f, uiSmallWrap.CalcHeight(new GUIContent(safeConseq), innerW));
            float hFoot = string.IsNullOrEmpty(footerHint) ? 0f : Mathf.Max(14f, tinyWrap.CalcHeight(new GUIContent(footerHint), innerW));

            float bodyH = hHead + hOut + (hasCtx ? hCtxLbl + hCtx + 2f : 0f) + hExpLbl + hExp + hConsLbl + hCons + (hFoot > 0f ? hFoot + 6f : 0f) + 14f;
            Rect viewRect = new Rect(x + pad, y + 4f, width - pad * 2f, height - 8f);
            float scrollW = width - pad * 2f - (bodyH > viewRect.height ? 18f : 2f);
            _demoActionCardScroll = GUI.BeginScrollView(viewRect, _demoActionCardScroll,
                new Rect(0f, 0f, scrollW, Mathf.Max(viewRect.height, bodyH)));

            float cy = 0f;
            var boldSmall = new GUIStyle(uiSmallWrap) { fontStyle = FontStyle.Bold };
            boldSmall.normal.textColor = Ink;
            GUI.Label(new Rect(0f, cy, scrollW, hHead), headerText ?? "", boldSmall);
            cy += hHead + 1f;

            GUI.Label(new Rect(0f, cy, scrollW, hOut), outcomeText ?? "", outcomeOk ? uiSmallWrap : uiReasonWrap);
            cy += hOut + 2f;

            if (hasCtx)
            {
                GUI.Label(new Rect(0f, cy, scrollW, hCtxLbl), "Context seen (recorded snapshot — not full prompt):", tinyWrap);
                cy += hCtxLbl;
                GUI.Label(new Rect(0f, cy, scrollW, hCtx), recordedContextText, tinyWrap);
                cy += hCtx + 2f;
            }

            GUI.Label(new Rect(0f, cy, scrollW, hConsLbl), "Result & deltas (replayed / observed):", tinyWrap);
            cy += hConsLbl;
            GUI.Label(new Rect(0f, cy, scrollW, hCons), safeConseq, uiSmallWrap);
            cy += hCons + 2f;

            GUI.Label(new Rect(0f, cy, scrollW, hExpLbl), expHeader, tinyWrap);
            cy += hExpLbl;
            GUI.Label(new Rect(0f, cy, scrollW, hExp), safeExp, uiSmallWrap);
            cy += hExp + 3f;

            if (!string.IsNullOrEmpty(footerHint))
            {
                FillRect(new Rect(0f, cy, scrollW, 1f), PanelEdge);
                cy += 3f;
                GUI.Label(new Rect(0f, cy, scrollW, hFoot), footerHint, tinyWrap);
            }

            GUI.EndScrollView();
        }
    }
}
