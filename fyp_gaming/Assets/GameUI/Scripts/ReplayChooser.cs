// KingdomDemo (partial) - replay run chooser: named matches first, plus manual run-id entry.
//
// Offline replay only. Presets come from the local preset file or packaged demo-replays/presets.json
// when present (see ReplayCatalog), merged with curated match names so "Alliance and final plan"
// is always one click away. Opening a run goes through ReplayCatalog.Open and never makes API calls.

using System.Collections.Generic;
using UnityEngine;
using LuanShi.Engine;

namespace LuanShi
{
    public partial class KingdomDemo : MonoBehaviour
    {
        private bool _replayChooserOpen;
        private string _replayRunInput = "";
        private string _replayOpenMessage;
        private bool _replayOpenOk;
        private List<string> _replayOpenNotes;
        private ReplayProvenance _replayProvenance;
        private ReplayProviderProvenance _replayProviderProvenance;
        private bool _replayShowProviderReasoning;
        private Vector2 _replayChooserScroll;
        private readonly Dictionary<string, string> _replayPresetStatus = new Dictionary<string, string>();
        private List<ReplayPreset> _replayOrderedPresets;

        void ToggleReplayChooser()
        {
            _replayChooserOpen = !_replayChooserOpen;
            if (_replayChooserOpen)
            {
                // Opening the list pauses playback; closing it leaves playback paused, so the run never
                // moves while a person is choosing and never restarts by itself. Play resumes it.
                ReplayPause();
                RefreshReplayPresetStatus();
            }
        }

        void RefreshReplayPresetStatus()
        {
            _replayPresetStatus.Clear();
            if (_replayPresets == null) _replayPresets = ReplayCatalog.LoadPresets();
            _replayOrderedPresets = ReplayPanelNavigation.BuildOrderedChooserPresets(_replayPresets);
            foreach (ReplayPreset preset in _replayOrderedPresets)
            {
                ReplayOpenStatus status = ReplayCatalog.Probe(
                    preset.RunId, _replayPresets.SearchRoots, out _, out ReplayProviderProvenance prov);
                string fileStatus = status == ReplayOpenStatus.Ready ? "ready to open"
                    : status == ReplayOpenStatus.Incomplete ? "incomplete files"
                    : status == ReplayOpenStatus.NotFound ? "files not found" : "unusable run id";
                string provShort = prov != null && prov.IsFakeOrScripted ? "FAKE / SCRIPTED | "
                    : (prov != null && prov.IsUnknown ? "Provider unknown | " : "");
                _replayPresetStatus[preset.RunId] = provShort + fileStatus;
            }
        }

        void DrawReplayChooser(float x, float y, float width, Rect area)
        {
            if (_replayPresets == null || _replayOrderedPresets == null)
            {
                _replayPresets = ReplayCatalog.LoadPresets();
                RefreshReplayPresetStatus();
            }

            GUI.Label(new Rect(x, y, width, 18f), "CHOOSE A RECORDED MATCH", uiPanelTitle);
            y += 20f;
            string intro = "Offline replay only (zero model calls). Playback stays paused while this list is open.";
            float introH = Mathf.Max(28f, uiSmallWrap.CalcHeight(new GUIContent(intro), width) + 2f);
            GUI.Label(new Rect(x, y, width, introH), intro, uiSmallWrap);
            y += introH + 4f;

            // Featured one-click button for the primary presentation case
            GUIStyle featuredStyle = CompactButtonStyle(uiTabActive);
            if (GUI.Button(new Rect(x, y, width, 24f),
                "Open Demo Match: " + ReplayCatalog.AllianceFinalPlanName, featuredStyle))
            {
                SwitchToAllianceAndFinalPlan();
                return;
            }
            y += 28f;

            GUI.Label(new Rect(x, y + 2f, 52f, 20f), "Run ID", uiSmall);
            _replayRunInput = GUI.TextField(new Rect(x + 54f, y, width - 54f - 64f, 24f), _replayRunInput ?? "", 96, uiField);
            if (GUI.Button(new Rect(x + width - 60f, y, 60f, 24f), "Open", uiButton))
                SelectReplayRunFromUi(_replayRunInput);
            y += 30f;

            if (!string.IsNullOrEmpty(_replayOpenMessage))
            {
                float h = Mathf.Max(28f, uiSmallWrap.CalcHeight(new GUIContent(_replayOpenMessage), width));
                GUI.Label(new Rect(x, y, width, h), _replayOpenMessage, _replayOpenOk ? uiSmallWrap : uiReasonWrap);
                y += h + 4f;
            }

            GUI.Label(new Rect(x, y, width, 18f), "NAMED MATCHES", uiPanelTitle);
            y += 20f;
            float listHeight = Mathf.Max(80f, area.yMax - y - 40f);
            float rowH = 58f;
            Rect view = new Rect(x, y, width, listHeight);
            _replayChooserScroll = GUI.BeginScrollView(view, _replayChooserScroll,
                new Rect(0, 0, width - 18f, _replayOrderedPresets.Count * rowH));
            for (int i = 0; i < _replayOrderedPresets.Count; i++)
            {
                ReplayPreset preset = _replayOrderedPresets[i];
                float rowY = i * rowH;
                bool isCurrent = _replayBundle?.Summary != null
                    && string.Equals(_replayBundle.Summary.RunId, preset.RunId, System.StringComparison.Ordinal);
                GUIStyle pBtn = isCurrent ? CompactButtonStyle(uiTabActive) : CompactButtonStyle(uiButton);
                if (GUI.Button(new Rect(0, rowY, width * 0.56f, 22f),
                    EllipsizeToWidth(pBtn, preset.Name, width * 0.56f - 8f), pBtn))
                {
                    _replayRunInput = preset.RunId;
                    SelectReplayRunFromUi(preset.RunId);
                    GUI.EndScrollView();
                    return;
                }
                string status = _replayPresetStatus.TryGetValue(preset.RunId, out string st) ? st : "not checked";
                GUIStyle stStyle = status.Contains("FAKE / SCRIPTED") || status.Contains("Provider unknown") || status.Contains("not found")
                    ? uiReason : uiSmall;
                GUI.Label(new Rect(width * 0.56f + 6f, rowY + 2f, width * 0.44f - 24f, 18f),
                    EllipsizeToWidth(stStyle, status, width * 0.44f - 24f), stStyle);
                string metaLine = !string.IsNullOrEmpty(preset.Note) ? preset.Note : preset.RunId;
                GUI.Label(new Rect(0, rowY + 24f, width - 18f, 30f),
                    EllipsizeToWidth(uiMonoTiny, metaLine, width - 18f), uiMonoTiny);
            }
            GUI.EndScrollView();

            if (_replaySession != null && GUI.Button(new Rect(x + width - 80f, area.yMax - 30f, 80f, 22f), "Close", uiButton))
                _replayChooserOpen = false;   // stays paused: see ToggleReplayChooser
        }
    }
}
