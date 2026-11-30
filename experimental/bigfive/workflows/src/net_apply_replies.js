// Fold the replies of this phase into the state and move on. A call the model answered with nothing usable
// gets two more tries before it counts as an agent staying quiet. A call the provider did not answer at all
// (service unavailable, throttled, timed out) says nothing about the model: it is asked again for up to
// MAX_ROUNDS rounds. A phase with nothing to ask (a judge with no messages) is skipped here.
// Output: the state, plus the progress fields for the sim_runs row.
// @include lib/graph.js
// @include lib/sim.js
const built = $('Build prompts').all();
const state = built[0].json.state;
const answers = $input.all().map((i) => i.json);
if (answers.length !== built.length) throw new Error(`${built.length} calls went out, ${answers.length} replies came back`);
// Ollama replies in message.content; Bedrock Converse in output.message.content, where only the text parts count.
const textOf = (a) => (a.message && typeof a.message.content === 'string' ? a.message.content : ((a.output && a.output.message && a.output.message.content) || []).map((part) => part.text || '').join(''));
const MAX_ROUNDS = 10;
const pending = state.pending;
if (!pending.empty) pending.empty = pending.replies.map(() => 0);
pending.tries++;
answers.forEach((a, k) => {
  const n = built[k].json.n;
  pending.replies[n] = textOf(a).trim();
  if (!pending.replies[n] && !a.error) pending.empty[n]++;
});
const { replies } = pending;
const failed = replies.filter((r) => !r).length;
// Which calls to ask again: no reply yet, the model has not come back empty three times, and rounds are left.
pending.again = replies.map((r, n) => !r && pending.empty[n] < 3 && pending.tries < MAX_ROUNDS);
// Every call failing is a broken model or credential, not agents staying quiet: stop instead of recording an empty run.
if (failed === replies.length) throw new Error(`Every model call of this phase failed: ${JSON.stringify(answers[0].error || answers[0]).slice(0, 400)}`);
if (!pending.again.some(Boolean)) {
  delete state.pending;
  simApply(state, replies);
  while (!simDone(state) && simPrompts(state).length === 0) simApply(state, []);
}
return [{
  json: {
    state, done: simDone(state), id: state.run.id, progress: simProgress(state), calls: state.calls, failures: state.failures, messages: state.messages.length,
    locked_at: new Date().toISOString().replace(/\.\d{3}Z$/, '+00:00'), locked_by: $execution.id,
  },
}];
