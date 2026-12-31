namespace Singularity.Services.Karaoke.Party;

/// <summary>
/// The page a guest's phone opens from the QR code: their name (remembered), a search over the songs with covers,
/// "Sing this" to join the queue, who's up next, and asking for a song that isn't there (with a notice when it is). One self-contained file; all song text goes in through
/// textContent, never as HTML.
/// </summary>
internal static class PhonePage
{
    public const string Html = """
<!doctype html>
<html lang="en">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1, viewport-fit=cover">
<meta name="theme-color" content="#0d0b12">
<title>Singularity karaoke</title>
<style>
  :root { --bg:#0d0b12; --card:#1b1824; --line:#332e40; --text:#f7f4fb; --dim:#a8a1b5; --accent:#ff5c97; --fill:#e3266b; --gold:#ffd23c; --ok:#6c8; --bad:#f77; }
  * { box-sizing:border-box; }
  input, button { font-family:inherit; }
  #results { margin-top:10px; }
  body { margin:0; background:var(--bg); color:var(--text); font:16px/1.4 system-ui, -apple-system, "Segoe UI", Roboto, sans-serif; }
  header { padding:18px 16px 8px; }
  h1 { margin:0; font-size:24px; }
  h1 span { color:var(--accent); }
  .sub { color:var(--dim); font-size:14px; margin-top:2px; }
  main { padding:0 16px 120px; max-width:640px; margin:0 auto; }
  label { display:block; color:var(--dim); font-size:13px; margin:14px 0 6px; }
  input { width:100%; padding:13px 14px; border-radius:12px; border:1px solid var(--line); background:var(--card); color:var(--text); font-size:17px; }
  input:focus { outline:2px solid var(--accent); border-color:transparent; }
  h2 { font-size:17px; margin:22px 0 8px; }
  .queue li, .song { list-style:none; display:flex; align-items:center; gap:12px; padding:10px 12px; background:var(--card); border-radius:12px; margin-bottom:8px; }
  ol.queue { padding:0; margin:0; }
  .place { color:var(--gold); font-weight:700; min-width:22px; }
  .who { font-weight:600; }
  .what { color:var(--dim); font-size:14px; overflow:hidden; text-overflow:ellipsis; white-space:nowrap; }
  .song img, .song .noimg { width:52px; height:52px; border-radius:8px; object-fit:cover; background:#2a2635; flex:none; }
  .song .text { flex:1; min-width:0; }
  .song .title { font-weight:600; overflow:hidden; text-overflow:ellipsis; white-space:nowrap; }
  .tags { color:var(--dim); font-size:12px; }
  button { border:0; border-radius:10px; padding:10px 14px; font-size:15px; font-weight:600; background:var(--fill); color:#fff; flex:none; }
  button:disabled { opacity:.5; }
  .empty { color:var(--dim); font-size:14px; padding:6px 2px; }
  #request { display:none; }
  #request button.ask { width:100%; margin-top:12px; padding:13px; font-size:16px; }
  .link { display:none; background:none; color:var(--accent); padding:12px 2px; }
  .state { font-size:13px; color:var(--dim); }
  .state.ready { color:var(--ok); } .state.failed { color:var(--bad); }
  #ready { position:sticky; top:8px; z-index:1; margin:14px 0 0; }
  .notice { list-style:none; display:flex; align-items:center; gap:10px; padding:14px; margin-bottom:8px; border-radius:14px; background:#1d3327; border:1px solid var(--ok); }
  .notice .text { flex:1; min-width:0; }
  .notice .close { background:none; color:var(--text); padding:10px 8px; }
  #toast { position:fixed; left:16px; right:16px; bottom:max(16px, env(safe-area-inset-bottom)); padding:14px 16px; border-radius:14px;
           background:#2a2635; border:1px solid var(--line); font-weight:600; display:none; max-width:608px; margin:0 auto; }
  #toast.ok { border-color:var(--ok); } #toast.bad { border-color:var(--bad); }
</style>
</head>
<body>
<header>
  <h1>Singularity <span>karaoke</span></h1>
  <div class="sub">Pick a song and join the queue.</div>
</header>
<main>
  <div id="ready" role="status"></div>
  <label for="name">Your name</label>
  <input id="name" maxlength="24" autocomplete="nickname" placeholder="Name shown on the screen">

  <h2>Up next</h2>
  <ol class="queue" id="queue"></ol>
  <div class="empty" id="queueEmpty">Nobody yet. Be the first!</div>

  <label for="q">Find a song</label>
  <input id="q" type="search" placeholder="Artist or title" autocomplete="off">
  <button id="jump" class="link">Not here? Ask for a song</button>
  <div id="results"></div>

  <section id="request">
    <h2>Not here? Ask for it</h2>
    <div class="sub">Singularity looks for the song and makes a karaoke version. Keep this page open and it tells you when it's ready.</div>
    <label for="artist">Artist</label>
    <input id="artist" maxlength="100" autocomplete="off">
    <label for="title">Title</label>
    <input id="title" maxlength="100" autocomplete="off">
    <button class="ask" id="ask">Request this song</button>
    <div id="requests" style="margin-top:14px"></div>
  </section>
</main>
<div id="toast"></div>
<script>
(() => {
  const params = new URLSearchParams(location.search);
  if (params.get('k')) { try { localStorage.setItem('key', params.get('k')); } catch (e) {} }
  let key = params.get('k');
  if (!key) { try { key = localStorage.getItem('key'); } catch (e) {} }
  const name = document.getElementById('name');
  try { name.value = localStorage.getItem('name') || ''; } catch (e) {}
  name.addEventListener('input', () => { try { localStorage.setItem('name', name.value); } catch (e) {} });

  // A random id for this phone, so it knows its own requests.
  let device;
  try { device = localStorage.getItem('device'); } catch (e) {}
  if (!device) {
    device = Array.from(crypto.getRandomValues(new Uint8Array(12)), b => b.toString(16).padStart(2, '0')).join('');
    try { localStorage.setItem('device', device); } catch (e) {}
  }

  const api = (path, options = {}) => fetch(path, { ...options, headers: { 'X-Key': key || '', 'X-Device': device, 'Content-Type': 'application/json' } })
    .then(r => r.json().then(body => ({ ok: r.ok, body })));

  const el = (tag, cls, text) => { const e = document.createElement(tag); if (cls) e.className = cls; if (text != null) e.textContent = text; return e; };

  let toastTimer;
  const toast = (text, ok) => {
    const t = document.getElementById('toast');
    t.textContent = text; t.className = ok ? 'ok' : 'bad'; t.style.display = 'block';
    clearTimeout(toastTimer); toastTimer = setTimeout(() => t.style.display = 'none', 4000);
  };

  const showQueue = items => {
    const list = document.getElementById('queue');
    list.replaceChildren(...items.map(q => {
      const li = el('li');
      li.append(el('span', 'place', String(q.place)));
      const text = el('div'); text.style.minWidth = '0';
      text.append(el('div', 'who', q.singer), el('div', 'what', q.title + ' · ' + q.artist));
      li.append(text);
      return li;
    }));
    document.getElementById('queueEmpty').style.display = items.length ? 'none' : 'block';
  };
  const loadQueue = () => api('/api/queue').then(r => { if (r.ok) showQueue(r.body); else toast(r.body.error || 'Scan the QR code again.', false); }).catch(() => {});

  const send = (path, body, button, done) => {
    if (!name.value.trim()) { toast('Type your name first.', false); name.focus(); return; }
    button.disabled = true;
    api(path, { method: 'POST', body: JSON.stringify({ ...body, singer: name.value }) })
      .then(r => { toast(r.body.message || r.body.error, r.body.ok); if (r.body.ok && done) done(); })
      .catch(() => toast('No connection to the karaoke computer.', false))
      .finally(() => button.disabled = false);
  };
  const sing = (id, button, done) => send('/api/queue', { id }, button, () => { loadQueue(); if (done) done(); });

  const showSongs = songs => {
    const box = document.getElementById('results');
    if (!songs.length) { box.replaceChildren(el('div', 'empty', 'No songs found.')); return; }
    box.replaceChildren(...songs.map(s => {
      const row = el('div', 'song');
      if (s.cover) { const img = el('img'); img.loading = 'lazy'; img.alt = ''; img.src = '/api/cover/' + s.id + '?k=' + encodeURIComponent(key || ''); row.append(img); }
      else row.append(el('div', 'noimg'));
      const text = el('div', 'text');
      const tags = [s.duet ? 'Duet' : '', s.video ? 'Video' : ''].filter(Boolean).join(' · ');
      text.append(el('div', 'title', s.title), el('div', 'what', s.artist));
      if (tags) text.append(el('div', 'tags', tags));
      const button = el('button', null, 'Sing this');
      button.addEventListener('click', () => sing(s.id, button));
      row.append(text, button);
      return row;
    }));
  };
  let searchTimer;
  const search = () => api('/api/songs?q=' + encodeURIComponent(document.getElementById('q').value)).then(r => { if (r.ok) showSongs(r.body); }).catch(() => {});
  document.getElementById('q').addEventListener('input', () => { clearTimeout(searchTimer); searchTimer = setTimeout(search, 250); });

  // Asking for a song, and the notice when it arrives. Browsers only allow system notifications on https pages, which a
  // computer on the Wi-Fi isn't, so the page itself says so: a notice that stays, a sound, a buzz and the tab's title.
  const artist = document.getElementById('artist'), title = document.getElementById('title');
  let seen = [];
  try { seen = JSON.parse(localStorage.getItem('seen') || '[]'); } catch (e) {}
  const markSeen = id => { seen = [...seen, id].slice(-50); try { localStorage.setItem('seen', JSON.stringify(seen)); } catch (e) {} };
  let sound;
  const wakeSound = () => { try { sound = sound || new (window.AudioContext || window.webkitAudioContext)(); sound.resume(); } catch (e) {} };
  const chime = () => {
    try {
      if (sound) [660, 880].forEach((hz, i) => {
        const tone = sound.createOscillator(), level = sound.createGain(), at = sound.currentTime + i * 0.18;
        tone.frequency.value = hz; level.gain.setValueAtTime(0.2, at); level.gain.exponentialRampToValueAtTime(0.001, at + 0.4);
        tone.connect(level).connect(sound.destination); tone.start(at); tone.stop(at + 0.4);
      });
    } catch (e) {}
    try { if (navigator.vibrate) navigator.vibrate([200, 100, 200]); } catch (e) {}
  };
  const pageTitle = document.title;
  let announced = [];

  document.getElementById('jump').addEventListener('click', () => {
    document.getElementById('request').scrollIntoView({ behavior: 'smooth' });
    artist.focus({ preventScroll: true });
  });

  const showRequests = view => {
    document.getElementById('jump').style.display = view.on ? 'block' : 'none';
    document.getElementById('request').style.display = view.on || view.items.length ? 'block' : 'none';
    document.getElementById('ask').disabled = !view.on;
    const arrived = view.items.filter(r => r.mine && r.state === 'ready' && !seen.includes(r.id));
    if (arrived.some(r => !announced.includes(r.id))) { chime(); search(); }
    const ids = arrived.map(r => r.id);
    if (ids.join() !== announced.join()) {
      announced = ids;
      document.title = ids.length ? '★ Your song is ready' : pageTitle;
      document.getElementById('ready').replaceChildren(...arrived.map(r => {
        const box = el('div', 'notice'), text = el('div', 'text');
        text.append(el('div', 'who', 'Your song is ready'), el('div', 'what', r.title + ' · ' + r.artist));
        const close = el('button', 'close', '✕'), button = el('button', null, 'Sing this');
        close.setAttribute('aria-label', 'Dismiss');
        const done = () => { markSeen(r.id); loadRequests(); };
        close.addEventListener('click', done);
        button.addEventListener('click', () => sing(r.song, button, done));
        box.append(text, button, close);
        return box;
      }));
    }
    document.getElementById('requests').replaceChildren(...view.items.map(r => {
      const row = el('div', 'song'), text = el('div', 'text');
      text.append(el('div', 'title', r.title), el('div', 'what', r.artist + ' · for ' + r.singer), el('div', 'state ' + r.state, r.text));
      row.append(text);
      return row;
    }));
  };
  const loadRequests = () => api('/api/requests').then(r => { if (r.ok) showRequests(r.body); }).catch(() => {});
  document.getElementById('ask').addEventListener('click', e => {
    wakeSound();
    send('/api/requests', { artist: artist.value, title: title.value }, e.target, () => { artist.value = ''; title.value = ''; loadRequests(); });
  });
  document.addEventListener('visibilitychange', () => { if (!document.hidden) { loadQueue(); loadRequests(); } });

  if (!key) toast('Scan the QR code on the screen to join.', false);
  search(); loadQueue(); loadRequests(); setInterval(() => { loadQueue(); loadRequests(); }, 5000);
})();
</script>
</body>
</html>
""";
}
