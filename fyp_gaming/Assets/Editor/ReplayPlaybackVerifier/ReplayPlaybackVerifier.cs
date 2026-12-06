using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using LuanShi.Engine;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace LuanShi.EditorTools
{
    /// <summary>
    /// Scripted Play Mode check of the replay transport: the cold-start ticker, Next season, Previous season, Pause,
    /// speed, the Before attack framing and playing the finale twice without a reset. Offline: it replays two packaged
    /// recordings, makes no model call and never saves the scene (the scene is only opened in memory).
    ///
    ///   set LUANSHI_PB_OUT=&lt;output dir&gt;
    ///   Unity.exe -projectPath &lt;project&gt; -executeMethod LuanShi.EditorTools.ReplayPlaybackVerifier.Run
    ///
    /// Pass 0 starts with a default recording that does not exist and opens a valid one through the chooser; pass 1
    /// starts on the Alliance recording and walks the controls. Results go to playback.txt, screenshots beside it.
    /// Entering Play Mode reloads the domain, so progress lives in <see cref="SessionState"/>.
    /// </summary>
    [InitializeOnLoad]
    public static class ReplayPlaybackVerifier
    {
        private const string DemoScene = "Assets/GameUI/Scenes/LuanShi_Demo.unity";
        private const string Pact = "run-20261130155425779-38a4f5e9";
        private const string Alliance = "run-20261130164803769-ddfb40e2";
        private const string MissingRun = "run-00000000000000000-missing0";
        private const string ActiveKey = "LuanShi.PbVerifier.Active";
        private const string DirKey = "LuanShi.PbVerifier.Dir";
        private const string PassKey = "LuanShi.PbVerifier.Pass";
        private const string StageKey = "LuanShi.PbVerifier.Stage";

        private static bool _hooked;
        private static IEnumerator _script;
        private static readonly Stack<IEnumerator> Nested = new Stack<IEnumerator>();
        private static int _idle;
        private static readonly List<string> Report = new List<string>();

        static ReplayPlaybackVerifier()
        {
            if (SessionState.GetBool(ActiveKey, false)) Hook();
        }

        public static void Run()
        {
            string dir = Environment.GetEnvironmentVariable("LUANSHI_PB_OUT");
            if (string.IsNullOrEmpty(dir)) dir = Path.Combine(Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..")), "runs", "playback-verify");
            Directory.CreateDirectory(dir);
            SessionState.SetString(DirKey, dir.Replace('\\', '/'));
            SessionState.SetInt(PassKey, 0);
            SessionState.SetString(StageKey, "open");
            SessionState.SetBool(ActiveKey, true);
            Hook();
        }

        private static void Hook() { if (_hooked) return; _hooked = true; EditorApplication.update += Tick; }
        private static void Unhook() { if (!_hooked) return; _hooked = false; EditorApplication.update -= Tick; }
        private static string Dir => SessionState.GetString(DirKey, "");
        private static int Pass { get => SessionState.GetInt(PassKey, 0); set => SessionState.SetInt(PassKey, value); }
        private static string Stage { get => SessionState.GetString(StageKey, "open"); set => SessionState.SetString(StageKey, value); }

        private static void Tick()
        {
            try
            {
                if (!SessionState.GetBool(ActiveKey, false)) { Unhook(); return; }
                if (EditorApplication.isCompiling || EditorApplication.isUpdating) return;

                if (Stage == "open")
                {
                    if (++_idle < 60 || EditorApplication.isPlaying) return;
                    EditorSceneManager.OpenScene(DemoScene, OpenSceneMode.Single);
                    var demo = UnityEngine.Object.FindAnyObjectByType<KingdomDemo>();
                    if (demo == null) { Finish(4, "the demo scene has no KingdomDemo component"); return; }
                    Reflect.Set(demo, "replayMode", true);
                    Reflect.Set(demo, "spectatorMode", false);
                    Reflect.Set(demo, "replayRunId", Pass == 0 ? MissingRun : Alliance);
                    Stage = "play";
                    EditorApplication.EnterPlaymode();
                    return;
                }
                if (Stage == "exit")
                {
                    if (EditorApplication.isPlaying) return;
                    _idle = 0;
                    if (Pass >= 1) { Finish(0, "done"); return; }
                    Pass = Pass + 1;
                    Stage = "open";
                    return;
                }
                if (!EditorApplication.isPlaying) return;
                if (_script == null)
                {
                    var live = UnityEngine.Object.FindAnyObjectByType<KingdomDemo>();
                    if (live == null || !Reflect.Bool(live, "ready")) return;
                    _script = Pass == 0 ? ColdStart(live) : Controls(live);
                }
                if (!Advance())
                {
                    _script = null;
                    File.AppendAllText(Path.Combine(Dir, "playback.txt"), string.Join("\n", Report) + "\n");
                    Report.Clear();
                    Stage = "exit";
                    EditorApplication.ExitPlaymode();
                }
            }
            catch (Exception e)
            {
                Report.Add("FAIL verifier threw: " + e);
                File.AppendAllText(Path.Combine(Dir, "playback.txt"), string.Join("\n", Report) + "\n");
                Finish(2, "threw: " + e.GetType().Name);
            }
        }

        /// <summary>One editor update of the script; a yielded iterator is run to its end before the caller continues.</summary>
        private static bool Advance()
        {
            if (Nested.Count == 0) Nested.Push(_script);
            while (Nested.Count > 0)
            {
                IEnumerator top = Nested.Peek();
                if (!top.MoveNext()) { Nested.Pop(); continue; }
                if (top.Current is IEnumerator inner) { Nested.Push(inner); continue; }
                return true;
            }
            return false;
        }

        private static void Finish(int code, string reason)
        {
            SessionState.SetBool(ActiveKey, false);
            Unhook();
            File.AppendAllText(Path.Combine(Dir, "playback.txt"), "finish code=" + code + " " + reason + "\n");
            EditorApplication.Exit(code);
        }

        private static void Check(bool ok, string what) => Report.Add((ok ? "PASS " : "FAIL ") + what);
        private static void Note(string what) => Report.Add("NOTE " + what);

        private static IEnumerator Seconds(float s)
        {
            double end = EditorApplication.timeSinceStartup + s;
            while (EditorApplication.timeSinceStartup < end) yield return null;
        }

        /// <summary>Waits for a condition; returns false on timeout.</summary>
        private static IEnumerator Until(Func<bool> done, float timeout, Action<bool> result)
        {
            double end = EditorApplication.timeSinceStartup + timeout;
            while (!done()) { if (EditorApplication.timeSinceStartup > end) { result(false); yield break; } yield return null; }
            result(true);
        }

        // ------------------------------------------------------------------ pass 0: the missing default recording

        private static IEnumerator ColdStart(KingdomDemo demo)
        {
            Check(Reflect.Get(demo, "_replaySession") == null, "cold start: the missing default recording leaves no session loaded");
            Check(Reflect.Bool(demo, "_replayChooserOpen"), "cold start: the chooser is open");
            Check(Reflect.Get(demo, "agentTickLoop") == null, "cold start: no replay ticker is running yet (the reproduced state)");

            Reflect.Call(demo, "SelectReplayRunFromUi", Pact);
            object session = Reflect.Get(demo, "_replaySession");
            Check(session != null, "cold start: opening a valid replay through the chooser loads it");
            object loop = Reflect.Get(demo, "agentTickLoop");
            Check(loop != null, "cold start: a successful open starts the replay ticker");
            Check(Reflect.Int(session, "CurrentRequestIndex") == 0, "cold start: the opened replay sits at step 0");

            Reflect.Call(demo, "ReplayPlay");
            bool moved = false;
            yield return Until(() => Reflect.Int(session, "CurrentRequestIndex") >= 2, 12f, ok => moved = ok);
            Check(moved, "cold start: Play advances past step 0 (now at step " + Reflect.Int(session, "CurrentRequestIndex") + ")");

            // Opening other runs must not start a second ticker.
            Reflect.Call(demo, "SelectReplayRunFromUi", Alliance);
            Check(ReferenceEquals(loop, Reflect.Get(demo, "agentTickLoop")), "cold start: opening a second run keeps the same ticker (no duplicate)");
            object second = Reflect.Get(demo, "_replaySession");
            Reflect.Call(demo, "ReplayPlay");
            moved = false;
            yield return Until(() => Reflect.Int(second, "CurrentRequestIndex") >= 2, 12f, ok => moved = ok);
            Check(moved, "cold start: Play advances on the second run too (step " + Reflect.Int(second, "CurrentRequestIndex") + ")");

            // One ticker steps a 4x replay about four times as fast as 1x; two would double that. Count steps over a fixed span.
            Reflect.Call(demo, "ReplayReset");
            Reflect.Call(demo, "ReplaySetSpeed", 1f);
            Reflect.Call(demo, "ReplayPlay");
            int before = Reflect.Int(second, "CurrentRequestIndex");
            yield return Seconds(4f);
            int steps = Reflect.Int(second, "CurrentRequestIndex") - before;
            Note("one ticker at 1x steps " + steps + " requests in 4 s (expected about 5; a duplicate ticker would show about 10)");
            Check(steps >= 3 && steps <= 7, "cold start: the replay steps at the single-ticker rate");
            Reflect.Call(demo, "ReplayPause");
        }

        // ------------------------------------------------------------------ pass 1: the controls on the Alliance recording

        private static IEnumerator Controls(KingdomDemo demo)
        {
            object session = Reflect.Get(demo, "_replaySession");
            Time.captureFramerate = 30;   // render every frame, so the screenshots show what the audience would see
            int firstOfSeason24 = FirstRequestOfSeason((ReplaySession)session, 24);
            int firstOfSeason23 = FirstRequestOfSeason((ReplaySession)session, 23);
            var cues = ReplayPanelNavigation.DemoCuesForRun((ReplayBundle)Reflect.Get(demo, "_replayBundle"), Alliance);
            Check(cues.Count == 2, "the two showcase shortcuts are offered");
            yield return Seconds(1f);

            // Season one: Previous season is disabled and does nothing.
            Check(!ReplayPlaybackNavigation.CanGoToPreviousSeason((ReplaySession)session), "Previous season is disabled in season one");
            Reflect.Call(demo, "ReplayPreviousSeason");
            Check(Reflect.Int(session, "CurrentRequestIndex") == 0, "Previous season does nothing in season one (at step " + Reflect.Int(session, "CurrentRequestIndex") + ", season " + Reflect.Int(session, "CurrentSeason") + ", " + Reflect.Get(session, "State") + ")");

            // Shortcut 1: Closing plan.
            Reflect.Call(demo, "JumpToReplayCue", cues[0]);
            Check(Reflect.Int(session, "CurrentRequestIndex") == cues[0].AppliedRequestTarget, "shortcut Closing plan lands on request " + cues[0].AppliedRequestTarget);
            Check(ReferenceEquals(Reflect.Get(demo, "engine"), Reflect.Get(session, "Engine")), "shortcut Closing plan: the scene follows the session's rebuilt engine");
            Check(!Reflect.Bool(demo, "_replayCameraFramed"), "shortcut Closing plan: leaves the camera on the overview");
            Check((string)Reflect.Get(demo, "_demoPerspectiveSeat") == "seat-0", "shortcut Closing plan: shows Wei");
            Check(!Animating(demo), "shortcut Closing plan: plays no cues on the way");

            // Shortcut 2: Before attack frames Chengdu.
            Reflect.Call(demo, "JumpToReplayCue", cues[1]);
            Check(Reflect.Int(session, "CurrentRequestIndex") == cues[1].AppliedRequestTarget, "shortcut Before attack lands on request " + cues[1].AppliedRequestTarget);
            Check(ReferenceEquals(Reflect.Get(demo, "engine"), Reflect.Get(session, "Engine")), "shortcut Before attack: the scene follows the session's rebuilt engine");
            Check(Reflect.Bool(demo, "_replayCameraFramed"), "shortcut Before attack: frames the assault");
            yield return Seconds(1.5f);   // the camera rig eases toward its zoom target; it must not drift off the framing
            yield return FrameCheck(demo, "before the attack", "s1_before_attack.png", null);
            yield return PlayFinaleBySteps(demo, session, "first finale (Step, Step)", "s2");

            // Finale again without a reset, from the same shortcut.
            Reflect.Call(demo, "JumpToReplayCue", cues[1]);
            Check(!Reflect.Bool(session, "IsCompleted") && Reflect.Get(Reflect.Get(Reflect.Get(demo, "engine"), "State"), "WinnerSeatId") == null, "second jump to Before attack clears the finished match");
            yield return Seconds(0.5f);
            yield return PlayFinaleBySteps(demo, session, "second finale (Step, Step) with no reset", "s3");

            // Previous season from the finished match: start of Season 23, view kept, nothing in flight.
            Reflect.Set(demo, "_demoPerspectiveSeat", "seat-1");
            Reflect.Call(demo, "ReplayPreviousSeason");
            Check(Reflect.Int(session, "CurrentSeason") == 23 && Reflect.Int(session, "CurrentRequestIndex") == firstOfSeason23, "Previous season from the finished match lands at the start of Season 23 (request " + firstOfSeason23 + ")");
            Check(!Reflect.Bool(session, "IsPlaying") && !Reflect.Bool(session, "IsCompleted"), "Previous season leaves the replay paused and not finished");
            Check((string)Reflect.Get(demo, "_demoPerspectiveSeat") == "seat-1", "Previous season keeps the chosen faction view");
            Check(!Animating(demo), "Previous season snaps without cues");
            Check(!Reflect.Bool(demo, "_replayCameraFramed"), "Previous season returns the camera to the overview");
            CheckBoardMatchesEngine(demo, "after Previous season");
            Reflect.Set(demo, "_demoPerspectiveSeat", null);

            // Next season: the rest of Season 23 with cues, pausing when Season 24 begins.
            yield return SeasonRun(demo, session, "Next season (Season 23)", firstOfSeason24);
            // Next season again: the finale (Season 24) plays out and the match finishes.
            Reflect.Call(demo, "ReplayPlaySeason");
            bool finished = false;
            bool sawCue = false, sawHold = false;
            yield return Until(() => { sawCue |= Animating(demo); sawHold |= Reflect.Bool(demo, "_fxHoldVictory"); return Reflect.Bool(session, "IsCompleted") && !Reflect.Bool(demo, "_replaySeasonRun"); }, 90f, ok => finished = ok);
            Check(finished, "Next season through Season 24 finishes the match");
            Check(sawCue && sawHold, "the finale played its cues and held the winner announcement");
            Check(WinnerOf(demo) == "seat-0", "Wei wins the finale played by Next season");
            yield return Seconds(1f);
            Shot("s4_next_season_finale.png");

            // The finale a second time by seasons, no reset.
            Reflect.Call(demo, "ReplayPreviousSeason");
            yield return SeasonRun(demo, session, "Next season (Season 23, second time)", firstOfSeason24);
            Reflect.Call(demo, "ReplayPlaySeason");
            finished = false;
            yield return Until(() => Reflect.Bool(session, "IsCompleted") && !Reflect.Bool(demo, "_replaySeasonRun"), 90f, ok => finished = ok);
            Check(finished && WinnerOf(demo) == "seat-0", "the finale plays a second time through Next season with no reset");

            // Pause interrupts a season run and freezes it.
            Reflect.Call(demo, "ReplayPreviousSeason");
            Reflect.Call(demo, "ReplaySetSpeed", 1f);
            Reflect.Call(demo, "ReplayPlaySeason");
            Check(Reflect.Bool(demo, "_replaySeasonRun") && Reflect.Bool(session, "IsPlaying"), "Next season reads as playing");
            yield return Until(() => Animating(demo) || Reflect.Int(session, "CurrentRequestIndex") > firstOfSeason23 + 3, 30f, ok => { });
            Reflect.Call(demo, "ReplayPause");
            int frozenAt = Reflect.Int(session, "CurrentRequestIndex");
            float clock = Reflect.Get(demo, "_fxClock") is float c ? c : 0f;
            Check(!Reflect.Bool(demo, "_replaySeasonRun") && !Reflect.Bool(session, "IsPlaying"), "Pause interrupts the season run");
            yield return Seconds(2f);
            Check(Reflect.Int(session, "CurrentRequestIndex") == frozenAt, "no request is applied after Pause (stays at " + frozenAt + ")");
            float clockAfter = Reflect.Get(demo, "_fxClock") is float c2 ? c2 : 0f;
            Check(!Animating(demo) || Mathf.Approximately(clock, clockAfter), "Pause freezes the cue that was playing");
            Shot("s5_paused_mid_season.png");
            yield return SeasonRun(demo, session, "Next season resumes after Pause", firstOfSeason24);

            // Speed: the same remainder of Season 23 is faster at 4x.
            Reflect.Call(demo, "ReplayPreviousSeason");
            Reflect.Call(demo, "ReplaySetSpeed", 1f);
            double t1 = EditorApplication.timeSinceStartup;
            yield return SeasonRun(demo, session, "Next season at 1x", firstOfSeason24);
            double slow = EditorApplication.timeSinceStartup - t1;
            Reflect.Call(demo, "ReplayPreviousSeason");
            Reflect.Call(demo, "ReplaySetSpeed", 4f);
            double t4 = EditorApplication.timeSinceStartup;
            yield return SeasonRun(demo, session, "Next season at 4x", firstOfSeason24);
            double fast = EditorApplication.timeSinceStartup - t4;
            Note("Season 23 remainder: " + slow.ToString("F1") + " s at 1x, " + fast.ToString("F1") + " s at 4x");
            Check(fast < slow, "speed changes how fast a season run plays");
            Reflect.Call(demo, "ReplaySetSpeed", 1f);

            // A jump mid-cue clears everything in flight.
            Reflect.Call(demo, "JumpToReplayCue", cues[1]);
            Reflect.Call(demo, "ReplayPause");
            Reflect.Call(demo, "ReplayStepRequest");
            yield return Until(() => Animating(demo), 3f, ok => { });
            Check(Animating(demo), "a cue is running before Previous season");
            Reflect.Call(demo, "ReplayPreviousSeason");
            yield return null;
            yield return null;
            Check(!Animating(demo) && Held(demo) == 0 && Leftovers() == 0 && !Reflect.Bool(demo, "_fxHoldVictory"), "Previous season clears cues, held armies and ghosts mid-cue");

            // Reset and switching matches while a season run is going.
            Reflect.Call(demo, "ReplayPlaySeason");
            yield return Seconds(0.5f);
            Reflect.Call(demo, "ReplayReset");
            Check(!Reflect.Bool(demo, "_replaySeasonRun") && Reflect.Int(session, "CurrentRequestIndex") == 0, "Reset stops a season run and returns to step 0");
            Reflect.Call(demo, "ReplayPlaySeason");
            yield return Seconds(0.5f);
            Reflect.Call(demo, "SelectReplayRunFromUi", Pact);
            object pact = Reflect.Get(demo, "_replaySession");
            Check(!ReferenceEquals(pact, session) && !Reflect.Bool(demo, "_replaySeasonRun") && Reflect.Int(pact, "CurrentRequestIndex") == 0, "switching matches stops a season run and opens the new match at step 0");
            Reflect.Call(demo, "ReplayPlaySeason");
            bool paused = false;
            yield return Until(() => Reflect.Int(pact, "CurrentSeason") == 2 && !Reflect.Bool(demo, "_replaySeasonRun"), 60f, ok => paused = ok);
            Check(paused && !Reflect.Bool(pact, "IsPlaying"), "Next season on the other match pauses at the start of its Season 2");
            Reflect.Call(demo, "SelectReplayRunFromUi", Alliance);
            Check(Reflect.Int(Reflect.Get(demo, "_replaySession"), "CurrentRequestIndex") == 0, "switching back opens the Alliance match at step 0");
        }

        private static int FirstRequestOfSeason(ReplaySession session, int season)
        {
            for (int i = 0; i < session.Bundle.Requests.Count; i++) if (session.Bundle.Requests[i].Season == season) return i;
            return -1;
        }

        private static IEnumerator SeasonRun(KingdomDemo demo, object session, string label, int expectIndex)
        {
            int startSeason = Reflect.Int(session, "CurrentSeason");
            Reflect.Call(demo, "ReplayPlaySeason");
            int cueFrames = 0, frames = 0, maxJump = 0, last = Reflect.Int(session, "CurrentRequestIndex");
            bool done = false;
            yield return Until(() =>
            {
                frames++;
                if (Animating(demo)) cueFrames++;
                int now = Reflect.Int(session, "CurrentRequestIndex");
                maxJump = Mathf.Max(maxJump, now - last);
                last = now;
                return !Reflect.Bool(demo, "_replaySeasonRun");
            }, 120f, ok => done = ok);
            Check(done, label + ": the run ends");
            Check(Reflect.Int(session, "CurrentSeason") == startSeason + 1 && Reflect.Int(session, "CurrentRequestIndex") == expectIndex, label + ": stops at the start of Season " + (startSeason + 1) + " (request " + Reflect.Int(session, "CurrentRequestIndex") + ")");
            Check(!Reflect.Bool(session, "IsPlaying") && !Reflect.Bool(session, "IsCompleted"), label + ": paused, match not finished");
            Note(label + ": " + frames + " frames, cues drawn in " + cueFrames + " of them, up to " + maxJump + " requests applied in one frame");
            yield return null;
        }

        private static IEnumerator PlayFinaleBySteps(KingdomDemo demo, object session, string label, string shotPrefix)
        {
            Reflect.Call(demo, "ReplayPause");
            Reflect.Call(demo, "ReplayStepRequest");
            bool sawDefeat = false;
            int worstFrame = 0;
            float minMargin = float.MaxValue;
            bool shot = false;
            yield return Until(() =>
            {
                float margin = FramingMargin(demo);
                if (margin < minMargin) minMargin = margin;
                if (!shot && (Reflect.Get(demo, "_fxClock") is float clk) && clk > 1.3f) { Shot(shotPrefix + "_field_battle.png"); shot = true; }
                worstFrame++;
                sawDefeat |= Animating(demo);
                return !Animating(demo);
            }, 30f, ok => { });
            Check(sawDefeat, label + ": step 1 (#324) plays the field battle");
            Check(minMargin >= 0f, label + ": the army and Chengdu stay inside the visible map during the battle (tightest margin " + minMargin.ToString("F0") + " px)");
            yield return null;

            Reflect.Call(demo, "ReplayStepRequest");
            bool sawFall = false, colourFirst = false, bannerAfter = false;
            int colourFrame = -1, releaseFrame = -1, frame = 0;
            float marginCapture = float.MaxValue;
            bool shotFall = false, shotWinner = false, pendingHeadline = false, winnerWhileHeld = false, winnerAfter = false, captureCard = false;
            string finalHeadline = null;
            yield return Until(() =>
            {
                frame++;
                object evt = Reflect.Get(session, "LastAppliedFeedEvent");
                object card = evt == null ? null : Reflect.Call(evt, "CardResultForPerspective", Reflect.Get(demo, "_demoPerspectiveSeat"));
                bool isCapture = card != null && Reflect.Bool(card, "IsCapture");
                bool colourHeld = Reflect.Call(demo, "AnyCaptureColourHoldActive") is bool b && b;
                bool winnerBar = WinnerOf(demo) != null && !colourHeld;   // the panel's own condition for the winner bar
                if (isCapture)
                {
                    captureCard = true;
                    if (colourHeld) { pendingHeadline |= !string.IsNullOrEmpty((string)Reflect.Get(card, "CapturePendingHeadline")); winnerWhileHeld |= winnerBar; }
                    else { finalHeadline = (string)Reflect.Get(card, "Headline"); winnerAfter |= winnerBar; }
                    if (colourHeld && !shotFall) { Shot(shotPrefix + "_siege_in_progress.png"); shotFall = true; }
                    if (!colourHeld && winnerBar && !shotWinner && Reflect.Bool(demo, "_fxHoldVictory") == false) { Shot(shotPrefix + "_capture_headline_winner.png"); shotWinner = true; }
                }
                float margin = FramingMargin(demo);
                if (margin < marginCapture) marginCapture = margin;
                bool hold = Reflect.Bool(demo, "_fxHoldVictory");
                int held = Reflect.Get(demo, "_fxCityOwnerHold") is Dictionary<string, string> d ? d.Count : 0;
                sawFall |= Animating(demo);
                if (colourFrame < 0 && sawFall && held == 0) colourFrame = frame;
                if (releaseFrame < 0 && sawFall && !hold) releaseFrame = frame;
                return sawFall && !hold && !Animating(demo);
            }, 30f, ok => { });
            colourFirst = colourFrame > 0 && releaseFrame > 0 && colourFrame < releaseFrame;
            bannerAfter = releaseFrame > colourFrame;
            Check(sawFall, label + ": step 2 (#325) plays the capture");
            Check(colourFirst, label + ": the city changes colour before the winner announcement is released (frame " + colourFrame + " then " + releaseFrame + ")");
            Check(bannerAfter && WinnerOf(demo) == "seat-0", label + ": Wei is announced the winner after the capture");
            Check(captureCard && pendingHeadline, label + ": while the city is still the old colour the card says the siege is in progress");
            Check(!winnerWhileHeld, label + ": no winner bar is shown before the city changes colour");
            Check(winnerAfter && !string.IsNullOrEmpty(finalHeadline), label + ": once the city has changed colour the capture headline and the winner bar appear (\"" + finalHeadline + "\")");
            Check(marginCapture >= 0f, label + ": the army and Chengdu stay inside the visible map through the capture (tightest margin " + marginCapture.ToString("F0") + " px)");
            yield return Seconds(1f);
            Shot(shotPrefix + "_victory.png");
        }

        private static IEnumerator FrameCheck(KingdomDemo demo, string label, string shot, Action<float> margin)
        {
            float m = FramingMargin(demo);
            Check(m >= 0f, "Chengdu and the field army are in the map area left of the panel " + label + " (tightest margin " + m.ToString("F0") + " px)");
            Shot(shot);
            yield return Seconds(0.3f);
        }

        // ------------------------------------------------------------------ probes

        /// <summary>
        /// Smallest distance in pixels from Chengdu or the attacking army to the edge of the visible map area (left of the dock,
        /// between the top bar and the status strip). Negative means one of them is hidden behind the panel or off screen.
        /// </summary>
        private static float FramingMargin(KingdomDemo demo)
        {
            Camera cam = Camera.main;
            object engine = Reflect.Get(demo, "engine");
            if (cam == null || engine == null) return -9999f;
            var state = (GameState)Reflect.Get(engine, "State");
            CityState chengdu = state.Cities.Find(x => x.X == 20 && x.Z == 8);
            ArmyState attacker = state.FindArmy("army-seat-0-3");
            var hexes = new List<Vector3>();
            if (chengdu != null) hexes.Add(HexWorld(chengdu.X, chengdu.Z));
            if (attacker != null)
            {
                // The attacker is on its banner wherever the march has carried it.
                var objs = (Dictionary<string, GameObject>)Reflect.Get(demo, "armyObjs");
                if (objs.TryGetValue(attacker.Id, out GameObject go) && go != null && go.activeSelf) hexes.Add(go.transform.position);
                else hexes.Add(HexWorld(attacker.X, attacker.Z));
            }
            Rect dock = (Rect)typeof(KingdomDemo).GetMethod("ReplayPanelArea", BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, null);
            object viewport = typeof(KingdomDemo).GetField("uiViewport", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
            float scale = (float)viewport.GetType().GetField("Scale").GetValue(viewport);
            float top = 40f, bottomEdge = Screen.height / scale - 40f;
            float margin = float.MaxValue;
            foreach (Vector3 p in hexes)
            {
                Vector3 s = cam.WorldToScreenPoint(p);
                if (s.z <= 0f) return -9999f;
                float dx = s.x / scale, dy = (Screen.height - s.y) / scale;
                margin = Mathf.Min(margin, dx - 0f, dock.x - dx, dy - top, bottomEdge - dy);
            }
            return hexes.Count == 0 ? -9999f : margin * scale;
        }

        private static Vector3 HexWorld(int x, int z)
        {
            var node = TBTK.GridManager.GetNode(x, z);
            Vector3 p = node != null ? node.GetPos() : Vector3.zero;
            p.y = 0.5f;
            return p;
        }

        private static void CheckBoardMatchesEngine(KingdomDemo demo, string label)
        {
            var state = (GameState)Reflect.Get(Reflect.Get(demo, "engine"), "State");
            var objs = (Dictionary<string, GameObject>)Reflect.Get(demo, "armyObjs");
            int wrong = 0, shown = 0;
            foreach (ArmyState army in state.Armies)
            {
                if (!objs.TryGetValue(army.Id, out GameObject go) || go == null || !go.activeSelf) continue;
                shown++;
                Vector3 expect = HexWorld(army.X, army.Z);
                if (Vector2.Distance(new Vector2(go.transform.position.x, go.transform.position.z), new Vector2(expect.x, expect.z)) > 0.6f) wrong++;
            }
            foreach (var kv in objs)
                if (kv.Value != null && kv.Value.activeSelf && state.FindArmy(kv.Key) == null) wrong++;
            Check(wrong == 0, "the map matches the replay engine " + label + " (" + shown + " banners shown)");
        }

        private static string WinnerOf(KingdomDemo demo) => ((GameState)Reflect.Get(Reflect.Get(demo, "engine"), "State")).WinnerSeatId;
        private static bool Animating(KingdomDemo demo) => Reflect.Bool(demo, "ReplayEffectsAnimating");
        private static int Held(KingdomDemo demo) => Reflect.Get(demo, "_fxHeldArmies") is HashSet<string> h ? h.Count : -1;

        private static int Leftovers()
        {
            int n = 0;
            foreach (var t in UnityEngine.Object.FindObjectsByType<Transform>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (t.name.StartsWith("ReplayFxGhost_", StringComparison.Ordinal) || t.name == "ReplayFxLine") n++;
            return n;
        }

        /// <summary>Queues a PNG of the frame being rendered now; it is written at the end of that frame, so it shows what is on screen.</summary>
        private static void Shot(string name)
        {
            var grabber = UnityEngine.Object.FindAnyObjectByType<PlaybackShotGrabber>();
            if (grabber == null) grabber = new GameObject("PlaybackShotGrabber") { hideFlags = HideFlags.HideAndDontSave }.AddComponent<PlaybackShotGrabber>();
            grabber.Queue.Enqueue(Path.Combine(Dir, name).Replace((char)92, (char)47));
        }

        private static class Reflect
        {
            private const BindingFlags Any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

            public static object Get(object target, string name)
            {
                for (Type type = target.GetType(); type != null; type = type.BaseType)
                {
                    FieldInfo f = type.GetField(name, Any);
                    if (f != null) return f.GetValue(target);
                    PropertyInfo p = type.GetProperty(name, Any);
                    if (p != null && p.CanRead) return p.GetValue(target);
                }
                return null;
            }

            public static bool Bool(object target, string name) => Get(target, name) is bool b && b;
            public static int Int(object target, string name) => Get(target, name) is int i ? i : -1;

            public static void Set(object target, string name, object value)
            {
                FieldInfo f = target.GetType().GetField(name, Any);
                if (f == null) throw new InvalidOperationException("no field " + name);
                f.SetValue(target, value);
            }

            public static object Call(object target, string name, params object[] args)
            {
                foreach (MethodInfo m in target.GetType().GetMethods(Any))
                {
                    if (m.Name != name) continue;
                    ParameterInfo[] ps = m.GetParameters();
                    if (ps.Length < args.Length) continue;
                    var full = new object[ps.Length];
                    for (int i = 0; i < full.Length; i++) full[i] = i < args.Length ? args[i] : ps[i].DefaultValue;
                    return m.Invoke(target, full);
                }
                throw new InvalidOperationException("no method " + name);
            }
        }
    }

    public sealed class PlaybackShotGrabber : MonoBehaviour
    {
        public readonly Queue<string> Queue = new Queue<string>();

        private IEnumerator Start()
        {
            while (true)
            {
                yield return new WaitForEndOfFrame();
                while (Queue.Count > 0)
                {
                    Texture2D tex = ScreenCapture.CaptureScreenshotAsTexture();
                    File.WriteAllBytes(Queue.Dequeue(), tex.EncodeToPNG());
                    Destroy(tex);
                }
            }
        }
    }
}
