using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using LuanShi.Engine;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace LuanShi.EditorTools
{
    /// <summary>
    /// Scripted Play Mode capture of the replay presentation effects, plus the pause/step/speed/reset checks.
    /// Offline: it replays two packaged recordings, makes no model call and never saves the scene.
    ///
    ///   set LUANSHI_FX_OUT=&lt;output dir&gt;
    ///   Unity.exe -projectPath &lt;worktree&gt;/fyp_gaming -executeMethod LuanShi.EditorTools.ReplayEffectsRecorder.Run
    ///
    /// For each clip it opens the demo scene (in memory), turns on Replay Mode with the clip's run, fast-forwards
    /// with cues off to just before the interesting requests, plays them with cues on, and writes one PNG per
    /// rendered frame at a fixed 30 fps. A final "controls" pass asserts pause, manual step, speed and reset
    /// behaviour and writes the result to controls.txt. Entering Play Mode reloads the domain, so the position is
    /// kept in <see cref="SessionState"/> and the update hook is restored by the static constructor.
    /// </summary>
    [InitializeOnLoad]
    public static class ReplayEffectsRecorder
    {
        private const string DemoScene = "Assets/GameUI/Scenes/LuanShi_Demo.unity";
        private const string Pact = "run-20261130155425779-38a4f5e9";
        private const string Alliance = "run-20261130164803769-ddfb40e2";
        private const string ActiveKey = "LuanShi.FxRecorder.Active";
        private const string DirKey = "LuanShi.FxRecorder.Dir";
        private const string ClipKey = "LuanShi.FxRecorder.Clip";
        private const string PhaseKey = "LuanShi.FxRecorder.Phase";
        private const string IdleKey = "LuanShi.FxRecorder.Idle";
        private const int FrameRate = 30;

        private struct Clip
        {
            public string Name, Run;
            public int FastForward;      // requests applied with cues off before recording
            public int Frames;           // frames to capture (30 per second)
            public float Speed;
            public int FocusX, FocusZ;   // hex to bring to the left-centre of the screen, clear of the replay panel
        }

        // Frame counts include the 0.8 s step gap plus the cues and a hold on the final state.
        private static readonly Clip[] Clips =
        {
            new Clip { Name = "1_pact_march_assault_cityfall", Run = Pact, FastForward = 59, Frames = 300, Speed = 1f, FocusX = 19, FocusZ = 9 },
            new Clip { Name = "2_alliance_battle_defeat_cityfall", Run = Alliance, FastForward = 323, Frames = 330, Speed = 1f, FocusX = 19, FocusZ = 8 },
            new Clip { Name = "3_pact_out_of_sight", Run = Pact, FastForward = 39, Frames = 90, Speed = 1f, FocusX = 12, FocusZ = 8 },
        };

        private static bool _hooked;
        private static int _wait;
        private static ReplayFxFrameGrabber _grabber;
        private static readonly List<string> Report = new List<string>();

        static ReplayEffectsRecorder()
        {
            if (SessionState.GetBool(ActiveKey, false)) Hook();
        }

        public static void Run()
        {
            string dir = Environment.GetEnvironmentVariable("LUANSHI_FX_OUT");
            if (string.IsNullOrEmpty(dir)) dir = Path.Combine(Path.GetFullPath(Path.Combine(Application.dataPath, "..")), "..", "runs", "replay-effects");
            Directory.CreateDirectory(dir);
            SessionState.SetString(DirKey, dir.Replace('\\', '/'));
            SessionState.SetInt(ClipKey, 0);
            SessionState.SetString(PhaseKey, "select");
            SessionState.SetInt(IdleKey, 0);
            SessionState.SetBool(ActiveKey, true);
            Hook();
        }

        /// <summary>
        /// Batch-mode check on Unity's own (Mono) runtime: replays both victory recordings to the end and writes the
        /// final report's verdict, observation matches and position checks to LUANSHI_FX_OUT/victories.txt.
        ///   Unity.exe -batchmode -nographics -quit -projectPath ... -executeMethod LuanShi.EditorTools.ReplayEffectsRecorder.VerifyVictories
        /// </summary>
        public static void VerifyVictories()
        {
            string dir = Environment.GetEnvironmentVariable("LUANSHI_FX_OUT");
            Directory.CreateDirectory(dir);
            string root = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "demo-replays"));
            var sb = new StringBuilder();
            sb.AppendLine("runtime: " + Application.unityVersion + " Mono, runs dir: demo-replays");
            int failures = 0;
            foreach (string runId in new[] { Pact, Alliance })
            {
                ReplayOpenResult open = ReplayCatalog.Open(runId, new[] { root }, null);
                if (!open.Ok) { sb.AppendLine(runId + ": cannot open: " + open.Message); failures++; continue; }
                ReplaySession session = open.Session;
                session.RunToCompletion();
                ReplayComparisonReport r = session.FinalReport;
                sb.AppendLine(runId + ": status='" + session.HonestStatusLabel + "' rawExact=" + r.RawExactMatch
                    + " obsMatched=" + session.ObservationHashesMatched + " obsMismatched=" + session.ObservationHashMismatches
                    + " actionMismatches=" + session.ActionOutcomeMismatches + " winner=" + session.Engine.State.WinnerSeatId
                    + " directPositions=" + r.DirectObservationCount + " commandPositions=" + r.CommandInferredCount);
                foreach (ReplayPositionCheck pc in r.PositionChecks)
                    if (pc.VerifiedByLogs && (!pc.Matched || (pc.VerificationBasis ?? "").StartsWith("recorded capture", StringComparison.Ordinal)))
                        sb.AppendLine("   " + pc.EntityId + " expected (" + pc.ExpectedX + "," + pc.ExpectedZ + ") actual (" + pc.ActualX + "," + pc.ActualZ + ") matched=" + pc.Matched + " :: " + pc.VerificationBasis);
                if (!r.RawExactMatch) failures++;
            }
            File.WriteAllText(Path.Combine(dir, "victories.txt"), sb.ToString());
            EditorApplication.Exit(failures == 0 ? 0 : 1);
        }

        private static void Hook() { if (_hooked) return; _hooked = true; EditorApplication.update += Tick; }
        private static void Unhook() { if (!_hooked) return; _hooked = false; EditorApplication.update -= Tick; }

        private static string Dir => SessionState.GetString(DirKey, "");
        private static string Phase { get => SessionState.GetString(PhaseKey, "select"); set => SessionState.SetString(PhaseKey, value); }
        private static int ClipIndex { get => SessionState.GetInt(ClipKey, 0); set => SessionState.SetInt(ClipKey, value); }
        private static bool Controls => ClipIndex >= Clips.Length;

        private static void Tick()
        {
            try
            {
                if (!SessionState.GetBool(ActiveKey, false)) { Unhook(); return; }
                if (EditorApplication.isCompiling || EditorApplication.isUpdating) return;

                if (Phase == "select")
                {
                    int idle = SessionState.GetInt(IdleKey, 0) + 1;
                    SessionState.SetInt(IdleKey, idle);
                    if (idle < 60 || EditorApplication.isPlaying) return;
                    EditorSceneManager.OpenScene(DemoScene, OpenSceneMode.Single);
                    var demo = UnityEngine.Object.FindAnyObjectByType<KingdomDemo>();
                    if (demo == null) { Finish(4, "the demo scene has no KingdomDemo component"); return; }
                    string run = Controls ? Alliance : Clips[ClipIndex].Run;
                    SetField(demo, "replayMode", true);
                    SetField(demo, "spectatorMode", false);
                    SetField(demo, "replayRunId", run);
                    Phase = "enter";
                    EditorApplication.EnterPlaymode();
                    return;
                }

                if (Phase == "exit")
                {
                    if (EditorApplication.isPlaying) return;
                    SessionState.SetInt(IdleKey, 0);
                    if (ClipIndex > Clips.Length) { Finish(0, "done"); return; }
                    Phase = "select";
                    return;
                }

                if (!EditorApplication.isPlaying) return;
                if (_wait > 0) { _wait--; return; }
                KingdomDemo live = UnityEngine.Object.FindAnyObjectByType<KingdomDemo>();
                if (live == null || !AsBool(Get(live, "ready")) || Get(live, "_replaySession") == null) return;

                if (Phase == "enter") { Time.captureFramerate = FrameRate; Phase = Controls ? "controls" : "ff"; _wait = 20; return; }
                if (Phase == "ff") { FastForward(live, Clips[ClipIndex]); return; }
                if (Phase == "record") { RecordStep(live, Clips[ClipIndex]); return; }
                if (Phase == "controls") { ControlsStep(live); return; }
            }
            catch (Exception e)
            {
                Finish(2, "recorder threw: " + e);
            }
        }

        // ------------------------------------------------------------------ clips

        private static void FastForward(KingdomDemo demo, Clip clip)
        {
            object session = Get(demo, "_replaySession");
            for (int i = 0; i < clip.FastForward; i++)
            {
                Set(demo, "_fxAnimateNext", false);   // snap: no cues while skipping to the interesting requests
                Call(demo, "ReplayStepRequest");
            }
            Call(demo, "ReplaySetSpeed", clip.Speed);
            FrameCamera(clip.FocusX, clip.FocusZ);
            _wait = 30;
            var go = new GameObject("ReplayFxFrameGrabber") { hideFlags = HideFlags.HideAndDontSave };
            _grabber = go.AddComponent<ReplayFxFrameGrabber>();
            string clipDir = Path.Combine(Dir, Clips[ClipIndex].Name).Replace('\\', '/');
            Directory.CreateDirectory(clipDir);
            _grabber.Dir = clipDir;
            _grabber.Capturing = true;
            Call(demo, "ReplayPlay");
            Report.Add(clip.Name + ": started at request index " + Prop(session, "CurrentRequestIndex"));
            Phase = "record";
        }

        /// <summary>Slides the camera over the ground so the hex sits at the left-centre of the screen.</summary>
        private static void FrameCamera(int x, int z)
        {
            Camera cam = Camera.main;
            var node = TBTK.GridManager.GetNode(x, z);
            if (cam == null || node == null) return;
            var control = UnityEngine.Object.FindAnyObjectByType<TBTK.CameraControl>();
            if (control != null) control.enabled = false;
            Vector3 hex = node.GetPos();
            var plane = new Plane(Vector3.up, new Vector3(0f, hex.y, 0f));
            Vector3 now = cam.WorldToScreenPoint(hex);
            Ray want = cam.ScreenPointToRay(new Vector3(Screen.width * 0.30f, Screen.height * 0.5f, 0f));
            Ray have = cam.ScreenPointToRay(new Vector3(now.x, now.y, 0f));
            if (plane.Raycast(want, out float tw) && plane.Raycast(have, out float th))
                cam.transform.position += have.GetPoint(th) - want.GetPoint(tw);
        }

        private static void RecordStep(KingdomDemo demo, Clip clip)
        {
            if (_grabber == null) _grabber = UnityEngine.Object.FindAnyObjectByType<ReplayFxFrameGrabber>();
            if (_grabber == null || _grabber.Frame < clip.Frames) return;
            _grabber.Capturing = false;
            Report.Add(clip.Name + ": captured " + _grabber.Frame + " frames");
            File.AppendAllText(Path.Combine(Dir, "recorder.log"), string.Join("\n", Report) + "\n");
            Report.Clear();
            UnityEngine.Object.DestroyImmediate(_grabber.gameObject);
            _grabber = null;
            ClipIndex = ClipIndex + 1;
            Phase = "exit";
            EditorApplication.ExitPlaymode();
        }

        // ------------------------------------------------------------------ controls: pause, step, speed, reset

        private static int _cstep, _cframes;
        private static float _clockMark;

        private static void ControlsStep(KingdomDemo demo)
        {
            object session = Get(demo, "_replaySession");
            switch (SessionState.GetInt("LuanShi.FxRecorder.Cstep", 0))
            {
                case 0: // fast-forward to 323, then play: cues start on request 324
                    for (int i = 0; i < 323; i++) { Set(demo, "_fxAnimateNext", false); Call(demo, "ReplayStepRequest"); }
                    Call(demo, "ReplaySetSpeed", 1f);
                    Call(demo, "ReplayPlay");
                    _cframes = 0;
                    Next(1);
                    break;
                case 1: // wait for a cue to be running, then pause
                    if (Animating(demo) && Clock(demo) > 0.4f) { _clockMark = Clock(demo); Call(demo, "ReplayPause"); _cframes = 0; Next(2); }
                    else if (++_cframes > 300) Fail("no cue started for request 324");
                    break;
                case 2: // paused: the cue clock must not move
                    if (++_cframes < 20) break;
                    Check(Mathf.Approximately(_clockMark, Clock(demo)), "pause freezes the cue clock (" + _clockMark + " -> " + Clock(demo) + ")");
                    Check(Animating(demo), "cues are still present while paused");
                    Check(_clockMark > 0.4f, "the pause landed mid-cue (clock " + _clockMark + ")");
                    Call(demo, "ReplayPlay"); _cframes = 0; Next(3);
                    break;
                case 3: // resumed: the clock advances and the cues finish, leaving no leftovers
                    if (++_cframes < 5) break;
                    if (_cframes == 5) Check(Clock(demo) > _clockMark, "resume advances the cue clock");
                    if (Animating(demo)) { if (_cframes > 600) Fail("cues never finished"); break; }
                    Check(Leftovers() == 0, "no cue objects remain after the cues finish (" + Leftovers() + ")");
                    Check(Held(demo) == 0, "no army is left held by a cue (" + Held(demo) + ")");
                    Next(4);
                    break;
                case 4: // speed: the same request takes fewer frames at 4x
                    Call(demo, "ResetReplayEffects");
                    Call(demo, "ReplayReset");
                    for (int i = 0; i < 323; i++) { Set(demo, "_fxAnimateNext", false); Call(demo, "ReplayStepRequest"); }
                    Call(demo, "ReplayPause");
                    Call(demo, "ReplaySetSpeed", 1f);
                    Call(demo, "ReplayStepRequest");   // manual step: plays its own cues even while paused
                    _cframes = 0; Next(5);
                    break;
                case 5:
                    _cframes++;
                    if (Animating(demo)) { if (_cframes > 900) Fail("manual step cues never finished"); break; }
                    SessionState.SetInt("LuanShi.FxRecorder.F1", _cframes);
                    Check(_cframes > 20, "a manual step plays its cues while paused (" + _cframes + " frames at 1x)");
                    Call(demo, "ReplayReset");
                    for (int i = 0; i < 323; i++) { Set(demo, "_fxAnimateNext", false); Call(demo, "ReplayStepRequest"); }
                    Call(demo, "ReplaySetSpeed", 4f);
                    Call(demo, "ReplayStepRequest");
                    _cframes = 0; Next(6);
                    break;
                case 6:
                    _cframes++;
                    if (Animating(demo)) { if (_cframes > 900) Fail("4x step cues never finished"); break; }
                    int f1 = SessionState.GetInt("LuanShi.FxRecorder.F1", 0);
                    Check(_cframes * 2 < f1, "4x plays the same cues in far fewer frames (" + _cframes + " vs " + f1 + ")");
                    // reset in the middle of a cue
                    Call(demo, "ReplayReset");
                    for (int i = 0; i < 323; i++) { Set(demo, "_fxAnimateNext", false); Call(demo, "ReplayStepRequest"); }
                    Call(demo, "ReplaySetSpeed", 1f);
                    Call(demo, "ReplayStepRequest");
                    _cframes = 0; Next(7);
                    break;
                case 7:
                    if (++_cframes < 25) break;
                    Check(Animating(demo), "a cue is running before the mid-cue reset");
                    Call(demo, "ReplayReset");
                    Check(!Animating(demo), "reset ends the running cue");
                    Check(Held(demo) == 0, "reset releases every held army (" + Held(demo) + ")");
                    Check(!AsBool(Call(demo, "ReplayEffectsHoldVictory")), "reset releases the victory hold");
                    Check(Prop(session, "CurrentRequestIndex") is int idx && idx == 0, "reset returns the replay to request 1");
                    _cframes = 0;
                    Next(9);
                    break;
                case 10: // demo shortcuts: both jump straight to their board without cues
                case 11:
                {
                    int which = SessionState.GetInt("LuanShi.FxRecorder.Cstep", 0) == 10 ? 0 : 1;
                    object cues = Call(typeof(ReplayPanelNavigation), "DemoCuesForRun", Get(demo, "_replayBundle"), (string)Get(demo, "_replayRunInput"));
                    var list = cues as IReadOnlyList<ReplayDemoCue>;
                    if (list == null || list.Count < 2) { Fail("the demo cues are not offered for this run"); break; }
                    Call(demo, "ResetReplayEffects");
                    Call(demo, "JumpToReplayCue", list[which]);
                    bool animating = Animating(demo);
                    int index = Prop(session, "CurrentRequestIndex") is int i ? i : -1;
                    Check(!animating, "shortcut " + (which + 1) + " (" + list[which].ButtonLabel + ") plays no cues on the way");
                    Check(index == list[which].AppliedRequestTarget, "shortcut " + (which + 1) + " lands on applied request " + list[which].AppliedRequestTarget + " (at " + index + ")");
                    Check(Leftovers() == 0, "shortcut " + (which + 1) + " leaves no cue objects");
                    _cframes = 0;
                    Next(which == 0 ? 11 : 8);
                    break;
                }
                case 9: // Destroy() is applied at the end of the frame, so look for leftovers a few frames later
                    if (++_cframes < 5) break;
                    Check(Leftovers() == 0, "reset leaves no cue objects (" + Leftovers() + ")");
                    Next(10);
                    break;
                case 8:
                    File.WriteAllText(Path.Combine(Dir, "controls.txt"), string.Join("\n", Report) + "\n");
                    ClipIndex = Clips.Length + 1;
                    Phase = "exit";
                    EditorApplication.ExitPlaymode();
                    break;
            }
        }

        private static void Next(int step) => SessionState.SetInt("LuanShi.FxRecorder.Cstep", step);

        private static void Check(bool ok, string what)
        {
            if (string.IsNullOrEmpty(what)) return;
            Report.Add((ok ? "PASS " : "FAIL ") + what);
        }

        private static void Fail(string why) { Report.Add("FAIL " + why); Next(8); }

        private static bool Animating(KingdomDemo demo) => AsBool(Get(demo, "ReplayEffectsAnimating"));
        private static float Clock(KingdomDemo demo) => Get(demo, "_fxClock") is float f ? f : 0f;
        private static int Held(KingdomDemo demo) => Get(demo, "_fxHeldArmies") is HashSet<string> h ? h.Count : -1;

        private static int Leftovers()
        {
            int n = 0;
            foreach (var t in UnityEngine.Object.FindObjectsByType<Transform>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (t.name.StartsWith("ReplayFxGhost_", StringComparison.Ordinal) || t.name == "ReplayFxLine") n++;
            return n;
        }

        private static void Finish(int code, string reason)
        {
            SessionState.SetBool(ActiveKey, false);
            Unhook();
            File.AppendAllText(Path.Combine(Dir, "recorder.log"), "finish code=" + code + " " + reason + "\n");
            Debug.Log("[fx-recorder] " + reason);
            EditorApplication.Exit(code);
        }

        // ------------------------------------------------------------------ reflection

        private const BindingFlags Any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

        private static object Get(object target, string name)
        {
            Type type = target.GetType();
            while (type != null)
            {
                FieldInfo f = type.GetField(name, Any);
                if (f != null) return f.GetValue(target);
                PropertyInfo p = type.GetProperty(name, Any);
                if (p != null && p.CanRead) return p.GetValue(target);
                type = type.BaseType;
            }
            return null;
        }

        private static object Prop(object target, string name) => Get(target, name);

        private static void Set(object target, string name, object value)
        {
            FieldInfo f = target.GetType().GetField(name, Any);
            if (f == null) throw new InvalidOperationException("no field " + name);
            f.SetValue(target, value);
        }

        private static void SetField(object target, string name, object value) => Set(target, name, value);

        private static object Call(object target, string name, params object[] args)
        {
            bool isStatic = target is Type;
            Type owner = isStatic ? (Type)target : target.GetType();
            foreach (MethodInfo m in owner.GetMethods(Any | BindingFlags.Static))
            {
                if (m.Name != name || m.GetParameters().Length < args.Length) continue;
                var full = new object[m.GetParameters().Length];
                for (int i = 0; i < full.Length; i++) full[i] = i < args.Length ? args[i] : Type.Missing;
                if (m.GetParameters().Length > args.Length) { for (int i = args.Length; i < full.Length; i++) full[i] = m.GetParameters()[i].DefaultValue; }
                return m.Invoke(isStatic ? null : target, full);
            }
            // properties such as ReplayEffectsAnimating are read through Get
            throw new InvalidOperationException("no method " + name);
        }

        private static bool AsBool(object o) => o is bool b && b;
    }

    /// <summary>Writes one PNG per rendered frame while <see cref="Capturing"/> is set. Editor-only, play-mode-only.</summary>
    public sealed class ReplayFxFrameGrabber : MonoBehaviour
    {
        public string Dir;
        public int Frame;
        public bool Capturing;

        private IEnumerator Start()
        {
            while (true)
            {
                yield return new WaitForEndOfFrame();
                if (!Capturing || string.IsNullOrEmpty(Dir)) continue;
                Texture2D tex = ScreenCapture.CaptureScreenshotAsTexture();
                File.WriteAllBytes(Path.Combine(Dir, "f" + Frame.ToString("D4", CultureInfo.InvariantCulture) + ".png"), tex.EncodeToPNG());
                Destroy(tex);
                Frame++;
            }
        }
    }
}
