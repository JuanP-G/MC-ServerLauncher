// Behaviour of the landing page and the guides. This is the source: web/index.html links it and
// web/_i18n/build.py adds the version to its URL.
// One function per job; the calls at the end run them in order.
(function(){
  // What changes with the page's language is put by build.py in attributes of this <script>:
  // the file is the same for every version and cannot carry translated text.
  var script = document.currentScript, cfg = script.dataset;
  var root = document.documentElement;
  var reduced = matchMedia('(prefers-reduced-motion: reduce)').matches;
  // What is decorative (stars, landscape) is drawn when the browser is idle, not before the
  // first paint: that way the headline and the buttons do not wait for the backgrounds' work.
  var idle = window.requestIdleCallback
    ? function(fn){ requestIdleCallback(fn, { timeout: 1200 }); }
    : function(fn){ setTimeout(fn, 300); };
  // Next to the script itself, whichever page loads it.
  var MC = new URL('mc/', script.src).href;

  // --- stars of the night sky ---
  function stars(){
    var sky = document.getElementById('stars');
    idle(function(){
      var frag = document.createDocumentFragment();
      // Fewer stars on small screens: they are 90 animated elements and on a slow phone
      // they only add style work.
      for (var i = 0, n = innerWidth < 700 ? 40 : 90; i < n; i++) {
        var s = document.createElement('i');
        s.className = 'star';
        s.style.left = (Math.random() * 100) + '%';
        s.style.top = (Math.random() * 70) + '%';
        s.style.animationDelay = (Math.random() * 4) + 's';
        frag.appendChild(s);
      }
      sky.appendChild(frag);
    });
  }

  // --- headlines that are put together word by word ---
  // It walks the child nodes instead of splitting the raw HTML: that way the inner
  // tags (the highlighted word, say) survive untouched.
  function splitHeadlines(){
    document.querySelectorAll('.build').forEach(function(el){
      var out = document.createDocumentFragment(), i = 0;
      [].slice.call(el.childNodes).forEach(function(node){
        if (node.nodeType === 3) {
          node.textContent.split(/(\s+)/).forEach(function(tok){
            if (!tok) return;
            if (!tok.trim()) { out.appendChild(document.createTextNode(tok)); return; }
            var s = document.createElement('span');
            s.style.setProperty('--i', i++);
            s.textContent = tok;
            out.appendChild(s);
          });
        } else {
          var w = document.createElement('span');
          w.style.setProperty('--i', i++);
          w.appendChild(node.cloneNode(true));
          out.appendChild(w);
        }
      });
      el.textContent = '';
      el.appendChild(out);
      // Until this mark the CSS hides the headline (with JavaScript on): see ".build:not(.split)".
      el.classList.add('split');
    });
  }

  // --- appearing on entering the screen (block placed / chunk loaded) ---
  function revealOnScroll(){
    var io = new IntersectionObserver(function(entries){
      entries.forEach(function(e){
        if (!e.isIntersecting) return;
        var el = e.target;
        if (el.classList.contains('grid') || el.parentElement.classList.contains('grid') || el.parentElement.classList.contains('os')) {
          var sibs = [].slice.call(el.parentElement.children);
          el.style.animationDelay = (sibs.indexOf(el) * 0.09) + 's';
        }
        el.classList.add('in');
        io.unobserve(el);
      });
    }, { threshold: 0.18, rootMargin: '0px 0px -60px 0px' });

    document.querySelectorAll('.reveal, .build, .chunk').forEach(function(el){
      if (reduced) { el.classList.add('in'); return; }
      io.observe(el);
    });
    // The script got this far: the CSS no longer needs its 3 s safety net to show
    // what the observers are going to uncover.
    document.documentElement.classList.add('reveal-ready');
  }

  // --- 3D clouds ---
  // Camera on the ground looking at the horizon; the cloud map is a ceiling 128 blocks
  // above (the game puts them at height 192 and the player walks around 64). It is
  // painted from far to near: underside at 70 % light, sides at 80 % and the face that
  // looks at the player at 90 %, the shades the game uses. Consecutive cells of a row
  // go in a single piece and each row overlaps the next a little, so that the canvas
  // smoothing leaves no seams.
  // Returns what redraws them; until the cloud map arrives it does nothing.
  function clouds(){
    var canvas = document.getElementById('clouds'), g = canvas.getContext('2d'), map = null;
    var land = document.getElementById('land');
    var CELL = 12, CH = 128, CT = 4, ZFAR = 1400;
    function cloudAt(i, j){ return map[((j & 255) * 256 + (i & 255)) * 4 + 3] > 128; }
    function lerp(a, b, k){ return [a[0] + (b[0] - a[0]) * k, a[1] + (b[1] - a[1]) * k, a[2] + (b[2] - a[2]) * k]; }
    function css(c, k, fog){ var m = lerp(c, fog, k); return 'rgb(' + (m[0] | 0) + ',' + (m[1] | 0) + ',' + (m[2] | 0) + ')'; }
    function quad(a, b, c, d, col){ g.fillStyle = col; g.beginPath(); g.moveTo(a[0], a[1]); g.lineTo(b[0], b[1]); g.lineTo(c[0], c[1]); g.lineTo(d[0], d[1]); g.closePath(); g.fill(); }
    function draw(t){
      var w = innerWidth, h = innerHeight, dpr = Math.min(devicePixelRatio || 1, 1.5);
      if (!w || !h || !map) return;
      if (canvas.width !== Math.round(w * dpr) || canvas.height !== Math.round(h * dpr)) {
        canvas.width = Math.round(w * dpr); canvas.height = Math.round(h * dpr);
      }
      g.setTransform(dpr, 0, 0, dpr, 0, 0); g.clearRect(0, 0, w, h);
      var day = parseFloat(root.style.getPropertyValue('--day')) || 0;
      // Fog of the colour of the sky's horizon at each moment; at night, grey clouds.
      var fog = lerp([16, 30, 56], [36, 90, 138], day);
      var white = lerp([62, 70, 94], [255, 255, 255], day);
      var under = white.map(function(v){ return v * .7; }), side = white.map(function(v){ return v * .8; }), front = white.map(function(v){ return v * .9; });
      // The horizon hides behind the far hills.
      var horizon = h - land.offsetHeight * .45, f = Math.max(h, w * .55) * .75, cx = w / 2;
      var off = (reduced ? 0 : t / 1000 * .8) / CELL, oi = Math.floor(off), of = off - oi;
      function P(x, y, z){ return [cx + f * x / z, horizon - f * y / z]; }
      var yb = CH, yt = CH + CT;
      for (var j = Math.ceil(ZFAR / CELL); j >= 1; j--) {
        var z0 = j * CELL, z1 = z0 + CELL, zz = z1 + CELL * .08;
        var k = Math.min(1, Math.pow(z0 / ZFAR, .55));
        if (k > .97) continue;
        var cu = css(under, k, fog), cs = css(side, k, fog), cf = css(front, k, fog);
        var maxI = Math.ceil((w / 2) / f * z1 / CELL) + 2;
        for (var i = -maxI; i <= maxI; i++) {
          if (!cloudAt(i + oi, j + 37)) continue;
          var a = i; while (i + 1 <= maxI && cloudAt(i + 1 + oi, j + 37)) i++;
          var x0 = (a - of) * CELL, x1 = (i + 1 - of) * CELL;
          if (x0 > 0) quad(P(x0, yb, z0), P(x0, yt, z0), P(x0, yt, z1), P(x0, yb, z1), cs);
          if (x1 < 0) quad(P(x1, yb, z0), P(x1, yt, z0), P(x1, yt, z1), P(x1, yb, z1), cs);
          for (var q = a; q <= i; q++) {
            if (cloudAt(q + oi, j - 1 + 37)) continue;
            var r0 = q; while (q + 1 <= i && !cloudAt(q + 1 + oi, j - 1 + 37)) q++;
            var fx0 = (r0 - of) * CELL - .3, fx1 = (q + 1 - of) * CELL + .3;
            quad(P(fx0, yb, z0), P(fx1, yb, z0), P(fx1, yt, z0), P(fx0, yt, z0), cf);
          }
          quad(P(x0 - .3, yb, z0), P(x1 + .3, yb, z0), P(x1 + .3, yb, zz), P(x0 - .3, yb, zz), cu);
        }
      }
    }
    var image = new Image();
    image.onload = function(){
      var t = document.createElement('canvas'); t.width = t.height = 256;
      var tg = t.getContext('2d'); tg.drawImage(image, 0, 0);
      map = tg.getImageData(0, 0, 256, 256).data;
      draw(performance.now());
      // They move very slowly: 15 frames a second are enough. With "reduce motion"
      // they are only redrawn when the sky changes (see scrollEffects) or the size does.
      var last = 0;
      if (!reduced) requestAnimationFrame(function tick(t){
        requestAnimationFrame(tick);
        if (document.hidden || t - last < 66) return;
        last = t; draw(t);
      });
    };
    image.src = MC + 'clouds.webp';
    addEventListener('resize', function(){ draw(performance.now()); });
    return draw;
  }

  // --- scroll: XP bar, day/night cycle, parallax of the terrain ---
  // dawn in the first third and dusk in the last: day lives in the middle
  function dayAt(p){
    var d = p < 0.35 ? p / 0.35 : (p > 0.78 ? 1 - (p - 0.78) / 0.22 : 1);
    return Math.max(0, Math.min(1, d));
  }

  function scrollEffects(drawClouds){
    var xp = document.getElementById('xp'), orbit = document.getElementById('orbit'), ticking = false;
    // Reading scrollHeight right after writing styles forces the browser to recalculate the whole
    // layout at once (122 ms on a slow phone). It is measured here, outside the scroll, with a
    // ResizeObserver that reports when the layout is done and when the page's height changes.
    var docMax = 0, cloudDay = -1;
    new ResizeObserver(function(){ docMax = document.body.scrollHeight - innerHeight; onScroll(); })
      .observe(document.body);
    function onScroll(){
      var max = docMax;
      var p = max > 0 ? Math.min(scrollY / max, 1) : 0;
      // The XP bar is a progress indicator, not an ornament: it is always updated,
      // also with "reduced motion" on.
      xp.style.setProperty('--p', (p * 100) + '%');
      // The day/night cycle is a change of colour tied to the position, not a movement:
      // it applies with "reduced motion" too, so that nobody misses the effect.
      var d = dayAt(p);
      root.style.setProperty('--day', d.toFixed(3));
      // The orange of dawn and dusk lights up half way between night and day.
      root.style.setProperty('--dusk', (1 - Math.abs(2 * d - 1)).toFixed(3));
      // Sun and moon: one full turn along the page, in step with the cycle.
      // At 180° the moon is at the top (night, the very top); at 0° the sun is
      // (noon, the middle of the page); at the end it is back at 180° and night falls again.
      // It is tied to the scroll position, like the colour of the sky, so it applies
      // with "reduced motion" too: otherwise the sky changed without the sun moving.
      orbit.style.setProperty('--orbit', (180 + p * 360).toFixed(1) + 'deg');
      // With "reduced motion" the clouds are not animated, they only change colour with the sky: they
      // are redrawn when the sky has really changed, not on every frame of the scroll.
      if (reduced && Math.abs(d - cloudDay) > .02) { cloudDay = d; drawClouds(0); }
      ticking = false;
    }
    addEventListener('scroll', function(){
      if (!ticking) { ticking = true; requestAnimationFrame(onScroll); }
    }, { passive: true });
    onScroll();
  }

  // --- background landscape with the game's textures ---
  var TEX = ['grass_side','dirt','stone','sand','gravel','oak_log','oak_leaves','short_grass','fern',
    'tall_grass_bottom','tall_grass_top','poppy','dandelion','cornflower','oxeye_daisy','azure_bluet','sugar_cane'];
  var FLOWERS = ['poppy','dandelion','cornflower','oxeye_daisy','azure_bluet'];
  var img = {};
  function loadTexture(name){
    return new Promise(function(ok){
      var i = new Image(); i.onload = function(){ img[name] = i; ok(); }; i.onerror = ok; i.src = MC + name + '.webp';
    });
  }

  // Seeded generator: the landscape comes out the same on every visit and in every language.
  // Every layer is planned first and painted afterwards, and both draw from it: changing the order
  // of the calls changes the landscape.
  function rng(seed){ return function(){ seed = (seed * 16807) % 2147483647; return (seed - 1) / 2147483646; }; }

  // What one layer holds: its columns, the pond, the trees, the plants and how high it reaches.
  function planLayer(L, W, r){
    var cols = Math.ceil(W / L.b) + 1, h = L.base, cells = [];
    for (var x = 0; x < cols; x++) {
      var q = r();
      if (q < .2) h--; else if (q > .8) h++;
      h = Math.max(L.base - L.spread + (L.front ? 1 : 0), Math.min(L.base + L.spread, h));
      cells.push({ h: h });
    }
    // Pond with sand on its banks and sugar cane, only in the front layer.
    var pond = null;
    if (L.front && cols >= 16) {
      var len = cols >= 30 ? 6 : 4, s = Math.floor(cols * .58);
      pond = { s: s, len: len };
      for (var p = s - 1; p <= s + len; p++) {
        cells[p].h = L.base;
        cells[p].sand = true;
      }
      for (p = s; p < s + len; p++) { cells[p].h = L.base - 1; cells[p].water = true; }
      cells[s + len].cane = 2 + Math.floor(r() * 2);
    }
    // Trees: only one in the front layer, on the right, so it does not end up behind the text.
    var trees = [];
    cells.forEach(function(c, x){
      if (c.water || c.sand || x < 2 || x > cols - 3) return;
      var want = L.front ? x === cols - 4 : r() < L.trees;
      if (want && !trees.some(function(t){ return Math.abs(t.x - x) < 5; })) trees.push({ x: x, h: c.h, t: 4 + Math.floor(r() * 2) });
    });
    cells.forEach(function(c, x){
      if (c.water || c.cane || trees.some(function(t){ return t.x === x; })) return;
      var q = r();
      if (q < .28) c.plant = 'short_grass';
      else if (q < .34) c.plant = 'fern';
      else if (q < .38) c.plant = 'tall';
      else if (q < .46) c.plant = FLOWERS[Math.floor(r() * FLOWERS.length)];
    });
    var top = 0;
    cells.forEach(function(c){ top = Math.max(top, (c.h + 2) * L.b); });
    trees.forEach(function(t){ top = Math.max(top, (t.h + t.t + 2) * L.b); });
    return { L: L, cells: cells, trees: trees, pond: pond, top: top };
  }

  // Ground, plants and sugar cane of a layer. block(name, x, y) puts one texture in the grid.
  function paintGround(cells, block){
    cells.forEach(function(cell, x){
      for (var y = 0; y < cell.h; y++) {
        var name = y === cell.h - 1 ? (cell.sand ? 'sand' : (cell.water ? 'gravel' : 'grass_side'))
                 : (y >= cell.h - 3 ? (cell.sand || cell.water ? 'sand' : 'dirt') : 'stone');
        block(name, x, y);
      }
      if (cell.plant === 'tall') { block('tall_grass_bottom', x, cell.h); block('tall_grass_top', x, cell.h + 1); }
      else if (cell.plant) block(cell.plant, x, cell.h);
      if (cell.cane) for (var k = 0; k < cell.cane; k++) block('sugar_cane', x, cell.h + k);
    });
  }

  // An oak like the game's: a trunk of 4 or 5 blocks and a crown of two wide layers and two
  // narrow ones. The leaves have holes, so the trunk shows from behind.
  function paintTree(t, block, r){
    for (var y = 0; y < t.t; y++) block('oak_log', t.x, t.h + y);
    var tt = t.h + t.t;
    [[-2, 2, tt - 2], [-2, 2, tt - 1], [-1, 1, tt], [-1, 1, tt + 1]].forEach(function(row){
      for (var dx = row[0]; dx <= row[1]; dx++) {
        if (row[2] === tt + 1 && dx !== 0 && r() < .5) continue;
        block('oak_leaves', t.x + dx, row[2]);
      }
    });
  }

  // The leaves that fall from a tree: elements animated by CSS, on top of the canvas.
  function fallingLeaves(t, L, r){
    var b = L.b, tt = t.h + t.t, leaves = [];
    for (var n = 0; n < (L.front ? 3 : 1); n++) {
      var lp = Math.max(3, Math.round(b * 5 / 16));
      var leaf = document.createElement('i');
      leaf.className = 'leaf';
      leaf.style.left = ((t.x - 2 + r() * 5) * b) + 'px';
      leaf.style.bottom = ((tt - 2 + r()) * b) + 'px';
      leaf.style.setProperty('--lp', lp + 'px');
      leaf.style.setProperty('--fall', ((tt - 2 - t.h + 1) * b) + 'px');
      leaf.style.backgroundImage = 'url(' + MC + 'leaf_particles.webp)';
      leaf.style.backgroundSize = (lp * 12) + 'px ' + lp + 'px';
      leaf.style.backgroundPosition = (-lp * Math.floor(r() * 12)) + 'px 0';
      leaf.style.animationDuration = (6 + r() * 5).toFixed(1) + 's';
      leaf.style.animationDelay = (-r() * 10).toFixed(1) + 's';
      if (L.fog) leaf.style.opacity = '.7';
      leaves.push(leaf);
    }
    return leaves;
  }

  // The water goes apart, on top of the pond's bed, to animate it with CSS.
  function pondWater(pond, L){
    var b = L.b, w = document.createElement('div');
    w.className = 'water';
    w.style.left = (pond.s * b) + 'px';
    w.style.width = (pond.len * b) + 'px';
    w.style.bottom = ((L.base - 1) * b) + 'px';
    w.style.height = Math.round(b * 14 / 16) + 'px';      // the game's water does not fill the block
    w.style.setProperty('--b', b + 'px');
    w.style.backgroundImage = 'url(' + MC + 'water.webp)';
    w.style.backgroundSize = b + 'px ' + (b * 32) + 'px';
    w.style.opacity = '.85';
    return w;
  }

  // Paints one layer on its own canvas, so that its haze does not tint the layers behind, and lays it
  // over the landscape. Leaves and water are left in "overlays".
  function paintLayer(part, canvas, H, dpr, r, overlays){
    var L = part.L, b = L.b;
    var lc = document.createElement('canvas');
    lc.width = canvas.width; lc.height = canvas.height;
    var c = lc.getContext('2d');
    c.setTransform(dpr, 0, 0, dpr, 0, 0);
    c.imageSmoothingEnabled = false;
    function block(name, x, y){ if (img[name]) c.drawImage(img[name], x * b, H - (y + 1) * b, b, b); }
    paintGround(part.cells, block);
    part.trees.forEach(function(t){
      paintTree(t, block, r);
      if (!reduced) overlays.push.apply(overlays, fallingLeaves(t, L, r));
    });
    if (L.fog) {
      c.setTransform(1, 0, 0, 1, 0, 0);
      c.globalCompositeOperation = 'source-atop';
      c.fillStyle = 'rgba(42,92,140,' + L.fog + ')';      // the blue of the horizon by day
      c.fillRect(0, 0, lc.width, lc.height);
    }
    canvas.getContext('2d').drawImage(lc, 0, 0);
    if (part.pond) overlays.push(pondWater(part.pond, L));
  }

  // Draws the landscape for the window's size into "land".
  function drawLand(land, W){
    var small = W < 700 || innerHeight < 700;
    var B = small ? 32 : 48;                 // a block: 2 or 3 px per pixel of the texture
    // On small screens the landscape is drawn at 1x: the canvas is already enlarged with
    // image-rendering:pixelated, so the blocks come out just as sharp, but there are up to 4 times
    // fewer pixels to fill on a phone, which was most of the start-up work.
    var dpr = small ? 1 : Math.min(devicePixelRatio || 1, 2), r = rng(20261014);

    // Three layers: the ones behind with smaller blocks and a haze of the sky's colour.
    var layers = [
      { b: Math.round(B * .5),  base: 6, spread: 3, fog: .55, trees: .05, front: false },
      { b: Math.round(B * .72), base: 3, spread: 2, fog: .3,  trees: .07, front: false },
      { b: B,                   base: 2, spread: 1, fog: 0,   trees: 0,   front: true }
    ];
    var parts = layers.map(function(L){ return planLayer(L, W, r); });
    var H = Math.max.apply(null, parts.map(function(part){ return part.top; }));
    var canvas = document.createElement('canvas');
    canvas.width = Math.round(W * dpr); canvas.height = Math.round(H * dpr);
    canvas.style.width = W + 'px'; canvas.style.height = H + 'px';
    var overlays = [];
    parts.forEach(function(part){ paintLayer(part, canvas, H, dpr, r, overlays); });

    land.textContent = '';
    land.style.height = H + 'px';
    land.appendChild(canvas);
    overlays.forEach(function(o){ land.appendChild(o); });
    // Height of the front ground: the footer leaves this gap so its text sits on the grass.
    root.style.setProperty('--ground', (layers[2].base * B) + 'px');
  }

  function landscape(){
    var land = document.getElementById('land'), lastW = 0, timer;
    function draw(){
      var W = innerWidth;
      // With the tab hidden or in a preview the width can be 0: wait for the
      // next resize instead of failing when drawing an empty canvas.
      if (!W) return;
      lastW = W;
      drawLand(land, W);
    }
    Promise.all(TEX.map(loadTexture)).then(function(){ idle(draw); });
    // On a phone the address bar changes the height while scrolling: redraw only if the
    // width changes, which is what alters the landscape.
    addEventListener('resize', function(){
      if (innerWidth === lastW) return;
      clearTimeout(timer); timer = setTimeout(draw, 200);
    });
  }

  // --- menu for narrow screens: the same links as the bar ---
  function narrowMenu(){
    var menu = document.getElementById('menu'), menuBtn = document.getElementById('menuBtn');
    [].forEach.call(document.querySelectorAll('#sections a'), function(a){ menu.appendChild(a.cloneNode(true)); });
    function setMenu(open){ menu.hidden = !open; menuBtn.setAttribute('aria-expanded', open); }
    menuBtn.addEventListener('click', function(e){ e.stopPropagation(); setMenu(menu.hidden); });
    menu.addEventListener('click', function(e){ if (e.target.closest('a')) setMenu(false); });
    document.addEventListener('click', function(e){ if (!menu.hidden && !menu.contains(e.target)) setMenu(false); });
    document.addEventListener('keydown', function(e){ if (e.key === 'Escape') setMenu(false); });
  }

  // --- language picker: the button shows the chosen language and opens the list ---
  function languagePicker(){
    var langBtn = document.getElementById('langBtn'), langList = document.getElementById('langList');
    var cur = langList.querySelector('a.on');
    if (cur) {
      var flag = cur.querySelector('svg').cloneNode(true); flag.setAttribute('class', 'flag');
      var cs = document.getElementById('langCur');
      cs.parentNode.insertBefore(flag, cs);
      cs.textContent = cur.getAttribute('hreflang').split('-')[0].toUpperCase();
      // The accessible name has to begin with the visible text (WCAG 2.5.3).
      langBtn.setAttribute('aria-label', cs.textContent + ' · ' + langBtn.getAttribute('aria-label'));
    }
    function setLangs(open){ langList.hidden = !open; langBtn.setAttribute('aria-expanded', open); }
    langBtn.addEventListener('click', function(e){ e.stopPropagation(); setLangs(langList.hidden); });
    document.addEventListener('click', function(e){ if (!langList.hidden && !langList.contains(e.target)) setLangs(false); });
    document.addEventListener('keydown', function(e){ if (e.key === 'Escape') setLangs(false); });
  }

  // --- the bar tightens only if it does not fit (see .tight and .compact in the CSS) ---
  function fittingBar(){
    var navEl = document.querySelector('.nav'), navWrap = navEl.querySelector('.wrap');
    function fitNav(){
      navEl.classList.remove('tight', 'compact');
      if (navWrap.scrollWidth > navWrap.clientWidth) navEl.classList.add('tight');
      if (navWrap.scrollWidth > navWrap.clientWidth) navEl.classList.add('compact');
    }
    fitNav();
    addEventListener('resize', fitNav);
    if (document.fonts) document.fonts.ready.then(fitNav);
  }

  // --- the fixed download button of the phone steps aside on reaching the downloads ---
  function phoneDock(){
    var dock = document.getElementById('dock');
    new IntersectionObserver(function(entries){
      dock.classList.toggle('away', entries[0].isIntersecting);
    }, { rootMargin: '0px 0px -30% 0px' }).observe(document.getElementById('descargas'));
  }

  // --- real versions and downloads, from the GitHub API ---
  // Unauthenticated it is 60 requests an hour per IP; if it fails (limit, no network, private repo)
  // the links stay as they are, pointing at the releases page. It never breaks the page.
  var REPO = 'JuanP-G/MC-ServerLauncher';
  // One .dmg per architecture: the Apple Silicon one does not start on an Intel Mac. "mac" is any
  // .dmg that is not the Intel one (so an old version with a single .dmg still works).
  var INTEL = /Intel|x64|x86_64/i;
  var MATCH = {
    win:         function(n){ return /\.exe$/i.test(n); },
    linux:       function(n){ return /\.AppImage$/i.test(n); },
    mac:         function(n){ return /\.dmg$/i.test(n) && !INTEL.test(n); },
    'mac-intel': function(n){ return /\.dmg$/i.test(n) && INTEL.test(n); }
  };
  // The addresses come from the API's answer: the button only downloads if the file is one of this
  // repository's releases, on GitHub and over https. If not, it stays on the releases page.
  var DOWNLOAD_PREFIX = 'https://github.com/' + REPO + '/releases/download/';

  // The title of each version in the page's language. On GitHub they are "Spanish / English";
  // for German, French and Portuguese build.py puts them in data-titles (web/_i18n/releases.json)
  // and, if a version is not there yet, the English one is shown.
  var lang = document.documentElement.lang.split('-')[0], titles = {};
  try { titles = JSON.parse(cfg.titles || '{}'); } catch (e) { /* no translations */ }
  function releaseTitle(rel){
    if (Object.prototype.hasOwnProperty.call(titles, rel.tag_name)) return titles[rel.tag_name];
    // Many titles repeat the version number at the start; we keep the useful part.
    var full = (rel.name || rel.tag_name).replace(/^MC Server Launcher\s*[\d.]*\s*[—-]\s*/, '');
    var cut = full.indexOf(' / ');
    if (cut < 0) return full;
    return lang === 'es' ? full.slice(0, cut) : full.slice(cut + 3);
  }

  // The list is kept ten minutes in the tab: changing language or going back to the front page does
  // not download it again (about 35 KB, and the API gives 60 unauthenticated requests an hour per
  // IP). Only the fields in use are kept. If storage is not available, it is always requested.
  var CACHE_KEY = 'mcsl-releases', CACHE_MS = 10 * 60 * 1000;
  function slim(r){
    return {
      tag_name: r.tag_name, name: r.name, draft: r.draft, prerelease: r.prerelease,
      html_url: r.html_url, published_at: r.published_at,
      assets: (r.assets || []).map(function(a){
        return { name: a.name, size: a.size, browser_download_url: a.browser_download_url };
      })
    };
  }
  function getReleases(){
    try {
      var hit = JSON.parse(sessionStorage.getItem(CACHE_KEY));
      if (hit && Array.isArray(hit.releases) && hit.releases.length && Date.now() - hit.at < CACHE_MS)
        return Promise.resolve(hit.releases);
    } catch (e) { /* no storage or broken data: request it again */ }
    return fetch('https://api.github.com/repos/' + REPO + '/releases?per_page=8')
      .then(function(r){ if (!r.ok) throw new Error('HTTP ' + r.status); return r.json(); })
      .then(function(releases){
        if (!Array.isArray(releases) || !releases.length) throw new Error('sin versiones');
        var small = releases.map(slim);
        try { sessionStorage.setItem(CACHE_KEY, JSON.stringify({ at: Date.now(), releases: small })); } catch (e) { }
        return small;
      });
  }

  // Only the per operating system cards download the file: the general
  // buttons (nav, hero and closing) lead to that section so that the user chooses
  // theirs, instead of being handed the Windows one without asking.
  function linkDownloads(latest){
    Object.keys(MATCH).forEach(function(os){
      var asset = latest.assets.find(function(a){ return MATCH[os](a.name); });
      var btn = document.querySelector('[data-dl="' + os + '"]');
      if (asset && btn && asset.browser_download_url.indexOf(DOWNLOAD_PREFIX) === 0) {
        btn.href = asset.browser_download_url;
        btn.setAttribute('download', '');
        btn.title = asset.name + ' · ' + (asset.size / 1048576).toFixed(0) + ' MB';
      }
    });
  }

  function releaseItem(rel, latest){
    var li = document.createElement('li');
    if (rel === latest) li.className = 'latest';
    var tag = document.createElement('span');
    tag.className = 'rel-tag'; tag.textContent = rel.tag_name;
    var name = document.createElement('a');
    name.className = 'rel-name';
    // The address comes from the API's answer: it is only followed if it is GitHub's and over https.
    name.href = /^https:\/\/github\.com\//.test(rel.html_url)
      ? rel.html_url : 'https://github.com/' + REPO + '/releases';
    name.textContent = releaseTitle(rel);
    var date = document.createElement('span');
    date.className = 'rel-date';
    date.textContent = new Date(rel.published_at).toLocaleDateString(cfg.locale,
      { day: 'numeric', month: 'short', year: 'numeric' });
    li.appendChild(tag); li.appendChild(name); li.appendChild(date);
    if (rel === latest) {
      var b = document.createElement('span');
      b.className = 'rel-badge'; b.textContent = cfg.latest;
      li.appendChild(b);
    }
    return li;
  }

  function releasesUnavailable(){
    var list = document.getElementById('releaseList');
    if (!list) return;
    var li = document.createElement('li'), more = document.createElement('a');
    li.className = 'release-empty';
    more.href = 'https://github.com/' + REPO + '/releases';
    more.textContent = cfg.loadErrorLink;
    li.append(cfg.loadError + ' ', more, '.');
    list.replaceChildren(li);
  }

  function releases(){
    getReleases()
      .then(function(releases){
        if (!Array.isArray(releases) || !releases.length) throw new Error('sin versiones');
        var published = releases.filter(function(r){ return !r.draft; });
        var latest = published.find(function(r){ return !r.prerelease; }) || published[0];
        if (latest) document.getElementById('footVer').textContent = 'MC-ServerLauncher ' + latest.tag_name.replace(/^v/, '');
        if (latest && latest.assets) linkDownloads(latest);

        // List of published versions.
        var list = document.getElementById('releaseList');
        if (!list) return;
        list.innerHTML = '';
        published.slice(0, 4).forEach(function(rel){ list.appendChild(releaseItem(rel, latest)); });
      })
      .catch(releasesUnavailable);
  }

  // --- the screenshot tilts following the mouse ---
  function tiltingScreenshot(){
    var shot = document.getElementById('shot');
    if (shot && !reduced && matchMedia('(pointer:fine)').matches) {
      addEventListener('mousemove', function(e){
        var k = (e.clientX / innerWidth - 0.5);
        var j = (e.clientY / innerHeight - 0.5);
        shot.style.setProperty('--ry', (-5 + k * 8).toFixed(2) + 'deg');
        shot.style.setProperty('--rx', (3 - j * 5).toFixed(2) + 'deg');
      }, { passive: true });
    }
  }

  stars();
  splitHeadlines();
  revealOnScroll();
  scrollEffects(clouds());
  landscape();
  narrowMenu();
  languagePicker();
  fittingBar();
  phoneDock();
  releases();
  tiltingScreenshot();
})();
