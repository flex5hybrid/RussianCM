// Standalone preview of synthetic Discord.Net payloads, with no external assets.
const fs = require('node:fs');
const path = require('node:path');
const input = path.resolve(process.argv[2] || path.join(__dirname, 'nexus-preview.json'));
const output = path.resolve(process.argv[3] || path.join(__dirname, 'nexus-preview.html'));
const cards = JSON.parse(fs.readFileSync(input, 'utf8').replace(/^\uFEFF/, ''));
if (!Array.isArray(cards) || !cards.length || cards.some(c => !c.name || !Array.isArray(c.rows)))
  throw Error('Ожидается непустой массив примеров с названиями и рядами кнопок.');

function preview(cards) {
  const byId = id => document.getElementById(id);
  const escape = value => String(value ?? '').replace(/[&<>"']/g, c =>
    ({ '&':'&amp;', '<':'&lt;', '>':'&gt;', '"':'&quot;', "'":'&#39;' })[c]);
  function timestamp(epoch, style) {
    const date = new Date(Number(epoch) * 1000);
    if (!Number.isFinite(date.getTime())) return epoch;
    let label;
    if (style === 'R') {
      const seconds = (date.getTime() - Date.now()) / 1000;
      const units = [[31557600, 'year'], [2592000, 'month'], [86400, 'day'], [3600, 'hour'], [60, 'minute'], [1, 'second']];
      const [divisor, unit] = units.find(([size]) => size <= Math.abs(seconds)) || units.at(-1);
      label = new Intl.RelativeTimeFormat('ru', { numeric:'auto' }).format(Math.round(seconds / divisor), unit);
    } else {
      const format = {
        t: {timeStyle:'short'}, T:{timeStyle:'medium'}, d:{dateStyle:'short'}, D:{dateStyle:'long'},
        f: {dateStyle:'long', timeStyle:'short'}, F:{dateStyle:'full', timeStyle:'short'}
      };
      label = date.toLocaleString('ru-RU', format[style] || format.f);
    }
    return '<time title="' + escape(date.toLocaleString('ru-RU')) + '">' + escape(label) + '</time>';
  }

  function markdown(text) {
    let html = '', strong = false;
    for (const token of String(text ?? '').split(/(\\[^\n]|\*\*|<t:-?\d{1,12}(?::[tTdDfFR])?>|`[^`\n]+`)/g)) {
      if (token.startsWith('\\') && token.length === 2) html += escape(token[1]);
      else if (token === '**') {
        html += strong ? '</strong>' : '<strong>';
        strong = !strong;
      } else if (/^<t:-?\d{1,12}(?::[tTdDfFR])?>$/.test(token)) {
        const [, epoch, style] = token.slice(1,-1).split(':');
        html += timestamp(epoch, style);
      } else if (token.length > 2 && token.startsWith('`') && token.endsWith('`')) {
        html += '<code>' + escape(token.slice(1,-1)) + '</code>';
      } else html += escape(token);
    }
    return html + (strong ? '</strong>' : '');
  }

  function controls(item) {
    const destinations = {'К очереди':0, 'К обращению №42':1, 'Ответить игроку':2, 'Профиль игрока':3,
      'Мой профиль':4, 'К профилю':4, 'Допуск к ролям':5, 'Отмена':1, 'Уведомления':index === 4 ? 18 : 6,
      'События игрока':7, 'Мой доступ':9, 'Вернуться':index >= 10 ? 4 : 0, 'Сервер':10,
      'Статистика':11, 'К статистике':11, 'Карьера':12, 'К карьере':12, 'Персонажи':13,
      'К персонажам':4, 'Мой ахелп':14, 'Мои заявки':15, 'Заявки':15, 'К заявкам':15,
      'Правила RuCM':16, 'Пилот десантного челнока':5, 'К списку':15, 'Раунды и места':10,
      'Открытый профиль игрока':19, 'Курсы GOVFOR':20, 'Учебные материалы GOVFOR':20};
    if (item.style === 'Menu') {
      return '<details><summary>' + escape(item.label) + '</summary><ul>' +
        (item.options || []).map(x => {
          const target = x.startsWith('№42') ? 1 : x.startsWith('№73') ? 17 :
              Object.hasOwn(destinations, x) ? destinations[x] : null;
          return '<li>' + (target == null ? escape(x) :
            '<button data-screen="' + target + '">' + escape(x) + '</button>') + '</li>';
        }).join('') + '</ul></details>';
    }
    const kind = ['Primary','Secondary','Danger','Success','Link'].includes(item.style) ? item.style : 'Secondary';
    const next = Object.hasOwn(destinations, item.label) ? destinations[item.label] : null;
    return '<button ' + (next == null ? 'disabled' : 'data-screen="'+next+'"') + ' class="' + kind + '">' + escape(item.label) + (kind === 'Link' ? ' ↗' : '') + '</button>';
  }
  let index = 0;
  function show(next) {
    index = (next + cards.length) % cards.length;
    const c = cards[index];
    const part = (tag, text) => text ? '<' + tag + '>' + markdown(text) + '</' + tag + '>' : '';
    byId('card').style.borderColor = /^#[\da-f]{6}$/i.test(c.color) ? c.color : '#28A99C';
    const portrait = c.portrait && /^[a-zA-Z0-9+/=]+$/.test(c.portrait)
      ? '<img alt="Игровой портрет" src="data:image/png;base64,' + c.portrait + '">' : '';
    byId('card').innerHTML = portrait + part('header',c.author) + part('h2',c.title) + part('p',c.description)
      + (c.fields || []).map(f => '<section>' + part('h3',f.name) + part('p',f.value) + '</section>').join('')
      + part('footer',c.footer);
    byId('controls').innerHTML = c.rows.map(row => '<div>' + row.map(controls).join('') + '</div>').join('');
    byId('screens').value = String(index);
    byId('number').textContent = (index + 1) + ' / ' + cards.length;
    Array.from(byId('tabs').children).forEach((tab, i) => tab.setAttribute('aria-current', i === index ? 'page' : 'false'));
    const active = byId('tabs').children[index];
    if (active) byId('tabs').scrollTop = active.offsetTop - byId('tabs').clientHeight / 2;
    window.scrollTo(0,0);
  }
  cards.forEach((card,i) => {
    const tab = document.createElement('button');
    tab.innerHTML = '<span>' + String(i + 1).padStart(2,'0') + '</span>' + escape(card.name);
    tab.addEventListener('click', () => show(i));
    byId('tabs').append(tab);
    byId('screens').add(new Option(card.name, i));
  });
  byId('controls').onclick = e => {
    const button = e.target.closest('[data-screen]');
    if (button) show(Number(button.dataset.screen));
  };
  byId('screens').onchange = e => show(Number(e.target.value));
  byId('prev').onclick = () => show(index - 1);
  byId('next').onclick = () => show(index + 1);
  window.addEventListener('keydown', e => {
    if (e.target.tagName === 'SELECT' || e.ctrlKey || e.metaKey || e.altKey) return;
    if (e.key === 'ArrowLeft') show(index - 1);
    if (e.key === 'ArrowRight') show(index + 1);
  });
  const start = Number.parseInt(location.hash.slice(1),10);
  show(Number.isInteger(start) && start >= 0 ? start : 4);
}

const html = `<!doctype html>
<html lang="ru"><head>
<meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1">
<meta http-equiv="Content-Security-Policy" content="default-src 'none'; img-src data:; script-src 'unsafe-inline'; style-src 'unsafe-inline'; base-uri 'none'; form-action 'none'">
<title>RuCM Nexus · Карточки Discord</title>
<style>
*{box-sizing:border-box}
:root{color-scheme:dark;--ink:#f2f4f7;--muted:#a9b0bd;--accent:#78dbcc;--line:#ffffff1a}
body{margin:0;color:var(--ink);font:15px/1.45 'Segoe UI',system-ui,sans-serif;background:radial-gradient(ellipse at 70% 8%,#19333166,transparent 58%),#111316;min-height:100vh}
button,select{font:inherit;color:inherit;border:none;cursor:pointer;background:none}
button:focus-visible,select:focus-visible,summary:focus-visible{outline:2px solid var(--accent);outline-offset:3px}
main{width:min(870px,94%);display:grid;grid-template-columns:minmax(210px,1fr) minmax(0,432px);gap:clamp(25px,6vw,78px);align-items:start;margin:auto;padding:clamp(32px,8vh,92px) 0}
aside{position:sticky;top:24px}
.brand{font-weight:700;letter-spacing:-.3px;font-size:19px;display:flex;align-items:center;gap:11px}
.brand svg{height:31px;width:31px;color:var(--accent)}
h1{font-size:clamp(26px,3vw,34px);line-height:1.1;letter-spacing:-1.1px;margin:27px 0 15px}
.hint{color:var(--muted);max-width:330px;font-size:14px;line-height:1.55;margin:0}
nav{display:grid;gap:4px;margin-top:20px;position:relative;max-height:max(220px,calc(100vh - 280px));overflow-y:auto;scrollbar-width:thin}
nav button{display:flex;align-items:center;gap:14px;padding:12px 14px;text-align:left;border-radius:10px;border:1px solid transparent;color:#c5cbd6;font-weight:600}
nav button span{font-size:12px;color:#969faa;font-variant-numeric:tabular-nums}
nav button:hover,.bar button:hover{background:#ffffff09}
nav [aria-current=page]{background:#295d552f;color:var(--ink);border-color:#64cbbb46}
nav [aria-current=page] span{color:var(--accent)}
nav [aria-current=page]::after{content:"";display:block;width:6px;height:6px;background:var(--accent);margin-left:auto;border-radius:100%}
.bar{display:flex;gap:8px;align-items:center;margin-bottom:12px}
.bar button,select{height:38px;border-radius:9px;border:1px solid var(--line);background:#22262a}
.bar button{display:grid;place-items:center;flex:0 0 38px;font:19px/1 Arial}
.bar b{font-weight:500;letter-spacing:.1px;font-size:14px;color:var(--muted);margin-right:auto}
#number{font-size:13px;font-variant-numeric:tabular-nums;color:#c2c8d1;margin-right:5px}
select{display:none;min-width:0;padding:0 9px;flex:1}
article{min-width:0}
.message{background:#242429;border:1px solid var(--line);border-radius:18px;padding:18px;box-shadow:0 17px 72px #00000029;font-family:'Segoe UI',system-ui,sans-serif}
#card{padding:14px 16px 16px;background:#303036;border-radius:5px;border-left:4px solid;line-height:1.42;font-size:14px;white-space:pre-wrap;overflow-wrap:anywhere;color:#d9dce2}
#card header{font-size:13px;color:#e5e7ee;font-weight:600;margin-bottom:6px}
#card img{width:24%;max-width:90px;float:right;margin:0 0 8px 8px;border-radius:6px;image-rendering:pixelated}
#card h2,#card h3,#card p{margin:0}
#card h2{color:#fff;font-size:18px;font-weight:700;margin-bottom:5px;line-height:1.35}
#card h3{font-weight:650;font-size:14px;color:#fff;margin-bottom:2px}
#card strong{color:#f3f5f8;font-weight:650}
#card section{margin-top:13px}
#card footer{margin-top:14px;font-size:12px;color:#bfc3cc}
time,code{border-radius:4px;background:#ffffff14;padding:1px 3px;font-size:.95em}
code{font-family:Consolas,monospace;background:#202025}
#controls>div{display:flex;align-items:stretch;flex-wrap:wrap;gap:7px;margin-top:8px}
#controls button{font-size:13px;background:#474751;font-weight:600;border-radius:7px;padding:8px 13px;color:white;line-height:1.4;min-height:35px;cursor:default;opacity:1;overflow-wrap:anywhere}
#controls .Primary{background:#5865f2}
#controls .Success{background:#248046}
#controls .Danger{background:#c22d38}
#controls [data-screen]{cursor:pointer}
#controls [data-screen]:hover{filter:brightness(1.3)}
details{width:100%;background:#1b1b20;border-radius:7px;border:1px solid var(--line);color:#c9cbd1}
summary{padding:10px 12px;cursor:pointer;list-style:none;display:flex;align-items:center;justify-content:space-between;font-size:14px}
summary::-webkit-details-marker{display:none}
summary::after{content:"";width:7px;height:7px;transform:rotate(45deg);border-right:2px solid;border-bottom:2px solid;margin:0 4px 4px 12px}
details[open] summary::after{transform:rotate(225deg);margin:4px 4px 0 12px}
ul{list-style:none;margin:0;padding:4px;border-top:1px solid var(--line)}
li{font-size:14px;padding:7px;overflow-wrap:anywhere}
.note{font-size:13px;color:var(--muted);margin:15px 3px 0}
@media(max-width:735px){
 main{display:block;width:min(100%,412px);padding:21px 13px 36px}
 aside{position:static;margin:0 0 16px}
 .brand{font-size:17px}.brand svg{width:24px;height:24px}
 h1{font-size:23px;margin:14px 0 6px}
 .hint{font-size:13px;max-width:none;line-height:1.45}
 nav,.bar b,#number{display:none}select{display:block}
 .bar button,select{height:42px}
 .message{padding:11px;border-radius:12px}
 #card{padding:12px}
 #controls button{padding:8px 11px}
}
</style></head>
<body><main>
<aside>
<div class="brand"><svg aria-hidden="true" viewBox="0 0 32 32" fill="none" stroke="currentColor" stroke-width="3" stroke-linejoin="round"><path d="M4 26V6l24 20V6M4 18l9-8M19 22l9-8"/></svg>RuCM Nexus</div>
<h1>Карточки Discord</h1>
<p class="hint">Локальный просмотр на вымышленных данных. Страница работает без сети и ничего не записывает.</p>
<nav id="tabs" aria-label="Примеры"></nav>
</aside>
<article>
<div class="bar"><b>Мобильный вид</b><select aria-label="Выбрать пример" id="screens"></select><span id="number"></span>
<button id="prev" aria-label="Предыдущий пример">←</button><button id="next" aria-label="Следующий пример">→</button></div>
<div class="message" aria-live="polite"><div id="card"></div><div id="controls"></div></div>
<div class="note">Выбери экран сверху или перейди по кнопкам карточки. Действия с игровыми данными отключены. В Discord расположение кнопок может отличаться.</div>
</article></main>
<script>(${preview.toString()})(${JSON.stringify(cards).replace(/</g,'\\u003c')});</script>
</body></html>`;
fs.writeFileSync(output, html, 'utf8');
console.log(output, cards.length, 'screens');
