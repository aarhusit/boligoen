'use strict';
{
const $ = id => document.getElementById(id);
const esc = s => String(s ?? '').replace(/[&<>"']/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));
const kr = n => Math.round(n).toLocaleString('da-DK') + ' kr';
const pd = s => { const m = /^(\d\d)-(\d\d)-(\d{4})$/.exec(s || ''); return m ? new Date(+m[3], m[2] - 1, +m[1]) : null; };
const KIND = { ledig: ['Ledig', '#16865a'], tidsbegr: ['Tidsbegrænset', '#d98a00'], short: ['Kort ventetid', '#6a5acd'] };

let me = null; // logged-in member, or null when browsing anonymously
let rows = [], short = [], waitlist = [], offers = [], past = [], accepted = [], deps = [], sel = null, selOffer = null, tab = 'list';
const open = new Set(); // department cards the user has unfolded
const tl = new Map(); // offer key -> { busy } | { r } | { err }: what the offer letter says about a time limit
const shown = new Set(); // offers whose Street View / photo the user has unfolded
const st = { kinds: new Set(Object.keys(KIND)), types: new Set() };

const map = L.map('map', { zoomControl: true }).setView([55.33, 10.3], 9);
L.tileLayer('https://tile.openstreetmap.org/{z}/{x}/{y}.png', { maxZoom: 19, attribution: '© OpenStreetMap' }).addTo(map);
const layer = L.layerGroup().addTo(map);

async function load(refresh) {
  $('sub').textContent = 'Henter fra boligøen.dk…';
  try {
    const [r, who] = await Promise.all([
      fetch('api/listings' + (refresh ? '?refresh=true' : ''), { cache: 'no-store' }),
      fetch('api/me', { cache: 'no-store' }).then(x => x.ok ? x.json() : null).catch(() => null),
    ]);
    setUser(r.headers.get('X-Session') === 'expired' ? null : who, r.headers.get('X-Session') === 'expired');
    if (!r.ok) throw new Error((await r.json().catch(() => ({}))).detail || r.statusText);
    init(await r.json());
  } catch (e) {
    $('sub').textContent = 'Kunne ikke hente data: ' + e.message;
    if (!rows.length) $('list').innerHTML = '<div class="empty">Ingen data. Prøv "Hent igen".</div>';
  }
}

// Header: who is logged in, or a login link. Personal-only controls are hidden when anonymous.
function setUser(who, expired) {
  me = who;
  $('who').innerHTML = me
    ? `<span>Logget ind som ${esc(me.name)}</span><form method="post" action="logout"><button class="btn small" type="submit">Log ud</button></form>`
    : `${expired ? '<span>Din session er udløbet.</span>' : ''}<a class="btn small" href="login.html">Log ind</a><span>for at se din plads i køen og dine tilbud</span>`;
  $('fQueueWrap').hidden = !me;
  if (!me) $('fQueue').checked = false;
}

function init(d) {
  rows = d.listings; short = d.shortWait; waitlist = d.waitlist || []; const all = d.offers || [];
  const newest = (a, b) => (b.offerDate || '').localeCompare(a.offerDate || '');
  offers = all.filter(o => !o.declined && !o.accepted);
  past = all.filter(o => o.declined).sort(newest);
  accepted = all.filter(o => o.accepted).sort(newest);
  renderWaitlist(); renderOffers();
  const t = new Date(d.updated).toLocaleString('da-DK', { dateStyle: 'short', timeStyle: 'short' });
  $('sub').textContent = `${d.departmentsSearched} afdelinger søgt på boligøen.dk, opdateret ${t}`;

  const types = [...new Set(rows.map(r => r.type))].sort();
  if (!st.types.size) types.forEach(x => st.types.add(x));
  $('fType').innerHTML = types.map(x => `<button type="button" class="chip" aria-pressed="${st.types.has(x)}" data-t="${esc(x)}">${esc(x)}</button>`).join('');
  $('fKind').innerHTML = Object.entries(KIND).map(([k, [l, c]]) => `<button type="button" class="chip" aria-pressed="${st.kinds.has(k)}" data-k="${k}"><i style="background:${c}"></i>${l}</button>`).join('');

  const names = {};
  [...rows, ...short].forEach(r => { if (r.zip && (!names[r.zip] || r.city.length > names[r.zip].length)) names[r.zip] = r.city; });
  const cur = $('fArea').value;
  $('fArea').innerHTML = '<option value="">Hele Fyn</option>' + Object.keys(names).sort().map(z => `<option value="${z}">${z} ${esc(names[z])}</option>`).join('');
  $('fArea').value = cur;

  fillCompanies(); fillDepts();

  setMax('fRent', Math.max(2000, ...rows.map(r => r.rent)), 250);
  setMax('fDep', Math.max(1000, ...rows.map(r => r.deposit)), 1000);
  update(true);
}

// Boligselskab and afdeling options from what is listed now, with counts. Labels show the number used in the ID.
function fillCompanies() {
  const c = {};
  [...rows, ...short].forEach(r => { (c[r.companyNo] ??= { name: r.company, n: 0 }).n += r.id ? 1 : 0; });
  const cur = $('fComp').value;
  $('fComp').innerHTML = '<option value="">Alle boligselskaber</option>' + Object.entries(c)
    .sort((a, b) => a[1].name.localeCompare(b[1].name, 'da'))
    .map(([no, x]) => `<option value="${no}">${esc(x.name)} (${no})${x.n ? ` · ${x.n} lejemål` : ''}</option>`).join('');
  $('fComp').value = c[cur] ? cur : '';
}

function fillDepts() {
  const comp = $('fComp').value, d = {};
  [...rows, ...short].filter(r => !comp || String(r.companyNo) === comp)
    .forEach(r => { (d[r.departmentKey] ??= { name: r.department, comp: r.company, n: 0 }).n += r.id ? 1 : 0; });
  const cur = $('fDept').value;
  $('fDept').innerHTML = '<option value="">Alle afdelinger</option>' + Object.entries(d)
    .sort((a, b) => a[1].name.localeCompare(b[1].name, 'da'))
    .map(([k, x]) => `<option value="${esc(k)}">${esc(x.name)} (${esc(k)})${comp ? '' : ' · ' + esc(x.comp)}${x.n ? ` · ${x.n}` : ''}</option>`).join('');
  $('fDept').value = d[cur] ? cur : '';
}

// "167 311", "167-311-252" and "167_311_252" all mean the same prefix.
const idPrefix = () => $('fId').value.trim().replace(/[\s\-.\/]+/g, '_').replace(/^_+|_+$/g, '');
const idMatch = (key, p) => !p || key === p || key.startsWith(p + '_') || (p.split('_').length === key.split('_').length && key.startsWith(p));
const orgMatch = r => {
  const comp = $('fComp').value, dept = $('fDept').value;
  return (!comp || String(r.companyNo) === comp) && (!dept || r.departmentKey === dept);
};

function setMax(id, v, step) {
  const el = $(id), atMax = +el.value >= +el.max;
  el.max = Math.ceil(v / step) * step;
  if (atMax) el.value = el.max;
}

function filtered() {
  const rooms = +$('fRooms').value, sqm = +$('fSqm').value, rent = +$('fRent').value, dep = +$('fDep').value;
  const area = $('fArea').value, elev = $('fElev').checked, perm = $('fPerm').checked, queue = $('fQueue').checked;
  const mv = $('fMove').value ? new Date($('fMove').value + 'T00:00') : null;
  const idp = idPrefix();
  return rows.filter(r => orgMatch(r) && idMatch(r.id, idp) && r.kinds.some(k => st.kinds.has(k)) && st.types.has(r.type)
    && r.rooms >= rooms && r.sqm >= sqm && r.rent <= rent && r.deposit <= dep
    && (!area || r.zip === area) && (!elev || r.elevator) && (!perm || !r.limitedUntil) && (!queue || r.queue)
    && (!mv || !pd(r.moveIn) || pd(r.moveIn) <= mv));
}

function update(fit) {
  $('oRooms').textContent = $('fRooms').value == 1 ? 'alle' : $('fRooms').value;
  $('oSqm').textContent = $('fSqm').value + ' m²';
  $('oRent').textContent = kr(+$('fRent').value);
  $('oDep').textContent = kr(+$('fDep').value);

  const f = filtered(), g = {}, area = $('fArea').value;
  f.forEach(r => (g[r.departmentKey] ??= { key: r.departmentKey, name: r.department, company: r.company, zip: r.zip, city: r.city, lat: r.lat, lng: r.lng, url: r.url, cno: r.companyNo, dno: r.departmentNo, pets: r.pets, image: r.image, rows: [] }).rows.push(r));
  deps = Object.values(g);
  if (st.kinds.has('short') && !$('fQueue').checked)
    short.filter(s => (!area || s.zip === area) && orgMatch(s) && idMatch(s.departmentKey, idPrefix()) && idPrefix().split('_').length < 3).forEach(s => deps.push({ key: s.departmentKey, name: s.department, company: s.company, zip: s.zip, city: s.city, lat: s.lat, lng: s.lng, url: s.url, cno: s.companyNo, dno: s.departmentNo, image: s.image, short: true, rows: [] }));
  const cheapest = d => d.rows.length ? Math.min(...d.rows.map(r => r.rent)) : Infinity;
  deps.sort((a, b) => cheapest(a) - cheapest(b));

  $('nTen').textContent = f.length;
  $('nDep').textContent = deps.length;
  $('minRent').textContent = f.length ? kr(Math.min(...f.map(r => r.rent))) : '–';
  $('active').textContent = `(${f.length} af ${rows.length})`;
  renderList(); renderMap(fit);
}

const color = d => d.short ? KIND.short[1] : d.rows.some(r => r.kinds.includes('ledig')) ? KIND.ledig[1] : KIND.tidsbegr[1];

const planLinks = r => (r.floorPlans || []).filter(u => /^https:\/\/boligoen\.dk\/Media\//.test(u))
  .map((u, i, a) => `<br><a class="plan" href="${esc(u)}" target="_blank" rel="noopener">Plantegning${a.length > 1 ? ' ' + (i + 1) : ''} (${/\.pdf$/i.test(u) ? 'PDF' : 'billede'})</a>`).join('');

const queueTag = q => !q ? '' : q.number > 0
  ? `<span class="queue" title="${q.exact ? 'Dit nummer på ventelisten til dette lejemål' : 'Dit nummer til et tilsvarende lejemål (samme antal værelser) i afdelingen'}">Nr. ${q.number}${q.exact ? '' : '*'} i køen</span>`
  : `<span class="queue" title="Du er skrevet op, men har intet nummer endnu">På venteliste</span>`;

const STATE = { 1: 'Ubesvaret' };
const fmtDay = s => { const m = /^(\d{4})-(\d\d)-(\d\d)/.exec(s || ''); return m ? `${m[3]}-${m[2]}-${m[1]}` : ''; };
// Whole calendar days from today (local time) to a yyyy-MM-dd date: "i dag", "om 1 dag", "for 3 dage siden".
const fromNow = s => {
  const m = /^(\d{4})-(\d\d)-(\d\d)/.exec(s || ''); if (!m) return '';
  const now = new Date();
  const n = Math.round((Date.UTC(+m[1], m[2] - 1, +m[3]) - Date.UTC(now.getFullYear(), now.getMonth(), now.getDate())) / 864e5);
  const d = Math.abs(n) === 1 ? 'dag' : 'dage';
  return n === 0 ? 'i dag' : n > 0 ? `om ${n} ${d}` : `for ${-n} ${d} siden`;
};

function renderOffers() {
  $('offCount').textContent = offers.length ? `(${offers.length})` : '';
  $('pastCount').textContent = past.length ? `(${past.length})` : '';
  $('accCount').textContent = accepted.length ? `(${accepted.length})` : '';
  if (!me) {
    const msg = '<div class="empty"><a href="login.html">Log ind</a> med dit boligøen.dk-login for at se dine boligtilbud.</div>';
    $('offers').innerHTML = $('past').innerHTML = $('accepted').innerHTML = msg; return;
  }
  $('offers').innerHTML = offers.length ? offers.map(o => offerCard(o, false)).join('') : '<div class="empty">Du har ingen aktuelle boligtilbud.</div>';
  $('past').innerHTML = past.length ? past.map(o => offerCard(o, true)).join('') : '<div class="empty">Du har ingen tidligere tilbud.</div>';
  $('accepted').innerHTML = accepted.length ? accepted.map(o => offerCard(o, true)).join('') : '<div class="empty">Du har ikke sagt ja til nogen tilbud.</div>';
}

// Result of reading the offer letter (PDF) with Claude: is the lease time-limited, and for how long.
function timeLimit(o) {
  const s = tl.get(o.key); if (!s) return '';
  if (s.busy) return '<div class="tl">Læser tilbudsbrevet…</div>';
  if (s.err) return `<div class="tl err">${esc(s.err)}</div>`;
  const r = s.r;
  if (!r.timeLimited) return `<div class="tl ok">Ingen tidsbegrænsning i tilbudsbrevet.${r.summary ? ' ' + esc(r.summary) : ''}</div>`;
  const span = r.days != null ? `<br>Fra indflytning ${esc(fmtDay(r.moveIn))} til ${r.latestMoveOut ? 'senest fraflytning ' + esc(fmtDay(r.latestMoveOut)) : esc(fmtDay(r.endDate))}: <b>${r.days} dage (ca. ${(Math.round(r.days / 30.44 * 2) / 2).toLocaleString('da-DK')} mdr.)</b>` : '';
  return `<div class="tl warn"><b>Tidsbegrænset lejemål.</b> ${esc(r.summary)}${span}${r.quote ? `<div class="q">“${esc(r.quote)}”</div>` : ''}</div>`;
}

async function checkTimeLimit(k) {
  tl.set(k, { busy: true }); renderOffers();
  try {
    const res = await fetch(`api/offers/${encodeURIComponent(k)}/timelimit`, { method: 'POST' });
    const body = await res.json().catch(() => ({}));
    tl.set(k, res.ok ? { r: body } : { err: body.detail || (res.status === 401 ? 'Log ind igen for at læse tilbudsbrevet.' : 'Tilbudsbrevet kunne ikke læses.') });
  } catch { tl.set(k, { err: 'Tilbudsbrevet kunne ikke læses.' }); }
  renderOffers();
}

const site = u => /^https:\/\/([a-z0-9-]+\.)*boligoen\.dk\//i.test(u || '');

// One offer card. Answered ones (old) get a "Du sagde nej" / "Du sagde ja" tag and no countdown to the deadline.
function offerCard(o, old) {
  const due = !old && o.answerBy ? new Date(o.answerBy) : null;
  const days = due ? Math.ceil((due - new Date()) / 864e5) : null;
  // The picture is folded by default (a long list of big Street Views is hard to scan); the iframe is only built when unfolded.
  const photo = /^https:\/\/boligoen\.dk\//.test(o.image || '');
  const pic = !o.atAddress && !photo ? '' : !shown.has(o.key) ? ''
    : o.atAddress ? streetView(o) : `<img class="photo" src="${esc(o.image)}" alt="${esc(o.department)}" loading="lazy" onerror="this.remove()">`;
  const toggle = !o.atAddress && !photo ? ''
    : `<button type="button" class="btn small" data-sv="${esc(o.key)}" aria-expanded="${shown.has(o.key)}">${shown.has(o.key) ? 'Skjul' : 'Vis'} ${o.atAddress ? 'Street View' : 'billede'}</button>`;
  return `<article class="card offer${old ? ' old' : ''}${o.key === selOffer ? ' on' : ''}" data-k="${esc(o.departmentKey)}" data-o="${esc(o.key)}">${pic}
      <h3>${esc(o.address)}</h3>
      <div class="meta">${esc(o.department)}${o.company ? ' · ' + esc(o.company) : ''} · ${esc(o.zip)} ${esc(o.city)}</div>
      ${o.declined ? '<div class="due"><span class="tag no">Du sagde nej</span></div>' : o.accepted ? '<div class="due"><span class="tag yes">Du sagde ja</span></div>' : ''}
      ${timeLimit(o)}
      <div class="facts">
        <section><h4>Tilbuddet</h4><dl>
          <dt>Tilbud</dt><dd>${esc(fmtDay(o.offerDate) || '–')}${!old && STATE[o.state] ? ' · ' + STATE[o.state] : ''}</dd>
          <dt>Ledig</dt><dd>${esc(fmtDay(o.availableFrom) || 'ukendt')}${o.availableFrom ? ` <span class="d">(${fromNow(o.availableFrom)})</span>` : ''}</dd>
          <dt>Svarfrist</dt><dd class="${!old && days !== null && days <= 2 ? 'soon' : ''}">${o.answerBy ? esc(fmtDay(o.answerBy) + (/T(\d\d:\d\d)/.exec(o.answerBy)?.[1] ? ' kl. ' + /T(\d\d:\d\d)/.exec(o.answerBy)[1] : '')) : '–'}${due && days >= 0 ? ` <span class="d">(om ${days} ${days === 1 ? 'dag' : 'dage'})</span>` : ''}</dd>
          <dt>Din plads</dt><dd>${o.priority ? `<b>nr. ${o.priority}</b>` : '–'}</dd>
        </dl></section>
        <section><h4>Boligen</h4><dl>
          <dt>Bolignummer</dt><dd>${esc(o.key.replaceAll('_', '-'))}</dd>
          <dt>Antal rum</dt><dd>${o.rooms}</dd>
          <dt>Areal</dt><dd>${o.sqm} m²</dd>
          <dt>Husleje ekskl. forbrug</dt><dd>${kr(o.rentNet)}/md.</dd>
          ${o.rentNotified ? `<dt>Varslet husleje ekskl. forbrug</dt><dd class="soon">${kr(o.rentNotified)}/md.</dd>` : ''}
          <dt>Husleje i alt</dt><dd><b>${kr(o.rentTotal)}/md.</b></dd>
          <dt>Depositum</dt><dd>${kr(o.deposit)}</dd>
        </dl></section>
      </div>
      <div class="links">${site(o.floorPlan) ? `<a class="plan" href="${esc(o.floorPlan)}" target="_blank" rel="noopener">Plantegning</a>` : ''}
        ${site(o.offerPdf) ? `<a class="plan" href="${esc(o.offerPdf)}" target="_blank" rel="noopener">Tilbud (PDF)</a>` : ''}
        <a href="https://boligoen.dk/min-side/boligtilbud/" target="_blank" rel="noopener">${old ? 'Se på boligøen.dk' : 'Se og besvar på boligøen.dk'}</a>
        ${o.atAddress ? `<a href="${esc(svLink(o))}" target="_blank" rel="noopener">Åbn i Street View</a>` : ''}
        ${me?.readsLetters && site(o.offerPdf) && !tl.has(o.key) ? `<button type="button" class="btn small" data-tl="${esc(o.key)}">Tjek for tidsbegrænsning</button>` : ''}
        ${toggle}
        ${o.lat ? `<button type="button" class="btn small" data-o="${esc(o.key)}">Vis på kort</button>` : ''}</div>
    </article>`;
}

// Google Street View at the offer's address: the keyless embed Google's own "Embed a map" makes, plus a plain link.
const ll = o => `${(+o.lat).toFixed(6)},${(+o.lng).toFixed(6)}`;
const svLink = o => `https://www.google.com/maps/@?api=1&map_action=pano&viewpoint=${ll(o)}`;
const streetView = o => `<iframe class="photo sv" title="Street View: ${esc(o.street)}" loading="lazy" referrerpolicy="no-referrer-when-downgrade" allowfullscreen
  src="https://www.google.com/maps/embed?pb=!6m6!1m5!2m2!1d${(+o.lat).toFixed(6)}!2d${(+o.lng).toFixed(6)}!4f0!5f1"></iframe>`;

const TABS = { list: ['tabList', 'list', ''], offers: ['tabOffers', 'offers', '#tilbud'], accepted: ['tabAcc', 'accepted', '#accepterede-tilbud'], past: ['tabPast', 'past', '#tidligere-tilbud'] };
function showTab(t) {
  tab = TABS[t] ? t : 'list';
  for (const [k, [btn, panel]] of Object.entries(TABS)) { $(btn).setAttribute('aria-selected', k === tab); $(panel).hidden = k !== tab; }
  $('wl').hidden = tab !== 'list' || !waitlist.length;
  $(TABS[tab][0]).scrollIntoView?.({ block: 'nearest', inline: 'nearest' }); // tabs scroll sideways on phones
  try { history.replaceState(null, '', TABS[tab][2] || location.pathname); } catch {}
  renderMap(true);
}

function renderWaitlist() {
  $('wl').hidden = !waitlist.length || tab !== 'list';
  if (!waitlist.length) return;
  const n = waitlist.filter(w => w.number > 0).map(w => w.number);
  $('wlCount').textContent = `(${waitlist.length} lejemål i ${new Set(waitlist.map(w => w.departmentKey)).size} afdelinger${n.length ? ', bedst nr. ' + Math.min(...n) : ''})`;
  $('wlBody').innerHTML = `<table><thead><tr><th>Afdeling</th><th>Vær.</th><th>m²</th><th>Husleje</th><th>Nr.</th></tr></thead><tbody>${
    [...waitlist].sort((a, b) => (a.number || 1e9) - (b.number || 1e9)).map(w => `<tr><td>${esc(w.department)}<div class="d">${esc(w.zip)} ${esc(w.city)}</div></td><td>${w.rooms}</td><td>${Math.round(w.sqm)}</td><td class="num">${kr(w.rent)}</td><td class="num"><b>${w.number || '–'}</b></td></tr>`).join('')
  }</tbody></table><p class="d">Nr. er din plads i køen (PrioNo fra boligøen.dk). * i listen betyder et tilsvarende lejemål i samme afdeling, ikke præcis det ledige.</p>`;
}

function renderList() {
  if (!deps.length) { $('list').innerHTML = '<div class="empty">Ingen lejemål passer til filtrene.</div>'; return; }
  $('list').innerHTML = deps.map(d => { const isOpen = open.has(d.key); return `<article class="card${d.key === sel ? ' on' : ''}${isOpen ? '' : ' collapsed'}" data-k="${esc(d.key)}" aria-expanded="${isOpen}">
    <h3><span>${esc(d.name)}</span><span class="chev" aria-hidden="true"></span></h3><div class="meta">${esc(d.zip)} ${esc(d.city)} · ${esc(d.company)} · ${d.short ? 'Kort ventetid, ingen enkelte lejemål listet' : d.rows.length + ' lejemål'}</div>
    ${d.rows.length ? `<div class="d mv">Indflytning ${esc(moveSummary(d.rows))}</div>` : ''}
    <div class="more">
    ${/^https:\/\/boligoen\.dk\//.test(d.image || '') ? `<img class="photo" src="${esc(d.image)}" alt="${esc(d.name)}" loading="lazy" decoding="async" onerror="this.remove()">` : ''}
    ${d.rows.sort((a, b) => a.rent - b.rent).map(r => `<div class="ten">
      <div>${r.kinds.map(k => `<span class="tag" style="background:${KIND[k][1]}">${KIND[k][0]}</span>`).join('')}${esc(r.address)}${queueTag(r.queue)}</div><div class="p">${kr(r.rent)}</div>
      <div class="d">${esc(r.type)}, ${r.rooms} vær., ${r.sqm} m²${r.elevator ? ', elevator' : ''}<br>Indflytning ${esc(r.moveIn || 'ukendt')}${r.limitedUntil ? ', slutdato ' + esc(r.limitedUntil) : ''}${planLinks(r)}<br><span class="lid" title="Lejemåls-ID: boligselskab_afdeling_lejemål (${esc(r.company)}, afd. ${r.departmentNo}, lejemål ${r.tenancyNo})">${esc(r.id)}</span></div>
      <div class="p d">netto ${kr(r.rentNet)}<br>dep. ${kr(r.deposit)}</div></div>`).join('')}
    ${d.pets ? `<div class="meta" style="margin-top:6px">Husdyr: ${esc(d.pets)}</div>` : ''}
    ${links(d)}</div></article>`; }).join('');
}

// "Afdelingens side" (own site) and the department's search page on boligoen.dk.
function links(d) {
  const a = [d.url ? `<a href="${esc(d.url)}" target="_blank" rel="noopener">Afdelingens side</a>` : '',
    d.cno && d.dno ? `<a href="https://boligoen.dk/soeg-bolig/?cno=${encodeURIComponent(d.cno)}&amp;dno=${encodeURIComponent(d.dno)}" target="_blank" rel="noopener">boligoen.dk</a>` : ''].filter(Boolean);
  return a.length ? `<div style="margin-top:6px">${a.join(' · ')}</div>` : '';
}

// Distinct move-in dates, earliest first: "01-12-2026, 15-12-2026 og 2 andre".
function moveSummary(rs) {
  const ds = [...new Set(rs.map(r => r.moveIn).filter(Boolean))].sort((a, b) => pd(a) - pd(b));
  if (!ds.length) return 'ukendt';
  return ds.length <= 3 ? ds.join(', ') : `${ds.slice(0, 2).join(', ')} og ${ds.length - 2} andre`;
}

// On the offer tabs the map shows that tab's offers, each on its own street address.
function renderOfferMap(fit) {
  const pts = [], fill = { offers: '#c0392b', accepted: '#16865a', past: '#7f8c8d' }[tab];
  ({ offers, accepted, past }[tab] || []).filter(o => o.lat && o.lng).forEach(o => {
    const on = o.key === selOffer;
    L.circleMarker([o.lat, o.lng], { radius: 10, color: on ? '#000' : '#fff', weight: on ? 3 : 1.5, fillColor: fill, fillOpacity: .9 })
      .bindTooltip(`${esc(o.atAddress ? o.street : o.department)} · ${esc(o.zip)} ${esc(o.city)}<br>${o.rooms} vær., ${o.sqm} m² · ${kr(o.rentTotal)}${o.atAddress ? '' : '<br><i>Afdelingens placering</i>'}`)
      .on('click', () => pickOffer(o.key, true))
      .addTo(layer);
    pts.push([o.lat, o.lng]);
  });
  if (fit && pts.length) map.fitBounds(pts, { padding: [40, 40], maxZoom: 16 });
}

function pickOffer(k, scroll) {
  selOffer = k;
  renderOffers(); renderMap(false);
  if (scroll) document.querySelector(`.card[data-o="${CSS.escape(k)}"]`)?.scrollIntoView({ behavior: 'smooth', block: 'nearest' });
}

function renderMap(fit) {
  layer.clearLayers();
  if (tab !== 'list') return renderOfferMap(fit);
  const pts = [];
  deps.filter(d => d.lat && d.lng).forEach(d => {
    const on = d.key === sel;
    const img = /^https:\/\/boligoen\.dk\//.test(d.image || '') ? `<img class="tip-photo" src="${esc(d.image)}" alt="">` : '';
    const m = L.circleMarker([d.lat, d.lng], { radius: 7 + Math.sqrt(Math.max(1, d.rows.length)) * 3, color: on ? '#000' : '#fff', weight: on ? 3 : 1.5, fillColor: color(d), fillOpacity: .9 })
      .bindTooltip(`${img}${esc(d.name)}${d.rows.length ? ` · ${d.rows.length} lejemål fra ${kr(Math.min(...d.rows.map(r => r.rent)))}` : ' · kort ventetid'}`)
      .on('click', () => pick(d.key, true));
    m.addTo(layer); pts.push([d.lat, d.lng]);
  });
  if (fit && pts.length) map.fitBounds(pts, { padding: [30, 30], maxZoom: 13 });
}

function pick(k, scroll) {
  sel = sel === k ? null : k;
  if (sel) open.add(k);
  renderList(); renderMap(false);
  if (sel && scroll) document.querySelector(`.card[data-k="${CSS.escape(k)}"]`)?.scrollIntoView({ behavior: 'smooth', block: 'nearest' });
}

$('list').addEventListener('click', e => {
  if (e.target.closest('a')) return;
  const c = e.target.closest('.card'); if (!c) return;
  const k = c.dataset.k;
  // Folded: unfold and select. Unfolded: a click on the header folds it again; elsewhere just (de)selects.
  if (!open.has(k)) { open.add(k); sel = null; }
  else if (e.target.closest('h3, .meta, .mv')) { open.delete(k); if (sel === k) sel = null; renderList(); renderMap(false); return; }
  pick(k, false);
  const d = deps.find(x => x.key === c.dataset.k);
  if (sel && d?.lat) { map.setView([d.lat, d.lng], Math.max(map.getZoom(), 14)); if (innerWidth <= 820) $('map').scrollIntoView({ behavior: 'smooth', block: 'center' }); }
});
$('filters').addEventListener('input', e => { if (e.target.id === 'fComp') fillDepts(); update(true); });
$('filters').addEventListener('submit', e => e.preventDefault());
for (const [id, key, attr] of [['fKind', 'kinds', 'k'], ['fType', 'types', 't']])
  $(id).addEventListener('click', e => {
    const b = e.target.closest('.chip'); if (!b) return;
    const v = b.dataset[attr], s = st[key];
    s.has(v) ? s.delete(v) : s.add(v);
    b.setAttribute('aria-pressed', s.has(v)); update(true);
  });
$('reset').onclick = () => {
  ['fRooms', 'fSqm'].forEach(i => $(i).value = $(i).min);
  ['fRent', 'fDep'].forEach(i => $(i).value = $(i).max);
  $('fArea').value = ''; $('fMove').value = ''; $('fComp').value = ''; $('fId').value = ''; fillDepts(); $('fDept').value = ''; $('fElev').checked = $('fPerm').checked = $('fQueue').checked = false;
  st.kinds = new Set(Object.keys(KIND)); st.types = new Set(rows.map(r => r.type));
  document.querySelectorAll('.chip').forEach(b => b.setAttribute('aria-pressed', 'true'));
  update(true);
};
$('refresh').onclick = () => load(true);
$('tabList').onclick = () => showTab('list');
$('tabOffers').onclick = () => showTab('offers');
$('tabPast').onclick = () => showTab('past');
$('tabAcc').onclick = () => showTab('accepted');
for (const id of ['offers', 'past', 'accepted']) $(id).addEventListener('click', e => {
  const sv = e.target.closest('button[data-sv]');
  const t = e.target.closest('button[data-tl]');
  if (t) { checkTimeLimit(t.dataset.tl); return; }
  if (sv) { const k = sv.dataset.sv; shown.has(k) ? shown.delete(k) : shown.add(k); renderOffers(); return; }
  const b = e.target.closest('button[data-o]'); if (!b) return;
  const o = [...offers, ...past, ...accepted].find(x => x.key === b.dataset.o); if (!o) return;
  pickOffer(o.key, false);
  map.setView([o.lat, o.lng], 17);
  if (innerWidth <= 820) $('map').scrollIntoView({ behavior: 'smooth', block: 'center' });
});
if (location.hash === '#tilbud') showTab('offers');
else if (location.hash === '#tidligere-tilbud') showTab('past');
else if (location.hash === '#accepterede-tilbud') showTab('accepted');
if (matchMedia('(max-width:820px)').matches) $('filtersWrap').open = false;
if ('serviceWorker' in navigator) navigator.serviceWorker.register('sw.js').catch(() => {});
load(false);
}
