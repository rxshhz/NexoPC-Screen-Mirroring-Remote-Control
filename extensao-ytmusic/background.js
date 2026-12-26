// NexoPC — ponte entre o app do PC e a aba do YouTube Music.
//
// O app do PC (NexoPC.exe) recebe os pedidos do celular (buscar, início, biblioteca,
// tocar) e os repassa para cá por uma conexão local (só neste PC, com senha). Aqui eles são
// entregues à aba do YouTube Music, que faz o pedido com o login que já está no navegador.
// O login nunca sai do Chrome: só a resposta (listas de músicas) volta para o app.
// A pasta instalada junto com o app tem o config.js; a do código-fonte (GitHub) não tem. Sem ele a
// extensão não liga em nada: em vez de falhar calada, abre uma página que mostra a pasta certa.
try { importScripts('config.js'); } catch (e) {}
const READY = typeof PR_TOKEN !== 'undefined' && !!PR_TOKEN;
if (!READY) {
  chrome.runtime.onInstalled.addListener(() => chrome.tabs.create({ url: 'pasta-errada.html' }));
}

const SERVER = READY ? 'ws://127.0.0.1:' + PR_PORT + '/ext?token=' + encodeURIComponent(PR_TOKEN) : '';
const YTM = 'https://music.youtube.com/*';
let ws = null, retries = 0, retryTimer = 0;

function connect() {
  if (!READY) return;
  if (ws && ws.readyState <= 2) return; // fechando: o onclose dela agenda a próxima
  clearTimeout(retryTimer);
  try { ws = new WebSocket(SERVER); } catch (e) { scheduleRetry(); return; }
  ws.onopen = () => {
    retries = 0;
    send({ t: 'hello', version: chrome.runtime.getManifest().version });
  };
  ws.onmessage = e => {
    let req;
    try { req = JSON.parse(e.data); } catch (err) { return; }
    handle(req);
  };
  ws.onclose = () => { ws = null; scheduleRetry(); };
  ws.onerror = () => {};
}

// App fechado: tenta de novo com intervalo crescente (até 30 s), sem gastar recursos.
function scheduleRetry() {
  clearTimeout(retryTimer);
  retryTimer = setTimeout(connect, Math.min(30000, 2000 * ++retries));
}

function send(obj) {
  if (ws && ws.readyState === 1) ws.send(JSON.stringify(obj));
}

// Mantém a conexão (e este service worker) ativa enquanto o Chrome estiver aberto.
setInterval(() => {
  if (ws && ws.readyState === 1) send({ t: 'keepalive' });
  else connect();
}, 20000);

chrome.runtime.onStartup.addListener(connect);
chrome.runtime.onInstalled.addListener(connect);
// A página do YouTube Music avisa ao carregar e a cada 25 s: com o app fechado, este service worker
// dorme em ~30 s e leva junto os timers acima; o aviso o acorda e ele tenta conectar de novo.
chrome.runtime.onMessage.addListener(msg => { if (msg && msg.t === 'hello') connect(); });
connect();

async function handle(req) {
  if (!req || typeof req.id !== 'number') return;
  try {
    const tabs = await chrome.tabs.query({ url: YTM });
    if (!tabs.length) return reply(req.id, false, null, 'YT_CLOSED');
    // Prefere a aba que está tocando, depois a ativa.
    const tab = tabs.find(t => t.audible) || tabs.find(t => t.active) || tabs[0];
    const res = await ask(tab.id, req);
    if (!res) throw new Error('A página do YouTube Music não respondeu');
    reply(req.id, !!res.ok, res.data, res.error);
  } catch (e) {
    reply(req.id, false, null, (e && e.message) || String(e));
  }
}

// Aba aberta antes da extensão ser instalada não tem a ponte: injeta e tenta de novo.
async function ask(tabId, req) {
  const msg = { id: req.id, cmd: req.cmd, args: req.args || {} };
  try {
    return await chrome.tabs.sendMessage(tabId, msg);
  } catch (e) {
    if (!/Receiving end does not exist|Could not establish connection/i.test(String(e && e.message))) throw e;
    await chrome.scripting.executeScript({ target: { tabId }, files: ['page.js'], world: 'MAIN' });
    await chrome.scripting.executeScript({ target: { tabId }, files: ['content.js'] });
    return await chrome.tabs.sendMessage(tabId, msg);
  }
}

function reply(id, ok, data, error) {
  // "id" vai primeiro: o app identifica a resposta só por ele.
  send({ id, ok, data: data === undefined ? null : data, error: error || null });
}
