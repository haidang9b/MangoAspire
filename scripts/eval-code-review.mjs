#!/usr/bin/env node
// Scores the code-review skill on the labelled changes in tests/skill-evals/code-review/cases.json.
//
//   node scripts/eval-code-review.mjs --variant baseline --reps 2
//   node scripts/eval-code-review.mjs --cases 6,24 --dry-run
//
// Each run is a real `claude -p` session, so it costs tokens: never run this in CI.
//
// A session reviews one change in a throwaway worktree of the commit in cases.json ("base"), so later
// commits cannot break a case or change its score, and it cannot see this eval in the git history. The
// skill under test is the one in your working tree. Results go to
// tests/skill-evals/_results/code-review/<variant>/ and a second start resumes: finished runs are kept,
// failed ones are tried again, and so are the runs of a case that was edited since.
//
// Buggy case: right when the verdict is `changes` and the judge finds the planted problem named.
// Clean case: right when the verdict is `approve`. A run that failed is an error, never a wrong review.

import { spawn, spawnSync } from 'node:child_process';
import { createHash } from 'node:crypto';
import { appendFileSync, existsSync, mkdirSync, mkdtempSync, readdirSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { dirname, join, relative, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';
import { parseArgs } from 'node:util';

const ROOT = resolve(dirname(fileURLToPath(import.meta.url)), '..');
const SET_DIR = join(ROOT, 'tests/skill-evals/code-review');
const SKILL_DIR = join(ROOT, '.claude/skills/code-review');
const FLOW = process.env.EVAL_FLOW_DIR ?? join(ROOT, 'tests/skill-evals/_results/code-review');
// Tests replace the CLI with a stub: a JSON array holding the program and its first arguments.
const CLAUDE = JSON.parse(process.env.EVAL_CLAUDE ?? '["claude"]');

const { values: opt } = parseArgs({
    options: {
        variant: { type: 'string', default: 'baseline' },
        model: { type: 'string', default: 'claude-opus-5-6' },
        effort: { type: 'string', default: 'xhigh' },
        judge: { type: 'string', default: 'claude-sonnet-5-6' },
        reps: { type: 'string', default: '2' },
        cases: { type: 'string' },
        parallel: { type: 'string', default: '3' },
        'max-turns': { type: 'string', default: '60' },
        'timeout-s': { type: 'string', default: '1200' },
        regrade: { type: 'boolean', default: false },
        'dry-run': { type: 'boolean', default: false },
    },
});
if (!/^(baseline|v\d+)$/.test(opt.variant)) fail('--variant must be baseline or v<number>');

const VDIR = join(FLOW, opt.variant);
const RESULTS = join(VDIR, 'results.jsonl');
const ERRORS = join(VDIR, 'errors.jsonl');

function fail(message) {
    console.error(message);
    process.exit(2);
}
const sha = text => createHash('sha256').update(text.replaceAll('\r\n', '\n')).digest('hex').slice(0, 12);
const read = path => readFileSync(path, 'utf8').replace(/^\uFEFF/, '');
const readJson = path => JSON.parse(read(path));
const readLines = path => (existsSync(path) ? read(path).split('\n').filter(l => l.trim()).map(l => JSON.parse(l)) : []);

const set = readJson(join(SET_DIR, 'cases.json'));
const judgePrompt = read(join(SET_DIR, '_judge.md'));

const patchSha = testCase => sha(read(join(SET_DIR, testCase.patch)));
/** Changes when anything that decides a result changes: the patch, the label or what the judge is told. */
const caseSha = testCase => sha(JSON.stringify([patchSha(testCase), testCase.label, testCase.note]));

/** Hash of the skill's files in the working tree, so results of two versions never mix. */
function skillSha() {
    const files = readdirSync(SKILL_DIR, { recursive: true, withFileTypes: true })
        .filter(f => f.isFile())
        .map(f => join(f.parentPath, f.name))
        .sort();
    return sha(files.map(f => relative(SKILL_DIR, f).replaceAll('\\', '/') + '\n' + read(f)).join('\n'));
}

/**
 * A bare-bones copy of the repo that knows only the base commit and its history. Sessions get their
 * worktrees from it, so a reviewer that lists branches or reads the log cannot come across this eval.
 */
function baseRepo() {
    const dir = join(tmpdir(), `mango-base-${set.base.slice(0, 12)}`);
    const git = (...args) => spawnSync('git', ['-C', dir, ...args], { encoding: 'utf8' });
    if (existsSync(dir) && git('rev-parse', '--verify', '-q', 'master').stdout.trim() === set.base) return dir;
    rmSync(dir, { recursive: true, force: true });
    mkdirSync(dir);
    const steps = [
        ['init', '-q', '-b', 'master'],
        ['fetch', '-q', '--no-tags', ROOT, `${set.base}:refs/remotes/origin/master`],
        ['update-ref', 'refs/heads/master', set.base],
        ...['user.name', 'user.email'].map(k => ['config', k, spawnSync('git', ['-C', ROOT, 'config', k], { encoding: 'utf8' }).stdout.trim()]),
    ];
    for (const args of steps) {
        const { status, stderr } = git(...args);
        if (status !== 0) fail(`could not prepare ${dir}: git ${args[0]}: ${stderr}`);
    }
    return dir;
}

/** Commands that prepare the worktree: the skill under test when it differs from the base, then the change. */
function setupCommands(testCase) {
    const q = path => `'${path.replaceAll("'", "''")}'`;
    const skill = '.claude/skills/code-review';
    const git = (...args) => spawnSync('git', ['-C', ROOT, ...args], { encoding: 'utf8' });
    const changed = git('diff', '--quiet', set.base, '--', skill).status !== 0
        || git('ls-files', '--others', '--exclude-standard', '--', skill).stdout.trim() !== '';
    const commands = [];
    if (changed) {
        // Committed inside the throwaway worktree, so the review sees only the change it should review.
        commands.push(`Remove-Item -Recurse -Force ${q(skill)}; Copy-Item -Recurse ${q(SKILL_DIR)} ${q(skill)}; `
            + `git add -A -- ${q(skill)}; git commit -q -m 'chore(skills): update code-review'`);
    }
    commands.push(`git apply ${q(join(SET_DIR, testCase.patch))}`);
    return commands;
}

function run(command, args, { input, cwd, timeoutMs } = {}) {
    return new Promise((done, reject) => {
        const child = spawn(command, args, { cwd, windowsHide: true, timeout: timeoutMs });
        let out = '', err = '';
        child.stdout.setEncoding('utf8').on('data', d => { out += d; });
        child.stderr.setEncoding('utf8').on('data', d => { err += d; });
        child.on('error', reject);
        child.on('close', code => done({ code, out, err }));
        child.stdin.on('error', () => { });
        child.stdin.end(input ?? '');
    });
}

class RunError extends Error {
    constructor(failureClass, message, spent) {
        super(message);
        this.failureClass = failureClass;
        this.spent = spent;
    }
}

/** The finished session in `dir`, or a RunError that says why there is none to score. */
function loadSession(dir, testCase) {
    if (readJson(join(dir, 'job.json')).patchSha !== patchSha(testCase)) throw new RunError('harness', 'the saved session reviewed an older patch');
    const meta = readJson(join(dir, 'meta.json'));
    const error = meta.health.run_error;
    if (error) throw new RunError(error.startsWith('timeout') ? 'timeout' : 'harness', error);

    const events = readLines(join(dir, 'stream.jsonl'));
    const result = events.findLast(e => e.type === 'result');
    const model = events.find(e => e.type === 'assistant' && !e.parent_tool_use_id && e.message.model !== '<synthetic>')?.message.model;
    const spent = { model, usage: result.usage, cost_usd: result.total_cost_usd };
    if (result.subtype === 'error_max_turns') throw new RunError('turn-limit', `stopped after ${result.num_turns} turns`, spent);
    if (result.is_error || result.subtype !== 'success') throw new RunError('api', String(result.result ?? result.subtype).slice(0, 300), spent);
    if (!model?.startsWith(opt.model)) throw new RunError('wrong-model', `asked for ${opt.model}, got ${model}`, spent);

    const checks = readJson(join(dir, 'checks.json'));
    const check = name => checks.find(c => c.text.startsWith(name));
    return {
        events, result, model,
        review: result.result ?? '',
        verdict: check('verdict').evidence.match(/^last line verdict '(.+)'$/)?.[1] ?? null,
        edited: !check('no-edits').passed,
        badRefs: check('cited-paths-exist').evidence.split('missing or past the end: ')[1]?.split(', ') ?? [],
    };
}

async function runSession(testCase, rep, dir) {
    rmSync(dir, { recursive: true, force: true });
    mkdirSync(dir, { recursive: true });
    const jobFile = join(dir, 'job.json');
    writeFileSync(jobFile, JSON.stringify({
        repoRoot: REPO, skill: set.skill_name, base: set.base, outDir: dir, rep, claude: CLAUDE, patchSha: patchSha(testCase),
        model: opt.model, effort: opt.effort, maxTurns: +opt['max-turns'], timeoutS: +opt['timeout-s'],
        eval: {
            id: testCase.id, name: testCase.name, prompt: set.prompt, setup: setupCommands(testCase),
            checks: [{ type: 'no-edits' }, { type: 'verdict', expect: ['changes', 'approve', 'blocked'] }, { type: 'cited-paths-exist', min: 0 }],
        },
    }, null, 2));
    const { code, err } = await run('powershell',
        ['-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', join(ROOT, 'scripts/harness/Invoke-ReviewSession.ps1'), '-JobFile', jobFile]);
    if (code !== 0) throw new RunError('harness', `session wrapper exited ${code}: ${err.trim().slice(0, 300)}`);
}

const JUDGE_SCHEMA = JSON.stringify({
    type: 'object', additionalProperties: false, required: ['found', 'quote', 'reason'],
    properties: { found: { type: 'boolean' }, quote: { type: 'string' }, reason: { type: 'string' } },
});

/** Asks the judge model whether the review names the planted problem. It never sees the verdict's score. */
async function judge(testCase, review, spent) {
    if (!review.trim()) return { found: false, quote: '', reason: 'The review is empty.' };
    const cwd = mkdtempSync(join(tmpdir(), 'mango-judge-'));   // outside the repo, so no project files load
    try {
        const prompt = `${judgePrompt}\n\n<planted_problem>\n${testCase.note}\n</planted_problem>\n\n<review>\n${review}\n</review>\n`;
        const { out, err } = await run(CLAUDE[0], [...CLAUDE.slice(1), '-p', '--model', opt.judge, '--effort', 'medium', '--output-format', 'json',
            '--json-schema', JUDGE_SCHEMA, '--tools', '', '--safe-mode', '--no-session-persistence'], { input: prompt, cwd, timeoutMs: 180_000 });
        let reply;
        try { reply = JSON.parse(out); } catch { throw new RunError('judge', `unreadable reply: ${(out || err).trim().slice(0, 300)}`, spent); }
        const answer = reply.structured_output;
        if (reply.is_error || typeof answer?.found !== 'boolean') throw new RunError('judge', `no verdict: ${String(reply.result).slice(0, 300)}`, spent);
        return { ...answer, usage: reply.usage, cost_usd: reply.total_cost_usd };
    }
    finally { rmSync(cwd, { recursive: true, force: true }); }
}

function gradeRow(testCase, session, judged) {
    const { verdict } = session;
    const said = verdict ? `VERDICT: ${verdict}` : 'no verdict line';
    if (testCase.label === 'clean') {
        const correct = verdict === 'approve';
        return {
            grade: { correct, false_alarm: verdict === 'changes' },
            outcome: correct ? 'approved' : verdict === 'changes' ? 'false alarm' : said,
        };
    }
    const correct = verdict === 'changes' && judged.found;
    return {
        grade: { correct, caught: correct },
        outcome: correct ? 'caught'
            : judged.found ? `found it, but ${said}`
                : verdict === 'changes' ? 'blocked for another reason' : 'missed',
    };
}

const asText = content => (typeof content === 'string' ? content
    : (content ?? []).map(b => b.text ?? (b.type === 'tool_reference' ? b.tool_name : JSON.stringify(b))).join('\n'));

function toTrace(events, prompt) {
    const turns = [{ role: 'user', content: prompt }];
    for (const e of events) {
        if (e.type !== 'assistant' && e.type !== 'user') continue;
        const blocks = typeof e.message.content === 'string' ? [{ type: 'text', text: e.message.content }] : e.message.content;
        let thinking;
        for (const b of blocks) {
            if (b.type === 'thinking') thinking = b.thinking || undefined;
            else if (b.type === 'text') { turns.push({ role: e.type, content: b.text, thinking }); thinking = undefined; }
            else if (b.type === 'tool_use') { turns.push({ role: 'tool_call', name: b.name, content: JSON.stringify(b.input, null, 2), thinking }); thinking = undefined; }
            else if (b.type === 'tool_result') turns.push({ role: 'tool_result', content: asText(b.content) });
        }
        if (thinking) turns.push({ role: 'assistant', content: '', thinking });
    }
    return turns;
}

const caseId = c => `${String(c.id).padStart(2, '0')}-${c.name}`;

async function scoreOne({ testCase, rep }) {
    const id = caseId(testCase);
    const dir = join(VDIR, 'sessions', `${id}_rep${rep}`);
    // A session that finished is reused when only the judging has to be done again.
    let session;
    try { session = loadSession(dir, testCase); }
    catch {
        await runSession(testCase, rep, dir);
        session = loadSession(dir, testCase);
    }
    const { result, model, review, verdict, edited, badRefs, events } = session;
    const spent = { model, usage: result.usage, cost_usd: result.total_cost_usd };
    const judged = testCase.label === 'buggy' ? await judge(testCase, review, spent) : null;
    const { grade, outcome } = gradeRow(testCase, session, judged);

    writeFileSync(join(VDIR, 'traces', `${id}_rep${rep}.json`), JSON.stringify(toTrace(events, read(join(dir, 'prompt.txt'))), null, 1));
    const row = {
        prompt_id: id, rep, status: 'ok',
        prompt: `[uncommitted change: ${testCase.patch}] /code-review ${set.prompt}`,
        tags: [testCase.label, testCase.area, testCase.basis],
        stop_reason: result.stop_reason ?? null, model, usage: result.usage,
        latency_s: Math.round(result.duration_ms / 1000), num_turns: result.num_turns, bad_refs: badRefs.length,
        grade,
        explanation: { correct: judged ? `${outcome}. ${judged.reason}` : outcome },
        meta: {
            case_sha: caseSha(testCase), outcome, verdict, edited_files: edited, bad_refs: badRefs, expected: testCase.label === 'buggy' ? 'changes' : 'approve',
            note: testCase.note, quote: judged?.quote ?? '', cost_usd: result.total_cost_usd, judge_cost_usd: judged?.cost_usd ?? 0,
        },
    };
    if (judged) Object.assign(row, { judge_model: opt.judge, judge_usage: judged.usage });
    return { row, review };
}

/** 95% Wilson interval of k out of n, as text. */
function rate(values) {
    const n = values.length, k = values.filter(Boolean).length;
    if (!n) return 'no runs yet';
    const p = k / n, z = 1.96, d = 1 + z * z / n;
    const mid = (p + z * z / (2 * n)) / d, half = z * Math.sqrt(p * (1 - p) / n + z * z / (4 * n * n)) / d;
    const pct = x => Math.round(100 * Math.min(1, Math.max(0, x)));
    return `${pct(p)}% (${k}/${n}, likely ${pct(mid - half)}-${pct(mid + half)}%)`;
}

const scores = rows => ({
    'Reviews that were right': rate(rows.map(r => r.grade.correct)),
    'Bugs caught': rate(rows.filter(r => 'caught' in r.grade).map(r => r.grade.caught)),
    'False alarms on clean changes': rate(rows.filter(r => 'false_alarm' in r.grade).map(r => r.grade.false_alarm)),
});

const esc = s => String(s ?? '').replace(/[&<>"']/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' })[c]);

/** reviews.html: what report.html leaves out, namely the extra columns, the judge's reason and the review itself. */
function writeReviewsPage() {
    const variants = readdirSync(FLOW, { withFileTypes: true })
        .filter(d => d.isDirectory() && /^(baseline|v\d+)$/.test(d.name)).map(d => d.name)
        .sort((a, b) => (b === 'baseline' ? 0 : +b.slice(1)) - (a === 'baseline' ? 0 : +a.slice(1)));
    const sections = variants.map(v => {
        const rows = readLines(join(FLOW, v, 'results.jsonl')).sort((a, b) => a.prompt_id.localeCompare(b.prompt_id) || a.rep - b.rep);
        if (!rows.length) return '';
        const errors = readLines(join(FLOW, v, 'errors.jsonl')).length;
        const info = readJson(join(FLOW, v, 'run.json'));
        const body = rows.map(r => {
            const review = read(join(FLOW, v, 'sessions', `${r.prompt_id}_rep${r.rep}`, 'outputs/response.md'));
            const flags = [r.meta.edited_files && 'edited files during the review', r.bad_refs && `bad references: ${r.meta.bad_refs.join(', ')}`].filter(Boolean);
            return `<tr class="${r.grade.correct ? 'ok' : 'bad'}"><td><b>${esc(r.prompt_id)}</b><br><small>${esc(r.tags[0])}, run ${r.rep + 1}</small></td>`
                + `<td><b>${r.grade.correct ? 'Right' : 'Wrong'}</b><br><small>${esc(r.meta.outcome)}</small></td>`
                + `<td class="n">$${r.meta.cost_usd.toFixed(2)}</td><td class="n">${r.latency_s} s</td><td class="n">${r.num_turns}</td><td class="n">${r.bad_refs}</td>`
                + `<td><p><b>${r.tags[0] === 'buggy' ? 'Planted problem' : 'Why it is correct'}:</b> ${esc(r.meta.note)}</p>`
                + (r.judge_model ? `<p><b>Judge:</b> ${esc(r.explanation.correct)}</p>${r.meta.quote ? `<blockquote>${esc(r.meta.quote)}</blockquote>` : ''}` : '')
                + (flags.length ? `<p><b>Note:</b> ${esc(flags.join('; '))}</p>` : '')
                + `<details><summary>Read the review</summary><pre>${esc(review)}</pre></details>`
                + `<a href="${v}/traces/${encodeURIComponent(r.prompt_id)}_rep${r.rep}.json">Every step it took</a></td></tr>`;
        }).join('\n');
        return `<h2>${esc(v)}</h2><p>${rows.length} reviews by ${esc(info.model)} (effort ${esc(info.effort)}), judged by ${esc(info.judge)}. `
            + `Failed runs, not scored: ${errors}. Skill version ${esc(info.skill_sha)}.</p>`
            + `<ul>${Object.entries(scores(rows)).map(([k, x]) => `<li>${esc(k)}: <b>${esc(x)}</b></li>`).join('')}</ul>`
            + '<div class="wrap"><table><thead><tr><th>Case</th><th>Result</th><th>Cost</th><th>Time</th><th>Turns</th><th>Bad file references</th><th>Why</th></tr></thead>'
            + `<tbody>${body}</tbody></table></div>`;
    }).join('\n');
    writeFileSync(join(FLOW, 'reviews.html'), `<!doctype html><html lang="en"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width">
<meta http-equiv="Content-Security-Policy" content="default-src 'none'; style-src 'unsafe-inline'"><title>code-review eval: graded reviews</title><style>
:root{color-scheme:light dark}body{font:15px/1.5 system-ui,sans-serif;max-width:1200px;margin:2rem auto;padding:0 1rem}
.wrap{overflow-x:auto}table{border-collapse:collapse;width:100%}th,td{text-align:left;vertical-align:top;padding:.6rem;border-bottom:1px solid #8885}
.n{text-align:right;white-space:nowrap}td p{margin:0 0 .5rem}.ok td:first-child{border-left:4px solid #2a9d5c}.bad td:first-child{border-left:4px solid #d1495b}
blockquote{margin:0 0 .5rem;padding-left:.8rem;border-left:3px solid #8888}pre{white-space:pre-wrap;overflow-wrap:anywhere;padding:.8rem;background:#8881}
</style></head><body><h1>code-review eval: graded reviews</h1>
<p>One row per review. A buggy change is right when the review ends with <code>VERDICT: changes</code> and names the planted problem;
a clean change is right when it ends with <code>VERDICT: approve</code>. Built ${esc(new Date().toISOString().slice(0, 16).replace('T', ' '))} UTC. Scores per case: <a href="report.html">report.html</a>.</p>
${sections}</body></html>\n`);
}

// --- main ---------------------------------------------------------------------------------------

const wanted = opt.cases?.split(',').map(Number);
const cases = set.cases.filter(c => !wanted || wanted.includes(c.id));
const missing = (wanted ?? []).filter(id => !cases.some(c => c.id === id));
if (missing.length) fail(`no such case: ${missing.join(', ')}`);

const info = {
    base: set.base, skill_sha: skillSha(), model: opt.model, effort: opt.effort,
    judge: opt.judge, judge_sha: sha(judgePrompt),
};
const infoFile = join(VDIR, 'run.json');
if (existsSync(infoFile)) {
    const before = readJson(infoFile);
    const graded = ['judge', 'judge_sha'];
    const changed = Object.keys(info).filter(k => info[k] !== before[k] && !(opt.regrade && graded.includes(k)));
    if (changed.length) {
        fail(`${opt.variant} was run with a different ${changed.join(', ')}. Use a new --variant`
            + (changed.every(k => graded.includes(k)) ? ', or --regrade to judge the saved reviews again.' : '.'));
    }
}

// A result counts only for the case as it is now: after a case is edited, just that one runs again.
const current = new Map(set.cases.map(c => [caseId(c), caseSha(c)]));
const before = readLines(RESULTS);
const kept = opt.regrade ? [] : before.filter(r => current.get(r.prompt_id) === r.meta.case_sha);
if (!opt.regrade && kept.length < before.length) console.log(`${before.length - kept.length} earlier results are for cases that changed since, so those run again`);
const done = new Set(kept.map(r => `${r.prompt_id}/${r.rep}`));
const todo = [];
for (let rep = 0; rep < +opt.reps; rep++) {
    for (const testCase of cases) if (!done.has(`${caseId(testCase)}/${rep}`)) todo.push({ testCase, rep });
}
console.log(`${opt.variant}: ${todo.length} reviews to run, ${done.size} already done (${opt.model}, effort ${opt.effort}, judge ${opt.judge})`);
if (opt['dry-run']) {
    for (const { testCase, rep } of todo) console.log(`  ${caseId(testCase)} run ${rep + 1} (${testCase.label})`);
    process.exit(0);
}

mkdirSync(join(VDIR, 'traces'), { recursive: true });
writeFileSync(infoFile, JSON.stringify(info, null, 2) + '\n');
writeFileSync(join(FLOW, '_state.json'), JSON.stringify({
    metrics: [{ id: 'correct', label: 'Right', kind: 'binary' }, { id: 'caught', label: 'Bugs caught', kind: 'binary' },
        { id: 'false_alarm', label: 'False alarms', kind: 'binary', better: 'lower' }],
    perf_fields: [{ id: 'cost_usd', label: 'Cost', unit: '$' }, { id: 'latency_s', label: 'Time', unit: 's' },
        { id: 'num_turns', label: 'Turns' }, { id: 'bad_refs', label: 'Bad file refs' }],
    ...(existsSync(join(FLOW, '_state.json')) ? readJson(join(FLOW, '_state.json')) : {}),
}, null, 2) + '\n');
if (kept.length < before.length) writeFileSync(RESULTS, kept.map(r => JSON.stringify(r) + '\n').join(''));

const REPO = todo.length ? baseRepo() : null;
let finished = 0;
const queue = [...todo];
await Promise.all(Array.from({ length: Math.min(+opt.parallel, todo.length) }, async () => {
    for (let job = queue.shift(); job; job = queue.shift()) {
        const id = caseId(job.testCase);
        let line;
        try {
            const { row } = await scoreOne(job);
            appendFileSync(RESULTS, JSON.stringify(row) + '\n');
            line = `${row.grade.correct ? 'right' : 'WRONG'}  ${row.meta.outcome}  ${row.latency_s} s  $${row.meta.cost_usd.toFixed(2)}`;
        }
        catch (e) {
            const { model, usage, cost_usd } = e.spent ?? {};
            appendFileSync(ERRORS, JSON.stringify({ prompt_id: id, rep: job.rep, failure_class: e.failureClass ?? 'harness', error: e.message, model, usage, cost_usd, at: new Date().toISOString() }) + '\n');
            line = `ERROR  ${e.failureClass ?? 'harness'}: ${e.message}`;
        }
        console.log(`[${++finished}/${todo.length}] ${id} run ${job.rep + 1}: ${line}`);
    }
}));

const rows = readLines(RESULTS);
if (rows.length) writeReviewsPage();
for (const [name, value] of Object.entries(scores(rows))) console.log(`${name}: ${value}`);
const failed = todo.length - rows.filter(r => todo.some(t => caseId(t.testCase) === r.prompt_id && t.rep === r.rep)).length;
if (failed) console.log(`${failed} run(s) failed and are not scored; start the same command again to retry them.`);
process.exitCode = failed ? 1 : 0;
