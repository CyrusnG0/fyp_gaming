// KingdomDemo (partial) - replay presentation effects: marches, clashes, defeats, lost-from-view and city falls.
//
// Presentation only. ReplayEffectPlanner (engine side) decides what happened and whether the viewed seat may see
// it; this file only draws it. Nothing here reads or writes authoritative state, and every cue ends by putting the
// scene exactly where the replay engine says it is, so a cut-short cue (step, reset, a new request) can never leave
// the map wrong. Time is replay time: cues advance with the playback speed, freeze while playback is paused, and a
// manual step plays its own cues to the end.

using System.Collections.Generic;
using UnityEngine;
using LuanShi.Engine;

namespace LuanShi
{
    public partial class KingdomDemo : MonoBehaviour
    {
        // Seconds at 1.0x. The replay clock below runs at the playback speed, so 4x plays them four times faster.
        private const float FxMarchSeconds = 0.9f;
        private const float FxClashSeconds = 0.8f;
        private const float FxRemovalSeconds = 0.9f;
        private const float FxOccupySeconds = 0.5f;
        private const float FxCityFallSeconds = 1.5f;
        private const float FxVictoryGraceSeconds = 0.35f;
        private const float FxLineHeight = 0.6f;
        private const float FxLabelRiseWorld = 0.55f;
        private const float FxLabelSeconds = 1.1f;

        private sealed class FxItem
        {
            public ReplayEffect Effect;
            public float Start, Duration;
            public GameObject Ghost;            // stand-in for an army that no longer has a live banner
            public SpriteRenderer GhostSprite;
            public Vector3 Origin, Target, Centre;
            public LineRenderer Line, Ring;
            public Color Tint;
            public bool Started, Finished;
            public float CityBaseScale;
        }

        private sealed class FxLabel
        {
            public Vector3 World;
            public string Text;
            public Color Color;
            public float Start, Duration;
        }

        private ReplayBoardSnapshot _fxBefore;
        private readonly List<FxItem> _fxItems = new List<FxItem>();
        private readonly List<FxLabel> _fxLabels = new List<FxLabel>();
        private readonly HashSet<string> _fxHeldArmies = new HashSet<string>();
        private readonly Dictionary<string, string> _fxCityOwnerHold = new Dictionary<string, string>();
        private float _fxClock;
        private bool _fxManual;            // the current cues came from a manual step: they play even while paused
        private bool _fxAnimateNext = true;
        private bool _fxHoldVictory;
        private float _fxVictoryReleaseAt;
        private Material _fxLineMaterial;

        /// <summary>True while a city is falling: the full-screen victory banner waits for the capture to be seen.</summary>
        bool ReplayEffectsHoldVictory() => replayMode && _fxHoldVictory;

        /// <summary>The owner colour a city should show right now: the old owner until the fall cue reaches its midpoint.</summary>
        string ReplayEffectCityOwner(string cityId, string actualOwner)
            => _fxCityOwnerHold.TryGetValue(cityId, out string held) ? held : actualOwner;

        bool ReplayEffectsAnimating => _fxItems.Count > 0;

        // ------------------------------------------------------------------ hooks from the replay controller

        /// <summary>Forget the baseline and drop every cue (run opened, replay reset). The next sync only captures the board.</summary>
        void ResetReplayEffects()
        {
            FinishReplayEffectsNow();
            _fxBefore = null;
            _fxAnimateNext = true;
            _fxManual = false;
        }

        /// <summary>Called at the start of a board sync: ends any cue still playing so the sync starts from the true board.</summary>
        void ReplayEffectsBeforeSync() => FinishReplayEffectsNow();

        /// <summary>
        /// Called at the end of a board sync, once the banners and the viewed seat's observation are current. Compares the
        /// board with the last one this viewer saw and starts the cues. A season skip or the first sync only records the board.
        /// </summary>
        void ReplayEffectsAfterSync(bool manualStep)
        {
            if (engine == null || obs == null) return;
            bool animate = _fxAnimateNext;
            _fxAnimateNext = true;
            ReplayBoardSnapshot before = _fxBefore;
            _fxBefore = ReplayBoardSnapshot.Capture(engine, obs, currentSeat);
            if (before == null || !animate || _replaySession == null) return;

            List<ReplayEffect> effects = ReplayEffectPlanner.Plan(before, engine, obs, currentSeat);
            if (effects.Count == 0) return;
            _fxManual = manualStep;
            StartReplayEffects(effects);
        }

        /// <summary>Per frame, from the replay tick. Advances cues at playback speed unless playback is paused.</summary>
        void TickReplayEffects(float deltaTime)
        {
            if (_fxItems.Count == 0 && _fxLabels.Count == 0 && !_fxHoldVictory) return;
            bool paused = _replaySession != null && _replaySession.State == ReplayState.Paused && !_replaySession.IsCompleted;
            if (!_fxManual && paused) return;                      // pause freezes cues; a manual step plays its own
            float speed = _replaySession != null ? Mathf.Max(0.25f, _replaySession.Speed) : 1f;
            _fxClock += deltaTime * speed;

            bool anyLeft = false;
            foreach (FxItem item in _fxItems)
            {
                if (item.Finished) continue;
                if (_fxClock < item.Start) { anyLeft = true; continue; }
                if (!item.Started) BeginFx(item);
                float t = Mathf.Clamp01((_fxClock - item.Start) / item.Duration);
                UpdateFx(item, t);
                if (t >= 1f) EndFx(item); else anyLeft = true;
            }
            _fxLabels.RemoveAll(l => _fxClock >= l.Start + l.Duration);

            if (!anyLeft)
            {
                _fxItems.Clear();
                _fxManual = false;
            }
            if (_fxHoldVictory && !anyLeft && _fxClock >= _fxVictoryReleaseAt) _fxHoldVictory = false;
        }

        // ------------------------------------------------------------------ scheduling

        void StartReplayEffects(List<ReplayEffect> effects)
        {
            _fxClock = 0f;
            float cursor = 0f, marchEnd = 0f, clashEnd = 0f, removalEnd = 0f, occupyEnd = 0f;
            bool anyClash = false;

            foreach (ReplayEffect e in effects) if (e.Kind == ReplayEffectKind.March && !e.Occupy) { marchEnd = FxMarchSeconds; }
            foreach (ReplayEffect e in effects) if (e.Kind == ReplayEffectKind.Clash) { anyClash = true; clashEnd = marchEnd + FxClashSeconds; }
            float clashStart = marchEnd;
            if (!anyClash) clashEnd = marchEnd;
            float removalStart = anyClash ? clashStart + FxClashSeconds * 0.55f : marchEnd;
            foreach (ReplayEffect e in effects)
                if (e.Kind == ReplayEffectKind.Defeat || e.Kind == ReplayEffectKind.Garrison || e.Kind == ReplayEffectKind.OutOfSight)
                    removalEnd = removalStart + FxRemovalSeconds;
            cursor = Mathf.Max(clashEnd, removalEnd);
            float occupyStart = cursor;
            foreach (ReplayEffect e in effects) if (e.Kind == ReplayEffectKind.March && e.Occupy) occupyEnd = occupyStart + FxOccupySeconds;
            cursor = Mathf.Max(cursor, occupyEnd);
            float fallStart = cursor;

            foreach (ReplayEffect e in effects)
            {
                var item = new FxItem { Effect = e };
                switch (e.Kind)
                {
                    case ReplayEffectKind.March:
                        item.Start = e.Occupy ? occupyStart : 0f;
                        item.Duration = e.Occupy ? FxOccupySeconds : FxMarchSeconds;
                        break;
                    case ReplayEffectKind.Clash:
                        item.Start = clashStart; item.Duration = FxClashSeconds;
                        break;
                    case ReplayEffectKind.CityFall:
                        item.Start = fallStart; item.Duration = FxCityFallSeconds;
                        break;
                    default:
                        item.Start = removalStart; item.Duration = FxRemovalSeconds;
                        break;
                }
                PrepareFx(item);
                _fxItems.Add(item);
                if (e.Kind == ReplayEffectKind.CityFall)
                {
                    _fxHoldVictory = true;
                    _fxVictoryReleaseAt = item.Start + item.Duration + FxVictoryGraceSeconds;
                }
            }
        }

        // ------------------------------------------------------------------ per-cue setup (frame zero)

        void PrepareFx(FxItem item)
        {
            ReplayEffect e = item.Effect;
            item.Tint = OwnerColor(e.OwnerSeatId);
            switch (e.Kind)
            {
                case ReplayEffectKind.March:
                    item.Origin = HexWorld(e.HasOrigin ? e.FromX : e.ToX, e.HasOrigin ? e.FromZ : e.ToZ, 0.5f);
                    item.Target = armyBannerBases.TryGetValue(e.ArmyId, out Vector3 baseAt) ? baseAt : HexWorld(e.ToX, e.ToZ, 0.5f);
                    item.Centre = item.Target;
                    // Park the live banner on its origin now, so the map never flashes the destination first.
                    if (armyObjs.TryGetValue(e.ArmyId, out GameObject go) && go != null && go.activeSelf)
                    {
                        _fxHeldArmies.Add(e.ArmyId);
                        go.transform.position = item.Origin;
                    }
                    break;
                case ReplayEffectKind.Clash:
                    item.Centre = HexWorld(e.ToX, e.ToZ, 0.5f);
                    break;
                case ReplayEffectKind.Defeat:
                case ReplayEffectKind.Garrison:
                case ReplayEffectKind.OutOfSight:
                    item.Origin = HexWorld(e.FromX, e.FromZ, 0.5f);
                    MakeGhost(item, e.ArmyId, e.OwnerSeatId);
                    break;
                case ReplayEffectKind.CityFall:
                    item.Origin = HexWorld(e.ToX, e.ToZ, FxLineHeight);
                    item.Centre = item.Origin;
                    // Keep the old owner's colour until the cue reaches its midpoint.
                    _fxCityOwnerHold[e.CityId] = e.OldOwnerSeatId;
                    TintCity(e.CityId);
                    if (cityObjs.TryGetValue(e.CityId, out GameObject city) && city != null) item.CityBaseScale = city.transform.localScale.x;
                    break;
            }
        }

        void BeginFx(FxItem item)
        {
            item.Started = true;
            ReplayEffect e = item.Effect;
            switch (e.Kind)
            {
                case ReplayEffectKind.March:
                    if (e.HasOrigin)
                    {
                        item.Line = MakeLine(2, item.Tint, e.Retreat ? 0.05f : 0.09f);
                        item.Line.SetPosition(0, Raise(item.Origin));
                        item.Line.SetPosition(1, Raise(item.Origin));
                    }
                    else item.Ring = MakeRing(item.Tint);
                    if (e.Retreat) AddFxLabel(item.Target + Vector3.up * 0.3f, "retreat", new Color(0.85f, 0.85f, 0.85f));
                    break;
                case ReplayEffectKind.Clash:
                    if (e.AttackerLoss > 0 && armyBannerBases.TryGetValue(e.ArmyId, out Vector3 attacker))
                        AddFxLabel(attacker + Vector3.up * 0.35f, "-" + e.AttackerLoss, OwnerColor(e.OwnerSeatId));
                    if (e.DefenderLoss > 0)
                        AddFxLabel(HexWorld(e.ToX, e.ToZ, 0.5f) + Vector3.up * 0.35f, "-" + e.DefenderLoss, new Color(0.95f, 0.45f, 0.35f));
                    item.Ring = MakeRing(new Color(1f, 0.85f, 0.35f));
                    break;
                case ReplayEffectKind.Defeat:
                    AddFxLabel(item.Origin + Vector3.up * 0.45f, "destroyed", new Color(1f, 0.35f, 0.3f));
                    break;
                case ReplayEffectKind.Garrison:
                    AddFxLabel(item.Origin + Vector3.up * 0.45f, "garrisoned", new Color(0.7f, 0.85f, 1f));
                    break;
                case ReplayEffectKind.OutOfSight:
                    AddFxLabel(item.Origin + Vector3.up * 0.45f, "out of sight", new Color(0.78f, 0.78f, 0.78f));
                    break;
                case ReplayEffectKind.CityFall:
                    item.Ring = MakeRing(OwnerColor(e.NewOwnerSeatId));
                    AddFxLabel(item.Origin + Vector3.up * 0.7f, "city captured", OwnerColor(e.NewOwnerSeatId));
                    break;
            }
        }

        // ------------------------------------------------------------------ per-frame animation

        void UpdateFx(FxItem item, float t)
        {
            ReplayEffect e = item.Effect;
            switch (e.Kind)
            {
                case ReplayEffectKind.March:
                {
                    float eased = t * t * (3f - 2f * t);
                    Vector3 at = Vector3.Lerp(item.Origin, item.Target, eased) + Vector3.up * (Mathf.Sin(t * Mathf.PI) * 0.12f);
                    if (armyObjs.TryGetValue(e.ArmyId, out GameObject go) && go != null) go.transform.position = at;
                    if (item.Line != null)
                    {
                        item.Line.SetPosition(1, Raise(Vector3.Lerp(item.Origin, item.Target, Mathf.Min(1f, eased * 1.15f))));
                        SetLineAlpha(item.Line, item.Tint, t < 0.7f ? 0.9f : Mathf.Lerp(0.9f, 0f, (t - 0.7f) / 0.3f));
                    }
                    else if (item.Ring != null) PulseRing(item.Ring, item.Centre, item.Tint, 0.15f + 0.3f * t, 1f - t);
                    break;
                }
                case ReplayEffectKind.Clash:
                {
                    if (item.Ring != null) PulseRing(item.Ring, item.Centre, new Color(1f, 0.85f, 0.35f), 0.2f + 0.35f * t, 1f - t);
                    float flash = Mathf.Abs(Mathf.Sin(t * Mathf.PI * 4f)) * (1f - t);
                    FlashArmy(e.ArmyId, flash);
                    if (!string.IsNullOrEmpty(e.DefenderArmyId)) FlashArmy(e.DefenderArmyId, flash);
                    else if (!string.IsNullOrEmpty(e.CityId)) FlashCity(e.CityId, flash);
                    break;
                }
                case ReplayEffectKind.Defeat:
                    if (item.GhostSprite == null) break;
                    {
                        // A hit, then it falls away: red flash and shake first, then it shrinks and drops out.
                        float hit = Mathf.Clamp01(t / 0.3f);
                        float fall = Mathf.Clamp01((t - 0.3f) / 0.7f);
                        Color c = Color.Lerp(item.Tint, new Color(1f, 0.15f, 0.1f), Mathf.Sin(hit * Mathf.PI * 0.5f));
                        c.a = 1f - fall;
                        item.GhostSprite.color = c;
                        float shake = t < 0.3f ? Mathf.Sin(t * 90f) * 0.05f : 0f;
                        item.Ghost.transform.position = item.Origin + new Vector3(shake, -fall * 0.15f, 0f);
                        item.Ghost.transform.localScale = Vector3.one * ArmyBannerWorldScale * Mathf.Lerp(1f, 0.15f, fall);
                    }
                    break;
                case ReplayEffectKind.Garrison:
                    if (item.GhostSprite == null) break;
                    {
                        Color c = Color.Lerp(item.Tint, new Color(0.75f, 0.88f, 1f), t);
                        c.a = 1f - t;
                        item.GhostSprite.color = c;
                        item.Ghost.transform.localScale = Vector3.one * ArmyBannerWorldScale * Mathf.Lerp(1f, 0.6f, t);
                    }
                    break;
                case ReplayEffectKind.OutOfSight:
                    if (item.GhostSprite == null) break;
                    {
                        // Not a defeat: no red, no shrinking, no fall. It desaturates and thins out where it was last seen.
                        Color grey = new Color(0.62f, 0.62f, 0.62f);
                        Color c = Color.Lerp(item.Tint, grey, Mathf.Clamp01(t * 2f));
                        c.a = Mathf.Lerp(1f, 0.0f, Mathf.SmoothStep(0f, 1f, t));
                        item.GhostSprite.color = c;
                        item.Ghost.transform.position = item.Origin + Vector3.up * (t * 0.12f);
                    }
                    break;
                case ReplayEffectKind.CityFall:
                {
                    if (item.Ring != null) PulseRing(item.Ring, item.Centre, OwnerColor(t < 0.45f ? e.OldOwnerSeatId : e.NewOwnerSeatId), 0.35f + 0.25f * Mathf.Sin(t * Mathf.PI * 3f), 1f - 0.4f * t);
                    if (t >= 0.45f && _fxCityOwnerHold.Remove(e.CityId)) TintCity(e.CityId);   // the colour changes under the highlight
                    if (cityObjs.TryGetValue(e.CityId, out GameObject city) && city != null && item.CityBaseScale > 0f)
                        city.transform.localScale = Vector3.one * (item.CityBaseScale * (1f + 0.18f * Mathf.Sin(t * Mathf.PI)));
                    FlashCity(e.CityId, Mathf.Abs(Mathf.Sin(t * Mathf.PI * 2f)) * 0.5f);
                    break;
                }
            }
        }

        void EndFx(FxItem item)
        {
            item.Finished = true;
            ReplayEffect e = item.Effect;
            if (item.Line != null) Destroy(item.Line.gameObject);
            if (item.Ring != null) Destroy(item.Ring.gameObject);
            if (item.Ghost != null) Destroy(item.Ghost);
            item.Line = null; item.Ring = null; item.Ghost = null; item.GhostSprite = null;
            RestoreAfterFx(e, item);
        }

        /// <summary>Puts a cue's subject exactly where the engine says it is, whether the cue ran out or was cut short.</summary>
        void RestoreAfterFx(ReplayEffect e, FxItem item)
        {
            if (e.Kind == ReplayEffectKind.March)
            {
                _fxHeldArmies.Remove(e.ArmyId);
                if (engine != null && engine.State.FindArmy(e.ArmyId) != null) SyncArmyVisual(e.ArmyId);
            }
            else if (e.Kind == ReplayEffectKind.Clash)
            {
                RestoreArmyColour(e.ArmyId);
                if (!string.IsNullOrEmpty(e.DefenderArmyId)) RestoreArmyColour(e.DefenderArmyId);
                else if (!string.IsNullOrEmpty(e.CityId) && engine != null) TintCity(e.CityId);
            }
            else if (e.Kind == ReplayEffectKind.CityFall)
            {
                _fxCityOwnerHold.Remove(e.CityId);
                if (cityObjs.TryGetValue(e.CityId, out GameObject city) && city != null && item.CityBaseScale > 0f)
                    city.transform.localScale = Vector3.one * item.CityBaseScale;
                if (engine != null) TintCity(e.CityId);
            }
        }

        /// <summary>Ends every cue at once and restores the true board. Used before a sync, on step/reset and when a run changes.</summary>
        void FinishReplayEffectsNow()
        {
            foreach (FxItem item in _fxItems)
            {
                if (item.Finished) continue;
                EndFx(item);
            }
            _fxItems.Clear();
            _fxLabels.Clear();
            _fxHeldArmies.Clear();
            _fxCityOwnerHold.Clear();
            _fxHoldVictory = false;
            _fxManual = false;
        }

        // ------------------------------------------------------------------ labels (drawn from OnGUI)

        void AddFxLabel(Vector3 world, string text, Color color)
            => _fxLabels.Add(new FxLabel { World = world, Text = text, Color = color, Start = _fxClock, Duration = FxLabelSeconds });

        /// <summary>Floating loss numbers and cue names, projected like the city tags. Called next to DrawCityLabels.</summary>
        void DrawReplayEffectLabels()
        {
            if (!replayMode || _fxLabels.Count == 0 || Camera.main == null || activeTab != "map" || uiCityTag == null) return;
            foreach (FxLabel label in _fxLabels)
            {
                float age = Mathf.Clamp01((_fxClock - label.Start) / label.Duration);
                Vector3 world = label.World + Vector3.up * (FxLabelRiseWorld * age);
                Vector3 screen = Camera.main.WorldToScreenPoint(world);
                if (screen.z <= 0f) continue;
                UiPointerMapping.ToDesignSpace(screen.x, screen.y, Screen.width, Screen.height, uiScale, out float dx, out float dy);
                var size = uiCityTag.CalcSize(new GUIContent(label.Text));
                var rect = new Rect(dx - size.x * 0.5f - 4f, dy - size.y * 0.5f, size.x + 8f, size.y);
                float alpha = age < 0.75f ? 1f : 1f - (age - 0.75f) / 0.25f;
                FillRect(rect, new Color(0.08f, 0.07f, 0.06f, 0.78f * alpha));
                Color previous = uiCityTag.normal.textColor;
                uiCityTag.normal.textColor = new Color(label.Color.r, label.Color.g, label.Color.b, alpha);
                GUI.Label(rect, label.Text, uiCityTag);
                uiCityTag.normal.textColor = previous;
            }
        }

        // ------------------------------------------------------------------ small helpers

        Vector3 HexWorld(int x, int z, float height)
        {
            var node = TBTK.GridManager.GetNode(x, z);
            Vector3 p = node != null ? node.GetPos() : Vector3.zero;
            p.y = height;
            return p;
        }

        static Vector3 Raise(Vector3 p) { p.y = FxLineHeight; return p; }

        void MakeGhost(FxItem item, string armyId, string ownerSeat)
        {
            Sprite sprite = null;
            if (armyObjs.TryGetValue(armyId, out GameObject live) && live != null)
            {
                SpriteRenderer source = live.GetComponentInChildren<SpriteRenderer>(true);
                if (source != null) sprite = source.sprite;
            }
            if (sprite == null)
                sprite = Sprite.Create(Texture2D.whiteTexture, new Rect(0, 0, Texture2D.whiteTexture.width, Texture2D.whiteTexture.height),
                    new Vector2(0.5f, 0.5f), 100f);
            var go = new GameObject("ReplayFxGhost_" + armyId);
            go.transform.position = item.Origin;
            go.transform.localEulerAngles = new Vector3(45f, 0f, 0f);
            go.transform.localScale = Vector3.one * ArmyBannerWorldScale;
            var renderer = go.AddComponent<SpriteRenderer>();
            renderer.sprite = sprite;
            renderer.color = OwnerColor(ownerSeat);
            renderer.sortingOrder = convertedArmySortingOrder + 1;
            item.Ghost = go;
            item.GhostSprite = renderer;
        }

        Material FxLineMaterial()
        {
            if (_fxLineMaterial != null) return _fxLineMaterial;
            Shader shader = Shader.Find("Sprites/Default") ?? Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Unlit/Color");
            _fxLineMaterial = shader != null ? new Material(shader) : MarkerMaterial(Color.white);
            return _fxLineMaterial;
        }

        LineRenderer MakeLine(int points, Color color, float width)
        {
            var go = new GameObject("ReplayFxLine");
            var line = go.AddComponent<LineRenderer>();
            line.sharedMaterial = FxLineMaterial();
            line.useWorldSpace = true;
            line.positionCount = points;
            line.numCapVertices = 4;
            line.startWidth = width; line.endWidth = width * 2.2f;   // thicker toward the destination: reads as an arrow
            line.sortingOrder = convertedArmySortingOrder + 2;
            SetLineAlpha(line, color, 0.9f);
            return line;
        }

        LineRenderer MakeRing(Color color)
        {
            var line = MakeLine(33, color, 0.06f);
            line.endWidth = 0.06f;
            line.loop = true;
            return line;
        }

        void PulseRing(LineRenderer ring, Vector3 centre, Color color, float radius, float alpha)
        {
            if (ring == null) return;
            int n = ring.positionCount;
            for (int i = 0; i < n; i++)
            {
                float a = i / (float)(n - 1) * Mathf.PI * 2f;
                ring.SetPosition(i, new Vector3(centre.x + Mathf.Cos(a) * radius, FxLineHeight, centre.z + Mathf.Sin(a) * radius));
            }
            SetLineAlpha(ring, color, Mathf.Clamp01(alpha));
        }

        static void SetLineAlpha(LineRenderer line, Color color, float alpha)
        {
            var c = new Color(color.r, color.g, color.b, alpha);
            line.startColor = c; line.endColor = c;
        }

        void FlashArmy(string armyId, float amount)
        {
            if (!armyObjs.TryGetValue(armyId, out GameObject go) || go == null || !go.activeSelf) return;
            ArmyState state = engine != null ? engine.State.FindArmy(armyId) : null;
            Color owner = OwnerColor(state != null ? state.OwnerSeatId : null);
            foreach (SpriteRenderer sprite in go.GetComponentsInChildren<SpriteRenderer>())
                sprite.color = Color.Lerp(owner, new Color(1f, 0.95f, 0.8f), Mathf.Clamp01(amount));
        }

        void RestoreArmyColour(string armyId)
        {
            if (engine != null && engine.State.FindArmy(armyId) != null) TintArmy(armyId);
        }

        void FlashCity(string cityId, float amount)
        {
            if (!cityObjs.TryGetValue(cityId, out GameObject go) || go == null) return;
            CityState city = engine != null ? engine.State.FindCity(cityId) : null;
            string owner = city != null ? ReplayEffectCityOwner(cityId, city.OwnerSeatId) : null;
            Color baseColour = OwnerColor(owner);
            SpriteRenderer sprite = go.GetComponentInChildren<SpriteRenderer>();
            if (sprite != null) sprite.color = Color.Lerp(baseColour, Color.white, Mathf.Clamp01(amount));
        }
    }
}
