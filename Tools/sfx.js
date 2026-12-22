// Synthesizes the game's SFX as 16-bit mono WAVs. Usage: node sfx.js OUT_DIR
const fs = require('fs'), path = require('path');
const SR = 44100, TAU = Math.PI * 2;
let seed = 12345; const rnd = () => ((seed = (seed * 1664525 + 1013904223) >>> 0) / 4294967296) * 2 - 1;

const buf = s => new Float32Array(Math.ceil(s * SR));
const add = (dst, src, at = 0, g = 1) => { const o = Math.round(at * SR); for (let i = 0; i < src.length && o + i < dst.length; i++) dst[o + i] += src[i] * g; return dst; };
// attack fraction a, then a decay; shape > 1 = sharper tail
const E = (a, shape = 2) => (i, n) => { const t = i / n; return t < a ? t / a : Math.pow(1 - (t - a) / (1 - a), shape); };

// state-variable band/low/high-pass on white noise; cut(t) in Hz may sweep over t = 0..1
function noise(dur, mode, cut, q, e) {
  const out = buf(dur), n = out.length; let lp = 0, bp = 0;
  for (let i = 0; i < n; i++) {
    const f = 2 * Math.sin(Math.PI * Math.min(cut(i / n), SR / 6) / SR);
    lp += f * bp; const hp = rnd() - lp - bp / q; bp += f * hp;
    out[i] = (mode === 'lp' ? lp : mode === 'hp' ? hp : bp) * e(i, n);
  }
  return out;
}
function tone(dur, f, e) {
  const out = buf(dur), n = out.length; let ph = 0;
  for (let i = 0; i < n; i++) { ph += TAU * f(i / n) / SR; out[i] = Math.sin(ph) * e(i, n); }
  return out;
}
// inharmonic partials for metal: [freq, gain, decaySeconds]
function metal(dur, parts) {
  const out = buf(dur);
  for (const [f, g, d] of parts) for (let i = 0; i < out.length; i++) { const t = i / SR; out[i] += Math.sin(TAU * f * t) * g * Math.exp(-t / d) * Math.min(1, t * 2000); }
  return out;
}
const sweep = (a, b, k = 1) => t => a + (b - a) * Math.pow(t, k);
const bell = (a, b, c) => t => t < 0.4 ? a + (b - a) * (t / 0.4) : b + (c - b) * ((t - 0.4) / 0.6);
const sat = (x, d) => { for (let i = 0; i < x.length; i++) x[i] = Math.tanh(x[i] * d) / Math.tanh(d); return x; };
// cheap room: parallel feedback delays mixed under the dry sound
function room(x, mix, len) {
  const out = buf(x.length / SR + len); add(out, x);
  for (const [d, g] of [[0.029, 0.6], [0.037, 0.55], [0.043, 0.5], [0.053, 0.45]]) {
    const D = Math.round(d * SR), y = new Float32Array(out.length);
    for (let i = 0; i < y.length; i++) y[i] = (i < x.length ? x[i] : 0) + (i >= D ? y[i - D] * g : 0);
    for (let i = 0; i < out.length; i++) out[i] += y[i] * mix * 0.25;
  }
  return out;
}

const S = {};
// blade whooshes: band-passed noise riding a cutoff that sweeps up and back down
S.swing = () => noise(0.24, 'bp', bell(700, 3200, 1400), 1.6, E(0.45, 2.2));
S.swing_heavy = () => add(noise(0.42, 'bp', bell(350, 2200, 700), 1.3, E(0.5, 2)), tone(0.42, sweep(90, 55), E(0.5, 2)), 0, 0.15);
// flesh hit: crack + thump + wet body
S.hit = () => { const o = buf(0.28);
  add(o, noise(0.02, 'hp', () => 2500, 0.7, E(0.05, 3)), 0, 0.9);
  add(o, tone(0.16, sweep(160, 55, 0.5), E(0.02, 3)), 0, 0.8);
  add(o, noise(0.22, 'lp', sweep(2200, 300), 0.8, E(0.03, 2.5)), 0.005, 0.6);
  return sat(o, 2); };
S.hit_heavy = () => { const o = buf(0.5);
  add(o, noise(0.03, 'hp', () => 2000, 0.7, E(0.05, 3)), 0, 1);
  add(o, tone(0.32, sweep(120, 38, 0.5), E(0.01, 2.5)), 0, 1);
  add(o, noise(0.4, 'lp', sweep(3000, 200), 0.9, E(0.02, 2)), 0.004, 0.7);
  return room(sat(o, 3), 0.3, 0.4); };
// blade-mode cut: a fast air rip, then a bright "shing" of metal partials
S.slice = () => { const o = buf(0.9);
  add(o, noise(0.09, 'hp', sweep(3000, 7000), 0.9, E(0.6, 2)), 0, 0.5);
  add(o, metal(0.85, [[2310, 0.35, 0.25], [3470, 0.3, 0.18], [5180, 0.25, 0.12], [7930, 0.15, 0.07], [2330, 0.3, 0.3]]), 0.06, 0.7);
  return room(o, 0.3, 0.5); };
S.sever = () => add(add(S.slice(), S.hit_heavy(), 0.03, 0.9), noise(0.5, 'lp', sweep(1500, 200), 0.8, E(0.05, 1.5)), 0.08, 0.5);
// parry: blade-on-blade clang, close partials beat against each other
S.parry = () => { const o = buf(1.3);
  add(o, noise(0.015, 'hp', () => 4000, 0.7, E(0.05, 3)), 0, 1);
  add(o, metal(1.25, [[612, 0.5, 0.5], [618, 0.4, 0.45], [1431, 0.4, 0.35], [2197, 0.35, 0.25], [3105, 0.25, 0.15], [4560, 0.2, 0.08]]), 0, 0.8);
  return room(sat(o, 1.5), 0.35, 0.7); };
S.dodge = () => noise(0.2, 'bp', bell(500, 2600, 900), 0.9, E(0.3, 2.5));
S.slam = () => { const o = buf(0.9);
  add(o, noise(0.04, 'bp', () => 1800, 0.6, E(0.03, 3)), 0, 1);
  add(o, tone(0.7, sweep(85, 30, 0.4), E(0.005, 2)), 0, 1.2);
  add(o, noise(0.85, 'lp', sweep(900, 80), 0.7, E(0.02, 1.6)), 0, 0.8);
  return room(sat(o, 2.5), 0.3, 0.5); };
// the player got hit: duller, lower, crunchier than our own hits
S.hurt = () => { const o = buf(0.35);
  add(o, tone(0.25, sweep(110, 40, 0.5), E(0.01, 2)), 0, 1);
  add(o, noise(0.3, 'lp', sweep(1200, 150), 1.2, E(0.02, 2)), 0, 0.9);
  return sat(o, 4); };
S.stagger = () => add(add(buf(0.9), S.hit_heavy(), 0, 0.8), metal(0.6, [[310, 0.4, 0.3], [737, 0.3, 0.2], [1290, 0.2, 0.1]]), 0.02, 0.5);
S.death = () => { const o = buf(1.2);
  add(o, S.hit_heavy(), 0, 1);
  add(o, noise(1.1, 'lp', sweep(700, 60), 0.6, E(0.05, 1.3)), 0.05, 0.9);
  add(o, tone(1.0, sweep(70, 28), E(0.02, 1.5)), 0, 0.8);
  return room(o, 0.35, 0.8); };
// blade mode on: time drops (falling tone + whomp); off: time snaps back (rising)
S.focus_enter = () => { const o = buf(0.9);
  add(o, tone(0.85, sweep(900, 90, 0.4), E(0.05, 1.5)), 0, 0.5);
  add(o, noise(0.85, 'bp', sweep(4000, 150, 0.5), 2, E(0.03, 1.5)), 0, 0.8);
  return room(o, 0.4, 0.8); };
S.focus_exit = () => add(tone(0.35, sweep(120, 900, 2), E(0.85, 1)), noise(0.35, 'bp', sweep(200, 4000, 2), 2, E(0.85, 1)), 0, 0.8);
// (new sounds go below: the noise seed runs in order, so appending keeps the ones above unchanged)
// footsteps: four takes of a soft heel thud + a gritty scuff, each a little different
[[90, 1400, 0.07], [80, 1100, 0.09], [100, 1700, 0.06], [85, 1250, 0.08]].forEach(([f, c, d], k) => S['step_' + (k + 1)] = () => {
  const o = buf(0.16);
  add(o, tone(0.07, sweep(f, f * 0.6), E(0.03, 3)), 0, 0.7);
  add(o, noise(d, 'lp', sweep(c, c * 0.3), 0.9, E(0.08, 2.5)), 0.004, 0.8);
  add(o, noise(0.05, 'bp', () => c * 2.2, 1.5, E(0.1, 3)), 0.02, 0.25);   // grit
  return o; });
// jump: push-off scuff + cloth swish rising
S.jump = () => { const o = buf(0.3);
  add(o, noise(0.05, 'lp', sweep(1600, 400), 0.9, E(0.05, 2.5)), 0, 0.8);
  add(o, tone(0.06, sweep(110, 70), E(0.02, 3)), 0, 0.5);
  add(o, noise(0.25, 'bp', sweep(500, 2400, 0.7), 1.2, E(0.3, 2)), 0.02, 0.6);
  return o; };
// air jump: a flip, the coat flutters (amplitude wobble) through an airy whoosh
S.jump_air = () => { const o = noise(0.34, 'bp', bell(600, 2800, 900), 1.4, E(0.35, 1.8));
  for (let i = 0; i < o.length; i++) o[i] *= 0.65 + 0.35 * Math.sin(TAU * 22 * i / SR);
  return o; };
// landing: a heavier thud and a spray of gravel
S.land = () => { const o = buf(0.35);
  add(o, tone(0.18, sweep(75, 38, 0.5), E(0.01, 2.5)), 0, 1);
  add(o, noise(0.25, 'lp', sweep(1800, 200), 0.8, E(0.02, 2.2)), 0, 0.9);
  add(o, noise(0.12, 'bp', () => 3200, 1.2, E(0.1, 2.5)), 0.015, 0.25);
  return sat(o, 1.8); };

// a wet droplet: a short bubbly blip falling in pitch plus a tick of splash
const plip = (f, g) => add(add(buf(0.06), tone(0.04, sweep(f, f * 0.45), E(0.05, 2.5)), 0, 0.5 * g), noise(0.025, 'bp', () => f * 3, 1.2, E(0.05, 3)), 0, 0.6 * g);
// blood splatter: a wet squish, then droplets raining down; three takes
// the old take still runs first only to advance the shared noise seed, so every sound after it stays the same
const oldBlood = (c, drops) => { const o = buf(0.5);
  add(o, noise(0.16, 'lp', sweep(c, 350), 1.4, E(0.04, 1.8)), 0, 0.9);
  add(o, noise(0.1, 'bp', sweep(1400, 600), 3, E(0.02, 2)), 0.005, 0.4);
  for (let d = 0; d < drops; d++) add(o, plip(700 + rnd() * 900, 0.4 + Math.abs(rnd()) * 0.6), 0.05 + Math.abs(rnd()) * 0.35);
  return o; };
// liquid is bubbles: each one rings as a sine whose pitch RISES as it closes (a falling blip reads as a laser, not water);
// small bubbles are high and die fast. Own RNG so this block never shifts the shared seed.
let wseed = 4242; const wr = () => (wseed = (wseed * 1664525 + 1013904223) >>> 0) / 4294967296;
function bubble(f, g) {
  const d = Math.min(0.03, 14 / f), o = buf(d * 5); let ph = 0;
  for (let i = 0; i < o.length; i++) { const t = i / SR; ph += TAU * f * (1 + 0.6 * Math.min(1, t / (d * 3))) / SR; o[i] = Math.sin(ph) * g * Math.exp(-t / d) * Math.min(1, t * 4000); }
  return o;
}
// lowpassed noise whose level wobbles at random: the slosh of a thick liquid
function slosh(dur, cut, g) {
  const x = noise(dur, 'lp', cut, 0.9, E(0.05, 1.6)); let m = 0.5, target = 0.5;
  for (let i = 0; i < x.length; i++) { if (i % 300 === 0) target = 0.15 + wr() * 0.85; m += (target - m) * 0.02; x[i] *= m * g; }
  return x;
}
// blood: a wet slap, a gush of sloshing liquid full of bubbles that thins out, then a few drips; three takes
[[2600, 7, 38], [2200, 9, 30], [3000, 6, 46]].forEach(([c, drops, n], k) => S['blood_' + (k + 1)] = () => {
  oldBlood(c, drops); const keep = seed;   // noise() below draws from the shared seed: put it back after
  const o = buf(0.7);
  add(o, noise(0.05, 'lp', sweep(c, 500), 1.2, E(0.03, 2.2)), 0, 0.7);          // slap
  add(o, slosh(0.32, sweep(1800, 380, 0.7), 1), 0.01, 0.75);                    // gush
  for (let b = 0; b < n; b++) {                                                 // bubbles, densest at the start
    const t = 0.005 + Math.pow(wr(), 1.8) * 0.33, f = 450 * Math.pow(6, wr());
    add(o, bubble(f, 0.15 + wr() * 0.35), t);
  }
  for (let d = 0; d < 3 + k; d++) {                                             // drips falling back
    const t = 0.3 + wr() * 0.3, f = 900 + wr() * 1400;
    add(o, bubble(f, 0.35 + wr() * 0.2), t);
    add(o, noise(0.012, 'bp', () => f * 2.5, 1.5, E(0.05, 3)), t, 0.25);
  }
  seed = keep;
  return sat(o, 1.3); });
// a severed piece hitting the ground: a fleshy thump + a wet slap + a few drips; three takes
[[120, 900], [100, 750], [140, 1100]].forEach(([f, c], k) => S['piece_' + (k + 1)] = () => {
  const o = buf(0.4);
  add(o, tone(0.12, sweep(f, f * 0.5, 0.5), E(0.01, 2.5)), 0, 1);
  add(o, noise(0.09, 'bp', sweep(c, c * 0.4), 0.8, E(0.02, 2.2)), 0, 0.9);
  add(o, noise(0.2, 'lp', sweep(1600, 250), 0.9, E(0.03, 2)), 0.004, 0.5);
  for (let d = 0; d < 3; d++) add(o, plip(600 + rnd() * 700, 0.35), 0.06 + Math.abs(rnd()) * 0.25);
  return sat(o, 1.6); });

// boss air-thruster dash: a valve clack, then a hard blast of compressed air that hisses away
S.dash_air = () => { const o = buf(0.55);
  add(o, noise(0.012, 'hp', () => 3000, 0.7, E(0.05, 3)), 0, 0.8);                      // valve clack
  add(o, tone(0.12, sweep(140, 55, 0.5), E(0.01, 2.5)), 0, 0.7);                         // body kick
  add(o, noise(0.5, 'hp', sweep(1800, 5000, 0.6), 0.8, E(0.02, 1.4)), 0.005, 0.9);       // the hiss
  add(o, noise(0.3, 'lp', sweep(2400, 300), 0.9, E(0.02, 2)), 0.005, 0.6);               // the whump of air
  return sat(o, 1.5); };
// Gatling spin-up: a motor whine climbing in pitch over barrels ratcheting faster and faster
S.gatling_spin = () => { const d = 0.95, o = buf(d), n = o.length; let ph = 0;
  add(o, tone(d, sweep(70, 520, 0.7), E(0.15, 0.3)), 0, 0.35);
  add(o, tone(d, sweep(140, 1040, 0.7), E(0.15, 0.3)), 0, 0.15);
  add(o, noise(d, 'bp', sweep(400, 2800, 0.8), 3, E(0.2, 0.3)), 0, 0.3);
  for (let i = 0; i < n; i++) { const t = i / n; ph += (6 + 44 * t * t) / SR;          // clicks 6 -> 50 per second
    if (ph >= 1) { ph -= 1; add(o, noise(0.008, 'hp', () => 3500, 0.7, E(0.05, 3)), i / SR, 0.35 + 0.35 * t); } }
  return o; };
// one Gatling round: a sharp crack, a short low punch, the bolt's metal tick
S.gatling_shot = () => { const o = buf(0.12);
  add(o, noise(0.015, 'hp', () => 2200, 0.7, E(0.03, 3)), 0, 1);
  add(o, tone(0.07, sweep(180, 70, 0.5), E(0.01, 3)), 0, 0.8);
  add(o, noise(0.1, 'lp', sweep(3500, 400), 0.8, E(0.02, 3)), 0.002, 0.5);
  add(o, metal(0.06, [[2900, 0.3, 0.02], [4300, 0.2, 0.015]]), 0.004, 0.4);
  return sat(o, 2.5); };
// falling from the sky: a roar of wind rushing past, swelling louder and higher, with a whistle on top
S.fall_wind = () => { const d = 2.2, o = buf(d), n = o.length;
  const swell = (i, n) => Math.min(1, i / (0.15 * SR)) * (0.25 + 0.75 * Math.pow(i / n, 1.5));   // fade in, then grows to impact
  add(o, noise(d, 'lp', sweep(250, 900, 1.5), 0.8, swell), 0, 1);           // the roar
  add(o, noise(d, 'bp', sweep(700, 2600, 1.5), 4, swell), 0, 0.7);          // rushing air
  add(o, noise(d, 'bp', sweep(1300, 3400, 1.3), 18, swell), 0, 0.5);        // the whistle: a narrow band riding up
  for (let i = 0; i < n; i++) o[i] *= 0.85 + 0.15 * Math.sin(TAU * 5.5 * i / SR + Math.sin(TAU * 0.7 * i / SR) * 3);   // buffeting
  return o; };
// robot theme (appended: the shared seed stays the same for every sound above)
// armour struck: a hard tick, a ring of thick-plate partials, a dull body thump
S.metal_hit = () => { const o = buf(0.5);
  add(o, noise(0.01, 'hp', () => 3500, 0.7, E(0.05, 3)), 0, 1);
  add(o, metal(0.45, [[420, 0.5, 0.18], [1130, 0.4, 0.12], [1870, 0.3, 0.08], [2950, 0.2, 0.05], [433, 0.3, 0.2]]), 0, 0.8);
  add(o, tone(0.1, sweep(140, 60, 0.5), E(0.01, 2.5)), 0, 0.6);
  return room(sat(o, 2), 0.2, 0.3); };
// servo: a geared motor whine that rises and settles, with a buzzy gear edge
S.servo = () => { const d = 0.2, o = tone(d, bell(380, 900, 650), E(0.15, 1.5)), g = tone(d, bell(760, 1800, 1300), E(0.15, 1.5));
  for (let i = 0; i < o.length; i++) o[i] = o[i] * 0.7 + Math.sign(g[i]) * Math.abs(g[i]) * 0.25;
  return add(o, noise(d, 'bp', bell(900, 2400, 1500), 4, E(0.15, 1.5)), 0, 0.3); };
// jet burst: ignition pop, a roaring flame that fades, low rumble under it
S.thruster = () => { const o = buf(0.5);
  add(o, noise(0.015, 'bp', () => 1500, 0.8, E(0.05, 3)), 0, 0.8);
  add(o, noise(0.45, 'bp', sweep(1200, 500, 0.6), 0.9, E(0.04, 1.6)), 0, 1);
  add(o, noise(0.45, 'lp', sweep(400, 120), 0.8, E(0.04, 1.6)), 0, 0.9);
  add(o, tone(0.3, sweep(70, 45), E(0.02, 2)), 0, 0.5);
  return sat(o, 1.8); };
// UI: a short blip, and a two-note rising confirm
S.ui_click = () => sat(tone(0.05, () => 1800, E(0.02, 3)), 2.5);
S.ui_confirm = () => add(add(buf(0.22), sat(tone(0.08, () => 880, E(0.02, 2)), 2)), sat(tone(0.14, () => 1320, E(0.02, 2)), 2), 0.07, 1);

function wav(file, x, peak) {
  let m = 0; for (const v of x) m = Math.max(m, Math.abs(v));
  if (!(m > 1e-4) || !isFinite(m)) throw new Error(file + ': silent or blew up (peak ' + m + ')');
  const n = x.length, b = Buffer.alloc(44 + n * 2);
  b.write('RIFF', 0); b.writeUInt32LE(36 + n * 2, 4); b.write('WAVEfmt ', 8); b.writeUInt32LE(16, 16);
  b.writeUInt16LE(1, 20); b.writeUInt16LE(1, 22); b.writeUInt32LE(SR, 24); b.writeUInt32LE(SR * 2, 28);
  b.writeUInt16LE(2, 32); b.writeUInt16LE(16, 34); b.write('data', 36); b.writeUInt32LE(n * 2, 40);
  const fade = Math.min(n, 220);   // no click at the cut-off
  for (let i = 0; i < n; i++) b.writeInt16LE(Math.round(x[i] / m * peak * Math.min(1, (n - i) / fade) * 32767), 44 + i * 2);
  fs.writeFileSync(file, b);
}
// peak per sound: whooshes sit under the impacts
const PEAK = { swing: 0.55, swing_heavy: 0.7, dodge: 0.4, focus_enter: 0.7, focus_exit: 0.5,
  step_1: 0.35, step_2: 0.35, step_3: 0.35, step_4: 0.35, jump: 0.45, jump_air: 0.4, land: 0.6,
  blood_1: 0.35, blood_2: 0.35, blood_3: 0.35, piece_1: 0.6, piece_2: 0.6, piece_3: 0.6,
  dash_air: 0.7, gatling_spin: 0.7, gatling_shot: 0.55, fall_wind: 0.6,
  metal_hit: 0.75, servo: 0.3, thruster: 0.6, ui_click: 0.35, ui_confirm: 0.4 };
const out = process.argv[2]; fs.mkdirSync(out, { recursive: true });
for (const k of Object.keys(S)) { const x = S[k](); wav(path.join(out, k + '.wav'), x, PEAK[k] || 0.9); console.log(k.padEnd(12), (x.length / SR).toFixed(2) + 's'); }
