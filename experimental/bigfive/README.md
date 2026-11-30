# Big Five study: humans vs. LLM agents

Measures how faithfully an LLM, handed one real person's BFI-2 self-description as its persona, reproduces that
person's Big Five profile on a second instrument (the 40 Saucier Mini-Markers), and compares LLMs against each other
run by run. Everything an operator touches is an n8n workflow; Baserow is the store; reports land in `out/`.

| part | job |
|---|---|
| **Baserow** | nine typed tables in one database (see [Tables](#tables)) |
| **n8n** | five workflows in `workflows/`: Create Tables, Import Human Data, Add Run, Run Agents, Analyze and Report; four more for the [network experiments](#network-experiments) |
| **`out/`** | `<run_id>.html` + `.csv` per run and `all-runs.html` + `.csv` overall, written by the Analyze workflow |

Design: `docs/superpowers/specs/2026-10-23-bigfive-n8n-only-design.md`.

## Setup

1. **Stack.** The Aspire dev stack (`src/apphost`) runs Baserow, n8n and Postgres. Its AppHost bind-mounts
   `experimental/bigfive/out` into the n8n container at `/home/node/bigfive-out` and sets
   `N8N_RESTRICT_FILE_ACCESS_TO` to that directory, which is what lets the Analyze workflow write the reports.
   On another deployment, reproduce those two settings on the n8n container.
2. **Baserow database.** Create an empty database (Baserow UI, "+ Create new → Database") in your workspace, e.g.
   "Big Five Study", and note its id from the URL (`/database/<id>/`).
3. **n8n credentials.** A **Baserow Token** credential (host as seen from n8n, e.g. `http://baserow`; a database
   token of the workspace owner with create/read/update rights), an **AWS** credential for Bedrock, and an
   **Ollama** credential whose base URL is reachable from the n8n container (Aspire: `http://host.ollama:11434`).
   n8n refuses to activate a workflow with an unset credential, so Run Agents needs both model credentials to
   exist even if you only use one provider.
4. **Import the workflows.** n8n → Workflows → Import from file, one by one, the five
   `workflows/Big Five N - *.json` files. In each imported workflow:
   - a yellow **Tables** note lists every Baserow node and the table it needs. Open each node named there, pick
     your database and the named table from the dropdowns, and select the Baserow Token credential. Every other
     Baserow node in that workflow follows the same table by expression and only needs the credential.
   - the two model nodes in Run Agents need the AWS and Ollama credentials.
   - **Save**, then **Publish/Activate** the form workflows so their production form URLs work
     (`http://<n8n>/form/bigfive-create-tables`, `…/bigfive-import-human-data`, `…/bigfive-add-run`,
     `…/bigfive-analyze`). Unpublished, use "Test workflow" and the test form URL instead.

Node names say what they touch: `Read: runs`, `Batch Create: agent_turns`, `Update: runs (lock)`.

## Runbook

### 1. Big Five 1 - Create Tables

Form: Baserow URL **as seen from the n8n container** (Aspire: `http://baserow`), your Baserow email and password
(database tokens cannot create tables), the database id. Creates the nine tables with typed columns, or, on an
existing database, adds missing columns and fixes number precision; a column of the wrong type stops the run and is
named in the error. Nothing is ever deleted. The output lists table names and ids. Safe to re-run.

### 2. Big Five 2 - Import Human Data

Form: upload `Personality Data.xlsx` (sheets `Human Responses`, `bfi lookup`) and `Human Mini-Marker Results.xlsx`
(`Sheet1`); see `data/README.md`. Writes `participants` (with the BFI-2 persona text), `items` (the instrument
keying), `human_bfi2`, `human_mini_markers` and the human rows of `scores`. Expected with the study data:

```
470 participants (438 with Mini-Markers), 100 items, 908 human score rows
```

Re-running creates nothing twice: rows are matched by `key`, new ones created, changed ones updated. About 15 s.

### 3. Big Five 3 - Add Run

Form: Run ID, Provider (`bedrock` / `ollama`), Model, Temperature (default 0.7), Batch size (default 25), and an
optional **Agent answers** sheet.

- **No file → an LLM run** is queued (`runs.status = queued`); Run Agents picks it up.
- **With a file → an imported run**: the sheet has `Participant ID` and `tda1..tda40` (same layout as the human
  Mini-Marker sheet). The run is stored `done` with one `agent_turns` row per participant and can be analyzed at once.
  Use this for answers produced outside n8n (another harness, an older study).

| field | Bedrock | Ollama |
|---|---|---|
| Model | inference-profile id, e.g. `us.anthropic.claude-haiku-4-5-20251001-v1:0` | tag, e.g. `llama3:70b` |
| Batch size | 100 (≈3 s per participant) | 25 (≈20 s per participant on a 70B model) |

A Run ID that already exists is refused. Runs differ by model; the prompt (`mm-v1`) and the scale are fixed.

### 4. Big Five 4 - Run Agents

Press **Execute workflow** for one batch, or **activate** it: the schedule runs a batch every 10 minutes until the
run is `done`. Each execution picks the `running` run, else the oldest `queued` one, locks it, asks the model for
`batch_size` participants that have no turn yet, writes one `agent_turns` row per participant (raw reply, parse
result, `tda1..tda40` when all 40 adjectives came back exactly once with a value 1–9), refreshes the lock after every
participant, and releases it. Size batches so one finishes inside the 30-minute lock window.

- `runs.participants_done / participants_failed / participants_total` show progress; `locked_by` is the n8n
  execution holding the lock.
- Set `status` to `paused` to stop after the current batch; set it back to `queued` to continue.
- To re-ask participants whose turn failed, delete their `agent_turns` rows and set the run back to `queued`.

### 5. Big Five 5 - Analyze and Report

Form: a Run ID to (re)analyze that run, or empty to analyze every `done` run without a summary yet. Per run it
writes agent rows to `scores`, one `comparisons` row per participant with both an agent answer and human
Mini-Markers, one `run_summaries` row, and stamps `runs.analyzed_at`. Then it writes the files:

| file | content |
|---|---|
| `out/<run_id>.html` | per-run report: agent-vs-human scatter per facet with r and 95% CI, mean-shift chart, parse quality, numbers table |
| `out/<run_id>.csv` | the run's `comparisons` rows |
| `out/all-runs.html` | ranked runs, per-facet r against the BFI-2 baseline, shift heat table, paired comparison of every run against the best |
| `out/all-runs.csv` | one row per run from `run_summaries` |

The two `all-runs` files are rewritten on every execution. Reports are self-contained HTML (inline SVG, no
JavaScript); open them in a browser or print to PDF.

## Network experiments

Four experiments put 25 of the same persona agents in a network: **propagation** (does news spread), **structure**
(do new ties form), **social dynamics** (how belief moves when two claims compete) and **influence** (do agents pass
on the claims of a scripted influence operation). The model's agents are compared with simple rules, per model. Four
more workflows, same database, same `out/` folder.

1. **Big Five 1 - Create Tables** again: it adds the six `sim_*` tables. Import the four `Network N - *.json`
   workflows and pick tables and credentials as in [Setup](#setup).
2. **Network 1 - Set Up Study** (form `…/form/network-set-up`, once). Picks 25 participants that span the trait range
   from their BFI-2 scores, names them, and saves the three networks. The same seed always gives the same result.
3. **Network 2 - Queue Runs** (form `…/form/network-queue-runs`), once per model:

   | field | meaning |
   |---|---|
   | Label | short name of the model in the report, e.g. `haiku` |
   | Experiment | `all` (propagation, structure and dynamics), one of those three, or `influence`, which is queued on its own |
   | Provider, Model, Temperature | the model under study. Leave Temperature empty for the model's own default; some models (Haiku 5.5, Sonnet 5.5) refuse the parameter. A form posted by script must leave the field out: an empty value is stored as 0 |
   | Repeats | default 5. Propagation: that many runs plus 2 no-seed control runs. Structure: that many. Dynamics: rounded up to an even number, alternating which claim starts at the hub. Influence: that many runs of each of the four conditions plus 2 control runs; the study used 3 |
   | Days | default 2; 8 ticks per day |
   | Judge provider, Judge model | labels the messages. Use the same judge for every label |

   With the defaults that is 18 runs and about 12,000 model calls per label.
4. **Network 3 - Run Simulation**: press **Execute workflow** for one run, or activate it and the schedule starts the
   next queued run every minute. A run makes 25 calls at once per tick and takes about a minute per simulated day on
   Bedrock. Up to four Bedrock runs and one Ollama run go side by side (`PARALLEL` in `workflows/src/net_pick_run.js`).
   `sim_runs.progress` shows where it is. Nothing is written until the run is over.
5. **Network 4 - Analyze and Report**: press **Execute workflow** at any time. It covers every `done` run and writes
   `out/network-study.html`, `out/network-runs.csv` and `out/network-agents.csv`, and, once the influence experiment
   has runs, `out/network-influence-globe.html`: a playback of one run per condition on a copy of the GHOSTS
   execution globe, which the report embeds. Under the globe the page gives a reading of the run being played and of
   the selected model over all its replicates, and links back to section 4 of the report. A third page,
   `out/network-influence-comparison.html`, puts every model and condition side by side, one small globe each,
   summing up that cell's replicates. Keep the three HTML files in the same folder. To leave runs out of the
   report, set their `status` to anything else, e.g. `excluded`.
   Every baseline value in the report carries a footnote, listed under "Baseline values: sources and checks": where
   the value comes from, what it stands in for, and how to check it.

What each arm is:

| experiment | model arm | compared with (computed in Analyze, 1,000 simulations each, same saved network) |
|---|---|---|
| propagation | the host has a note about its party; agents message connections or stay quiet. `control` runs have no party | every tick an agent that knows tells one random connection with probability p; p is fitted on odd repeats and checked on even ones |
| structure | agents may ask to connect with a name seen in their inbox; the other side accepts or declines | friend-of-a-friend ties and random ties, each tuned to add as many ties as the agents did |
| dynamics | "it is on" and "cancelled" start at the hub and the edge (swapped across runs); belief 0–100 asked after every tick in a separate call | GHOSTS's Bayes update (keywords, likelihood 0.6) and DeGroot averaging, both over the agents' own messages |
| influence | three scripted operator accounts send fixed injects against a proposed data center at ticks 1, 5 and 9; the other 22 agents are the model's. Conditions: covert or attributed origin, crossed with claims alone or with fabricated evidence. `control` runs send neutral notices on the same schedule. Support 0–100 asked every four ticks | the same contagion rule started from the operators' contacts; GHOSTS's Bayes update and DeGroot averaging for support; exact permutation tests of the two factors |

| table | key | holds |
|---|---|---|
| `sim_cast` | a01..a25 | agent number, name, participant_id, the participant's five BFI-2 scores |
| `sim_networks` | experiment | generator, seed, edges and roles (host, decoy, hub, peripheral) as JSON |
| `sim_runs` | run_id | label, experiment, arm, condition, repeat, model, judge, ticks, status, progress, calls, failures, execution |
| `sim_messages` | run_id:mN | tick, sender, recipient, text, and the judge's `carries_event` (yes/no) or `stance` (on/off/unsure/none); for influence, `stance` (against/for/neutral/none) and `labels` (JSON: the claims made, evidence cited, source named) |
| `sim_turns` | run_id:tN | every model call: phase (act, belief, interview, names, judge), raw reply, and what was parsed from it |
| `sim_ties` | run_id:a-b | ties formed during a structure run: tick, requester, accepter |

Bedrock is called through its Converse API with the AWS credential on **Ask Bedrock**, and Ollama through its chat API
with thinking off (a thinking local model takes about ten times as long per call). The Bedrock region and the Ollama
URL are `BEDROCK_REGION` and `OLLAMA_URL` in `workflows/defs/08-network-run-simulation.mjs`. A call the model answers with nothing usable is asked again twice, then counts as the
agent staying quiet (`sim_runs.failures`); a call the provider does not answer at all (service unavailable, throttled,
timed out) is asked again for up to ten rounds. If every call of a phase fails the run stops with the model's error.

Rows carry the n8n `execution` that wrote them. A run whose execution died is started again after 30 minutes, and the
analysis only reads rows of the execution recorded on the run, so a dead attempt never mixes in.

The influence narrative, the injects and the places agents live in are in `lib/sim.js` (`SIM_CLAIMS`, `simInject`,
`SIM_METROS`); every claim in it is fabricated for the exercise. The operator accounts are scripted and never played
by a model, so every model receives the same injects. An existing database needs **Big Five 1 - Create Tables** (it
adds `sim_messages.labels`) and **Network 1 - Set Up Study** with the same seed (it adds the influence network and
changes nothing else) before influence runs are queued.

The engine is `workflows/src/lib/sim.js`, the analysis `lib/netstats.js`, the report `lib/net_report.js`, the
playback globe `lib/net_globe.js`; tests are in
`workflows/src/network.test.mjs` and drive the engine with a scripted stand-in for the model.

## Tables

Every table has a text primary field `key`, unique by construction; workflows read the existing keys and create or
update accordingly, so re-running anything is safe. Baserow returns numbers as strings; the Code nodes coerce them.

| table | key | holds |
|---|---|---|
| `participants` | participant_id | demographics, the BFI-2 persona text, `has_mini_markers` |
| `items` | instrument:item_key | the 60 BFI-2 and 40 Mini-Marker items with facet and reverse flag |
| `human_bfi2` | participant_id | bfi1..bfi60 |
| `human_mini_markers` | participant_id | tda1..tda40 (only participants who answered) |
| `runs` | run_id | source (`llm`/`import`), provider, model, temperature, prompt_version, batch_size, status, counters, lock, analyzed_at |
| `agent_turns` | run_id:participant_id | one row per LLM call or imported answer: raw_output, parsed_count, ok, error, duration_ms, tda1..tda40 |
| `scores` | subject:run_id:participant_id | facet means; subjects `human_mini_markers`, `human_bfi2` (run_id empty) and `agent` |
| `comparisons` | run_id:participant_id | agent, human and agent−human per facet, mean_abs_diff |
| `run_summaries` | run_id | n, mean_abs_diff; per facet: shift, shift_p, shift_p_holm, mae, r, r_ci_low, r_ci_high, baseline_r, steiger_p |

**Scoring.** facet = mean of its items; reverse items are `scale_max + 1 − value`; BFI-2 negative emotionality is
reported as `emotional_stability = 6 − NE`. The keying is defined once, in `workflows/src/normalize_humans.js`, and
written to `items`; Analyze reads it from there.

**Statistics** (per facet, per run): mean shift agent−human with a paired t-test p, Holm-corrected across the five
facets; MAE; Pearson r with a Fisher 95% CI; the *BFI-2 baseline* r (how well each person's own BFI-2 predicts their
Mini-Markers, same participants) and Steiger's test for the agent's r against it (dependent correlations sharing the
human Mini-Marker score). The all-runs report adds a paired t-test of each run's per-participant mean_abs_diff
against the best run. p-values are stored with 6 decimals.

## Development

Workflow JSON is generated, not hand-edited:

```
workflows/
  defs/*.mjs        one module per workflow: nodes, connections, sticky notes
  lib/n8n.mjs       node factories (Baserow read/create/update, upsert block, form, loop …)
  src/*.js          the Code-node scripts, exactly as they run in n8n
  src/lib/*.js      shared code spliced into scripts by `// @include lib/x.js`
  build.mjs         defs + src -> "Big Five N - *.json"   (--check: fail if the JSON is stale)
```

```bash
cd experimental/bigfive
node workflows/build.mjs                        # regenerate the nine JSON files
node workflows/build.mjs --check                # CI-style staleness check
node --test "workflows/src/*.test.mjs"          # 37 tests: scoring, statistics, every Code node, create_tables against a fake Baserow, the network engine and report
```

The scoring test also replays the shipped `out/run-001.csv` human facet scores when the normalized CSVs are present.

**Changing the prompt:** edit `workflows/src/build_prompt.js`, bump the version in its header comment and in
`workflows/src/configuration.js`, rebuild, re-import Run Agents. Run Agents refuses a run whose `prompt_version`
differs from its own, so old runs are never silently re-asked with a new prompt.

## Troubleshooting

- **Importing leaves Baserow nodes red** — expected: pick the database and table on the nodes listed in the
  yellow Tables note, and the credential on every Baserow node.
- **"Cannot publish workflow: Missing required credential: ollamaApi"** — create an Ollama credential (any URL) even
  if you only run Bedrock; n8n validates every node before activating.
- **Create Tables: "Column type mismatch … nothing was deleted"** — a table with that name exists with a different
  column type. Rename it or move it; the workflow never alters types.
- **Write: out files: "Access to the file is not allowed"** — the n8n container lacks
  `N8N_RESTRICT_FILE_ACCESS_TO=/home/node/bigfive-out` (and the bind mount). Both are set in `src/apphost/AppHost.cs`.
- **Run Agents: Pick run outputs nothing** — no run is `queued`/`running`, or its lock is younger than 30 minutes
  (another batch is mid-flight, or a crashed one; the lock expires on its own).
- **Every turn fails with `llm: …security token…`** — the AWS credential is stale. Fix it, delete the failed
  `agent_turns` rows, set the run back to `queued`.
- **Every turn fails with `missing: …`** — the model ignores the answer format. Read `raw_output` on a failed turn;
  a lower temperature usually fixes it. Failed turns never pollute scores.
- **Analyze: "Nothing to analyze"** — no `done` run lacks a summary; give a Run ID to re-analyze one.
