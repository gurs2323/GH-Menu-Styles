namespace HeroSkinsStudio
{
    /// <summary>The page phones open from the QR code: search Chorus Encore, see what's already in the game, pick
    /// a group and add songs. It talks to PhoneServer's /api with the key from its own address.</summary>
    static class PhonePage
    {
        public const string Html = """
<!DOCTYPE html>
<html lang="en">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1, viewport-fit=cover">
<meta name="theme-color" content="#15161A">
<title>Add songs · Clone Hero</title>
<style>
  :root { --bg:#15161A; --panel:#1E2026; --panel2:#272A31; --line:#353944; --fg:#ECEDEF; --dim:#9AA0AB; --accent:#F2B33D; --ok:#3FB96B; --warn:#E0A63A; --bad:#E5604F; }
  * { box-sizing:border-box; -webkit-tap-highlight-color:transparent; }
  html,body { margin:0; background:var(--bg); color:var(--fg); font:16px/1.35 system-ui,-apple-system,"Segoe UI",Roboto,sans-serif; }
  header { position:sticky; top:0; z-index:5; background:var(--bg); padding:calc(10px + env(safe-area-inset-top)) 14px 10px; border-bottom:1px solid var(--line); }
  h1 { font-size:18px; margin:0 0 2px; color:var(--accent); letter-spacing:.3px; }
  .sub { color:var(--dim); font-size:13px; }
  #sheet .top > div:last-child { min-width:0; } #sheet .top h2, #sheet .top .a, #sheet .top .d { white-space:normal; overflow-wrap:anywhere; }
  .tabs { display:flex; gap:6px; margin-top:10px; background:var(--panel); border-radius:10px; padding:4px; }
  .tabs button { flex:1; padding:8px; background:none; color:var(--dim); border-radius:7px; }
  .tabs button.on { background:var(--panel2); color:var(--fg); font-weight:600; }
  .searchrow { display:flex; gap:8px; margin-top:10px; }
  input[type=search], input[type=text], select { flex:1; min-width:0; font:inherit; color:var(--fg); background:var(--panel2); border:1px solid var(--line); border-radius:10px; padding:10px 12px; outline:none; }
  input:focus, select:focus { border-color:var(--accent); }
  button { font:inherit; border:0; border-radius:10px; padding:10px 14px; background:var(--panel2); color:var(--fg); }
  button.primary { background:var(--accent); color:#1b1405; font-weight:600; }
  button:disabled { opacity:.5; }
  main { padding:6px 10px calc(90px + env(safe-area-inset-bottom)); }
  .status { color:var(--dim); font-size:13px; padding:8px 4px; }
  .row { display:flex; gap:12px; align-items:center; padding:10px 6px; border-bottom:1px solid var(--line); }
  .row:active { background:var(--panel); }
  .art { width:56px; height:56px; border-radius:6px; background:var(--panel2) center/cover no-repeat; flex:none; }
  .meta { min-width:0; flex:1; }
  .t { font-weight:600; white-space:nowrap; overflow:hidden; text-overflow:ellipsis; }
  .a { color:var(--dim); white-space:nowrap; overflow:hidden; text-overflow:ellipsis; font-size:14px; }
  .d { color:var(--dim); font-size:12px; white-space:nowrap; overflow:hidden; text-overflow:ellipsis; }
  .badges { display:flex; gap:6px; margin-top:3px; flex-wrap:wrap; }
  .b { font-size:11px; padding:1px 7px; border-radius:8px; background:var(--panel2); color:var(--dim); }
  .b.have { background:#2c3a22; color:#9fd77a; }
  .b.song { background:#3a3420; color:#e9c46a; }
  .b.q { background:#21324a; color:#8fbaf0; }
  .more { display:block; width:100%; margin:12px 0; }
  /* sheet */
  .shade { position:fixed; inset:0; background:#0009; z-index:20; display:none; }
  .sheet { position:fixed; left:0; right:0; bottom:0; z-index:21; background:var(--panel); border-radius:16px 16px 0 0; padding:16px 16px calc(16px + env(safe-area-inset-bottom)); max-height:88vh; overflow:auto; transform:translateY(105%); transition:transform .2s; }
  .sheet.open { transform:none; }
  .sheet .top { display:flex; gap:14px; align-items:center; }
  .sheet .art { width:92px; height:92px; }
  .sheet h2 { font-size:19px; margin:0; }
  .kv { display:grid; grid-template-columns:auto 1fr; gap:4px 12px; margin:14px 0; font-size:14px; }
  .kv div:nth-child(odd) { color:var(--dim); }
  .note { font-size:13px; color:var(--warn); margin:8px 0; }
  label.f { display:block; font-size:13px; color:var(--dim); margin:12px 0 4px; }
  .check { display:flex; gap:10px; align-items:center; margin:12px 0; font-size:14px; }
  .check input { width:20px; height:20px; accent-color:var(--accent); }
  .actions { display:flex; gap:10px; margin-top:16px; }
  .actions button { flex:1; padding:13px; }
  /* requests bar */
  .bar { position:fixed; left:10px; right:10px; bottom:calc(10px + env(safe-area-inset-bottom)); z-index:10; background:var(--panel2); border:1px solid var(--line); border-radius:12px; padding:10px 14px; display:none; }
  .bar .head { display:flex; justify-content:space-between; align-items:center; font-size:14px; }
  .bar .list { max-height:40vh; overflow:auto; display:none; margin-top:8px; }
  .bar.open .list { display:block; }
  .job { padding:6px 0; border-top:1px solid var(--line); font-size:13px; }
  .job .s { font-size:11px; padding:1px 6px; border-radius:6px; margin-right:6px; }
  .s.queued { background:#333; } .s.adding { background:#21324a; color:#8fbaf0; } .s.done { background:#2c3a22; color:#9fd77a; } .s.failed { background:#4a2622; color:#f0a092; }
  .job .m { color:var(--dim); margin-top:2px; }
  .toast { position:fixed; left:50%; top:calc(70px + env(safe-area-inset-top)); transform:translateX(-50%); background:var(--panel2); border:1px solid var(--line); padding:10px 16px; border-radius:10px; z-index:30; display:none; font-size:14px; max-width:90vw; }
  .dead { padding:60px 24px; text-align:center; color:var(--dim); }
  .dead b { color:var(--fg); display:block; font-size:18px; margin-bottom:8px; }
</style>
</head>
<body>
<header>
  <h1>Add songs to Clone Hero</h1>
  <div class="sub" id="pc">Connecting…</div>
  <div class="tabs"><button id="tabGet" class="on" type="button">Get songs</button><button id="tabMake" type="button">Make a song</button></div>
  <form class="searchrow" id="form">
    <input type="search" id="q" placeholder="Song, artist or album" enterkeyhint="search" autocomplete="off">
    <button class="primary" type="submit" id="go">Search</button>
  </form>
</header>
<main id="main">
  <div class="status" id="status"></div>
  <div id="list"></div>
  <button class="more" id="more" style="display:none">Show more</button>
</main>

<div class="shade" id="shade"></div>
<div class="sheet" id="sheet"></div>
<div class="bar" id="bar"><div class="head" id="barHead"></div><div class="list" id="jobs"></div></div>
<div class="toast" id="toast"></div>

<script>
const K = new URLSearchParams(location.search).get('k') || '';
const $ = id => document.getElementById(id);
const esc = s => String(s ?? '').replace(/[&<>"']/g, c => ({'&':'&amp;','<':'&lt;','>':'&gt;','"':'&quot;',"'":'&#39;'}[c]));
let info = { groups: [] }, query = '*', page = 1, found = 0, shown = [], busy = false, jobsTimer = null, barOpen = false, mode = 'get', seq = 0;

async function api(path, opts) {
  const sep = path.includes('?') ? '&' : '?';
  const r = await fetch('/api/' + path + sep + 'k=' + encodeURIComponent(K), opts);
  if (r.status === 401) { dead('This link has expired', 'Scan the QR code on the PC again.'); throw new Error('expired'); }
  const j = await r.json().catch(() => ({}));
  if (!r.ok) throw new Error(j.error || ('Error ' + r.status));
  return j;
}
function dead(title, text) {
  document.body.innerHTML = '<div class="dead"><b>' + esc(title) + '</b>' + esc(text) + '</div>';
}
function toast(t) { const el = $('toast'); el.textContent = t; el.style.display = 'block'; clearTimeout(el._t); el._t = setTimeout(() => el.style.display = 'none', 2600); }

async function start() {
  if (!K) { dead('Scan the QR code', 'Open this page by scanning the QR code on the PC (Studio → Phone).'); return; }
  try { info = await api('info'); } catch (e) { if (e.message !== 'expired') dead('Can\'t reach the PC', 'Make sure the phone is on the same Wi-Fi and Studio is open, then scan again.'); return; }
  $('pc').textContent = 'Connected to ' + info.pc + (info.saveTo ? ' · songs go to ' + info.saveTo : '');
  search('*');
  pollJobs();
}

// Make a song: a Spotify, Apple Music or YouTube link, or typed words
function setMode(m) {
  if (m === mode) return;
  mode = m; seq++; busy = false; shown = [];
  $('tabGet').className = m === 'get' ? 'on' : ''; $('tabMake').className = m === 'make' ? 'on' : '';
  $('q').value = ''; $('list').innerHTML = ''; $('more').style.display = 'none';
  $('q').placeholder = m === 'get' ? 'Song, artist or album' : 'Paste a link, or type a song';
  $('go').textContent = m === 'get' ? 'Search' : 'Find';
  if (m === 'get') search('*');
  else $('status').textContent = 'For songs nobody has charted: paste a Spotify, Apple Music or YouTube link, or type the artist and song. The PC finds the music and writes a draft chart.';
}
async function find(q) {
  if (!q || busy) return; busy = true; const my = ++seq;
  $('list').innerHTML = ''; $('status').textContent = 'Looking it up…';
  try {
    const r = await api('find?q=' + encodeURIComponent(q)); if (my !== seq) return;
    r.results.forEach(c => $('list').appendChild(row(c)));
    $('status').textContent = r.results.length ? (r.link ? 'Found it:' : 'Pick the right recording:') : 'Nothing found. Try the artist and the song title.';
    if (r.link && r.results.length === 1) openMake(r.results[0], $('list').firstChild);
  } catch (e) { if (my === seq && e.message !== 'expired') $('status').textContent = e.message; }
  finally { if (my === seq) busy = false; }
}

async function search(q, more) {
  if (busy) return; busy = true; const my = ++seq;
  if (!more) { query = q || '*'; page = 1; shown = []; $('list').innerHTML = ''; } else page++;
  $('status').textContent = 'Searching…'; $('more').style.display = 'none';
  try {
    const r = await api('search?q=' + encodeURIComponent(query) + '&page=' + page); if (my !== seq) return;
    found = r.found; shown = shown.concat(r.results);
    r.results.forEach(c => $('list').appendChild(row(c)));
    $('status').textContent = query === '*' ? 'Recently added charts' : (found ? found + ' charts found' : 'Nothing found. Try fewer words.');
    $('more').style.display = shown.length < found && r.results.length ? 'block' : 'none';
  } catch (e) { if (my !== seq) return; if (more) page--; if (e.message !== 'expired') $('status').textContent = 'Search failed: ' + e.message; }
  busy = false;
}

function badges(c) {
  let h = '';
  if (c.have === 'chart') h += '<span class="b have">In the game</span>';
  else if (c.have === 'song') h += '<span class="b song">You have this song</span>';
  if (c.queued) h += '<span class="b q">Requested</span>';
  if (c.video) h += '<span class="b">Video</span>';
  return h;
}
function row(c) {
  const d = document.createElement('div');
  d.className = 'row';
  d.innerHTML = '<div class="art" style="' + (c.art ? 'background-image:url(' + esc(c.art) + ')' : '') + '"></div>' +
    '<div class="meta"><div class="t">' + esc(c.name) + '</div><div class="a">' + esc(c.artist) + '</div>' +
    '<div class="d">' + esc([c.genre, c.year, c.length].filter(Boolean).join(' · ')) + (c.charter ? ' · by ' + esc(c.charter) : '') + '</div>' +
    '<div class="badges">' + badges(c) + '</div></div>';
  d.onclick = () => c.source ? openMake(c, d) : openSheet(c, d);
  return d;
}

function openSheet(c, rowEl) {
  const groups = info.groups || [];
  const sel = c.suggest || '';
  let opts = '<option value="">No group</option>' + groups.map(g => '<option' + (g === sel ? ' selected' : '') + '>' + esc(g) + '</option>').join('') + '<option value="__new">New group…</option>';
  const have = c.have === 'chart' ? 'This exact chart is already in the game.' : c.have === 'song' ? 'The game already has this song, charted by someone else.' : '';
  $('sheet').innerHTML =
    '<div class="top"><div class="art" style="' + (c.art ? 'background-image:url(' + esc(c.art) + ')' : '') + '"></div>' +
    '<div><h2>' + esc(c.name) + '</h2><div class="a">' + esc(c.artist) + '</div><div class="d">' + esc([c.album, c.year].filter(Boolean).join(' · ')) + '</div></div></div>' +
    '<div class="kv"><div>Genre</div><div>' + esc(c.genre || '—') + '</div><div>Charted by</div><div>' + esc(c.charter || '—') + '</div>' +
    '<div>Length</div><div>' + esc(c.length || '—') + '</div><div>Parts</div><div>' + esc(c.parts || '—') + '</div>' +
    '<div>Video</div><div>' + (c.video ? 'Comes with its own video' : 'A music video will be looked for') + '</div></div>' +
    (have ? '<div class="note">' + esc(have) + (c.where && c.where.length ? '<br>In: ' + esc(c.where.join(', ')) : '') + '</div>' : '') +
    '<label class="f" for="grp">Group</label><select id="grp" style="width:100%">' + opts + '</select>' +
    '<input type="text" id="newgrp" placeholder="New group name" maxlength="40" style="display:none;margin-top:8px;width:100%">' +
    (c.suggest ? '<div class="sub" style="margin-top:4px">Suggested from the genre.</div>' : '') +
    '<label class="check"><input type="checkbox" id="vid"' + (info.video !== false ? ' checked' : '') + (c.video ? ' disabled' : '') + '> Find a music video on YouTube</label>' +
    '<label class="f" for="from">Your name (optional)</label><input type="text" id="from" maxlength="24" placeholder="So the host knows who asked" value="' + esc(localStorage.getItem('from') || '') + '" style="width:100%">' +
    '<div class="actions"><button id="cancel">Cancel</button><button class="primary" id="add"' + (c.queued ? ' disabled' : '') + '>' + (c.queued ? 'Requested' : have ? 'Add anyway' : 'Add to the game') + '</button></div>';
  $('grp').onchange = () => { $('newgrp').style.display = $('grp').value === '__new' ? 'block' : 'none'; if ($('grp').value === '__new') $('newgrp').focus(); };
  $('cancel').onclick = closeSheet;
  $('add').onclick = async () => {
    let group = $('grp').value === '__new' ? $('newgrp').value.trim() : $('grp').value;
    if ($('grp').value === '__new' && !group) { $('newgrp').focus(); return; }
    const from = $('from').value.trim(); localStorage.setItem('from', from);
    $('add').disabled = true; $('add').textContent = 'Sending…';
    try {
      const r = await api('add', { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ md5: c.md5, group, video: $('vid').checked, from }) });
      c.queued = true;
      if (group && !info.groups.includes(group)) info.groups.push(group);
      const fresh = row(c); rowEl.replaceWith(fresh);
      closeSheet(); toast(r.already ? 'Already requested.' : 'Added to the queue: ' + c.name);
      pollJobs(true);
    } catch (e) { $('add').disabled = false; $('add').textContent = 'Try again'; if (e.message !== 'expired') toast(e.message); }
  };
  $('shade').style.display = 'block'; $('shade').onclick = closeSheet;
  requestAnimationFrame(() => $('sheet').classList.add('open'));
}
function openMake(c, rowEl) {
  const groups = info.groups || [], sel = c.suggest || '';
  const opts = '<option value="">No group</option>' + groups.map(g => '<option' + (g === sel ? ' selected' : '') + '>' + esc(g) + '</option>').join('') + '<option value="__new">New group…</option>';
  $('sheet').innerHTML =
    '<div class="top"><div class="art" style="' + (c.art ? 'background-image:url(' + esc(c.art) + ')' : '') + '"></div>' +
    '<div><h2>' + esc(c.name) + '</h2><div class="a">' + esc(c.artist) + '</div><div class="d">' + esc([c.album, c.year, c.length].filter(Boolean).join(' · ')) + '</div></div></div>' +
    (c.have ? '<div class="note">This song is already in the game.<br>In: ' + esc((c.where || []).join(', ')) + '</div>' : '') +
    '<div class="note" id="human" style="display:none"></div>' +
    '<div class="sub" style="margin-top:12px">The PC finds this recording on YouTube and writes a draft chart for guitar, bass and drums. It takes a few minutes, and an auto-made chart is rougher than one made by a person.</div>' +
    '<label class="f" for="grp">Group</label><select id="grp" style="width:100%">' + opts + '</select>' +
    '<input type="text" id="newgrp" placeholder="New group name" maxlength="40" style="display:none;margin-top:8px;width:100%">' +
    '<label class="check"><input type="checkbox" id="vid"' + (info.video !== false ? ' checked' : '') + '> Find a music video too</label>' +
    '<label class="f" for="from">Your name (optional)</label><input type="text" id="from" maxlength="24" placeholder="So the host knows who asked" value="' + esc(localStorage.getItem('from') || '') + '" style="width:100%">' +
    '<div class="actions"><button id="cancel">Cancel</button><button class="primary" id="add"' + (c.queued ? ' disabled' : '') + '>' + (c.queued ? 'Requested' : c.have ? 'Make anyway' : 'Make this song') + '</button></div>';
  $('grp').onchange = () => { $('newgrp').style.display = $('grp').value === '__new' ? 'block' : 'none'; if ($('grp').value === '__new') $('newgrp').focus(); };
  $('cancel').onclick = closeSheet;
  // a chart made by a person plays better: point to it when there is one
  const note = $('human');
  api('charts?id=' + c.id).then(r => {
    if (!r.count) return;
    note.innerHTML = (r.count === 1 ? 'Someone has' : r.count + ' people have') + ' already charted this song. Those play better: <button type="button" style="margin-top:6px;width:100%">See ' + (r.count === 1 ? 'it' : 'them') + ' in Get songs</button>';
    note.style.display = 'block';
    note.querySelector('button').onclick = () => { closeSheet(); const q = c.name + ' ' + c.artist.split(',')[0]; setModeSearch(q); };
  }).catch(() => {});
  $('add').onclick = async () => {
    const group = $('grp').value === '__new' ? $('newgrp').value.trim() : $('grp').value;
    if ($('grp').value === '__new' && !group) { $('newgrp').focus(); return; }
    const from = $('from').value.trim(); localStorage.setItem('from', from);
    $('add').disabled = true; $('add').textContent = 'Sending…';
    try {
      const r = await api('make', { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ id: c.id, group, video: $('vid').checked, from }) });
      c.queued = true; if (group && !info.groups.includes(group)) info.groups.push(group);
      rowEl.replaceWith(row(c)); closeSheet(); toast(r.already ? 'Already requested.' : 'The PC is making ' + c.name); pollJobs(true);
    } catch (e) { $('add').disabled = false; $('add').textContent = 'Try again'; if (e.message !== 'expired') toast(e.message); }
  };
  $('shade').style.display = 'block'; $('shade').onclick = closeSheet;
  requestAnimationFrame(() => $('sheet').classList.add('open'));
}
function setModeSearch(q) {
  mode = 'get'; seq++; busy = false;
  $('tabGet').className = 'on'; $('tabMake').className = ''; $('q').placeholder = 'Song, artist or album'; $('go').textContent = 'Search';
  $('q').value = q; search(q);
}
function closeSheet() { $('sheet').classList.remove('open'); $('shade').style.display = 'none'; }

async function pollJobs(now) {
  clearTimeout(jobsTimer);
  let active = false;
  try {
    const jobs = await api('jobs');
    if (jobs.length) {
      const counts = { queued: 0, adding: 0, done: 0, failed: 0 };
      jobs.forEach(j => counts[j.state]++);
      active = counts.queued + counts.adding > 0;
      $('bar').style.display = 'block';
      $('barHead').innerHTML = '<span>' + (active ? '⏳ Adding ' + (counts.queued + counts.adding) + ' song' + (counts.queued + counts.adding > 1 ? 's' : '') + '…' : '✔ Requests') + '</span><span class="sub">' + counts.done + ' added' + (counts.failed ? ' · ' + counts.failed + ' failed' : '') + ' ▾</span>';
      $('jobs').innerHTML = jobs.map(j => '<div class="job"><span class="s ' + j.state + '">' + ({queued:'Waiting',adding:'Adding',done:'Added',failed:'Failed'}[j.state]) + '</span>' + esc(j.title) +
        (j.group ? ' <span class="sub">→ ' + esc(j.group) + '</span>' : '') + (j.from ? ' <span class="sub">· ' + esc(j.from) + '</span>' : '') +
        '<div class="m">' + esc(j.message) + '</div></div>').join('');
    }
  } catch (e) { if (e.message === 'expired') return; }
  jobsTimer = setTimeout(pollJobs, active ? 2500 : 10000);
}
$('bar').onclick = () => $('bar').classList.toggle('open');
$('form').onsubmit = e => { e.preventDefault(); $('q').blur(); const q = $('q').value.trim(); mode === 'make' ? find(q) : search(q); };
$('tabGet').onclick = () => setMode('get'); $('tabMake').onclick = () => setMode('make');
$('q').addEventListener('paste', () => setTimeout(() => { const v = $('q').value; if (/spotify\.|apple\.com|youtu/i.test(v)) { if (mode !== 'make') { setMode('make'); $('q').value = v; } find(v.trim()); } }, 0));
$('more').onclick = () => search(query, true);
start();
</script>
</body>
</html>
""";
    }
}
