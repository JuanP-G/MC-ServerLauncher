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
  root.classList.add('js');

  function all(q, from){ return [].slice.call((from || document).querySelectorAll(q)); }
  function clamp(v){ return Math.max(0, Math.min(1, v)); }
  function make(tag, cls, into){
    var e = document.createElement(tag); e.className = cls;
    if (into) into.appendChild(e);
    return e;
  }
  // A block of the landscape and of the ground: 2 or 3 px per pixel of the texture.
  function blockSize(){ return innerWidth < 700 || innerHeight < 700 ? 32 : 48; }

  // The time of day goes to the sky and the ground, not to the root: there, every change made the
  // browser go over the styles of the whole page.
  var skies = all('.scene, .land, .ground'), day = 0;
  function setSky(d, dusk){
    day = d;
    skies.forEach(function(e){ e.style.setProperty('--day', d.toFixed(3)); e.style.setProperty('--dusk', dusk.toFixed(3)); });
  }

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
            // What is stuck to the highlighted word is part of it ("Minecraft-Server" in German).
            if (out.lastChild && out.lastChild.nodeType === 1) { out.lastChild.appendChild(document.createTextNode(tok)); return; }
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
      var tg = t.getContext('2d', { willReadFrequently: true }); tg.drawImage(image, 0, 0);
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
      // The orange of dawn and dusk lights up half way between night and day.
      setSky(d, 1 - Math.abs(2 * d - 1));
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
    var B = blockSize();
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
      copyLand(land);
    }
    Promise.all(TEX.map(loadTexture)).then(function(){ idle(draw); });
    // On a phone the address bar changes the height while scrolling: redraw only if the
    // width changes, which is what alters the landscape.
    addEventListener('resize', function(){
      if (innerWidth === lastW) return;
      clearTimeout(timer); timer = setTimeout(draw, 200);
    });
  }

  // --- the ground under a landscape ---
  // It goes on with the landscape's dirt on the same grid, turns into stone and the stone goes out block
  // by block until only the dark of the section is left. The canvas has one pixel per pixel of the
  // texture and the browser enlarges it. What is far below is painted on getting close to it, so it
  // does not hold up the start of the page.
  var GROUND_ROWS = 9, ORES = 6;
  var jobs = new Map(), nearby = new IntersectionObserver(function(entries){
    entries.forEach(function(e){
      if (!e.isIntersecting) return;
      var job = jobs.get(e.target);
      jobs.delete(e.target); nearby.unobserve(e.target);
      if (job) job();
    });
  }, { rootMargin: '40% 0px' });
  function whenNear(el, job){ nearby.unobserve(el); jobs.set(el, job); idle(function(){ nearby.observe(el); }); }

  function paintIsle(canvas, B, cols){
    var g = canvas.getContext('2d'), isl = canvas.parentElement, r = rng(canvas.closest('.deep') ? 77 : 4242);
    // "cells" is what mining looks at: the block, how visible it is and the ore, if any.
    var cells = canvas.cells = [], line = 2, find = 2;
    for (var k = 0; k < GROUND_ROWS; k++) cells.push([]);
    all('.glint', isl).forEach(function(e){ e.remove(); });
    for (var x = 0; x < cols; x++) {
      line = Math.max(1, Math.min(3, line + (r() < .3 ? 1 : r() < .4 ? -1 : 0)));
      var sink = r() * 1.6;
      for (var y = 0; y < GROUND_ROWS; y++) {
        var out = clamp((y - 1.2 + sink + r() * 1.5) / 6.6);
        var cell = cells[y][x] = { a: Math.pow(1 - out, 1.35), t: y < line ? 'dirt' : r() < .04 ? 'gravel' : 'stone' };
        g.globalAlpha = cell.a; g.drawImage(img[cell.t], x * 16, y * 16);
      }
      if (x < find) continue;
      // An ore every few columns, deep enough to be in the stone, with a glint that gives it away.
      find = x + 2 + Math.floor(r() * 4);
      y = 3 + Math.floor(r() * 3); cell = cells[y][x];
      cell.ore = 1 + Math.floor(r() * ORES); cell.a = Math.max(.62, cell.a); cell.t = 'stone';
      g.globalAlpha = 1; g.clearRect(x * 16, y * 16, 16, 16);
      g.globalAlpha = cell.a; g.drawImage(img.ores, (cell.ore - 1) * 16, 0, 16, 16, x * 16, y * 16, 16, 16);
      var s = cell.glint = make('i', 'glint', isl);
      s.style.left = (x + .55) * B + 'px'; s.style.top = (y + .15) * B + 'px';
      s.style.animationDelay = (-r() * 3.4).toFixed(1) + 's';
    }
  }

  function grounds(){
    var list = all('.ground'), lastW = 0, timer;
    if (!list.length) return;
    function draw(){
      lastW = innerWidth;
      list.forEach(function(canvas){
        var isl = canvas.parentElement, W = isl.clientWidth;
        if (!W) return;
        var B = blockSize(), cols = Math.ceil(W / B);
        isl.style.setProperty('--gb', B + 'px');
        canvas.width = cols * 16; canvas.height = GROUND_ROWS * 16;
        canvas.style.width = cols * B + 'px'; canvas.style.height = GROUND_ROWS * B + 'px';
        whenNear(canvas, function(){ paintIsle(canvas, B, cols); });
      });
    }
    Promise.all(['dirt', 'stone', 'gravel', 'ores'].map(loadTexture)).then(draw);
    addEventListener('resize', function(){
      if (innerWidth === lastW) return;
      clearTimeout(timer); timer = setTimeout(draw, 120);
    });
  }

  // The other landscapes of the page are copies of the first one.
  function copyLand(land){
    all('.land2').forEach(function(to){
      to.style.height = land.style.height;
      whenNear(to, function(){
        to.textContent = '';
        [].forEach.call(land.children, function(e){
          var copy = e.cloneNode(true);
          if (e.tagName === 'CANVAS') copy.getContext('2d').drawImage(e, 0, 0);
          to.appendChild(copy);
        });
      });
    });
  }

  // --- menu for narrow screens: the same links as the bar ---
  function narrowMenu(){
    var menu = document.getElementById('menu'), menuBtn = document.getElementById('menuBtn');
    // The links are copied, not repeated in the HTML: a search engine or an assistant reads them once.
    all('[data-from]', menu).forEach(function(e){ e.innerHTML = document.getElementById(e.dataset.from).innerHTML; });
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

  // --- the simulation of the app ---
  // It weighs more than the rest of the page, so it never delays the headline. On a computer it comes once
  // the page has loaded; on a phone, where the window starts as a picture, when somebody asks for it.
  function simulation(){
    var win = document.getElementById('demo'), state = 0, waiting = null;
    if (!win) return;
    var DEMO = new URL('demo/', script.src).href;
    function load(){
      if (state) return;
      state = 1;
      var css = document.createElement('link');
      css.rel = 'stylesheet'; css.href = DEMO + cfg.demoCss;
      css.onload = css.onerror = function(){
        cfg.demoJs.split(' ').forEach(function(file, i, files){
          var s = document.createElement('script');
          s.src = DEMO + file; s.async = false;      // in this order: the texts, the icons and the program
          if (i === files.length - 1) s.onload = function(){
            state = 2;
            if (waiting) { var w = waiting; waiting = null; w.click(); }
          };
          s.onerror = function(){ state = 0; };
          document.body.appendChild(s);
        });
      };
      // Before the page's own sheet: the page decides how the window sits in it.
      document.head.insertBefore(css, document.head.querySelector('link[rel=stylesheet]'));
    }
    // Whoever presses before it is here gets what they asked for as soon as it arrives.
    document.addEventListener('click', function(e){
      var a = state < 2 && e.target.closest('[data-demo], [data-w]');
      if (!a) return;
      e.preventDefault(); waiting = a; load();
    });
    function later(){ if (win.offsetWidth >= 640) idle(load); }
    if (document.readyState === 'complete') later(); else addEventListener('load', later);
  }

  // --- crafting table and chest: what is chosen shows its name and what it is ---
  function inventories(){
    function choose(box, show){
      if (box) box.addEventListener('click', function(e){
        var b = e.target.closest('button.slot');
        if (!b) return;
        all('.sel', box).forEach(function(x){ x.classList.remove('sel'); });
        b.classList.add('sel');
        box.querySelector('.cap b').textContent = b.dataset.n;
        box.querySelector('.cap span').textContent = b.dataset.d;
        if (show) show(b);
      });
    }
    var craft = document.querySelector('.craft');
    choose(craft, function(b){ craft.querySelector('.big img').src = b.querySelector('img').src; });
    choose(document.querySelector('.chest'));
  }

  // --- downloads: the visitor's system first ---
  function systemTabs(){
    var bar = document.querySelector('.dt');
    if (!bar) return;
    var tabs = all('button', bar), ua = navigator.userAgent;
    function pick(os, focus){
      tabs.forEach(function(b){
        var on = b.dataset.os === os;
        b.setAttribute('aria-selected', on); b.tabIndex = on ? 0 : -1;
        document.getElementById('dp-' + b.dataset.os).classList.toggle('on', on);
        if (on && focus) b.focus();
      });
      mark();
    }
    // The mark is a copy of the tabs with the colours inverted, cut to the size of the chosen one.
    var thumb = make('div', 'thumb', bar);
    thumb.setAttribute('aria-hidden', 'true');
    tabs.forEach(function(b){ make('span', '', thumb).innerHTML = b.innerHTML; });
    function mark(){
      var W = bar.clientWidth;
      tabs.forEach(function(b, i){
        thumb.children[i].style.width = b.offsetWidth + 'px';
        if (b.getAttribute('aria-selected') === 'true')
          thumb.style.clipPath = 'inset(0 ' + (W - b.offsetLeft - b.offsetWidth) + 'px 0 ' + b.offsetLeft + 'px)';
      });
    }
    bar.addEventListener('click', function(e){
      var b = e.target.closest('button');
      if (!b) return;
      pick(b.dataset.os);
      all('.dp').forEach(function(p){ p.classList.toggle('sw', p.classList.contains('on')); });
    });
    bar.addEventListener('keydown', function(e){
      var step = { ArrowRight: 1, ArrowLeft: -1 }[e.key], at = tabs.indexOf(document.activeElement);
      if (!step || at < 0) return;
      e.preventDefault(); pick(tabs[(at + step + tabs.length) % tabs.length].dataset.os, true);
    });
    pick(/Mac|iPhone|iPad/.test(ua) ? 'mac' : /Linux|X11/.test(ua) && !/Android/.test(ua) ? 'linux' : 'win');
    // It also calls once at the start, when the page is already laid out.
    new ResizeObserver(mark).observe(bar);
  }

  // --- the winget command: copied with one click ---
  function copyWinget(){
    var button = document.getElementById('wgCopy'), command = document.getElementById('wgCmd');
    if (!button || !command) return;
    var label = button.textContent, timer;
    button.addEventListener('click', function(){
      // Without permission for the clipboard, the command is left selected, ready for Ctrl+C.
      function select(){ getSelection().selectAllChildren(command); }
      if (!navigator.clipboard) { select(); return; }
      navigator.clipboard.writeText(command.textContent).then(function(){
        button.textContent = button.dataset.done;
        clearTimeout(timer);
        timer = setTimeout(function(){ button.textContent = label; }, 2000);
      }, select);
    });
  }

  // --- menus of the bar ---
  // With a mouse, being over it is enough and a click pins it: it stays until you go to another, click
  // outside or press Escape. With a finger or the keyboard, it opens and closes. One at a time.
  function menus(){
    var drops = all('.nd'), closing;
    function show(d, open){
      drops.forEach(function(x){
        var on = x === d && open;
        x.lastElementChild.hidden = !on;
        if (!on) x.pinned = false;
        x.firstElementChild.setAttribute('aria-expanded', on);
      });
    }
    drops.forEach(function(d){
      var button = d.firstElementChild, panel = d.lastElementChild;
      button.addEventListener('click', function(e){
        var byMouse = d.byMouse; d.byMouse = false;
        if (byMouse && e.detail) { d.pinned = !d.pinned; show(d, true); } else show(d, panel.hidden);
      });
      panel.addEventListener('click', function(e){ if (e.target.closest('a')) show(d, false); });
      d.addEventListener('focusout', function(e){
        if (!panel.hidden && e.relatedTarget && !d.contains(e.relatedTarget)) show(d, false);
      });
      d.addEventListener('pointerenter', function(e){
        if (e.pointerType !== 'mouse') return;
        clearTimeout(closing); d.byMouse = true;
        if (panel.hidden) show(d, true);
      });
      d.addEventListener('pointermove', function(e){ if (e.pointerType === 'mouse') d.byMouse = true; });
      // Half a second to come back: the way from the button to the last option is not a straight line.
      d.addEventListener('pointerleave', function(e){
        if (e.pointerType !== 'mouse' || d.pinned) return;
        clearTimeout(closing); closing = setTimeout(function(){ show(d, false); }, 500);
      });
    });
    document.addEventListener('click', function(e){ if (!e.target.closest('.nd')) show(null, false); });
    document.addEventListener('keydown', function(e){
      var open = e.key === 'Escape' && drops.filter(function(d){ return !d.lastElementChild.hidden; })[0];
      if (open) { show(open, false); open.firstElementChild.focus(); }
    });
  }

  // Where you are: the entry of the section that crosses the middle of the screen is underlined.
  function whereYouAre(){
    var places = { caracteristicas: 'car', 'como-funciona': 'car', descargas: 'descargas', guias: 'guias', faqs: 'faqs' }, now = {};
    var names = Object.keys(places).filter(function(id){ return document.getElementById(id); });
    var seen = new IntersectionObserver(function(entries){
      entries.forEach(function(e){ now[e.target.id] = e.isIntersecting; });
      var at = names.filter(function(id){ return now[id]; }).pop();
      all('.nm .nl').forEach(function(a){ a.classList.toggle('here', !!at && a.dataset.for === places[at]); });
    }, { rootMargin: '-45% 0px -50% 0px' });
    names.forEach(function(id){ seen.observe(document.getElementById(id)); });
    // The contents of a guide: the part being read is marked, which is the last one whose title has gone by.
    var toc = all('.toc a'), titles = toc.map(function(a){ return document.getElementById(a.hash.slice(1)); });
    var parts = new IntersectionObserver(function(){
      var at = titles.filter(function(t){ return t.getBoundingClientRect().top < innerHeight * .3; }).length - 1;
      toc.forEach(function(a, i){ a.classList.toggle('here', i === at); });
    }, { rootMargin: '0px 0px -70% 0px' });
    titles.forEach(function(t){ parts.observe(t); });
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

  // --- the fixed download button of the phone: only between the first screen, which has its own, and the downloads ---
  function phoneDock(){
    var dock = document.getElementById('dock'), covered = {};
    function awayFrom(name, el, margin){
      new IntersectionObserver(function(entries){
        covered[name] = entries[entries.length - 1].isIntersecting;
        dock.classList.toggle('away', covered.first !== false || covered.downloads !== false);
      }, { rootMargin: margin }).observe(el);
    }
    awayFrom('first', document.querySelector('main section'), '-50% 0px 0px 0px');
    awayFrom('downloads', document.getElementById('descargas'), '0px 0px -30% 0px');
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

  function shortDate(iso){
    return new Date(iso).toLocaleDateString(cfg.locale, { day: 'numeric', month: 'short', year: 'numeric' });
  }

  // Only the per operating system buttons download the file: the general
  // buttons (nav, hero and closing) lead to that section so that the user chooses
  // theirs, instead of being handed the Windows one without asking.
  function linkDownloads(latest){
    Object.keys(MATCH).forEach(function(os){
      var asset = latest.assets.find(function(a){ return MATCH[os](a.name); });
      var btn = document.querySelector('[data-dl="' + os + '"]');
      if (asset && btn && asset.browser_download_url.indexOf(DOWNLOAD_PREFIX) === 0) {
        btn.href = asset.browser_download_url;
        btn.setAttribute('download', '');
        var size = (asset.size / 1048576).toFixed(0) + ' MB', facts = document.querySelector('[data-meta="' + os + '"]');
        btn.title = asset.name + ' · ' + size;
        if (facts) facts.textContent = [cfg.version + ' ' + latest.tag_name.replace(/^v/, ''), shortDate(latest.published_at), size].join(' · ');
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
    date.textContent = shortDate(rel.published_at);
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

  // ---- movement -------------------------------------------------------------------------------------
  // Everything below hangs from html.mo, which only exists with JavaScript and without "reduce motion".

  // What follows the scroll. Positions are measured when something changes size, never while scrolling:
  // reading them after changing the sky made the browser lay out the page twice per frame.
  function followScroll(){
    var levels = document.getElementById('lv'), steps = levels ? all('li', levels) : [];
    var panel = document.querySelector('.dlx'), win = document.querySelector('.h2win'), text = document.querySelector('.h2text');
    var hero = document.querySelector('.hero2'), wide = matchMedia('(min-width: 1000px) and (min-aspect-ratio: 6/5)');
    var asked = false, levelsTop = 0, panelTop = 1e9, heroH = 1, progress = -1, gone = -1;
    function top(e){ return e.getBoundingClientRect().top + scrollY; }
    function ask(){ if (!asked) { asked = true; requestAnimationFrame(update); } }
    function measure(){
      if (levels) levelsTop = top(levels);
      if (panel) panelTop = top(panel);
      if (hero) heroH = hero.offsetHeight;
      gone = -1; ask();
    }
    function update(){
      asked = false;
      var vh = innerHeight, y = scrollY;
      if (levels) {
        // From the bar appearing low on the screen to it being near the top.
        var p = clamp((vh * .82 - levelsTop + y) / (vh * .46));
        if (p !== progress) {
          progress = p; levels.style.setProperty('--p', p.toFixed(4));
          steps.forEach(function(s, i){ s.classList.toggle('on', p > (i + .4) / 3); });
        }
      }
      // Closed, the panel is cut away whole and an observer would never see it.
      if (panel && panelTop - y < vh * .8) panel.classList.add('go');
      // The front page steps back when you leave it. A transform would trap the full-screen window: none while it is open.
      if (!win) return;
      var out = wide.matches && !win.querySelector('.full') ? clamp(y / heroH) : 0;
      if (out === gone) return;
      gone = out;
      text.style.translate = out ? '0 ' + (out * 90).toFixed(1) + 'px' : '';
      text.style.opacity = out ? Math.max(0, 1 - out * 1.15).toFixed(3) : '';
      win.style.translate = out ? '0 ' + (out * 26).toFixed(1) + 'px' : '';
      win.style.scale = out ? (1 - out * .07).toFixed(4) : '';
    }
    addEventListener('scroll', ask, { passive: true });
    addEventListener('resize', measure);
    new ResizeObserver(measure).observe(document.body);
    measure();
    if (!win) return;
    // A link to the simulation measures where the window is: it has to find it in its place, not stepped back.
    document.addEventListener('click', function(e){
      if (e.target.closest('[data-demo], a[href="#demo"]')) { win.style.translate = win.style.scale = ''; gone = -1; }
    }, true);
    new MutationObserver(function(){ gone = -1; update(); })
      .observe(win.querySelector('.win'), { attributes: true, attributeFilter: ['class'] });
  }

  // The crafting table shows every type once by itself, and stops for good as soon as someone touches it.
  function craftTour(craft){
    var slots = all('button.slot', craft), cap = craft.querySelector('.cap'), left = slots.length, timer;
    var at = slots.findIndex(function(x){ return x.classList.contains('sel'); });
    function stop(){
      clearInterval(timer); cap.setAttribute('aria-live', 'polite');
      craft.removeEventListener('pointerenter', stop); craft.removeEventListener('focusin', stop);
    }
    cap.setAttribute('aria-live', 'off');
    craft.addEventListener('pointerenter', stop); craft.addEventListener('focusin', stop);
    timer = setInterval(function(){ at = (at + 1) % slots.length; slots[at].click(); if (!--left) stop(); }, 1500);
  }

  // What happens once, on arriving at it.
  function arrivals(){
    all('.chap h3').forEach(function(h){
      var s = document.createElement('span');
      s.textContent = h.textContent; h.textContent = ''; h.appendChild(s); h.classList.add('sweep');
    });
    function order(e){ return [].indexOf.call(e.parentElement.children, e); }
    all('.ct li, .gl a, .ql details').forEach(function(e){
      e.classList.add('it');
      if (e.parentElement.closest('.gl, .ql')) e.style.setProperty('--k', Math.min(4, order(e)));
    });
    all('.cg>*, .cg9>*, .pg5 u, .mul li, .night li').forEach(function(e){ e.style.setProperty('--k', order(e)); });
    var craft = document.querySelector('.craft');
    function run(){ craft.classList.remove('run'); void craft.offsetWidth; craft.classList.add('run'); }
    if (craft) craft.addEventListener('click', function(e){ if (e.target.closest('button')) run(); });
    function arrive(e){
      e.classList.add('go');
      if (e === craft) setTimeout(function(){ run(); craftTour(craft); }, 850);
      if (!e.classList.contains('mul')) return;
      // The friends come in one by one, and the count of the server with them.
      var count = e.querySelector('.se>span'), max = count.textContent.split('/')[1];
      [0, 1, 2, 3].forEach(function(n){ setTimeout(function(){ count.textContent = n + '/' + max; }, n && 250 + n * 550); });
    }
    var seen = new IntersectionObserver(function(entries){
      entries.forEach(function(x){ if (x.isIntersecting) { seen.unobserve(x.target); arrive(x.target); } });
    }, { threshold: .2, rootMargin: '0px 0px -7% 0px' });
    all('.sweep, .it, .craft, .chest, .mul').forEach(function(e){ seen.observe(e); });
  }

  // Questions open and close with their height, not at once.
  function questions(){
    all('.ql details').forEach(function(d){
      var summary = d.querySelector('summary'), run;
      summary.addEventListener('click', function(e){
        e.preventDefault();
        var from = d.offsetHeight, open = !d.open || d.classList.contains('shut');
        if (run) run.cancel();
        d.classList.toggle('shut', !open);
        if (open) d.open = true;
        var css = getComputedStyle(d), line = parseFloat(css.borderTopWidth) + parseFloat(css.borderBottomWidth);
        var to = (open ? d.scrollHeight : summary.offsetHeight) + line;
        run = d.animate({ height: [from + 'px', to + 'px'] }, { duration: 320, easing: 'cubic-bezier(.2,.8,.2,1)' });
        run.onfinish = function(){ run = null; if (!open) { d.open = false; d.classList.remove('shut'); } };
      });
    });
  }

  // Mining: the block under the pointer is outlined; a click cracks it and it breaks into its own pixels.
  var XP = [1, 1, 3, 2, 5, 7];
  function mining(isl){
    var canvas = isl.querySelector('.ground'), pick = make('i', 'pick', isl), busy = false;
    pick.hidden = true;
    function at(e){
      if (!canvas.cells || e.target.closest('a,button,summary,h2,p')) return null;
      var r = canvas.getBoundingClientRect(), B = parseFloat(isl.style.getPropertyValue('--gb'));
      var x = Math.floor((e.clientX - r.left) / B), y = Math.floor((e.clientY - r.top) / B);
      var cell = canvas.cells[y] && canvas.cells[y][x];
      return cell && cell.a > .07 && !cell.gone ? { x: x, y: y, B: B, cell: cell } : null;
    }
    function show(p){
      if (busy) return;
      pick.hidden = !p; isl.classList.toggle('dig', !!p);
      if (p) { pick.style.left = p.x * p.B + 'px'; pick.style.top = p.y * p.B - 1 + 'px'; }
    }
    function bit(p){
      var b = make('i', 'bit', isl), X = Math.random(), Y = Math.random(), dx = (X - .5) * 110;
      b.style.left = (p.x + X * .85) * p.B + 'px'; b.style.top = (p.y + Y * .85) * p.B + 'px';
      b.style.background = 'url(' + MC + (p.cell.ore ? 'stone' : p.cell.t) + '.webp) '
        + -Math.floor(X * 14) * 3 + 'px ' + -Math.floor(Y * 14) * 3 + 'px/48px 48px';
      b.animate([{ transform: 'none' }, { transform: 'translate(' + dx * .6 + 'px,-22px)', offset: .3, easing: 'ease-in' },
        { transform: 'translate(' + dx + 'px,90px)', opacity: 0 }], { duration: 520 + Math.random() * 260, easing: 'ease-out' })
        .onfinish = function(){ b.remove(); };
    }
    function loot(p){
      var o = make('i', 'loot', isl);
      o.style.left = (p.x + .5) * p.B - 16 + 'px'; o.style.top = (p.y + .5) * p.B - 16 + 'px';
      o.style.backgroundPosition = -(p.cell.ore - 1) * 32 + 'px -32px';
      make('b', '', o).textContent = '+' + XP[p.cell.ore - 1] + ' XP';
      o.animate([{ transform: 'scale(.4)' }, { transform: 'translateY(-26px) scale(1.15)', offset: .22 },
        { transform: 'translateY(-14px)', offset: .4 }, { transform: 'translateY(-18px)', opacity: 1, offset: .75 },
        { transform: 'translateY(-70px)', opacity: 0 }], { duration: 1700, easing: 'ease-out' })
        .onfinish = function(){ o.remove(); };
    }
    function broken(p){
      pick.style.backgroundPosition = ''; busy = false; pick.hidden = true; isl.classList.remove('dig');
      p.cell.gone = true;
      canvas.getContext('2d').clearRect(p.x * 16, p.y * 16, 16, 16);
      if (p.cell.glint) p.cell.glint.remove();
      for (var i = 0; i < 12; i++) bit(p);
      if (p.cell.ore) loot(p);
    }
    isl.addEventListener('pointermove', function(e){ if (e.pointerType === 'mouse') show(at(e)); });
    isl.addEventListener('pointerleave', function(){ show(null); });
    isl.addEventListener('click', function(e){
      var p = at(e);
      if (!p || busy) return;
      show(p); busy = true;
      // The ten cracks of the game, faster on dirt and stone than on an ore.
      var n = 0, last = p.cell.ore ? 9 : 5, timer = setInterval(function(){
        pick.style.backgroundPosition = -Math.min(9, Math.round(n / last * 9)) * p.B + 'px ' + -2 * p.B + 'px';
        if (n++ < last) return;
        clearInterval(timer); broken(p);
      }, 45);
    });
  }

  // In the dark, the mouse carries a torch. Only its two layers move, nothing is painted again.
  function torch(isl){
    var canvas = isl.querySelector('.ground'), light = make('div', 'torch'), wall = make('i', '', light);
    var R = 280, x = 0, y = 0, tx = 0, ty = 0, on = false;
    light.setAttribute('aria-hidden', 'true');
    isl.insertBefore(light, isl.firstChild);
    // The stone stays still in the page while the light passes over it.
    function still(v){ return -(((v - R) % 48 + 48) % 48) + 'px'; }
    function step(){
      x += (tx - x) * .18; y += (ty - y) * .18;
      light.style.transform = 'translate(' + x + 'px,' + y + 'px)';
      wall.style.transform = 'translate(' + still(x) + ',' + still(y) + ')';
      if (Math.abs(tx - x) + Math.abs(ty - y) > .4) requestAnimationFrame(step); else on = false;
    }
    isl.addEventListener('pointermove', function(e){
      var r = isl.getBoundingClientRect();
      tx = e.clientX - r.left; ty = e.clientY - r.top;
      light.style.opacity = clamp((ty - canvas.offsetHeight * .75) / 260) * .9;
      if (!on) { on = true; requestAnimationFrame(step); }
    });
    isl.addEventListener('pointerleave', function(){ light.style.opacity = 0; });
  }

  function movement(){
    if (reduced) { all('.lv, .night').forEach(function(e){ e.classList.add('go'); }); return; }
    root.classList.add('mo');
    followScroll();
    arrivals();
    questions();
    var isles = all('.isl');
    isles.forEach(mining);
    if (matchMedia('(hover: hover) and (pointer: fine)').matches) isles.forEach(torch);
    var night = document.querySelector('.night');
    if (night) new IntersectionObserver(function(entries, io){
      if (entries[0].isIntersecting) { night.classList.add('go'); io.disconnect(); }
    }, { threshold: .35 }).observe(night);
  }

  // What the first screen needs, at once. The rest goes one by one in the same order, giving the browser
  // room between them: all together they froze a slow phone for a moment.
  splitHeadlines();
  revealOnScroll();
  menus();
  narrowMenu();
  languagePicker();
  fittingBar();
  [function(){ scrollEffects(clouds()); }, landscape, grounds, simulation, whereYouAre, inventories, systemTabs, copyWinget,
   phoneDock, releases, movement, stars].reduce(function(before, step){
    return before.then(function(){
      return new Promise(function(next){
        setTimeout(function(){
          // A failure in one of them must not take the others with it.
          try { step(); } finally { next(); }
        });
      });
    });
  }, Promise.resolve());
})();
