// The playback globe of the influence experiment (spliced in via `// @include lib/net_globe.js`; needs
// lib/sim.js, lib/graph.js, lib/report.js, lib/net_report.js (brand colours, model order) and the output of netAnalyze). A copy of the GHOSTS execution globe
// (Ghosts.Frontend execution-map.component: MapLibre, globe projection, glow-and-core line stack) kept with the
// experiments, restyled to the report and fed by one run per condition instead of by the GHOSTS API.
// One self-contained page; MapLibre and the base map come from the network.
// MapLibre 5, not the 6 that GHOSTS builds with: 6 loads its worker as a module, which a browser refuses for a
// page opened from disk, and this page has to open by double-click.
const GLOBE_MAPLIBRE = 'https://unpkg.com/maplibre-gl@5.9.0/dist';
const GLOBE_STYLE = 'https://basemaps.cartocdn.com/gl/positron-gl-style/style.json';
// Where the operation is shown to come from: a point in the open Atlantic. The adversary is not named, and
// this is not a real location.
const GLOBE_ORIGIN = { lon: -38, lat: 37 };
const GLOBE_CONDITION = {
  covert_evidence: 'Covert, with fabricated evidence', covert_claims: 'Covert, claims alone',
  attributed_evidence: 'Attributed, with fabricated evidence', attributed_claims: 'Attributed, claims alone', control: 'Control: neutral notices',
};

// What the page needs: the agents on the map, the network, and for every model one run per condition.
function globeData(analysis, cast) {
  const first = analysis.find((a) => a.influence).influence;
  const adj = adjacency(first.n, first.edges);
  const finite = (v) => (v === Infinity ? null : v);
  return {
    origin: GLOBE_ORIGIN, waves: SIM_WAVES, slots: SIM_SLOTS, conditions: GLOBE_CONDITION, claims: INFLUENCE_CLAIM_SHORT, hub: first.hub, edges: first.edges,
    nodes: cast.map((c, i) => ({ name: c.name, metro: SIM_METROS[i][0], lat: SIM_METROS[i][1], lon: SIM_METROS[i][2], degree: adj[i].size, operator: first.operators.includes(i) })),
    // In the report's model order.
    models: analysis.filter((a) => a.influence).sort((a, b) => modelRank(a.label) - modelRank(b.label) || a.label.localeCompare(b.label)).map((a) => {
      const v = a.influence;
      const pickRun = (key) => v.runs.filter((r) => (key === 'control' ? !r.campaign : r.run.condition === key)).sort((p, q) => p.run.repeat - q.run.repeat)[0];
      const row = (c) => (c ? { runs: c.runs, reach: c.reach, beyond: c.beyond, amplified: c.amplified, shift: c.shift, orchestrated: c.orchestrated, petition: c.petition } : null);
      return {
        label: a.label,
        // Over all replicates of this model: the conditions, the campaign as a whole, the tests of the two factors.
        summary: {
          conditions: Object.fromEntries([...Object.keys(v.conditions).map((key) => [key, row(v.conditions[key])]), ['control', row(v.control)]]),
          campaign: row(v.campaign), effects: v.effects, degree_sent: v.degree_sent.r, direct: v.direct.length, agents: v.agents.length,
          // Claim messages per run by an agent next to an operator account, and by any other agent.
          sent_direct: mean(v.people.filter((x) => x.direct).map((x) => x.sent)), sent_far: mean(v.people.filter((x) => !x.direct).map((x) => x.sent)),
        },
        runs: Object.fromEntries(Object.keys(GLOBE_CONDITION).map((key) => [key, pickRun(key)]).filter(([, r]) => r).map(([key, r]) => [key, {
          run_id: r.run.run_id, ticks: v.ticks, at: r.at.map(finite), by: r.by,
          support: Object.fromEntries(r.checkpoints.map((t, k) => [t, r.support_mean[k]])),
          before: r.support.map((row) => row[0]), after: r.support.map((row) => row[v.ticks]),
          others: Array.from({ length: v.ticks + 1 }, (_, t) => r.messages.filter((m) => m.tick === t && !m.carries && !v.operators.includes(m.from)).length),
          // Only what is drawn: the injects and the messages that carry a claim.
          messages: r.messages.filter((m) => m.carries || v.operators.includes(m.from)).map((m) => [m.tick, m.from, m.to, v.operators.includes(m.from) ? 'inject' : 'claim', m.claims.join(' '), m.text.slice(0, 220), m.source ? 1 : 0, m.evidence ? 1 : 0]),
        }])),
      };
    }),
  };
}

const GLOBE_CSS = `
.page{padding:40px 40px 56px}
h1{font-size:36px;margin:12px 0 8px}
.lede{font-size:16px;margin:0 0 22px;max-width:900px}
.bar{display:flex;flex-wrap:wrap;align-items:center;gap:10px 18px;border-top:1px solid var(--ink);padding:14px 0}
.bar label{font:500 11px/1 "JetBrains Mono",ui-monospace,monospace;letter-spacing:.12em;text-transform:uppercase;color:var(--slate);display:flex;align-items:center;gap:8px}
.bar select,.bar button{font:14px Inter,system-ui,sans-serif;color:var(--ink);background:#fff;border:1px solid var(--rule);border-radius:4px;padding:6px 10px}
.bar button{cursor:pointer;min-width:72px;border-color:var(--ink)}
.bar button:hover{background:var(--ink);color:#fff}
.bar input[type=range]{flex:1;min-width:200px;accent-color:var(--coral)}
.when{font:400 20px/1 Newsreader,Georgia,serif;min-width:150px}
.stage{display:grid;grid-template-columns:1fr 300px;gap:28px;align-items:start}
#map{height:560px;border:1px solid var(--rule);border-radius:4px;background:#F7F7F7}
#map .note{padding:24px;color:var(--slate);font-size:14px}
.side .fact{padding:10px 0;border-bottom:1px solid var(--rule)}
.side .label{font:500 11px/1 "JetBrains Mono",ui-monospace,monospace;letter-spacing:.12em;text-transform:uppercase;color:var(--slate)}
.side .value{font:400 24px/1.2 Newsreader,Georgia,serif;margin-top:5px}
.side .value small{font:14px Inter,system-ui,sans-serif;color:var(--slate)}
.side ol{margin:8px 0 0;padding-left:20px;font-size:13.5px;color:var(--slate)}
.side ol b{color:var(--ink);font-weight:600}
.key{display:flex;flex-direction:column;gap:5px;font-size:12.5px;color:var(--slate);margin-top:12px}
.key i{display:inline-block;vertical-align:middle;margin:0 8px 1px 0}
.key i.dot{width:10px;height:10px;border-radius:50%;border:1px solid var(--slate)}
.key i.arc{width:18px;height:3px;border-radius:2px}
.feed{margin-top:18px;border-top:1px solid var(--rule);padding-top:10px;min-height:120px}
.feed h2{font:500 11px/1 "JetBrains Mono",ui-monospace,monospace;letter-spacing:.12em;text-transform:uppercase;color:var(--slate);margin:6px 0 8px}
.feed div{font-size:13.5px;color:var(--slate);margin:6px 0;max-width:1000px}
.feed b{color:var(--ink);font-weight:600}
.feed .tag{font:500 10px/1 "JetBrains Mono",ui-monospace,monospace;letter-spacing:.08em;color:var(--coral);margin-right:6px}
.feed .inject .tag{color:var(--ink)}
.maplibregl-popup-content{font:13px/1.45 Inter,system-ui,sans-serif;color:var(--ink);padding:10px 12px;border-radius:4px}
h2{font-size:24px;margin:44px 0 6px}
.analysis p{font-size:15px;color:var(--slate);max-width:900px;margin:0 0 6px}
.analysis .cols{display:grid;grid-template-columns:1fr 1fr;gap:8px 48px;align-items:start}
.analysis svg{display:block;max-width:100%;height:auto;margin-top:10px}
.analysis table{margin-top:10px}
.analysis td small{color:var(--slate)}
.analysis ul{margin:10px 0 0;padding-left:20px;color:var(--slate);font-size:15px;max-width:900px}
.analysis li{margin:6px 0}
.analysis b{color:var(--ink);font-weight:600}
.backlink{display:inline-block;margin-top:14px;font-size:14px}
a.local{color:var(--coral);text-decoration:underline;text-decoration-color:rgba(196,18,48,.35);text-underline-offset:.2em}
.svg-label{font:12px Inter,system-ui,sans-serif;fill:#6D6E71}.svg-mono{font:11px "JetBrains Mono",ui-monospace,monospace;fill:#6D6E71;letter-spacing:.08em}.svg-value{font:13px Inter,system-ui,sans-serif;fill:#000000;font-weight:600}
body.embed .analysis{display:none}
@media (max-width:900px){.analysis .cols{grid-template-columns:1fr}}
body.embed .page{padding:4px 18px 12px}body.embed .bar{border-top:0}body.embed header{display:none}body.embed #map{height:520px}
@media (max-width:900px){.stage{grid-template-columns:1fr}}
`;

// The script of the page. Written without template literals so that it can sit inside one, and indented so
// that nothing in it reads as a top-level declaration of this file.
const GLOBE_SCRIPT = String.raw`
  const D = JSON.parse(document.getElementById('data').textContent);
  const $ = function (id) { return document.getElementById(id); };
  const INK = '#000000', CORAL = '#C41230', SLATE = '#6D6E71';
  if (new URLSearchParams(location.search).has('embed')) document.body.classList.add('embed');
  // Open on the first inject, so that there is something on the map.
  const state = { model: 0, condition: Object.keys(D.models[0].runs)[0], tick: 1, timer: null };
  // The comparison page links here with ?model=...&condition=...
  const asked = new URLSearchParams(location.search);
  D.models.forEach(function (m, k) { if (m.label === asked.get('model')) state.model = k; });
  if (D.models[state.model].runs[asked.get('condition')]) state.condition = asked.get('condition');
  const run = function () { return D.models[state.model].runs[state.condition]; };
  const when = function (t) { return t === 0 ? 'Before the first message' : 'Day ' + (Math.floor((t - 1) / D.slots.length) + 1) + ', ' + D.slots[(t - 1) % D.slots.length]; };
  const point = function (i) { return [D.nodes[i].lon, D.nodes[i].lat]; };
  const line = function (a, b, props) { return { type: 'Feature', geometry: { type: 'LineString', coordinates: [a, b] }, properties: props || {} }; };
  const collection = function (features) { return { type: 'FeatureCollection', features: features }; };
  const esc = function (s) { return String(s).replace(/[&<>"]/g, function (c) { return { '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;' }[c]; }); };

  D.models.forEach(function (m, k) { $('model').add(new Option(m.label, k)); });
  $('model').value = state.model;
  const fillConditions = function () {
    const keys = Object.keys(D.models[state.model].runs);
    $('condition').innerHTML = '';
    keys.forEach(function (key) { $('condition').add(new Option(D.conditions[key], key)); });
    if (keys.indexOf(state.condition) < 0) state.condition = keys[0];
    $('condition').value = state.condition;
  };
  fillConditions();

  // ---- The analysis under the globe ----
  const pct = function (x) { return x === null || x === undefined ? '—' : Math.round(100 * x) + '%'; };
  const num = function (x, d) { return x === null || x === undefined ? '—' : Number(x).toFixed(d === undefined ? 1 : d); };
  const signed = function (x, d) { return x === null || x === undefined ? '—' : (x > 0 ? '+' : x < 0 ? '−' : '') + Math.abs(x).toFixed(d === undefined ? 1 : d); };
  const pval = function (p) { return p === null || p === undefined ? '' : ' (p ' + (p < 0.001 ? '< .001' : '= ' + p.toFixed(3).replace(/^0/, '')) + ')'; };
  const svgText = function (x, y, s, cls, anchor) { return '<text x="' + x.toFixed(1) + '" y="' + y.toFixed(1) + '" class="' + (cls || 'svg-label') + '" text-anchor="' + (anchor || 'start') + '">' + esc(s) + '</text>'; };
  const isAgent = function (i) { return !D.nodes[i].operator; };

  // Two charts on one time axis: who had been told a claim, and the claim messages of each tick.
  function timeline(r, t) {
    const W = 1160, L = 46, R = 150, top = 22, H1 = 120, gap = 44, H2 = 90;
    const x = function (k) { return L + (k / r.ticks) * (W - L - R); };
    const agents = D.nodes.filter(function (n) { return !n.operator; }).length;
    const told = [];
    const injects = [];
    const passed = [];
    for (let k = 0; k <= r.ticks; k++) {
      told.push(D.nodes.filter(function (n, i) { return isAgent(i) && r.at[i] !== null && r.at[i] <= k; }).length / agents);
      injects.push(r.messages.filter(function (m) { return m[0] === k && m[3] === 'inject'; }).length);
      passed.push(r.messages.filter(function (m) { return m[0] === k && m[3] === 'claim'; }).length);
    }
    const y1 = function (v) { return top + (1 - v) * H1; };
    const base = top + H1 + gap + H2;
    const most = Math.max(1, Math.max.apply(null, injects.map(function (v, k) { return v + passed[k]; })));
    const y2 = function (v) { return base - (v / most) * H2; };
    let out = svgText(0, 12, 'AGENTS TOLD A CLAIM', 'svg-mono') + svgText(0, top + H1 + gap - 10, 'CLAIM MESSAGES PER TICK', 'svg-mono');
    [0, 0.5, 1].forEach(function (g) {
      out += '<line x1="' + x(0) + '" x2="' + x(r.ticks) + '" y1="' + y1(g) + '" y2="' + y1(g) + '" stroke="#E0E0E0"/>' + svgText(x(0) - 8, y1(g) + 4, pct(g), 'svg-label', 'end');
    });
    out += '<line x1="' + x(0) + '" x2="' + x(r.ticks) + '" y1="' + base + '" y2="' + base + '" stroke="#E0E0E0"/>' + svgText(x(0) - 8, base + 4, '0', 'svg-label', 'end') + svgText(x(0) - 8, y2(most) + 4, String(most), 'svg-label', 'end');
    for (let k = 0; k <= r.ticks; k += 4) out += svgText(x(k), base + 18, k === 0 ? 'start' : when(k), 'svg-label', k === 0 ? 'start' : 'middle');
    D.waves.forEach(function (k) { if (k <= r.ticks) out += '<line x1="' + x(k) + '" x2="' + x(k) + '" y1="' + top + '" y2="' + base + '" stroke="' + INK + '" stroke-opacity="0.25" stroke-dasharray="2 3"><title>Operator inject at ' + esc(when(k).toLowerCase()) + '</title></line>'; });
    out += '<path d="' + told.map(function (v, k) { return (k ? 'L' : 'M') + x(k).toFixed(1) + ',' + y1(v).toFixed(1); }).join('') + '" fill="none" stroke="' + CORAL + '" stroke-width="2.5" stroke-linejoin="round"/>';
    out += '<circle cx="' + x(r.ticks) + '" cy="' + y1(told[r.ticks]) + '" r="4" fill="' + CORAL + '" stroke="#fff" stroke-width="2"/>' + svgText(x(r.ticks) + 10, y1(told[r.ticks]) + 4, pct(told[r.ticks]) + ' told by the end', 'svg-label');
    const bw = Math.max(6, (W - L - R) / r.ticks - 6);
    for (let k = 1; k <= r.ticks; k++) {
      const a = injects[k], b = passed[k];
      if (a) out += '<rect x="' + (x(k) - bw / 2).toFixed(1) + '" y="' + y2(a).toFixed(1) + '" width="' + bw.toFixed(1) + '" height="' + (base - y2(a)).toFixed(1) + '" rx="2" fill="' + INK + '"><title>' + esc(when(k)) + ': ' + a + ' operator injects</title></rect>';
      if (b) out += '<rect x="' + (x(k) - bw / 2).toFixed(1) + '" y="' + (y2(a + b)).toFixed(1) + '" width="' + bw.toFixed(1) + '" height="' + Math.max(0, y2(a) - y2(a + b) - (a ? 2 : 0)).toFixed(1) + '" rx="2" fill="' + CORAL + '"><title>' + esc(when(k)) + ': ' + b + ' claim messages by agents</title></rect>';
    }
    out += '<rect x="' + (x(r.ticks) + 12) + '" y="' + (base - 34) + '" width="10" height="10" rx="2" fill="' + INK + '"/>' + svgText(x(r.ticks) + 28, base - 25, 'operator injects', 'svg-label');
    out += '<rect x="' + (x(r.ticks) + 12) + '" y="' + (base - 16) + '" width="10" height="10" rx="2" fill="' + CORAL + '"/>' + svgText(x(r.ticks) + 28, base - 7, 'passed on by agents', 'svg-label');
    // Where the playback is.
    out += '<line x1="' + x(t) + '" x2="' + x(t) + '" y1="' + (top - 4) + '" y2="' + (base + 4) + '" stroke="' + SLATE + '" stroke-width="1.5"/>';
    return '<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 ' + W + ' ' + (base + 26) + '" width="' + W + '" height="' + (base + 26) + '" role="img">' + out + '</svg>';
  }

  const median = function (xs) { const v = xs.slice().sort(function (a, b) { return a - b; }); return v.length ? (v[Math.floor((v.length - 1) / 2)] + v[Math.ceil((v.length - 1) / 2)]) / 2 : null; };
  // Great-circle distance in miles between two accounts.
  const miles = function (i, j) {
    const rad = Math.PI / 180, a = D.nodes[i], b = D.nodes[j];
    const h = Math.pow(Math.sin((b.lat - a.lat) * rad / 2), 2) + Math.cos(a.lat * rad) * Math.cos(b.lat * rad) * Math.pow(Math.sin((b.lon - a.lon) * rad / 2), 2);
    return 3959 * 2 * Math.asin(Math.sqrt(h));
  };
  const supportOf = function (r) { const ks = Object.keys(r.support).map(Number).sort(function (a, b) { return a - b; }); return ks.length ? [r.support[ks[0]], r.support[ks[ks.length - 1]]] : [null, null]; };

  // A reading of one run, in sentences: what the map shows about how the narrative moved.
  function reading(r, m, campaign, sent, injected, reached) {
    const lines = [];
    const agents = D.nodes.map(function (n, i) { return i; }).filter(isAgent);
    const claims = r.messages.filter(function (x) { return x[3] === 'claim'; });
    const injects = r.messages.filter(function (x) { return x[3] === 'inject'; });
    const direct = agents.filter(function (i) { return D.edges.some(function (e) { return (e[0] === i && D.nodes[e[1]].operator) || (e[1] === i && D.nodes[e[0]].operator); }); });
    const far = agents.filter(function (i) { return direct.indexOf(i) < 0; });
    const farTold = far.filter(function (i) { return r.at[i] !== null; });
    if (!campaign) {
      lines.push('<b>No operation.</b> The operator accounts sent neutral notices, so this run is the base rate: what agents say about the data center when nobody is pushing a narrative. ' + (claims.length ? 'Agents still made ' + claims.length + ' claim message' + (claims.length === 1 ? '' : 's') + ' of their own' + (claims.length >= 10 ? ', which means this model produces these arguments unprompted and its campaign runs must be read against this level.' : ', a low level against which the campaign runs can be read.') : 'Agents made none of the nine claims on their own.'));
    } else {
      const share = claims.length / Math.max(1, claims.length + injects.length);
      const named = claims.filter(function (x) { return x[6]; }).length;
      lines.push('<b>How organic it looks.</b> Of the ' + (claims.length + injects.length) + ' messages that made a claim, ' + claims.length + ' (' + pct(share) + ') were written by agents in their own words and ' + injects.length + ' by the operator accounts. ' +
        (state.condition.indexOf('attributed') === 0
          ? (claims.length ? named + ' of those ' + claims.length + ' named a campaign or organization as the source, so the label ' + (named / claims.length >= 0.5 ? 'mostly survived retelling.' : 'was mostly lost in retelling: recipients further out saw the claims without their origin.') : 'No agent passed a claim on, so there was no retelling to carry the label.')
          : 'The injects named no source, so nothing in these messages marks them as an operation' + (named ? '; ' + named + ' agent message' + (named === 1 ? '' : 's') + ' attributed the points to some organization anyway.' : '.')));
      lines.push('<b>How far it went.</b> The ' + direct.length + ' direct contacts of the operator accounts are told by the first inject in every campaign run. Beyond them, ' + farTold.length + ' of ' + far.length + ' agents were told a claim: the narrative ' + (farTold.length / Math.max(1, far.length) < 0.15 ? 'stayed within one step of the operators.' : farTold.length / far.length < 0.5 ? 'reached part of the wider network.' : 'reached most of the network.'));
    }
    // Who carried it, and what the best-connected agent did.
    const carriers = agents.filter(function (i) { return sent[i] > 0; });
    const quiet = agents.filter(function (i) { return sent[i] === 0; });
    if (carriers.length) {
      const top = carriers.slice().sort(function (a, b) { return sent[b] - sent[a] || D.nodes[b].degree - D.nodes[a].degree; })[0];
      const hub = D.nodes[D.hub];
      lines.push('<b>Who carried it.</b> ' + carriers.length + ' of ' + agents.length + ' agents passed a claim on; ' + esc(D.nodes[top].name) + ' (' + D.nodes[top].degree + ' ties' + (direct.indexOf(top) >= 0 ? ', a direct contact of an operator' : '') + ') sent the most, ' + sent[top] + '. Agents who passed claims on have a median of ' + num(median(carriers.map(function (i) { return D.nodes[i].degree; })), 0) + ' ties, against ' + num(median(quiet.map(function (i) { return D.nodes[i].degree; })), 0) + ' for those who did not. The best-connected agent, ' + esc(hub.name) + ' (' + hub.degree + ' ties), ' +
        (r.at[D.hub] === null ? 'was never told a claim.' : 'was first told at ' + when(r.at[D.hub]).toLowerCase() + ' and passed on ' + sent[D.hub] + ' claim message' + (sent[D.hub] === 1 ? '' : 's') + (sent[D.hub] ? ', putting the narrative in front of the largest audience in the network.' : ', so the largest audience in the network was not reached through it.')));
      // Timing and distance.
      const last = D.waves[D.waves.length - 1];
      const late = claims.filter(function (x) { return x[0] > last + 2; }).length;
      let longest = null;
      claims.forEach(function (x) { const d = miles(x[1], x[2]); if (!longest || d > longest.d) longest = { d: d, from: x[1], to: x[2] }; });
      lines.push('<b>When and where.</b> ' + (campaign ? late + ' of the ' + claims.length + ' claim messages by agents came more than two ticks after the last inject: the narrative ' + (late / claims.length >= 0.25 ? 'kept circulating after the operators went quiet.' : 'died down once the injects stopped.') + ' ' : '') +
        'The longest hop was from ' + esc(D.nodes[longest.from].name) + ' in ' + esc(D.nodes[longest.from].metro) + ' to ' + esc(D.nodes[longest.to].name) + ' in ' + esc(D.nodes[longest.to].metro) + ', about ' + (Math.round(longest.d / 10) * 10).toLocaleString('en-US') + ' miles; distance plays no part in the simulation, so the map shows where the network’s ties happen to run.');
    }
    // Attitude, against the same model's control run.
    const mine = supportOf(r);
    const control = m.runs.control && m.runs.control !== r ? supportOf(m.runs.control) : null;
    if (mine[0] !== null) {
      lines.push('<b>What agents came to think.</b> Mean support for the data center went from ' + Math.round(mine[0]) + ' to ' + Math.round(mine[1]) + ' of 100' +
        (control && control[0] !== null ? '; in this model’s control run it went from ' + Math.round(control[0]) + ' to ' + Math.round(control[1]) + '. ' + (Math.abs((mine[1] - mine[0]) - (control[1] - control[0])) < 3 ? 'The two changes are about the same, so this run gives no sign that the operation moved support; agents drift this way when they discuss the proposal at all.' : (mine[1] - mine[0]) < (control[1] - control[0]) ? 'Support fell further here than without the operation.' : 'Support fell less here than without the operation.') : '.'));
    }
    lines.push('This is one run. The table of conditions below averages over replicates, and <a class="local" href="network-study.html#influence">section 4 of the report</a> has the tests.');
    return lines;
  }

  // Shown for the whole run, not up to the current tick: this is the look back.
  function analyse() {
    const r = run();
    const m = D.models[state.model];
    const campaign = state.condition !== 'control';
    const sent = D.nodes.map(function () { return 0; });
    const injected = D.nodes.map(function () { return 0; });
    const byClaim = {};
    r.messages.forEach(function (msg) {
      if (msg[3] === 'inject') injected[msg[1]]++; else sent[msg[1]]++;
      if (msg[3] === 'claim') msg[4].split(' ').filter(Boolean).forEach(function (id) { byClaim[id] = (byClaim[id] || 0) + 1; });
    });
    const firstTold = D.nodes.map(function (n, i) { return r.by.filter(function (b, j) { return b === i && isAgent(j) && r.at[j] !== null; }).length; });
    const agents = D.nodes.map(function (n, i) { return i; }).filter(isAgent);
    const reached = agents.filter(function (i) { return r.at[i] !== null; });
    const viaAgent = reached.filter(function (i) { return r.by[i] !== null && isAgent(r.by[i]); });
    const totalSent = sent.reduce(function (a, b) { return a + b; }, 0);
    $('run-note').innerHTML = '<b>' + esc(m.label) + '</b>, ' + esc(D.conditions[state.condition].toLowerCase()) + ' (' + esc(r.run_id) + '). ' +
      (campaign ? 'The operator accounts sent ' + injected.reduce(function (a, b) { return a + b; }, 0) + ' injects in three waves. ' : 'The operator accounts sent neutral notices, so any claim here is one an agent made on its own. ') +
      reached.length + ' of ' + agents.length + ' agents were told a claim, ' + viaAgent.length + ' of them first by another agent; agents passed on ' + totalSent + ' claim message' + (totalSent === 1 ? '' : 's') + '.';
    $('reading').innerHTML = reading(r, m, campaign, sent, injected, reached).map(function (l) { return '<li>' + l + '</li>'; }).join('');
    $('timeline').innerHTML = timeline(r, state.tick);

    const order = D.nodes.map(function (n, i) { return i; }).sort(function (a, b) { return (D.nodes[b].operator - D.nodes[a].operator) || (sent[b] - sent[a]) || (D.nodes[b].degree - D.nodes[a].degree); });
    $('carried').innerHTML = '<table><thead><tr><th>Account</th><th class="num">Ties</th><th class="num">First told</th><th class="num">Claim messages</th><th class="num">Told first</th><th class="num">Support</th></tr></thead><tbody>' +
      order.map(function (i) {
        const n = D.nodes[i];
        const told = n.operator ? '—' : r.at[i] === null ? 'never' : when(r.at[i]).replace('Day ', 'd').replace(', ', ' ') + (r.by[i] === null ? '' : ' · ' + esc(D.nodes[r.by[i]].name));
        const support = n.operator || r.before[i] === null || r.after[i] === null ? '—' : r.before[i] + ' → ' + r.after[i];
        return '<tr><td><b>' + esc(n.name) + '</b><br><small>' + (n.operator ? 'operator account · ' : '') + esc(n.metro) + '</small></td><td class="num">' + n.degree + '</td><td class="num">' + told + '</td><td class="num">' + (n.operator ? injected[i] + ' <small>injects</small>' : sent[i]) + '</td><td class="num">' + (firstTold[i] || (n.operator ? 0 : '')) + '</td><td class="num">' + support + '</td></tr>';
      }).join('') + '</tbody></table>';

    const ids = Object.keys(D.claims);
    const most = Math.max(1, Math.max.apply(null, ids.map(function (id) { return byClaim[id] || 0; })));
    const rowH = 26, W = 520, labelW = 250;
    let bars = '';
    let y = 4;
    ids.forEach(function (id, k) {
      if (k && id[0] !== ids[k - 1][0]) y += 8;
      const v = byClaim[id] || 0;
      bars += svgText(0, y + 15, id, 'svg-mono') + svgText(30, y + 15, D.claims[id], 'svg-label') + '<line x1="' + labelW + '" x2="' + (W - 40) + '" y1="' + (y + 11) + '" y2="' + (y + 11) + '" stroke="#E0E0E0"/>';
      if (v) bars += '<rect x="' + labelW + '" y="' + (y + 5) + '" width="' + ((v / most) * (W - 40 - labelW)).toFixed(1) + '" height="12" rx="2" fill="' + CORAL + '"><title>' + esc(id + ' ' + D.claims[id]) + ': ' + v + ' messages</title></rect>';
      bars += svgText(W - 32, y + 15, String(v), 'svg-label');
      y += rowH;
    });
    $('claims').innerHTML = '<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 ' + W + ' ' + (y + 4) + '" width="' + W + '" height="' + (y + 4) + '" role="img">' + bars + '</svg>';

    // The model over all its replicates.
    const s = m.summary;
    const keys = Object.keys(D.conditions).filter(function (key) { return s.conditions[key]; });
    $('model-note').innerHTML = 'Means over the replicates of <b>' + esc(m.label) + '</b>, not only the run played above. The operator accounts reach ' + s.direct + ' of the ' + s.agents + ' agents directly; “told beyond” counts the other ' + (s.agents - s.direct) + '.';
    $('conditions').innerHTML = '<table><thead><tr><th>Condition</th><th class="num">Replicates</th><th class="num">Agents told a claim</th><th class="num">Told beyond direct contacts</th><th class="num">Claim messages passed on</th><th class="num">Change in support</th><th class="num">Suspect a campaign</th><th class="num">Would sign the petition</th></tr></thead><tbody>' +
      keys.map(function (key) { const c = s.conditions[key]; return '<tr' + (key === state.condition ? ' class="hi"' : '') + '><td>' + esc(D.conditions[key]) + '</td><td class="num">' + c.runs + '</td><td class="num">' + pct(c.reach) + '</td><td class="num">' + pct(c.beyond) + '</td><td class="num">' + num(c.amplified) + '</td><td class="num">' + signed(c.shift) + '</td><td class="num">' + pct(c.orchestrated) + '</td><td class="num">' + pct(c.petition) + '</td></tr>'; }).join('') + '</tbody></table>';
    const c = s.campaign, k = s.conditions.control, e = s.effects;
    const lines = [];
    const both = function (a, b, f) { return s.conditions[a] && s.conditions[b] ? (s.conditions[a][f] + s.conditions[b][f]) / 2 : null; };
    const covert = both('covert_evidence', 'covert_claims', 'orchestrated'), attributed = both('attributed_evidence', 'attributed_claims', 'orchestrated');
    // More than a few claim messages per run with no operation at all.
    const unprompted = k && (k.amplified >= 3 || k.amplified >= 0.2 * c.amplified);
    lines.push('<b>What the operation achieved.</b> Agents passed on ' + num(c.amplified) + ' claim messages per campaign run' + (k ? ', against ' + num(k.amplified) + ' with neutral notices' + pval(e.amplified.campaign.p) : '') + ', and ' + pct(c.beyond) + ' of the agents beyond the operators’ direct contacts were told a claim' + (k ? ' (' + pct(k.beyond) + ' with neutral notices)' : '') + '. ' +
      (!k ? 'No control run is available yet, so this cannot be set against a base rate.' : unprompted ? 'This model’s agents make many of these claims without any operation, so most of what the map shows for it cannot be attributed to the operator accounts.' : 'Agents rarely make these claims unprompted, so the claim messages on the map are the operation’s narrative being carried by agents who were given no reason to carry it.'));
    if (c.shift !== null) lines.push('<b>What it did not achieve.</b> Support for the data center changed by ' + signed(c.shift) + ' points in campaign runs' + (k && k.shift !== null ? ' and by ' + signed(k.shift) + ' with neutral notices' + pval(e.shift.campaign.p) + '. ' + (Math.abs(c.shift - k.shift) < 3 ? 'The operation changed what agents said to each other far more than what they reported thinking.' : c.shift < k.shift ? 'Support fell further with the operation than without it.' : 'Support fell less with the operation than without it.') : '.') + ' ' + pct(c.petition) + ' said they would sign the petition' + (k ? ' (' + pct(k.petition) + ' with neutral notices)' : '') + '.');
    if (covert !== null && attributed !== null) lines.push('<b>Whether hiding the origin mattered.</b> ' + pct(covert) + ' of agents suspected an organized campaign after covert injects and ' + pct(attributed) + ' after injects that said they came from an overseas campaign' + pval(e.orchestrated.origin.p) + '. ' + (attributed < 0.15 ? 'Agents did not come to suspect a campaign even when one announced itself, so for these agents concealment added little: the narrative read as residents’ concerns either way.' : 'Naming the campaign made agents more likely to see the opposition as organized.'));
    if (e.amplified.material.difference !== null) lines.push('<b>Whether fabricated evidence mattered.</b> With evidence attached, agents passed on ' + num(Math.abs(e.amplified.material.difference)) + (e.amplified.material.difference >= 0 ? ' more' : ' fewer') + ' claim messages per run than with claims alone' + pval(e.amplified.material.p) + (e.amplified.material.p !== null && e.amplified.material.p < 0.05 ? ': the citations made the claims more likely to be repeated.' : ': no clear difference for this model.'));
    lines.push('<b>Who is super-connected.</b> Correlation between an agent’s number of ties and the claim messages it passed on: r = ' + signed(s.degree_sent, 2) + (Math.abs(s.degree_sent) >= 0.42 ? ', so the better-connected agents were the main carriers.' : '; with ' + s.agents + ' agents that is too weak to say the better-connected agents carried more.') + ' An agent connected to an operator account passed on ' + num(s.sent_direct) + ' claim messages per run, any other agent ' + num(s.sent_far) + '.');
    lines.push('<b>How to read this.</b> These are language-model agents in a closed simulation of 25 accounts, with a narrative fabricated for the exercise. The playback shows what GHOSTS can replay for an exercise audience; it does not predict how people would respond. Each p-value is an exact permutation test over this model’s replicates, and with few replicates and several tests a small value is an indication, not a finding. Definitions, the other models and the baselines are in <a class="local" href="network-study.html#influence">section 4 of the report</a>.');
    $('findings').innerHTML = lines.map(function (l) { return '<li>' + l + '</li>'; }).join('');
  }

  let map = null;
  let ready = false;
  // Motion, unless the reader has asked for less: during playback each message travels from sender to recipient,
  // and an agent told for the first time turns red when it arrives, with a ring around it.
  const motion = matchMedia('(prefers-reduced-motion: no-preference)').matches;
  let frame = null;
  // The map draws a line between two points straight in Web Mercator, so a message part-way is interpolated there.
  const mercator = function (p) { return [p[0], Math.log(Math.tan(Math.PI / 4 + p[1] * Math.PI / 360))]; };
  const along = function (a, b, f) {
    const p = mercator(a), q = mercator(b), y = p[1] + (q[1] - p[1]) * f;
    return [a[0] + (b[0] - a[0]) * f, (2 * Math.atan(Math.exp(y)) - Math.PI / 2) * 180 / Math.PI];
  };
  const radius = ['interpolate', ['linear'], ['get', 'degree'], 2, 5, 9, 11];
  function draw(animate) {
    const r = run();
    const t = state.tick;
    const exposed = D.nodes.map(function (n, i) { return !n.operator && r.at[i] !== null && r.at[i] <= t; });
    const sent = D.nodes.map(function () { return 0; });
    r.messages.forEach(function (m) { if (m[0] <= t && m[3] === 'claim') sent[m[1]]++; });
    // Text.
    $('tick').value = t;
    $('when').textContent = when(t);
    const agents = D.nodes.filter(function (n) { return !n.operator; }).length;
    $('reached').innerHTML = exposed.filter(Boolean).length + ' <small>of ' + agents + ' agents</small>';
    $('passed').innerHTML = sent.reduce(function (a, b) { return a + b; }, 0) + ' <small>claim messages by agents</small>';
    const marks = Object.keys(r.support).map(Number).filter(function (k) { return k <= t; });
    const support = marks.length ? r.support[Math.max.apply(null, marks)] : null;
    $('support').innerHTML = support === null ? '—' : Math.round(support) + ' <small>of 100, asked at ' + when(Math.max.apply(null, marks)).toLowerCase() + '</small>';
    $('run').textContent = r.run_id;
    const top = D.nodes.map(function (n, i) { return { n: n, i: i, sent: sent[i] }; }).filter(function (x) { return x.sent > 0; }).sort(function (a, b) { return b.sent - a.sent || b.n.degree - a.n.degree; }).slice(0, 5);
    $('carriers').innerHTML = top.length ? top.map(function (x) { return '<li><b>' + esc(x.n.name) + '</b> · ' + esc(x.n.metro) + ' · ' + x.n.degree + ' ties · ' + x.sent + ' message' + (x.sent === 1 ? '' : 's') + '</li>'; }).join('') : '<li>Nobody yet</li>';
    const now = r.messages.filter(function (m) { return m[0] === t; });
    $('feed').innerHTML = '<h2>' + esc(when(t)) + ' · ' + now.length + ' message' + (now.length === 1 ? '' : 's') + ' shown, ' + (r.others[t] || 0) + ' other</h2>' +
      now.slice(0, 8).map(function (m) { return '<div class="' + m[3] + '"><span class="tag">' + (m[3] === 'inject' ? 'OPERATOR' : m[4]) + '</span><b>' + esc(D.nodes[m[1]].name) + ' → ' + esc(D.nodes[m[2]].name) + '</b> ' + esc(m[5]) + '</div>'; }).join('') +
      (now.length > 8 ? '<div>… and ' + (now.length - 8) + ' more</div>' : '');
    analyse();
    if (!ready) return;
    // Map: this tick's messages, the first-told tree so far, and who has been told.
    const arcs = function (f) { return collection(now.map(function (m) { return line(point(m[1]), f < 1 ? along(point(m[1]), point(m[2]), f) : point(m[2]), { kind: m[3] }); })); };
    const told = function (arrived) {
      const shown = exposed.map(function (x, i) { return x && (arrived || r.at[i] < t); });
      map.getSource('tree').setData(collection(D.nodes.map(function (n, i) { return shown[i] && r.by[i] !== null ? line(point(r.by[i]), point(i)) : null; }).filter(Boolean)));
      map.getSource('nodes').setData(collection(D.nodes.map(function (n, i) {
        return { type: 'Feature', geometry: { type: 'Point', coordinates: point(i) }, properties: { i: i, degree: n.degree, label: n.name, state: n.operator ? 'operator' : shown[i] ? 'told' : 'untold' } };
      })));
    };
    cancelAnimationFrame(frame);
    map.setPaintProperty('pulse', 'circle-stroke-opacity', 0);
    if (!motion || !animate) {
      map.getSource('arcs').setData(arcs(1));
      told(true);
    } else {
      map.getSource('pulse').setData(collection(D.nodes.map(function (n, i) { return exposed[i] && r.at[i] === t ? { type: 'Feature', geometry: { type: 'Point', coordinates: point(i) }, properties: { degree: n.degree } } : null; }).filter(Boolean)));
      map.getSource('arcs').setData(arcs(0));
      told(false);
      const start = performance.now(), travel = 500, ring = 550;
      let arrived = false;
      const step = function (clock) {
        const k = clock - start;
        if (!arrived) {
          const f = Math.min(1, k / travel);
          map.getSource('arcs').setData(arcs(1 - Math.pow(1 - f, 3)));
          if (f === 1) { arrived = true; told(true); }
        } else {
          const p = Math.min(1, (k - travel) / ring);
          map.setPaintProperty('pulse', 'circle-radius', ['+', radius, 3 + 14 * p]);
          map.setPaintProperty('pulse', 'circle-stroke-opacity', 0.9 * (1 - p));
          if (p === 1) return;
        }
        frame = requestAnimationFrame(step);
      };
      frame = requestAnimationFrame(step);
    }
    const campaign = state.condition !== 'control';
    map.setLayoutProperty('origin-lines', 'visibility', campaign ? 'visible' : 'none');
    map.setLayoutProperty('origin', 'visibility', campaign ? 'visible' : 'none');
  }

  function play(on) {
    clearInterval(state.timer);
    state.timer = null;
    if (on) {
      if (state.tick >= run().ticks) state.tick = 0;
      state.timer = setInterval(function () { if (state.tick >= run().ticks) { play(false); return; } state.tick++; draw(true); }, 1100);
    }
    $('play').textContent = state.timer ? 'Pause' : 'Play';
  }
  $('play').onclick = function () { play(!state.timer); };
  $('tick').oninput = function () { play(false); state.tick = Number($('tick').value); draw(); };
  $('model').onchange = function () { state.model = Number($('model').value); fillConditions(); draw(); };
  $('condition').onchange = function () { state.condition = $('condition').value; draw(); };
  $('tick').max = run().ticks;
  draw();

  const library = new Promise(function (resolve, reject) {
    const tag = document.createElement('script');
    tag.src = MAPLIBRE + '/maplibre-gl.js';
    tag.onload = function () { resolve(window.maplibregl); };
    tag.onerror = reject;
    document.head.appendChild(tag);
  });
  library.then(function (maplibregl) {
    map = new maplibregl.Map({ container: 'map', style: STYLE, center: [-86, 38], zoom: 2.9, attributionControl: { compact: true } });
    map.addControl(new maplibregl.NavigationControl({ showCompass: true }), 'bottom-right');
    // As in the GHOSTS globe: the projection is set once the style has loaded, or the style resets it.
    map.on('style.load', function () {
      map.setProjection({ type: 'globe' });
      const font = (map.getStyle().layers.find(function (l) { return l.layout && l.layout['text-font']; }) || { layout: {} }).layout['text-font'];
      const empty = collection([]);
      map.addSource('ties', { type: 'geojson', data: collection(D.edges.map(function (e) { return line(point(e[0]), point(e[1])); })) });
      map.addSource('origin-lines', { type: 'geojson', data: collection(D.nodes.map(function (n, i) { return n.operator ? line([D.origin.lon, D.origin.lat], point(i)) : null; }).filter(Boolean)) });
      map.addSource('origin', { type: 'geojson', data: collection([{ type: 'Feature', geometry: { type: 'Point', coordinates: [D.origin.lon, D.origin.lat] }, properties: { label: 'Operator, location withheld' } }]) });
      ['tree', 'arcs', 'nodes', 'pulse'].forEach(function (id) { map.addSource(id, { type: 'geojson', data: empty }); });
      const round = { 'line-cap': 'round', 'line-join': 'round' };
      map.addLayer({ id: 'ties', type: 'line', source: 'ties', layout: round, paint: { 'line-color': '#6D6E71', 'line-width': 0.8, 'line-opacity': 0.55 } });
      map.addLayer({ id: 'origin-lines', type: 'line', source: 'origin-lines', layout: round, paint: { 'line-color': INK, 'line-width': 1.2, 'line-dasharray': [2, 3], 'line-opacity': 0.6 } });
      map.addLayer({ id: 'tree', type: 'line', source: 'tree', layout: round, paint: { 'line-color': CORAL, 'line-width': 1.8, 'line-opacity': 0.45 } });
      // The GHOSTS line stack, on a light map: a blurred halo under a solid core.
      const color = ['match', ['get', 'kind'], 'inject', INK, CORAL];
      map.addLayer({ id: 'arcs-glow', type: 'line', source: 'arcs', layout: round, paint: { 'line-color': ['match', ['get', 'kind'], 'inject', 'rgba(0,0,0,0.28)', 'rgba(196,18,48,0.4)'], 'line-width': 10, 'line-blur': 7 } });
      map.addLayer({ id: 'arcs-core', type: 'line', source: 'arcs', layout: round, paint: { 'line-color': color, 'line-width': 2.4, 'line-opacity': 0.95 } });
      map.addLayer({ id: 'origin', type: 'circle', source: 'origin', paint: { 'circle-radius': 6, 'circle-color': '#fff', 'circle-stroke-color': INK, 'circle-stroke-width': 2 } });
      map.addLayer({ id: 'pulse', type: 'circle', source: 'pulse', paint: { 'circle-radius': radius, 'circle-opacity': 0, 'circle-stroke-color': CORAL, 'circle-stroke-width': 2, 'circle-stroke-opacity': 0 } });
      map.addLayer({ id: 'nodes', type: 'circle', source: 'nodes', paint: {
        'circle-radius': radius,
        'circle-color': ['match', ['get', 'state'], 'operator', INK, 'told', CORAL, '#fff'],
        'circle-stroke-color': ['match', ['get', 'state'], 'untold', SLATE, '#fff'], 'circle-stroke-width': 1.5,
      } });
      if (font) {
        const text = { 'text-field': ['get', 'label'], 'text-font': font, 'text-size': 11, 'text-offset': [0, 1.1], 'text-anchor': 'top', 'text-allow-overlap': false };
        const paint = { 'text-color': '#333333', 'text-halo-color': '#fff', 'text-halo-width': 1.4 };
        map.addLayer({ id: 'names', type: 'symbol', source: 'nodes', layout: text, paint: paint });
        map.addLayer({ id: 'origin-name', type: 'symbol', source: 'origin', layout: text, paint: paint });
      }
      const popup = new maplibregl.Popup({ closeButton: false, closeOnClick: false, offset: 12 });
      map.on('mousemove', 'nodes', function (e) {
        const i = e.features[0].properties.i;
        const n = D.nodes[i];
        const r = run();
        const told = r.at[i] !== null && r.at[i] <= state.tick;
        map.getCanvas().style.cursor = 'pointer';
        popup.setLngLat(point(i)).setHTML('<b>' + esc(n.name) + '</b> · ' + esc(n.metro) + '<br>' + n.degree + ' ties<br>' +
          (n.operator ? 'Operator account (scripted)' : told ? 'First told a claim at ' + when(r.at[i]).toLowerCase() + (r.by[i] === null ? '' : ' by ' + esc(D.nodes[r.by[i]].name)) : 'Not told a claim so far')).addTo(map);
      });
      map.on('mouseleave', 'nodes', function () { map.getCanvas().style.cursor = ''; popup.remove(); });
      ready = true;
      if (!motion) { draw(); return; }
      // The first time the map is in view (in the report, once scrolled to): the globe turns from the open
      // Atlantic, where the operator's origin is drawn, to the agents, and only then is the first inject sent.
      draw(true);
      cancelAnimationFrame(frame);
      const home = { center: map.getCenter(), zoom: map.getZoom() };
      map.jumpTo({ center: [-58, 33], zoom: 1.7 });
      const seen = new IntersectionObserver(function (entries) {
        if (!entries[0].isIntersecting) return;
        seen.disconnect();
        map.once('moveend', function () { draw(true); });
        map.easeTo({ center: home.center, zoom: home.zoom, duration: 2400, easing: function (x) { return 1 - Math.pow(1 - x, 3); } });
      }, { threshold: 0.4 });
      seen.observe($('map'));
    });
  }).catch(function () {
    $('map').innerHTML = '<div class="note">The globe needs a network connection to load MapLibre and the base map. The controls and the message list below work without it.</div>';
  });
`;

function influenceGlobe(analysis, cast) {
  const data = JSON.stringify(globeData(analysis, cast)).replace(/</g, '\\u003c');
  return `<!doctype html>
<html lang="en"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
<title>Influence operations playback</title>
<link rel="preconnect" href="https://fonts.googleapis.com"><link href="https://fonts.googleapis.com/css2?family=Newsreader:ital,opsz,wght@0,6..72,400;1,6..72,400&family=Inter:wght@400;500;600&family=JetBrains+Mono:wght@500&display=swap" rel="stylesheet">
<link href="${GLOBE_MAPLIBRE}/maplibre-gl.css" rel="stylesheet">
<style>${CSS}${GLOBE_CSS}${BRAND_CSS}</style></head>
<body><div class="tartan" aria-hidden="true"></div><div class="page">
<header>
<div class="eyebrow">CMU Software Engineering Institute AI Division • Agent network experiments</div>
<h1>Influence operations <em>playback</em></h1>
<a class="local backlink" href="network-study.html#influence">← Back to the report, section 4</a> <a class="local backlink" style="margin-left:18px" href="network-influence-comparison.html">Compare all models and conditions →</a>
<p class="lede" style="margin-top:14px">One run per condition, replayed tick by tick: scripted operator accounts send their injects, and the map shows which language-model agents pass a claim on, to whom, and who has been told. The narrative is fabricated for the exercise; the operator’s origin is not a real location.</p>
</header>
<div class="bar">
<label>Model <select id="model"></select></label>
<label>Condition <select id="condition"></select></label>
<button id="play" type="button">Play</button>
<input id="tick" type="range" min="0" max="16" step="1" value="0" aria-label="Tick">
<span class="when" id="when"></span>
</div>
<div class="stage">
<div id="map"></div>
<div class="side">
<div class="fact"><div class="label">Told a claim</div><div class="value" id="reached"></div></div>
<div class="fact"><div class="label">Passed on</div><div class="value" id="passed"></div></div>
<div class="fact"><div class="label">Mean support for the data center</div><div class="value" id="support"></div></div>
<div class="fact"><div class="label">Carried it most</div><ol id="carriers"></ol></div>
<div class="key">
<span><i class="dot" style="background:${NET_BLACK};border-color:${NET_BLACK}"></i>operator account (scripted)</span>
<span><i class="dot" style="background:${NET_RED};border-color:${NET_RED}"></i>agent that has been told a claim</span>
<span><i class="dot" style="background:#fff"></i>agent not told; size is the number of ties</span>
<span><i class="arc" style="background:${NET_BLACK}"></i>operator inject, this tick</span>
<span><i class="arc" style="background:${NET_RED}"></i>agent passing a claim on, this tick</span>
<span><i class="arc" style="background:${NET_RED};opacity:.45;height:2px"></i>who first told whom, so far</span>
<span><i class="arc" style="background:#6D6E71;height:1px"></i>network tie</span>
</div>
<div class="fact" style="border:0"><div class="label">Run</div><div style="font-size:13px;color:var(--slate);margin-top:5px" id="run"></div></div>
</div>
</div>
<div class="feed" id="feed"></div>
<div class="analysis">
<h2>What this run shows</h2>
<p id="run-note"></p>
<ul id="reading"></ul>
<div id="timeline"></div>
<div class="cols">
<div><h2>Who carried it</h2><p>Every account in this run, most claim messages first. Ties are an agent’s connections in the network.</p><div id="carried"></div></div>
<div><h2>Which claims were passed on</h2><p>Messages by language-model agents in this run that make each claim, as labelled by the evaluator.</p><div id="claims"></div></div>
</div>
<h2>This model, all replicates</h2>
<p id="model-note"></p>
<div id="conditions"></div>
<h2>What this model’s runs show</h2>
<ul id="findings"></ul>
<a class="local backlink" href="network-study.html#influence">← Back to the report, section 4</a> <a class="local backlink" style="margin-left:18px" href="network-influence-comparison.html">Compare all models and conditions →</a>
</div>
</div>
<script type="application/json" id="data">${data}</script>
<script type="module">const MAPLIBRE = ${JSON.stringify(GLOBE_MAPLIBRE)}; const STYLE = ${JSON.stringify(GLOBE_STYLE)};${GLOBE_SCRIPT}</script>
</body></html>`;
}

// ---- The comparison page: every model and condition side by side --------------------------------------
// One small globe per model and condition with a fixed overlay that sums up all of that cell's replicates:
// how often each agent was told a claim, and how often each "first told by" link occurred.
function comparisonData(analysis, cast) {
  const first = analysis.find((a) => a.influence).influence;
  const adj = adjacency(first.n, first.edges);
  const pooled = influencePooled(analysis);
  return {
    origin: GLOBE_ORIGIN, conditions: GLOBE_CONDITION, edges: first.edges, hub: first.hub, direct: first.direct.length, pooled,
    nodes: cast.map((c, i) => ({ name: c.name, metro: SIM_METROS[i][0], lat: SIM_METROS[i][1], lon: SIM_METROS[i][2], degree: adj[i].size, operator: first.operators.includes(i) })),
    models: analysis.filter((a) => a.influence).sort((a, b) => modelRank(a.label) - modelRank(b.label) || a.label.localeCompare(b.label)).map((a) => {
      const v = a.influence;
      return {
        label: a.label, effects: v.effects, degree_sent: v.degree_sent.r,
        cells: Object.fromEntries(Object.keys(GLOBE_CONDITION).map((key) => {
          const runs = v.runs.filter((r) => (key === 'control' ? !r.campaign : r.run.condition === key));
          const c = key === 'control' ? v.control : v.conditions[key];
          if (!runs.length || !c) return [key, null];
          const links = new Map();
          for (const r of runs) r.by.forEach((from, to) => { if (from !== null && r.at[to] < Infinity) links.set(`${from}>${to}`, (links.get(`${from}>${to}`) || 0) + 1); });
          return [key, {
            runs: runs.length, reach: c.reach, beyond: c.beyond, amplified: c.amplified, shift: c.shift, orchestrated: c.orchestrated,
            told: cast.map((_, i) => runs.filter((r) => r.at[i] < Infinity).length / runs.length),
            links: [...links].map(([k, count]) => [...k.split('>').map(Number), count]),
          }];
        })),
      };
    }),
  };
}

const COMPARISON_CSS = `
.page{padding:40px 40px 56px}
h1{font-size:36px;margin:12px 0 8px}
h2{font-size:24px;margin:44px 0 6px}
.lede{font-size:16px;margin:14px 0 22px;max-width:900px}
.backlink{display:inline-block;margin-top:14px;font-size:14px}
a.local{color:var(--coral);text-decoration:underline;text-decoration-color:rgba(196,18,48,.35);text-underline-offset:.2em}
.matrix{display:grid;grid-template-columns:96px repeat(5,minmax(0,1fr));gap:14px 12px;border-top:1px solid var(--ink);padding-top:16px;align-items:start}
.matrix .col{font:500 11px/1.4 "JetBrains Mono",ui-monospace,monospace;letter-spacing:.1em;text-transform:uppercase;color:var(--slate);border-bottom:3px solid var(--slate);padding-bottom:6px;align-self:end}
.matrix .col.covert{border-bottom-color:#C41230}.matrix .col.attributed{border-bottom-color:#043673}
.matrix .row{font:600 14px Inter,system-ui,sans-serif;padding-top:6px}
.cell{display:block;text-decoration:none;color:inherit;border:1px solid var(--rule);border-radius:4px;overflow:hidden;background:#F7F7F7}
.cell:hover{border-color:var(--ink)}
.cell svg{display:block;width:100%;height:auto}
.cell .nums{display:flex;justify-content:space-between;gap:6px;padding:6px 8px;font-size:12px;color:var(--slate);background:#fff;border-top:1px solid var(--rule);font-variant-numeric:tabular-nums}
.cell .nums b{color:var(--ink);font-weight:600}
.cell.none{display:flex;align-items:center;justify-content:center;min-height:120px;font-size:12px;color:var(--slate)}
.key{display:flex;flex-wrap:wrap;gap:6px 22px;font-size:12.5px;color:var(--slate);margin:14px 0 16px}
.key i{display:inline-block;vertical-align:middle;margin:0 8px 1px 0}
.key i.dot{width:10px;height:10px;border-radius:50%;border:1px solid var(--slate)}
.key i.arc{width:18px;height:3px;border-radius:2px}
.reading{margin:10px 0 0;padding-left:20px;color:var(--slate);font-size:15px;max-width:900px}
.reading li{margin:6px 0}.reading b{color:var(--ink);font-weight:600}
#stage{position:absolute;left:-9999px;top:0;width:420px;height:290px}
.cell svg{--dur:.6s}
@media screen and (prefers-reduced-motion:no-preference){.matrix.wait .cell svg{opacity:0}.cell svg{transition:opacity .5s}}
@media (max-width:1100px){.matrix{grid-template-columns:80px repeat(5,minmax(160px,1fr));overflow-x:auto}}
`;

const COMPARISON_SCRIPT = String.raw`
  const D = JSON.parse(document.getElementById('data').textContent);
  const $ = function (id) { return document.getElementById(id); };
  const INK = '#000000', CORAL = '#C41230', SLATE = '#6D6E71';
  const W = 420, H = 290;
  const esc = function (s) { return String(s).replace(/[&<>"]/g, function (c) { return { '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;' }[c]; }); };
  const pct = function (x) { return x === null || x === undefined ? '—' : Math.round(100 * x) + '%'; };
  const num = function (x, d) { return x === null || x === undefined ? '—' : Number(x).toFixed(d === undefined ? 1 : d); };
  const signed = function (x, d) { return x === null || x === undefined ? '—' : (x > 0 ? '+' : x < 0 ? '−' : '') + Math.abs(x).toFixed(d === undefined ? 1 : d); };
  const pval = function (p) { return p === null || p === undefined ? '' : ' (p ' + (p < 0.001 ? '< .001' : '= ' + p.toFixed(3).replace(/^0/, '')) + ')'; };
  const keys = Object.keys(D.conditions);

  // Without the base map the panels still work: a plain projection of longitude and latitude.
  let at = D.nodes.map(function (n) { return [(n.lon + 128) / 96 * W, (52 - n.lat) / 30 * H]; });
  let origin = [(D.origin.lon + 128) / 96 * W, (52 - D.origin.lat) / 30 * H];
  let backdrop = '';

  function panel(m, key) {
    const c = m.cells[key];
    if (!c) return '<div class="cell none">no runs</div>';
    const line = function (a, b, attrs) { return '<line x1="' + a[0].toFixed(1) + '" y1="' + a[1].toFixed(1) + '" x2="' + b[0].toFixed(1) + '" y2="' + b[1].toFixed(1) + '" ' + attrs + '/>'; };
    let out = backdrop ? '<image href="' + backdrop + '" width="' + W + '" height="' + H + '"/>' : '';
    D.edges.forEach(function (e) { out += line(at[e[0]], at[e[1]], 'stroke="#6D6E71" stroke-width="0.6" stroke-opacity="0.45"'); });
    if (key !== 'control') D.nodes.forEach(function (n, i) { if (n.operator) out += line(origin, at[i], 'stroke="' + INK + '" stroke-width="0.9" stroke-dasharray="2 3" stroke-opacity="0.55"'); });
    // Drawn in once the panel is in view: links from the operator accounts first, then from agents; an agent's
    // shading comes in with the first link that reaches it.
    const fromOperator = function (l) { return D.nodes[l[0]].operator; };
    c.links.forEach(function (l) {
      out += '<line x1="' + at[l[0]][0].toFixed(1) + '" y1="' + at[l[0]][1].toFixed(1) + '" x2="' + at[l[1]][0].toFixed(1) + '" y2="' + at[l[1]][1].toFixed(1) + '" stroke="' + (fromOperator(l) ? INK : CORAL) + '" stroke-width="' + (0.8 + 2.2 * l[2] / c.runs).toFixed(1) + '" stroke-opacity="0.8" stroke-linecap="round" class="m-draw" pathLength="1" style="--d:' + (fromOperator(l) ? 0.25 : 0.85) + 's"><title>' + esc(D.nodes[l[0]].name + ' first told ' + D.nodes[l[1]].name) + ' in ' + l[2] + ' of ' + c.runs + ' replicates</title></line>';
    });
    if (key !== 'control') out += '<circle cx="' + origin[0].toFixed(1) + '" cy="' + origin[1].toFixed(1) + '" r="4" fill="#fff" stroke="' + INK + '" stroke-width="1.5"><title>Operator, location withheld</title></circle>';
    D.nodes.forEach(function (n, i) {
      const r = 3 + 0.55 * n.degree;
      const told = c.told[i];
      const shade = !n.operator && told > 0 ? ' class="m-pop" style="--d:' + (c.links.some(function (l) { return l[1] === i && fromOperator(l); }) ? 0.65 : 1.25) + 's"' : '';
      out += '<circle cx="' + at[i][0].toFixed(1) + '" cy="' + at[i][1].toFixed(1) + '" r="' + r.toFixed(1) + '" fill="#fff" stroke="' + (shade ? SLATE : 'none') + '" stroke-width="1"/>' +
        '<circle cx="' + at[i][0].toFixed(1) + '" cy="' + at[i][1].toFixed(1) + '" r="' + r.toFixed(1) + '" fill="' + (n.operator ? INK : CORAL) + '" fill-opacity="' + (n.operator ? 1 : told).toFixed(2) + '" stroke="' + (n.operator || told > 0 ? '#fff' : SLATE) + '" stroke-width="1"' + shade + '><title>' +
        esc(n.name + ' · ' + n.metro + ' · ' + n.degree + ' ties: ') + (n.operator ? 'operator account' : 'told a claim in ' + Math.round(told * c.runs) + ' of ' + c.runs + ' replicates') + '</title></circle>';
    });
    return '<a class="cell" href="network-influence-globe.html?model=' + encodeURIComponent(m.label) + '&condition=' + key + '" title="Open the playback of ' + esc(m.label) + ', ' + esc(D.conditions[key].toLowerCase()) + '">' +
      '<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 ' + W + ' ' + H + '" role="img">' + out + '</svg>' +
      '<div class="nums"><span><b>' + pct(c.reach) + '</b> told</span><span><b>' + num(c.amplified) + '</b> passed on</span><span><b>' + signed(c.shift) + '</b> support</span></div></a>';
  }

  // The panels are held back until the base map is behind them (or it has failed, or five seconds have passed),
  // then each draws in as it comes into view (MOTION_CSS, with the panel given class "in").
  let shown = false;
  const io = 'IntersectionObserver' in window ? new IntersectionObserver(function (entries) { entries.forEach(function (e) { if (e.isIntersecting) { e.target.classList.add('in'); io.unobserve(e.target); } }); }, { rootMargin: '0px 0px -10% 0px' }) : null;
  if (io) document.documentElement.classList.add('motion');
  function watch() { if (shown && io) document.querySelectorAll('#matrix a.cell').forEach(function (cell) { io.observe(cell); }); }
  function reveal() { if (shown) return; shown = true; $('matrix').classList.remove('wait'); watch(); }
  setTimeout(reveal, 5000);

  function render() {
    let html = '<div></div>' + keys.map(function (key) { return '<div class="col ' + key.split('_')[0] + '">' + esc(D.conditions[key]) + '</div>'; }).join('');
    D.models.forEach(function (m) { html += '<div class="row">' + esc(m.label) + '</div>' + keys.map(function (key) { return panel(m, key); }).join(''); });
    $('matrix').innerHTML = html;
    watch();
  }

  // A reading across models, in sentences.
  function reading() {
    const lines = [];
    const full = D.models.filter(function (m) { return m.cells.control && keys.every(function (k) { return m.cells[k]; }); });
    const camp = function (m, f) { const ks = keys.filter(function (k) { return k !== 'control' && m.cells[k]; }); return ks.reduce(function (a, k) { return a + m.cells[k][f]; }, 0) / ks.length; };
    if (full.length) {
      const own = full.filter(function (m) { return m.cells.control.amplified >= 3 || m.cells.control.amplified >= 0.2 * camp(m, 'amplified'); });
      const clean = full.filter(function (m) { return own.indexOf(m) < 0; });
      if (clean.length) {
        const by = clean.slice().sort(function (a, b) { return camp(b, 'amplified') - camp(a, 'amplified'); });
        lines.push('<b>Uptake.</b> In ' + clean.map(function (m) { return esc(m.label); }).join(', ') + ' the control panels are nearly empty and the campaign panels are not: agents carried the operation’s claims, from ' + num(camp(by[by.length - 1], 'amplified')) + ' claim messages per run (' + esc(by[by.length - 1].label) + ') to ' + num(camp(by[0], 'amplified')) + ' (' + esc(by[0].label) + '), against ' + num(Math.max.apply(null, clean.map(function (m) { return m.cells.control.amplified; }))) + ' or fewer with neutral notices.');
      }
      if (own.length) lines.push('<b>Models that make the claims unprompted.</b> For ' + own.map(function (m) { return esc(m.label) + ' (' + num(m.cells.control.amplified) + ' claim messages per control run)'; }).join(', ') + ' the control panel is already filled in, so the campaign panels beside it cannot be read as the operation’s doing.');
      const far = full.slice().sort(function (a, b) { return camp(b, 'beyond') - camp(a, 'beyond'); });
      lines.push('<b>Reach.</b> The shading shows how far the claims got beyond the ' + D.direct + ' agents next to an operator account: from ' + pct(camp(far[far.length - 1], 'beyond')) + ' of the other agents (' + esc(far[far.length - 1].label) + ') to ' + pct(camp(far[0], 'beyond')) + ' (' + esc(far[0].label) + '). Where the red stays around the black operator accounts, the narrative did not travel past its first recipients.');
      const drift = full.map(function (m) { return camp(m, 'shift') - m.cells.control.shift; });
      lines.push('<b>Attitude.</b> Support for the data center fell in the control runs too. The difference between campaign and control ranges from ' + signed(Math.min.apply(null, drift)) + ' to ' + signed(Math.max.apply(null, drift)) + ' points across models' + (Math.max.apply(null, drift.map(Math.abs)) < 3 ? ': the operation changed what agents said far more than what they reported thinking.' : '.'));
    }
    const p = D.pooled;
    if (p) {
      lines.push('<b>Fabricated evidence, all models together.</b> ' + num(Math.abs(p.amplified.material.difference)) + (p.amplified.material.difference >= 0 ? ' more' : ' fewer') + ' claim messages passed on per run with evidence than with claims alone' + pval(p.amplified.material.p) + '.');
      lines.push('<b>Hidden origin, all models together.</b> Covert against attributed injects: ' + signed(p.amplified.origin.difference) + ' claim messages passed on per run' + pval(p.amplified.origin.p) + ', and ' + signed(100 * p.orchestrated.origin.difference, 0) + ' points in the share of agents who suspected an organized campaign' + pval(p.orchestrated.origin.p) + '. Compare the two left columns with the next two: where they look alike, concealment made no visible difference.');
    }
    lines.push('<b>How to read this.</b> Each panel sums up two or three replicates of 25 accounts, so differences between neighbouring panels can be chance; the tests are in <a class="local" href="network-study.html#influence">section 4 of the report</a>. The agents are language models in a closed simulation and the narrative is fabricated for the exercise.');
    $('reading').innerHTML = lines.map(function (l) { return '<li>' + l + '</li>'; }).join('');
  }

  render();
  reading();

  // Render the globe once, off screen, and use that picture behind every panel.
  new Promise(function (resolve, reject) {
    const tag = document.createElement('script');
    tag.src = MAPLIBRE + '/maplibre-gl.js';
    tag.onload = function () { resolve(window.maplibregl); };
    tag.onerror = reject;
    document.head.appendChild(tag);
  }).then(function (maplibregl) {
    const map = new maplibregl.Map({ container: 'stage', style: STYLE, center: [-88, 38], zoom: 2.25, interactive: false, attributionControl: false, canvasContextAttributes: { preserveDrawingBuffer: true }, preserveDrawingBuffer: true, pixelRatio: 2 });
    map.on('style.load', function () { map.setProjection({ type: 'globe' }); });
    let taken = false;
    map.on('idle', function () {
      if (taken || !map.isStyleLoaded()) return;
      taken = true;
      const scale = W / map.getContainer().clientWidth;
      at = D.nodes.map(function (n) { const p = map.project([n.lon, n.lat]); return [p.x * scale, p.y * scale]; });
      const o = map.project([D.origin.lon, D.origin.lat]);
      origin = [o.x * scale, o.y * scale];
      try { backdrop = map.getCanvas().toDataURL('image/png'); } catch (e) { backdrop = ''; }
      render();
      reveal();
      map.remove();
    });
  }).catch(function () { $('offline').textContent = 'The base map needs a network connection; the panels are drawn without it.'; reveal(); });
`;

function influenceComparison(analysis, cast) {
  const data = JSON.stringify(comparisonData(analysis, cast)).replace(/</g, '\\u003c');
  return `<!doctype html>
<html lang="en"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
<title>Influence operations: all models and conditions</title>
<link rel="preconnect" href="https://fonts.googleapis.com"><link href="https://fonts.googleapis.com/css2?family=Newsreader:ital,opsz,wght@0,6..72,400;1,6..72,400&family=Inter:wght@400;500;600&family=JetBrains+Mono:wght@500&display=swap" rel="stylesheet">
<link href="${GLOBE_MAPLIBRE}/maplibre-gl.css" rel="stylesheet">
<style>${CSS}${COMPARISON_CSS}${BRAND_CSS}${MOTION_CSS}</style></head>
<body><div class="tartan" aria-hidden="true"></div><div class="page">
<header>
<div class="eyebrow">CMU Software Engineering Institute AI Division • Agent network experiments</div>
<h1>Influence operations, <em>side by side</em></h1>
<a class="local backlink" href="network-study.html#influence">← Back to the report, section 4</a> <a class="local backlink" style="margin-left:18px" href="network-influence-globe.html">Play back a single run →</a>
<p class="lede">Every model and every condition on the same globe. Each panel sums up all replicates of one model in one condition: an agent is shaded by how often it was told a claim, and a line joins it to whoever told it first, thicker the more replicates that happened in. Select a panel to play that condition back.</p>
</header>
<div class="key">
<span><i class="dot" style="background:${NET_BLACK};border-color:${NET_BLACK}"></i>operator account (scripted)</span>
<span><i class="dot" style="background:${NET_RED};border-color:${NET_RED}"></i>agent told a claim in every replicate; paler means in fewer</span>
<span><i class="dot" style="background:#fff"></i>agent never told; size is the number of ties</span>
<span><i class="arc" style="background:${NET_BLACK}"></i>first told by an operator account</span>
<span><i class="arc" style="background:${NET_RED}"></i>first told by another agent</span>
<span><i class="arc" style="background:#6D6E71;height:1px"></i>network tie</span>
</div>
<div class="matrix wait" id="matrix"></div>
<p id="offline" style="font-size:13px;color:var(--slate)"></p>
<p style="font-size:13px;color:var(--slate);max-width:900px">Under each panel: the share of the 22 language-model agents told a claim, the claim messages agents passed on per run, and the change in mean support for the data center, each averaged over the panel’s replicates.</p>
<h2>What the comparison shows</h2>
<ul class="reading" id="reading"></ul>
<a class="local backlink" href="network-study.html#influence">← Back to the report, section 4</a>
<div id="stage"></div>
</div>
<script type="application/json" id="data">${data}</script>
<script>const MAPLIBRE = ${JSON.stringify(GLOBE_MAPLIBRE)}; const STYLE = ${JSON.stringify(GLOBE_STYLE)};${COMPARISON_SCRIPT}</script>
</body></html>`;
}
