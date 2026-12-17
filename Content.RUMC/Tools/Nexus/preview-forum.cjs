// An offline, synthetic staff thread. No embeds, scripts or external links are taken from the payload.
'use strict';
const fs = require('node:fs');
const path = require('node:path');
const [source, target] = process.argv.slice(2);
if (!source || !target || path.resolve(source) === path.resolve(target))
  throw Error('Укажите входной JSON и отдельный выходной HTML.');
const cards = JSON.parse(fs.readFileSync(source, 'utf8').replace(/^\uFEFF/, ''));
if (!Array.isArray(cards) || !cards.length || cards.some(card => !card || !Array.isArray(card.rows) ||
    card.rows.some(row => !Array.isArray(row) || row.some(button => typeof button?.label !== 'string'))))
  throw Error('Ожидается результат ForumCardsTests.PreviewForum.');
const [head, ...lines] = cards;

const escape = text => String(text ?? '').replace(/[&<>"']/g, c =>
  ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' })[c]);

function markdown(value) {
  // Support only the emphasis and backslash escapes used by these embeds.
  let html = '', strong = false;
  for (const token of String(value ?? '').split(/(\\[^\n]|\*\*)/g)) {
    if (token === '**') {
      html += strong ? '</strong>' : '<strong>';
      strong = !strong;
    } else html += escape(token.length === 2 && token[0] === '\\' ? token[1] : token);
  }
  return html + (strong ? '</strong>' : '');
}

const paths = {
  nexus: 'M3 19V5l18 14V5M3 14l6-5M15 16l6-5',
  lock: 'M5 10h14v11H5zM8 10V7a4 4 0 0 1 8 0v3M12 14v3',
  player: 'M8 8a4 4 0 1 1 8 0a4 4 0 1 1-8 0M5 21v-2a7 5 0 0 1 14 0v2',
  staff: 'M9 5l-6 6 6 6M3 11h10q8 0 8 8',
  ack: 'M2 12l5 5L18 6m-7 9 2 2L23 7',
  system: 'M12 21a9 9 0 1 1 0-18a9 9 0 0 1 0 18M12 11v5m0-9v.4',
  down: 'M12 4v16m-6-6 6 6 6-6',
  up: 'M12 20V4m-6 6 6-6 6 6',
  close: 'M6 6l12 12M6 18 18 6',
};
const icon = name => `<svg aria-hidden="true" viewBox="0 0 24 24"><path d="${paths[name]}"/></svg>`;
function type(card) {
  const author = String(card.author ?? '');
  if (author.startsWith('Игрок')) return 'player';
  if (author.startsWith('Ответ игроку')) return 'staff';
  if (author.startsWith('Только для админов')) return 'lock';
  if (author.startsWith('Приём подтверждён')) return 'ack';
  return 'system';
}
const group = card => ['player', 'staff'].includes(type(card)) ? 'chat' : 'internal';
const color = value => /^#[0-9a-f]{6}$/i.test(String(value)) ? String(value) : '#8496AC';
function stamp(value) {
  const date = new Date(value);
  return Number.isNaN(date.getTime()) ? '' : date.toLocaleTimeString('ru-RU', {
    hour: '2-digit', minute: '2-digit', timeZone: 'Europe/Moscow',
  });
}

function controls(card) {
  return card.rows.map(row => '<div class="row">' + row.map(button => {
    const style = ['Primary', 'Danger', 'Success'].includes(button.style) ? button.style : 'Secondary';
    return `<button type="button" class="action ${style}">${escape(button.label)}</button>`;
  }).join('') + '</div>').join('');
}
function render(card, header = false) {
  const kind = header ? 'summary' : type(card);
  // The transport removes the trailing deduplication marker before posting to Discord.
  const footer = String(card.footer ?? '').replace(/ · [^·\r\n]+$/u, '').replace(/^nx\.[\w.-]+$/, '');
  const time = stamp(card.timestamp);
  const fields = (Array.isArray(card.fields) ? card.fields : []).map(field =>
    `<h3>${escape(field.name)}</h3><div class="body">${markdown(field.value)}</div>`).join('');
  return `<article class="${kind}" ${header ? '' : 'data-group="' + group(card) + '"'}
      style="--accent:${color(card.color)}">
    <div class="embed">
      <div class="line"><strong>${header ? '' : icon(kind)}${escape(card.author || card.name)}</strong></div>
      ${card.title ? '<h2>' + escape(card.title) + '</h2>' : ''}
      <div class="body">${markdown(card.description)}</div>${fields}
      <div class="context">${escape(footer)}${time && footer ? ' · ' : ''}<time>${time}</time></div>
    </div>
    ${controls(card)}
  </article>`;
}

function view() {
  const get = id => document.getElementById(id);
  const entries = Array.from(document.querySelectorAll('article[data-group]'));
  const filters = document.querySelectorAll('[data-filter]');
  for (const button of filters) button.addEventListener('click', () => {
    for (const other of filters) other.setAttribute('aria-pressed', other === button ? 'true' : 'false');
    for (const entry of entries)
      entry.hidden = button.dataset.filter !== 'all' && button.dataset.filter !== entry.dataset.group;
  });
  get('latest').addEventListener('click', () => {
    const last = entries.filter(entry => !entry.hidden).at(-1);
    last?.scrollIntoView({ block: 'end' });
    last?.animate([{ opacity: 0.6 }, { opacity: 1 }], { duration: 300 });
  });

  // Even the confirmation screen is local. No input, request or write operation is available.
  const demos = new Map([
    ['Ответить игроку', ['Ответ игроку · Mistral', 'Проверяю внешний шлюз. Останься у внутренней двери, пожалуйста.', 'Проверить ответ']],
    ['Служебный комментарий', ['Только для админов', 'Проверю питание внешнего шлюза. Игрок ждёт у внутренней двери.', 'Проверить комментарий']],
    ['Взять', ['Взять ахелп №42', 'За тобой закрепится обращение Mistral. Игрок по-прежнему ждёт ответа.']],
    ['Взять и подтвердить', ['Подтвердить приём', 'Ты возьмёшь ахелп. Игрок увидит подтверждение приёма и сможет дождаться ответа.']],
    ['Передать', ['Передать ахелп', 'Текущий ответственный — Fox. В личной карточке можно выбрать другого администратора.']],
    ['Назначить', ['Назначить ответственного', 'В личной карточке выбери администратора, который возьмёт это обращение.']],
    ['Освободить', ['Освободить ахелп', 'Обращение вернётся в список свободных. Переписка сохранится.']],
    ['Закрыть', ['Причина закрытия · видна игроку', 'Питание восстановлено. Игрок подтвердил, что шлюз открывается.', 'Проверить причину']],
    ['Открыть заново', ['Вернуть в работу', 'В личной карточке укажи причину повторного открытия.']],
    ['Карточка', ['Ахелп №42 · Mistral', 'Последний вопрос — о внешнем шлюзе. В личной карточке доступны история диалога и действия по твоим правам.']],
    ['Профиль', ['Mistral · В игре', 'Алекс Морган · Пилот десантного челнока\nОбщее время в игре — 74 ч 42 мин.']],
    ['События', ['События игрока · Раунд №5310', '19:19:47  Алекс Морган использует карту доступа.\n19:20:03  Алекс Морган пытается открыть шлюз.']],
    ['Заметки', ['Заметки · Mistral', 'У этого игрока пока нет заметок.']],
    ['Наказания', ['Наказания · Mistral', 'Действующих ограничений нет.']],
  ]);
  const dialog = get('demo');
  for (const button of document.querySelectorAll('.action')) button.addEventListener('click', () => {
    const [title, body, next] = demos.get(button.textContent) || ['Личная карточка', 'Действие доступно в Discord.'];
    get('demo-title').textContent = title;
    get('demo-body').textContent = body;
    get('review').hidden = !next;
    get('review').textContent = next || '';
    get('review').onclick = () => {
      get('demo-title').textContent = 'Пример подтверждения';
      get('demo-body').textContent = title + '\n\n' + body + '\n\nЭто демонстрация. Ничего не отправлено.';
      get('review').hidden = true;
      get('back').focus();
    };
    dialog.showModal();
  });
  get('close').addEventListener('click', () => dialog.close());
  get('back').addEventListener('click', () => dialog.close());
  dialog.addEventListener('click', event => { if (event.target === dialog) dialog.close(); });
}

const html = `<!doctype html>
<html lang="ru"><head>
<meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
<meta http-equiv="Content-Security-Policy" content="default-src 'none'; script-src 'unsafe-inline'; style-src 'unsafe-inline'; base-uri 'none'; form-action 'none'">
<title>RuCM Nexus · Ахелп в Discord</title>
<style>
*{box-sizing:border-box}
:root{color-scheme:dark;font:15px/1.45 "Segoe UI",system-ui,sans-serif;color:#e5e7ee;background:#0d1017}
body{margin:0;padding:24px 0;background:radial-gradient(ellipse at top,#19383970,transparent 52%),#0d1017}
main{width:min(390px,100%);margin:auto;background:#1a1c24;border:1px solid #373b46;border-radius:22px;overflow:hidden;box-shadow:0 12px 50px #0005}
header,.line,.row,nav,.bottom,.brand,.dialog-head,button,a,.line strong{display:flex;align-items:center}
header,.line,.bottom,.dialog-head{justify-content:space-between}
header{padding:16px;background:#20232d;border-bottom:1px solid #363943;gap:8px}
.brand{gap:10px;font-size:16px;font-weight:700;letter-spacing:-.3px}
.brand>svg{width:37px;height:37px;color:#75efdc;background:#213e40;padding:6px;border-radius:12px}
.brand small{display:flex;align-items:center;gap:4px;color:#afb5c2;font-size:12px;font-weight:500;letter-spacing:0}
.brand small svg{width:12px;height:12px}
.tag{color:#83ddd1;background:#1c3c3e;border:1px solid #305354;border-radius:7px;padding:4px 8px;font-size:11px;letter-spacing:.7px;font-weight:700}
svg{display:block;width:17px;height:17px;fill:none;stroke:currentColor;stroke-width:1.9;stroke-linecap:round;stroke-linejoin:round;flex:none}
article{margin:16px 13px 20px;overflow-wrap:anywhere}
.summary{margin-top:14px;margin-bottom:16px}
.embed{padding:13px 13px 10px 14px;border-left:4px solid var(--accent);border-radius:5px 11px 11px 5px;background:#262934}
.lock .embed{background:#302940}
.ack .embed,.system .embed{background:#222936}
.line{gap:6px;font-size:13px;color:color-mix(in srgb,var(--accent),white 33%);margin-bottom:6px}
.line strong{gap:6px;font-weight:650}
time{font-variant-numeric:tabular-nums}
h2,h3{margin:0 0 6px;font-size:22px;letter-spacing:-.45px;color:#fff}
h3{font-size:15px;letter-spacing:0;margin-top:8px}
.body,#demo-body{white-space:pre-wrap;overflow-wrap:anywhere}
.body strong{font-weight:650;color:#fff}
.summary .body{font-size:14px;color:#cbd0dc}
.summary .body>strong:first-child{color:#ffd48d}
.context{font-size:12px;color:#b4bac8;margin-top:7px}
.lock .context{color:#d3bee9}
.row{margin-top:6px;gap:6px;flex-wrap:wrap}
button,a{font:600 13px/1.25 "Segoe UI",system-ui,sans-serif;cursor:pointer;color:#f5f6fb;justify-content:center;gap:6px;
  min-height:36px;border:0;border-radius:7px;background:#373b48;padding:7px 12px;text-decoration:none}
button:hover,a:hover{filter:brightness(1.18)}
button:focus-visible,a:focus-visible{outline:2px solid #94eeea;outline-offset:2px}
button:active,a:active{transform:translateY(1px)}
.Primary{background:#5362e7}
.Danger{background:#b93043}
.Success{background:#147553}
nav{padding:7px 11px;background:#151820;gap:3px;border-block:1px solid #323640}
nav button,nav a,.bottom a,.dialog-head button{background:transparent;color:#c1c6d4;padding:6px 9px;font-size:12.5px}
nav button[aria-pressed=true]{background:#333947;color:white}
nav button:last-child{margin-left:auto}
nav span{color:#b4becf;font-size:11px}
.bottom{border-top:1px solid #333744;color:#b2b8c5;font-size:12px;padding:9px 11px 9px 16px}
.bottom a{color:#80dfce;flex:none}
dialog{background:#222631;color:inherit;width:min(360px,calc(100% - 24px));padding:0;border-radius:15px;border:1px solid #49515d}
dialog::backdrop{background:#080910b8;backdrop-filter:blur(3px)}
.dialog-content{padding:15px 17px 18px}
dialog h2{font-size:19px;margin:9px 0}
#demo-body{background:#191c23;padding:14px;border-radius:8px}
dialog p{font-size:12px;color:#bec5d2}
dialog button{padding-inline:10px}
[hidden]{display:none!important}
@media(max-width:415px){body{padding:0}main{border:0;border-radius:0}article{margin-inline:11px}}
@media(max-width:355px){.action{font-size:12px;padding-inline:8px}nav button{padding-inline:6px}}
</style></head>
<body><main id="top">
<header><div class="brand">${icon('nexus')}<div>RuCM Nexus<small>${icon('lock')}Форум ахелпов</small></div></div><span class="tag">ДЕМО</span></header>
${render(head, true)}
<nav aria-label="Показать сообщения">
  <button data-filter="all" aria-pressed="true">Все <span>${lines.length}</span></button>
  <button data-filter="chat" aria-pressed="false">Диалог <span>${lines.filter(x => group(x)==='chat').length}</span></button>
  <button data-filter="internal" aria-pressed="false">Служебные <span>${lines.filter(x => group(x)==='internal').length}</span></button>
  <button id="latest" aria-label="Последняя реплика" title="Последняя реплика">${icon('down')}</button>
</nav>
<section aria-label="История обращения">${lines.map(line => render(line)).join('')}</section>
<div class="bottom"><span>Вымышленные данные · Без отправки</span><a href="#top">Наверх ${icon('up')}</a></div>
</main>
<dialog id="demo" aria-labelledby="demo-title"><div class="dialog-content">
<div class="dialog-head"><span class="tag">ЛИЧНАЯ КАРТОЧКА · ДЕМО</span><button id="close" aria-label="Закрыть">${icon('close')}</button></div>
<h2 id="demo-title"></h2><div id="demo-body"></div><p>В Discord бот сверит актуальное состояние обращения и твои права. Здесь все данные вымышлены.</p>
<div class="row"><button id="review" class="Primary"></button><button id="back">К треду</button></div>
</div></dialog>
<script>(${view.toString()})();</script></body></html>`;

fs.writeFileSync(target, html, 'utf8');
console.log(path.resolve(target), cards.length, 'карточек');
