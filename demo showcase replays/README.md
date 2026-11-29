# Demo showcase replays

Curated replay packages for presenting LuanShi and the LLM implementation.

Each run folder contains the four files the replay loader needs:

- `pilot-run-<run-id>-summary.json`
- `run-<run-id>.jsonl`
- `run-<run-id>-exchanges.ndjson`
- `run-<run-id>-bootstrap.json`

These files are intentionally outside the ignored `runs/` folders so the
showcase package can be committed and shared.

## How to load a replay

For a specific run, point the replay loader at that run's folder, for example:

```text
demo showcase replays/run-20261129142832588-a9d66abb
```

Either:

1. set `LUANSHI_RUNS_DIR` to that absolute folder, or
2. add that folder to `search_roots` in `fyp_gaming/replay-presets.local.json`, or
3. copy the four files into the ignored `runs/` folder for local playback.

Then enable **Replay Mode** in the Unity scene and enter the run ID:

```text
run-20261129142832588-a9d66abb
```

Do not save the Unity scene after changing the Inspector fields.

Recommended presentation order:

1. `run-20261129142832588-a9d66abb` — the main match.
2. `run-20261129165028372-cc747efd` — capture and combat highlight.
3. `run-20261129182024875-01b5b500` — garrison conversion and marching mixed armies.
4. Fake playground rehearsal screenshot — deliberation tools and private note.

---

## 1. Main match — `run-20261129142832588-a9d66abb`

**Folder:** `run-20261129142832588-a9d66abb/`

**Result:** 21/21 seasons completed, 212 requests, 209 accepted actions,
2 rejected, 2 invalid responses, **$0.44**, 2.19M input / 240k output tokens.
Recorded 2026-11-29 14:28–15:11 UTC with `qwen3.8-flash` via `opencode-go`.

**Why it is the main replay:** it is the longest complete run with the full
opt-in feature set enabled: deliberation, manual lookup, attack, research,
garrison conversion, action reference, unit types, diplomacy, personas,
visible march routes, and rich spatial context. It also uses the compact event
format, 12-event prompt window, 1,200-char memory budget and
reference-via-lookup pointer.

**What it shows**

- Economy: 44 `levy_tax`, 14 `lighten_labor`, 5 `reclaim`, 4 `relief`.
- Military: 49 `march`, 10 `train`, 8 `fortify`, 35 `recruit`,
  4 `attack_army`, 2 `attack_city`, 3 `convert_garrison`.
- Research: 17 purchases across all four lines
  (military 5, governance 5, espionage 4, agri 3).
- Diplomacy: 9 `propose_treaty`, 6 `respond_treaty`; truce, NAP and alliance
  all appear; 35 treaty ratifications in the observed events.
- Combat: 21 field-battle events and 10 siege-battle events.
- Espionage: 1 `scout` and 4 spy-exposure events.
- Personas: Wei `wei-mild` versus Shu `shu-aggressive`.
- Prompt-size work: compact event records, 12-event window, memory budget,
  reference-via-lookup.

**Good moments to point at**

- Seasons 2–6: research across all four lines.
- Seasons 5–11: treaty proposals, responses and ratifications.
- Seasons 6–10: field battles, relief and early garrison conversion.
- Season 12: scouting and espionage exposure.
- Seasons 17–21: renewed buildup, conversion and final marching.
- The two rejected actions and two invalid responses are useful evidence of
  fail-closed handling, not a clean sweep.

**Caveats**

- No `city_captured` event; the sieges do not end in a capture.
- The model never spends a request on an inquiry tool or the private note.
- It ends at the season cap, not in victory.

---

## 2. Capture and combat — `run-20261129165028372-cc747efd`

**Folder:** `run-20261129165028372-cc747efd/`

**Result:** 6/6 seasons completed, 61 requests, 53 accepted actions,
1 rejected action, 7 invalid responses, **$0.13**.
Recorded 2026-11-29 16:50 UTC with `compact-contact-v1`, rich spatial context,
standard balance profile.

**Why it is included:** it is the capture showcase.

**What it shows**

- **12 `city_captured` events**
- 88 field-battle events
- 11 siege-battle events
- 7 `attack_army` and 1 `attack_city` orders
- 12 `march` and 13 `recruit` orders
- Economy and morale actions still run alongside the fighting:
  `levy_tax`, `train`, `relief`, `fortify`, `reclaim`, `lighten_labor`.

**Good moments to point at**

- The first successful assault/siege.
- A city changing hands and the resulting ownership change.
- The field battles that precede the capture.
- The rejected order and invalid responses as evidence that illegal or
  malformed replies do not mutate state.

**Caveats**

- The run predates the parser fix for long `reason`/`summary` text; its
  7 invalid responses are mostly `string too long`. The accepted attacks,
  sieges and captures are still valid, but a clean rerun would present better.
- No final victory; it completes at the season cap.

---

## 3. Garrison conversion and marching mixed armies — `run-20261129182024875-01b5b500`

**Folder:** `run-20261129182024875-01b5b500/`

**Result:** 3/3 seasons completed, 30 requests, 30 accepted actions,
0 invalid responses, **$0.059**.
Recorded 2026-11-29 18:20 UTC with `unit-types-all-v1`, `easy-research`,
rich spatial context.

**Why it is included:** it shows the LLM creating field armies from garrisons
and then marching them.

**What it shows**

- 3 `convert_garrison` orders:
  - 500 archers converted from the archer-garrison city
  - 500 cavalry converted from the cavalry-garrison city
  - a second archer conversion (1,000 troops) in season 2
- New armies appear with `unit_type` **archer** and **cavalry**.
- 10 `march` orders move those armies across the map.
- 9 `recruit` and 7 `levy_tax` orders show the economy still running.
- Rich spatial context and visible march routes.

**Good moments to point at**

- Season 1: convert archer garrison, convert cavalry garrison, then march the
  new armies.
- Season 2: convert more archers and continue the march.
- Season 3: the armies are at different hexes, still marching.
- The observation after conversion lists the new army IDs and unit types.

**Caveats**

- It converts **archer and cavalry**, not siege. The third conversion is
  another archer conversion.
- It does not recruit siege units. For a full archer + cavalry + siege
  recruitment showcase, the optional companion
  `run-20261129180457641-4a38d75e` (not included in this folder) recruits all
  three types through the easy-research route.
- It completes at the season cap, not in victory.

---

## 4. Fake playground rehearsal screenshot

**Screenshot location:** `screenshots/fake-playground-rehearsal.png`
(rename the file if your screenshot uses `.jpg` or another extension).

**Command shown in the screenshot:**

```powershell
cd fyp_gaming
dotnet run --project Tests/Playground/Playground.csproj -c Release -- run --seasons 2
```

**Expected run ID:**

```text
fake-session-4242-two-faction-corridor-v1-2-execute-48f82889
```

**What the screenshot shows**

- `provider: fake (FAKE)` — no network and no model call.
- `requests: 12; inquiries: 4; actions accepted/rejected: 2/0`.
- `assertions: 10 passed, 0 failed`.
- Four inquiry tools:
  - `inquiry_result :: inspect_entity result 428 chars`
  - `inquiry_result :: recall_memory result 406 chars`
  - `inquiry_result :: manual_lookup result 3968 chars (truncated)`
  - `inquiry_result :: search_history result 869 chars`
- Two private notes saved:
  - Wei: 70 chars
  - Shu: 73 chars
- Next season, each seat reads back its own note:
  - `note_shown: FAKE playground: I will take the Crossroads at (3,0)...`
  - `note_shown: FAKE playground: I will bank gold and avoid the neutral city...`
- Two actions still execute after the inquiries:
  - `action_executed :: accepted by the engine`

**Suggested highlights on the screenshot**

1. Box `provider: fake (FAKE)` and the request/inquiry/action summary.
2. Box the four `inquiry_result ::` lines and label them “all four read-only
   tools”.
3. Box the two `note saved` lines.
4. Draw arrows from each `note saved` to its matching `note_shown` in the next
   season.
5. Box the two `action_executed` lines and label “the action still runs”.
6. Add a footer: **FAKE provider — deterministic plumbing evidence, not model
   strategy.**
7. Explain that the early `note_shown: (none)` lines are expected: a note is
   read on the seat's next turn, not the turn it is saved.

**What this evidence proves**

- The production runner offers all four read-only tools.
- The parser accepts each tool shape.
- The investigation service returns bounded results.
- Inquiries consume request slots but not command points or actions.
- The private note is stored per match and seat and injected into that seat's
  next prompt.
- The engine still receives and accepts the subsequent action.

**What it does not prove**

- It does not prove that a live model will choose the tools. It is scripted
  fake-provider evidence.
- It is not one of the four-file replay packages; it is a headless Playground
  trace/results run.

---

## Feature coverage

| Feature | Best replay |
| --- | --- |
| Economy, food, morale, levy/relief/reclaim | `a9d66abb` |
| Research, all four lines | `a9d66abb` |
| Diplomacy, truce/NAP/alliance, ratification | `a9d66abb` |
| Field battle | `a9d66abb`, `cc747efd` |
| Siege / assault | `cc747efd`, `a9d66abb` |
| City capture | `cc747efd` |
| Garrison conversion | `01b5b500` |
| Marching mixed army types | `01b5b500` |
| Personas | `a9d66abb` |
| Fog, rich spatial context, visible routes | `a9d66abb`, `01b5b500`, `cc747efd` |
| Long-run stability and prompt-size controls | `a9d66abb` |
| Deliberation tools and private note | Fake playground screenshot |

## Known coverage notes

- No included live replay uses the four inquiry tools or the private note.
  The fake rehearsal is the guaranteed evidence for that path.
- `01b5b500` converts archer and cavalry, not siege.
- `cc747efd` predates the parser fix and has 7 invalid responses; the
  captures and battles are still valid.
- No included replay ends in victory; all complete at the season cap.
- The full archer + cavalry + siege recruitment showcase is
  `run-20261129180457641-4a38d75e` (5/6 seasons, paused) and is not included
  in this folder.

## Development milestones represented

- 2026-11-21 — first completed live 6-season run
  (`run-20261121152037743-88385c7d`).
- 2026-11-23 — first 12-season attempt, attack and research in the loop
  (`run-20261123095058098-f53422e9`).
- 2026-11-26 — 9/9 completed with garrison conversion and diplomacy
  (`run-20261126155748705-0e26438c`).
- 2026-11-29 — 21/21 completed with the full feature set
  (`run-20261129142832588-a9d66abb`).
- 2026-11-29 — 6/6 capture/combat run with 12 city captures
  (`run-20261129165028372-cc747efd`).
- 2026-11-29 — 3/3 conversion-and-march run
  (`run-20261129182024875-01b5b500`).
- 2026-11-30 — fake deliberation rehearsal verified; parser fix for long
  explanations and prompt-size controls are in the current build.

## Privacy note

The `-exchanges.ndjson` files contain full prompts and the provider's raw
responses, which may include private reasoning text. This folder is
deliberately not gitignored, per the showcase request. Review the contents
before publishing the repository or sharing the package publicly; share the
replay files only with the intended audience.
