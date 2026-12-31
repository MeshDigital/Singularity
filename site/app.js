"use strict";
{
const $ = id => document.getElementById(id);

// The skyline: the same buildings every time.
const skyline = (id, seed, width, min, max) => {
  const next = () => (seed = seed * 16807 % 2147483647) / 2147483647;
  let out = "", windows = "";
  for (let x = -20; x < 1620;) {
    const w = width * (1 + next()), h = min + next() * (max - min);
    out += `M${x | 0} 760V${760 - h | 0}h${Math.ceil(w) + 1}V760z`;
    for (let wy = 760 - h + 16; wy < 750; wy += 22) for (let wx = x + 10; wx < x + w - 14; wx += 19)
      if (next() < .28) windows += `M${wx | 0} ${wy | 0}h7v10h-7z`;
    x += w;
  }
  $(id).innerHTML = `<path d="${out}"/><path d="${windows}" fill="#ffd27a" opacity="${id === "near" ? .75 : .35}"/>`;
};
skyline("far", 11, 60, 90, 250);
skyline("near", 5, 90, 30, 105);

// The films play while they are on screen, and each can be stopped.
const still = matchMedia("(prefers-reduced-motion: reduce)").matches;
const icons = { stop: "M4 2h4v14H4zM10 2h4v14h-4z", go: "M4 2l12 7-12 7z" };
const seen = new IntersectionObserver(entries => {
  for (const e of entries) {
    const v = e.target;
    if (!e.isIntersecting) v.pause();
    else if (!v.dataset.stopped) v.play().catch(() => {});
  }
}, { threshold: .25 });
for (const v of document.querySelectorAll("[data-film]")) {
  if (still) v.dataset.stopped = "1";
  const b = document.createElement("button");
  b.type = "button";
  const show = () => {
    const stopped = !!v.dataset.stopped;
    b.className = "pause" + (stopped ? " stopped" : "");
    b.setAttribute("aria-label", stopped ? "Play the film" : "Stop the film");
    b.innerHTML = `<svg viewBox="0 0 18 18"><path d="${stopped ? icons.go : icons.stop}"/></svg>`;
  };
  b.onclick = () => {
    if (v.dataset.stopped) { delete v.dataset.stopped; v.play().catch(() => {}); } else { v.dataset.stopped = "1"; v.pause(); }
    show();
  };
  show();
  v.after(b);
  seen.observe(v);
}

// The download buttons go to the newest 2.0 or later installer. Without an answer they stay links to the releases page.
fetch("https://api.github.com/repos/MeshDigital/Singularity/releases?per_page=10").then(r => r.ok ? r.json() : []).then(list => {
  for (const r of list) {
    const version = r.tag_name.replace(/^v/, ""), file = r.assets.find(a => /^Singularity-Setup-.*\.exe$/.test(a.name));
    if (r.draft || !file || !(parseInt(version) >= 2)) continue;
    for (const a of document.querySelectorAll("[data-download]")) { a.href = file.browser_download_url; a.textContent = "Download for Windows"; }
    $("version").textContent = `Version ${version}, ${Math.round(file.size / 1048576)} MB, ${new Date(r.published_at).toLocaleDateString("en-GB", { day: "numeric", month: "long", year: "numeric" })}`;
    return;
  }
}).catch(() => {});

// Try a line: a small version of the game. Pitches are in semitones from middle C.
const canvas = $("lane"), ctx = canvas.getContext("2d");
const tune = [[3, 4], [3, 6], [6, 9], [5, 8], [3, 6], [3, 4], [8, 6], [16, 11]];
const lines = [["We ", "were ", "danc", "ing ", "in ", "the ", "red ", "light"], ["All ", "the ", "win", "dows ", "turned ", "to ", "gold ", "now"]];
const LEAD = 12, LINE = 62, BEAT = .085; // beats before the first note, beats per line, seconds per beat
const notes = lines.flatMap((words, l) => {
  let at = LEAD + l * LINE;
  return tune.map(([length, pitch], i) => { const n = { l, at, length, pitch, word: words[i], gold: i === 7, hits: [] }; at += length + 1; return n; });
});
const END = LEAD + LINE * lines.length;
const most = notes.reduce((sum, n) => sum + n.length * (n.gold ? 2 : 1), 0);
let game = null, voice = 7, tolerance = 1, audio = null, shownLine = "";
const level = () => {
  tolerance = +document.querySelector("#level input:checked").value;
  $("levelNote").textContent = `Notes count up to ${{ 1.75: "1¾ semitones", 1: "one semitone", .667: "⅔ of a semitone" }[tolerance]} off. The closer, the more points.`;
  if (!game) draw();
};

const colour = { blue: "#3fa9ff", gold: "#ffc83d" };
const bar = (x, y, w, h, fill) => { ctx.fillStyle = fill; ctx.beginPath(); ctx.roundRect(x, y, Math.max(w, 1), h, Math.min(h, w) / 2); ctx.fill(); };
const place = pitch => { const h = canvas.clientHeight; return h * .60 - (pitch - 2) / 11 * h * .5; }; // the lane is the top 60%
function draw() {
  const w = canvas.clientWidth, h = canvas.clientHeight, dpr = Math.min(devicePixelRatio || 1, 2);
  if (canvas.width !== Math.round(w * dpr)) canvas.width = Math.round(w * dpr);
  if (canvas.height !== Math.round(h * dpr)) canvas.height = Math.round(h * dpr);
  ctx.setTransform(dpr, 0, 0, dpr, 0, 0);
  ctx.clearRect(0, 0, w, h);
  const beat = game ? game.beat : LEAD, l = Math.min(lines.length - 1, Math.max(0, Math.floor((beat - LEAD + 6) / LINE)));
  const from = LEAD + l * LINE - 5, x = b => (b - from) / 63 * w, thick = h * .5 / 11 * 1.25;
  ctx.fillStyle = "rgb(255 255 255 / .13)";
  for (let p = 3; p <= 13; p += 2) ctx.fillRect(0, place(p), w, 1);
  for (const n of notes) {
    if (n.l !== l) continue;
    const y = place(n.pitch), wide = n.length / 63 * w;
    const reach = tolerance * h * .5 / 11;
    bar(x(n.at), y - thick / 2 - reach, wide, thick + reach * 2, "rgb(255 255 255 / .10)");
    bar(x(n.at), y - thick / 2, wide, thick, n.gold ? "#a87a14" : "rgb(255 255 255 / .42)");
    for (const [a, b] of n.hits) bar(x(a), y - thick / 2, (b - a) / 63 * w, thick, n.gold ? colour.gold : colour.blue);
  }
  if (game) {
    ctx.fillStyle = "rgb(255 255 255 / .6)"; ctx.fillRect(x(beat) - 1, h * .04, 2, h * .58);
    if (voice !== null) {
      ctx.beginPath(); ctx.arc(x(beat), place(voice), thick * .72, 0, 7); ctx.fillStyle = colour.blue; ctx.fill();
      ctx.lineWidth = 3; ctx.strokeStyle = "#fff"; ctx.stroke();
    }
    ctx.font = `700 ${Math.max(30, h * .12)}px "Barlow Condensed", sans-serif`; ctx.textAlign = "right"; ctx.fillStyle = "#fff";
    ctx.fillText(Math.round(game.points / most * 10000).toLocaleString("en"), w - 18, h * .15);
  }
  const now = notes.filter(n => n.l === l), sung = now.filter(n => game && n.at <= beat).length, key = l + ":" + sung;
  if (key !== shownLine) {
    shownLine = key;
    const done = document.createElement("i");
    done.textContent = now.slice(0, sung).map(n => n.word).join("");
    $("line").replaceChildren(done, now.slice(sung).map(n => n.word).join(""));
  }
}

function frame() {
  if (!game) return;
  const beat = (audio.currentTime - game.start) / BEAT, last = game.beat;
  game.beat = beat;
  if (game.mic) voice = game.mic(voice);
  if (keys.up || keys.down) voice = Math.min(13, Math.max(2, (voice ?? 7) + (keys.up ? 1 : -1) * (beat - last) * BEAT * 16));
  for (const n of notes) {
    const a = Math.max(last, n.at), b = Math.min(beat, n.at + n.length);
    if (b <= a || voice === null) continue;
    let off = voice - n.pitch;
    if (game.mic) off -= 12 * Math.round(off / 12); // any octave is fine
    off = Math.abs(off);
    if (off > tolerance) continue;
    // Full marks within 20 cents, fewer the further off.
    game.points += (b - a) * (n.gold ? 2 : 1) * (off <= .2 ? 1 : 1 - .6 * (off - .2) / (tolerance - .2));
    const h = n.hits.at(-1);
    if (h && a - h[1] < .5) h[1] = b; else n.hits.push([a, b]);
  }
  draw();
  if (beat < END) requestAnimationFrame(frame); else finish();
}

async function start(withMic) {
  audio ??= new AudioContext();
  audio.resume();
  let mic = null, stream = null;
  if (withMic) {
    try { stream = await navigator.mediaDevices.getUserMedia({ audio: { echoCancellation: false, noiseSuppression: false, autoGainControl: false } }); }
    catch { $("note").textContent = "No microphone: the browser has none, or wasn’t allowed to use it. The mouse and keys still work."; return; }
    mic = listen(stream);
  }
  for (const n of notes) n.hits = [];
  voice = withMic ? null : 7;
  game = { start: audio.currentTime + .15, beat: -2, points: 0, mic, stream, sounds: [] };
  if (!withMic) for (const n of notes) { // a soft tune to follow
    const t = game.start + n.at * BEAT, end = t + n.length * BEAT, o = audio.createOscillator(), g = audio.createGain();
    o.type = "triangle"; o.frequency.value = 261.63 * 2 ** (n.pitch / 12);
    g.gain.setValueAtTime(0, t); g.gain.linearRampToValueAtTime(.12, t + .02); g.gain.setValueAtTime(.12, end - .04); g.gain.linearRampToValueAtTime(0, end);
    o.connect(g).connect(audio.destination); o.start(t); o.stop(end);
    game.sounds.push(o);
  }
  $("over").hidden = true;
  canvas.focus({ preventScroll: true });
  requestAnimationFrame(frame);
}

function finish() {
  const score = Math.round(game.points / most * 1000) * 10;
  for (const t of game.stream?.getTracks() ?? []) t.stop();
  game = null;
  $("result").hidden = false;
  $("result").textContent = `${score.toLocaleString("en")}: ${score >= 9000 ? "Superstar" : score >= 7500 ? "Lead singer" : score >= 5000 ? "Rising star" : score >= 2500 ? "Shower singer" : "Warming up"}`;
  $("play").textContent = "Play again";
  $("over").hidden = false;
  draw();
}

// The pitch of a voice, by how well the sound matches itself a little later (normalised autocorrelation).
function listen(stream) {
  const ear = audio.createAnalyser(), rate = audio.sampleRate, buffer = new Float32Array(2048);
  ear.fftSize = 2048;
  audio.createMediaStreamSource(stream).connect(ear);
  let quiet = 0;
  return before => {
    ear.getFloatTimeDomainData(buffer);
    const size = 1024, low = Math.floor(rate / 900), high = Math.min(1023, Math.ceil(rate / 75));
    let power = 0;
    for (let i = 0; i < size; i++) power += buffer[i] ** 2;
    const match = new Float32Array(high + 1);
    let best = 0;
    if (Math.sqrt(power / size) > .008) for (let lag = low; lag <= high; lag++) {
      let both = 0, later = 0;
      for (let i = 0; i < size; i++) { both += buffer[i] * buffer[i + lag]; later += buffer[i + lag] ** 2; }
      match[lag] = both / Math.sqrt(power * later || 1);
      best = Math.max(best, match[lag]);
    }
    if (best < .8) return ++quiet > 8 ? null : before;
    quiet = 0;
    let lag = low + 1;
    while (lag < high && !(match[lag] > best * .93 && match[lag] >= match[lag - 1] && match[lag] >= match[lag + 1])) lag++;
    const [a, b, c] = [match[lag - 1], match[lag], match[lag + 1] ?? 0], bend = a - 2 * b + c;
    const pitch = 12 * Math.log2(rate / (lag + (bend ? (a - c) / 2 / bend : 0)) / 261.63);
    // Shown in the octave of the lane, nearest to the note being sung.
    const n = notes.find(n => game.beat < n.at + n.length) ?? notes.at(-1), folded = pitch - 12 * Math.round((pitch - n.pitch) / 12);
    return before === null || Math.abs(folded - before) > 4 ? folded : before + (folded - before) * .5;
  };
}

const keys = { up: false, down: false };
const press = down => e => {
  const k = { ArrowUp: "up", ArrowDown: "down" }[e.key];
  if (!k || !game) return;
  keys[k] = down; e.preventDefault();
};
canvas.addEventListener("keydown", press(true));
canvas.addEventListener("keyup", press(false));
canvas.addEventListener("blur", () => { keys.up = keys.down = false; });
canvas.addEventListener("pointermove", e => {
  if (!game || game.mic) return;
  const h = canvas.clientHeight;
  voice = Math.min(13, Math.max(2, 2 + (h * .60 - e.offsetY) / (h * .5) * 11));
});
$("play").onclick = () => start(false);
$("sing").onclick = () => start(true);
$("level").addEventListener("change", level);
const sized = new ResizeObserver(() => draw());
sized.observe(canvas);
document.fonts?.ready.then(() => draw());
level();
}
