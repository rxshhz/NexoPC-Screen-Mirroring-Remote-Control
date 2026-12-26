// NexoPC — roda DENTRO da página do YouTube Music (mesmo contexto do site).
// Faz os pedidos do iPhone (buscar, início, biblioteca, detalhes, tocar) usando a sessão
// que já está logada no navegador, e devolve listas simples: título, subtítulo, capa e
// o código para tocar/abrir cada item.
//
// O YouTube Music não tem API pública: os formatos abaixo foram conferidos com as respostas
// reais do site. Se o Google mudar o site, é aqui que se ajusta.
(function () {
  if (window.__prBridge) return;
  window.__prBridge = true;

  const ORIGIN = 'https://music.youtube.com';
  const sleep = ms => new Promise(r => setTimeout(r, ms));

  // ------------------------------------------------------------ pedidos ao YouTube Music
  const cfg = key => {
    const y = window.ytcfg;
    if (!y) return undefined;
    return y.get ? y.get(key) : (y.data_ || {})[key];
  };

  function cookie(name) {
    const m = document.cookie.match(new RegExp('(?:^|; )' + name.replace(/[.$?*|{}()[\]\\/+^]/g, '\\$&') + '=([^;]*)'));
    return m ? decodeURIComponent(m[1]) : null;
  }
  const loggedIn = () => !!(cookie('SAPISID') || cookie('__Secure-3PAPISID'));

  async function sha1(text) {
    const buf = await crypto.subtle.digest('SHA-1', new TextEncoder().encode(text));
    return Array.from(new Uint8Array(buf), b => b.toString(16).padStart(2, '0')).join('');
  }

  // Mesmo cabeçalho de autorização que o próprio site usa quando você está logado.
  async function authorization() {
    const sapisid = cookie('SAPISID') || cookie('__Secure-3PAPISID');
    if (!sapisid) return null;
    const ts = Math.floor(Date.now() / 1000);
    return 'SAPISIDHASH ' + ts + '_' + (await sha1(ts + ' ' + sapisid + ' ' + ORIGIN));
  }

  async function innertube(endpoint, body, extraQuery) {
    const context = cfg('INNERTUBE_CONTEXT');
    if (!context) throw new Error('O YouTube Music ainda está carregando no PC');
    const headers = {
      'Content-Type': 'application/json',
      'X-Goog-AuthUser': String(cfg('SESSION_INDEX') || 0),
      'X-Origin': ORIGIN,
      'X-Youtube-Client-Name': String(cfg('INNERTUBE_CONTEXT_CLIENT_NAME') || 67),
      'X-Youtube-Client-Version': cfg('INNERTUBE_CLIENT_VERSION') || ''
    };
    const visitor = cfg('VISITOR_DATA');
    if (visitor) headers['X-Goog-Visitor-Id'] = visitor;
    const auth = await authorization();
    if (auth) headers['Authorization'] = auth;
    const r = await fetch('/youtubei/v1/' + endpoint + '?prettyPrint=false' + (extraQuery || ''), {
      method: 'POST', credentials: 'same-origin', headers,
      body: JSON.stringify(Object.assign({ context }, body || {}))
    });
    if (!r.ok) throw new Error('O YouTube Music respondeu com erro ' + r.status);
    return r.json();
  }

  // ------------------------------------------------------------ leitura das respostas
  const text = t => t ? (t.simpleText || (t.runs || []).map(r => r.text).join('')) : '';

  function find(o, key, depth) {
    depth = depth || 0;
    if (!o || typeof o !== 'object' || depth > 40) return undefined;
    if (Object.prototype.hasOwnProperty.call(o, key)) return o[key];
    for (const k in o) {
      const v = find(o[k], key, depth + 1);
      if (v !== undefined) return v;
    }
    return undefined;
  }

  function findAll(o, key, out, depth) {
    out = out || [];
    depth = depth || 0;
    if (!o || typeof o !== 'object' || depth > 60) return out;
    if (Array.isArray(o)) { o.forEach(x => findAll(x, key, out, depth + 1)); return out; }
    for (const k in o) {
      if (k === key) out.push(o[k]);
      else findAll(o[k], key, out, depth + 1);
    }
    return out;
  }

  function endpoint(e) {
    if (!e) return {};
    if (e.watchEndpoint) return { videoId: e.watchEndpoint.videoId, playlistId: e.watchEndpoint.playlistId };
    if (e.watchPlaylistEndpoint) return { playlistId: e.watchPlaylistEndpoint.playlistId };
    if (e.browseEndpoint) return { browseId: e.browseEndpoint.browseId, pageType: find(e.browseEndpoint, 'pageType') };
    return {};
  }

  // Maior capa disponível até 544 px (nítida no iPhone sem pesar).
  function thumb(o) {
    const list = find(o, 'thumbnails');
    if (!list || !list.length) return null;
    let best = list[0];
    for (const t of list) if ((t.width || 0) <= 544 && (t.width || 0) >= (best.width || 0)) best = t;
    let url = best.url || '';
    if (url.startsWith('//')) url = 'https:' + url;
    return { url, wide: best.width && best.height ? best.width / best.height > 1.3 : false };
  }

  // Primeira palavra do subtítulo indica o tipo ("Música • Artista • Álbum").
  const LABELS = {
    'música': 'song', 'song': 'song', 'vídeo': 'video', 'video': 'video',
    'álbum': 'album', 'album': 'album', 'single': 'album', 'ep': 'album',
    'artista': 'artist', 'artist': 'artist', 'perfil': 'artist', 'profile': 'artist',
    'playlist': 'playlist', 'episódio': 'episode', 'episode': 'episode', 'podcast': 'podcast'
  };
  const NOISE = /(\bvezes\b|visualiza|\bviews?\b|\bplays?\b)/i;
  const DURATION = /^\d{1,2}(:\d{2}){1,2}$/;

  function build(o) {
    let parts = [];
    o.subtitles.forEach(s => s && s.split(' • ').forEach(p => { p = p.trim(); if (p) parts.push(p); }));
    let type = parts.length ? LABELS[parts[0].toLowerCase()] : undefined;
    if (type) parts = parts.slice(1);
    let duration = o.duration || '';
    const seen = new Set();
    parts = parts.filter(p => {
      if (!duration && DURATION.test(p)) { duration = p; return false; }
      // O canal às vezes vem repetido ("Rockin’1000 • Rockin'1000"): mostra uma vez só.
      const k = p.toLowerCase().replace(/[’‘`]/g, "'");
      if (seen.has(k)) return false;
      seen.add(k);
      return !NOISE.test(p) || /ouvintes|listeners/i.test(p);
    });

    const nav = o.nav || {}, play = o.play || {};
    const pageType = nav.pageType || '';
    const videoId = nav.videoId || play.videoId || o.videoId || null;
    const browseId = nav.browseId || null;
    const playlistId = nav.playlistId || play.playlistId || null;
    if (!videoId && !browseId && !playlistId) return null; // ex.: botão "Nova playlist"
    if (!type) {
      if (/ALBUM/.test(pageType)) type = 'album';
      else if (/ARTIST|USER_CHANNEL/.test(pageType)) type = 'artist';
      else if (/PLAYLIST/.test(pageType)) type = 'playlist';
      else if (videoId) type = o.thumb && o.thumb.wide ? 'video' : 'song';
      else type = 'playlist';
    }
    return {
      type,
      title: o.title || '',
      subtitle: parts.join(' • '),
      thumb: o.thumb ? o.thumb.url : null,
      wide: !!(o.thumb && o.thumb.wide),
      duration,
      videoId: browseId && type !== 'song' && type !== 'video' ? null : videoId,
      playlistId,
      browseId: type === 'song' || type === 'video' ? null : browseId
    };
  }

  function fromList(r) {
    const cols = (r.flexColumns || []).map(c => (c.musicResponsiveListItemFlexColumnRenderer || {}).text);
    const first = cols[0] && cols[0].runs && cols[0].runs[0];
    const fixed = r.fixedColumns && r.fixedColumns[0] && r.fixedColumns[0].musicResponsiveListItemFixedColumnRenderer;
    return build({
      title: text(cols[0]),
      subtitles: cols.slice(1).map(text),
      thumb: thumb(r.thumbnail),
      nav: endpoint((first && first.navigationEndpoint) || r.navigationEndpoint),
      play: endpoint(find(r.overlay, 'playNavigationEndpoint')),
      videoId: r.playlistItemData && r.playlistItemData.videoId,
      duration: fixed ? text(fixed.text) : ''
    });
  }

  function fromCard(r) {
    return build({
      title: text(r.title),
      subtitles: [text(r.subtitle)],
      thumb: thumb(r.thumbnailRenderer || r.thumbnail),
      nav: endpoint(r.navigationEndpoint),
      play: endpoint(find(r.thumbnailOverlay, 'playNavigationEndpoint'))
    });
  }

  function fromTopResult(card) {
    const first = card.title && card.title.runs && card.title.runs[0];
    return build({
      title: text(card.title),
      subtitles: [text(card.subtitle)],
      thumb: thumb(card.thumbnail),
      nav: endpoint((first && first.navigationEndpoint) || card.onTap),
      play: endpoint(find(card.thumbnailOverlay, 'playNavigationEndpoint') || card.onTap)
    });
  }

  const unique = items => {
    const seen = new Set();
    return items.filter(i => {
      if (!i) return false;
      const k = i.type + '|' + (i.videoId || i.browseId || i.playlistId);
      if (seen.has(k)) return false;
      seen.add(k);
      return true;
    });
  };

  function shelvesOf(data) {
    return findAll(data, 'musicCarouselShelfRenderer').map(s => {
      const contents = s.contents || [];
      const items = unique(contents.map(c =>
        c.musicTwoRowItemRenderer ? fromCard(c.musicTwoRowItemRenderer)
          : c.musicResponsiveListItemRenderer ? fromList(c.musicResponsiveListItemRenderer) : null));
      const layout = contents[0] && contents[0].musicResponsiveListItemRenderer ? 'list' : 'cards';
      return { title: text(find(s.header, 'title')), layout, items };
    }).filter(s => s.items.length);
  }

  // ------------------------------------------------------------ fila do player
  // A fila fica no estado interno do próprio site (o mesmo que o painel "A seguir" mostra).
  function queueState() {
    const q = document.querySelector('ytmusic-player-queue');
    if (!q || !q.getState) throw new Error('A fila ainda não está pronta no PC');
    return q.getState();
  }
  const panel = i => i && (i.playlistPanelVideoRenderer ||
    (i.playlistPanelVideoWrapperRenderer && find(i.playlistPanelVideoWrapperRenderer.primaryRenderer, 'playlistPanelVideoRenderer')));

  // Curtidas feitas daqui: o site só atualiza o próprio estado quando o clique é nele.
  const likedHere = {};
  function likeOf(state, videoId) {
    if (videoId in likedHere) return likedHere[videoId];
    const s = state && state.likeStatus && state.likeStatus.videos && state.likeStatus.videos[videoId];
    return s === 'LIKE' ? true : s ? false : null;
  }

  function fromPanel(r, index, state) {
    const by = text(r.longBylineText).split(' • ').map(p => p.trim())
      .filter(p => p && !NOISE.test(p) && !/gostei|likes?\b/i.test(p));
    return {
      type: 'song', index, title: text(r.title), subtitle: (by.length ? by : [text(r.shortBylineText)]).slice(0, 2).join(' • '),
      thumb: (thumb(r.thumbnail) || {}).url || null, duration: text(r.lengthText),
      videoId: r.videoId || null, playlistId: null, browseId: null, liked: likeOf(state, r.videoId)
    };
  }

  // Executa um comando de menu do site (ex.: "Tocar a seguir") exatamente como o clique faz.
  async function menuCommand(endpoint) {
    const item = document.createElement('ytmusic-menu-service-item-renderer');
    item.style.display = 'none';
    (document.querySelector('ytmusic-app') || document.body).appendChild(item);
    try {
      const behavior = item.polymerController && item.polymerController.ytmusicServiceMenuItemBehavior;
      if (!behavior) throw new Error('O YouTube Music do PC mudou: atualize a extensão');
      await behavior.handleCommand(endpoint);
    } finally {
      setTimeout(() => item.remove(), 3000);
    }
  }

  // ------------------------------------------------------------ comandos
  const commands = {
    ping() {
      return { loggedIn: loggedIn(), path: location.pathname };
    },

    async search(args) {
      const data = await innertube('search', { query: String(args.q || '').slice(0, 200) });
      const sections = find(data, 'sectionListRenderer');
      let top = null;
      const items = [];
      ((sections && sections.contents) || []).forEach(c => {
        if (c.musicCardShelfRenderer) {
          top = fromTopResult(c.musicCardShelfRenderer);
          findAll(c.musicCardShelfRenderer.contents, 'musicResponsiveListItemRenderer').forEach(r => items.push(fromList(r)));
        } else {
          findAll(c, 'musicResponsiveListItemRenderer').forEach(r => items.push(fromList(r)));
        }
      });
      return { query: args.q, top, items: unique(items) };
    },

    async home() {
      let data = await innertube('browse', { browseId: 'FEmusic_home' });
      const shelves = shelvesOf(data);
      // O início vem em partes: busca mais duas para ter mais prateleiras.
      for (let i = 0; i < 2; i++) {
        const next = find(data, 'nextContinuationData');
        if (!next || !next.continuation) break;
        const token = encodeURIComponent(next.continuation);
        data = await innertube('browse', {}, '&ctoken=' + token + '&continuation=' + token + '&type=next');
        shelvesOf(data).forEach(s => shelves.push(s));
      }
      return { loggedIn: loggedIn(), shelves };
    },

    async library() {
      if (!loggedIn()) return { loggedIn: false, items: [] };
      const data = await innertube('browse', { browseId: 'FEmusic_liked_playlists' });
      const items = unique(findAll(data, 'musicTwoRowItemRenderer').map(fromCard));
      if (!items.some(i => i.browseId === 'VLLM')) {
        var PT = /^pt/i.test(document.documentElement.lang || 'pt'); // o idioma do próprio YouTube Music
        items.unshift({ type: 'playlist', title: PT ? 'Músicas curtidas' : 'Liked songs', subtitle: PT ? 'Playlist automática' : 'Auto playlist', thumb: null,
                        duration: '', videoId: null, playlistId: 'LM', browseId: 'VLLM' });
      }
      return { loggedIn: true, items };
    },

    // Página de playlist, álbum ou artista.
    async browse(args) {
      const id = String(args.id || '');
      const data = await innertube('browse', { browseId: id });
      const headerKey = ['musicResponsiveHeaderRenderer', 'musicDetailHeaderRenderer', 'musicImmersiveHeaderRenderer',
                         'musicVisualHeaderRenderer', 'musicEditablePlaylistDetailHeaderRenderer'].find(k => find(data, k));
      const h = headerKey ? find(data, headerKey) : null;
      const header = h ? {
        title: text(h.title),
        subtitle: [text(h.subtitle), text(h.straplineTextOne), text(h.secondSubtitle)].filter(Boolean).join(' • '),
        thumb: (thumb(h.thumbnail || h.foregroundThumbnail) || {}).url || null,
        artist: headerKey === 'musicImmersiveHeaderRenderer' || headerKey === 'musicVisualHeaderRenderer'
      } : { title: '', subtitle: '', thumb: null, artist: false };

      const tracks = unique(findAll(data, 'musicResponsiveListItemRenderer').map(fromList));
      // "Tocar": o botão do próprio cabeçalho; senão a playlist inteira; senão a 1ª faixa.
      let playAll = h ? endpoint(find(h, 'watchPlaylistEndpoint') ? { watchPlaylistEndpoint: find(h, 'watchPlaylistEndpoint') }
                                 : find(h, 'watchEndpoint') ? { watchEndpoint: find(h, 'watchEndpoint') } : null) : {};
      if (!playAll.playlistId && !playAll.videoId) {
        if (id.startsWith('VL')) playAll = { playlistId: id.slice(2) };
        else if (tracks[0]) playAll = { videoId: tracks[0].videoId, playlistId: tracks[0].playlistId };
      }
      return { id, header, playAll, tracks, shelves: shelvesOf(data) };
    },

    // Fila atual: o que já tocou, o que está tocando, o que vem a seguir e a reprodução automática.
    queue() {
      const state = queueState(), q = state.queue || {};
      const list = (q.items || []).map((it, i) => { const r = panel(it); return r ? fromPanel(r, i, state) : null; }).filter(Boolean);
      const auto = (q.automixItems || []).slice(0, 25).map((it, i) => { const r = panel(it); return r ? fromPanel(r, i, state) : null; }).filter(Boolean);
      return { current: typeof q.selectedItemIndex === 'number' ? q.selectedItemIndex : -1, items: list, automix: auto };
    },

    // Pula para um item da fila sem desmontá-la (como tocar nele no painel do site).
    async queuePlay(args) {
      const state = queueState(), q = state.queue || {};
      const source = args.auto ? q.automixItems : q.items;
      const r = panel(source && source[args.index | 0]);
      if (!r || r.videoId !== args.videoId) throw new Error('A fila mudou no PC: atualize a lista');
      const app = document.querySelector('ytmusic-app');
      app.dispatchEvent(new CustomEvent('yt-navigate', { bubbles: true, composed: true, detail: { endpoint: r.navigationEndpoint } }));
      for (let i = 0; i < 25; i++) {
        await sleep(100);
        if (location.href.includes(r.videoId)) break;
      }
      return { ok: true };
    },

    // "Tocar a seguir" (next = true) ou "Adicionar à fila" (no fim).
    async queueAdd(args) {
      const videoId = String(args.videoId || '');
      if (!videoId) throw new Error('Nada para adicionar');
      await menuCommand({ queueAddEndpoint: {
        queueTarget: { videoId, onEmptyQueue: { watchEndpoint: { videoId } } },
        queueInsertPosition: args.next ? 'INSERT_AFTER_CURRENT_VIDEO' : 'INSERT_AT_END'
      } });
      return { ok: true };
    },

    // Se o site ainda não sabe (músicas que não tocaram), pergunta ao YouTube Music.
    async likeStatus(args) {
      const videoId = String(args.videoId || '');
      let state = null;
      try { state = queueState(); } catch (e) {}
      let liked = likeOf(state, videoId);
      if (liked === null && loggedIn()) {
        const b = find(await innertube('next', { videoId }), 'likeButtonRenderer');
        if (b && b.likeStatus) liked = b.likeStatus === 'LIKE';
      }
      return { liked, loggedIn: loggedIn() };
    },

    // Curtir / remover curtida (vai para "Músicas curtidas" da sua conta).
    async like(args) {
      if (!loggedIn()) throw new Error('Entre na sua conta no YouTube Music do PC para curtir');
      const videoId = String(args.videoId || '');
      await innertube(args.on ? 'like/like' : 'like/removelike', { target: { videoId } });
      likedHere[videoId] = !!args.on;
      return { liked: !!args.on };
    },

    // Toca no player desta aba, sem recarregar a página (como um clique no próprio site).
    async play(args) {
      const videoId = args.videoId || null, playlistId = args.playlistId || null;
      if (!videoId && !playlistId) throw new Error('Nada para tocar');
      const url = '/watch?' + [videoId && 'v=' + videoId, playlistId && 'list=' + playlistId].filter(Boolean).join('&');
      const command = {
        commandMetadata: { webCommandMetadata: { url, webPageType: 'WEB_PAGE_TYPE_WATCH', rootVe: 3832 } }
      };
      if (videoId) command.watchEndpoint = playlistId ? { videoId, playlistId } : { videoId };
      else command.watchPlaylistEndpoint = { playlistId };

      const target = videoId || playlistId;
      const app = document.querySelector('ytmusic-app');
      if (app) app.dispatchEvent(new CustomEvent('yt-navigate', { bubbles: true, composed: true, detail: { endpoint: command } }));
      for (let i = 0; i < 25; i++) {
        await sleep(100);
        if (location.href.includes(target)) return { mode: 'instant' };
      }
      // Reserva: se o site não aceitou a troca direta, abre o endereço (recarrega a página).
      location.assign(url);
      return { mode: 'reload' };
    }
  };

  window.addEventListener('message', async e => {
    if (e.source !== window || !e.data || e.data.__pr !== 'req') return;
    const { id, cmd, args } = e.data;
    let reply;
    try {
      if (!commands[cmd]) throw new Error('Comando desconhecido: ' + cmd);
      reply = { __pr: 'res', id, ok: true, data: await commands[cmd](args || {}) };
    } catch (err) {
      reply = { __pr: 'res', id, ok: false, error: (err && err.message) || String(err) };
    }
    window.postMessage(reply, location.origin);
  });
})();
