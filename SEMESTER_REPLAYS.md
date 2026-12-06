# Semester report replays

This branch contains the build and replay copies for the three case studies in the report. Replay works offline and needs no API key. To run new experiments with your own provider key or use fake spectator play, follow [Getting started](GETTING_STARTED.md).

1. From the repository root, run `powershell -File .\demo-replays\install.ps1` on Windows. Alternatively, copy the three sets of four recording files from `demo-replays/` into a `runs/` folder at the repository root. For named shortcuts, copy `demo-replays/presets.json` to `fyp_gaming/replay-presets.local.json` if you do not already have a local preset file.
2. In Unity **6000.6.2f1**, open the inner `fyp_gaming/` project and load `Assets/GameUI/Scenes/LuanShi_Demo.unity`. Select the scene object with the **Kingdom Demo** component. Enable **Replay Mode** and leave **Spectator Mode** off. Set **Replay Run Id** to one of the IDs below.
3. Press Play in the editor. Use the replay panel to play, pause, advance a request or reset. Use **Load run** to switch matches or paste another ID. Pick a faction’s view to inspect what that faction could see.

| Report case | Run ID | Where to look |
|---|---|---|
| Contested Wancheng (§5.1) | `run-20261130110359342-a61cc2b4` | Seasons 2–3: Wei occupies Wancheng, Shu takes it, and Wei’s counterassault fails. The match ends without a winner. |
| Pact and early victory (§5.2) | `run-20261130155425779-38a4f5e9` | Seasons 3–5: the pact is proposed and ratified, then Wei attacks Chengdu and wins. |
| Alliance and final plan (§5.3) | `run-20261130164803769-ddfb40e2` | Seasons 19, 21 and 23–24: alliance breach, retaking Wancheng, and the note followed by the two orders that win the match. |

The replay copies retain the recorded starting state, orders, observations, action results, model-written explanations and the note or inquiry excerpts used by the replay panel. The original full prompts, provider response bodies and provider request identifiers are left out of the copies. The two captures that end a match can trigger a final-position warning because this build compares the attacking army’s post-capture position with its earlier observation.

All three copies were compared with the original files using the replay loader and run to completion offline under Unity’s bundled command-line Mono runtime. The two victories matched all 61 and 325 observations respectively. Contested Wancheng matched 218 of 224, with the same six differences in the original and packaged run. All action outcomes matched in all three. A viewer that pauses on a hash difference may stop Contested Wancheng in season 16 on that runtime. The report’s seasons 2–3 sequence is earlier in the recording.
