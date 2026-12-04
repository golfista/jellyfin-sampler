/* cantv Social (was cantv Comments) — web client widget (Jellyfin 12.4 + Abyss). Injected by File Transformation. */
(function () {
  'use strict';
  if (window.__cantvComments) return;
  window.__cantvComments = true;

  var VERSION = (function () {
    try { return new URL(document.currentScript.src).searchParams.get('v') || '0'; } catch (e) { return '0'; }
  })();
  var ES = (navigator.language || '').toLowerCase().indexOf('es') === 0;
  var PANEL_W = 380;

  // ------------------------------------------------------------------ strings
  var STR = {
    en: {
      openApp: 'Open in app', openAppFail: 'Couldn\'t open the app',
      siTitle: 'Sign in another device', siIntro: 'Make a one-time link or QR code that signs the Selfish app on another device in to this profile, with the same limits. It works once, within 10 minutes.',
      siWarn: 'Use it only for your own devices. Anyone who has the link can sign in as you until it\'s used or expires; giving it to someone else is sharing your account.',
      siMake: 'Make a link', siCopy: 'Copy link', siCopied: 'Copied', siExpires: 'Expires in {0}', siCancel: 'Cancel', siCancelAll: 'Cancel all open links',
      siUsed: 'Used {0}', siUsedOn: 'Used {0} on {1}', siSignOut: 'Sign out that device', siSignedOut: 'Signed out', siOpen: 'Open, expires in {0}',
      siList: 'Your recent links', siNone: 'No open or recently used links.', siFail: 'Couldn\'t make a link', siScan: 'Scan with the other device, or send yourself the link.',
      hsTitle: 'Sign in to Selfish?', hsAsk: 'A device calling itself “{0}” wants to sign in to Selfish as {1}.', hsAskNoName: 'A device wants to sign in to Selfish as {0}.',
      hsOnly: 'Only continue if you just started this from Selfish on your own device.', hsYes: 'Sign in', hsNo: 'Cancel', hsOpening: 'Opening Selfish… You can close this tab.', hsFail: 'Couldn\'t confirm the sign-in. Start again from the app.',
      comments: 'Comments', social: 'Sampler', write: 'Write a comment…', reply: 'Reply', post: 'Post', cancel: 'Cancel', save: 'Save',
      addTs: 'Add timestamp', spoiler: 'Spoiler', nsfw: 'NSFW', general: 'Whole show (no episode)', allEps: 'All episodes (whole show)',
      newest: 'Newest', oldest: 'Oldest', byTime: 'By timestamp', empty: 'No comments yet — be the first.',
      more: 'Load more', edit: 'Edit', del: 'Delete', delQ: 'Delete this comment?', yes: 'Yes', no: 'No', report: 'Report', block: 'Block', blockQ: 'Block {0}? You won\'t see their comments.', blockedT: '{0} is blocked',
      edited: 'edited', history: 'Edit history', current: 'current', version: 'Version', show: 'Show',
      notWatched: 'Spoiler: you haven\'t watched this yet', future: 'Spoiler: later in the episode', futureMovie: 'Spoiler: later in the movie',
      nsfwCover: 'NSFW — tap to show', manual: 'Marked as a spoiler', deleted: '[deleted]', repliesHidden: '{0} replies hidden (spoilers)', replyHidden: '1 reply hidden (spoiler)',
      yourRating: 'Your rating', clear: 'Clear', tier1: 'Ass', tier2: 'Bad', tier3: 'I like it', tier4: 'I love it',
      notInt: 'Not interested', notIntH: 'Not interested', onlyYou: 'Only you can see this. These never show up in your recommendations.', undo: 'Show it again', readOnly: 'This account can read comments but not post.', banned: 'You can\'t post right now.',
      reasons: { spam: 'Spam', harassment: 'Harassment', spoiler_not_marked: 'Unmarked spoiler', should_be_nsfw: 'Should be NSFW', inappropriate: 'Inappropriate', other: 'Other' },
      reported: 'Thanks, reported.', markNsfw: 'Mark NSFW', unmarkNsfw: 'Unmark NSFW', badTs: 'Use mm:ss or h:mm:ss',
      panelTitle: 'Comments', belowMode: 'Show under the seek bar', now: 'now', upcoming: 'Coming up at {0}', at: 'at {0}',
      replies: '{0} replies', oneReply: '1 reply', close: 'Close', episodePick: 'Episode', jumpTo: 'Play from {0}',
      err: 'Something went wrong', s: 'S', e: 'E', pinned: 'Pinned', pin: 'Pin', unpin: 'Unpin', like: 'Like', dislike: 'Dislike', react: 'React', more2: 'More', top: 'Top', onSeekbar: 'Show comments on the seek bar', showMine: 'Show my rating',
      nowWatching: 'Watching now', stats: 'Stats', thisMonth: 'this month', allTime: 'all time', titles: 'titles watched', anime: 'anime',
      binge: 'longest binge ({0})', bingeing: 'Currently bingeing', commentsH: 'Comments', cCount: 'comments', cLikes: 'likes received',
      cReacts: 'reactions received', topRated: 'Top rated', ratingsH: 'Recent ratings', favorites: 'Favorites', watchHistory: 'Watch history',
      privateProfile: 'This profile is private', lastSeen: 'active {0} ago', joinSync: 'Join {0}', joined: 'Joined their SyncPlay group',
      taste: '{0}% taste match', tasteTip: 'Based on {0} titles you both rated', youHide: 'Some sections are hidden from others (your settings).',
      adminSees: 'You see sections this user hid from others because you are an admin.', nothingYet: 'Nothing to show yet.', privacy: 'Privacy settings', activeNow: 'active now'
    },
    es: {
      openApp: 'Abrir en la app', openAppFail: 'No se pudo abrir la app',
      siTitle: 'Iniciar sesión en otro dispositivo', siIntro: 'Crea un enlace o código QR de un solo uso que inicia sesión en la app Selfish de otro dispositivo con este perfil y sus mismos límites. Funciona una vez, durante 10 minutos.',
      siWarn: 'Úsalo solo para tus propios dispositivos. Quien tenga el enlace puede entrar como tú hasta que se use o caduque; dárselo a otra persona es compartir tu cuenta.',
      siMake: 'Crear un enlace', siCopy: 'Copiar enlace', siCopied: 'Copiado', siExpires: 'Caduca en {0}', siCancel: 'Cancelar', siCancelAll: 'Cancelar todos los enlaces abiertos',
      siUsed: 'Usado {0}', siUsedOn: 'Usado {0} en {1}', siSignOut: 'Cerrar sesión en ese dispositivo', siSignedOut: 'Sesión cerrada', siOpen: 'Abierto, caduca en {0}',
      siList: 'Tus enlaces recientes', siNone: 'No hay enlaces abiertos ni usados hace poco.', siFail: 'No se pudo crear el enlace', siScan: 'Escanéalo con el otro dispositivo o envíate el enlace.',
      hsTitle: '¿Iniciar sesión en Selfish?', hsAsk: 'Un dispositivo que dice llamarse «{0}» quiere iniciar sesión en Selfish como {1}.', hsAskNoName: 'Un dispositivo quiere iniciar sesión en Selfish como {0}.',
      hsOnly: 'Continúa solo si acabas de empezar esto desde Selfish en tu propio dispositivo.', hsYes: 'Iniciar sesión', hsNo: 'Cancelar', hsOpening: 'Abriendo Selfish… Ya puedes cerrar esta pestaña.', hsFail: 'No se pudo confirmar el inicio de sesión. Empieza otra vez desde la app.',
      comments: 'Comentarios', social: 'Sampler', write: 'Escribe un comentario…', reply: 'Responder', post: 'Publicar', cancel: 'Cancelar', save: 'Guardar',
      addTs: 'Añadir minuto', spoiler: 'Spoiler', nsfw: 'NSFW', general: 'Toda la serie (sin episodio)', allEps: 'Todos los episodios (toda la serie)',
      newest: 'Más nuevos', oldest: 'Más antiguos', byTime: 'Por minuto', empty: 'Sin comentarios todavía — sé el primero.',
      more: 'Cargar más', edit: 'Editar', del: 'Borrar', delQ: '¿Borrar este comentario?', yes: 'Sí', no: 'No', report: 'Reportar', block: 'Bloquear', blockQ: '¿Bloquear a {0}? No verás sus comentarios.', blockedT: '{0} está bloqueado',
      edited: 'editado', history: 'Historial de ediciones', current: 'actual', version: 'Versión', show: 'Mostrar',
      notWatched: 'Spoiler: todavía no lo has visto', future: 'Spoiler: más adelante en el episodio', futureMovie: 'Spoiler: más adelante en la película',
      nsfwCover: 'NSFW — toca para ver', manual: 'Marcado como spoiler', deleted: '[borrado]', repliesHidden: '{0} respuestas ocultas (spoilers)', replyHidden: '1 respuesta oculta (spoiler)',
      yourRating: 'Tu calificación', clear: 'Quitar', tier1: 'Basura', tier2: 'Mala', tier3: 'Me gusta', tier4: 'Me encanta',
      notInt: 'No me interesa', notIntH: 'No me interesa', onlyYou: 'Solo tú puedes ver esto. Nunca aparecen en tus recomendaciones.', undo: 'Volver a mostrar', readOnly: 'Esta cuenta puede leer comentarios pero no publicar.', banned: 'No puedes publicar ahora.',
      reasons: { spam: 'Spam', harassment: 'Acoso', spoiler_not_marked: 'Spoiler sin marcar', should_be_nsfw: 'Debería ser NSFW', inappropriate: 'Inapropiado', other: 'Otro' },
      reported: 'Gracias, reportado.', markNsfw: 'Marcar NSFW', unmarkNsfw: 'Quitar NSFW', badTs: 'Usa mm:ss o h:mm:ss',
      panelTitle: 'Comentarios', belowMode: 'Mostrar bajo la barra', now: 'ahora', upcoming: 'Viene en {0}', at: 'en {0}',
      replies: '{0} respuestas', oneReply: '1 respuesta', close: 'Cerrar', episodePick: 'Episodio', jumpTo: 'Reproducir desde {0}',
      err: 'Algo salió mal', s: 'T', e: 'E', pinned: 'Fijado', pin: 'Fijar', unpin: 'Quitar fijado', like: 'Me gusta', dislike: 'No me gusta', react: 'Reaccionar', more2: 'Más', top: 'Destacados', onSeekbar: 'Mostrar comentarios en la barra', showMine: 'Mostrar mi calificación',
      nowWatching: 'Viendo ahora', stats: 'Estadísticas', thisMonth: 'este mes', allTime: 'en total', titles: 'títulos vistos', anime: 'anime',
      binge: 'maratón más larga ({0})', bingeing: 'Maratoneando', commentsH: 'Comentarios', cCount: 'comentarios', cLikes: 'me gusta recibidos',
      cReacts: 'reacciones recibidas', topRated: 'Mejor calificados', ratingsH: 'Calificaciones recientes', favorites: 'Favoritos', watchHistory: 'Historial',
      privateProfile: 'Este perfil es privado', lastSeen: 'activo hace {0}', joinSync: 'Unirse a {0}', joined: 'Te uniste a su grupo de SyncPlay',
      taste: '{0}% de afinidad', tasteTip: 'Según {0} títulos que ambos calificaron', youHide: 'Algunas secciones están ocultas para los demás (tu configuración).',
      adminSees: 'Ves secciones que este usuario ocultó porque eres admin.', nothingYet: 'Nada que mostrar todavía.', privacy: 'Privacidad', activeNow: 'activo ahora'
    }
  };
  var L = ES ? STR.es : STR.en;
  function fmt(s) { var a = arguments; return s.replace(/\{(\d)\}/g, function (_, i) { return a[+i + 1]; }); }

  // ------------------------------------------------------------------ helpers
  function el(tag, attrs, kids) {
    var e = document.createElement(tag);
    if (attrs) for (var k in attrs) {
      var v = attrs[k];
      if (v == null || v === false) continue;
      if (k === 'class') e.className = v;
      else if (k === 'text') e.textContent = v;
      else if (k.indexOf('on') === 0) e.addEventListener(k.slice(2), v);
      else e.setAttribute(k, v === true ? '' : v);
    }
    (kids || []).forEach(function (c) { if (c != null) e.appendChild(typeof c === 'string' ? document.createTextNode(c) : c); });
    return e;
  }
  // Jellyfin's own dropdown markup (selectContainer + emby-select + arrow), so Abyss styles it like every other one.
  function jfSel(select) {
    select.classList.add('emby-select-withcolor', 'emby-select');
    return el('div', { class: 'selectContainer cantv-jfsel' }, [select,
      el('div', { class: 'selectArrowContainer' }, [el('span', { class: 'selectArrow material-icons keyboard_arrow_down', 'aria-hidden': 'true' })])]);
  }
  // What a list of comments looks like, so a refresh only redraws when something actually changed.
  function sigOf(items) {
    return JSON.stringify((items || []).map(function (c) {
      return [c.id, c.editCount, c.deleted, c.blurred, c.isPinned, c.isNsfw, c.likes, c.dislikes, c.myVote, c.myReaction, c.reactions, c.authorRating,
        (c.replies || []).map(function (r) { return [r.id, r.editCount, r.deleted, r.blurred, r.likes, r.dislikes, r.myVote, r.myReaction, r.reactions]; })];
    }));
  }
  function icon(name) { return el('span', { class: 'material-icons cantv-ic', 'aria-hidden': 'true', text: name }); }
  function ticksToTime(t) {
    var s = Math.floor((t || 0) / 1e7), h = Math.floor(s / 3600), m = Math.floor((s % 3600) / 60), x = s % 60;
    return (h ? h + ':' + (m < 10 ? '0' : '') : '') + m + ':' + (x < 10 ? '0' : '') + x;
  }
  function timeToTicks(str) {
    var m = /^\s*(?:(\d{1,2}):)?(\d{1,3}):(\d{2})\s*$/.exec(str || '');
    if (!m) return null;
    return ((+(m[1] || 0)) * 3600 + (+m[2]) * 60 + (+m[3])) * 1e7;
  }
  function epLabel(key) {
    var m = /:s(\d+):e(\d+)$/.exec(key || '');
    return m ? L.s + (+m[1] < 10 ? '0' : '') + (+m[1]) + L.e + (+m[2] < 10 ? '0' : '') + (+m[2]) : '';
  }
  function ago(iso) {
    var d = new Date(iso), s = (Date.now() - d.getTime()) / 1000;
    if (s < 60) return ES ? 'ahora' : 'now';
    if (s < 3600) return Math.floor(s / 60) + 'm';
    if (s < 86400) return Math.floor(s / 3600) + 'h';
    if (s < 86400 * 7) return Math.floor(s / 86400) + 'd';
    return d.toLocaleDateString();
  }
  function stopKeys(node) {
    // Keep the player's keyboard shortcuts (space, f, m, arrows…) out of our text fields.
    ['keydown', 'keyup', 'keypress'].forEach(function (ev) {
      node.addEventListener(ev, function (e) { e.stopPropagation(); });
    });
  }
  function toast(msg) {
    var t = el('div', { class: 'cantv-toast', text: msg });
    document.body.appendChild(t);
    setTimeout(function () { t.classList.add('cantv-toast-out'); }, 2600);
    setTimeout(function () { t.remove(); }, 3200);
  }

  // ------------------------------------------------------------------ api
  function ready() { return window.ApiClient && ApiClient.accessToken && ApiClient.accessToken() && ApiClient.getCurrentUserId && ApiClient.getCurrentUserId(); }
  function authHeader() {
    return 'MediaBrowser Client="cantv-comments", Device="Web", DeviceId="' + (ApiClient.deviceId ? ApiClient.deviceId() : 'web') +
      '", Version="' + VERSION + '", Token="' + ApiClient.accessToken() + '"';
  }
  function api(method, path, body) {
    var opts = { method: method, headers: { Authorization: authHeader(), Accept: 'application/json' } };
    if (body !== undefined) { opts.headers['Content-Type'] = 'application/json'; opts.body = JSON.stringify(body); }
    return fetch(ApiClient.getUrl(path), opts).then(function (res) {
      if (res.status === 204) return null;
      return res.text().then(function (txt) {
        var data = null;
        try { data = txt ? JSON.parse(txt) : null; } catch (e) { /* not json */ }
        if (!res.ok) {
          var err = new Error((data && data.message) || ('HTTP ' + res.status));
          err.status = res.status; err.code = data && data.error;
          throw err;
        }
        return data;
      });
    });
  }
  function enc(k) { return encodeURIComponent(k); }
  function fail(e) { console.warn('[cantv-comments]', e); toast(e && e.message ? e.message : L.err); }

  var me = null, meUser = null;
  function loadMe(force) {
    var uid = ApiClient.getCurrentUserId();
    if (!force && me && meUser === uid) return Promise.resolve(me);
    return api('GET', 'cantv/comments/me').then(function (m) { me = m; meUser = uid; return m; });
  }

  var keyCache = {};
  function keyOf(itemId) {
    if (keyCache[itemId]) return Promise.resolve(keyCache[itemId]);
    return api('GET', 'cantv/key/' + itemId).then(function (k) { keyCache[itemId] = k; return k; });
  }

  var itemCache = {};
  function itemInfo(itemId) {
    if (itemCache[itemId]) return itemCache[itemId];
    itemCache[itemId] = ApiClient.getItems(ApiClient.getCurrentUserId(), { Ids: itemId, Fields: 'Trickplay,MediaSources' })
      .then(function (r) { return (r && r.Items && r.Items[0]) || null; })
      .catch(function () { delete itemCache[itemId]; return null; });
    return itemCache[itemId];
  }

  // ------------------------------------------------------------------ body rendering (never innerHTML user text)
  var URL_RE = /\bhttps?:\/\/[^\s<>"']+/gi;
  var IMG_RE = /\.(png|jpe?g|gif|webp)(\?[^\s]*)?$/i;
  function canEmbed(url) {
    if (!me || !me.prefs.embedImages) return false;
    try {
      var u = new URL(url);
      if (u.protocol !== 'https:' || !IMG_RE.test(u.pathname + (u.search || ''))) return false;
      if (me.embedMode === 'allowlist') {
        return (me.embedAllowlist || []).some(function (h) { h = h.toLowerCase(); return u.hostname === h || u.hostname.endsWith('.' + h); });
      }
      return true;
    } catch (e) { return false; }
  }
  // Times typed in the text ("1:21:11", "12:30") become blue links: hover = frame preview, click = play from there.
  var TIME_RE = /(^|[^\d:.])((?:\d{1,2}:)?[0-5]?\d:[0-5]\d)(?![\d:])/g;
  function appendText(frag, text, itemId) {
    var last = 0, m;
    TIME_RE.lastIndex = 0;
    while ((m = TIME_RE.exec(text))) {
      var start = m.index + m[1].length, ticks = timeToTicks(m[2]);
      if (ticks == null) continue;
      if (start > last) frag.appendChild(document.createTextNode(text.slice(last, start)));
      frag.appendChild(timeLink(m[2], ticks, itemId));
      last = start + m[2].length;
    }
    if (last < text.length) frag.appendChild(document.createTextNode(text.slice(last)));
  }
  function timeLink(label, ticks, itemId) {
    var a = el('button', { class: 'cantv-tslink', type: 'button', text: label, title: itemId ? fmt(L.jumpTo, label) : null });
    if (itemId) {
      a.addEventListener('mouseenter', function () { showFrameTip(a, itemId, ticks); });
      a.addEventListener('mouseleave', hideFrameTip);
      a.addEventListener('click', function () { hideFrameTip(); playAt(itemId, ticks); });
    } else {
      a.disabled = true;
    }
    return a;
  }
  function textHasTime(text, ticks) {
    var m, sec = Math.floor(ticks / 1e7);
    TIME_RE.lastIndex = 0;
    while ((m = TIME_RE.exec(text))) { var t = timeToTicks(m[2]); if (t != null && Math.floor(t / 1e7) === sec) return true; }
    return false;
  }
  function renderBody(text, itemId) {
    var frag = document.createDocumentFragment(), last = 0, m, imgs = [];
    URL_RE.lastIndex = 0;
    while ((m = URL_RE.exec(text))) {
      var url = m[0].replace(/[.,!?)\]]+$/, '');
      if (m.index > last) appendText(frag, text.slice(last, m.index), itemId);
      if (canEmbed(url)) {
        imgs.push(url);
      } else {
        frag.appendChild(el('a', { href: url, target: '_blank', rel: 'noopener noreferrer nofollow ugc', class: 'cantv-link', text: url }));
      }
      last = m.index + url.length;
      URL_RE.lastIndex = last;
    }
    if (last < text.length) appendText(frag, text.slice(last), itemId);
    if (imgs.length) {
      var wrap = el('div', { class: 'cantv-embeds' });
      imgs.slice(0, 4).forEach(function (u) {
        var img = el('img', { src: u, loading: 'lazy', referrerpolicy: 'no-referrer', decoding: 'async', alt: '', class: 'cantv-embed' });
        img.addEventListener('error', function () { img.replaceWith(el('a', { href: u, target: '_blank', rel: 'noopener noreferrer nofollow ugc', class: 'cantv-link', text: u })); });
        img.addEventListener('click', function () { lightbox(u); });
        wrap.appendChild(img);
      });
      frag.appendChild(wrap);
    }
    return frag;
  }
  function lightbox(url) {
    var box = el('div', { class: 'cantv-lightbox', onclick: function () { box.remove(); } }, [
      el('img', { src: url, referrerpolicy: 'no-referrer', alt: '' })
    ]);
    document.body.appendChild(box);
  }
  function modal(title, content) {
    var close = function () { ov.remove(); };
    var ov = el('div', { class: 'cantv-modal-ov', onclick: function (e) { if (e.target === ov) close(); } }, [
      el('div', { class: 'cantv-modal cantv-glass' }, [
        el('div', { class: 'cantv-modal-head' }, [el('h3', { text: title }), el('button', { class: 'cantv-iconbtn', title: L.close, onclick: close }, [icon('close')])]),
        content
      ])
    ]);
    stopKeys(ov);
    document.body.appendChild(ov);
    return close;
  }

  function avatar(userId, name, size) {
    var wrap = el('span', { class: 'cantv-av', style: 'width:' + size + 'px;height:' + size + 'px' });
    var initials = el('span', { class: 'cantv-av-init', text: (name || '?').trim().charAt(0).toUpperCase() });
    wrap.appendChild(initials);
    if (userId) {
      var img = el('img', { alt: '', loading: 'lazy', src: ApiClient.getUrl('Users/' + userId + '/Images/Primary', { maxHeight: size * 2, quality: 90 }) });
      img.addEventListener('load', function () { initials.remove(); });
      img.addEventListener('error', function () { img.remove(); });
      wrap.appendChild(img);
    }
    return wrap;
  }

  // Ratings are four tiers, Netflix-style thumbs: 1 Ass (2 thumbs down) · 2 Bad · 3 I like it · 4 I love it (2 thumbs up).
  var TIERS = [null, { k: 'ass', ic: 'thumb_down', n: 2 }, { k: 'bad', ic: 'thumb_down', n: 1 }, { k: 'like', ic: 'thumb_up', n: 1 }, { k: 'love', ic: 'thumb_up', n: 2 }];
  // Double thumbs for Ass (down) and I love it (up), drawn by hand (Nov 9 2026). Same Material thumb glyph as the single icons,
  // minus its cuff bar: two hands overlapping Netflix-style, the front hand cutting a clean gap into the back one.
  // Thumbs-down = rotated 180°. Uses currentColor, so the tier colors / gray / hover rules keep working.
  var MI_HAND = 'M23 10c0-1.1-.9-2-2-2h-6.31l.95-4.57.03-.32c0-.41-.17-.79-.44-1.06L14.17 1 7.59 7.59C7.22 7.95 7 8.45 7 9v10c0 1.1.9 2 2 2h9c.83 0 1.54-.5 1.84-1.22l3.02-7.05c.09-.23.14-.47.14-.73v-2z';
  var MI_NOTCH = 'M13.4 -1H26V11L15 8.6Z'; // the space between the front thumb and fingers: the back hand never shows there
  var dblThumbUid = 0;
  function doubleThumbSvg(dir) {
    var id = 'cantv-dt' + (++dblThumbUid);
    var F = 'translate(5.2 4.4) scale(.78)', B = 'translate(-3.2 .2) scale(.78)';
    var rot = dir === 'down' ? ' transform="rotate(180 12 12)"' : '';
    return '<svg class="cantv-dthumb" viewBox="0 0 24 24" width="1em" height="1em" aria-hidden="true" focusable="false"><g' + rot + '>' +
      '<mask id="' + id + '" maskUnits="userSpaceOnUse" x="-2" y="-2" width="28" height="28"><rect x="-2" y="-2" width="28" height="28" fill="#fff"/>' +
      '<g transform="' + F + '" fill="#000" stroke="#000" stroke-width="3" stroke-linejoin="round"><path d="' + MI_HAND + '"/><path d="' + MI_NOTCH + '"/></g></mask>' +
      '<g mask="url(#' + id + ')"><path d="' + MI_HAND + '" transform="' + B + '" fill="currentColor"/></g>' +
      '<path d="' + MI_HAND + '" transform="' + F + '" fill="currentColor"/></g></svg>';
  }
  function tierIcon(v) {
    var t = TIERS[v];
    var w = el('span', { class: 'cantv-tier-ic' + (t.n > 1 ? ' dbl' : ''), 'aria-hidden': 'true' });
    if (t.n > 1) w.innerHTML = doubleThumbSvg(t.ic === 'thumb_up' ? 'up' : 'down');
    else w.appendChild(el('span', { class: 'material-icons', text: t.ic }));
    return w;
  }
  function tierChip(value, size, iconOnly) {
    var v = Math.max(1, Math.min(4, value | 0));
    return el('span', { class: 'cantv-tier cantv-tier-' + TIERS[v].k, title: L['tier' + v], style: size ? 'font-size:' + size + 'px' : null },
      [tierIcon(v), iconOnly ? null : el('span', { class: 'cantv-tier-l', text: L['tier' + v] })]);
  }
  function stars(value, size) { return tierChip(value, size); }

  // ------------------------------------------------------------------ taste (private): titles to keep out of recommendations
  // Discover can call window.cantvTaste.avoid() (a Set of Jellyfin item ids) and listen for "cantv:taste-changed".
  var tasteP = null;
  function tasteAvoid(force) {
    if (force || !tasteP) {
      tasteP = api('GET', 'cantv/taste/me').then(function (r) {
        var set = new Set();
        (r && r.avoid || []).forEach(function (a) { (a.itemIds || []).forEach(function (i) { set.add(i); }); });
        return set;
      }).catch(function () { tasteP = null; return new Set(); });
    }
    return tasteP;
  }
  function tasteChanged(detail) {
    tasteP = null;
    return tasteAvoid(true).then(function () { hideAvoided(); document.dispatchEvent(new CustomEvent('cantv:taste-changed', { detail: detail || {} })); });
  }
  window.cantvTaste = {
    avoid: function () { return tasteAvoid(false); },
    // One code path for every 'Not interested' button (Discover cards, hero): saves it, refreshes avoid(), THEN fires cantv:taste-changed.
    notInterested: function (itemId, on) {
      var id = String(itemId || '').replace(/-/g, '');
      return keyOf(id).then(function (k) {
        return api(on === false ? 'DELETE' : 'PUT', 'cantv/taste/notinterested/' + enc(k.threadKey || k.key));
      }).then(function (r) {
        var res = { notInterested: !!(r && r.notInterested) };
        return tasteChanged({ notInterested: res.notInterested, itemId: id }).then(function () { return res; });
      });
    }
  };
  // Until Discover filters by itself: drop avoided titles from the Discover tab the moment they change.
  function hideAvoided() {
    var root = document.getElementById('cantv-discover');
    if (!root || !tasteP) return;
    tasteP.then(function (set) {
      [].forEach.call(root.querySelectorAll('.card[data-id]'), function (c) {
        var id = (c.getAttribute('data-id') || '').replace(/-/g, '');
        c.classList.toggle('cantv-avoided', set.has(id));
      });
    });
  }
  function isTitleKey(key) { return /^movie:[^:]+:[^:]+$/.test(key || '') || /^series:[^:]+:[^:]+$/.test(key || ''); }

  // ------------------------------------------------------------------ trickplay preview (same math as the stock player)
  function trickplayFrame(itemId, ticks) {
    return itemInfo(itemId).then(function (item) {
      if (!item || !item.Trickplay) return null;
      var msId = Object.keys(item.Trickplay)[0];
      if (!msId) return null;
      var widths = Object.keys(item.Trickplay[msId]).map(Number).sort(function (a, b) { return a - b; });
      var info = item.Trickplay[msId][widths[0]];
      if (!info) return null;
      var ms = ticks / 1e4, tile = Math.floor(ms / info.Interval), per = info.TileWidth * info.TileHeight;
      var off = tile % per, sheet = Math.floor(tile / per);
      return {
        w: info.Width, h: info.Height,
        x: -(off % info.TileWidth) * info.Width, y: -Math.floor(off / info.TileWidth) * info.Height,
        src: ApiClient.getUrl('Videos/' + item.Id + '/Trickplay/' + info.Width + '/' + sheet + '.jpg', { ApiKey: ApiClient.accessToken(), MediaSourceId: msId })
      };
    });
  }
  function frameDiv(f, cls) {
    var d = el('div', { class: cls || 'cantv-frame' });
    d.style.width = f.w + 'px'; d.style.height = f.h + 'px';
    d.style.backgroundImage = 'url("' + f.src + '")';
    d.style.backgroundPosition = f.x + 'px ' + f.y + 'px';
    return d;
  }
  var hoverTip = null;
  function showFrameTip(anchor, itemId, ticks) {
    hideFrameTip();
    var tip = el('div', { class: 'cantv-fram-tip cantv-glass' });
    hoverTip = tip;
    trickplayFrame(itemId, ticks).then(function (f) {
      if (hoverTip !== tip || !f) return;
      tip.appendChild(frameDiv(f));
      tip.appendChild(el('div', { class: 'cantv-fram-time', text: ticksToTime(ticks) }));
      document.body.appendChild(tip);
      var r = anchor.getBoundingClientRect(), tw = f.w + 12;
      var left = Math.max(8, Math.min(window.innerWidth - tw - 8, r.left + r.width / 2 - tw / 2));
      var top = r.top - f.h - 40;
      if (top < 8) top = r.bottom + 8;
      tip.style.left = left + 'px'; tip.style.top = top + 'px';
    });
  }
  function hideFrameTip() { if (hoverTip) { hoverTip.remove(); hoverTip = null; } }

  // Play (or seek, if it's already playing) by asking the server to send this web client a play command.
  var mySessionId = null;
  function ownSession() {
    if (mySessionId) return Promise.resolve(mySessionId);
    return api('GET', 'Sessions?deviceId=' + enc(ApiClient.deviceId())).then(function (list) {
      var s = (list || []).find(function (x) { return x.UserId && x.UserId.replace(/-/g, '') === me.userId; }) || (list || [])[0];
      mySessionId = s ? s.Id : null;
      return mySessionId;
    });
  }
  function playAt(itemId, ticks) {
    return ownSession().then(function (sid) {
      if (!sid) throw new Error(L.err);
      if (player.itemId && player.itemId === itemId) {
        return api('POST', 'Sessions/' + sid + '/Playing/Seek?seekPositionTicks=' + Math.floor(ticks));
      }
      return api('POST', 'Sessions/' + sid + '/Playing?playCommand=PlayNow&itemIds=' + itemId + '&startPositionTicks=' + Math.floor(ticks));
    }).catch(function (e) { mySessionId = null; fail(e); });
  }

  function tsChip(c, ctx) {
    var ts = c.timestampTicks, ek = c.episodeKey;
    // A reply inherits its parent's episode: only show a chip if it has its own timestamp.
    if (c.parentId && ts == null) return null;
    var parts = [];
    if (ek && ctx.showEpisode && !c.parentId) parts.push(epLabel(ek));
    if (ts != null) parts.push(ticksToTime(ts));
    var label = parts.join(' · ');
    if (!label) return null;
    var itemId = ctx.itemIds && ctx.itemIds[ek || ctx.threadKey];
    var chip = el('button', { class: 'cantv-chip', type: 'button', title: ts != null && itemId ? fmt(L.jumpTo, ticksToTime(ts)) : null }, [icon(ts != null ? 'schedule' : 'tv'), label]);
    if (ts != null && itemId) {
      chip.addEventListener('mouseenter', function () { showFrameTip(chip, itemId, ts); });
      chip.addEventListener('mouseleave', hideFrameTip);
      chip.addEventListener('click', function () { hideFrameTip(); playAt(itemId, ts); });
    } else {
      chip.disabled = true;
    }
    return chip;
  }

  // ------------------------------------------------------------------ comment view
  function blurText(c, ctx) {
    switch (c.blurReason) {
      case 'not_watched': return L.notWatched;
      case 'future_timestamp': return ctx.isMovie ? L.futureMovie : L.future;
      case 'nsfw': return L.nsfwCover;
      default: return L.manual;
    }
  }

  // One top-level comment and its whole reply tree. Replies arrive flat (with parentId) and are nested here.
  var MAX_DEPTH = 6;
  function commentNode(c, ctx) {
    var node = renderOne(c, ctx, 0);
    if (!c.parentId) {
      var byParent = {};
      (c.replies || []).forEach(function (r) { (byParent[r.parentId] = byParent[r.parentId] || []).push(r); });
      attachChildren(node, c.id, byParent, ctx, 1);
      if (c.repliesHidden && c.replyCount) {
        var box = childBox(node);
        box.appendChild(el("div", { class: "cantv-muted cantv-hidden-note", text: (c.replyCount === 1 ? L.replyHidden : fmt(L.repliesHidden, c.replyCount)) }));
        markLast(box);
      }
    }
    return node;
  }
  function childBox(node) {
    var box = node.querySelector(":scope > .cantv-replies");
    if (!box) { box = el("div", { class: "cantv-replies" }); node.appendChild(box); }
    node.classList.add("has-replies");
    return box;
  }
  function attachChildren(node, parentId, byParent, ctx, depth) {
    var kids = byParent[parentId];
    if (!kids || !kids.length) return;
    var box = childBox(node);
    kids.forEach(function (r) {
      var child = renderOne(r, ctx, depth);
      box.appendChild(child);
      // Past MAX_DEPTH, deeper replies stay at this level (in order) so threads never get squeezed.
      if (depth < MAX_DEPTH) attachChildren(child, r.id, byParent, ctx, depth + 1);
      else flatten(box, r.id, byParent, ctx, depth);
    });
    markLast(box);
  }
  function flatten(box, pid, byParent, ctx, depth) {
    (byParent[pid] || []).forEach(function (r) { box.appendChild(renderOne(r, ctx, depth)); flatten(box, r.id, byParent, ctx, depth); });
  }
  function markLast(box) {
    [].forEach.call(box.children, function (k) { k.classList.remove("is-last"); });
    if (box.lastElementChild) box.lastElementChild.classList.add("is-last");
  }

  function renderOne(c, ctx, depth) {
    var size = depth ? (ctx.compact ? 22 : 28) : (ctx.compact ? 28 : 36);
    var node = el("div", {
      class: "cantv-c" + (depth ? " cantv-reply" : "") + (c.blurred ? " is-blurred" : "") + (c.isPinned ? " is-pinned" : ""),
      "data-id": c.id, "data-depth": depth, style: "--av:" + size + "px"
    });
    var gutter = el("div", { class: "cantv-c-gutter" }, [
      c.deleted ? el("span", { class: "cantv-av cantv-av-del", style: "width:" + size + "px;height:" + size + "px" }) : userAvatar(c.userId, c.username, size),
      el("div", { class: "cantv-c-rail" })
    ]);
    var content = el("div", { class: "cantv-c-content" });
    if (c.deleted) {
      content.appendChild(el("div", { class: "cantv-c-head" }, [el("span", { class: "cantv-c-deleted", text: L.deleted })]));
    } else {
      content.appendChild(el("div", { class: "cantv-c-head" }, [
        el("button", { class: "cantv-c-name cantv-user", type: "button", text: c.username, title: c.username, onclick: function () { openProfile(c.userId, c.username); } }),
        c.authorRating ? stars(c.authorRating, 12) : null,
        el("span", { class: "cantv-c-when", title: new Date(c.createdAt).toLocaleString(), text: ago(c.createdAt) }),
        c.editCount ? el("button", { class: "cantv-c-edited", type: "button", text: L.edited, onclick: function () { showHistory(c); } }) : null,
        c.isPinned ? el("span", { class: "cantv-tag cantv-tag-pin" }, [icon("push_pin"), L.pinned]) : null,
        c.episodeKey && ctx.showEpisode && !depth ? el("span", { class: "cantv-tag cantv-tag-ep", text: epLabel(c.episodeKey) }) : null,
        c.isNsfw ? el("span", { class: "cantv-tag cantv-tag-nsfw", text: "NSFW" }) : null,
        c.isSpoiler ? el("span", { class: "cantv-tag", text: L.spoiler }) : null
      ]));
      var itemId = ctx.itemIds && ctx.itemIds[c.episodeKey || ctx.threadKey] || ctx.itemId || null;
      // YouTube-style: the moment they were at goes first, as a blue time link, unless the text already has it.
      var lead = c.timestampTicks != null && !textHasTime(c.body || "", c.timestampTicks)
        ? timeLink(ticksToTime(c.timestampTicks), c.timestampTicks, itemId) : null;
      var bodyWrap = el("div", { class: "cantv-c-body" });
      if (c.blurred) {
        // Looks like blurred text, but it's placeholder bars: the real text is never sent until revealed.
        var fake = el('span', { class: 'cantv-blur-fake', 'aria-hidden': 'true' });
        var seed = c.id * 7919;
        for (var li = 0; li < (ctx.compact ? 2 : 3); li++) {
          seed = (seed * 48271) % 2147483647;
          fake.appendChild(el('span', { style: 'width:' + (45 + seed % 50) + '%' }));
        }
        var cover = el('button', { class: 'cantv-blur', type: 'button' }, [
          fake,
          el('span', { class: 'cantv-blur-label' }, [
            icon(c.blurReason === 'nsfw' ? 'visibility_off' : 'warning_amber'),
            el('span', { text: blurText(c, ctx) }),
            el('span', { class: 'cantv-blur-show', text: L.show })
          ])
        ]);
        cover.addEventListener('click', function () {
          api('POST', 'cantv/comments/' + c.id + '/reveal').then(function (full) { ctx.replace(c, full); }).catch(fail);
        });
        if (c.timestampTicks != null) bodyWrap.appendChild(el('div', { class: 'cantv-c-lead' }, [timeLink(ticksToTime(c.timestampTicks), c.timestampTicks, itemId)]));
        bodyWrap.appendChild(cover);
      } else {
        if (lead) { bodyWrap.appendChild(lead); bodyWrap.appendChild(document.createTextNode(' ')); }
        bodyWrap.appendChild(renderBody(c.body || '', itemId));
      }
      content.appendChild(bodyWrap);
      content.appendChild(actionsBar(c, ctx, node));
    }
    node.appendChild(el("div", { class: "cantv-c-row" }, [gutter, content]));
    return node;
  }

  // Small floating menu (the ⋯ button).
  function popMenu(anchor, items) {
    closeMenus();
    var m = el("div", { class: "cantv-menu cantv-glass cantv-scope", role: "menu" });
    items.forEach(function (it) {
      var b = el("button", { class: "cantv-menu-item" + (it.danger ? " cantv-danger" : ""), type: "button", role: "menuitem" }, [icon(it.icon), it.label]);
      b.addEventListener("click", function (e) { e.stopPropagation(); it.run(m); });
      m.appendChild(b);
    });
    stopKeys(m);
    m.addEventListener("click", function (e) { e.stopPropagation(); });
    document.body.appendChild(m);
    var r = anchor.getBoundingClientRect();
    var left = Math.min(window.innerWidth - m.offsetWidth - 8, r.right - m.offsetWidth);
    var top = r.bottom + 4;
    if (top + m.offsetHeight > window.innerHeight - 8) top = r.top - m.offsetHeight - 4;
    m.style.left = Math.max(8, left) + "px"; m.style.top = Math.max(8, top) + "px";
    setTimeout(function () { document.addEventListener("click", closeMenus, { once: true }); }, 0);
    return m;
  }
  function closeMenus() { document.querySelectorAll(".cantv-menu").forEach(function (n) { n.remove(); }); }

  function actionsBar(c, ctx, node) {
    var bar = el("div", { class: "cantv-c-actions" });
    // Likes / dislikes: public counts, one vote each.
    function voteBtn(v, name, count) {
      var on = c.myVote === v;
      var b = el("button", { class: "cantv-vote" + (on ? " on" : ""), type: "button", title: v > 0 ? L.like : L.dislike, "aria-pressed": on ? "true" : "false" },
        [el("span", { class: "material-icons cantv-ic", "aria-hidden": "true", text: name }), count ? el("span", { text: String(count) }) : null]);
      if (!me.canWrite || c.blurred) b.disabled = true;
      b.addEventListener("click", function () {
        api("PUT", "cantv/comments/" + c.id + "/vote", { value: on ? 0 : v }).then(function (full) { ctx.replace(c, full); }).catch(fail);
      });
      return b;
    }
    bar.appendChild(voteBtn(1, "thumb_up", c.likes));
    bar.appendChild(voteBtn(-1, "thumb_down", c.dislikes));
    var counts = c.reactions || {};
    Object.keys(counts).forEach(function (emo) {
      if (!counts[emo]) return;
      bar.appendChild(el("button", {
        class: "cantv-react" + (c.myReaction === emo ? " mine" : ""), type: "button",
        onclick: function () { if (me.canWrite) react(c, c.myReaction === emo ? null : emo, ctx); }
      }, [emo + " " + counts[emo]]));
    });
    if (me.canWrite && !c.blurred) {
      var add = el("button", { class: "cantv-iconbtn cantv-react-add", type: "button", title: L.react }, [icon("add_reaction")]);
      add.addEventListener("click", function (e) {
        e.stopPropagation();
        var pick = el("span", { class: "cantv-react-pick cantv-glass" });
        (me.reactionSet || []).forEach(function (emo) {
          pick.appendChild(el("button", { type: "button", text: emo, onclick: function () { pick.remove(); react(c, emo, ctx); } }));
        });
        add.after(pick);
        setTimeout(function () { document.addEventListener("click", function off(ev) { if (!pick.contains(ev.target)) { pick.remove(); document.removeEventListener("click", off); } }); }, 0);
      });
      bar.appendChild(add);
      bar.appendChild(el("button", { class: "cantv-act", type: "button", text: L.reply, onclick: function () { openReply(c, ctx, node); } }));
    }
    // Everything else lives in the ⋯ menu.
    var items = [];
    if (c.canEdit && !c.blurred) items.push({ icon: "edit", label: L.edit, run: function () { closeMenus(); openEdit(c, ctx, node); } });
    if (c.editCount) items.push({ icon: "history", label: L.history, run: function () { closeMenus(); showHistory(c); } });
    if (me.isAdmin && !c.parentId) items.push({ icon: "push_pin", label: c.isPinned ? L.unpin : L.pin, run: function () {
      closeMenus(); api("PUT", "cantv/comments/" + c.id + "/pin?value=" + (!c.isPinned)).then(function () { ctx.reload(); }).catch(fail); } });
    if (me.isAdmin && !c.blurred) items.push({ icon: "visibility_off", label: c.isNsfw ? L.unmarkNsfw : L.markNsfw, run: function () {
      closeMenus(); api("PUT", "cantv/comments/" + c.id + "/nsfw?value=" + (!c.isNsfw)).then(function (full) { ctx.replace(c, full); }).catch(fail); } });
    if (me.canWrite && !c.isMine) items.push({ icon: "flag", label: L.report, run: function () { closeMenus(); openReport(c); } });
    // Block (0.5.31, feature blocks): their comments disappear for this viewer only; they're never told. Unblock in Settings → Sampler.
    if (me.features && me.features.indexOf("blocks") >= 0 && !c.isMine && !c.deleted && c.userId) items.push({ icon: "block", label: L.block, run: function (m) {
      m.textContent = "";
      m.appendChild(el("div", { class: "cantv-menu-q", text: L.blockQ.replace("{0}", c.username) }));
      var yes = el("button", { class: "cantv-menu-item cantv-danger", type: "button" }, [icon("block"), L.block]);
      yes.addEventListener("click", function () { closeMenus(); api("PUT", "cantv/comments/me/blocks/" + c.userId).then(function () { toast(L.blockedT.replace("{0}", c.username)); ctx.reload(); }).catch(fail); });
      var no = el("button", { class: "cantv-menu-item", type: "button" }, [icon("close"), L.no]);
      no.addEventListener("click", closeMenus);
      m.appendChild(yes); m.appendChild(no);
    } });
    if (c.canDelete) items.push({ icon: "delete", label: L.del, danger: true, run: function (m) {
      // Confirm inside the menu instead of a browser dialog.
      m.textContent = "";
      m.appendChild(el("div", { class: "cantv-menu-q", text: L.delQ }));
      var yes = el("button", { class: "cantv-menu-item cantv-danger", type: "button" }, [icon("delete"), L.yes]);
      yes.addEventListener("click", function () { closeMenus(); api("DELETE", "cantv/comments/" + c.id).then(function () { ctx.reload(); }).catch(fail); });
      var no = el("button", { class: "cantv-menu-item", type: "button" }, [icon("close"), L.no]);
      no.addEventListener("click", closeMenus);
      m.appendChild(yes); m.appendChild(no);
    } });
    if (items.length) {
      var more = el("button", { class: "cantv-iconbtn cantv-more-btn", type: "button", title: L.more2, "aria-haspopup": "menu" }, [icon("more_horiz")]);
      more.addEventListener("click", function (e) { e.stopPropagation(); popMenu(more, items); });
      bar.appendChild(more);
    }
    return bar;
  }

  function react(c, emo, ctx) {
    var p = emo ? api('PUT', 'cantv/comments/' + c.id + '/react', { emoji: emo }) : api('DELETE', 'cantv/comments/' + c.id + '/react');
    p.then(function (full) { ctx.replace(c, full); }).catch(fail);
  }

  function openReply(c, ctx, node) {
    var box = childBox(node);
    if (box.querySelector(":scope > .cantv-composer")) return;
    var comp = composer({
      threadKey: ctx.threadKey, parentId: c.id, compact: true, autofocus: true,
      onPosted: function () { ctx.reload(); },
      onCancel: function () { comp.remove(); if (!box.children.length) { box.remove(); node.classList.remove("has-replies"); } else markLast(box); }
    });
    box.insertBefore(comp, box.firstChild);
    markLast(box);
  }

  function openEdit(c, ctx, node) {
    var body = node.querySelector('.cantv-c-body');
    if (!body || node.querySelector('.cantv-edit')) return;
    var ta = el('textarea', { class: 'cantv-ta emby-textarea', maxlength: me.maxBodyLength, rows: 3 });
    ta.value = c.body || '';
    var sp = el('input', { type: 'checkbox' }); sp.checked = c.isSpoiler;
    var ns = el('input', { type: 'checkbox' }); ns.checked = c.isNsfw;
    var srE = el('input', { type: 'checkbox' }); srE.checked = c.showRating !== false;
    var box = el('div', { class: 'cantv-edit' }, [ta,
      el('div', { class: 'cantv-comp-row' }, [
        el('label', { class: 'cantv-check' }, [srE, L.showMine]),
        el('label', { class: 'cantv-check' }, [sp, L.spoiler]),
        me.isRestricted ? null : el('label', { class: 'cantv-check' }, [ns, L.nsfw]),
        el('span', { class: 'cantv-grow' }),
        el('button', { class: 'cantv-btn cantv-btn-ghost', type: 'button', text: L.cancel, onclick: function () { box.remove(); body.style.display = ''; } }),
        el('button', { class: 'cantv-btn', type: 'button', text: L.save, onclick: function () {
          api('PATCH', 'cantv/comments/' + c.id, { body: ta.value, isSpoiler: sp.checked, isNsfw: me.isRestricted ? c.isNsfw : ns.checked, showRating: srE.checked })
            .then(function (full) { ctx.replace(c, full); }).catch(fail);
        } })
      ])]);
    stopKeys(box);
    body.style.display = 'none';
    body.after(box);
    ta.focus();
  }

  function showHistory(c) {
    var list = el('div', { class: 'cantv-hist' }, [el('div', { class: 'cantv-muted', text: '…' })]);
    modal(L.history, list);
    api('GET', 'cantv/comments/' + c.id + '/history').then(function (versions) {
      list.textContent = '';
      versions.slice().reverse().forEach(function (v) {
        list.appendChild(el('div', { class: 'cantv-hist-v' }, [
          el('div', { class: 'cantv-hist-h' }, [
            L.version + ' ' + v.version + (v.current ? ' (' + L.current + ')' : ''), ' · ', new Date(v.createdAt).toLocaleString(),
            v.isSpoiler ? el('span', { class: 'cantv-tag', text: L.spoiler }) : null,
            v.isNsfw ? el('span', { class: 'cantv-tag cantv-tag-nsfw', text: 'NSFW' }) : null
          ]),
          el('div', { class: 'cantv-hist-b' }, [renderBody(v.body)])
        ]));
      });
    }).catch(function (e) { list.textContent = e.message; });
  }

  function openReport(c) {
    var sel = el('select', {});
    Object.keys(L.reasons).forEach(function (r) { sel.appendChild(el('option', { value: r, text: L.reasons[r] })); });
    var detail = el('textarea', { class: 'cantv-ta emby-textarea', rows: 3, maxlength: 500, placeholder: '…' });
    var close;
    var box = el('div', { class: 'cantv-report' }, [jfSel(sel), detail,
      el('div', { class: 'cantv-comp-row' }, [el('span', { class: 'cantv-grow' }),
        el('button', { class: 'cantv-btn', type: 'button', text: L.report, onclick: function () {
          api('POST', 'cantv/comments/' + c.id + '/report', { reason: sel.value, detail: detail.value })
            .then(function () { close(); toast(L.reported); }).catch(fail);
        } })])]);
    close = modal(L.report, box);
  }

  // ------------------------------------------------------------------ composer
  // opts: threadKey, parentId?, episodes? (array) , episodeKey?, compact?, getNowTicks? (player), onPosted, onCancel?
  function composer(opts) {
    var root = el('div', { class: 'cantv-composer' + (opts.compact ? ' compact' : '') });
    if (!me.canWrite) {
      root.appendChild(el('div', { class: 'cantv-muted', text: me.ban ? L.banned : L.readOnly }));
      return root;
    }
    var ta = el('textarea', { class: 'cantv-ta emby-textarea', rows: opts.compact ? 2 : 3, maxlength: me.maxBodyLength, placeholder: L.write });
    var tsInput = el('input', { class: 'cantv-ts-in', type: 'text', placeholder: 'mm:ss', inputmode: 'numeric', size: 7 });
    var tsWrap = el('span', { class: 'cantv-ts-wrap' }, [icon('schedule'), tsInput,
      el('button', { class: 'cantv-iconbtn', type: 'button', title: L.cancel, onclick: function () { tsInput.value = ''; tsWrap.classList.remove('on'); } }, [icon('close')])]);
    // Compact (player panel, replies): icon-only so Post stays on the same row.
    var tsBtn = opts.compact
      ? el('button', { class: 'cantv-btn cantv-btn-ghost cantv-ts-btn cantv-ts-toggle', type: 'button', title: L.addTs, 'aria-label': L.addTs }, [icon('more_time')])
      : el('button', { class: 'cantv-btn cantv-btn-ghost cantv-ts-toggle', type: 'button' }, [icon('more_time'), L.addTs]);
    tsBtn.addEventListener('click', function () {
      tsWrap.classList.add('on');
      if (opts.getNowTicks) tsInput.value = ticksToTime(opts.getNowTicks());
      tsInput.focus();
    });
    var sp = el('input', { type: 'checkbox' }), ns = el('input', { type: 'checkbox' });
    // "Show my rating": on by default; unticked, this comment shows no stars by your name.
    var sr = el('input', { type: 'checkbox' }); sr.checked = true;
    var epSel = null;
    if (!opts.parentId && opts.episodes && opts.episodes.length) {
      epSel = el('select', { class: 'cantv-select', title: L.episodePick }, [el('option', { value: '', text: L.general })]);
      opts.episodes.forEach(function (e) {
        epSel.appendChild(el('option', { value: e.key, text: epLabel(e.key) + (e.name ? ' · ' + e.name : '') }));
      });
      if (opts.episodeKey) epSel.value = opts.episodeKey;
    }
    var post = el('button', { class: 'cantv-btn', type: 'button', text: L.post });
    post.addEventListener('click', function () {
      var ticks = null;
      if (tsWrap.classList.contains('on') && tsInput.value.trim()) {
        ticks = timeToTicks(tsInput.value);
        if (ticks == null) { toast(L.badTs); tsInput.focus(); return; }
      }
      post.disabled = true;
      api('POST', 'cantv/comments/thread/' + enc(opts.threadKey), {
        body: ta.value, parentId: opts.parentId || null, episodeKey: epSel ? (epSel.value || null) : (opts.episodeKey || null),
        timestampTicks: ticks, isSpoiler: sp.checked, isNsfw: !me.isRestricted && ns.checked, showRating: sr.checked
      }).then(function (c) {
        ta.value = ''; sp.checked = false; ns.checked = false; sr.checked = true;
        if (!opts.keepTs) { tsInput.value = ''; tsWrap.classList.remove('on'); }
        opts.onPosted && opts.onPosted(c);
      }).catch(fail).then(function () { post.disabled = false; });
    });
    ta.addEventListener('keydown', function (e) { if (e.key === 'Enter' && (e.ctrlKey || e.metaKey)) post.click(); });
    // In the player, the timestamp defaults to the current (or paused) moment as soon as you start a comment.
    if (opts.getNowTicks && !opts.parentId) {
      ta.addEventListener('focus', function () {
        if (!tsWrap.classList.contains('on') || !tsInput.value) { tsWrap.classList.add('on'); tsInput.value = ticksToTime(opts.getNowTicks()); }
      });
    }
    // Laid out like a comment: your picture on the left; your name with your rating stars beside it, like
    // everyone else's; then the text box, the ticks and Post.
    var withStars = opts.ratingKey && !opts.parentId;
    var size = opts.parentId ? (opts.compact ? 22 : 28) : (opts.compact ? 28 : 36);
    var content = el('div', { class: 'cantv-c-content' });
    content.appendChild(el('div', { class: 'cantv-c-head cantv-comp-head' }, [
      el('span', { class: 'cantv-c-name', text: me.username }),
      withStars ? ratingWidget(opts.ratingKey, true) : null,
      withStars ? el('label', { class: 'cantv-check cantv-small' }, [sr, L.showMine]) : null
    ]));
    content.appendChild(ta);
    root.classList.add('cantv-comp-like');
    root.style.setProperty('--av', size + 'px');
    root.appendChild(el('div', { class: 'cantv-c-row' }, [el('div', { class: 'cantv-c-gutter' }, [avatar(me.userId, me.username, size)]), content]));
    content.appendChild(el('div', { class: 'cantv-comp-row' }, [
      epSel, opts.getNowTicks ? tsBtn : null, opts.getNowTicks ? tsWrap : null,
      withStars ? null : el('label', { class: 'cantv-check' }, [sr, L.showMine]),
      el('label', { class: 'cantv-check' }, [sp, L.spoiler]),
      me.isRestricted ? null : el('label', { class: 'cantv-check' }, [ns, L.nsfw]),
      el('span', { class: 'cantv-grow' }),
      opts.onCancel ? el('button', { class: 'cantv-btn cantv-btn-ghost', type: 'button', text: L.cancel, onclick: opts.onCancel }) : null,
      post
    ]));
    stopKeys(root);
    if (opts.autofocus) setTimeout(function () { ta.focus(); }, 0);
    root._ta = ta;
    return root;
  }

  // ------------------------------------------------------------------ rating widget
  // Four tier buttons (click the picked one again to clear it), plus "Not interested" on a movie or show you haven't rated.
  function ratingWidget(key, bare) {
    var wrap = el('span', { class: 'cantv-rate', title: L.yourRating });
    var current = null, notInt = false, busy = false;
    var canDismiss = isTitleKey(key);
    function done(detail) { busy = false; draw(); tasteChanged(Object.assign({ key: key }, detail)); }
    function draw() {
      wrap.textContent = '';
      if (!bare) wrap.appendChild(el('span', { class: 'cantv-rate-l', text: L.yourRating }));
      [1, 2, 3, 4].forEach(function (n) {
        var b = el('button', { class: 'cantv-tier-btn cantv-tier-' + TIERS[n].k + (current === n ? ' on' : ''), type: 'button', title: L['tier' + n], 'aria-pressed': current === n ? 'true' : 'false' },
          [tierIcon(n), el('span', { class: 'cantv-tier-l', text: L['tier' + n] })]);
        b.addEventListener('click', function () {
          if (busy) return;
          busy = true;
          var p = current === n ? api('DELETE', 'cantv/ratings/' + enc(key)) : api('PUT', 'cantv/ratings/' + enc(key), { value: n });
          p.then(function (r) { current = r && r.mine; if (current) notInt = false; done({ rating: current }); }).catch(function (e) { busy = false; fail(e); });
        });
        wrap.appendChild(b);
      });
      if (canDismiss && !current) {
        var x = el('button', { class: 'cantv-notint' + (notInt ? ' on' : ''), type: 'button', 'aria-pressed': notInt ? 'true' : 'false' }, [icon('block'), L.notInt]);
        x.addEventListener('click', function () {
          if (busy) return;
          busy = true;
          api(notInt ? 'DELETE' : 'PUT', 'cantv/taste/notinterested/' + enc(key))
            .then(function (r) { notInt = !!(r && r.notInterested); done({ notInterested: notInt }); }).catch(function (e) { busy = false; fail(e); });
        });
        wrap.appendChild(x);
      }
    }
    if (me.canWrite) {
      api('GET', 'cantv/ratings/' + enc(key)).then(function (r) { current = r && r.mine; notInt = !!(r && r.notInterested); draw(); }).catch(function () { draw(); });
    }
    return wrap;
  }

  // ------------------------------------------------------------------ thread section (details pages)
  function threadSection(k) {
    var isSeries = k.threadKey.indexOf('series:') === 0;
    var state = { sort: 'top', episode: k.kind === 'episode' ? k.episodeKey : null, cursor: null, items: [], itemIds: {}, episodes: null };
    var root = el('div', { class: 'cantv-section verticalSection detailVerticalSection cantv-scope', 'data-key': k.key });
    var count = el('span', { class: 'cantv-count' });
    var sortSel = el('select', {}, [
      el('option', { value: 'top', text: L.top }), el('option', { value: 'newest', text: L.newest }), el('option', { value: 'oldest', text: L.oldest }), el('option', { value: 'timestamp', text: L.byTime })]);
    sortSel.addEventListener('change', function () { state.sort = sortSel.value; load(true); });
    var epFilter = null;
    var head = el('div', { class: 'cantv-sec-head' }, [
      el('h2', { class: 'sectionTitle cantv-title' }, [L.comments, count]),
      el('span', { class: 'cantv-grow' })
    ]);
    var tools = el('div', { class: 'cantv-tools' }, [jfSel(sortSel)]);
    var list = el('div', { class: 'cantv-list' });
    var more = el('button', { class: 'cantv-btn cantv-btn-ghost cantv-more', type: 'button', text: L.more, onclick: function () { load(false); } });
    var compSlot = el('div');
    root.appendChild(head); root.appendChild(tools); root.appendChild(compSlot); root.appendChild(list); root.appendChild(more);

    var ctx = {
      threadKey: k.threadKey, showEpisode: isSeries, isMovie: !isSeries, itemIds: state.itemIds,
      replace: function (old, full) {
        var n = list.querySelector('.cantv-c[data-id="' + old.id + '"]');
        if (!n) return load(true);
        if (!full.parentId) { n.replaceWith(commentNode(full, ctx)); return; }
        var fresh = renderOne(full, ctx, +n.getAttribute('data-depth') || 1);
        var box = n.querySelector(':scope > .cantv-replies');
        if (box) { fresh.appendChild(box); fresh.classList.add('has-replies'); }
        if (n.classList.contains('is-last')) fresh.classList.add('is-last');
        n.replaceWith(fresh);
      },
      reload: function () { load(true); }
    };

    function buildComposer() {
      compSlot.textContent = '';
      compSlot.appendChild(composer({
        threadKey: k.threadKey, episodeKey: state.episode, ratingKey: k.key,
        onPosted: function () { load(true); }
      }));
    }

    function load(reset, quiet) {
      if (reset) { state.cursor = null; }
      var q = '?sort=' + state.sort + '&limit=30' + (state.episode ? '&episode=' + enc(state.episode) : '') + (!reset && state.cursor ? '&cursor=' + enc(state.cursor) : '');
      return api('GET', 'cantv/comments/thread/' + enc(k.threadKey) + q).then(function (r) {
        Object.assign(state.itemIds, r.itemIds || {});
        if (reset) {
          // Background refresh with nothing new: leave the page exactly as it is.
          var sig = sigOf(r.items);
          if (quiet && sig === state.sig) return;
          state.sig = sig;
          var shown = state.shown || {};
          var frag = document.createDocumentFragment();
          r.items.forEach(function (c) { frag.appendChild(commentNode(c, ctx)); });
          // Only comments that weren't there before fade in.
          if (quiet) [].forEach.call(frag.querySelectorAll('.cantv-c'), function (n) { if (!shown[n.getAttribute('data-id')]) n.classList.add('is-new'); });
          state.shown = {};
          [].forEach.call(frag.querySelectorAll('.cantv-c'), function (n) { state.shown[n.getAttribute('data-id')] = 1; });
          var y = window.scrollY;
          list.replaceChildren(frag);
          if (quiet) window.scrollTo(0, y);
        } else {
          r.items.forEach(function (c) { var n = commentNode(c, ctx); n.classList.add('is-new'); list.appendChild(n); });
        }
        state.cursor = r.nextCursor;
        more.style.display = r.nextCursor ? '' : 'none';
        if (reset && !r.items.length) list.appendChild(el('div', { class: 'cantv-empty', text: L.empty }));
        if (reset) api('GET', 'cantv/comments/counts?keys=' + enc(k.threadKey)).then(function (n) {
          var total = n && n[k.threadKey];
          count.textContent = total ? ' · ' + total : '';
        }).catch(function () {});
      }).catch(function (e) {
        if (e.status === 404) { root.remove(); return; }
        fail(e);
      });
    }

    if (isSeries) {
      api('GET', 'cantv/comments/thread/' + enc(k.threadKey) + '/episodes').then(function (eps) {
        state.episodes = eps;
        epFilter = el('select', {}, [el('option', { value: '', text: L.allEps })]);
        eps.forEach(function (e) { epFilter.appendChild(el('option', { value: e.key, text: epLabel(e.key) + (e.name ? ' · ' + e.name : '') })); });
        epFilter.value = state.episode || '';
        epFilter.addEventListener('change', function () { state.episode = epFilter.value || null; buildComposer(); load(true); });
        tools.appendChild(jfSel(epFilter)); // to the right of the sort menu
        buildComposer();
      }).catch(function () { buildComposer(); });
    } else {
      buildComposer();
    }
    load(true);

    // Gentle polling while the page is visible.
    root._timer = setInterval(function () {
      if (!document.body.contains(root)) { clearInterval(root._timer); return; }
      if (document.hidden || state.cursor || root.querySelector('.cantv-edit, .cantv-composer.compact') ||
          (document.activeElement && root.contains(document.activeElement) && /TEXTAREA|INPUT/.test(document.activeElement.tagName)) ||
          document.querySelector('.cantv-menu, .cantv-react-pick, .cantv-p-ov, .cantv-modal-ov')) return;
      load(true, true);
    }, 30000);
    return root;
  }

  function mountDetails() {
    var m = /^#\/details\?(.*)$/.exec(location.hash);
    if (!m) return;
    var id = new URLSearchParams(m[1]).get('id');
    var page = document.querySelector('.itemDetailPage:not(.hide)');
    if (!id || !page) return;
    var sec = page.querySelector('.detailPageSecondaryContainer');
    if (!sec) return;
    var existing = page.querySelector('.cantv-section');
    if (existing && existing.getAttribute('data-item') === id) return;
    if (page.getAttribute('data-cantv-pending') === id) return;
    page.setAttribute('data-cantv-pending', id);
    Promise.all([loadMe(), keyOf(id)]).then(function (res) {
      var k = res[1];
      page.removeAttribute('data-cantv-pending');
      if (!k || ['movie', 'series', 'season', 'episode'].indexOf(k.kind) < 0) return;
      var cur = page.querySelector('.cantv-section');
      if (cur) cur.remove();
      var section = threadSection(k);
      section.setAttribute('data-item', id);
      var anchor = sec.querySelector('#similarCollapsible');
      if (anchor) sec.insertBefore(section, anchor); else sec.appendChild(section);
    }).catch(function (e) {
      page.removeAttribute('data-cantv-pending');
      if (e && e.status !== 404) console.warn('[cantv-comments]', e);
    });
  }

  // ------------------------------------------------------------------ player integration
  var player = { itemId: null, key: null, runTime: 0, items: [], itemIds: {}, timer: null, panelOpen: false, lastFetchPos: -1, nextFuture: null, shown: {} };

  function osdPage() { return document.querySelector('#videoOsdPage:not(.hide)'); }
  function nowTicks() {
    var slider = document.querySelector('#videoOsdPage .osdPositionSlider');
    if (slider && player.runTime) return Math.floor((parseFloat(slider.value) || 0) / 100 * player.runTime);
    return player.sessionPos || 0;
  }

  function detectPlayingItem() {
    return ownSession().then(function (sid) {
      if (!sid) return null;
      return api('GET', 'Sessions?deviceId=' + enc(ApiClient.deviceId())).then(function (list) {
        var s = (list || []).find(function (x) { return x.Id === sid; });
        if (!s || !s.NowPlayingItem) return null;
        player.sessionPos = s.PlayState && s.PlayState.PositionTicks || 0;
        return s.NowPlayingItem;
      });
    });
  }

  function playerTick() {
    var page = osdPage();
    if (!page) { if (player.itemId) teardownPlayer(); return; }
    if (!me) { loadMe().catch(function () {}); return; }
    ensureOsdButton(page);
    if (player.detecting) return;
    if (!player.itemId || (Date.now() - (player.detectedAt || 0) > 15000)) {
      player.detecting = true;
      detectPlayingItem().then(function (np) {
        player.detecting = false; player.detectedAt = Date.now();
        if (!np) return;
        if (np.Id !== player.itemId) {
          player.itemId = np.Id; player.runTime = np.RunTimeTicks || 0; player.items = []; player.shown = {}; player.key = null;
          keyOf(np.Id).then(function (k) {
            if (!k || (k.kind !== 'movie' && k.kind !== 'episode')) return;
            player.key = k; fetchTimeline(true);
          }).catch(function () {});
        }
      }).catch(function () { player.detecting = false; });
    }
    if (!player.key) return;
    var pos = nowTicks();
    if (player.nextFuture != null && pos >= player.nextFuture) fetchTimeline(false);
    else if (Date.now() - (player.fetchedAt || 0) > 20000) fetchTimeline(false);
    renderSeekbar(page);
    renderBelow(page, pos);
    if (player.panelOpen) updatePanelFollow(pos);
  }

  function fetchTimeline(first) {
    if (!player.key || player.fetching) return;
    player.fetching = true;
    var k = player.key, pos = nowTicks();
    var q = '?sort=timestamp&limit=1000&positionTicks=' + pos + (k.kind === 'episode' ? '&episode=' + enc(k.episodeKey) : '');
    api('GET', 'cantv/comments/thread/' + enc(k.threadKey) + q).then(function (r) {
      player.fetching = false; player.fetchedAt = Date.now();
      player.items = r.items; Object.assign(player.itemIds, r.itemIds || {});
      var fut = r.items.filter(function (c) { return c.blurReason === 'future_timestamp' && c.timestampTicks != null; }).map(function (c) { return c.timestampTicks; });
      player.nextFuture = fut.length ? Math.min.apply(null, fut) : null;
      var tsig = sigOf(r.items);
      var changed = first || tsig !== player.sig;
      player.sig = tsig;
      if (changed) player.sbDirty = true;
      if (player.panelOpen && changed) renderPanel(first);
      updateOsdBadge();
    }).catch(function () { player.fetching = false; player.fetchedAt = Date.now(); });
  }

  function teardownPlayer() {
    hideScrubTip();
    document.body.classList.remove('cantv-sb-on');
    closePanel();
    player.itemId = null; player.key = null; player.items = []; player.shown = {};
    document.querySelectorAll('.cantv-sb, .cantv-below').forEach(function (n) { n.remove(); });
  }

  function ensureOsdButton(page) {
    var bar = page.querySelector('.videoOsdBottom .buttons');
    if (!bar || bar.querySelector('.cantv-osd-btn')) return;
    var btn = el('button', { class: 'cantv-osd-btn paper-icon-button-light autoSize', type: 'button', title: L.panelTitle, is: 'paper-icon-button-light' }, [
      el('span', { class: 'largePaperIconButton material-icons', 'aria-hidden': 'true', text: 'forum' }),
      el('span', { class: 'cantv-osd-badge' })
    ]);
    btn.addEventListener('click', function (e) { e.stopPropagation(); togglePanel(); });
    var settings = bar.querySelector('.btnVideoOsdSettings');
    if (settings) bar.insertBefore(btn, settings); else bar.appendChild(btn);
    updateOsdBadge();
  }
  function updateOsdBadge() {
    var b = document.querySelector('.cantv-osd-btn .cantv-osd-badge');
    if (b) b.textContent = player.items.length ? (player.items.length > 99 ? '99+' : String(player.items.length)) : '';
  }

  // --- seek bar avatars (hover only), SoundCloud-style
  // Comments the seek bar may show: never blurred ones (spoilers / later than you are / unwatched), never NSFW unless
  // the viewer chose "Always show", never deleted. Everything else is still in the panel.
  function seekbarItems() {
    return player.items.filter(function (c) {
      return c.timestampTicks != null && !c.deleted && !c.blurred && (!c.isNsfw || me.prefs.nsfwMode === "show");
    }).sort(function (a, b) { return a.timestampTicks - b.timestampTicks; });
  }
  function renderSeekbar(page) {
    var slider = page.querySelector(".osdControls .osdPositionSlider");
    var cont = slider && slider.closest(".sliderContainer");
    if (!cont || !player.runTime) return;
    var sb = cont.querySelector(".cantv-sb");
    if (me.prefs.hideSeekbar) { if (sb) sb.remove(); hideScrubTip(); document.body.classList.remove('cantv-sb-on'); return; }
    // Lifts Jellyfin's frame preview above our avatar strip (see widget.css).
    document.body.classList.add('cantv-sb-on');
    if (!sb) { sb = el("div", { class: "cantv-sb" }); cont.appendChild(sb); player.sbDirty = true; }
    if (!cont._cantvScrub) attachScrub(cont);
    var w = cont.getBoundingClientRect().width;
    if (!player.sbDirty && player.sbWidth === w) return;
    player.sbDirty = false; player.sbWidth = w;
    sb.textContent = "";
    var groups = [];
    seekbarItems().forEach(function (c) {
      var x = Math.min(1, c.timestampTicks / player.runTime) * w;
      var g = groups[groups.length - 1];
      if (g && x - g.x < 26) g.items.push(c); else groups.push({ x: x, items: [c] });
    });
    groups.forEach(function (g) {
      var first = g.items[0];
      var dot = el("div", { class: "cantv-sb-dot" });
      dot.style.left = (g.x / w * 100) + "%";
      dot.appendChild(avatar(first.userId, first.username, 20));
      if (g.items.length > 1) dot.appendChild(el("span", { class: "cantv-sb-more", text: "+" + (g.items.length - 1) }));
      dot.addEventListener("mouseenter", function () { hideScrubTip(); document.body.classList.add("cantv-sb-hovering"); showSbBubble(dot, g.items); });
      dot.addEventListener("mouseleave", function () { document.body.classList.remove("cantv-sb-hovering"); hideSbBubble(); });
      dot.addEventListener("click", function (e) { e.stopPropagation(); hideSbBubble(); playAt(player.itemId, first.timestampTicks); });
      sb.appendChild(dot);
    });
  }

  // While hovering / dragging along the track: if the pointer is right at a comment's moment, show that comment
  // above Jellyfin's own frame preview. Seeking is never nudged toward a comment.
  var scrubTip = null;
  function attachScrub(cont) {
    cont._cantvScrub = true;
    cont.addEventListener("mousemove", function (e) {
      if (me.prefs.hideSeekbar || e.target.closest(".cantv-sb") || !player.runTime) return;
      var r = cont.getBoundingClientRect();
      var tolTicks = Math.max(3 * 1e7, 7 / r.width * player.runTime);
      var at = (e.clientX - r.left) / r.width * player.runTime;
      var near = seekbarItems().filter(function (c) { return Math.abs(c.timestampTicks - at) <= tolTicks; });
      if (!near.length) { hideScrubTip(); return; }
      showScrubTip(near, e.clientX, r);
    });
    cont.addEventListener("mouseleave", hideScrubTip);
  }
  function showScrubTip(items, x, contRect) {
    var key = items.map(function (c) { return c.id; }).join(",");
    if (!scrubTip || scrubTip.getAttribute("data-ids") !== key) {
      hideScrubTip();
      scrubTip = el("div", { class: "cantv-scrub-tip cantv-glass cantv-scope", "data-ids": key });
      items.slice(0, 2).forEach(function (c) {
        scrubTip.appendChild(el("div", { class: "cantv-scrub-item" }, [avatar(c.userId, c.username, 18),
          el("span", { class: "cantv-c-name", text: c.username }), el("span", { class: "cantv-scrub-text", text: c.body || "" })]));
      });
      if (items.length > 2) scrubTip.appendChild(el("div", { class: "cantv-muted", text: "+" + (items.length - 2) }));
      document.body.appendChild(scrubTip);
    }
    // Sit above Jellyfin's frame preview when it's showing, otherwise just above the track.
    var bubble = document.querySelector(".sliderBubble:not(.hide)");
    var br = bubble && bubble.getBoundingClientRect();
    var top = (br && br.height ? br.top : contRect.top - 30) - scrubTip.offsetHeight - 8;
    var left = Math.max(8, Math.min(window.innerWidth - scrubTip.offsetWidth - 8, x - scrubTip.offsetWidth / 2));
    scrubTip.style.left = left + "px"; scrubTip.style.top = Math.max(8, top) + "px";
  }
  function hideScrubTip() { if (scrubTip) { scrubTip.remove(); scrubTip = null; } }
  var sbBubble = null;
  function showSbBubble(dot, items) {
    hideSbBubble();
    var b = el('div', { class: 'cantv-sb-bubble cantv-glass cantv-scope' });
    sbBubble = b;
    var first = items[0];
    var frameSlot = el('div');
    b.appendChild(frameSlot);
    items.slice(0, 3).forEach(function (c) {
      var hidden = c.blurred;
      b.appendChild(el('div', { class: 'cantv-sb-item' }, [
        el('div', { class: 'cantv-c-head' }, [avatar(c.userId, c.username, 20), el('span', { class: 'cantv-c-name', text: c.username }),
          c.authorRating ? stars(c.authorRating, 11) : null, el('span', { class: 'cantv-c-when', text: ticksToTime(c.timestampTicks) })]),
        el('div', { class: 'cantv-sb-text' + (hidden ? ' cantv-muted' : '') }, [hidden ? (c.blurReason === 'nsfw' ? 'NSFW' : fmt(L.upcoming, ticksToTime(c.timestampTicks))) : (c.body || '')])
      ]));
    });
    if (items.length > 3) b.appendChild(el('div', { class: 'cantv-muted', text: '+' + (items.length - 3) }));
    document.body.appendChild(b);
    place();
    if (!first.blurred) trickplayFrame(player.itemId, first.timestampTicks).then(function (f) { if (f && sbBubble === b) { frameSlot.appendChild(frameDiv(f, 'cantv-frame cantv-frame-sm')); place(); } });
    function place() {
      var r = dot.getBoundingClientRect(), bw = b.offsetWidth, bh = b.offsetHeight;
      b.style.left = Math.max(8, Math.min(window.innerWidth - bw - 8, r.left + r.width / 2 - bw / 2)) + 'px';
      b.style.top = Math.max(8, r.top - bh - 14) + 'px';
    }
  }
  function hideSbBubble() { if (sbBubble) { sbBubble.remove(); sbBubble = null; } }

  // --- "below the seek bar" mode: comments pop in as playback passes them (only while the controls show)
  function renderBelow(page, pos) {
    var bar = page.querySelector('.videoOsdBottom .buttons');
    if (!bar) return;
    var slot = bar.querySelector('.cantv-below');
    if (!me.prefs.belowSeekbar) { if (slot) slot.remove(); return; }
    if (!slot) {
      slot = el('div', { class: 'cantv-below cantv-scope' });
      var after = bar.querySelector('.osdTimeText');
      if (after && after.nextSibling) bar.insertBefore(slot, after.nextSibling); else bar.appendChild(slot);
    }
    var windowTicks = 8 * 1e7;
    var current = player.items.filter(function (c) {
      return c.timestampTicks != null && !c.blurred && !c.deleted && c.timestampTicks <= pos && pos - c.timestampTicks < windowTicks;
    }).slice(-2);
    var ids = current.map(function (c) { return c.id; }).join(',');
    if (slot.getAttribute('data-ids') === ids) return;
    slot.setAttribute('data-ids', ids);
    slot.textContent = '';
    current.forEach(function (c) {
      slot.appendChild(el('div', { class: 'cantv-below-item' }, [avatar(c.userId, c.username, 22),
        el('span', { class: 'cantv-c-name', text: c.username }), el('span', { class: 'cantv-below-text', text: c.body || '' })]));
    });
  }

  // --- side panel: video shrinks to the left, TikTok-style
  var panel = null;
  function togglePanel() { if (player.panelOpen) closePanel(); else openPanel(); }
  function openPanel() {
    if (!player.key) { fetchTimeline(true); }
    player.panelOpen = true;
    if (!panel) {
      panel = el('aside', { class: 'cantv-panel cantv-glass cantv-scope' });
      stopKeys(panel);
      ['mousemove', 'mousedown', 'click', 'wheel', 'touchstart'].forEach(function (ev) { panel.addEventListener(ev, function (e) { e.stopPropagation(); }); });
      document.body.appendChild(panel);
    }
    document.body.classList.add('cantv-panel-open');
    renderPanel(true);
  }
  function closePanel() {
    player.panelOpen = false;
    document.body.classList.remove('cantv-panel-open');
    if (panel) { panel.remove(); panel = null; }
  }
  function renderPanel(full) {
    if (!panel) return;
    if (full || !panel.querySelector('.cantv-panel-list')) {
      panel.textContent = '';
      var below = el('input', { type: 'checkbox' });
      below.checked = !!(me && me.prefs.belowSeekbar);
      below.addEventListener('change', function () {
        var p = Object.assign({}, me.prefs, { belowSeekbar: below.checked });
        api('PUT', 'cantv/comments/me/prefs', p).then(function (m) { me = m; }).catch(fail);
      });
      panel.appendChild(el('div', { class: 'cantv-panel-head' }, [
        el('h3', { text: L.panelTitle }),
        el('span', { class: 'cantv-grow' }),
        el('button', { class: 'cantv-iconbtn', type: 'button', title: L.close, onclick: closePanel }, [icon('close')])
      ]));
      var onBar = el('input', { type: 'checkbox' });
      onBar.checked = !(me && me.prefs.hideSeekbar);
      onBar.addEventListener('change', function () {
        var p = Object.assign({}, me.prefs, { hideSeekbar: !onBar.checked });
        api('PUT', 'cantv/comments/me/prefs', p).then(function (m) { me = m; player.sbDirty = true; }).catch(fail);
      });
      panel.appendChild(el('div', { class: 'cantv-panel-opts' }, [
        el('label', { class: 'cantv-check' }, [onBar, L.onSeekbar]),
        el('label', { class: 'cantv-check' }, [below, L.belowMode])]));
      panel.appendChild(el('div', { class: 'cantv-panel-list' }));
      if (player.key) {
        panel.appendChild(composer({
          threadKey: player.key.threadKey, episodeKey: player.key.kind === 'episode' ? player.key.episodeKey : null,
          ratingKey: player.key.key, compact: true, getNowTicks: nowTicks, onPosted: function () { fetchTimeline(false); }
        }));
      }
    }
    var listNode = panel.querySelector('.cantv-panel-list');
    var keepScroll = listNode.scrollTop, atBottom = listNode.scrollHeight - listNode.scrollTop - listNode.clientHeight < 40;
    listNode.textContent = '';
    var ctx = {
      threadKey: player.key ? player.key.threadKey : '', showEpisode: false, isMovie: player.key && player.key.kind === 'movie', compact: true, itemIds: player.itemIds, itemId: player.itemId,
      replace: function () { fetchTimeline(false); }, reload: function () { fetchTimeline(false); }
    };
    if (!player.items.length) listNode.appendChild(el('div', { class: 'cantv-empty', text: L.empty }));
    player.items.forEach(function (c) { listNode.appendChild(commentNode(c, ctx)); });
    if (full || atBottom) followTo(listNode, nowTicks()); else listNode.scrollTop = keepScroll;
  }
  function followTo(listNode, pos) {
    var nodes = listNode.querySelectorAll(':scope > .cantv-c');
    var target = null;
    player.items.forEach(function (c, i) { if (c.timestampTicks == null || c.timestampTicks <= pos) target = nodes[i]; });
    if (target) target.scrollIntoView({ block: 'nearest' });
  }
  function updatePanelFollow(pos) {
    if (!panel) return;
    var listNode = panel.querySelector('.cantv-panel-list');
    if (!listNode || listNode.matches(':hover')) return;
    var passed = player.items.filter(function (c) { return c.timestampTicks != null && c.timestampTicks <= pos; }).length;
    if (passed !== player.lastPassed) { player.lastPassed = passed; followTo(listNode, pos); }
  }


  // ------------------------------------------------------------------ profiles
  function userAvatar(userId, name, size) {
    var a = avatar(userId, name, size);
    if (userId) {
      a.classList.add('cantv-user');
      a.setAttribute('role', 'button'); a.setAttribute('tabindex', '0'); a.setAttribute('title', name || '');
      a.addEventListener('click', function () { openProfile(userId, name); });
      a.addEventListener('keydown', function (e) { if (e.key === 'Enter') openProfile(userId, name); });
    }
    return a;
  }
  function img(itemId, kind, h) { return ApiClient.getUrl('Items/' + itemId + '/Images/' + kind, { maxHeight: h, quality: 90 }); }
  function goItem(id) { closeProfile(); location.hash = '#/details?id=' + id + '&serverId=' + ApiClient.serverId(); }
  function cardRow(title, cards, opts) {
    if (!cards || !cards.length) return null;
    opts = opts || {};
    // Same markup as Jellyfin's poster cards (card > cardBox > cardScalable > cardPadder + cardImageContainer, cardFooter),
    // so Abyss gives them its radius, hover and text styles.
    var row = el('div', { class: 'cantv-p-row itemsContainer' });
    cards.forEach(function (c) {
      var image = el('div', { class: 'cardImageContainer coveredImage cardContent' });
      image.style.backgroundImage = 'url("' + img(c.imageItemId, 'Primary', 360) + '")';
      var scal = el('div', { class: 'cardScalable' }, [el('div', { class: 'cardPadder cardPadder-overflowPortrait' }), image]);
      if (c.progress != null) scal.appendChild(el('div', { class: 'cantv-p-prog' }, [el('span', { style: 'width:' + Math.round(c.progress * 100) + '%' })]));
      if (c.rating) scal.appendChild(el('div', { class: 'cantv-p-rating' }, [tierChip(c.rating, 12, true)]));
      if (opts.undo && c.key) {
        var undo = el('button', { class: 'cantv-p-undo', type: 'button', title: L.undo, 'aria-label': L.undo }, [icon('undo')]);
        undo.addEventListener('click', function (e) {
          e.stopPropagation();
          api('DELETE', 'cantv/taste/notinterested/' + enc(c.key)).then(function () {
            var cardEl = undo.closest('.cantv-p-card'), sec = undo.closest('.cantv-p-sec');
            if (cardEl) cardEl.remove();
            if (sec && !sec.querySelector('.cantv-p-card')) sec.remove();
            tasteChanged({ key: c.key, notInterested: false });
          }).catch(fail);
        });
        scal.appendChild(undo);
      }
      var sub = [c.label, opts.noYear ? null : c.year].filter(Boolean).join(' · ');
      var card = el('div', { class: 'card overflowPortraitCard card-hoverable cantv-p-card', role: 'button', tabindex: '0', title: c.seriesName ? c.seriesName + ' — ' + c.name : c.name }, [
        el('div', { class: 'cardBox cardBox-bottompadded' }, [scal,
          el('div', { class: 'cardFooter' }, [
            el('div', { class: 'cardText cardTextCentered cardText-first' }, [el('bdi', { text: c.type === 'episode' && c.seriesName ? c.seriesName : c.name })]),
            sub ? el('div', { class: 'cardText cardTextCentered cardText-secondary' }, [el('bdi', { text: sub })]) : null
          ])])
      ]);
      card.addEventListener('click', function () { goItem(c.id); });
      card.addEventListener('keydown', function (e) { if (e.key === 'Enter') goItem(c.id); });
      row.appendChild(card);
    });
    return el('section', { class: 'cantv-p-sec' + (opts.privateNote ? ' cantv-p-private' : '') }, [
      el('h2', { class: 'sectionTitle sectionTitle-cards' }, [opts.privateNote ? icon('lock') : null, title]),
      opts.privateNote ? el('div', { class: 'cantv-muted cantv-p-note', text: opts.privateNote }) : null, row]);
  }
  function statBox(value, label) { return el('div', { class: 'cantv-p-stat' }, [el('div', { class: 'cantv-p-stat-v', text: value }), el('div', { class: 'cantv-p-stat-l', text: label })]); }

  var profileOv = null;
  function closeProfile() { if (profileOv) { profileOv.remove(); profileOv = null; document.body.classList.remove('cantv-p-open'); } }
  function openProfile(userId, name) {
    if (!userId) return;
    closeMenus(); hideFrameTip(); closeProfile();
    // Paint the header and placeholder rows right away; the data fills in when it arrives.
    var sheet = el('div', { class: 'cantv-p-sheet cantv-scope is-loading' }, [
      el('div', { class: 'cantv-p-hero' }, [el('div', { class: 'cantv-p-backdrop cantv-skel' }), el('div', { class: 'cantv-p-id' }, [
        avatar(userId, name, 96),
        el('div', { class: 'cantv-p-who' }, [el('h2', { text: name || '' }), el('div', { class: 'cantv-skel cantv-skel-line', style: 'width:9em' })]),
        el('button', { class: 'cantv-iconbtn cantv-p-close', type: 'button', title: L.close, onclick: closeProfile }, [icon('close')])])]),
      el('div', { class: 'cantv-p-body' }, [0, 1].map(function () {
        return el('section', { class: 'cantv-p-sec' }, [el('div', { class: 'cantv-skel cantv-skel-title' }),
          el('div', { class: 'cantv-skel-row' }, [0, 1, 2, 3, 4, 5].map(function () { return el('div', { class: 'cantv-skel cantv-skel-card' }); }))]);
      }))]);
    profileOv = el('div', { class: 'cantv-p-ov', onclick: function (e) { if (e.target === profileOv) closeProfile(); } }, [sheet]);
    stopKeys(profileOv);
    profileOv.addEventListener('keydown', function (e) { if (e.key === 'Escape') closeProfile(); });
    document.body.appendChild(profileOv);
    document.body.classList.add('cantv-p-open');
    api('GET', 'cantv/profiles/' + userId).then(function (pr) { sheet.classList.remove('is-loading'); renderProfile(sheet, pr); })
      .catch(function (e) { sheet.classList.remove('is-loading'); sheet.querySelector('.cantv-p-body').replaceChildren(el('div', { class: 'cantv-empty', text: e.message })); });
  }

  function renderProfile(sheet, pr) {
    sheet.textContent = '';
    var heroItem = (pr.nowWatching && pr.nowWatching[0]) || (pr.bingeing && pr.bingeing[0]) || (pr.topRated && pr.topRated[0]) || (pr.history && pr.history[0]);
    var hero = el('div', { class: 'cantv-p-hero' });
    if (heroItem) {
      var bg = el('div', { class: 'cantv-p-backdrop' });
      bg.style.backgroundImage = 'url("' + img(heroItem.imageItemId, 'Backdrop', 720) + '")';
      hero.appendChild(bg);
    }
    var actions = el('div', { class: 'cantv-p-actions' });
    if (pr.syncPlay && pr.syncPlay.groupId) {
      actions.appendChild(el('button', { class: 'cantv-btn', type: 'button', onclick: function () {
        api('POST', 'SyncPlay/Join', { GroupId: pr.syncPlay.groupId }).then(function () { toast(L.joined); closeProfile(); }).catch(fail);
      } }, [icon('group'), fmt(L.joinSync, pr.syncPlay.groupName || pr.username)]));
    }
    if (pr.taste && pr.taste.percent != null) actions.appendChild(el('span', { class: 'cantv-p-taste', title: fmt(L.tasteTip, pr.taste.shared) }, [icon('favorite'), fmt(L.taste, pr.taste.percent)]));
    hero.appendChild(el('div', { class: 'cantv-p-id' }, [
      avatar(pr.userId, pr.username, 96),
      el('div', { class: 'cantv-p-who' }, [
        el('h2', { text: pr.username }),
        el('div', { class: 'cantv-muted' }, [pr.isPrivate ? L.privateProfile : (pr.lastActive ? (Date.now() - new Date(pr.lastActive).getTime() < 60000 ? L.activeNow : fmt(L.lastSeen, ago(pr.lastActive))) : '')]),
        actions
      ]),
      el('button', { class: 'cantv-iconbtn cantv-p-close', type: 'button', title: L.close, onclick: closeProfile }, [icon('close')])
    ]));
    sheet.appendChild(hero);
    var body = el('div', { class: 'cantv-p-body' });
    function add(node) { if (node) body.appendChild(node); } // empty sections render nothing
    if (pr.hiddenSections && pr.hiddenSections.length) body.appendChild(el('div', { class: 'cantv-p-note cantv-muted' }, [icon('visibility_off'), pr.isMe ? L.youHide : L.adminSees]));

    if (pr.nowWatching && pr.nowWatching.length) add(cardRow(L.nowWatching, pr.nowWatching.map(function (c) { c.label = (c.when === 'paused' ? '⏸ ' : '▶ ') + (c.label || ''); return c; })));
    if (pr.stats) {
      var st = pr.stats;
      body.appendChild(el('section', { class: 'cantv-p-sec' }, [el('h2', { class: 'sectionTitle sectionTitle-cards', text: L.stats }), el('div', { class: 'cantv-p-stats cantv-glass' }, [
        statBox(st.hoursThisMonth + ' h', L.thisMonth), statBox(st.hoursAllTime + ' h', L.allTime), statBox(String(st.titlesWatched), L.titles),
        statBox(st.animePercent + '%', L.anime),
        // A day over 24 h means episodes were bulk-marked as watched, not a real binge: don't show it.
        st.longestBinge && st.longestBinge.hours <= 24 ? statBox(st.longestBinge.hours + ' h', fmt(L.binge, new Date(st.longestBinge.date + 'T12:00:00').toLocaleDateString())) : null,
        st.topGenres && st.topGenres.length ? el('div', { class: 'cantv-p-genres' }, st.topGenres.map(function (g) { return el('span', { class: 'cantv-tag', text: g }); })) : null
      ])]));
    }
    add(cardRow(L.bingeing, pr.bingeing, { noYear: true }));
    if (pr.commentStats) {
      var cs = pr.commentStats;
      var sec = el('section', { class: 'cantv-p-sec' }, [el('h2', { class: 'sectionTitle sectionTitle-cards', text: L.commentsH }), el('div', { class: 'cantv-p-stats cantv-glass' }, [
        statBox(String(cs.comments), L.cCount), statBox(String(cs.likesReceived), L.cLikes), statBox(String(cs.reactionsReceived), L.cReacts)])]);
      var list = el('div', { class: 'cantv-p-comments' });
      (pr.recentComments || []).forEach(function (rc) {
        var t = rc.title;
        var ctx = { threadKey: rc.comment.mediaKey, showEpisode: false, isMovie: rc.comment.mediaKey.indexOf('movie:') === 0, itemIds: {}, compact: true,
          replace: function () { openProfile(pr.userId); }, reload: function () { openProfile(pr.userId); } };
        var head = el('button', { class: 'cantv-p-ctitle', type: 'button', onclick: function () { goItem(t.id); } }, [icon('movie'), t.name + (t.label ? ' · ' + t.label : '')]);
        var item = el('div', { class: 'cantv-p-citem' }, [head]);
        if (rc.comment.parentId) {
          // A reply: show what it answers above it, joined by the thread line (the parent goes through the same gates).
          var slot = el('div', { class: 'cantv-p-thread' });
          item.appendChild(slot);
          api('GET', 'cantv/comments/' + rc.comment.parentId).then(function (parent) {
            var pn = renderOne(parent, ctx, 0);
            pn.classList.add('cantv-p-parent');
            var box = childBox(pn);
            box.appendChild(renderOne(rc.comment, ctx, 1));
            markLast(box);
            slot.appendChild(pn);
          }).catch(function () { slot.appendChild(renderOne(rc.comment, ctx, 0)); });
        } else {
          item.appendChild(renderOne(rc.comment, ctx, 0));
        }
        list.appendChild(item);
      });
      if (list.children.length) sec.appendChild(list);
      body.appendChild(sec);
    }
    add(cardRow(L.topRated, pr.topRated, { noYear: true }));
    add(cardRow(L.ratingsH, pr.ratings, { noYear: true }));
    add(cardRow(L.favorites, pr.favorites));
    add(cardRow(L.watchHistory, pr.history, { noYear: true }));
    if (pr.isMe) add(cardRow(L.notIntH, pr.notInterested, { undo: true, privateNote: L.onlyYou }));
    if (!body.querySelector('.cantv-p-sec')) body.appendChild(el('div', { class: 'cantv-empty', text: pr.isPrivate ? L.privateProfile : L.nothingYet }));
    sheet.appendChild(body);
  }

  // Jellyfin's own Profile page (picture + password) also shows the user's actual profile, under the picture card.
  function mountUserProfilePage() {
    var m = /^#\/userprofile\?(.*)$/.exec(location.hash);
    var page = document.querySelector('#userProfilePage:not(.hide)');
    if (!m || !page) return;
    var uid = (new URLSearchParams(m[1]).get('userId') || ApiClient.getCurrentUserId()).replace(/-/g, '');
    var anchor = page.querySelector('.readOnlyContent');
    if (!anchor || page.querySelector('.cantv-p-inline[data-user="' + uid + '"]')) return;
    page.querySelectorAll('.cantv-p-inline').forEach(function (n) { n.remove(); });
    var box = el('div', { class: 'cantv-p-sheet cantv-p-inline cantv-scope is-loading', 'data-user': uid }, [el('div', { class: 'cantv-p-body' }, [
      el('section', { class: 'cantv-p-sec' }, [el('div', { class: 'cantv-skel cantv-skel-title' }),
        el('div', { class: 'cantv-skel-row' }, [0, 1, 2, 3, 4, 5].map(function () { return el('div', { class: 'cantv-skel cantv-skel-card' }); }))])])]);
    anchor.after(box);
    loadMe().then(function () { return api('GET', 'cantv/profiles/' + uid); }).then(function (pr) {
      box.classList.remove('is-loading');
      renderProfile(box, pr);
      // On your own page: a way to the privacy switches.
      if (pr.isMe) {
        var acts = box.querySelector('.cantv-p-actions');
        if (acts) acts.appendChild(el('a', { class: 'cantv-btn cantv-btn-ghost', href: '#/userpluginsettings.html?pageUrl=' + encodeURIComponent('/cantv/comments/settings') }, [icon('lock'), L.privacy]));
      }
    }).catch(function (e) { box.classList.remove('is-loading'); box.replaceChildren(el('div', { class: 'cantv-empty', text: e.message })); });
  }

  // ------------------------------------------------------------------ "Comments" row in the user Settings menu
  // Plugin Pages registers the page, but its menu entries don't render under 12.4 + Abyss, so add our own row.
  function mountSettingsLink() {
    var page = document.querySelector('.page:not(.hide)');
    if (!page || page.querySelector('.cantv-pref-link')) return;
    var model = page.querySelector('a.lnkControlsPreferences') || page.querySelector('a.lnkSubtitlePreferences');
    if (!model) return;
    var link = model.cloneNode(true);
    link.classList.remove('lnkControlsPreferences', 'lnkSubtitlePreferences');
    link.classList.add('cantv-pref-link');
    link.setAttribute('href', '#/userpluginsettings.html?pageUrl=' + encodeURIComponent('/cantv/comments/settings'));
    var ic = link.querySelector('.material-icons, .listItemIcon');
    // Jellyfin's icons are ligature classes ("material-icons … keyboard"): swap the last class for ours.
    if (ic) { ic.className = 'material-icons listItemIcon listItemIcon-transparent forum'; ic.textContent = ''; }
    var txt = link.querySelector('.listItemBodyText');
    if (txt) txt.textContent = L.social; else link.textContent = L.social;
    model.after(link);
  }

  // ------------------------------------------------------------------ "Open in app" (feature handoff, 0.5.27)
  // A one-time ticket (2 min, single use) opens Selfish signed in as the same person; no token ever goes into the link.
  function handoffOn() { return !!(me && me.features && me.features.indexOf('handoff') >= 0); }
  function openInApp(itemId) {
    api('POST', 'cantv/handoff', itemId ? { itemId: itemId } : {}).then(function (r) {
      if (r && r.link) location.href = r.link; else toast(L.openAppFail);
    }).catch(function () { toast(L.openAppFail); });
  }
  // Title page: a button next to Jellyfin's own (Play, Trailer, ⋯).
  function mountAppButton() {
    if (!handoffOn()) return;
    var m = /^#\/details\?(.*)$/.exec(location.hash);
    var page = document.querySelector('.itemDetailPage:not(.hide)');
    if (!m || !page) return;
    var id = new URLSearchParams(m[1]).get('id');
    var row = page.querySelector('.mainDetailButtons');
    if (!id || !row) return;
    var old = row.querySelector('.cantv-openapp');
    if (old && old.getAttribute('data-item') === id) return;
    if (old) old.remove();
    var b = el('button', { class: 'button-flat detailButton emby-button cantv-openapp', type: 'button', title: L.openApp, 'data-item': id },
      [el('div', { class: 'detailButton-content' }, [el('span', { class: 'material-icons detailButton-icon open_in_new', 'aria-hidden': 'true' })])]);
    b.addEventListener('click', function () { openInApp(id); });
    row.appendChild(b);
  }
  // User menu (Settings): a row under ours.
  function mountAppLink() {
    if (!handoffOn()) return;
    var page = document.querySelector('.page:not(.hide)');
    var model = page && (page.querySelector('.cantv-pref-link') || page.querySelector('a.lnkControlsPreferences'));
    if (!model || page.querySelector('.cantv-openapp-link')) return;
    var link = model.cloneNode(true);
    link.classList.remove('lnkControlsPreferences', 'lnkSubtitlePreferences', 'cantv-pref-link');
    link.classList.add('cantv-openapp-link');
    link.removeAttribute('href');
    link.style.cursor = 'pointer';
    var ic = link.querySelector('.material-icons, .listItemIcon');
    if (ic) { ic.className = 'material-icons listItemIcon listItemIcon-transparent open_in_new'; ic.textContent = ''; }
    var txt = link.querySelector('.listItemBodyText');
    if (txt) txt.textContent = L.openApp; else link.textContent = L.openApp;
    link.addEventListener('click', function (e) { e.preventDefault(); openInApp(null); });
    model.after(link);
  }

  // ------------------------------------------------------------------ "Sign in another device" (feature signinLinks, 0.5.47)
  // One-time 10-minute links + QR that sign Selfish in on another device as this profile (Quick Connect approved server-side;
  // no token in the link). The QR encoder is self-hosted (cantv/comments/qrcode.js), loaded only when this dialog opens.
  function featureOn(f) { return !!(me && me.features && me.features.indexOf(f) >= 0); }
  function mountSigninLink() {
    if (!featureOn('signinLinks')) return;
    var page = document.querySelector('.page:not(.hide)');
    var model = page && (page.querySelector('.cantv-openapp-link') || page.querySelector('.cantv-pref-link') || page.querySelector('a.lnkControlsPreferences'));
    if (!model || page.querySelector('.cantv-signin-link')) return;
    var link = model.cloneNode(true);
    link.classList.remove('lnkControlsPreferences', 'lnkSubtitlePreferences', 'cantv-pref-link', 'cantv-openapp-link');
    link.classList.add('cantv-signin-link');
    link.removeAttribute('href');
    link.style.cursor = 'pointer';
    var ic = link.querySelector('.material-icons, .listItemIcon');
    if (ic) { ic.className = 'material-icons listItemIcon listItemIcon-transparent devices'; ic.textContent = ''; }
    var txt = link.querySelector('.listItemBodyText');
    if (txt) txt.textContent = L.siTitle; else link.textContent = L.siTitle;
    link.addEventListener('click', function (e) { e.preventDefault(); openSigninLinks(); });
    model.after(link);
  }
  var qrP = null;
  function loadQr() {
    if (window.qrcode) return Promise.resolve(window.qrcode);
    if (!qrP) qrP = new Promise(function (ok, bad) {
      var s = document.createElement('script');
      s.src = ApiClient.getUrl('cantv/comments/qrcode.js') + '?v=' + encodeURIComponent(VERSION);
      s.onload = function () { if (window.qrcode) ok(window.qrcode); else bad(); };
      s.onerror = function () { qrP = null; bad(); };
      document.head.appendChild(s);
    });
    return qrP;
  }
  function mmss(ms) { var s = Math.max(0, Math.round(ms / 1000)); return Math.floor(s / 60) + ':' + (s % 60 < 10 ? '0' : '') + (s % 60); }
  function clock(iso) { try { return new Date(iso).toLocaleTimeString([], { hour: 'numeric', minute: '2-digit' }); } catch (e) { return ''; } }
  function openSigninLinks() {
    var fresh = el('div', { class: 'cantv-si-fresh' });
    var list = el('div', { class: 'cantv-si-list' });
    var makeBtn = el('button', { class: 'cantv-btn', type: 'button', text: L.siMake });
    var box = el('div', { class: 'cantv-si' }, [
      el('p', { text: L.siIntro }), el('p', { class: 'cantv-si-warn', text: L.siWarn }),
      el('p', {}, [makeBtn]), fresh, el('h4', { text: L.siList }), list
    ]);
    var timer = null, current = null;
    var close = modal(L.siTitle, box);
    var ov = box.closest('.cantv-modal-ov');
    function alive() { return ov && ov.isConnected; }
    function drawFresh() {
      fresh.replaceChildren();
      if (!current) return;
      var left = new Date(current.expiresAt).getTime() - Date.now();
      if (left <= 0 || current.used) { current = null; return; }
      var qrBox = el('div', { class: 'cantv-si-qr' });
      loadQr().then(function (qrcode) {
        var q = qrcode(0, 'M'); q.addData(current ? current.webLink : ''); q.make();
        qrBox.innerHTML = q.createSvgTag(5, 12);   // generated locally from our own link; no user text inside
      }).catch(function () { qrBox.remove(); });
      var input = el('input', { class: 'cantv-si-input', readonly: true, value: current.webLink, 'aria-label': L.siCopy });
      input.addEventListener('focus', function () { input.select(); });
      var copy = el('button', { class: 'cantv-btn cantv-btn-ghost', type: 'button', text: L.siCopy, onclick: function () {
        (navigator.clipboard ? navigator.clipboard.writeText(current ? current.webLink : '') : Promise.reject()).then(function () { copy.textContent = L.siCopied; }, function () { input.select(); });
      } });
      fresh.append(qrBox, el('p', { class: 'cantv-si-note', text: L.siScan }), input,
        el('div', { class: 'cantv-si-row' }, [copy, el('span', { class: 'cantv-si-left', text: fmt(L.siExpires, mmss(left)) })]));
    }
    function drawList(items) {
      list.replaceChildren();
      if (!items.length) { list.appendChild(el('p', { class: 'cantv-si-note', text: L.siNone })); return; }
      var open = 0;
      items.forEach(function (it) {
        var line, act = null;
        if (it.state === 'open') {
          open++;
          line = fmt(L.siOpen, mmss(new Date(it.expiresAt).getTime() - Date.now()));
          act = el('button', { class: 'cantv-btn cantv-btn-ghost', type: 'button', text: L.siCancel, onclick: function () { api('DELETE', 'cantv/handoff/links/' + encodeURIComponent(it.id)).then(refresh, refresh); if (current && current.id === it.id) current = null; } });
        } else {
          line = it.device ? fmt(L.siUsedOn, clock(it.usedAt), it.device) : fmt(L.siUsed, clock(it.usedAt));
          if (it.state === 'signedOut') line += ' · ' + L.siSignedOut;
          else if (it.canSignOut) act = el('button', { class: 'cantv-btn cantv-btn-ghost', type: 'button', text: L.siSignOut, onclick: function () { api('POST', 'cantv/handoff/links/' + encodeURIComponent(it.id) + '/signout').then(refresh, refresh); } });
          if (current && current.id === it.id) current.used = true;
        }
        list.appendChild(el('div', { class: 'cantv-si-item' }, [el('span', { text: line }), act]));
      });
      if (open > 1) list.appendChild(el('p', {}, [el('button', { class: 'cantv-btn cantv-btn-ghost', type: 'button', text: L.siCancelAll, onclick: function () { current = null; api('DELETE', 'cantv/handoff/links').then(refresh, refresh); } })]));
    }
    function refresh() {
      if (!alive()) return;
      api('GET', 'cantv/handoff/links').then(function (items) { if (alive()) { drawList(items || []); drawFresh(); } }).catch(function () { });
    }
    makeBtn.addEventListener('click', function () {
      makeBtn.disabled = true;
      api('POST', 'cantv/handoff/links').then(function (r) { current = r; refresh(); })
        .catch(function (e) { toast((e && e.message) || L.siFail); })
        .then(function () { makeBtn.disabled = false; });
    });
    refresh();
    timer = setInterval(function () { if (!alive()) { clearInterval(timer); current = null; return; } refresh(); }, 3000);
    return close;
  }

  // ------------------------------------------------------------------ "Continue in browser" (feature handoffStart, 0.5.47)
  // Selfish opens cantv/handoff/start?challenge=&nonce=&device=, which redirects here as #/home?cantvHandoffStart=1&…
  // The request is kept in this browser's localStorage for up to 10 minutes so it survives the login (Sign in with cantv
  // may leave the tab); on confirm we ask for a PKCE-bound ticket and go to selfish://open. Never any other return URL.
  var HS_KEY = 'cantv.handoffStart', hsShown = false;
  function captureStart() {
    var h = location.hash || '';
    try { h = decodeURIComponent(h); } catch (e) { }
    if (h.indexOf('cantvHandoffStart=1') < 0) return;
    var g = function (k) { var m = new RegExp('[?&]' + k + '=([^&#]*)').exec(h); return m ? m[1] : null; };
    var c = g('challenge'), n = g('nonce'), d = g('device');
    if (!c || !/^[A-Za-z0-9_-]{43}$/.test(c) || (n && !/^[A-Za-z0-9_-]{16,128}$/.test(n))) return;
    try { localStorage.setItem(HS_KEY, JSON.stringify({ challenge: c, nonce: n, device: (d || '').slice(0, 64), at: Date.now() })); } catch (e) { }
    if (/^#\/home\?/.test(location.hash)) { try { history.replaceState(null, '', location.pathname + location.search + '#/home'); } catch (e) { } }
  }
  function pendingStart() {
    try {
      var r = JSON.parse(localStorage.getItem(HS_KEY) || 'null');
      if (r && Date.now() - r.at < 10 * 60 * 1000) return r;
      if (r) localStorage.removeItem(HS_KEY);
    } catch (e) { }
    return null;
  }
  function dropStart() { try { localStorage.removeItem(HS_KEY); } catch (e) { } }
  function maybeConfirmStart() {
    if (hsShown || !ready() || /^#\/(login|selectserver|startup)/.test(location.hash)) return;
    var req = pendingStart();
    if (!req) return;
    loadMe().then(function () {
      if (hsShown || !featureOn('handoffStart')) { if (me && !featureOn('handoffStart')) dropStart(); return; }
      hsShown = true;
      var name = (me && me.user && (me.user.name || me.user.userName)) || ApiClient.getCurrentUserId();
      return ApiClient.getCurrentUser().then(function (u) { return (u && u.Name) || name; }, function () { return name; }).then(function (who) {
        var msg = req.device ? fmt(L.hsAsk, req.device, who) : fmt(L.hsAskNoName, who);
        var status = el('p', { class: 'cantv-si-note' });
        var yes = el('button', { class: 'cantv-btn', type: 'button', text: L.hsYes });
        var no = el('button', { class: 'cantv-btn cantv-btn-ghost', type: 'button', text: L.hsNo });
        var close = modal(L.hsTitle, el('div', { class: 'cantv-si' }, [el('p', { text: msg }), el('p', { class: 'cantv-si-warn', text: L.hsOnly }), el('div', { class: 'cantv-si-row' }, [yes, no]), status]));
        no.addEventListener('click', function () { dropStart(); close(); });
        yes.addEventListener('click', function () {
          yes.disabled = no.disabled = true;
          var body = { challenge: req.challenge };
          if (req.nonce) body.nonce = req.nonce;
          api('POST', 'cantv/handoff', body).then(function (r) {
            dropStart();
            if (r && /^selfish:\/\/open\?/.test(r.link)) { status.textContent = L.hsOpening; location.href = r.link; }
            else status.textContent = L.hsFail;
          }).catch(function () { dropStart(); status.textContent = L.hsFail; });
        });
      });
    }).catch(function () { });
  }
  captureStart();

  // ------------------------------------------------------------------ previews: hover cards + Spotlight clips
  // A clip only ever plays from its pre-made web copy (HLS made by the nf cuts job). Nothing is transcoded for a preview:
  // a title without a web copy shows its still. The pick (which clip, per person) comes from /cantv/clips.
  var CL = ES ? {
    show: 'Serie', movie: 'Película', yearNow: 'Ahora', season1: '1 temporada', seasons: '{0} temporadas', newSeason: 'Nueva temporada', newEpisodes: 'Nuevos episodios', schedNew: 'Nueva temporada, nuevos episodios {0}', schedComing: 'Nuevos episodios {0}', schedFinale: 'Final de temporada {0}', schedFinaleSeries: 'Final de la serie {0}',
    today: 'hoy', tomorrow: 'mañana',
    newMovie: 'Recién agregada', requested: 'Solicitud disponible', spatial: 'Audio espacial', play: 'Reproducir', fav: 'Agregar a Favoritos', unfav: 'Quitar de Favoritos', more: 'Más información', menu: 'Más opciones',
    rate: 'Calificar', sound: 'Sonido', clearRating: 'Quitar calificación',
    lOrig: 'Audio original: {0}', lDub: 'Doblaje: {0}', lDubNo: 'Sin doblaje: {0}', lSubs: 'Subtítulos: {0}', lSubsNo: 'Sin subtítulos: {0}'
  } : {
    show: 'Show', movie: 'Movie', yearNow: 'Now', season1: '1 Season', seasons: '{0} Seasons', newSeason: 'New Season', newEpisodes: 'New Episodes', schedNew: 'New season, New episodes drop {1}', schedComing: 'New episodes coming {0}', schedFinale: 'Season Finale drops {1}', schedFinaleSeries: 'Series Finale drops {1}',
    today: 'today', tomorrow: 'tomorrow',
    newMovie: 'Recently Added', requested: 'Request available', spatial: 'Spatial Audio', play: 'Play', fav: 'Add to Favorites', unfav: 'Remove from Favorites', more: 'More info', menu: 'More options',
    rate: 'Rate', sound: 'Sound', clearRating: 'Clear rating',
    lOrig: 'Original audio: {0}', lDub: 'Dubbed in {0}', lDubNo: 'No {0} dub', lSubs: '{0} subtitles', lSubsNo: 'No {0} subtitles'
  };
  var HLS_FILE = 'web/hls-1.7.4.min.js'; // self-hosted, the same copy the details-page trailers use
  function previewsOn() {
    if (localStorage.getItem('cantv.previews') === 'off') return false;
    var c = navigator.connection;
    return !(c && (c.saveData || /2g/.test(c.effectiveType || '')));
  }
  function soundOn() { return localStorage.getItem('cantv.previewSound') !== 'off'; } // sound on unless the person turned it off
  function setSound(on) { localStorage.setItem('cantv.previewSound', on ? 'on' : 'off'); }

  // Where each clip was left, so hovering away and back resumes it. Memory only: gone on reload / next visit (owner's call).
  var clipPosMem = {};
  try { localStorage.removeItem('cantv.clipPos'); } catch (e) { /* the old stored positions */ }
  function clipPos(id, v) {
    if (v === undefined) return +clipPosMem[id] || 0;
    if (v > 0) clipPosMem[id] = Math.round(v * 10) / 10; else delete clipPosMem[id];
    return 0;
  }
  // Which preview each title's hover card showed, so hovering again resumes that one instead of drawing another.
  // Cleared when it played to the end, when real playback starts, and on reload (memory only).
  var stickyClip = {};
  function clipDone(extraId) {
    clipPos(extraId, 0);
    Object.keys(stickyClip).forEach(function (t) { if (stickyClip[t] === extraId) delete stickyClip[t]; });
  }
  function forgetPreviews() { clipPosMem = {}; stickyClip = {}; }

  // hls.js in a given window (the page, or the Spotlight iframe: MediaSource must come from the video's own document).
  function hlsIn(win) {
    if (win.Hls) return Promise.resolve(win.Hls);
    if (!win.__cantvHls) win.__cantvHls = new Promise(function (ok, no) {
      // The web folder's copy first (this server's details page uses it too), else the plugin's own copy of the same file.
      var load = function (src, fallback) {
        var s = win.document.createElement('script');
        s.src = src;
        s.onerror = function () {
          s.remove();
          if (fallback) { load(fallback, null); return; }
          win.__cantvHls = null; no(new Error('hls.js'));
        };
        s.onload = function () { if (win.Hls) ok(win.Hls); else s.onerror(); };   // e.g. an HTML page served for a missing file
        win.document.head.appendChild(s);
      };
      load(ApiClient.getUrl(HLS_FILE), ApiClient.getUrl('cantv/comments/hls.js') + '?v=1.7.4');
    });
    return win.__cantvHls;
  }

  // The viewer's own Jellyfin audio/subtitle settings, applied to clips like discover.js applies them to trailers.
  var prefsP = null, prefsUser = null;
  function viewerPrefs() {
    var uid = ApiClient.getCurrentUserId();
    if (!prefsP || prefsUser !== uid) {
      prefsUser = uid;
      prefsP = ApiClient.getCurrentUser().then(function (u) { return (u && u.Configuration) || {}; }).catch(function () { prefsP = null; return {}; });
    }
    return prefsP;
  }
  var LANG2 = { eng: 'en', spa: 'es', jpn: 'ja', fre: 'fr', fra: 'fr', ger: 'de', deu: 'de', ita: 'it', por: 'pt', kor: 'ko', chi: 'zh', zho: 'zh', rus: 'ru' };
  function lang2(l) { l = String(l || '').toLowerCase(); return LANG2[l] || l.slice(0, 2); }
  // The preferred audio language from the person's Jellyfin settings; '' = none set, or "orig" = original (both play the original).
  function wantLang(cfg) { var p = cfg.AudioLanguagePreference; return p && p !== 'orig' ? lang2(p) : ''; }
  // Which Spanish/Portuguese/French: the browser's region decides (es-ES browser -> es-ES, any other es -> es-419).
  function regionScore(l) {
    l = String(l || '').toLowerCase();
    var nav = (navigator.language || '').toLowerCase();
    if (l === nav) return 1;
    if (l === 'es-419') return nav === 'es-es' ? 0 : 0.5;
    return 0;
  }
  // Audio, as Jellyfin picks it: the preferred language if the clip has it, else the clip's default track (the original).
  function pickAudio(tracks, cfg) {
    var want = wantLang(cfg), best = -1, bs = -1;
    tracks.forEach(function (t, i) {
      var s = want && lang2(t.lang) === want ? 3 + regionScore(t.lang) : t.default ? 2 : 0;
      if (s > bs) { bs = s; best = i; }
    });
    return best;
  }
  // Subtitles, as Jellyfin's SubtitleMode defines them:
  //   None -> never; OnlyForced -> forced only; Default -> the clip's default/forced flags;
  //   Smart -> in the subtitle language when the audio is in another language; Always -> in the subtitle language.
  function pickSubs(tracks, audio, cfg) {
    var mode = cfg.SubtitleMode || 'Default';
    if (!tracks.length || mode === 'None') return -1;
    var subLang = lang2(cfg.SubtitleLanguagePreference) || wantLang(cfg) || lang2(navigator.language);
    var audioLang = audio ? lang2(audio.lang) : '';
    function find(test) {
      var best = -1, bs = -1;
      tracks.forEach(function (t, i) { if (test(t)) { var s = regionScore(t.lang) + (t.forced ? 0 : 0.1); if (s > bs) { bs = s; best = i; } } });
      return best;
    }
    var forced = find(function (t) { return t.forced && (lang2(t.lang) === audioLang || lang2(t.lang) === subLang); });
    if (mode === 'OnlyForced') return forced;
    if (mode === 'Default') { var def = find(function (t) { return t.default; }); if (def >= 0) return def; }
    // Default/Smart: full subtitles when the audio is in another language (the library flags English subs as default on
    // non-English titles, so this matches what Default gives on the real movie; the clips themselves carry no default flags).
    if (mode !== 'Always' && audioLang === subLang) return forced;
    var full = find(function (t) { return !t.forced && lang2(t.lang) === subLang; });
    return full >= 0 ? full : forced;
  }

  // Plays a pick in a <video> (muted unless the person turned sound on). Resolves false when there's nothing playable.
  function playClip(video, pick, opts) {
    opts = opts || {};
    if (!pick || !(pick.hls || pick.mp4) || !previewsOn()) return Promise.resolve(false);
    // A new play() on a reused element means "play this now": clear an earlier stop, drop the old player, and
    // guard only against a stop (or another play) that happens while this one is still loading.
    if (video._hls) { try { video._hls.destroy(); } catch (e) { /* gone */ } video._hls = null; }
    if (video._cantvCapStop) { video._cantvCapStop(); video._cantvCapStop = null; }
    video._cantvStopped = false;
    video._cantvSubUrl = null;
    var token = video._cantvPlayToken = {};
    var win = video.ownerDocument.defaultView;
    // Big players (Home banner, details hero) take the trailer's high-quality file (VP9/AV1 up to 4K) when the browser can decode it.
    var src = pick.hls || pick.mp4, lead = +pick.leadIn || 0, crop = +pick.crop || 0;
    if (pick.mp4 && pick.hq && opts.hq) {
      var codec = String(pick.hq.codec || '').toLowerCase(), mime = /av01|av1/.test(codec) ? 'video/mp4; codecs="av01.0.08M.08"' : /vp9|vp09/.test(codec) ? 'video/webm; codecs="vp9"' : '';
      if (!mime || video.canPlayType(mime) || (window.MediaSource && MediaSource.isTypeSupported && MediaSource.isTypeSupported(mime))) { src = pick.hq.url; lead = +pick.hq.leadIn || 0; crop = +pick.hq.crop || 0; }
    }
    var url = ApiClient.getUrl(src.replace(/^\//, ''));
    var dur = (pick.runTimeTicks || 0) / 1e7;
    var start = opts.start != null ? +opts.start : opts.resume === false ? 0 : clipPos(pick.extraId);
    if (dur && start > dur - 4) start = 0;
    // Never show the rating card a trailer opens with (green/red band, measured server side): start after it.
    if (start < lead) start = lead;
    video._cantvLead = lead;
    video._cantvCrop = crop;
    video._cantvPick = pick;
    video.muted = !soundOn();
    video.playsInline = true;
    video.setAttribute('playsinline', '');
    video.setAttribute('data-cantv-nopip', '');
    video.disablePictureInPicture = true;
    var prefs;
    return Promise.all([hlsIn(win), viewerPrefs()]).then(function (res) {
      var Hls = res[0];
      prefs = res[1];
      if (video._cantvStopped || video._cantvPlayToken !== token) return false;
      // Store trailers bring their own subtitle files (pick.subs); the language follows the trailer's audio.
      var externalSubs = function (audioLang) {
        var all = (pick.subs || []).map(function (x) { return { lang: x.lang, forced: false, default: false, url: x.url, auto: x.auto }; });
        var list = all.filter(function (x) { return !x.auto; });
        var i = pickSubs(list, { lang: audioLang }, prefs);
        if (i < 0) { list = all; i = pickSubs(list, { lang: audioLang }, prefs); }
        var u = i >= 0 ? list[i].url : null;
        if (u !== video._cantvSubUrl) { video._cantvSubUrl = u; video.dispatchEvent(new Event('cantv-subs')); }
      };
      if (pick.mp4) {
        video.addEventListener('error', function onErr() { video.removeEventListener('error', onErr); if (video._cantvPick === pick) video.dispatchEvent(new Event('cantv-clip-failed')); });
        // A media fragment starts decoding at that time: no first frame (or rating card) flashes before a seek.
        video.src = start > 0 ? url + '#t=' + start.toFixed(2) : url;
        externalSubs(pick.lang);
      } else if (Hls.isSupported()) {
        var h = new Hls({ startPosition: start > 0 ? start : -1, maxBufferLength: 20, capLevelToPlayerSize: true });
        video._hls = h;
        h.on(Hls.Events.ERROR, function (e, d) { if (d && d.fatal) { stopClip(video); video.dispatchEvent(new Event('cantv-clip-failed')); } });
        h.on(Hls.Events.AUDIO_TRACKS_UPDATED, function () { var i = pickAudio(h.audioTracks || [], prefs); if (i >= 0 && h.audioTrack !== i) h.audioTrack = i; });
        var chooseSubs = function () {
          if (pick.subs && pick.subs.length) { h.subtitleDisplay = false; if (h.subtitleTrack !== -1) h.subtitleTrack = -1; externalSubs(((h.audioTracks || [])[h.audioTrack] || {}).lang || pick.lang); return; }
          // Only subtitles written for the audio that's playing (measured per clip: Netflix's are often the dub's script).
          var aud = (h.audioTracks || [])[h.audioTrack], follow = pick.subsFollow;
          var all = h.subtitleTracks || [];
          var list = !follow || !aud ? all : all.filter(function (st) {
            var f = follow[(st.lang || '') + (st.forced ? '-forced' : '')];
            return f == null || f === '' || lang2(f) === lang2(aud.lang);
          });
          var i = pickSubs(list, aud, prefs);
          h.subtitleDisplay = false;
          if (h.subtitleTrack !== -1) h.subtitleTrack = -1;
          var u = i >= 0 && list[i] ? list[i].url : null;
          // Same version stamp as the playlist: a rebuilt subtitle file gets a new URL (no stale browser copy).
          var ver = String(pick.hls || '').split('?')[1];
          if (u && ver) u += (u.indexOf('?') < 0 ? '?' : '&') + ver;
          if (u !== video._cantvSubUrl) { video._cantvSubUrl = u; video.dispatchEvent(new Event('cantv-subs')); }
        };
        h.on(Hls.Events.SUBTITLE_TRACKS_UPDATED, chooseSubs);
        h.on(Hls.Events.AUDIO_TRACK_SWITCHED, chooseSubs);
        h.loadSource(url);
        h.attachMedia(video);
      } else {
        return false; // no MediaSource (old iOS): the still stays
      }
      autoCrop(video);
      if (opts.captions) ownCaptions(video, opts.captions);
      var p = video.play();
      if (p && p.catch) p.catch(function () { video.muted = true; video.play().catch(function () { /* autoplay blocked */ }); });
      video.addEventListener('pause', function () { if (video._cantvPick === pick && !video.ended && video.currentTime > lead + 1) clipPos(pick.extraId, video.currentTime); });
      video.addEventListener('ended', function () { if (video._cantvPick === pick) clipDone(pick.extraId); });
      return true;
    }).catch(function () { return false; });
  }
  // Netflix clips and some store trailers have black letterbox bars baked in. They are measured once server side (nf cuts'
  // meta.json, leadin.py for store trailers) and the pick carries the zoom (pick.crop, pick.hq.crop for the hq file);
  // applied before the first frame. No measurement = shown as is (no checks in the browser).
  function autoCrop(video) {
    var pre = +video._cantvCrop || 0;
    if (pre > 1) { video.style.setProperty('--cantv-crop', pre.toFixed(3)); video.dispatchEvent(new CustomEvent('cantv-crop', { detail: pre })); }
    else video.style.removeProperty('--cantv-crop'); // a reused element must not keep the last clip's zoom
  }

  // Captions, done the way Jellyfin's own player does text subtitles: we fetch the chosen subtitle file ourselves and show
  // each line by the video's real playback time (no browser text tracks, no hls.js timestamp mapping). The subtitle times
  // are the original clip's, which is the timeline the copy's audio follows.
  var cueCache = {};
  function parseVtt(txt) {
    var cues = [];
    var ts = function (h, m, s, ms) { return (+(h || 0)) * 3600 + (+m) * 60 + (+s) + (+ms) / 1000; };
    String(txt).replace(/\r/g, '').split(/\n\s*\n/).forEach(function (block) {
      var lines = block.split('\n');
      for (var i = 0; i < lines.length; i++) {
        var m = /(?:(\d+):)?(\d{2}):(\d{2})[.,](\d{3})\s*-->\s*(?:(\d+):)?(\d{2}):(\d{2})[.,](\d{3})/.exec(lines[i]);
        if (!m) continue;
        var text = lines.slice(i + 1).join('\n').replace(/<(?!\/?[ibu]>)[^>]*>/g, '').replace(/&amp;/g, '&').replace(/&lt;/g, '<').replace(/&gt;/g, '>').trim();
        if (text) cues.push({ s: ts(m[1], m[2], m[3], m[4]), e: ts(m[5], m[6], m[7], m[8]), t: text });
        break;
      }
    });
    return cues.sort(function (a, b) { return a.s - b.s; });
  }
  // The subtitle rendition's playlist -> its .vtt(.txt) file -> cues.
  function loadCues(playlistUrl) {
    if (!cueCache[playlistUrl]) {
      cueCache[playlistUrl] = fetch(playlistUrl).then(function (r) { return r.text(); }).then(function (pl) {
        if (/^\uFEFF?WEBVTT/.test(pl)) return [pl];
        var seg = pl.split('\n').map(function (l) { return l.trim(); }).filter(function (l) { return l && l.charAt(0) !== '#'; });
        var q = playlistUrl.split('?')[1];
        return Promise.all(seg.map(function (u) { var su = new URL(u, playlistUrl).href; if (q && su.indexOf('?') < 0) su += '?' + q; return fetch(su).then(function (r) { return r.text(); }); }));
      }).then(function (parts) {
        return parseVtt(parts.join('\n\n'));
      }).catch(function () { delete cueCache[playlistUrl]; return []; });
    }
    return cueCache[playlistUrl];
  }
  // Jellyfin's own subtitle look: the person's "Subtitle appearance" settings (saved by the web player in localStorage),
  // else its defaults: the page font, normal weight, white, soft black glow (#000 0 0 7px), no background.
  var SUB_SIZE = { smaller: 0.8, small: 1, medium: 1.36, large: 1.72, larger: 2, extralarge: 2.2 };
  var SUB_FONT = { typewriter: '"Courier New",monospace', print: 'Georgia,"Times New Roman","Arial Unicode MS",serif', console: 'Consolas,"Lucida Console","Lucida Sans Unicode",monospace', cursive: '"Lucida Handwriting","Brush Script MT","Segoe Script",cursive,"Quintessential",system-ui,-apple-system,BlinkMacSystemFont,sans-serif', casual: '"Gabriola","Segoe Print","Comic Sans MS","Chalkboard",cursive,system-ui,-apple-system,BlinkMacSystemFont,sans-serif', smallcaps: 'Copperplate,"Copperplate Gothic Light",fantasy' };
  var SUB_SHADOW = {
    raised: '-1px -1px white, 0px -1px white, -1px 0px white, 1px 1px black, 0px 1px black, 1px 0px black',
    depressed: '1px 1px white, 0px 1px white, 1px 0px white, -1px -1px black, 0px -1px black, -1px 0px black',
    uniform: '-1px 0px #000000, 0px 1px #000000, 1px 0px #000000, 0px -1px #000000',
    none: 'none'
  };
  function subLook(box) {
    var s = {};
    try { s = JSON.parse(localStorage.getItem(ApiClient.getCurrentUserId() + '-localplayersubtitleappearance3') || '{}') || {}; } catch (e) { s = {}; }
    box.style.setProperty('--cap-scale', ((SUB_SIZE[s.textSize] || 1.36) / 1.36).toFixed(3));
    box.style.fontFamily = SUB_FONT[s.font] || 'inherit';
    box.style.fontWeight = s.textWeight === 'bold' ? '700' : '400';
    box.style.fontVariant = s.font === 'smallcaps' ? 'small-caps' : '';
    box.style.color = s.textColor || '#fff';
    box.style.textShadow = SUB_SHADOW[s.dropShadow] || '#000000 0px 0px 7px';
    box.style.setProperty('--cap-bg', s.textBackground && s.textBackground !== 'transparent' ? s.textBackground : 'transparent');
  }
  function ownCaptions(video, box) {
    subLook(box);
    var cues = [], shown = null, live = true, url = null;
    function render(text) {
      if (text === shown) return;
      shown = text;
      box.textContent = '';
      // <i>/<b>/<u> kept from the file (song lyrics are italic in Netflix subtitles); everything else is plain text.
      var st = { i: 0, b: 0, u: 0 };
      if (text) text.split('\n').forEach(function (line) {
        var span = el('span'), any = false;
        line.split(/(<\/?[ibu]>)/).forEach(function (part) {
          var tag = /^<(\/?)([ibu])>$/.exec(part);
          if (tag) { st[tag[2]] = tag[1] ? 0 : 1; return; }
          if (!part) return;
          var node = document.createTextNode(part);
          ['u', 'b', 'i'].forEach(function (k) { if (st[k]) { var w = document.createElement(k); w.appendChild(node); node = w; } });
          span.appendChild(node);
          if (part.trim()) any = true;
        });
        if (any) box.appendChild(span);
      });
      box.classList.toggle('on', !!text);
    }
    function tick() {
      if (!live) return;
      var t = video.currentTime, text = '', seen = {};
      for (var i = 0; i < cues.length; i++) {
        if (cues[i].s > t) break;
        // Overlapping copies of one line (segment seams, cut points) show once.
        if (t < cues[i].e && !seen[cues[i].t]) { seen[cues[i].t] = 1; text = text ? text + '\n' + cues[i].t : cues[i].t; }
      }
      render(text);
      if (video.requestVideoFrameCallback && !video.paused) video.requestVideoFrameCallback(tick);
      else setTimeout(tick, 100);
    }
    function load() {
      var u = video._cantvSubUrl || null;
      if (u === url) return;
      url = u;
      cues = [];
      render('');
      if (u) loadCues(u).then(function (c) { if (url === u) cues = c; });
    }
    video.addEventListener('cantv-subs', load);
    load();
    tick();
    video._cantvCapStop = function () { live = false; video.removeEventListener('cantv-subs', load); render(''); };
  }

  function stopClip(video) {
    if (video && video._cantvCapStop) { video._cantvCapStop(); video._cantvCapStop = null; }
    if (!video || video._cantvStopped) return;
    video._cantvStopped = true;
    video._cantvPlayToken = null;
    var pick = video._cantvPick;
    if (pick && !video.ended && video.currentTime > (video._cantvLead || 0) + 1) clipPos(pick.extraId, video.currentTime);
    if (video._hls) { try { video._hls.destroy(); } catch (e) { /* already gone */ } video._hls = null; }
    try { video.pause(); video.removeAttribute('src'); video.load(); } catch (e) { /* detached */ }
  }

  var cardCache = {};
  function cardData(id) {
    var c = cardCache[id];
    if (c && Date.now() - c.at < 300000) return c.p; // the clip itself is drawn locally on every hover (drawClip)
    var p = api('GET', 'cantv/clips/card/' + id + '?lang=' + enc(navigator.language || '')).catch(function (e) { delete cardCache[id]; throw e; });
    cardCache[id] = { at: Date.now(), p: p };
    return p;
  }

  // Hand-off: clicking a playing preview (Spotlight, hover card) into the details page passes the clip along, so the
  // details hero can carry on from the same moment (and show the last frame while it buffers).
  var handoff = null, returned = null;
  function takeReturned(id) {
    var r = returned;
    if (!r || !r._cantvReturn || r._cantvReturn.titleId !== id || Date.now() - r._cantvReturn.at > 6000) return null;
    returned = null;
    return r;
  }
  function makeHandoff(titleId, video) {
    if (!video || !video._cantvPick || video.paused || video.currentTime < (video._cantvLead || 0) + 0.5) return;
    var frame = null;
    try {
      var c = document.createElement('canvas');
      c.width = Math.min(1280, video.videoWidth || 1280);
      c.height = Math.round(c.width * (video.videoHeight || 9) / (video.videoWidth || 16));
      c.getContext('2d').drawImage(video, 0, 0, c.width, c.height);
      frame = c.toDataURL('image/jpeg', 0.82);
    } catch (e) { /* no frame, fine */ }
    var live = null;
    if (video.ownerDocument === document) {
      // Keep it playing in a hidden holder while the page changes; the details page may adopt it (seamless), else it stops in 15 s.
      var hold = document.getElementById('cantv-clip-hold') || document.body.appendChild(el('div', { id: 'cantv-clip-hold', style: 'position:fixed;left:-9999px;top:0;width:16px;height:9px;overflow:hidden;opacity:0;pointer-events:none' }));
      hold.appendChild(video);
      video._cantvHanded = true;
      live = video;
      setTimeout(function () { if (video.parentNode === hold) { stopClip(video); video.remove(); } }, 15000);
    }
    handoff = { titleId: String(titleId).replace(/-/g, ''), pick: video._cantvPick, time: video.currentTime, muted: video.muted, frame: frame, video: live, at: Date.now() };
    document.dispatchEvent(new CustomEvent('cantv:clip-handoff', { detail: handoff }));
  }

  // For other page scripts (Discover's hero, details pages): window.cantvClips.pick(ids, {slot:'hero'}) etc.
  window.cantvClips = {
    pick: function (ids, opts) {
      opts = opts || {};
      return api('GET', 'cantv/clips/pick?ids=' + enc([].concat(ids).join(',')) + '&slot=' + enc(opts.slot || 'card') +
        '&aspect=' + enc(opts.aspect || '16x9') + '&lang=' + enc(navigator.language || '')).then(function (r) { return r.picks; });
    },
    // All of a title's previews in play order (best first), each shaped like a pick.
    list: function (itemId, opts) {
      opts = opts || {};
      return api('GET', 'cantv/clips/list/' + String(itemId).replace(/-/g, '') + '?slot=' + enc(opts.slot || 'details') + '&aspect=' + enc(opts.aspect || '16x9') + '&lang=' + enc(navigator.language || '')).then(function (r) { return r.clips || []; });
    },
    card: cardData,
    play: playClip,
    stop: stopClip,
    // Show this clip's captions in another element (e.g. the details hero after a hand-off). Styled by .cantv-cap-ext
    // unless the page styles its own box; spans, one per line, toggles class 'on' while a cue shows.
    captions: function (video, box) {
      if (!video || !box) return;
      if (video._cantvCapStop) { video._cantvCapStop(); video._cantvCapStop = null; }
      box.classList.add('cantv-cap', 'cantv-cap-ext');
      ownCaptions(video, box);
    },
    // Leaving the details page: give the playing clip back (instead of stopping it), so the Home Spotlight can carry on
    // with the same element when it shows that title again. Not picked up within 6 s = stopped.
    handBack: function (video, itemId) {
      if (!video || !video._cantvPick || video.ended) { stopClip(video); return false; }
      var hold = document.getElementById('cantv-clip-hold') || document.body.appendChild(el('div', { id: 'cantv-clip-hold', style: 'position:fixed;left:-9999px;top:0;width:16px;height:9px;overflow:hidden;opacity:0;pointer-events:none' }));
      if (returned && returned !== video) { stopClip(returned); returned.remove(); }
      hold.appendChild(video);
      video._cantvHanded = false;
      video._cantvReturn = { titleId: String(itemId || '').replace(/-/g, ''), at: Date.now() };
      returned = video;
      setTimeout(function () { if (returned === video) { returned = null; stopClip(video); video.remove(); } }, 6000);
      return true;
    },
    // The clip a click just carried over to this title's details page (once; null if none or older than 15 s).
    takeHandoff: function (itemId) {
      var h = handoff;
      if (!h || h.titleId !== String(itemId || '').replace(/-/g, '') || Date.now() - h.at > 15000) return null;
      handoff = null;
      return h;
    },
    enabled: previewsOn,
    // Details pages: play the title's other previews one after another? (setting; off by default, later clips can spoil)
    chain: function () { return localStorage.getItem('cantv.previewsChain') === 'on'; }
  };

  function runtimeText(ticks) {
    var m = Math.round((ticks || 0) / 6e8);
    if (!m) return '';
    return m >= 60 ? Math.floor(m / 60) + 'h ' + (m % 60 ? (m % 60) + 'm' : '') : m + 'm';
  }
  // Hover-card year (owner, Dec 4 2026; same rule as the Selfish apps): movie "2019"; series "2018–2021",
  // "2018–Now" while Continuing (owner, Dec 4 2026: "2018–Ahora" in Spanish; just "2026" when it started this year, viewer's clock), "2018" for a single year.
  function yearText(d) {
    var y = d.year;
    if (!y) return '';
    if (d.type !== 'series') return String(y);
    if (d.status === 'Continuing') return y >= new Date().getFullYear() ? String(y) : y + '–' + CL.yearNow;
    return d.endYear && d.endYear > y ? y + '–' + d.endYear : String(y);
  }
  var SVG_VOL_OFF = '<svg viewBox="0 0 24 24" width="1em" height="1em" fill="currentColor" aria-hidden="true"><path d="M16.5 12c0-1.77-1.02-3.29-2.5-4.03v2.21l2.45 2.45c.03-.2.05-.41.05-.63zm2.5 0c0 .94-.2 1.82-.54 2.64l1.51 1.51C20.63 14.91 21 13.5 21 12c0-4.28-2.99-7.86-7-8.77v2.06c2.89.86 5 3.54 5 6.71zM4.27 3 3 4.27 7.73 9H3v6h4l5 5v-6.73l4.25 4.25c-.67.52-1.42.93-2.25 1.18v2.06c1.38-.31 2.63-.95 3.69-1.81L19.73 21 21 19.73l-9-9L4.27 3zM12 4 9.91 6.09 12 8.18V4z"/></svg>';
  var SVG_VOL_ON = '<svg viewBox="0 0 24 24" width="1em" height="1em" fill="currentColor" aria-hidden="true"><path d="M3 9v6h4l5 5V4L7 9H3zm13.5 3c0-1.77-1.02-3.29-2.5-4.03v8.05c1.48-.73 2.5-2.25 2.5-4.02zM14 3.23v2.06c2.89.86 5 3.54 5 6.71s-2.11 5.85-5 6.71v2.06c4.01-.91 7-4.49 7-8.77s-2.99-7.86-7-8.77z"/></svg>';
  function soundButton(doc, video, cls) {
    var b = doc.createElement('button');
    b.type = 'button';
    b.className = cls;
    b.setAttribute('aria-label', CL.sound);
    function draw() { b.innerHTML = video.muted ? SVG_VOL_OFF : SVG_VOL_ON; b.setAttribute('aria-pressed', video.muted ? 'false' : 'true'); }
    b.addEventListener('click', function (e) {
      e.preventDefault(); e.stopPropagation();
      video.muted = !video.muted;
      setSound(!video.muted);
      if (!video.muted && video.paused) video.play().catch(function () { /* ignore */ });
      draw();
    });
    video.addEventListener('volumechange', draw);
    video.addEventListener('playing', draw);
    draw();
    return b;
  }

  // ---------------- hover card (desktop only), styled like our menus: Abyss glass, accent from the theme
  var FINE = window.matchMedia('(hover: hover) and (pointer: fine)');
  var CARD_TYPES = { Movie: 1, Series: 1, Season: 1, Episode: 1, '': 1 };
  var hc = { card: null, timer: null, pop: null, video: null, closeT: null, vidT: null, quiet: null, opens: [] };
  var lastPt = { x: -1, y: -1 };
  document.addEventListener('mousemove', function (e) { lastPt.x = e.clientX; lastPt.y = e.clientY; }, { passive: true, capture: true });
  function pointIn(node) { var r = node.getBoundingClientRect(); return lastPt.x >= r.left && lastPt.x <= r.right && lastPt.y >= r.top && lastPt.y <= r.bottom; }
  // Lowest edge of a visible fixed bar across the top (Jellyfin's .skinHeader, Abyss's header pill), + a small gap.
  function hcTopLimit() {
    var lim = 12;
    var bars = document.querySelectorAll('.skinHeader, header');
    for (var i = 0; i < bars.length; i++) {
      var b = bars[i], s = getComputedStyle(b);
      if (s.position !== 'fixed' && s.position !== 'sticky') continue;
      if (s.visibility === 'hidden' || s.display === 'none' || parseFloat(s.opacity) < 0.1) continue;
      var rb = b.getBoundingClientRect();
      if (rb.top > 4 || rb.height < 8 || rb.height > innerHeight / 3 || rb.width < innerWidth / 2) continue;
      lim = Math.max(lim, Math.round(rb.bottom) + 8);
    }
    return lim;
  }
  function hcLog(why) { if (localStorage.getItem('cantv.debug') === '1') console.log('[cantv-hc]', why); }
  function hoverCardTarget(t) {
    var c = t && t.closest ? t.closest('.card[data-id]') : null;
    if (!c || c.closest('.cantv-hc, .cantv-p-sheet, #videoOsdPage')) return null;
    return CARD_TYPES[c.getAttribute('data-type') || ''] ? c : null;
  }
  document.addEventListener('mouseover', function (e) {
    if (!FINE.matches || !ready() || localStorage.getItem('cantv.hoverCards') === 'off') return;
    if (hc.pop && hc.pop.contains(e.target)) { clearTimeout(hc.closeT); return; }
    var c = hoverCardTarget(e.target);
    if (hc.quiet && c !== hc.quiet) hc.quiet = null;
    if (c === hc.card) return;
    clearTimeout(hc.timer);
    hc.card = c;
    if (!c || c === hc.quiet) { if (c) hcLog('quiet'); return; }
    cardData(c.getAttribute('data-id')).catch(function () { /* shown as failure on open */ });
    prefetchArt(c);
    hcLog('arm ' + c.getAttribute('data-id'));
    hc.timer = setTimeout(function () { hcLog('fire same=' + (hc.card === c) + ' hover=' + c.matches(':hover') + ' in=' + pointIn(c)); if (hc.card === c && pointIn(c) && !(ov.tray && ov.tray.classList.contains('on'))) openHoverCard(c); }, 400);   // not while the like tray is open
  }, true);
  document.addEventListener('mouseout', function (e) {
    var to = e.relatedTarget;
    if (hc.quiet && hc.quiet.contains(e.target) && !hc.quiet.contains(to) && !(to && to.closest && to.closest('.cantv-hc'))) hc.quiet = null;
    if (hc.card && !hc.pop && hc.card.contains(e.target) && !hc.card.contains(to)) { hcLog('out ' + (to && to.className)); clearTimeout(hc.timer); hc.card = null; }
  }, true);
  // Only a scroll that actually moves the card closes it (rows and pages fire scroll events for many other reasons).
  window.addEventListener('scroll', function () {
    if (!hc.pop || !hc.anchor) return;
    var r = hc.anchor.getBoundingClientRect();
    if (Math.abs(r.top - hc.anchorTop) > 6 || Math.abs(r.left - hc.anchorLeft) > 6) { hcLog('scroll'); closeHoverCard(); }
  }, true);
  document.addEventListener('keydown', function (e) { if (e.key === 'Escape') closeHoverCard(); });

  function closeHoverCard(now) {
    clearTimeout(hc.vidT); clearTimeout(hc.closeT);
    var pop = hc.pop;
    var src = hc.anchorCard;
    if (pop && src && pointIn(src)) hc.quiet = src;
    // The pointer already moved on to another card: keep its pending open; otherwise forget the hover.
    if (!hc.card || hc.card === src || !pointIn(hc.card)) { clearTimeout(hc.timer); hc.card = null; }
    if (!pop) return;
    hc.pop = null;
    pop.style.pointerEvents = 'none';
    if (hc.video && !hc.video._cantvHanded) stopClip(hc.video);
    hc.video = null;
    spotResumeAll();
    if (now) { pop.remove(); if (src) src.classList.remove('cantv-hc-src'); return; }
    // Shrink back into the card while the card fades back in (Netflix).
    var still = src && src.isConnected && (src.querySelector('.cardScalable') || src).getBoundingClientRect();
    if (still && Math.abs(still.top - hc.anchorTop) < 6 && Math.abs(still.left - hc.anchorLeft) < 6 && pop._from) pop.style.transform = pop._from;
    pop.classList.remove('open');
    pop.classList.add('closing');
    if (src) {
      src.classList.add('cantv-hc-back');
      src.classList.remove('cantv-hc-src');
      setTimeout(function () { src.classList.remove('cantv-hc-back'); }, 400);
    }
    setTimeout(function () { pop.remove(); }, 260);
  }

  function openHoverCard(card) {
    closeHoverCard(true);
    var nowMs = Date.now();
    hc.opens = hc.opens.filter(function (o) { return nowMs - o.t < 4000; });
    if (hc.opens.filter(function (o) { return o.card === card; }).length >= 3) { hcLog('loop guard'); hc.quiet = card; return; }
    hc.opens.push({ card: card, t: nowMs });
    var id = card.getAttribute('data-id');
    var box = card.querySelector('.cardScalable') || card;
    var r = box.getBoundingClientRect();
    if (r.width < 60 || r.bottom < 0 || r.top > innerHeight) return;
    // The whole card (poster + title/year underneath) is what the hover card covers.
    var cr = (card.querySelector('.cardBox') || box).getBoundingClientRect();
    var portrait = r.height > r.width * 1.15;
    var BODY_H = 160; // buttons + meta + moods, roughly
    var W = Math.round(Math.min(Math.max(r.width * (portrait ? 2.25 : 1.7), 380), 540));
    // A tall poster: the card is at least as tall as the poster, so it fully replaces it.
    if (portrait && W * 9 / 16 + BODY_H < cr.height + 16) W = Math.round(Math.min(620, (cr.height + 16 - BODY_H) * 16 / 9));
    var mh = Math.round(W * 9 / 16);
    var estH = Math.max(mh + BODY_H, cr.height + 16);
    // Stay inside the row (Abyss's gutters), not just the window.
    // The nearest row box that is actually laid out: a wrapper with an empty box (display:contents, a custom home
    // section) would pin every card's right edge to the card itself and push it off-centre.
    var rr = null;
    for (var rn = card.parentElement; rn && rn !== document.body && !rr; rn = rn.parentElement) {
      if (!rn.matches('.emby-scroller, .itemsContainer, .verticalSection')) continue;
      var rb = rn.getBoundingClientRect();
      if (rb.width >= r.width && rb.left <= r.left + 1 && rb.right >= r.right - 1) rr = rb;
    }
    if (!rr) rr = { left: 0, right: innerWidth };
    hcLog('row ' + Math.round(rr.left) + '-' + Math.round(rr.right) + ' card ' + Math.round(r.left) + '-' + Math.round(r.right));
    var minL = Math.max(12, Math.min(rr.left, r.left)), maxR = Math.min(innerWidth - 12, Math.max(rr.right, r.right));
    // Centered on the poster when it fits; near an edge of the row/window it shifts just enough to stay inside.
    var left = Math.round(Math.min(Math.max(r.left + r.width / 2 - W / 2, minL), Math.max(minL, maxR - W)));
    // Placed once (final height estimated), so it never slides away from the pointer.
    // Never under the top bar (Abyss's floating pill lives in a fixed full-width header).
    var topMin = hcTopLimit();
    var top = Math.round(Math.max(topMin, Math.min(cr.top + cr.height / 2 - estH / 2, innerHeight - estH - 12)));

    var still = el('img', { class: 'cantv-hc-still', alt: '' });
    var media = el('div', { class: 'cantv-hc-media' }, [still]);
    var body = el('div', { class: 'cantv-hc-body' }, [el('div', { class: 'cantv-skel cantv-hc-skel' }), el('div', { class: 'cantv-skel cantv-hc-skel short' })]);
    var pop = el('div', { class: 'cantv-hc cantv-scope cantv-glass', style: 'left:' + left + 'px;top:' + top + 'px;width:' + W + 'px' + ';min-height:' + Math.round(cr.height + 16) + 'px', role: 'dialog' }, [media, body]);
    // The card's own image fills the still until the backdrop arrives.
    var cardImg = card.querySelector('.cardImageContainer');
    var bg = cardImg && /url\("?([^")]+)"?\)/.exec(cardImg.style.backgroundImage || '');
    if (bg && !portrait) { still.src = bg[1]; still.classList.add('ready'); }
    // Tall posters: their own (already loaded) picture, blurred, fills the box until the landscape art arrives.
    else if (bg) media.style.setProperty('--hc-poster', 'url("' + bg[1].replace(/"/g, '%22') + '")');
    // A wide card keeps ITS picture (same artwork, just sharper); thumbs already carry the title, so no logo on top.
    var cardArt = !portrait && bg ? bg[1] : null;
    var artType = cardArt ? ((/\/Images\/(\w+)/.exec(cardArt) || [])[1] || '') : '';
    if (cardArt) {
      cardArt = cardArt.replace(/([?&])(fillWidth|fillHeight|maxWidth|maxHeight|width|height)=\d+/gi, '$1').replace(/[?&]{2,}/g, function (m) { return m[0]; }).replace(/[?&]$/, '');
      cardArt += (cardArt.indexOf('?') < 0 ? '?' : '&') + 'maxWidth=' + Math.round(W * 1.6);
    }
    document.body.appendChild(pop);
    hc.pop = pop;
    hc.card = card;
    // The height above is a guess; when the real content runs past the bottom of the window, move up just enough
    // (never above the top bar, never down).
    if (window.ResizeObserver) {
      var fitRo = new ResizeObserver(function () {
        if (!pop.isConnected) { fitRo.disconnect(); return; }
        var t = parseInt(pop.style.top, 10), over = t + pop.offsetHeight - (innerHeight - 12);
        if (over > 0) { var nt = Math.max(topMin, t - over); if (nt < t) { pop.style.top = nt + 'px'; hcLog('fit up ' + (t - nt)); } }
      });
      fitRo.observe(pop);
    }
    hc.anchor = box; hc.anchorCard = card; hc.anchorTop = r.top; hc.anchorLeft = r.left;

    // Grow out of the card (Netflix: from ~2/3 size, slightly lower, to full size).
    var s = r.width / W;
    var dy = (r.top + r.height / 2) - (top + estH / 2);
    pop.style.transformOrigin = '50% ' + Math.round(estH / 2) + 'px';
    pop._from = 'translate(' + Math.round((r.left + r.width / 2) - (left + W / 2)) + 'px,' + Math.round(dy) + 'px) scale(' + s.toFixed(3) + ')';
    pop.style.transform = pop._from;
    card.classList.add('cantv-hc-src'); // the original card hides while its hover card is open
    requestAnimationFrame(function () { requestAnimationFrame(function () { pop.style.transform = ''; pop.classList.add('open'); }); });

    pop.addEventListener('mouseleave', function (e) {
      lastPt.x = e.clientX; lastPt.y = e.clientY; // the pointer may now be over an iframe (Spotlight), where we can't see it move
      // Moving back onto the card underneath doesn't count as leaving.
      hc.closeT = setTimeout(function () { if (hc.pop === pop && !pop.matches(':hover')) { hcLog('mouseleave'); closeHoverCard(); } }, 150);
    });
    pop.addEventListener('mouseenter', function () { clearTimeout(hc.closeT); });
    // Resting the pointer on a playing card fades the logo and sound button away; any movement brings them back.
    var idleT = null;
    function wake() { media.classList.remove('idle'); clearTimeout(idleT); idleT = setTimeout(function () { if (media.classList.contains('playing')) media.classList.add('idle'); }, 2200); }
    pop.addEventListener('mousemove', wake);
    media.addEventListener('cantv-playing', wake);
    media.addEventListener('click', function () { if (hc.video && hc.data) makeHandoff(hc.data.id, hc.video); closeHoverCard(true); openCard(card, id); });

    cardData(id).then(function (d) {
      if (hc.pop !== pop) return;
      hc.data = d;
      var tid = d.id;
      // The picture: a wide card's own art; otherwise the title's landscape key art (Thumb, title printed in);
      // only when it has none, the backdrop with the logo laid over it.
      function show(url, withLogo) {
        var hi = new Image();
        hi.onload = function () {
          if (hc.pop !== pop) return;
          still.src = url;
          still.classList.add('ready');
          if (!withLogo) return;
          if (d.hasLogo) media.insertBefore(el('img', { class: 'cantv-hc-logo', alt: d.name, src: ApiClient.getUrl('Items/' + tid + '/Images/Logo', { maxWidth: 360, quality: 90 }) }), media.querySelector('.cantv-hc-badge'));
          else media.insertBefore(el('div', { class: 'cantv-hc-name', text: d.name }), media.querySelector('.cantv-hc-badge'));
        };
        hi.onerror = function () { if (url !== fallback) show(fallback, true); };
        hi.src = url;
      }
      var fallback = ApiClient.getUrl('Items/' + tid + '/Images/' + (d.hasBackdrop ? 'Backdrop/0' : 'Primary'), { maxWidth: 900, quality: 85 });
      if (cardArt) show(cardArt, artType !== 'Thumb');
      else show(thumbUrl(tid), false);
      var badge = d.badge === 'requested' ? CL.requested : d.badge === 'newSeason' ? CL.newSeason : d.badge === 'newEpisodes' ? CL.newEpisodes : d.badge === 'new' ? CL.newMovie : null;
      if (badge) media.appendChild(el('span', { class: 'cantv-hc-badge', text: badge }));
      fillHoverBody(pop, body, card, d);

      // The clip, ~1.45 s after the pointer arrived (Netflix's timing); fades in once it really plays.
      var clip = drawClip(d, tid);
      if (clip && (clip.hls || clip.mp4) && previewsOn()) {
        hc.vidT = setTimeout(function () {
          if (hc.pop !== pop) return;
          var v = el('video', { class: 'cantv-hc-video', muted: '', playsinline: '' });
          v.muted = true;
          media.insertBefore(v, still.nextSibling);
          hc.video = v;
          v.addEventListener('playing', function () { if (hc.pop === pop) { media.classList.add('playing'); spotPauseAll(); media.dispatchEvent(new Event('cantv-playing')); } });
          v.addEventListener('ended', function () { media.classList.remove('playing'); });
          v.addEventListener('cantv-clip-failed', function () { media.classList.remove('playing'); });
          media.appendChild(soundButton(document, v, 'cantv-hc-sound'));
          var cap = el('div', { class: 'cantv-cap cantv-hc-cap', 'aria-live': 'off' });
          media.appendChild(cap);
          playClip(v, clip, { captions: cap });
        }, 1050);
      }
    }).catch(function (er) {
      console.warn('[cantv-hc] card data failed', er);
      if (hc.pop === pop) { hcLog('data failed'); closeHoverCard(true); hc.quiet = card; }
    });
  }

  // When a show's next episode lands here (owner's wording, Nov 24 2026):
  //   "New season, New episodes drop on Saturday ~3pm" · first season "New episodes coming Saturday ~3pm" ·
  //   last episode of a season "Season Finale drops on Saturday ~3pm" ("Series Finale" when the show ends).
  // The server sends the expected arrival (UTC, from TMDB's next air date + how late episodes usually land here); the
  // day and hour are the viewer's own. "today" / "tomorrow" when close, else just the weekday (owner: never a date).
  function scheduleText(sc) {
    if (!sc || !sc.next) return null;
    var t = new Date(sc.next);
    if (isNaN(t)) return null;
    var loc = ES ? 'es' : 'en';
    var now = new Date(), d0 = new Date(now.getFullYear(), now.getMonth(), now.getDate());
    var d1 = new Date(t.getFullYear(), t.getMonth(), t.getDate());
    var days = Math.round((d1 - d0) / 864e5);
    if (days < -1) return null;
    var bare, on;
    if (days <= 0) { bare = on = CL.today; }
    else if (days === 1) { bare = on = CL.tomorrow; }
    else {
      var wd = t.toLocaleDateString(loc, { weekday: 'long' });
      bare = ES ? 'el ' + wd : wd;
      on = ES ? 'el ' + wd : 'on ' + wd;
    }
    if (sc.timeKnown) {
      var r = new Date(t.getTime() + 30 * 60000);   // nearest hour
      var h = r.getHours();
      var hour = ES ? '~' + h + ' h' : '~' + ((h % 12) || 12) + (h < 12 ? 'am' : 'pm');
      bare += ' ' + hour; on += ' ' + hour;
    }
    var f = sc.finale === 'series' ? CL.schedFinaleSeries : sc.finale === 'season' ? CL.schedFinale : sc.firstSeason ? CL.schedComing : CL.schedNew;
    return fmt(f, bare, on);
  }
  window.cantvSchedule = scheduleText;

  function thumbUrl(id) { return ApiClient.getUrl('Items/' + id + '/Images/Thumb', { maxWidth: 900, quality: 88 }); }
  // Tall posters: start loading the landscape art during the hover delay, so the card opens with it.
  function prefetchArt(card) {
    var box = card.querySelector('.cardScalable') || card, r = box.getBoundingClientRect();
    if (r.height > r.width * 1.15) { var im = new Image(); im.src = thumbUrl(card.getAttribute('data-id')); }
  }
  // Taste-weighted draw among the title's candidate clips, done here on every hover: instant, varies, repeats allowed.
  function drawClip(d, tid) {
    var list = (d && d.clips) || [], kept = tid && stickyClip[tid], got = null;
    if (kept) {
      for (var k = 0; k < list.length; k++) if (list[k].clip && list[k].clip.extraId === kept) return list[k].clip;
      if (d && d.clip && d.clip.extraId === kept) return d.clip;
    }
    if (!list.length) got = d && d.clip;
    else {
      var sum = list.reduce(function (a, x) { return a + (+x.weight || 0); }, 0), roll = Math.random() * sum;
      for (var i = 0; i < list.length && !got; i++) { roll -= +list[i].weight || 0; if (roll <= 0) got = list[i].clip; }
      if (!got) got = list[list.length - 1].clip;
    }
    if (got && tid) stickyClip[tid] = got.extraId;
    return got;
  }
  function goDetails(id) { location.hash = '#/details?id=' + id + '&serverId=' + ApiClient.serverId(); }
  // Open a card's title the way Jellyfin's own click does (its router, same page setup), falling back to the URL.
  function openCard(card, id) {
    var own = card && card.isConnected && card.querySelector('[data-action="link"], .cardImageContainer.itemAction, a.cardImageContainer');
    if (own) own.click(); else goDetails(id);
  }

  // Language flags (SVG, flag-icons on jsDelivr: Windows can't draw flag emoji). One flag per language, not per country list.
  var FLAG_OF = { en: 'us', 'en-GB': 'gb', es: 'es', 'es-ES': 'es', 'es-419': 'mx', pt: 'pt', 'pt-PT': 'pt', 'pt-BR': 'br', ja: 'jp', ko: 'kr',
    zh: 'cn', fr: 'fr', 'fr-CA': 'ca', de: 'de', it: 'it', ru: 'ru', th: 'th', pl: 'pl', tr: 'tr', ar: 'sa', hi: 'in', nl: 'nl', sv: 'se',
    no: 'no', da: 'dk', fi: 'fi', cs: 'cz', hu: 'hu', el: 'gr', he: 'il', id: 'id', ms: 'my', vi: 'vn', uk: 'ua', ro: 'ro', fil: 'ph', ca: 'es-ct' };
  var langNames = null;
  try { langNames = new Intl.DisplayNames([navigator.language || 'en'], { type: 'language' }); } catch (e) { /* old browser */ }
  function langName(code) { try { var n = langNames && langNames.of(code); return n ? n.charAt(0).toUpperCase() + n.slice(1) : code; } catch (e) { return code; } }
  function flag(code, kind, available, tip) {
    var cc = FLAG_OF[code] || FLAG_OF[String(code).split('-')[0]];
    if (!cc) return null;
    var f = el('span', { class: 'cantv-hc-flag' + (available === false ? ' na' : '') + ' ' + kind, title: tip, 'aria-label': tip }, [
      el('span', { class: 'cantv-hc-flagimg' }, [el('img', { alt: '', src: 'https://cdn.jsdelivr.net/gh/lipis/flag-icons@7.2.3/flags/4x3/' + cc + '.svg', loading: 'lazy' })])
    ]);
    if (kind === 'dub') f.appendChild(el('span', { class: 'material-icons', 'aria-hidden': 'true', text: 'record_voice_over' }));
    if (kind === 'subs') f.appendChild(el('span', { class: 'material-icons', 'aria-hidden': 'true', text: 'closed_caption' }));
    return f;
  }
  function langFlags(l) {
    if (!l || !l.source) return null;
    var row = el('span', { class: 'cantv-hc-langs' });
    var add = function (n) { if (n) row.appendChild(n); };
    add(flag(l.source, 'orig', true, fmt(CL.lOrig, langName(l.source))));
    if (l.dub) add(flag(l.dub.code, 'dub', l.dub.available, fmt(l.dub.available ? CL.lDub : CL.lDubNo, langName(l.dub.code))));
    if (l.subs) add(flag(l.subs.code, 'subs', l.subs.available, fmt(l.subs.available ? CL.lSubs : CL.lSubsNo, langName(l.subs.code))));
    return row.children.length ? row : null;
  }

  function circle(icon_, title, cls, onClick) {
    var b = el('button', { class: 'cantv-hc-btn ' + (cls || ''), type: 'button', title: title, 'aria-label': title }, [icon_]);
    b.addEventListener('click', function (e) { e.preventDefault(); e.stopPropagation(); onClick(b); });
    return b;
  }

  function fillHoverBody(pop, body, card, d) {
    body.textContent = '';
    var row = el('div', { class: 'cantv-hc-row' });
    // Play = the card's own play/resume button, so Jellyfin decides resume vs next episode exactly as on the card.
    row.appendChild(circle(icon('play_arrow'), CL.play, 'primary', function () {
      var own = card.querySelector('[data-action="resume"], [data-action="play"]');
      closeHoverCard(true);
      if (own) own.click(); else openCard(card, card.getAttribute('data-id'));
    }));
    // Favorites = a heart (owner, Dec 3 2026: it was a +): outline when off, filled red when on.
    var fav = d.isFavorite;
    row.appendChild(circle(icon(fav ? 'favorite' : 'favorite_border'), fav ? CL.unfav : CL.fav, 'cantv-hc-fav' + (fav ? ' on' : ''), function (b) {
      api(fav ? 'DELETE' : 'POST', 'UserFavoriteItems/' + d.id).then(function () {
        fav = !fav;
        d.isFavorite = fav;
        b.replaceChildren(icon(fav ? 'favorite' : 'favorite_border'));
        b.classList.toggle('on', fav);
        b.title = fav ? CL.unfav : CL.fav;
        b.setAttribute('aria-label', b.title);
      }).catch(fail);
    }));
    row.appendChild(hoverRate(d));
    row.appendChild(el('span', { class: 'cantv-grow' }));
    // ⋮ = the card's own Jellyfin menu (owner, Dec 3 2026), opened where this button is.
    if (canItemMenu(card)) row.appendChild(circle(icon('more_vert'), CL.menu, '', function (b) { openItemMenu(card, b); }));
    row.appendChild(circle(icon('expand_more'), CL.more, '', function () { closeHoverCard(true); openCard(card, card.getAttribute('data-id')); }));
    body.appendChild(row);

    var meta = el('div', { class: 'cantv-hc-meta' }, [el('span', { text: d.type === 'series' ? CL.show : CL.movie })]);
    var years = yearText(d);
    if (years) meta.appendChild(el('span', { text: years }));
    if (d.officialRating) meta.appendChild(el('span', { class: 'cantv-hc-box', text: d.officialRating }));
    if (d.type === 'series' && d.seasons) meta.appendChild(el('span', { text: d.seasons === 1 ? CL.season1 : fmt(CL.seasons, d.seasons) }));
    else if (d.runTimeTicks) meta.appendChild(el('span', { text: runtimeText(d.runTimeTicks) }));
    if (d.quality) meta.appendChild(el('span', { class: 'cantv-hc-box small', text: d.quality }));
    if (d.spatial) meta.appendChild(el('span', { class: 'cantv-hc-spatial' }, [icon('surround_sound'), CL.spatial]));
    body.appendChild(meta);
    var sched = scheduleText(d.schedule);
    if (sched) body.appendChild(el('div', { class: 'cantv-hc-sched' }, [icon('event_repeat'), sched]));
    var flags = langFlags(d.langs);
    if ((d.moods && d.moods.length) || flags) {
      var moods = el('div', { class: 'cantv-hc-moods' });
      (d.moods || []).forEach(function (m, i) {
        if (i) moods.appendChild(el('span', { class: 'cantv-hc-dot', 'aria-hidden': 'true', text: '•' }));
        moods.appendChild(el('span', { text: m }));
      });
      if (flags) moods.appendChild(flags);
      body.appendChild(moods);
    }
  }

  // The rating button: shows your tier; hovering it opens the four tiers above it (like Netflix's thumbs).
  function hoverRate(d) {
    var wrap = el('span', { class: 'cantv-hc-rate' });
    var btn = el('button', { class: 'cantv-hc-btn', type: 'button', title: CL.rate, 'aria-label': CL.rate }, [icon('thumb_up_off_alt')]);
    var tray = el('span', { class: 'cantv-hc-tray cantv-glass' });
    wrap.appendChild(btn);
    wrap.appendChild(tray);
    var key = null, current = null, busy = false;
    function draw() {
      btn.replaceChildren(current ? tierIcon(current) : icon('thumb_up_off_alt'));
      btn.classList.toggle('rated', !!current);
      if (current) btn.classList.add('cantv-tier-' + TIERS[current].k);
      tray.textContent = '';
      [1, 2, 3, 4].forEach(function (n) {
        var b = el('button', { class: 'cantv-tier-btn cantv-tier-' + TIERS[n].k + (current === n ? ' on' : ''), type: 'button', title: current === n ? CL.clearRating : L['tier' + n], 'aria-pressed': current === n ? 'true' : 'false' }, [tierIcon(n)]);
        b.addEventListener('click', function (e) {
          e.stopPropagation();
          if (busy || !key) return;
          busy = true;
          var p = current === n ? api('DELETE', 'cantv/ratings/' + enc(key)) : api('PUT', 'cantv/ratings/' + enc(key), { value: n });
          p.then(function (r) { busy = false; current = r && r.mine; btn.className = 'cantv-hc-btn'; draw(); rated(key, current); tasteChanged({ key: key, rating: current }); })
            .catch(function (er) { busy = false; fail(er); });
        });
        tray.appendChild(b);
      });
    }
    draw();
    loadMe().then(function (m) {
      if (!m.canWrite) { wrap.style.display = 'none'; return null; }
      return keyOf(d.id).then(function (k) {
        key = k.threadKey || k.key;
        return api('GET', 'cantv/ratings/' + enc(key));
      }).then(function (r) { current = r && r.mine; rateMem[key] = current || 0; draw(); });
    }).catch(function () { wrap.style.display = 'none'; });
    return wrap;
  }

  // Jellyfin's item menu for a card. Its emby-itemscontainer handles any .itemAction[data-action=menu] inside a card and anchors
  // the menu to that element, so a hidden one is put where the pointer is (the hover card covers the card's own ⋮).
  function canItemMenu(card) { return !!(card && (card.closest('.itemsContainer, [is="emby-itemscontainer"]') || card.querySelector('[data-action="menu"]'))); }
  function openItemMenu(card, from) {
    var r = from.getBoundingClientRect();
    closeHoverCard(true);
    if (!card || !card.isConnected) return;
    if (!card.closest('.itemsContainer, [is="emby-itemscontainer"]')) { var own = card.querySelector('[data-action="menu"]'); if (own) own.click(); return; }
    var t = el('button', { type: 'button', class: 'itemAction cantv-menu-anchor', 'data-action': 'menu', tabindex: '-1', 'aria-hidden': 'true' });
    t.style.cssText = 'position:fixed;margin:0;padding:0;border:0;opacity:0;pointer-events:none;left:' + r.left + 'px;top:' + r.top + 'px;width:' + r.width + 'px;height:' + r.height + 'px';
    (card.querySelector('.cardBox') || card).appendChild(t);
    var g = t.getBoundingClientRect();   // rows scroll with a transform, which moves position:fixed: correct for it
    t.style.left = (2 * r.left - g.left) + 'px';
    t.style.top = (2 * r.top - g.top) + 'px';
    t.click();
    setTimeout(function () { t.remove(); }, 2000);
  }

  // ---------------- Like button on the plain card hover (owner, Dec 3 2026): Jellyfin's ✓ ♥ ⋮ become ✓ ♥ 👍 ⋮.
  // Same rating as the hover card's (the show for an episode). Hovering it opens the four tiers above it.
  var rateMem = {};   // mediaKey -> tier (0 = none), this page load only
  function rated(key, v) {
    rateMem[key] = v || 0;
    [].forEach.call(document.querySelectorAll('.cantv-ov-like'), function (b) { if (b._cantvKey === key) { b._cantvRate = v || 0; ovDraw(b); } });
    if (ov.btn && ov.btn._cantvKey === key) ovTrayDraw();
  }
  var ov = { tray: null, btn: null, hideT: 0, busy: false };
  function ovDraw(b) {
    var v = b._cantvRate;
    b.className = 'cardOverlayButton cardOverlayButton-hover paper-icon-button-light cantv-ov-like' + (v ? ' rated cantv-tier-' + TIERS[v].k : '');
    b.replaceChildren(v ? tierIcon(v) : el('span', { class: 'material-icons cardOverlayButtonIcon cardOverlayButtonIcon-hover thumb_up_off_alt', 'aria-hidden': 'true' }));
  }
  function ovTrayDraw() {
    var b = ov.btn, tray = ov.tray;
    if (!b || !tray) return;
    var cur = b._cantvRate || 0;
    tray.textContent = '';
    [1, 2, 3, 4].forEach(function (n) {
      var t = el('button', { class: 'cantv-tier-btn cantv-tier-' + TIERS[n].k + (cur === n ? ' on' : ''), type: 'button', title: cur === n ? CL.clearRating : L['tier' + n], 'aria-pressed': cur === n ? 'true' : 'false' }, [tierIcon(n)]);
      t.addEventListener('click', function (e) {
        e.preventDefault(); e.stopPropagation();
        var key = b._cantvKey;
        if (ov.busy || !key) return;
        ov.busy = true;
        var p = cur === n ? api('DELETE', 'cantv/ratings/' + enc(key)) : api('PUT', 'cantv/ratings/' + enc(key), { value: n });
        p.then(function (r) { ov.busy = false; var v = (r && r.mine) || 0; rated(key, v); tasteChanged({ key: key, rating: v || null }); })
          .catch(function (er) { ov.busy = false; fail(er); });
      });
      tray.appendChild(t);
    });
  }
  function ovOpen(b) {
    clearTimeout(ov.hideT);
    if (!b._cantvKey) return;
    if (!ov.tray) {
      ov.tray = el('div', { class: 'cantv-ov-tray cantv-scope cantv-glass', role: 'group', 'aria-label': CL.rate });
      ov.tray.addEventListener('mouseenter', function () { clearTimeout(ov.hideT); });
      ov.tray.addEventListener('mouseleave', ovLater);
      document.body.appendChild(ov.tray);
    }
    ov.btn = b;
    ovTrayDraw();
    var r = b.getBoundingClientRect(), tr = ov.tray.getBoundingClientRect();
    var left = Math.max(8, Math.min(innerWidth - tr.width - 8, r.left + r.width / 2 - tr.width / 2));
    ov.tray.style.left = Math.round(left) + 'px';
    ov.tray.style.top = Math.round(Math.max(8, r.top - tr.height - 8)) + 'px';
    ov.tray.classList.add('on');
  }
  function ovHide() { clearTimeout(ov.hideT); if (ov.tray) ov.tray.classList.remove('on'); ov.btn = null; }
  function ovLater() { clearTimeout(ov.hideT); ov.hideT = setTimeout(ovHide, 220); }
  function addOverlayLike(card) {
    var br = card.querySelector('.cardOverlayButton-br');
    if (!br || br.querySelector('.cantv-ov-like')) return;
    if (!br.querySelector('[is="emby-ratingbutton"], [is="emby-playstatebutton"], [data-action="menu"]')) return;
    var id = card.getAttribute('data-id');
    var b = el('button', { type: 'button', title: CL.rate, 'aria-label': CL.rate });
    b._cantvRate = 0;
    ovDraw(b);
    b.style.display = 'none';   // until we know this account can rate and the title has a key
    br.insertBefore(b, br.querySelector('[data-action="menu"]'));
    b.addEventListener('click', function (e) { e.preventDefault(); e.stopPropagation(); if (ov.btn === b && ov.tray.classList.contains('on')) ovHide(); else ovOpen(b); });
    b.addEventListener('mouseenter', function () { ovOpen(b); });
    b.addEventListener('mouseleave', ovLater);
    loadMe().then(function (m) {
      if (!m.canWrite) return null;
      return keyOf(id).then(function (k) {
        var key = k.threadKey || k.key;
        b._cantvKey = key;
        b.style.display = '';
        if (key in rateMem) { b._cantvRate = rateMem[key]; ovDraw(b); return null; }
        return api('GET', 'cantv/ratings/' + enc(key)).then(function (r) { rateMem[key] = (r && r.mine) || 0; b._cantvRate = rateMem[key]; ovDraw(b); });
      });
    }).catch(function () { /* stays hidden */ });
  }
  document.addEventListener('mouseover', function (e) {
    if (!FINE.matches || !ready()) return;
    var c = hoverCardTarget(e.target);
    if (!c) return;
    addOverlayLike(c);
    setTimeout(function () { addOverlayLike(c); }, 80);   // Jellyfin may build the overlay on its own mouseenter
  }, true);
  window.addEventListener('scroll', function () { if (ov.btn) ovHide(); }, true);

  // ---------------- Spotlight (Abyss's banner, an iframe on Home and Discover): the clip plays behind the logo
  // Abyss's own code is untouched: we only watch which title it shows, put a <video> in its backdrop, and hold its
  // 5-second auto-advance while the clip runs (its timers go through the iframe's setTimeout, wrapped here).
  var SPOT_CSS = [
    'html.cantv-spot-ext,html.cantv-spot-ext body,html.cantv-spot-ext #backdrop{background:transparent!important}',
    '#backdrop img{transition:opacity .8s ease}',
    'html.cantv-spot-ext #backdrop img{opacity:0!important;transition:opacity .4s ease}',
    '#backdrop .cantv-spot-video{position:absolute;inset:0;width:100%;height:100%;object-fit:cover;opacity:0;transition:opacity .4s ease,transform .4s ease;pointer-events:none;transform:scale(var(--cantv-crop,1))}',
    '#backdrop .cantv-spot-video.on{opacity:1}',
    '#backdrop .cantv-spot-video.out{transition:opacity .8s ease;opacity:0}',
    'body.cantv-spot-quiet #plot,body.cantv-spot-quiet #meta,body.cantv-spot-quiet #episode-label,body.cantv-spot-quiet #progress-wrap{opacity:0;transition:opacity .4s ease}',
    '#plot,#meta,#episode-label,#progress-wrap{transition:opacity .4s ease}',
    '#logo{transition:transform .6s cubic-bezier(.16,1,.3,1);transform-origin:left bottom}',
    'body.cantv-spot-quiet #logo{transform:scale(.8)}',
    '.cantv-spot-sound{position:absolute;right:4%;bottom:12%;z-index:5;width:42px;height:42px;border-radius:50%;display:none;align-items:center;justify-content:center;',
    'font-size:20px;color:#fff;cursor:pointer;background:rgba(var(--abyss-glass-tint,42,42,42),.55);border:1px solid rgba(255,255,255,.35);-webkit-backdrop-filter:blur(12px);backdrop-filter:blur(12px)}',
    '.cantv-spot-sound:hover{background:rgba(255,255,255,.18)}',
    'body.cantv-spot-has .cantv-spot-sound{display:flex}',
    '.cantv-spot-cap{color:#fff;font-weight:400;text-shadow:#000 0 0 7px}',
    '.cantv-spot-cap{position:absolute;left:50%;bottom:19%;transform:translateX(-50%);z-index:4;width:min(70vw,1100px);text-align:center;pointer-events:none;opacity:0;transition:opacity .15s}',
    '.cantv-spot-cap.on{opacity:1}',
    '.cantv-spot-cap span{display:table;margin:.12em auto 0;padding:0 .2em;font-size:calc(clamp(16px,1.6vw,34px) * var(--cap-scale,1));line-height:1.3;background:var(--cap-bg,transparent)}'
  ].join('');
  var spots = [];
  function scanSpotlights() {
    [].forEach.call(document.querySelectorAll('iframe'), function (f) {
      if (f._cantvSpot || !/spotlight/i.test(f.getAttribute('src') || '')) return;
      f._cantvSpot = { frame: f, tries: 0 };
      spots.push(f._cantvSpot);
      f.addEventListener('load', function () {
        var st = f._cantvSpot;
        // 'load' also fires after we already hooked the same document: only a NEW document needs a new hookup.
        // Compare DOCUMENTS: contentWindow is the same WindowProxy across a reload, so a reloaded iframe (Jellyfin moving
        // it, or Abyss reloading it) used to keep the old hookup: unwrapped timers and an orphaned clip playing behind.
        if (st.d && st.d === f.contentDocument && st.mo) return;
        spotTeardown(st); st.w = null; st.tries = 0; spotSetup(st);
      });
      spotSetup(f._cantvSpot);
    });
    spots = spots.filter(function (st) {
      if (returned && st.d && !st.video && st.frame.offsetParent && returned._cantvReturn && returned._cantvReturn.titleId === st.cur) { st.cur = null; spotChanged(st); }
      if (st.frame.isConnected) { if (st.video && !st.frame.offsetParent) spotStop(st); return true; }
      spotTeardown(st);
      return false;
    });
  }
  function spotSetup(st) {
    var w, d;
    try { w = st.frame.contentWindow; d = st.frame.contentDocument; } catch (e) { return; }
    if (!d || !d.getElementById('buttons') || !d.getElementById('backdrop')) {
      if (++st.tries < 40) setTimeout(function () { spotSetup(st); }, 500);
      return;
    }
    if (w.__cantvSpot === st && st.mo) return;
    w.__cantvSpot = st;
    st.w = w; st.d = d; st.hold = false; st.cur = null;
    if (!w.__cantvWrapped) {
      // Once per document (a re-hookup must not wrap the timers twice); everything reads the CURRENT hookup, w.__cantvSpot.
      w.__cantvWrapped = true;
      var cur = function () { return w.__cantvSpot || {}; };
      var timers = {}, seq = 0;
      var style = d.createElement('style');
      style.textContent = SPOT_CSS;
      d.head.appendChild(style);
      // Hold Abyss's auto-advance (its only 5000 ms timer) while a clip plays; everything else passes straight through.
      var rST = w.setTimeout, rCT = w.clearTimeout;
      w.setTimeout = function (fn, ms) {
        if (ms !== 5000 || typeof fn !== 'function') return rST.apply(w, arguments);
        var args = [].slice.call(arguments, 2), fid = -(++seq);
        (function arm(delay) {
          timers[fid] = rST.call(w, function () {
            if (cur().hold) { arm(500); return; }
            delete timers[fid];
            fn.apply(w, args);
          }, delay);
        })(ms);
        return fid;
      };
      w.clearTimeout = function (id) {
        if (typeof id === 'number' && id < 0) { if (timers[id] != null) { rCT.call(w, timers[id]); delete timers[id]; } return; }
        return rCT.apply(w, arguments);
      };
      // Opening the title (background click zone, info button, logo) carries the playing clip to the details page.
      d.addEventListener('click', function (e) {
        var s = cur();
        if (s.video && s.cur && e.target.closest && e.target.closest('#clickzone, #buttons a.btn-info, #logo')) makeHandoff(s.cur, s.video);
      }, true);
    }
    st.mo = new w.MutationObserver(function () { spotChanged(st); });
    st.mo.observe(d.getElementById('buttons'), { childList: true });
    spotChanged(st);
  }
  function spotTitleId(st) {
    var a = st.d && st.d.querySelector('#buttons a.btn-info');
    var m = a && /[?&]id=([0-9a-f-]{32,36})/i.exec(a.getAttribute('href') || '');
    return m ? m[1].replace(/-/g, '') : null;
  }
  function spotChanged(st) {
    var id = spotTitleId(st);
    var back = id && !st.video && st.frame.offsetParent ? takeReturned(id) : null;
    if (id === st.cur && !back) return;
    spotStop(st);
    st.cur = id;
    if (!id || !previewsOn() || !ready()) { if (back) { stopClip(back); back.remove(); } return; }
    if (back) { st.hold = true; spotPlay(st, back._cantvPick, (st.token = {}), back); return; }
    // Still image first, like Netflix's billboard; hold the carousel while we look for a clip.
    st.hold = true;
    var my = st.token = {};
    window.cantvClips.pick([id], { slot: 'hero' }).then(function (picks) {
      var pick = picks && picks[id];
      if (st.token !== my) return;
      if (!pick || !(pick.hls || pick.mp4) || !st.frame.offsetParent || (hc.pop && hc.video)) { st.hold = false; return; }
      setTimeout(function () { if (st.token === my) spotPlay(st, pick, my); }, 900);
    }).catch(function () { if (st.token === my) st.hold = false; });
  }
  // The clip's <video> lives in the PAGE (not the iframe), right behind the Spotlight iframe, and the iframe turns see-through
  // over its backdrop while it plays. So a click can hand the very same element to the details hero: no pause, no re-buffer.
  function spotPlay(st, pick, my, existing) {
    var d = st.d, f = st.frame;
    var wrap = el('div', { class: 'cantv-spot-pwrap' });
    var v = existing || document.createElement('video');
    v.className = 'cantv-spot-pvideo';
    if (!existing) v.muted = true;
    f.parentNode.insertBefore(wrap, f);
    // A returned clip moves in while playing (same document, same task: no pause).
    if (existing && wrap.moveBefore) { try { wrap.moveBefore(v, null); } catch (e) { wrap.appendChild(v); } } else wrap.appendChild(v);
    v._cantvReturn = null;
    st.wrap = wrap;
    st.video = v;
    st.fprev = { pos: f.style.position, z: f.style.zIndex, bg: f.style.background };
    if (getComputedStyle(f).position === 'static') f.style.position = 'relative';
    f.style.zIndex = '1';
    function place() { wrap.style.left = f.offsetLeft + 'px'; wrap.style.top = f.offsetTop + 'px'; wrap.style.width = f.offsetWidth + 'px'; wrap.style.height = f.offsetHeight + 'px'; }
    place();
    try { st.ro = new ResizeObserver(place); st.ro.observe(f); } catch (e) { /* old browser: placed once */ }
    // Scrolled mostly out of view: pause (carousel stays held); back in view: carry on (Netflix's billboard does this).
    try {
      st.io = new IntersectionObserver(function (es) {
        es.forEach(function (e) {
          if (st.video !== v || v._cantvHanded) return;
          if (e.intersectionRatio < 0.35) { if (!v.paused) { v.pause(); st.pausedByScroll = true; } }
          else if (st.pausedByScroll && !(hc.pop && hc.video)) { st.pausedByScroll = false; v.play().catch(function () { /* ignore */ }); }
        });
      }, { threshold: [0, 0.35, 0.6] });
      st.io.observe(f);
    } catch (e) { /* no IO: keeps playing */ }
    var snd = soundButton(d, v, 'cantv-spot-sound');
    d.body.appendChild(snd);
    st.sound = snd;
    var cap = d.createElement('div');
    cap.className = 'cantv-cap cantv-spot-cap';
    d.body.appendChild(cap);
    st.cap = cap;
    // Captions stay clear of the title, facts and synopsis on the left: centered in the space to their right.
    function placeCap() {
      var W = d.documentElement.clientWidth, right = 0;
      ['#logo', '#title', '#episode-label', '#meta', '#plot', '#buttons', '#progress-wrap'].forEach(function (sel) {
        var n = d.querySelector(sel);
        if (n && n.offsetParent !== null) right = Math.max(right, n.getBoundingClientRect().right);
      });
      var left = Math.min(Math.max(right + W * 0.03, W * 0.4), W * 0.58);
      cap.style.left = Math.round(left) + 'px';
      cap.style.right = '9vw';
      cap.style.width = 'auto';
      cap.style.transform = 'none';
    }
    placeCap();
    st.w.addEventListener('resize', placeCap);
    var quietT = null;
    v.addEventListener('timeupdate', function () {
      if (st.token !== my) return;
      if (v.currentTime > (v._cantvLead || 0) + 0.8 && !wrap.classList.contains('on')) {
        place();
        wrap.classList.add('on');
        // The iframe goes see-through over its backdrop (its gradient, logo, text and buttons stay on top).
        f.style.background = 'transparent';
        d.documentElement.style.colorScheme = getComputedStyle(document.documentElement).colorScheme || 'normal';
        d.documentElement.classList.add('cantv-spot-ext');
        d.body.classList.add('cantv-spot-has');
        // ~5 s in, the synopsis and facts step aside; the logo stays.
        quietT = setTimeout(function () { if (st.token === my) d.body.classList.add('cantv-spot-quiet'); }, 4200);
      }
    });
    function finish() {
      clearTimeout(quietT);
      if (st.token !== my) return;
      // The artwork fades back in over the clip, then the clip goes.
      d.documentElement.classList.remove('cantv-spot-ext');
      d.body.classList.remove('cantv-spot-quiet', 'cantv-spot-has');
      setTimeout(function () { if (st.token === my) spotStop(st); }, 900);
    }
    v.addEventListener('ended', finish);
    v.addEventListener('cantv-clip-failed', finish);
    if (existing) {
      if (v._cantvCapStop) v._cantvCapStop();
      ownCaptions(v, cap);
      if (v.paused) v.play().catch(function () { /* ignore */ });
      v.dispatchEvent(new Event('timeupdate'));
      return;
    }
    playClip(v, pick, { captions: cap, hq: true }).then(function (ok) { if (!ok && st.token === my) finish(); });
  }
  // Stop the Spotlight clip and let the carousel move on. A clip handed to the details page keeps playing there.
  function spotStop(st) {
    st.token = null;
    st.hold = false;
    st.pausedByCard = false;
    if (st.video) {
      if (!st.video._cantvHanded) { stopClip(st.video); st.video.remove(); }
      st.video = null;
    }
    if (st.wrap) { st.wrap.remove(); st.wrap = null; }
    if (st.ro) { st.ro.disconnect(); st.ro = null; }
    if (st.io) { st.io.disconnect(); st.io = null; }
    st.pausedByScroll = false;
    if (st.fprev && st.frame) { st.frame.style.position = st.fprev.pos; st.frame.style.zIndex = st.fprev.z; st.frame.style.background = st.fprev.bg; st.fprev = null; }
    if (st.sound) { st.sound.remove(); st.sound = null; }
    if (st.cap) { st.cap.remove(); st.cap = null; }
    if (st.d && st.d.body) { st.d.body.classList.remove('cantv-spot-quiet', 'cantv-spot-has'); st.d.documentElement.classList.remove('cantv-spot-ext'); }
  }
  function spotTeardown(st) {
    spotStop(st);
    if (st.mo) { st.mo.disconnect(); st.mo = null; }
    st.cur = null;
  }
  // Only one preview at a time: a hover-card clip pauses the Spotlight clip, which carries on afterwards.
  function spotPauseAll() { spots.forEach(function (st) { if (st.video && !st.video.paused) { st.video.pause(); st.pausedByCard = true; } }); }
  function spotResumeAll() { spots.forEach(function (st) { if (st.video && st.pausedByCard && !st.pausedByScroll) { st.pausedByCard = false; st.video.play().catch(function () { /* ignore */ }); } }); }

  // ------------------------------------------------------------------ boot
  var scheduled = false, warmedFor = null;
  function schedule() {
    if (scheduled) return;
    scheduled = true;
    setTimeout(function () {
      scheduled = false;
      if (hoverTip && !document.querySelector('.cantv-chip:hover')) hideFrameTip();
      if (!ready()) return;
      // Once per user per page load: let the server build the taste profile before the first preview needs it.
      if (warmedFor !== ApiClient.getCurrentUserId()) { warmedFor = ApiClient.getCurrentUserId(); api('POST', 'cantv/clips/warm').catch(function () { /* older server */ });
        // "New" tag colours set by the admins (0.5.12 badges route, features badgeStyle): once per page load.
        api('GET', 'cantv/clips/badges').then(function (r) {
          var st = r && r.style, root = document.documentElement.style, hex = /^#[0-9a-f]{6}$/i;
          if (st && hex.test(st.bg)) root.setProperty('--cantv-badge-bg', st.bg);
          if (st && hex.test(st.fg)) root.setProperty('--cantv-badge-fg', st.fg);
        }).catch(function () { /* older server: the defaults stay */ });
      }
      if (meUser && meUser !== ApiClient.getCurrentUserId()) { me = null; mySessionId = null; keyCache = {}; tasteP = null; }
      if (document.getElementById('cantv-discover')) { tasteAvoid(false); hideAvoided(); }
      if (/^#\/details\?/.test(location.hash)) { mountDetails(); if (me) mountAppButton(); else loadMe().then(mountAppButton).catch(function () {}); }
      if (/^#\/mypreferencesmenu/.test(location.hash)) { mountSettingsLink(); if (me) { mountAppLink(); mountSigninLink(); } else loadMe().then(function () { mountAppLink(); mountSigninLink(); }).catch(function () {}); }
      captureStart();
      maybeConfirmStart();
      if (/^#\/userprofile/.test(location.hash)) mountUserProfilePage();
      scanSpotlights();
    }, 150);
  }
  window.addEventListener('hashchange', function () { if (location.hash.indexOf('#/video') === 0) forgetPreviews(); closeHoverCard(true); hideFrameTip(); hideSbBubble(); closeProfile(); schedule(); });
  new MutationObserver(schedule).observe(document.body, { childList: true, subtree: true });
  setInterval(function () { if (ready()) playerTick(); }, 1000);
  schedule();
})();
