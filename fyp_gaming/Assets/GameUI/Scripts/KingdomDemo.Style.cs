// KingdomDemo (partial) — shared parchment-and-ink theme, layout constants and UI helpers.
//
// Everything visual is reversible from the constants at the top of this file. Textures are created at
// runtime (1x1 fills and an 8x8 nine-slice button plate), so no new art assets are required.

using System.Collections.Generic;
using UnityEngine;
using LuanShi.Engine;

namespace LuanShi
{
    public partial class KingdomDemo : MonoBehaviour
    {
        // ---------------------------------------------------------------- palette
        // IMGUI writes these values straight to the framebuffer, and this project uses Linear colour
        // space, so colours authored as sRGB come out brighter and paler than designed (Ink 0.15 rendered
        // as mid grey). Gamma() converts an authored sRGB colour so it displays as written.
        static Color Gamma(float r, float g, float b) => new Color(r, g, b, 1f).linear;

        private static readonly Color ParchmentPanel = Gamma(0.93f, 0.88f, 0.76f);
        private static readonly Color Ink = Gamma(0.15f, 0.11f, 0.07f);
        private static readonly Color MutedInk = Gamma(0.34f, 0.27f, 0.18f);
        private static readonly Color MutedRed = Gamma(0.62f, 0.20f, 0.16f);
        private static readonly Color AccentGold = Gamma(0.72f, 0.55f, 0.22f);
        private static readonly Color PanelEdge = Gamma(0.37f, 0.28f, 0.16f);
        private static readonly Color ButtonFace = Gamma(0.84f, 0.77f, 0.62f);
        private static readonly Color ButtonHover = Gamma(0.96f, 0.90f, 0.75f);
        private static readonly Color ButtonPressed = Gamma(0.72f, 0.64f, 0.48f);
        private static readonly Color ButtonDisabled = Gamma(0.79f, 0.75f, 0.67f);
        private static readonly Color TabSelected = Gamma(0.82f, 0.69f, 0.43f);
        private static readonly Color InkScreen = Gamma(0.10f, 0.08f, 0.06f);

        // ---------------------------------------------------------------- layout (1600x900 design space)
        // Fixed presentation sizes. Anything anchored to a window edge is computed per frame in
        // KingdomDemo.UiFrame.cs, because the visible design viewport is wider at 80% and narrower at
        // 120%; the shared arithmetic lives in LuanShi.Engine.UiLayout.
        private const float TopBarX = UiLayout.EdgeMargin;
        private const float TopBarY = UiLayout.TopBarY;
        private const float TopBarHeight = UiLayout.TopBarHeight;
        private const float EndTurnY = UiLayout.TopBarY;
        private const float EndTurnWidth = UiLayout.ColumnWidth;
        private const float EndTurnHeight = 44f;
        private const float TabColumnWidth = UiLayout.ColumnWidth;
        private const float TabTop = 68f;
        private const float TabStep = 46f;
        private const float TabHeight = 40f;
        private const float PanelTop = UiLayout.DockY;
        private const float LeftPanelX = UiLayout.EdgeMargin;
        private const float CityPanelWidth = SelectionPanelMaxWidth;
        private const float ArmyPanelWidth = SelectionPanelMaxWidth;
        private const float StatusBarX = UiLayout.EdgeMargin;
        private const float StatusBarHeight = UiLayout.StatusBarHeight;

        private const float PanelAccentWidth = 5f;
        private const float PanelBorderWidth = 1.5f;
        private const float PanelGutter = UiLayout.PanelGutter;

        // Selected-marker ring: a double, high-contrast ring that survives the fog wash.
        private const float SelectionRingHeight = 0.04f;
        private const float SelectionRingScale = 1.52f;
        private const int SelectionRingSortingOrder = 150;
        private const int SelectionRingTextureSize = 128;
        private const float SelectionRingInkRadius = 64f;
        private const float SelectionRingBandOuter = 61f;
        private const float SelectionRingBandInner = 55f;
        private const float SelectionRingEchoRadius = 48f;
        private const float SelectionRingWhiteMix = 0.30f;

        // ---------------------------------------------------------------- input lock (worker D)
        // D sets these while a model or scripted seat is taking its turn. When true every order path,
        // End-turn and tab control is inert; selection itself is also disabled by Input.cs.
        bool uiInputLocked;
        string uiLockReason;

        // D implements this in KingdomDemo.Agent.cs. The declaration is intentionally empty here.
        partial void DrawAgentPanel(Rect area);

        private Vector2 selectionScroll;   // only used when a tall selection panel must scroll

        private const string ControlsHint =
            "Click city/army - wheel over panels - End turn right";

        // ---------------------------------------------------------------- theme resources
        private Texture2D buttonFaceTexture;
        private Texture2D buttonHoverTexture;
        private Texture2D buttonPressedTexture;
        private Texture2D buttonDisabledTexture;
        private Texture2D tabSelectedTexture;
        private GUIStyle uiTitle;
        private GUIStyle uiPanelTitle;
        private GUIStyle uiBody;
        private GUIStyle uiBodyWrap;
        private GUIStyle uiSmall;
        private GUIStyle uiSmallWrap;
        private GUIStyle uiMono;
        private GUIStyle uiMonoWrap;
        private GUIStyle uiMonoTiny;
        private GUIStyle uiButton;
        private GUIStyle uiTab;
        private GUIStyle uiTabActive;
        private GUIStyle uiTabLocked;
        private GUIStyle uiTabActiveLocked;
        private GUIStyle uiReason;
        private GUIStyle uiReasonWrap;
        private GUIStyle uiReasonRight;
        private GUIStyle uiHint;
        private GUIStyle uiField;
        private GUIStyle uiButtonDisabled;
        private GUIStyle uiButtonDisabledSmall;
        private GUIStyle uiCityTag;
        private GUIStyle uiCityTagSmall;
        private GUIStyle uiViewedTag;
        private bool uiThemeReady;

        void PrepareUiTheme()
        {
            if (uiThemeReady) return;

            buttonFaceTexture = FramedTexture(ButtonFace, PanelEdge);
            buttonHoverTexture = FramedTexture(ButtonHover, PanelEdge);
            buttonPressedTexture = FramedTexture(ButtonPressed, PanelEdge);
            buttonDisabledTexture = FramedTexture(ButtonDisabled, MutedInk);
            tabSelectedTexture = FramedTexture(TabSelected, PanelEdge);

            uiTitle = LabelStyle(21, Ink, FontStyle.Bold);
            uiPanelTitle = LabelStyle(18, Ink, FontStyle.Bold);
            uiBody = LabelStyle(16, Ink);
            uiBodyWrap = new GUIStyle(uiBody) { wordWrap = true };
            uiSmall = LabelStyle(14, MutedInk);
            uiSmallWrap = new GUIStyle(uiSmall) { wordWrap = true };
            uiMono = LabelStyle(12, MutedInk);
            uiMonoWrap = new GUIStyle(uiMono) { wordWrap = true };
            uiMonoTiny = LabelStyle(10, MutedInk);
            uiReason = LabelStyle(14, MutedRed);
            uiReasonWrap = new GUIStyle(uiReason) { wordWrap = true };
            uiReasonRight = LabelStyle(14, MutedRed);
            uiReasonRight.alignment = TextAnchor.MiddleRight;
            uiHint = LabelStyle(11, MutedInk);
            uiHint.alignment = TextAnchor.MiddleRight;
            uiField = FieldStyle(14, buttonFaceTexture);
            uiButton = ButtonStyle(16, buttonFaceTexture, buttonHoverTexture, buttonPressedTexture, Ink);
            uiTab = ButtonStyle(14, buttonFaceTexture, buttonHoverTexture, buttonPressedTexture, Ink);
            uiTabActive = ButtonStyle(14, tabSelectedTexture, buttonHoverTexture, buttonPressedTexture, Ink);
            // Locked tabs stay fully opaque: a disabled plate, not a see-through button showing the map.
            uiTabLocked = ButtonStyle(14, buttonDisabledTexture, buttonDisabledTexture,
                                      buttonDisabledTexture, MutedInk);
            uiTabActiveLocked = ButtonStyle(14, buttonDisabledTexture, buttonDisabledTexture,
                                            buttonDisabledTexture, Ink);
            uiTabActiveLocked.fontStyle = FontStyle.Bold;
            uiCityTag = LabelStyle(CityLabelFontSize, Ink, FontStyle.Bold);
            uiCityTag.alignment = TextAnchor.MiddleCenter;
            uiCityTagSmall = LabelStyle(CityLabelSmallFontSize, CityLabelScoutedText);
            uiCityTagSmall.alignment = TextAnchor.MiddleCenter;
            uiViewedTag = LabelStyle(ViewedMarkerFontSize, Ink, FontStyle.Bold);
            uiViewedTag.alignment = TextAnchor.MiddleCenter;

            // GUIStyle no longer exposes a disabled state, so the inert look is baked into 'normal'
            // on dedicated styles used while a control is not interactive.
            uiButtonDisabled = ButtonStyle(16, buttonDisabledTexture, buttonDisabledTexture,
                                           buttonDisabledTexture, MutedRed);
            uiButtonDisabledSmall = ButtonStyle(14, buttonDisabledTexture, buttonDisabledTexture,
                                                buttonDisabledTexture, MutedRed);

            uiThemeReady = true;
        }

        static GUIStyle LabelStyle(int size, Color color, FontStyle fontStyle = FontStyle.Normal, bool wrap = false)
        {
            var style = new GUIStyle(GUI.skin.label)
            {
                fontSize = size,
                fontStyle = fontStyle,
                wordWrap = wrap,
                richText = false,
                padding = new RectOffset(0, 0, 0, 0),
            };
            style.normal.textColor = color;
            style.hover.textColor = color;
            style.active.textColor = color;
            style.focused.textColor = color;
            return style;
        }

        static GUIStyle ButtonStyle(int size, Texture2D normal, Texture2D hover, Texture2D pressed,
                                    Color text)
        {
            var style = new GUIStyle(GUI.skin.button)
            {
                fontSize = size,
                alignment = TextAnchor.MiddleCenter,
                wordWrap = false,
                border = new RectOffset(1, 1, 1, 1),
                padding = new RectOffset(6, 6, 4, 4),
            };
            style.normal.background = normal;
            style.hover.background = hover;
            style.active.background = pressed;
            style.focused.background = hover;
            style.normal.textColor = text;
            style.hover.textColor = text;
            style.active.textColor = text;
            style.focused.textColor = text;
            return style;
        }

        static GUIStyle FieldStyle(int size, Texture2D background)
        {
            var style = new GUIStyle(GUI.skin.textField)
            {
                fontSize = size,
                border = new RectOffset(1, 1, 1, 1),
                padding = new RectOffset(6, 6, 4, 4),
            };
            style.normal.background = background;
            style.hover.background = background;
            style.focused.background = background;
            style.active.background = background;
            style.normal.textColor = Ink;
            style.hover.textColor = Ink;
            style.focused.textColor = Ink;
            style.active.textColor = Ink;
            return style;
        }

        static Texture2D FramedTexture(Color face, Color edge)
        {
            const int size = 8;
            var pixels = new Color32[size * size];
            Color32 fill = face;
            Color32 line = edge;
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                    pixels[y * size + x] = (x == 0 || y == 0 || x == size - 1 || y == size - 1) ? line : fill;

            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                name = "KingdomDemoUI_Plate",
                hideFlags = HideFlags.HideAndDontSave,
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp,
            };
            texture.SetPixels32(pixels);
            texture.Apply();
            return texture;
        }

        // ---------------------------------------------------------------- shared drawing
        static void FillRect(Rect rect, Color color)
        {
            var previous = GUI.color;
            GUI.color = color;
            GUI.DrawTexture(rect, Texture2D.whiteTexture);
            GUI.color = previous;
        }

        /// <summary>Opaque parchment plate with a faction-coloured edge. Every panel and popup uses this.</summary>
        void DrawBackdrop(Rect rect, Color? accent = null)
        {
            FillRect(rect, ParchmentPanel);
            FillRect(new Rect(rect.x, rect.y, PanelAccentWidth, rect.height), accent ?? CurrentSeatAccent());
            FillRect(new Rect(rect.x, rect.y, rect.width, PanelBorderWidth), PanelEdge);
            FillRect(new Rect(rect.x, rect.y + rect.height - PanelBorderWidth, rect.width, PanelBorderWidth), PanelEdge);
            FillRect(new Rect(rect.x + rect.width - PanelBorderWidth, rect.y, PanelBorderWidth, rect.height), PanelEdge);
        }

        Color CurrentSeatAccent()
            => currentSeat != null && factionColors.TryGetValue(currentSeat, out var color) ? color : AccentGold;

        /// <summary>The old charcoal plate remains available as a high-contrast fallback for debug overlays.</summary>
        static Color LegacyDarkPlate() => PanelColor;

        static string ControllerLabel(string controller)
        {
            if (controller == ControllerType.Human) return "Human";
            if (controller == ControllerType.Llm) return "LLM";
            if (controller == ControllerType.ScriptedAi) return "Scripted AI";
            return string.IsNullOrEmpty(controller) ? "Unknown" : controller;
        }

        string LockedReason()
            => string.IsNullOrEmpty(uiLockReason) ? "Waiting for the current controller" : uiLockReason;

        // ---------------------------------------------------------------- order labels
        /// <summary>English display name for a unit type. The engine keeps the Chinese design names.</summary>
        static string UnitTypeName(string type)
        {
            switch (UnitTypes.Normalize(type))
            {
                case UnitTypes.Archer: return "Archer";
                case UnitTypes.Cavalry: return "Cavalry";
                case UnitTypes.Siege: return "Siege";
                default: return "Infantry";
            }
        }

        /// <summary>Cost label for one action: "1 order", "2 orders" (singular for 0 and 1).</summary>
        static string OrderCost(string type)
        {
            int cost = BalanceConfig.CommandPointCost(type);
            return cost + (cost >= 2 ? " orders" : " order");
        }

        /// <summary>Parenthesized cost suffix for an order button: "(1 order)", "(2 orders)", "(0 order)".</summary>
        static string OrderCostSuffix(string type) => "(" + OrderCost(type) + ")";

        static string FirstReason(string current, string candidate) => current ?? candidate;

        int MilitaryLevel() => obs != null ? obs.ResearchLevel(ResearchLine.Military) : 0;

        // ---------------------------------------------------------------- order buttons
        /// <summary>
        /// One order button. It always submits a real ActionCommand through SubmitHuman and shows the
        /// action's order cost from BalanceConfig; the engine remains the only authority. While
        /// uiInputLocked is set the button is disabled and returns the lock reason for the panel hint.
        /// </summary>
        string OrderButton(Rect r, string type, string targetId, string label, string blockedReason,
            int paramA, int paramB, GUIStyle btn,
            Dictionary<string, string> args = null, string text = null, System.Action onSubmitted = null)
        {
            string reason = uiInputLocked ? LockedReason() : blockedReason;
            bool available = reason == null;
            GUIStyle style = available
                ? btn
                : (btn.fontSize <= 14 ? uiButtonDisabledSmall : uiButtonDisabled);
            string buttonText = $"{label} {OrderCostSuffix(type)}";
            float wantedWidth = Mathf.Max(r.width, style.CalcSize(new GUIContent(buttonText)).x + 16f);
            r.width = Mathf.Min(wantedWidth, Mathf.Max(80f, ContentRight - r.x - 2f));
            buttonText = EllipsizeToWidth(style, buttonText, r.width - 12f);

            var previous = GUI.enabled;
            GUI.enabled = available;
            if (GUI.Button(r, buttonText, style) && SubmitHuman(new ActionCommand
                {
                    Type = type, TargetId = targetId, ParamA = paramA, ParamB = paramB,
                    Args = args, Text = text, Reason = "UI: " + type,
                }))
                onSubmitted?.Invoke();
            GUI.enabled = previous;
            return available ? null : label + ": " + reason;
        }
    }
}
