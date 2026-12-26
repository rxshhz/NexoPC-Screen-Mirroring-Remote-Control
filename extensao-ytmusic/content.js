// NexoPC — repassa os pedidos da extensão para a página do YouTube Music (page.js)
// e devolve as respostas. Fica isolado da página: só troca mensagens com ela.
(function () {
  if (window.__prContent) return;
  window.__prContent = true;

  chrome.runtime.onMessage.addListener((msg, sender, sendResponse) => {
    if (!msg || typeof msg.id !== 'number') return;
    const id = msg.id;
    const onReply = e => {
      if (e.source !== window || !e.data || e.data.__pr !== 'res' || e.data.id !== id) return;
      window.removeEventListener('message', onReply);
      clearTimeout(timer);
      sendResponse({ ok: e.data.ok, data: e.data.data, error: e.data.error });
    };
    const timer = setTimeout(() => {
      window.removeEventListener('message', onReply);
      sendResponse({ ok: false, error: 'A página do YouTube Music demorou para responder' });
    }, 14000);
    window.addEventListener('message', onReply);
    window.postMessage({ __pr: 'req', id, cmd: msg.cmd, args: msg.args }, location.origin);
    return true; // resposta assíncrona
  });

  // Acorda a extensão (e a conexão com o app) quando o YouTube Music abre e enquanto a aba existir:
  // sem isto, abrir o app do PC depois do YouTube Music não reconectava.
  let helloTimer = 0;
  function hello() {
    try {
      // Extensão recarregada ou removida: este script ficou órfão ("Extension context invalidated") e para.
      if (!chrome.runtime || !chrome.runtime.id) { clearInterval(helloTimer); return; }
      chrome.runtime.sendMessage({ t: 'hello' }).catch(() => {});
    } catch (e) { clearInterval(helloTimer); }
  }
  helloTimer = setInterval(hello, 25000);
  hello();
})();
