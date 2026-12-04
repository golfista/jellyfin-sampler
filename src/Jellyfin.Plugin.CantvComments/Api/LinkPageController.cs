using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.CantvComments.Api;

/// <summary>
/// The https form of a "Sign in another device" link (0.5.47): <c>/cantv/link#t=&lt;ticket&gt;</c>. The page is static: the ticket
/// sits in the #fragment, which browsers never send, so it can't reach nginx or Jellyfin logs. The page's own script reads it,
/// clears it from the address bar (history.replaceState), and opens selfish://open, or shows the link to paste into Selfish.
/// No third-party scripts (cantv.us), no-referrer, no-store, noindex. Shown whether or not links are on (it holds nothing).
/// </summary>
[ApiController]
[Route("cantv/link")]
public sealed class LinkPageController : ControllerBase
{
    [HttpGet]
    [AllowAnonymous]
    public ContentResult Get()
    {
        Response.Headers.CacheControl = "no-store";
        Response.Headers["Referrer-Policy"] = "no-referrer";
        Response.Headers["X-Robots-Tag"] = "noindex, nofollow";
        var es = (Request.Headers.AcceptLanguage.FirstOrDefault() ?? string.Empty).TrimStart().StartsWith("es", StringComparison.OrdinalIgnoreCase);
        return new ContentResult { ContentType = "text/html; charset=utf-8", Content = es ? Html.Replace("lang=en", "lang=es", StringComparison.Ordinal) : Html };
    }

    private const string Html = """
<!doctype html>
<html lang=en>
<head>
<meta charset=utf-8>
<meta name=viewport content="width=device-width,initial-scale=1">
<meta name=referrer content=no-referrer>
<meta name=robots content="noindex,nofollow">
<title>Sign in to Selfish</title>
<style>
:root{color-scheme:dark}
body{margin:0;font-family:system-ui,-apple-system,Segoe UI,Roboto,sans-serif;background:#0e0e10;color:#ececec;display:flex;min-height:100vh;align-items:center;justify-content:center}
main{box-sizing:border-box;width:100%;max-width:30rem;padding:2rem 1rem}
h1{font-size:1.4rem;margin:0 0 .75rem}
p{line-height:1.5;color:#c8c8c8;margin:.6rem 0}
a.btn,button{display:inline-block;background:#fff;color:#111;border:0;border-radius:.5rem;padding:.7rem 1.2rem;font:inherit;font-weight:600;text-decoration:none;cursor:pointer}
button.ghost{background:transparent;color:#ececec;border:1px solid #555;padding:.45rem .9rem}
input{box-sizing:border-box;width:100%;margin:.4rem 0;padding:.55rem;border-radius:.4rem;border:1px solid #444;background:#18181b;color:#ececec;font:inherit;font-size:.85rem}
.warn{font-size:.88rem;color:#e0b46a}
.hide{display:none}
</style>
</head>
<body>
<main>
<div id=ok class=hide>
<h1 data-en="Sign in to Selfish" data-es="Iniciar sesión en Selfish"></h1>
<p data-en="This one-time link signs the Selfish app on this device in to the account and profile of the person who made it." data-es="Este enlace de un solo uso inicia sesión en la app Selfish de este dispositivo con la cuenta y el perfil de quien lo creó."></p>
<p><a id=open class=btn href="#" data-en="Open in Selfish" data-es="Abrir en Selfish"></a></p>
<p data-en="No Selfish here, or it didn't open? In Selfish choose “Connect with a sign-in link” and paste:" data-es="¿No tienes Selfish aquí o no se abrió? En Selfish elige «Conectar con un enlace de inicio de sesión» y pega:"></p>
<input id=code readonly aria-label="Sign-in link">
<p><button id=copy class=ghost type=button data-en="Copy" data-es="Copiar"></button></p>
<p class=warn data-en="Use it only on your own devices. Anyone who has this link can sign in as you until it's used or expires (10 minutes); giving it to someone else is sharing your account." data-es="Úsalo solo en tus propios dispositivos. Quien tenga este enlace puede entrar como tú hasta que se use o caduque (10 minutos); dárselo a otra persona es compartir tu cuenta."></p>
</div>
<div id=bad class=hide>
<h1 data-en="This link is incomplete" data-es="Este enlace está incompleto"></h1>
<p data-en="For safety the code is removed from the address bar once the page opens. Open the link again from where you got it, or make a new one on this server's website (your profile → Sign in another device)." data-es="Por seguridad, el código se quita de la barra de direcciones al abrir la página. Abre el enlace otra vez desde donde lo recibiste, o crea uno nuevo en el sitio web de este servidor (tu perfil → Iniciar sesión en otro dispositivo)."></p>
</div>
</main>
<script>
(function () {
  var es = document.documentElement.lang === 'es';
  [].forEach.call(document.querySelectorAll('[data-en]'), function (n) { n.textContent = n.getAttribute(es ? 'data-es' : 'data-en'); });
  var m = /(?:^#|&)t=([A-Za-z0-9_-]{22})(?:&|$)/.exec(location.hash);
  var base = location.origin + location.pathname.replace(/\/cantv\/link\/?$/, '');
  try { history.replaceState(null, '', location.pathname); } catch (e) { }
  if (!m) { document.getElementById('bad').classList.remove('hide'); return; }
  var app = 'selfish://open?server=' + encodeURIComponent(base) + '&ticket=' + m[1];
  var web = base + '/cantv/link#t=' + m[1];
  document.getElementById('ok').classList.remove('hide');
  document.getElementById('open').href = app;
  var code = document.getElementById('code');
  code.value = web;
  code.addEventListener('focus', function () { code.select(); });
  document.getElementById('copy').addEventListener('click', function () {
    var b = this;
    (navigator.clipboard ? navigator.clipboard.writeText(web) : Promise.reject()).then(function () { b.textContent = es ? 'Copiado' : 'Copied'; }, function () { code.select(); });
  });
  setTimeout(function () { location.href = app; }, 300);
})();
</script>
</body>
</html>
""";
}
