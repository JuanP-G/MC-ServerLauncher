/* 404 error page (web/404.html). No dependencies, no cookies, no storage and no
   network requests: it only picks the language, writes the address that failed and handles the
   language picker. */
(function () {
  'use strict';
  var root = document.documentElement;
  var LANGS = ['es', 'en', 'de', 'fr', 'pt'];

  /* Where the site lives: the folder that holds assets/. It is "/" at the root of Vercel and
     "/MC-ServerLauncher/" on GitHub Pages; the 404 is served from any address, so it
     cannot know by looking at its own. */
  var base = '/';
  try { base = new URL('../', document.currentScript.src).pathname; } catch (e) { /* stays "/" */ }

  /* The language comes from the address, as on the rest of the site: /en/, /de/, /fr/ or /pt/ at
     the start; everything else (the root, /guias/...) is Spanish. */
  var path = location.pathname;
  var rel = path.indexOf(base) === 0 ? path.slice(base.length) : path.replace(/^\//, '');
  var first = rel.split('/')[0].toLowerCase();
  var lang = LANGS.indexOf(first) > 0 ? first : 'es';

  function apply(l) {
    root.setAttribute('data-l', l);
    root.lang = l === 'pt' ? 'pt-BR' : l;
  }
  apply(lang);          // before the first paint: no flash of Spanish

  document.addEventListener('DOMContentLoaded', function () {
    var brand = document.getElementById('brand');
    var langs = document.getElementById('langs');
    var btn = document.getElementById('langBtn');
    var list = document.getElementById('langList');
    var cur = document.getElementById('langCur');

    /* The address that was asked for, as whoever arrived typed it, without the query. textContent: it is
       never read as HTML even if the address brings tags. Cut short if it is very long.
       The line is hidden in the HTML and is only shown once it has something to say. */
    var shown = path;
    try { shown = decodeURIComponent(path); } catch (e) { /* badly formed % sequence: shown raw */ }
    if (shown.length > 90) { shown = shown.slice(0, 89) + '…'; }
    Array.prototype.forEach.call(document.querySelectorAll('.path'), function (el) {
      el.textContent = shown;
      if (el.parentNode) { el.parentNode.hidden = false; }
    });

    /* The page's language: the text, the title, the button's label and where the logo leads. */
    function show(l) {
      apply(l);
      var block = document.querySelector('.msg [data-l="' + l + '"]');
      if (block) {
        document.title = block.getAttribute('data-title');
        btn.setAttribute('aria-label', block.getAttribute('data-lang-label'));
        var home = block.querySelector('.cta');
        if (home) { brand.setAttribute('href', home.getAttribute('href')); }
      }
      cur.textContent = l.toUpperCase();
      Array.prototype.forEach.call(list.querySelectorAll('button'), function (b) {
        if (b.getAttribute('data-set') === l) {
          b.setAttribute('aria-current', 'true');
          var flag = b.querySelector('svg');           // the language's flag, on the button too
          if (flag) { document.getElementById('langFlag').innerHTML = flag.innerHTML; }
        }
        else { b.removeAttribute('aria-current'); }
      });
    }
    show(lang);

    /* Picker: changes the language of THIS page (it does not lead to another address). */
    langs.hidden = false;
    function open(o) { list.hidden = !o; btn.setAttribute('aria-expanded', o ? 'true' : 'false'); }
    btn.addEventListener('click', function (e) { e.stopPropagation(); open(list.hidden); });
    list.addEventListener('click', function (e) {
      var b = e.target.closest ? e.target.closest('button[data-set]') : null;
      if (!b) { return; }
      show(b.getAttribute('data-set'));
      open(false);
      btn.focus();
    });
    document.addEventListener('click', function (e) { if (!list.hidden && !list.contains(e.target)) { open(false); } });
    document.addEventListener('keydown', function (e) { if (e.key === 'Escape' && !list.hidden) { open(false); btn.focus(); } });
  });
})();
