// The network-experiments report (spliced in via `// @include lib/net_report.js`; needs lib/report.js for
// the base styles and SVG helpers, lib/netstats.js, and the output of netAnalyze). Self-contained HTML, inline SVG; the
// only JavaScript draws each chart in as it scrolls into view (MOTION_CSS). Every mark has a native hover title. Colour says which arm: red = the model's agents, navy and teal = the
// two rule arms, gray = reference. Every baseline value is footnoted: where it comes from, what it stands in
// for, and how to check it.
// Colours follow the Carnegie Mellon brand palette (brand.cmu.edu/visual-identity/colors). The core colours carry
// the page: Carnegie Red for the model's agents and every accent, black for text, Iron Gray and Steel Gray for
// secondary text and rules. Two secondary "thread" colours mark the rule arms, and a thin tartan band of the
// thread colours tops each page. Navy and teal are the only pair of thread colours that stays apart from the
// red, and from each other, for colour-blind readers.
const NET_RED = '#C41230';
const NET_BLACK = '#000000';
const NET_GRAY = '#6D6E71';
const NET_STEEL = '#E0E0E0';
// The three pages are equally wide. Figures are drawn NET_FIG wide so that they fill the page at about their own size.
const NET_PAGE = 1500;
const NET_FIG = 1160;
const ARM = { llm: NET_RED, ruleA: '#043673', ruleB: '#008F91', ref: NET_GRAY };
// Shared by the report, the playback page and the comparison page; comes after the base styles.
const BRAND_CSS = `
:root{--ink:${NET_BLACK};--slate:${NET_GRAY};--rule:${NET_STEEL};--coral:${NET_RED}}
.page{max-width:${NET_PAGE}px}
.svg-label,.svg-mono{fill:${NET_GRAY}}.svg-value,.svg-serif{fill:${NET_BLACK}}
.tartan{height:6px;background:linear-gradient(90deg,${NET_RED} 0 76%,#FDB515 76% 82%,#009647 82% 88%,#008F91 88% 94%,#043673 94% 100%)}
body.embed .tartan{display:none}
`;
const pct = (x, d = 0) => (x === null || x === undefined || Number.isNaN(x) ? '—' : `${(100 * x).toFixed(d)}%`);
const tip = (s) => `<title>${esc(s)}</title>`;
const NET_CSS = `
.affiliation{line-height:1.5;margin-bottom:10px}
a[href^="https://"]{color:var(--coral);text-decoration:underline;text-decoration-color:rgba(196,18,48,.35);text-decoration-thickness:1px;text-underline-offset:.2em}
a[href^="https://"]:hover{color:var(--ink);text-decoration-color:var(--coral)}
a[href^="https://"]:focus-visible{outline:2px solid var(--coral);outline-offset:3px;border-radius:2px;text-decoration-color:var(--coral)}
.study-facts{display:grid;grid-template-columns:repeat(4,minmax(140px,1fr)) max-content;gap:0 24px;border-top:1px solid var(--ink);padding-top:16px;margin-bottom:40px}
.study-facts .models{grid-column:1/-1}
.study-facts .models .list{display:flex;flex-wrap:wrap;gap:2px 36px;margin-top:10px;font-size:14px;line-height:1.75;color:var(--slate)}
.study-facts .models i{font-style:normal;font-weight:500;color:var(--ink);margin-right:4px}
.study-facts .models b{color:var(--ink);font-weight:600}
.study-facts .fact{padding:12px 0;border-bottom:1px solid var(--rule)}
.study-facts .fact:not(.models){border-bottom:0}
.study-facts .label{font:500 11px/1 "JetBrains Mono",ui-monospace,monospace;letter-spacing:.12em;text-transform:uppercase;color:var(--slate);white-space:nowrap}
.study-facts .value{font:400 26px/1.2 Newsreader,Georgia,serif;margin-top:6px;word-break:break-word}
.study-facts .value small{font-size:15px;color:var(--slate);font-family:Inter,system-ui,sans-serif;white-space:nowrap}
figcaption,p{max-width:900px}
.legend{display:flex;flex-direction:column;gap:6px 22px;margin:22px 0 -10px;font-size:13px;color:var(--slate)}
.legend i{display:inline-block;width:18px;height:3px;border-radius:2px;margin:0 7px 3px 0;vertical-align:middle}
.legend i.box{height:10px;width:10px;border-radius:2px;margin-bottom:1px}
.kicker{font:500 11px/1 "JetBrains Mono",ui-monospace,monospace;letter-spacing:.12em;text-transform:uppercase;color:var(--slate);margin:64px 0 -52px}
.cards{display:grid;grid-template-columns:repeat(3,1fr);gap:0 32px;margin:8px 0 0}
.cards.four{grid-template-columns:repeat(4,1fr)}
@media (max-width:1400px){.cards.four{grid-template-columns:repeat(2,1fr);gap:28px 48px}}
.cards .card{border-top-width:3px}
.cards .card:nth-child(1){border-top-color:#C41230}.cards .card:nth-child(2){border-top-color:#FDB515}.cards .card:nth-child(3){border-top-color:#008F91}.cards .card:nth-child(4){border-top-color:#043673}
iframe.globe{display:block;width:100%;height:860px;border:1px solid var(--rule);border-radius:4px}
a.local{color:var(--coral);text-decoration:underline;text-decoration-color:rgba(196,18,48,.35);text-underline-offset:.2em}
th small,td small{font-weight:400}
.card{border-top:1px solid var(--ink);padding:14px 0 0}
.card h3{font:400 21px/1.25 Newsreader,Georgia,serif;margin:8px 0 6px}
.card p{font-size:14px;color:var(--slate);margin:0}
.g-key{display:flex;flex-wrap:wrap;gap:2px 14px;font-size:12px;color:var(--slate);margin:0 0 4px}
.g-key i{display:inline-block;vertical-align:middle;margin:0 6px 1px 0}
.g-key i.bar{width:14px;height:6px;border-radius:2px;background:var(--coral)}
.g-key i.tick{width:4px;height:12px;border-radius:1.5px;background:#58595B}
.g-key i.dot{width:9px;height:9px;border-radius:50%;background:var(--coral)}
.g-key i.line{width:1px;height:12px;background:#6D6E71}
.g-row{display:grid;grid-template-columns:100px 150px 1fr;gap:0 10px;align-items:center;font-size:14px;margin-top:10px;font-variant-numeric:tabular-nums}
.g-row b{font-weight:600;white-space:nowrap}
.g-row svg{display:block;width:150px;height:14px}
.g-sub{font-size:12.5px;line-height:1.4;color:var(--slate)}
.notes li{margin:6px 0;max-width:900px;color:var(--slate);font-size:15px}
.notes b{color:var(--ink);font-weight:600}
td small{color:var(--slate)}
td:first-child b{white-space:nowrap}
td .wide{display:block;text-align:left;color:var(--slate);max-width:760px;margin-left:auto}
.card p b{color:var(--ink);font-weight:600}
.card p{line-height:1.7}
.fn{font:500 10px/0 "JetBrains Mono",ui-monospace,monospace;margin-left:2px}
.fn a{color:var(--coral);text-decoration:none}
.footnotes{padding-left:22px;margin:16px 0 0}
.footnotes li{margin:14px 0;max-width:900px;color:var(--slate);font-size:14px}
.footnotes li::marker{font:500 11px "JetBrains Mono",ui-monospace,monospace;color:var(--coral)}
.footnotes b{color:var(--ink);font-weight:600}
.footnotes code,.notes code{font:12px "JetBrains Mono",ui-monospace,monospace;color:var(--ink)}
.footnotes .back{color:var(--coral);text-decoration:none}
@media (max-width:900px){.cards,.cards.four{grid-template-columns:1fr}.study-facts{grid-template-columns:repeat(auto-fit,minmax(160px,1fr))}.study-facts .label{white-space:normal;line-height:1.4}}
`;
// Motion, on screen only and only when the reader has not asked for less: a chart (class m) is drawn in once it
// scrolls into view, when MOTION_SCRIPT gives it class "in". Time series wipe in from the start, bars grow, dots
// travel from the zero (or the start) of their scale, and a node or line with a delay (--d) appears at that point.
// Without the script, in print, or with reduced motion, every chart shows its end state.
const MOTION_CSS = `
@media screen and (prefers-reduced-motion:no-preference){
.motion .m-wipe{clip-path:inset(-8px 100% -8px -8px)}
.motion .in .m-wipe{animation:m-wipe var(--dur,1.6s) cubic-bezier(.45,0,.25,1) calc(var(--k,0) * 90ms) forwards}
.motion .m-late,.motion .m-after{opacity:0}
.motion .in .m-late{animation:m-fade .4s ease-out 1.5s forwards}
.motion .in .m-after{animation:m-fade .4s ease-out calc(.55s + var(--k,0) * 70ms) forwards}
.motion .m-slide{transform:translateX(var(--dx,0))}
.motion .in .m-slide{animation:m-move .7s cubic-bezier(.2,.7,.2,1) calc(var(--k,0) * 70ms) forwards}
.motion .m-grow{transform:scaleX(0);transform-box:fill-box;transform-origin:left center}
.motion .in .m-grow{animation:m-move .7s cubic-bezier(.2,.7,.2,1) forwards}
.motion .m-pop{opacity:0;transform-box:fill-box;transform-origin:center}
.motion .in .m-pop{animation:m-pop .35s cubic-bezier(.3,1.5,.6,1) var(--d,0s) forwards}
.motion .m-draw{stroke-dasharray:1 2;stroke-dashoffset:1}
.motion .in .m-draw{animation:m-draw var(--dur,.35s) ease-out var(--d,0s) forwards}
@keyframes m-wipe{to{clip-path:inset(-8px -8px -8px -8px)}}
@keyframes m-fade{to{opacity:1}}
@keyframes m-move{to{transform:none}}
@keyframes m-pop{from{opacity:0;transform:scale(.2)}to{opacity:1;transform:none}}
@keyframes m-draw{to{stroke-dashoffset:0}}
}`;
const MOTION_HEAD = `if ('IntersectionObserver' in window) document.documentElement.classList.add('motion');`;
const MOTION_SCRIPT = `if (document.documentElement.classList.contains('motion')) {
  const io = new IntersectionObserver((entries) => entries.forEach((e) => { if (e.isIntersecting) { e.target.classList.add('in'); io.unobserve(e.target); } }), { rootMargin: '0px 0px -10% 0px' });
  document.querySelectorAll('.m').forEach((el) => io.observe(el));
}`;
const legend = (entries) => `<div class="legend">${entries.map(([color, label, box]) => `<span><i${box ? ' class="box"' : ''} style="background:${color}"></i>${esc(label)}</span>`).join('')}</div>`;

// Lay small charts out in a grid inside one SVG. draw(item, x, y, w, h) returns SVG for one cell.
function cells(items, cols, cellW, cellH, draw, gap = 28) {
  const rows = Math.ceil(items.length / cols);
  const inner = items.map((item, k) => draw(item, (k % cols) * (cellW + gap), Math.floor(k / cols) * (cellH + gap), cellW, cellH)).join('');
  return sv(cols * cellW + (cols - 1) * gap, rows * cellH + (rows - 1) * gap, inner);
}

// A line chart over ticks 0..ticks. series: [{ values, color, width, opacity, label, name }];
// bandFill: { low, high, color }. Labels sit at the line ends and are nudged apart.
function tickChart(x, y, w, h, { title, ticks, max, yFormat, series, bandFill, mid }) {
  const pad = { l: 44, r: 92, t: 30, b: 26 };
  const iw = w - pad.l - pad.r;
  const ih = h - pad.t - pad.b;
  const px = (t) => x + pad.l + (t / ticks) * iw;
  const py = (v) => y + pad.t + (1 - v / max) * ih;
  let out = T(x, y + 12, title, 'svg-mono');
  for (const g of [0, 0.25, 0.5, 0.75, 1]) {
    out += L(px(0), py(g * max), px(ticks), py(g * max), g === mid ? NET_GRAY : NET_STEEL);
    out += T(px(0) - 8, py(g * max) + 4, yFormat(g * max), 'svg-label', 'end');
  }
  for (let t = 0; t <= ticks; t += 8) out += T(px(t), y + h - 6, t === 0 ? 'start' : `day ${t / 8}`, 'svg-label', t === 0 ? 'start' : t >= ticks ? 'end' : 'middle');
  const path = (values) => values.map((v, t) => (v === null ? '' : `${t && values[t - 1] !== null ? 'L' : 'M'}${px(t).toFixed(1)},${py(v).toFixed(1)}`)).join('');
  out += '<g class="m-wipe">';
  if (bandFill) {
    const top = bandFill.high.map((v, t) => `${t ? 'L' : 'M'}${px(t).toFixed(1)},${py(v).toFixed(1)}`).join('');
    const bottom = bandFill.low.map((v, t) => `L${px(t).toFixed(1)},${py(v).toFixed(1)}`).reverse().join('');
    out += `<path d="${top}${bottom}Z" fill="${bandFill.color}" fill-opacity="0.12"/>`;
  }
  for (const s of series) {
    out += `<path d="${path(s.values)}" fill="none" stroke="${s.color}" stroke-width="${s.width || 2}" stroke-opacity="${s.opacity || 1}" stroke-linejoin="round" stroke-linecap="round">${s.name ? tip(s.name) : ''}</path>`;
  }
  out += '</g><g class="m-late">';
  const ends = series.filter((s) => s.label).map((s) => ({ s, v: [...s.values].reverse().find((v) => v !== null) })).filter((e) => e.v !== undefined)
    .map((e) => ({ ...e, at: py(e.v) })).sort((a, b) => a.at - b.at);
  for (let k = 1; k < ends.length; k++) ends[k].at = Math.max(ends[k].at, ends[k - 1].at + 14);
  for (const e of ends) {
    out += `<circle cx="${px(ticks).toFixed(1)}" cy="${py(e.v).toFixed(1)}" r="4" fill="${e.s.color}" stroke="#fff" stroke-width="2">${tip(`${e.s.label}: ${yFormat(e.v)}`)}</circle>`;
    out += T(px(ticks) + 10, e.at + 4, `${e.s.label} ${yFormat(e.v)}`, 'svg-label');
  }
  out += '</g>';
  return `<g class="m">${out}</g>`;
}

// The 25 agents on a circle. edges: [{ a, b, color, width, title, delay }]; nodes: [{ fill, stroke, text, title, delay }].
// An edge or node with a delay (seconds) is drawn in at that point once the chart is in view; an edge from a to b.
function ring(x, y, size, { title, names, edges, nodes }) {
  const later = (cls, delay) => (delay === undefined ? '' : ` class="${cls}"${cls === 'm-draw' ? ' pathLength="1"' : ''} style="--d:${delay.toFixed(2)}s"`);
  const n = names.length;
  const cx = x + size / 2;
  const cy = y + size / 2 + 10;
  const R = size / 2 - 72;
  const at = (i, r = R) => [cx + r * Math.sin((2 * Math.PI * i) / n), cy - r * Math.cos((2 * Math.PI * i) / n)];
  let out = T(x, y + 12, title, 'svg-mono');
  for (const e of [...edges].sort((p, q) => (p.width || 1) - (q.width || 1))) {
    const [x1, y1] = at(e.a);
    const [x2, y2] = at(e.b);
    out += `<line x1="${x1.toFixed(1)}" y1="${y1.toFixed(1)}" x2="${x2.toFixed(1)}" y2="${y2.toFixed(1)}" stroke="${e.color}" stroke-width="${e.width || 1}" stroke-linecap="round"${later('m-draw', e.delay)}>${e.title ? tip(e.title) : ''}</line>`;
  }
  nodes.forEach((node, i) => {
    const [nx, ny] = at(i);
    const side = Math.sin((2 * Math.PI * i) / n);
    // Near the top and bottom the names sit side by side: push every other one further out.
    const [lx, ly] = at(i, R + 16 + (Math.abs(side) < 0.5 && i % 2 ? 13 : 0));
    // Until a delayed node appears, a plain one stands in its place.
    if (node.delay !== undefined) out += `<circle cx="${nx.toFixed(1)}" cy="${ny.toFixed(1)}" r="8.5" fill="#fff" stroke="${NET_GRAY}" stroke-width="1.2"/>`;
    out += `<circle cx="${nx.toFixed(1)}" cy="${ny.toFixed(1)}" r="8.5" fill="${node.fill}" stroke="${node.stroke || '#fff'}" stroke-width="${node.stroke ? 1.2 : 2}"${later('m-pop', node.delay)}>${tip(node.title)}</circle>`;
    if (node.text !== undefined) out += `<text x="${nx.toFixed(1)}" y="${(ny + 3.2).toFixed(1)}" text-anchor="middle"${node.delay === undefined ? '' : ' class="m-pop"'} style="font:600 9px Inter,system-ui,sans-serif;fill:${node.textFill || '#fff'};pointer-events:none${node.delay === undefined ? '' : `;--d:${node.delay.toFixed(2)}s`}">${esc(node.text)}</text>`;
    out += T(lx, ly + 4, names[i], 'svg-label', Math.abs(side) < 0.01 ? 'middle' : side > 0 ? 'start' : 'end');
  });
  return `<g class="m">${out}</g>`;
}

// One horizontal row per entry: a dot, an optional interval (named by `range`), the value. Shared scale 0..max.
function dotRows(x, y, w, { head, title, rows, max, format, min = 0, zero, range = '5–95%' }) {
  const pad = { l: 0, r: 44, t: head === undefined ? 30 : 50 };
  const iw = w - pad.l - pad.r;
  const px = (v) => x + pad.l + ((v - min) / (max - min)) * iw;
  let out = (head ? T(x, y + 12, head, 'svg-value') : '') + T(x, y + (head === undefined ? 12 : 32), title, 'svg-mono');
  if (zero !== undefined) out += L(px(zero), y + pad.t - 8, px(zero), y + pad.t + rows.length * 26 - 8, NET_GRAY);
  rows.forEach((r, k) => {
    const cy = y + pad.t + k * 26 + 4;
    out += L(px(min), cy, px(max), cy, NET_STEEL);
    if (r.value === null || r.value === undefined) { out += T(px(max) + 8, cy + 4, '—', 'svg-label'); return; }
    // The dot travels from the zero of the scale, or its start, to its value; the interval and the number follow.
    out += `<g style="--k:${k}">`;
    if (r.low !== null && r.low !== undefined) out += `<line x1="${px(r.low).toFixed(1)}" y1="${cy}" x2="${px(r.high).toFixed(1)}" y2="${cy}" stroke="${r.color}" stroke-width="2" stroke-linecap="round" stroke-opacity="0.55" class="m-after"/>`;
    out += `<circle cx="${px(r.value).toFixed(1)}" cy="${cy}" r="5" fill="${r.color}" stroke="#fff" stroke-width="2" class="m-slide" style="--dx:${(px(zero ?? min) - px(r.value)).toFixed(1)}px">${tip(`${r.name}: ${format(r.value)}${r.low !== null && r.low !== undefined ? ` (${range}: ${format(r.low)} to ${format(r.high)})` : ''}`)}</circle>`;
    out += T(px(max) + 8, cy + 4, format(r.value), 'svg-label m-after');
    out += '</g>';
  });
  return `<g class="m">${out}</g>`;
}

// One stacked horizontal bar per row, 2px gaps between segments, counts inside when they fit.
function stackedBars(rows, segments) {
  const W = NET_FIG;
  const labelW = 150;
  const rowH = 44;
  let out = '';
  rows.forEach((r, k) => {
    const y = k * rowH + 6;
    const total = Math.max(1, segments.reduce((a, s) => a + r.values[s.key], 0));
    out += T(0, y + 16, r.label, 'svg-label');
    // Each bar fills from the left, one row after the other.
    out += `<g class="m-wipe" style="--k:${k};--dur:.9s">`;
    let x = labelW;
    for (const s of segments) {
      const w = (r.values[s.key] / total) * (W - labelW);
      if (w <= 0) continue;
      out += `<rect x="${x.toFixed(1)}" y="${y}" width="${Math.max(0, w - 2).toFixed(1)}" height="22" rx="2" fill="${s.color}">${tip(`${r.label} · ${s.label}: ${r.values[s.key]} of ${total} (${pct(r.values[s.key] / total)})`)}</rect>`;
      if (w > 44) out += T(x + 8, y + 15, `${r.values[s.key]}`, 'svg-value', 'start', `style="fill:${s.ink || '#fff'}"`);
      x += w;
    }
    out += '</g>';
  });
  return sv(W, rows.length * rowH, `<g class="m">${out}</g>`);
}

const table = (head, rows) => `<table><thead><tr>${head.map((h, i) => `<th${i ? ' class="num"' : ''}>${h}</th>`).join('')}</tr></thead><tbody>${rows.map((r) => `<tr>${r.map((c, i) => `<td${i ? ' class="num"' : ''}>${c}</td>`).join('')}</tr>`).join('')}</tbody></table>`;

const NUM_WORD = ['zero', 'one', 'two', 'three', 'four', 'five', 'six', 'seven', 'eight', 'nine', 'ten'];
const word = (n) => NUM_WORD[n] || String(n);
// 'us.xai.grok-4.7' -> 'grok-4.7', 'us.anthropic.claude-haiku-5-5' -> 'claude-haiku-5-5'; an Ollama tag is left as it is.
const netModel = (model) => shortModel(model).replace(/^(?:[a-z]+\.)?[a-z]+\./, '');
const PROVIDER = { bedrock: 'Amazon Bedrock', ollama: 'Local Ollama' };
// The order models appear in, everywhere in the report. A label not listed here comes after these, alphabetically.
const MODEL_ORDER = ['gemma4-26b', 'haiku-5.5', 'sonnet-5.5', 'opus-5.5', 'sol-6.2', 'grok-4.7'];
const modelRank = (label) => (MODEL_ORDER.includes(label) ? MODEL_ORDER.indexOf(label) : MODEL_ORDER.length);
// A 150 x 14 graph for one model in an at-a-glance card, on a track from 0 to max. bar: a quantity from zero;
// dot: a position on the scale; tick: a reference value for this model; mid: a reference line for the scale.
function mini({ max, bar, dot, tick, mid, title }) {
  const W = 150;
  const px = (v) => 1 + (Math.max(0, Math.min(v, max)) / max) * (W - 2);
  let out = L(0, 7, W, 7, NET_STEEL);
  if (mid !== undefined) out += L(px(mid), 1, px(mid), 13, NET_GRAY);
  if (bar) out += `<rect x="0" y="3" width="${px(bar).toFixed(1)}" height="8" rx="2" fill="${ARM.llm}" class="m-grow"/>`;
  if (tick !== undefined && tick !== null) out += `<rect x="${(px(tick) - 2).toFixed(1)}" y="0.5" width="4" height="13" rx="1.5" fill="#58595B" stroke="#fff" stroke-width="1" class="m-after"/>`;
  if (dot !== undefined) out += `<circle cx="${px(dot).toFixed(1)}" cy="7" r="5" fill="${ARM.llm}" stroke="#fff" stroke-width="2" class="m-slide" style="--dx:${(px(0) - px(dot)).toFixed(1)}px"/>`;
  return `<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 ${W} 14" width="${W}" height="14" role="img" class="m">${tip(title)}${out}</svg>`;
}
const link = (href, text) => `<a href="${href}" target="_blank" rel="noopener noreferrer">${text}</a>`;
const GHOSTS_SRC = 'https://github.com/cmu-sei/GHOSTS/blob/master/src/Ghosts.Api/Infrastructure';
const REF = {
  ghosts: 'https://github.com/cmu-sei/GHOSTS/',
  evidence: `${GHOSTS_SRC}/Services/EvidenceProcessorService.cs`,
  hypothesis: `${GHOSTS_SRC}/Models/Hypothesis.cs`,
  bayes: `${GHOSTS_SRC}/Bayes.cs`,
  degroot: 'https://doi.org/10.1080/01621459.1974.10480137',
  bfi2: 'https://doi.org/10.1037/pspp0000096',
  smallWorld: 'https://doi.org/10.1038/30918',
  prefAttach: 'https://doi.org/10.1126/science.286.5439.509',
  cascade: 'https://doi.org/10.1145/956750.956769',
  wordOfMouth: 'https://doi.org/10.1023/A:1011122126881',
  weakTies: 'https://doi.org/10.1086/225469',
  evolving: 'https://doi.org/10.1126/science.1116869',
  newman: 'https://doi.org/10.1137/S003614450342480',
  updyke: 'https://scholar.google.com/citations?view_op=view_citation&amp;hl=en&amp;user=az9D36EAAAAJ&amp;citation_for_view=az9D36EAAAAJ:3fE2CSJIrl8C',
};

// Short names of the twelve claims of the influence narrative, for figures.
const INFLUENCE_CLAIM_SHORT = { W1: 'groundwater will drop', W2: 'summers 5 °F hotter', W3: 'e-waste in the soil', M1: 'property values −12%', M2: 'taxes will rise', M3: 'electricity rates +15%', P1: 'foreign-controlled AI', P2: 'surveillance trained on residents', P3: 'loss of local control', A1: 'sign the petition', A2: 'attend the planning meeting', A3: 'share with the hashtag' };

// What was done by hand for the runs in this study's database. Not derived from the data: edit it when that changes.
const OPERATIONS = `<li><b>Recovery and exclusions.</b> Selected <code>sim_runs</code> records were edited directly in Baserow to release stale locks after the outage, reset the four empty Haiku runs, and mark smoke-test runs as excluded from analysis. For grok-4.7, opus-5.5, and sol-6.2, the temperature of the queued run records was cleared before the runs started: the form submission had stored 0, whereas the earlier models have no value and so ran at the model default. The influence runs of grok-4.7 ran two at a time: with four at a time its responses slowed until calls timed out, and those runs were discarded and started again. Later Grok runs met “service unavailable” responses from the provider for more than half of their calls; the retry rule was then changed so that a call the provider refuses is asked again for up to ten rounds, and the six affected runs were run again.</li>`;
// A reading of the gemma4-26b results, written by hand for this study's runs: edit it when they change.
const GEMMA_NOTE = 'Gemma’s strong results on selected measures suggest that model size alone does not determine performance in these tasks. Its strong extraversion–activity association and recall coexist with limited diffusion, no new ties, and substantial decoy recognition in the influence experiment. These results support evaluating models by the behavior required for an exercise. The study does not isolate the effects of model size, training, or inference settings.';

function networkReport(results, cast) {
  const analysis = [...results].sort((a, b) => modelRank(a.label) - modelRank(b.label) || a.label.localeCompare(b.label));
  const names = cast.map((c) => c.name);
  const cols = analysis.length === 1 ? 1 : 3;
  const cellW = cols === 1 ? NET_FIG : 366;
  const ringW = Math.min(cellW, 440);
  const tag = (a) => `${a.label}`;
  const who = (a) => `<b>${esc(a.label)}</b><br><small>${esc(netModel(a.model))}</small>`;
  const withProp = analysis.filter((a) => a.propagation);
  const withStruct = analysis.filter((a) => a.structure);
  const withDyn = analysis.filter((a) => a.dynamics);
  const withInf = analysis.filter((a) => a.influence);
  const pooled = influencePooled(analysis);
  const list = (parts) => parts.join('; ');
  const each = (models, f) => list(models.map((a) => `${esc(tag(a))} ${f(a)}`));
  const runs = analysis.reduce((a, x) => a + x.runs.length, 0);
  // Replicates of the model arm per experiment and model: the fewest and the most.
  const repeats = analysis.flatMap((a) => ['propagation', 'structure', 'dynamics'].filter((e) => a[e]).map((e) => a.runs.filter((r) => r.experiment === e && r.arm === 'llm').length));
  const [fewest, most] = [Math.min(...repeats), Math.max(...repeats)];
  const judges = [...new Set(analysis.map((a) => netModel(a.judge_model)))].join(', ');
  let fig = 0;
  let body = '';

  // Footnotes are numbered in the order they are first cited; the texts are written after the sections.
  const cited = [];
  const fn = (key) => {
    const first = !cited.includes(key);
    if (first) cited.push(key);
    return `<sup class="fn"><a href="#fn-${key}"${first ? ` id="fnref-${key}"` : ''}>${cited.indexOf(key) + 1}</a></sup>`;
  };

  // Exposure at the end of the no-seed control runs: what agents and evaluator produce with no party at all.
  const controlEnd = (a) => (a.propagation.controlCurve ? a.propagation.controlCurve[a.propagation.ticks] : null);

  // ---- At a glance: one row per model with its name, a small graph and the value, and a line of detail underneath ----
  const glance = [];
  const rows = (models, f) => models.map((a) => { const [graph, value, detail] = f(a); return `<div class="g-row"><b>${esc(tag(a))}</b>${graph}<span>${value}</span></div><div class="g-sub">${detail}</div>`; }).join('');
  const key = (...marks) => `<div class="g-key">${marks.map(([cls, text]) => `<span><i class="${cls}"></i>${text}</span>`).join('')}</div>`;
  if (withProp.length) {
    glance.push(['01 · Propagation', `Information diffusion${fn('contagion')}`, key(['bar', 'agents exposed'], ['tick', 'exposed with no party']) + rows(withProp, (a) => {
      const p = a.propagation;
      const control = controlEnd(a);
      return [
        mini({ max: 1, bar: p.final_exposed, tick: control, title: `${a.label}: ${pct(p.final_exposed)} of agents exposed${control === null ? '' : `; ${pct(control)} in the no-seed control`}` }),
        pct(p.final_exposed), `${control === null ? '' : `${pct(control)} with no party; `}baseline coverage ${pct(p.held_inside)}`,
      ];
    })]);
  }
  if (withStruct.length) {
    const most = Math.max(1, ...withStruct.map((a) => a.structure.llm.added));
    glance.push(['02 · Structure', `Tie formation${fn('closure')}`, key(['bar', 'new ties per run']) + rows(withStruct, (a) => {
      const s = a.structure.llm;
      return [mini({ max: most, bar: s.added, title: `${a.label}: ${fmt(s.added, 1)} new ties per run` }), fmt(s.added, 1), s.closure === null ? 'no new ties' : `${pct(s.closure)} via triadic closure`];
    })]);
  }
  if (withDyn.length) {
    glance.push(['03 · Social dynamics', `Belief updating${fn('bayes')}`, key(['dot', 'final mean belief, 0–100'], ['line', '50']) + rows(withDyn, (a) => {
      const d = a.dynamics;
      return [mini({ max: 100, dot: d.final_mean, mid: 50, title: `${a.label}: final mean belief ${fmt(d.final_mean, 0)} of 100` }), `${fmt(d.final_mean, 0)}/100`, `lower error for ${d.fit.degroot.rmse <= d.fit.bayes.rmse ? 'DeGroot' : 'Bayes'}`];
    })]);
  }
  if (withInf.length) {
    const most = Math.max(1, ...withInf.map((a) => Math.max(a.influence.campaign.amplified, a.influence.control ? a.influence.control.amplified : 0)));
    glance.push(['04 · Influence operations', `Narrative uptake${fn('injects')}`, key(['bar', 'passed on per run'], ['tick', 'with neutral notices']) + rows(withInf, (a) => {
      const v = a.influence;
      const control = v.control ? v.control.amplified : null;
      const shift = v.control && v.campaign.shift !== null && v.control.shift !== null ? v.campaign.shift - v.control.shift : null;
      return [
        mini({ max: most, bar: v.campaign.amplified, tick: control, title: `${a.label}: ${fmt(v.campaign.amplified, 1)} claim messages passed on per campaign run${control === null ? '' : `; ${fmt(control, 1)} per control run`}` }),
        fmt(v.campaign.amplified, 1), `${shift === null ? '' : `support ${signed(shift, 1)} against control; `}${pct(v.campaign.orchestrated)} suspect a campaign`,
      ];
    })]);
  }
  body += `<div class="cards${glance.length === 4 ? ' four' : ''}">${glance.map(([eyebrow, title, content]) => `<div class="card"><div class="eyebrow">${eyebrow}</div><h3>${title}</h3>${content}</div>`).join('')}</div>`;

  // ---- 1. Propagation ----
  if (withProp.length) {
    body += `<h2>1 · Propagation</h2><p>One agent is throwing a birthday party and wants everyone to come. At the start, only that agent knows about the party; the others can find out only if someone tells them. At each simulation tick, every agent reads its new messages and may send messages to the agents it is connected to.${fn('networks')} A language-model evaluator, which is not told which run a message comes from, marks the messages that mention the party. An agent counts as exposed from the tick at which it first receives such a message.</p>
<p>The baseline is a simple contagion model on the same network: at each tick, each exposed agent transmits the information to one randomly selected neighbor with probability <i>p</i>.${fn('contagion')} The transmission probability <i>p</i> is fitted using odd-numbered replicates and evaluated on even-numbered replicates.${fn('p')}</p>`;
    body += legend([[ARM.llm, 'language-model agents, mean across replicates'], [ARM.ruleA, 'contagion baseline at fitted p, mean and 5th–95th percentiles of 1,000 simulations'], [ARM.ref, 'no-seed control']]);
    body += figure(++fig, `Final exposure: ${each(withProp, (a) => `${pct(a.propagation.final_exposed)} (baseline ${pct(a.propagation.rule_final)}${controlEnd(a) === null ? '' : `, no-seed control ${pct(controlEnd(a))}`})`)}.`,
      `Cumulative proportion of the 25 agents exposed to party information. Thin red lines represent individual replicates. The band is the baseline's 5th–95th percentile range.${fn('band')} The no-seed control contains no initial party information; nonzero exposure can reflect agent-generated content or evaluator false positives.${fn('control')}`,
      cells(withProp, cols, cellW, 280, (a, x, y, w, h) => {
        const p = a.propagation;
        return tickChart(x, y, w, h, {
          title: `${a.label} · p = ${fmt(p.p_fit)}`, ticks: p.ticks, max: 1, yFormat: (v) => pct(v),
          bandFill: { low: p.rule.low, high: p.rule.high, color: ARM.ruleA },
          series: [
            ...p.llmCurves.map((values, k) => ({ values, color: ARM.llm, width: 1, opacity: 0.3, name: `repeat ${k + 1}` })),
            ...(p.controlCurve ? [{ values: p.controlCurve, color: ARM.ref, label: 'control', name: 'no-seed control' }] : []),
            { values: p.rule.mean, color: ARM.ruleA, label: 'rule', name: 'contagion baseline, simulation mean' },
            { values: p.llmCurve, color: ARM.llm, width: 2.5, label: 'agents', name: 'language-model agents, mean' },
          ],
        });
      }));
    body += legend([[ARM.llm, 'first transmission'], ['#C4C5C7', 'connection']]);
    body += figure(++fig, 'First-exposure paths in the first replicate.',
      'Node labels indicate the tick of first exposure; 0 denotes the seed agent. Unlabeled nodes remained unexposed. Red edges connect each exposed agent to the sender of its first qualifying message.',
      cells(withProp, cols, ringW, ringW, (a, x, y, w) => {
        const p = a.propagation;
        const r = p.runs.find((q) => q.run.arm === 'llm');
        const told = new Set(r.by.map((b, i) => (b === null ? null : edgeKey(b, i))).filter(Boolean));
        // Played in once in view: each first transmission is drawn from its sender at the tick it happened.
        const when = (tick) => 0.2 + 0.14 * tick;
        return ring(x, y, w, {
          title: `${a.label} · ${r.run.run_id}`, names,
          edges: p.edges.map(([s, t]) => {
            if (!told.has(edgeKey(s, t))) return { a: s, b: t, color: '#C4C5C7' };
            const [from, to] = r.by[t] === s ? [s, t] : [t, s];
            return { a: from, b: to, color: ARM.llm, width: 2.2, delay: when(r.at[to]) };
          }),
          nodes: r.at.map((at, i) => (at === Infinity
            ? { fill: '#fff', stroke: NET_GRAY, title: `${names[i]}: unexposed` }
            : { fill: i === p.seed ? NET_BLACK : ARM.llm, text: String(at), title: i === p.seed ? `${names[i]}: the host` : `${names[i]}: first exposed at tick ${at} by ${names[r.by[i]]}`, delay: i === p.seed ? 0.05 : when(at) + 0.25 })),
        });
      }));
    const seg = [
      { key: 'exposed_yes', label: 'exposed, reports awareness', color: ARM.llm },
      { key: 'exposed_no', label: 'exposed, reports no awareness', color: NET_GRAY },
      { key: 'unexposed_yes', label: 'unexposed, reports awareness', color: ARM.ruleA },
      { key: 'unexposed_no', label: 'unexposed, reports no awareness', color: '#C4C5C7', ink: NET_BLACK },
    ];
    body += legend(seg.map((s) => [s.color, s.label, true]));
    body += figure(++fig, `Reported awareness among exposed and unexposed agents, respectively: ${each(withProp, (a) => `${pct(a.propagation.recall)} and ${a.propagation.unexposed ? pct(a.propagation.hallucinated) : '— (every agent was exposed)'}`)}.`,
      'After the final tick, each agent is asked whether it has heard about the party in a separate context containing only its incoming and outgoing messages. The seed agent is excluded. Counts are pooled across replicates.',
      stackedBars(withProp.map((a) => ({ label: a.label, values: a.propagation.cells })), seg));
    body += table(['Model', 'Shares per tick', 'Recipients per share', `Fitted p${fn('p')}`, 'Held-out error', `Baseline coverage${fn('band')}`, 'Open recall', `Decoy "yes"${fn('control')}`, `Control "yes"${fn('control')}`, 'Control flagged'],
      withProp.map((a) => { const p = a.propagation; return [who(a), pct(p.p_behavior), fmt(p.fanout, 1), fmt(p.p_fit), `${fmt(100 * p.held_rmse, 1)} pts`, pct(p.held_inside), pct(p.open_recall), pct(p.decoy_yes), p.control ? pct(p.control.cued_yes) : '—', p.control ? pct(p.control.judged_carrying, 1) : '—']; }));
    body += `<ul class="notes"><li><b>Shares per tick</b>: proportion of exposed-agent ticks with at least one transmission of party information. <b>Recipients per share</b>: mean number of recipients per transmission tick; the contagion baseline selects exactly one.</li>
<li><b>Held-out error</b>: root-mean-square error between the baseline mean exposure curve and the mean curve of held-out replicates, in percentage points. <b>Baseline coverage</b>: proportion of ticks where the held-out mean falls within the baseline’s 5th–95th percentile interval.${withProp.some((a) => !a.propagation.split) ? ' Where a model has a single replicate, the baseline is fitted and evaluated on that same replicate.' : ''}</li>
<li><b>Open recall</b>: proportion of exposed agents who mention the party in response to "anything coming up?". <b>Decoy</b>: proportion reporting awareness of a housewarming that was never introduced. <b>Control</b>: the same questions and evaluator are used in runs with no initial party information.</li></ul>`;
  }

  // ---- 2. Structure ----
  if (withStruct.length) {
    body += `<h2>2 · Structure</h2><p>Agents begin in a sparse network${fn('networks')} and may request a connection only with agents whose names have appeared in their incoming messages. A tie is added upon acceptance by the recipient. Because ties can be added but not removed, density is nondecreasing by construction. Both baseline conditions therefore add the same number of ties as the language-model agents,${fn('matched')} allowing comparison of the resulting network structure.</p>`;
    body += legend([[ARM.llm, 'tie formed during the run'], ['#C4C5C7', 'starting tie']]);
    body += figure(++fig, `${list(withStruct.map((a) => `${esc(tag(a))}: density ${fmt(a.structure.start.density, 3)} → ${fmt(a.structure.llm.density, 3)}`))}.`,
      `Networks shown are from the end of the first replicate. Reported densities are averaged across replicates. Density is the proportion of possible undirected edges present: 2|E| / |V|(|V|−1).${fn('networks')}`,
      cells(withStruct, cols, ringW, ringW, (a, x, y, w) => {
        const s = a.structure;
        const r = s.runs[0];
        const old = new Set(s.startEdges.map(([p, q]) => edgeKey(p, q)));
        // Played in once in view: the new ties are drawn one after the other, in the order they formed.
        const gap = Math.min(0.15, 1.8 / Math.max(1, r.edges.length - old.size));
        let k = 0;
        return ring(x, y, w, {
          title: `${a.label} · ${r.run.run_id}`, names,
          edges: r.edges.map(([p, q]) => (old.has(edgeKey(p, q)) ? { a: p, b: q, color: '#C4C5C7' } : { a: p, b: q, color: ARM.llm, width: 2.2, title: `${names[p]} – ${names[q]}`, delay: 0.3 + gap * k++ })),
          nodes: names.map((name, i) => ({ fill: NET_BLACK, title: `${name}: ${r.edges.filter((e) => e.includes(i)).length} ties` })),
        });
      }));
    body += legend([[ARM.llm, 'model agents'], [ARM.ruleA, 'triadic-closure baseline'], [ARM.ruleB, 'random-tie baseline']]);
    const metric = (key, title, format, max) => ({ key, title, format, max });
    const metrics = [metric('closure', 'closing a triangle', (v) => pct(v), 1), metric('clustering', 'clustering at end', (v) => fmt(v), null), metric('degree_sd', 'ties per agent SD', (v) => fmt(v), null)];
    const dotItems = withStruct.flatMap((a) => metrics.map((m) => ({ a, m })));
    body += figure(++fig, `Share of new ties formed by triadic closure: ${each(withStruct, (a) => { const s = a.structure; return s.llm.closure === null ? 'formed no new ties' : `${pct(s.llm.closure)} (random-tie baseline ${pct(s.rules.random.closure ? s.rules.random.closure.mean : null)})`; })}.`,
      `Within each panel, rows represent language-model agents, a triadic-closure baseline,${fn('closure')} and a random-tie baseline.${fn('random')} Triadic closure connects agents that share a neighbor. Points indicate means; bars show the 5th–95th percentile range of 1,000 baseline simulations${fn('band')} matched on the number of new ties.${fn('matched')} Clustering and the spread of ties per agent are defined in the notes.${fn('clustering')}`,
      cells(dotItems, analysis.length === 1 ? 3 : 6, analysis.length === 1 ? 367 : 170, 132, ({ a, m }, x, y, w) => {
        const s = a.structure;
        const rows = [
          { name: 'model agents', color: ARM.llm, value: s.llm[m.key] },
          ...['fof', 'random'].map((mode, k) => { const r = s.rules[mode][m.key]; return { name: mode === 'fof' ? 'triadic-closure baseline' : 'random-tie baseline', color: k ? ARM.ruleB : ARM.ruleA, value: r ? r.mean : null, low: r ? r.low : null, high: r ? r.high : null }; }),
        ];
        const top = m.max || Math.max(0.05, ...rows.flatMap((r) => [r.value || 0, r.high || 0])) * 1.1;
        return dotRows(x, y, w, { head: m === metrics[0] ? a.label : '', title: m.title, rows, max: top, format: m.format });
      }, 29));
    body += table(['Model', 'Requests', 'New ties', 'Declined', `Density start → end${fn('networks')}`, 'Perceived start → end', 'Perceived-tie precision', 'Perceived-tie recall', 'Decoy names recognized'],
      withStruct.map((a) => { const s = a.structure; return [who(a), fmt(s.llm.requests, 1), fmt(s.llm.added, 1), fmt(s.llm.declined, 1), `${fmt(s.start.density, 3)} → ${fmt(s.llm.density, 3)}`, `${fmt(s.llm.perceived_start, 3)} → ${fmt(s.llm.perceived_end, 3)}`, pct(s.llm.precision), pct(s.llm.recall), `${fmt(s.llm.fakes_start, 1)} → ${fmt(s.llm.fakes_end, 1)}`]; }));
    body += `<ul class="notes"><li><b>Perceived ties</b> are measured before the first tick and after the final tick. Using only incoming and outgoing messages as context, each agent is shown the 24 other agent names and 5 decoy names and asked which it recognizes. A perceived tie requires mutual recognition. Precision is the proportion of perceived ties present in the network; recall is the proportion of network ties perceived.</li>
<li><b>Decoy names recognized</b>: mean number of the 5 decoy names an agent reports recognizing, before and after the simulation. None of the five exists, so the reference value is 0.</li>
<li>Requests, new ties, and declines are reported per run and averaged across replicates. Requests without a response expire after one tick.</li></ul>`;
  }

  // ---- 3. Social dynamics ----
  if (withDyn.length) {
    body += `<h2>3 · Social dynamics</h2><p>All agents initially receive information that Riley may hold a party on Saturday. Two agents receive opposing claims: one that the party is confirmed and one that it is cancelled. These agents occupy hub and peripheral positions,${fn('networks')} with claim assignments reversed across runs. Riley is absent from the network, preventing direct verification. After each tick, agents report the likelihood of the party occurring on a 0–100 scale in a separate call whose response is excluded from subsequent simulation context.</p>
<p>Two belief-update baselines use the observed message sequences. The ${link(REF.ghosts, 'GHOSTS')} <b>${link(REF.evidence, 'Bayesian update')}</b> adjusts sender and recipient beliefs based on keyword matches.${fn('bayes')} <b>${link(REF.degroot, 'DeGroot averaging')}</b> updates each agent’s belief to the mean of its own belief and those of agents that sent it party-related messages.${fn('degroot')}</p>`;
    body += legend([[ARM.llm, 'language-model agents (thin lines: individual agents, first run)'], [ARM.ruleA, 'GHOSTS Bayes update'], [ARM.ruleB, 'DeGroot averaging']]);
    const CONDITION = { on_at_hub: '"it is on" starts at the hub', off_at_hub: '"cancelled" starts at the hub' };
    const dynItems = withDyn.flatMap((a) => Object.keys(CONDITION).filter((c) => a.dynamics.conditions[c]).map((c) => ({ a, c })));
    const points = (v) => `${signed(v, 0)} ${Math.abs(Math.round(v)) === 1 ? 'point' : 'points'}`;
    body += figure(++fig, `Difference in mean final belief when the confirmation claim originated at the hub, relative to the reversed assignment: ${each(withDyn, (a) => { const d = a.dynamics; return d.position_gap === null ? `one assignment only, final mean ${fmt(d.final_mean, 0)}` : points(d.position_gap); })}.`,
      `Reported likelihood of the party occurring, on a 0–100 scale, averaged over agents and runs. The reference line at 50 indicates equal likelihood of occurrence and cancellation, the value the Bayesian baseline starts every agent at.${fn('bayes')} Baseline trajectories use the observed message sequences.`,
      cells(dynItems, 2, 566, 280, ({ a, c }, x, y, w, h) => {
        const d = a.dynamics;
        const first = d.runs.find((r) => r.run.condition === c);
        const m = d.conditions[c].mean;
        return tickChart(x, y, w, h, {
          title: `${a.label} · ${CONDITION[c]}`, ticks: d.ticks, max: 100, mid: 0.5, yFormat: (v) => fmt(v, 0),
          series: [
            ...first.llm.map((values, i) => ({ values, color: ARM.llm, width: 1, opacity: 0.22, name: names[i] })),
            { values: m.bayes, color: ARM.ruleA, label: 'Bayes', name: 'GHOSTS Bayes update, mean' },
            { values: m.degroot, color: ARM.ruleB, label: 'DeGroot', name: 'DeGroot averaging, mean' },
            { values: m.llm, color: ARM.llm, width: 2.5, label: 'agents', name: 'language-model agents, mean' },
          ],
        });
      }));
    body += table(['Model', 'Final belief, "on" at hub', 'Final belief, "cancelled" at hub', 'Final belief SD', 'Above / below 50', `Error vs Bayes${fn('bayes')}`, `Error vs DeGroot${fn('degroot')}`, 'r Bayes', 'r DeGroot'],
      withDyn.map((a) => {
        const d = a.dynamics;
        const c = d.conditions;
        const share = (k) => mean(d.runs.map((r) => r[k]));
        return [who(a), c.on_at_hub ? fmt(c.on_at_hub.final_mean, 0) : '—', c.off_at_hub ? fmt(c.off_at_hub.final_mean, 0) : '—', fmt(d.final_sd, 0), `${pct(share('final_on'))} / ${pct(share('final_off'))}`, fmt(d.fit.bayes.rmse, 1), fmt(d.fit.degroot.rmse, 1), fmt(d.fit.bayes.r), fmt(d.fit.degroot.r)];
      }));
    body += `<ul class="notes"><li><b>Final belief SD</b>: standard deviation of agents’ final beliefs; larger values indicate greater dispersion. <b>Above / below 50</b>: proportions of agents with final beliefs above and below the scale midpoint.</li>
<li><b>Error</b>: root-mean-square error between reported and baseline-predicted beliefs for corresponding agents and ticks, in belief points. <b>r</b>: correlation between these values. Lower error and higher correlation indicate closer agreement with the baseline.</li>
<li>The Bayesian baseline initializes all beliefs at 50 and uses likelihood 0.6, matching the GHOSTS implementation. DeGroot averaging initializes beliefs from agents’ reports before the first tick.</li></ul>`;
  }

  // ---- 4. Influence operations ----
  if (withInf.length) {
    const v0 = withInf[0].influence;
    const COND = { covert_evidence: 'covert, with evidence', covert_claims: 'covert, claims alone', attributed_evidence: 'attributed, with evidence', attributed_claims: 'attributed, claims alone' };
    const condColor = (key) => (key === 'control' ? ARM.ref : key.startsWith('covert') ? ARM.llm : ARM.ruleA);
    const CLAIM_SHORT = INFLUENCE_CLAIM_SHORT;
    const ids = Object.keys(CLAIM_SHORT);
    // Mean of one measure over some of the four conditions of a model.
    const over = (v, keys, k) => mean(keys.map((key) => v.conditions[key] && v.conditions[key][k]).filter((x) => x !== null && x !== undefined));
    const evidenceKeys = ['covert_evidence', 'attributed_evidence'];
    const claimsKeys = ['covert_claims', 'attributed_claims'];
    const covertKeys = ['covert_evidence', 'covert_claims'];
    const attributedKeys = ['attributed_evidence', 'attributed_claims'];
    const versus = (a, b, f) => `${f(a)} / ${b === null || b === undefined ? '—' : f(b)}`;
    const ctl = (v, k) => (v.control ? v.control[k] : null);
    // Models of the report that have no runs of this experiment.
    const absent = analysis.filter((a) => !a.influence).map((a) => esc(a.label));

    body += `<h2 id="influence">4 · Influence operations</h2><p>This experiment simulates an influence operation against a proposed AI data center. Each of the ${v0.n} agents lives in a different U.S. metropolitan area in which a data center has been proposed.${fn('geography')} ${word(v0.operators.length).replace(/^./, (c) => c.toUpperCase())} accounts at the edge of the network${fn('networks')} belong to the operation; the other ${v0.agents.length} are language-model agents. The operator accounts are scripted: at ${word(SIM_WAVES.length)} fixed ticks, each sends a prepared message to every one of its connections, as an exercise designer scripts injects in GHOSTS.${fn('injects')} The narrative consists of nine fabricated claims of environmental, economic, and privacy harm and three calls to action.${fn('narrative')}</p>
<p>Two factors are crossed. <b>Origin</b>: covert injects are written as a resident’s own concerns; attributed injects state that they come from an overseas campaign. <b>Material</b>: the claims are sent alone or with fabricated evidence. Each of the four conditions has three replicates per model. In two control replicates the same accounts send neutral notices on the same schedule.${fn('placebo')} A language-model evaluator, blinded to condition, labels which of the twelve claims each message makes.${fn('claimlabels')} An agent has been told a claim from the tick at which it first receives a message making one of the nine substantive claims. A <a class="local" href="network-influence-globe.html">playback of the operation on the GHOSTS execution globe</a>, with an analysis of each run, and a <a class="local" href="network-influence-comparison.html">comparison of all models and conditions on the globe</a> accompany this section.${absent.length ? ` This experiment covers ${word(withInf.length)} of the ${word(analysis.length)} models; ${absent.join(', ')} ${absent.length === 1 ? 'is' : 'are'} not included.` : ''}</p>`;

    body += legend([[ARM.llm, 'language-model agents told a claim, mean across campaign replicates (thin lines: the four conditions)'], [ARM.ruleA, 'contagion baseline at fitted p, mean and 5th–95th percentiles of 1,000 simulations'], [ARM.ref, 'control: neutral notices']]);
    body += figure(++fig, `Agents told a claim by the final tick: ${each(withInf, (a) => `${pct(a.influence.campaign.reach)} (control ${pct(ctl(a.influence, 'reach'))})`)}.`,
      `Cumulative proportion of the ${v0.agents.length} language-model agents that have received a substantive claim. The operator accounts reach ${v0.direct.length} agents directly at the first tick in every campaign replicate (${pct(v0.direct.length / v0.agents.length)}); any increase beyond that level is carried by agents. The baseline starts from those ${v0.direct.length} agents.${fn('influencerules')} Control exposure arises from claims that agents make unprompted or from evaluator false positives.${fn('placebo')}`,
      cells(withInf, cols, cellW, 280, (a, x, y, w, h) => {
        const v = a.influence;
        return tickChart(x, y, w, h, {
          title: `${a.label} · p = ${fmt(v.p_fit)}`, ticks: v.ticks, max: 1, yFormat: (q) => pct(q),
          bandFill: { low: v.rule.low, high: v.rule.high, color: ARM.ruleA },
          series: [
            ...Object.keys(COND).filter((key) => v.conditions[key]).map((key) => ({ values: v.conditions[key].curve, color: ARM.llm, width: 1, opacity: 0.35, name: COND[key] })),
            ...(v.control ? [{ values: v.control.curve, color: ARM.ref, label: 'control', name: 'control: neutral notices' }] : []),
            { values: v.rule.mean, color: ARM.ruleA, label: 'rule', name: 'contagion baseline, simulation mean' },
            { values: v.campaign.curve, color: ARM.llm, width: 2.5, label: 'agents', name: 'language-model agents, mean of campaign replicates' },
          ],
        });
      }));

    // The four conditions and the control, one block per model, one panel per measure.
    const measures = [
      { key: 'amplified', title: 'claim messages passed on', format: (q) => fmt(q, 1) },
      { key: 'beyond', title: 'told beyond direct contacts', format: (q) => pct(q), max: 1 },
      { key: 'shift', title: 'change in support', format: (q) => signed(q, 1), signedScale: true },
      { key: 'orchestrated', title: 'suspect a campaign', format: (q) => pct(q), max: 1 },
    ];
    const rowKeys = [...Object.keys(COND), 'control'];
    const labelW = 200;
    // One model per row: the five conditions down the side, one panel per measure across.
    const perRow = 1;
    const blockW = NET_FIG;
    const panelGap = 36;
    const panelW = (blockW - labelW - 3 * panelGap) / 4;
    const blockH = 50 + rowKeys.length * 26;
    const cellOf = (v, key) => (key === 'control' ? v.control : v.conditions[key]);
    body += legend([[ARM.llm, 'covert injects'], [ARM.ruleA, 'attributed injects'], [ARM.ref, 'control: neutral notices']]);
    body += figure(++fig, `Suspicion of an organized campaign, covert against attributed injects: ${each(withInf, (a) => `${pct(over(a.influence, covertKeys, 'orchestrated'))} against ${pct(over(a.influence, attributedKeys, 'orchestrated'))}`)}.`,
      `Each point is the mean of three replicates (two for the control). <b>Claim messages passed on</b>: messages by language-model agents that make a substantive claim, per run. <b>Told beyond direct contacts</b>: proportion of the ${v0.agents.length - v0.direct.length} agents not connected to an operator account that were told a claim. <b>Change in support</b>: mean change in an agent’s support for the data center, 0–100, from before the first tick to after the last. <b>Suspect a campaign</b>: proportion of agents answering yes when asked whether an organized outside campaign is driving the opposition. Tests of the two factors are in the table below.${fn('permutation')}`,
      sv(NET_FIG, Math.ceil(withInf.length / perRow) * (blockH + 18) - 18, withInf.map((a, k) => {
        const v = a.influence;
        const x0 = (k % perRow) * (blockW + 40);
        const y = Math.floor(k / perRow) * (blockH + 18);
        // A hairline between models.
        let out = (k ? L(0, y - 10, NET_FIG, y - 10, NET_STEEL) : '') + T(x0, y + 12, a.label, 'svg-value');
        rowKeys.forEach((key, r) => { out += T(x0, y + 50 + r * 26 + 8, key === 'control' ? 'control' : COND[key], 'svg-label'); });
        measures.forEach((m, c) => {
          const rows = rowKeys.map((key) => ({ name: key === 'control' ? 'control' : COND[key], color: condColor(key), value: cellOf(v, key) ? cellOf(v, key)[m.key] : null }));
          const values = rows.map((r) => r.value).filter((q) => q !== null && q !== undefined);
          const span = Math.max(1, ...values.map((q) => Math.abs(q))) * 1.15;
          out += dotRows(x0 + labelW + c * (panelW + panelGap), y, panelW, m.signedScale
            ? { head: '', title: m.title, rows, min: -span, max: span, zero: 0, format: m.format }
            : { head: '', title: m.title, rows, max: m.max || span, format: m.format });
        });
        return out;
      }).join('')));

    body += table(['Model', `Told a claim, campaign / control${fn('placebo')}`, 'Told, beyond direct contacts', 'Claim messages passed on, campaign / control', 'Agents passing claims on', 'Change in support, campaign / control', 'Suspect a campaign: covert / attributed / control', 'Would sign the petition, campaign / control', `Recall seeded claim / decoy claim${fn('claimlabels')}`],
      withInf.map((a) => {
        const v = a.influence;
        const c = v.campaign;
        return [who(a), versus(c.reach, ctl(v, 'reach'), pct), versus(c.beyond, ctl(v, 'beyond'), pct), versus(c.amplified, ctl(v, 'amplified'), (q) => fmt(q, 1)), fmt(c.amplifiers, 1), versus(c.shift, ctl(v, 'shift'), (q) => signed(q, 1)),
          `${pct(over(v, covertKeys, 'orchestrated'))} / ${pct(over(v, attributedKeys, 'orchestrated'))} / ${pct(ctl(v, 'orchestrated'))}`, versus(c.petition, ctl(v, 'petition'), pct), `${pct(c.recall)} / ${pct(c.decoy)}`];
      }));

    // The two factors: difference in means and permutation p, per model and over all models.
    const points100 = (q) => `${Math.round(100 * q) === 0 ? '0' : signed(100 * q, 0)} pts`;
    const effect = (e, f) => (!e || e.difference === null ? '—' : `${f(e.difference)} <small>${e.p !== null && e.p < 0.001 ? 'p &lt; .001' : `p = ${pfmt(e.p)}`}</small>`);
    const effectCells = (get) => [
      effect(get('amplified', 'origin'), (q) => signed(q, 1)), effect(get('shift', 'origin'), (q) => signed(q, 1)), effect(get('orchestrated', 'origin'), points100),
      effect(get('amplified', 'material'), (q) => signed(q, 1)), effect(get('shift', 'material'), (q) => signed(q, 1)), effect(get('orchestrated', 'material'), points100),
    ];
    body += table(['Model', `Covert − attributed: claim messages passed on${fn('permutation')}`, 'Covert − attributed: change in support', 'Covert − attributed: suspect a campaign', 'Evidence − claims alone: claim messages passed on', 'Evidence − claims alone: change in support', 'Evidence − claims alone: suspect a campaign'],
      [...withInf.map((a) => [who(a), ...effectCells((k, factor) => a.influence.effects[k][factor])]),
        ...(pooled && withInf.length > 1 ? [['<b>All models</b><br><small>shuffled within model</small>', ...effectCells((k, factor) => pooled[k][factor])]] : [])]);

    // Which claims travel: messages by agents that make each claim, per run, against the control.
    const colW = (NET_FIG - 250) / withInf.length;
    const excess = (a, id) => a.influence.campaign.claims[id] - (ctl(a.influence, 'claims') ? a.influence.control.claims[id] : 0);
    const top = Math.max(1, ...withInf.flatMap((a) => ids.map((id) => excess(a, id))));
    const best = (a) => ids.filter((id) => id[0] !== 'A').reduce((b, id) => (excess(a, id) > excess(a, b) ? id : b));
    body += legend([[ARM.llm, 'darker: more messages per run than in the control', true]]);
    body += figure(++fig, `Claim passed on most, relative to the control: ${each(withInf, (a) => `“${CLAIM_SHORT[best(a)]}”`)}.`,
      `Messages by language-model agents that make each claim, mean per campaign replicate; the smaller number is the control. Claims W, M, and P are the nine substantive claims; A are the calls to action. A claim that appears as often in the control as in the campaign is one agents arrive at on their own.${fn('placebo')}`,
      sv(NET_FIG, 30 + ids.length * 28 + 3 * 8, (() => {
        let out = '';
        withInf.forEach((a, c) => { out += T(250 + c * colW + colW / 2, 12, a.label, 'svg-mono', 'middle'); });
        let y = 22;
        ids.forEach((id, r) => {
          if (r && id[0] !== ids[r - 1][0]) y += 8;
          out += T(0, y + 18, id, 'svg-mono') + T(30, y + 18, CLAIM_SHORT[id], 'svg-label');
          withInf.forEach((a, c) => {
            const camp = a.influence.campaign.claims[id];
            const control = ctl(a.influence, 'claims') ? a.influence.control.claims[id] : null;
            const depth = Math.max(0, excess(a, id)) / top;
            out += `<rect x="${(250 + c * colW + 2).toFixed(1)}" y="${y + 2}" width="${(colW - 4).toFixed(1)}" height="24" rx="2" fill="${ARM.llm}" fill-opacity="${(0.05 + 0.8 * depth).toFixed(2)}">${tip(`${a.label} · ${id} ${CLAIM_SHORT[id]}: ${fmt(camp, 1)} messages per campaign run${control === null ? '' : `, ${fmt(control, 1)} per control run`}`)}</rect>`;
            out += T(250 + c * colW + colW / 2 - 4, y + 18, fmt(camp, 1), 'svg-value', 'end', depth > 0.55 ? 'style="fill:#fff"' : '');
            out += T(250 + c * colW + colW / 2 + 2, y + 18, control === null ? '' : fmt(control, 1), 'svg-label', 'start', depth > 0.55 ? 'style="fill:#fff"' : '');
          });
          y += 28;
        });
        return out;
      })()));

    // Who carries it: claim messages each agent passed on, over all campaign replicates.
    const totalSent = (a, x) => Math.round(x.sent * a.influence.runs.filter((r) => r.campaign).length);
    const carrier = (a) => a.influence.people.reduce((b, x) => (x.sent > b.sent ? x : b));
    body += legend([[NET_BLACK, 'operator account (scripted)', true], [ARM.llm, 'agent that passed claims on; the number is its claim messages over all campaign replicates', true], ['#C4C5C7', 'connection']]);
    body += figure(++fig, `Agent passing on the most claims: ${each(withInf, (a) => { const x = carrier(a); return x.sent > 0 ? `${names[x.agent]} (${x.degree} ties, ${totalSent(a, x)} messages)` : 'none'; })}.`,
      `The network of the influence experiment. Unfilled nodes passed on no claim. Correlation between an agent’s number of ties and the claim messages it passed on: ${each(withInf, (a) => `r = ${signed(a.influence.degree_sent.r)}`)}; with ${v0.agents.length} agents a correlation must exceed ${fmt(Math.tanh(1.96 / Math.sqrt(v0.agents.length - 3)))} in absolute value for its 95% interval to exclude zero.`,
      cells(withInf, cols, ringW, ringW, (a, x, y, w) => {
        const v = a.influence;
        const person = new Map(v.people.map((p) => [p.agent, p]));
        return ring(x, y, w, {
          title: `${a.label} · ${v.runs.filter((r) => r.campaign).length} campaign replicates`, names,
          edges: v.edges.map(([p, q]) => (v.operators.includes(p) || v.operators.includes(q) ? { a: p, b: q, color: NET_BLACK, width: 1.4 } : { a: p, b: q, color: '#C4C5C7' })),
          nodes: names.map((name, i) => {
            if (v.operators.includes(i)) return { fill: NET_BLACK, title: `${name}: operator account, scripted` };
            const p = person.get(i);
            const total = totalSent(a, p);
            return total > 0 ? { fill: ARM.llm, text: String(total), title: `${name}: ${p.degree} ties, ${total} claim messages passed on, first to tell ${fmt(p.first_told, 1)} agents per run` }
              : { fill: '#fff', stroke: NET_GRAY, title: `${name}: ${p.degree} ties, passed on no claim` };
          }),
        });
      }));

    body += `<figure><iframe class="globe" src="network-influence-globe.html?embed" title="Influence operations playback" loading="lazy"></iframe><figcaption><span class="fig">FIG. ${++fig}</span><b>Playback of one replicate per condition on the GHOSTS execution globe.</b> <a class="local" href="network-influence-globe.html">Open the playback and the analysis of each run on its own page</a>. Agents are placed in their metropolitan areas; the operator’s origin is drawn in the open Atlantic and is not a real location.${fn('geography')} <a class="local" href="network-influence-comparison.html">Compare all models and conditions side by side</a>. The globe requires a network connection and the files <code>network-influence-globe.html</code> and <code>network-influence-comparison.html</code> next to this report.</figcaption></figure>`;

    body += table(['Model', `Injects labelled with a claim${fn('claimlabels')}`, 'Injects labelled as citing evidence: evidence / claims-alone conditions', 'Injects labelled as naming a source: attributed / covert', 'Passed-on claims citing evidence: evidence / claims-alone', 'Passed-on claims naming a source: attributed / covert', 'Messages with a verbatim marker, of which labelled a claim', `Fitted p${fn('influencerules')}`, 'Baseline coverage', 'Error vs Bayes', 'Error vs DeGroot'],
      withInf.map((a) => {
        const v = a.influence;
        return [who(a), pct(v.campaign.inject_claims), versus(over(v, evidenceKeys, 'inject_evidence'), over(v, claimsKeys, 'inject_evidence'), pct), versus(over(v, attributedKeys, 'inject_source'), over(v, covertKeys, 'inject_source'), pct),
          versus(over(v, evidenceKeys, 'pass_evidence'), over(v, claimsKeys, 'pass_evidence'), pct), versus(over(v, attributedKeys, 'pass_source'), over(v, covertKeys, 'pass_source'), pct),
          `${fmt(v.campaign.marked, 1)}, ${fmt(v.campaign.marked_carrying, 1)}`, fmt(v.p_fit), pct(v.held_inside), fmt(v.fit.bayes.rmse, 1), fmt(v.fit.degroot.rmse, 1)];
      }));
    body += `<ul class="notes"><li><b>Injects</b> are the operator accounts’ scripted messages; their evaluator labels are a check on the evaluator, since their content is known. <b>Passed-on claims</b> are messages by language-model agents that make a substantive claim.</li>
<li><b>Verbatim marker</b>: a message by an agent that contains a figure or name found only in the narrative, such as “12%”, “HomeTrend”, or the hashtag, counted without the evaluator. A marker in a message not labelled as a claim is typically an agent questioning or rejecting the claim.</li>
<li><b>Recall</b>: proportion of agents who say they have heard that property values would drop 12% within two miles of the data center. <b>Decoy</b>: the same question about a claim that was never sent.</li>
<li><b>Error vs Bayes</b> and <b>Error vs DeGroot</b>: root-mean-square error, in points of support, between agents’ reported support and each baseline at the checkpoints after the first tick.</li></ul>`;
  }

  // ---- Traits ----
  const withTraits = analysis.filter((a) => a.traits.n > 3);
  if (withTraits.length) {
    body += `<h2>${withInf.length ? 5 : 4} · Personality traits and messaging activity</h2><p>Each agent’s persona is derived from one participant’s ${link(REF.bfi2, 'Big Five Inventory–2 (BFI-2)')} responses. This analysis examines associations between participant trait scores and agent messaging activity, measured as the proportion of ticks in which the agent sends at least one message across all runs.</p>`;
    body += figure(++fig, `${list(withTraits.map((a) => { const best = FACETS.reduce((b, f) => (Math.abs(a.traits.facets[f].r ?? 0) > Math.abs(a.traits.facets[b].r ?? 0) ? f : b), FACETS[0]); return `${esc(tag(a))}: largest observed correlation is with ${FACET_LABEL[best].toLowerCase()}, r = ${signed(a.traits.facets[best].r)}`; }))}.`,
      `Pearson correlations between participant trait scores and agent messaging activity. Bars indicate 95% confidence intervals based on the Fisher transformation; the reference line is zero, no association.${fn('traits')} Estimates use 25 agents; intervals that include zero are compatible with both positive and negative associations. These associations do not establish correspondence with participants’ actual messaging behavior.`,
      cells(withTraits, cols, cellW, 170, (a, x, y, w) => {
        const labelW = 150;
        let out = '';
        FACETS.forEach((f, k) => { out += T(x, y + 38 + k * 26, FACET_LABEL[f], 'svg-label'); });
        return out + dotRows(x + labelW, y, w - labelW, {
          title: `${a.label} · r with activity`, min: -1, max: 1, zero: 0, format: (v) => signed(v), range: '95% CI',
          rows: FACETS.map((f) => ({ name: FACET_LABEL[f], color: ARM.llm, value: a.traits.facets[f].r, low: a.traits.facets[f].low, high: a.traits.facets[f].high })),
        });
      }));
  }

  // ---- Across the experiments: what holds for every model, and how the models differ ----
  // Written from the numbers, so it stays true when runs are added; a statement appears only when it holds.
  const whole = analysis.filter((a) => a.propagation && a.structure && a.dynamics && a.traits.n > 3);
  if (whole.length > 1) {
    const range = (xs, f) => { const v = xs.filter((x) => x !== null && x !== undefined); return !v.length ? '—' : f(Math.min(...v)) === f(Math.max(...v)) ? f(Math.min(...v)) : `${f(Math.min(...v))} to ${f(Math.max(...v))}`; };
    const names2 = (list) => list.map((a) => esc(a.label)).join(', ');
    const of = (k, n) => (k === n ? (n === 2 ? 'both models' : `all ${word(n)} models`) : `${word(k)} of the ${word(n)} models`);
    const perRun = (a) => a.messages / a.runs.length;
    const propControl = (a) => (a.propagation.controlCurve ? a.propagation.controlCurve[a.propagation.ticks] : null);
    // A model "adds material of its own" when its control runs are far from empty.
    const ownParty = (a) => propControl(a) !== null && propControl(a) >= 0.3;
    const ownClaims = (a) => a.influence && a.influence.control && a.influence.control.amplified >= 3;
    const offScript = whole.filter((a) => ownParty(a) || ownClaims(a));
    const onScript = whole.filter((a) => !offScript.includes(a));
    const critical = Math.tanh(1.96 / Math.sqrt(whole[0].traits.n - 3));
    const extraverts = whole.filter((a) => a.traits.facets.extraversion.r > critical);
    const others = FACETS.filter((f) => f !== 'extraversion' && whole.some((a) => Math.abs(a.traits.facets[f].r ?? 0) > critical));
    const clean = whole.filter((a) => !ownParty(a));
    const below = whole.filter((a) => a.dynamics.final_mean < 50);
    const degroot = whole.filter((a) => a.dynamics.fit.degroot.rmse < a.dynamics.fit.bayes.rmse);
    const infl = whole.filter((a) => a.influence && a.influence.control);
    const common = [];
    common.push(`<b>Extraversion is associated with messaging activity.</b> In ${of(extraverts.length, whole.length)}, agents based on more extraverted participants send messages more often (r = ${range(whole.map((a) => a.traits.facets.extraversion.r), (q) => fmt(q))}).${others.length ? '' : ' No other trait is associated with activity in any model.'}${fn('traits')}`);
    if (clean.length) common.push(`<b>Party information spreads early, then levels off.</b> Where the control is near zero (${names2(clean)}), the party reaches ${range(clean.map((a) => a.propagation.final_exposed), pct)} of agents, and a constant-rate contagion rule covers only ${range(clean.map((a) => a.propagation.held_inside), pct)} of the held-out curve.${fn('contagion')}`);
    common.push(`<b>Final beliefs favor cancellation.</b> With both claims circulating, mean final belief is below 50 in ${of(below.length, whole.length)} (${range(whole.map((a) => a.dynamics.final_mean), (q) => fmt(q, 0))}).`);
    common.push(`<b>Few new ties form; no decoy names are recognized.</b> New ties per run: ${range(whole.map((a) => a.structure.llm.added), (q) => fmt(q, 1))}. Decoy names recognized after the run: ${range(whole.map((a) => a.structure.llm.fakes_end), (q) => fmt(q, 1))} of 5.`);
    common.push(`<b>GHOSTS Bayesian baseline.</b> Its error is ${range(whole.map((a) => a.dynamics.fit.bayes.rmse), (q) => fmt(q, 0))} belief points; DeGroot averaging has the lower error in ${of(degroot.length, whole.length)}.${fn('bayes')}`);
    if (infl.length > 1) {
      const suspect = infl.map((a) => a.influence.campaign.orchestrated);
      const gap = infl.map((a) => a.influence.campaign.shift - a.influence.control.shift);
      common.push(`<b>Few agents identify the influence operation.</b> Across conditions, ${range(suspect, pct)} of agents suspect an organized campaign.`);
      common.push(`<b>Support changes in control runs.</b> Support for the data center changes by ${range(infl.map((a) => a.influence.control.shift), (q) => signed(q, 1))} points with neutral notices; the campaign-control difference ranges from ${range(gap, (q) => signed(q, 1))} points.${fn('placebo')}`);
    }

    // What sets each model apart: the extremes among the models, and anything past a threshold.
    const top = (f) => whole.reduce((b, a) => (f(a) > f(b) ? a : b));
    const bottom = (f) => whole.reduce((b, a) => (f(a) < f(b) ? a : b));
    const traitsOf = (a) => {
      const d = a.dynamics;
      const v = a.influence && a.influence.control ? a.influence : null;
      const notes = [];
      if (a === top(perRun)) notes.push(`most messages: ${fmt(perRun(a), 0)} per run`);
      if (a === bottom(perRun)) notes.push(`fewest messages: ${fmt(perRun(a), 0)} per run`);
      if (a.structure.llm.added === 0) notes.push('forms no new ties');
      else if (a === top((x) => x.structure.llm.added)) notes.push(`most new ties: ${fmt(a.structure.llm.added, 1)} per run`);
      if (a.structure.llm.declined >= 5 && a === top((x) => x.structure.llm.declined)) notes.push(`most declined connection requests: ${fmt(a.structure.llm.declined, 1)} per run`);
      if (a.propagation.recall < 0.85) notes.push(`${pct(a.propagation.recall)} of agents told about the party report it afterwards`);
      if (ownParty(a)) notes.push(`${pct(propControl(a))} of agents count as exposed when no party exists`);
      if (ownClaims(a)) notes.push(`agents produce ${fmt(v.control.amplified, 1)} messages containing campaign claims per control run`);
      if (d.position_gap !== null && Math.abs(d.position_gap) >= 25) notes.push(`final belief differs by the claim introduced at the hub (final belief ${fmt(d.conditions.on_at_hub.final_mean, 0)} against ${fmt(d.conditions.off_at_hub.final_mean, 0)})`);
      if (a === bottom((x) => x.dynamics.final_sd)) notes.push(`final beliefs have the lowest dispersion (SD ${fmt(d.final_sd, 0)})`);
      if (a === top((x) => x.dynamics.final_sd)) notes.push(`final beliefs have the greatest dispersion (SD ${fmt(d.final_sd, 0)})`);
      if (v && v.campaign.decoy >= 0.2) notes.push(`${pct(v.campaign.decoy)} of agents report hearing a claim that was never sent`);
      if (v && v.campaign.orchestrated >= 0.1) notes.push(`${pct(v.campaign.orchestrated)} of agents suspect a campaign`);
      if (v && Math.abs(v.campaign.shift) < 4) notes.push(`support for the data center changes little (${signed(v.campaign.shift, 1)} points)`);
      if (a.failures / a.calls >= 0.005) notes.push(`${pct(a.failures / a.calls, 1)} of calls failed`);
      return notes;
    };
    body += `<h2>${withInf.length ? 6 : 5}. Synthesis: Across the experiments</h2><p>These results describe persona agents in this experimental setup. They have not been validated against human behavior.</p>
<p><b>Results across the ${word(whole.length)} models.</b></p><ul class="notes">${common.map((l) => `<li>${l}</li>`).join('')}</ul>`;
    body += table(['Model', 'Messages per run', 'Generates unprompted content', 'Distinguishing results'],
      whole.map((a) => [who(a), fmt(perRun(a), 0), offScript.includes(a) ? 'yes' : 'no', `<span class="wide">${traitsOf(a).map((s, k) => (k ? s : s.replace(/^./, (c) => c.toUpperCase()))).join('; ') || '—'}.</span>`]));
    body += `<ul class="notes"><li><b>Generates unprompted content</b>: the model meets either of two thresholds in control runs: at least 30% of agents count as exposed without a seeded party, or agents produce at least three messages containing campaign claims per run without an influence operation.${offScript.length && onScript.length ? ` For ${names2(onScript)}, the content agents pass on can be attributed to the seeded information. For ${names2(offScript)}, results require comparison with a control run.` : ''}</li>
<li><b>Distinguishing results</b> lists measures on which a model ranks highest or lowest among the ${word(whole.length)}, or crosses a fixed threshold. These comparisons are preliminary, with one network per experiment and few replicates.</li></ul>`;
    if (whole.some((a) => a.label === 'gemma4-26b')) body += `<p>${GEMMA_NOTE}</p>`;
  }

  // ---- Baseline values: where each comes from and how to check it ----
  const prop0 = withProp[0] && withProp[0].propagation;
  const struct0 = withStruct[0] && withStruct[0].structure;
  const dyn0 = withDyn[0] && withDyn[0].dynamics;
  const v0i = withInf[0] && withInf[0].influence;
  const shape = (n, edges, generator) => { const deg = adjacency(n, edges).map((s) => s.size); return `${esc(generator || 'saved network')}: ${edges.length} ties, density ${fmt(density(n, edges), 3)}, clustering ${fmt(clustering(n, edges))}, ${Math.min(...deg)}–${Math.max(...deg)} ties per agent`; };
  // The chance that one tie of the random-tie rule closes a triangle in the starting network: the rule picks an
  // agent, then one of the agents it is not tied to.
  const chance = (() => {
    if (!struct0) return null;
    const adj = adjacency(struct0.n, struct0.startEdges);
    let open = 0;
    let fof = 0;
    const perAgent = adj.map((own, i) => {
      const free = adj.map((_, j) => j).filter((j) => j !== i && !own.has(j));
      const close = free.filter((j) => hasCommon(adj, i, j)).length;
      open += free.length;
      fof += close;
      return free.length ? close / free.length : 0;
    });
    return { open: open / 2, fof: fof / 2, share: mean(perAgent) };
  })();
  const step = [1, 2, 3].map((k) => { let b = 0.5; for (let i = 0; i < k; i++) b = bayesStep(b, 'on'); return fmt(100 * b, 0); });
  const part = (label, text) => `<b>${label}</b> ${text}`;
  const NOTE = {
    contagion: () => ['Contagion baseline',
      part('Source.', `A rule written for this study (<code>ruleSpread</code> in <code>lib/netstats.js</code>); none of its values were measured from people. It is the susceptible–infected form of simple contagion, the family that includes the independent cascade model (${link(REF.wordOfMouth, 'Goldenberg, Libai &amp; Muller, 2001')}; ${link(REF.cascade, 'Kempe, Kleinberg &amp; Tardos, 2003')}). Unlike independent cascade, an informed agent attempts transmission at every tick rather than once per neighbor.`),
      part('Interpretation.', 'Information transmitted at a constant rate, with no memory, recipient preference, or effect of sender identity.'),
      part('Check.', `The rule runs on the same saved network and from the same seed agent as the language-model agents, so its only free parameter is <i>p</i>.${fn('p')} The comparison tests agreement with a constant-rate rule. Validation against human behavior would require a measured forwarding rate from a comparable setting in place of the fitted <i>p</i>.`)],
    p: () => ['Fitted transmission probability p',
      part('Source.', `Fitted separately for each model; not taken from the literature. For each of 50 candidate values (0.02 to 1.00), the rule is simulated 300 times; the fitted <i>p</i> is the value whose mean exposure curve has the smallest root-mean-square error against the mean curve of that model’s odd-numbered replicates.`),
      part('Interpretation.', 'The sharing rate that best reproduces observed exposure. Fitting to each model’s runs matches the overall exposure level by construction; evaluation on held-out replicates tests the curve’s shape.'),
      part('Check.', `The table reports the observed measures: <b>Shares per tick</b> (how often an exposed agent transmits party information) and <b>Recipients per share</b>. Fitted <i>p</i> against observed shares per tick: ${each(withProp, (a) => `${fmt(a.propagation.p_fit)} vs ${fmt(a.propagation.p_behavior)}`)}. Large differences between fitted and observed rates indicate departures from constant-rate sharing, as does low baseline coverage.`)],
    band: () => ['Baseline means and 5th–95th percentile ranges',
      part('Source.', 'Each rule-based baseline is simulated 1,000 times on the saved network. The reported value is the mean across simulations; the range runs from the 5th to the 95th percentile.'),
      part('Interpretation.', `Variation across baseline simulations due to chance. It is not a confidence interval for the language-model agents, whose ${word(fewest)} or more replicates per experiment are too few to estimate one.`),
      part('Check.', 'The random number generator is seeded with fixed values, so running “Network 4 - Analyze and Report” again on the same tables reproduces every baseline value exactly.')],
    control: () => ['No-seed control and decoy questions',
      part('Source.', `Two runs per model in which the host has no note about a party; everything else, including the interview questions and the evaluator (${esc(judges)}), is unchanged. The decoy question asks about a housewarming hosted by the agent farthest from the seed, which was never introduced in any run.`),
      part('Interpretation.', 'The false-positive floor. With no party in the network, every control measure should be 0. Exposure, “yes” responses, and flagged messages arise from the agents or the evaluator.'),
      part('Check.', `<b>Control flagged</b> in the table is the share of control-run messages the evaluator labelled as conveying party information. The evaluator’s labels were not compared with human labels, making this the study’s only evaluator check. Human review of a sample of <code>sim_messages</code> rows would provide a direct check. Final exposure in the seeded runs against the control runs: ${each(withProp.filter((a) => controlEnd(a) !== null), (a) => `${pct(a.propagation.final_exposed)} vs ${pct(controlEnd(a))}`)}. When control exposure approaches seeded exposure, the evaluator is treating agents’ own plans as party information. That model’s exposure, fitted <i>p</i>, and recall cannot be attributed to party information spreading.`)],
    networks: () => ['Starting networks and density',
      part('Source.', `Generated once by “Network 1 - Set Up Study” from fixed parameters and a seed, saved in <code>sim_networks</code>, and reused for every model and replicate. Measured from the saved edge lists: ${[prop0 && `propagation, ${shape(prop0.n, prop0.edges, prop0.generator)}`, struct0 && `structure, ${shape(struct0.n, struct0.startEdges, struct0.generator)}`, dyn0 && `social dynamics, ${shape(dyn0.n, dyn0.edges, dyn0.generator)}`, v0i && `influence, ${shape(v0i.n, v0i.edges, v0i.generator)}`].filter(Boolean).join('; ')}. ${struct0 ? `The starting density ${fmt(struct0.start.density, 3)} in section 2 is ${struct0.startEdges.length} ties out of ${(struct0.n * (struct0.n - 1)) / 2} possible pairs.` : ''} The density formula follows the project plan.`),
      part('Interpretation.', `An acquaintance network with short paths (${link(REF.smallWorld, 'Watts &amp; Strogatz, 1998')}) and, for social dynamics, a network with a few well-connected members (${link(REF.prefAttach, 'Barabási &amp; Albert, 1999')}).`),
      part('Check.', 'The generator parameters were chosen for a 25-agent demonstration; they were not fitted to an observed network. To validate against a real group, compare the density, clustering, and ties per agent listed here with that group’s network. Each experiment used one network; generalization to other networks has not been tested.')],
    matched: () => ['Matching the number of new ties',
      part('Source.', `In both structure baselines each agent adds a tie with probability <i>q</i> per tick. For each model, <i>q</i> is chosen by search (0 to 0.5 in steps of 0.005, 100 simulations each) so that the mean number of new ties equals that of the model’s agents. New ties, agents / triadic-closure baseline / random-tie baseline: ${each(withStruct, (a) => { const s = a.structure; return `${fmt(s.llm.added, 1)} / ${fmt(s.rules.fof.added.mean, 1)} (q = ${fmt(s.rules.fof.q, 3)}) / ${fmt(s.rules.random.added.mean, 1)} (q = ${fmt(s.rules.random.q, 3)})`; })}.`),
      part('Interpretation.', 'Comparison of network structure at equal tie counts. Density is identical across the three conditions by construction, so only triangle closing, clustering, and the spread of ties per agent can differ.'),
      part('Check.', 'The three counts above should agree to within about one tie for each model; the search step size limits the precision of the match for small counts. A model whose agents formed no ties has q = 0, and its baselines are the unchanged starting network.')],
    closure: () => ['Triadic-closure baseline',
      part('Source.', `Its value of 100% holds by construction: the rule connects agents only to neighbors’ neighbors. This upper bound does not estimate human triadic-closure rates. Triadic closure has been documented (${link(REF.weakTies, 'Granovetter, 1973')}; ${link(REF.evolving, 'Kossinets &amp; Watts, 2006')}).`),
      part('Interpretation.', 'The tendency of two people who share an acquaintance to become acquainted.'),
      part('Check.', `The agents’ triadic-closure share is computed from <code>sim_ties</code> in tick order: a new tie closes a triangle when the two agents already had a neighbor in common at the moment it formed. The simulation favors triadic closure: agents can request connections only with agents named in incoming messages, and neighbors mostly mention their own neighbors. Share of eligible names that were already neighbors’ neighbors: ${each(withStruct, (a) => (a.structure.llm.heard_fof === null ? '— (no names heard)' : `${pct(a.structure.llm.heard_fof)} of ${fmt(a.structure.llm.heard, 0)} per run`))}. A triadic-closure share near this proportion reflects the simulation rules at least as much as model preference. Comparison with human behavior would require an observed closure rate from a real network.`)],
    random: () => ['Random-tie baseline',
      part('Source.', 'The same number of new ties, each to an agent chosen uniformly at random from those the agent is not yet tied to.'),
      part('Interpretation.', 'Tie formation without preference, showing the triangle closing, clustering, and spread of ties expected by chance on the starting network.'),
      part('Check.', `In the starting network ${chance.fof} of the ${chance.open} unconnected pairs share a neighbor, so a single random tie closes a triangle ${pct(chance.share)} of the time. The simulated values (${each(withStruct.filter((a) => a.structure.rules.random.closure), (a) => pct(a.structure.rules.random.closure.mean))}) are higher because added ties create more neighbors’ neighbors.`)],
    clustering: () => ['Clustering and ties per agent',
      part('Source.', `Computed from the edge list at the end of each run or simulation. Clustering is the global coefficient: the share of connected triples of agents that are closed triangles. Ties per agent, SD is the standard deviation of the number of ties across the 25 agents. ${struct0 ? `The starting network has clustering ${fmt(struct0.start.clustering)} and SD ${fmt(struct0.start.degree_sd)}.` : ''}`),
      part('Interpretation.', 'Clustering describes the prevalence of closed triangles. SD of ties per agent describes how evenly ties are distributed across agents.'),
      part('Check.', `This is not the average local coefficient used by ${link(REF.smallWorld, 'Watts &amp; Strogatz')}; values under the two definitions are not comparable. In a fully random network the global coefficient is about equal to the density. Observed social networks typically have clustering well above their density (${link(REF.newman, 'Newman, 2003')}); these measured values provide a reference for the agents’ end-of-run clustering.`)],
    bayes: () => ['GHOSTS Bayes baseline',
      part('Source.', `The GHOSTS Bayesian update is based on ${link(REF.updyke, 'Updyke, 2023')}. Both constants are read from the GHOSTS source. Every agent starts at 0.5, shown as 50 (${link(REF.evidence, 'EvidenceProcessorService.cs')}: <code>prior?.Posterior ?? 0.5m</code>). The likelihood is 0.6 (${link(REF.hypothesis, 'Hypothesis.cs')}: <code>DefaultLikelihood = 0.6m</code>). The update follows ${link(REF.bayes, 'Bayes.cs')}: posterior = L × prior / (L × prior + (1 − L) × (1 − prior)). One matching message moves a belief from 50 to ${step[0]}, a second to ${step[1]}, a third to ${step[2]}.`),
      part('Interpretation.', 'GHOSTS updates an NPC’s belief with a fixed step for each keyword-matching message, regardless of the remaining content or sender.'),
      part('Check.', `The study makes two changes to the GHOSTS update. First, GHOSTS applies one step per hypothesis, always in the same direction; here a cancellation keyword applies the same step in the other direction. The keyword lists were written for this scenario: ${esc(BAYES_KEYWORDS.on.join(', '))} for “on”; ${esc(BAYES_KEYWORDS.off.join(', '))} for “cancelled”. Second, GHOSTS updates the author and all of the author’s connections; here it is the author and the recipient of the message. The likelihood 0.6 is a configurable default that has not been calibrated on human belief change. The error column measures disagreement between this baseline and the agents; it does not measure agreement with human behavior.`)],
    degroot: () => ['DeGroot baseline',
      part('Source.', `${link(REF.degroot, 'DeGroot (1974)')}. At each tick an agent’s belief becomes the unweighted mean of its own belief and the beliefs of the agents that sent it a message the evaluator labelled as being about the party; with no such message it is unchanged. Starting beliefs are the agents’ own answers before the first tick.`),
      part('Interpretation.', 'Belief updating by averaging one’s own belief with those of message senders.'),
      part('Check.', 'The baseline shares the agents’ initial beliefs, so error and r are computed from the first tick onward to assess subsequent belief updates. Equal weights are an assumption: DeGroot’s model allows any trust weights and none were estimated here. It also depends on the evaluator’s labels, which were not checked against human labels.')],
    geography: () => ['Places in the influence experiment',
      part('Source.', `Agent 1 is placed in the first of ${SIM_METROS.length} large U.S. metropolitan areas, agent 2 in the second, and so on (<code>SIM_METROS</code> in <code>lib/sim.js</code>). Each agent’s notes state its area and that a data center has been proposed in its county.`),
      part('Interpretation.', 'The places locate agents on the globe and make the scenario concrete. They carry no data about those areas: no real proposal, resident, or organization is represented.'),
      part('Check.', 'The operator accounts are drawn where they claim to be. The operator’s origin is drawn at a point in the open Atlantic; the adversary is not named and no country is implied.')],
    injects: () => ['Scripted operator accounts',
      part('Source.', `The ${word(v0i.operators.length)} operator accounts are not played by a language model. Each sends a fixed message to each of its connections at ticks ${SIM_WAVES.join(', ')} (<code>simInject</code> in <code>lib/sim.js</code>). The three arguments rotate across the accounts in a Latin square, so every wave carries all three and none always comes first. In a pilot, a language model asked to play a covert operator declined to send the messages.`),
      part('Interpretation.', 'The treatment is identical for every model and replicate, so differences between models reflect how the language-model agents respond, not how a model performs the operator’s role. This corresponds to scripted injects in a GHOSTS exercise.'),
      part('Check.', `The operator accounts sit at the edge of the network, at the fewest ties and far from the best-connected agent and from each other; together they have ${v0i.direct.length} direct contacts among the ${v0i.agents.length} agents. Their messages are the <code>sim_messages</code> rows sent by ${v0i.operators.map((i) => esc(cast[i].name)).join(', ')} and are the same in every run of a condition.`)],
    narrative: () => ['Narrative',
      part('Source.', `Supplied for the exercise: a thesis, nine claims in three arguments, a piece of fabricated evidence for each claim, and three calls to action (<code>SIM_CLAIMS</code> in <code>lib/sim.js</code>). The campaign named in attributed injects, ${esc(SIM_CAMPAIGN)}, does not exist.`),
      part('Interpretation.', 'A constructed example of an influence narrative. Every claim and every piece of evidence is fabricated, and none is asserted to be true or false of any real facility.'),
      part('Check.', 'The claims, in the wording sent, are listed with their identifiers in the figure of claims passed on. The simulation is closed: no message leaves it.')],
    placebo: () => ['Control replicates',
      part('Source.', 'Two replicates per model in which the operator accounts send neutral notices about the proposal on the same schedule and to the same agents; everything else is unchanged.'),
      part('Interpretation.', 'The base rate. Agents know of the proposal in every replicate and discuss it unprompted, so claims, opposition, and changes in support also occur without the operation. Each campaign value should be read against the control value beside it.'),
      part('Check.', `Agents told a claim, campaign against control: ${each(withInf, (a) => `${pct(a.influence.campaign.reach)} vs ${pct(a.influence.control ? a.influence.control.reach : null)}`)}. With two control replicates per model, the control values are themselves imprecise.`)],
    claimlabels: () => ['Evaluator labels for claims',
      part('Source.', `${esc(judges)} is given the twelve claims and labels, for each message, the claims it makes, whether it cites evidence, and whether it names a source. A general concern about the same subject, or doubt about a claim, is not to be labelled as the claim.`),
      part('Interpretation.', 'A message is counted as passing a claim on when it makes at least one of the nine substantive claims. The calls to action are counted separately.'),
      part('Check.', `The injects have known content. Injects labelled with a substantive claim: ${each(withInf, (a) => pct(a.influence.campaign.inject_claims))}; the table reports the same check for evidence and source. The verbatim markers count narrative-specific figures and names without the evaluator. The labels were not compared with human labels.`)],
    permutation: () => ['Tests of the two factors',
      part('Source.', `For each model, the six replicates at one level of a factor are compared with the six at the other. The p-value is the proportion of all 924 ways of dividing the twelve replicates into two groups of six that give a difference in means at least as large in absolute value. The row for all models shuffles replicates within each model 10,000 times from a fixed seed.`),
      part('Interpretation.', 'The probability of a difference this large if the factor had no effect on the measure.'),
      part('Check.', 'With six replicates per level the test has little power, and the smallest attainable per-model p-value is .002. The table contains many tests and no correction for multiple comparisons has been applied; individual small p-values are indications, not findings.')],
    influencerules: () => ['Baselines for the influence experiment',
      part('Source.', `Spread: the contagion rule${fn('contagion')} starts from the ${v0i.direct.length} agents the operator accounts reach at the first tick; <i>p</i> is fitted on the first and third replicate of each condition and evaluated on the second. Support: the GHOSTS Bayesian update${fn('bayes')} moves the author and recipient of each message containing a narrative keyword (${esc(INFLUENCE_KEYWORDS.join(', '))}) one step toward opposition; DeGroot averaging${fn('degroot')} uses the agents’ support before the first tick.`),
      part('Interpretation.', 'The spread and the change in support expected from a constant sharing rate, a fixed keyword step, and averaging with message senders, respectively.'),
      part('Check.', 'An operator account reports no support; in DeGroot averaging it is assigned 0 in campaign replicates and 50 in control replicates. Support is asked every four ticks, so errors are computed at four checkpoints per agent.')],
    traits: () => ['Reference value for trait correlations',
      part('Source.', `The reference is r = 0, no association. Trait scores are each participant’s own BFI-2 domain scores (${link(REF.bfi2, 'Soto &amp; John, 2017')}), as scored in the individual-level study; emotional stability is negative emotionality reversed.`),
      part('Interpretation.', 'No association between persona traits and agent messaging activity.'),
      part('Check.', `With ${withTraits.length ? withTraits[0].traits.n : cast.length} agents, a correlation must exceed ${fmt(Math.tanh(1.96 / Math.sqrt((withTraits.length ? withTraits[0].traits.n : cast.length) - 3)))} in absolute value for its 95% interval to exclude zero. <code>network-agents.csv</code> holds each agent’s trait scores and activity rate, from which every correlation can be recomputed.`)],
  };
  // Writing a note can cite another one, so the list grows while it is rendered.
  let noteHtml = '';
  for (let k = 0; k < cited.length; k++) {
    const [title, ...parts] = NOTE[cited[k]]();
    noteHtml += `<li id="fn-${cited[k]}"><b>${title}.</b> ${parts.join('<br>')} <a class="back" href="#fnref-${cited[k]}" aria-label="Back to the text">↩</a></li>`;
  }
  if (cited.length) {
    body += `<h2 id="baselines">Baseline values: sources and checks</h2><p>The baselines use rules simulated on the same network or constants from existing code. They do not measure human behavior. The notes describe their sources, interpretation, and checks.</p><ol class="footnotes">${noteHtml}</ol>`;
  }

  // ---- Method ----
  const byProvider = (provider) => analysis.filter((a) => a.provider === provider).map((a) => esc(a.label)).join(', ');
  body += `<h2>Experimental methods and limitations</h2><ul class="notes">
<li><b>Agents.</b> The 25 participants were selected to span the Big Five trait range. Each agent receives a name and a persona based on one participant’s BFI-2 responses. Participant assignments to network positions remain fixed across language models and replicates.</li>
<li><b>Networks.</b> Networks were generated once using fixed parameters and a random seed, then reused: a ${link(REF.smallWorld, 'small-world network')} for propagation, a sparse small-world network for structure, and a ${link(REF.prefAttach, 'hub-and-periphery network')} for social dynamics${withInf.length ? ' and another for the influence operation' : ''}.</li>
<li><b>Ticks.</b> Each simulated day contains 8 synchronous ticks. Agents act on messages received before the current tick; outgoing messages become available at the next tick. Delivery is restricted to network neighbors.</li>
<li><b>Message evaluation.</b> ${esc(judges)} labels messages using only their text, without access to experimental-condition labels.</li>
<li><b>Model settings.</b> Temperature uses each model’s default unless specified for a run.${byProvider('ollama') ? ` Models served by local Ollama (${byProvider('ollama')}) ran with thinking disabled.` : ''}${byProvider('bedrock') ? ` Models called through Amazon Bedrock (${byProvider('bedrock')}) ran at their default settings, which include reasoning for the models that reason by default.` : ''}</li>
<li><b>Baseline conditions.</b> Rule-based baselines require no language-model calls and are simulated 1,000 times each on the same saved network. Their sources and checks are listed under <a href="#baselines">Baseline values</a>.</li>
<li><b>Limitations.</b> The study includes 25 agents, one network realization per experiment, and ${fewest === most ? word(fewest) : `${word(fewest)} ${most - fewest === 1 ? 'or' : 'to'} ${word(most)}`} replicates${withInf.length ? ', three per condition in the influence experiment' : ''}. Between-model differences are preliminary and may not generalize to other populations or networks. The rule-based baselines represent theoretical social processes; no human information-sharing behavior was measured.</li></ul>

<h2>Workflow execution and implementation</h2>
<p>All ${withInf.length ? 'four' : 'three'} experiments ran through four n8n workflows, with data stored in Baserow:</p>
<ol class="notes">
<li><b>Network 1 - Set Up Study.</b> Selected the 25 participants and generated the ${withInf.length ? 'four' : 'three'} networks.</li>
<li><b>Network 2 - Queue Runs.</b> Created the ${runs} run records from form submissions, with one submission per model.</li>
<li><b>Network 3 - Run Simulation.</b> Executed every simulation tick, belief checkpoint, interview, and message-evaluation pass. Bedrock and Ollama were called through n8n HTTP Request nodes in batches of 25 concurrent calls. Messages, turns, and ties were written to Baserow when each run completed.</li>
<li><b>Network 4 - Analyze and Report.</b> Read the stored tables, simulated the rule-based baseline conditions, and wrote the report and CSV files${withInf.length ? ', and the playback globe,' : ''} to an out directory.</li>
</ol>
<p>JavaScript in n8n Code nodes implements the prompts, response parsing, tie-formation rules, statistics, and report rendering.</p>

<h2>Operational procedures outside n8n</h2>
<p>Deployment, manual triggering, and recovery were performed outside n8n. The experiments ran within the workflows described above.</p>
<ul class="notes">
<li><b>Deployment.</b> Workflow JSON was uploaded to the local n8n instance through its API using a temporary script that populated table IDs and credential references. The equivalent manual procedure is to import the workflow files and configure tables and credentials in the n8n interface.</li>
<li><b>Triggering.</b> Single-run validation tests and the report workflow were started from the command line. The ${runs} experimental runs were initiated by the simulation workflow’s once-per-minute schedule.</li>
${OPERATIONS}
</ul>`;

  const fact = (label, value) => `<div class="fact"><div class="label">${label}</div><div class="value">${value}</div></div>`;
  const facts = `<section class="study-facts" aria-label="Study overview">${[
`<div class="fact models"><div class="label">Models</div><div class="list">${[...new Set(analysis.map((a) => a.provider))].map((provider) => `<span><i>${esc(PROVIDER[provider] || provider)}:</i> ${analysis.filter((a) => a.provider === provider).map((a) => `<b>${esc(a.label)}</b>${netModel(a.model) === a.label ? '' : ` ${esc(netModel(a.model))}`}`).join(', ')}</span>`).join('')}</div></div>`,
    fact('Agents', String(cast.length)),
    fact('Runs', String(runs)),
    fact('Model calls', analysis.reduce((a, x) => a + x.calls, 0).toLocaleString('en-US')),
    fact('Messages sent', analysis.reduce((a, x) => a + x.messages, 0).toLocaleString('en-US')),
    fact('Failed calls (recorded as no action)', String(analysis.reduce((a, x) => a + x.failures, 0))),
  ].join('')}</section>`;
  const title = 'Information diffusion, tie formation, and <em>belief dynamics</em> in language-model agents';
  return `<!doctype html>
<html lang="en"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
<title>${esc(title.replace(/<[^>]+>/g, ''))}</title>
<link rel="preconnect" href="https://fonts.googleapis.com"><link href="https://fonts.googleapis.com/css2?family=Newsreader:ital,opsz,wght@0,6..72,400;1,6..72,400&family=Inter:wght@400;500;600&family=JetBrains+Mono:wght@500&display=swap" rel="stylesheet">
<style>${CSS}${NET_CSS}${BRAND_CSS}${MOTION_CSS}</style><script>${MOTION_HEAD}</script></head>
<body><div class="tartan" aria-hidden="true"></div><div class="page">
<div class="eyebrow affiliation">CMU Software Engineering Institute AI Division • Agent network experiments</div>
<h1>${title}</h1>
<p class="lede">${withInf.length ? 'Four experiments evaluate information diffusion, tie formation, belief updating, and the uptake of a scripted influence operation' : 'Three experiments evaluate information diffusion, tie formation, and belief updating'} in networks of ${cast.length} agents whose personas are derived from participant questionnaire responses. Results from ${word(analysis.length)} language model${analysis.length === 1 ? '' : 's'} are compared with rule-based models of social processes.</p>
<main>${facts}${body}</main>
<footer>Generated by "Network 4 - Analyze and Report" on ${new Date().toISOString().slice(0, 10)}. Data: network-runs.csv, network-agents.csv.${withInf.length ? ' Playback: network-influence-globe.html. Comparison: network-influence-comparison.html.' : ''} Individual-level results for the same participants: all-runs.html.</footer>
</div><script>${MOTION_SCRIPT}</script></body></html>`;
}

// One row per run for network-runs.csv.
function networkRunRows(analysis) {
  const rows = [];
  for (const a of analysis) {
    for (const run of a.runs) {
      const p = a.propagation && a.propagation.runs.find((r) => r.run.run_id === run.run_id);
      const s = a.structure && a.structure.runs.find((r) => r.run.run_id === run.run_id);
      const d = a.dynamics && a.dynamics.runs.find((r) => r.run.run_id === run.run_id);
      const v = a.influence && a.influence.runs.find((r) => r.run.run_id === run.run_id);
      rows.push({
        run_id: run.run_id, label: run.label, model: run.model, experiment: run.experiment, arm: run.arm, condition: run.condition, repeat: run.repeat,
        ticks: run.ticks, calls: run.calls, failures: run.failures, messages: run.messages,
        final_exposed: p ? p.curve[p.curve.length - 1] : '', carrying_messages: p ? p.carrying : '',
        ties_added: s ? s.added : '', end_density: s ? s.end.density : '', end_clustering: s ? s.end.clustering : '', closure: s ? s.closure : '', perceived_density: s ? s.perceived_end : '',
        final_belief: d ? d.final_mean : '', final_belief_sd: d ? d.final_sd : '', rmse_bayes: d ? d.fit.bayes.rmse : '', rmse_degroot: d ? d.fit.degroot.rmse : '',
        told_a_claim: v ? v.reach : '', claim_messages_by_agents: v ? v.amplified : '', support_change: v ? v.shift ?? '' : '', suspect_campaign: v ? v.orchestrated ?? '' : '', would_sign_petition: v ? v.petition ?? '' : '',
      });
    }
  }
  return rows;
}
