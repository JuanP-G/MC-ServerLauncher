#!/usr/bin/env python3
"""Draws the architecture diagrams from diagrams.json, in English and Spanish.

    python docs/diagrams/build.py                      # the SVGs under img/ (committed)
    python docs/diagrams/build.py --site DIR --sha X   # the interactive pages (built on deploy)

The SVGs carry no line numbers, so they only change when a diagram does. The pages link to the exact
line of each step, worked out from the checkout they are built from, so they are not committed.
Every code reference is checked on both runs; DiagramReferenceTests checks the same ones.
"""

import argparse
import html
import json
import sys
from pathlib import Path

HERE = Path(__file__).resolve().parent
ROOT = HERE.parents[1]
REPO = 'https://github.com/JuanP-G/MC-ServerLauncher'
LANGS = ('en', 'es')

DATA = json.loads((HERE / 'diagrams.json').read_text(encoding='utf-8'))
LOGOS = json.loads((HERE / 'logos.json').read_text(encoding='utf-8'))

UI = {
    'en': {
        'title': 'MC Server Launcher: the stack and its flows', 'back': 'Back to the documentation', 'other': 'Español', 'part1': 'I. The stack',
        'part2': 'II. Flow by flow', 'built': 'Built from commit', 'all': 'Everything', 'where': 'Where do I change it?',
        'stacklead': 'A native .NET 10 + Avalonia app (no Electron). Select a piece to see its connections, or pick a tour.',
        'howto': 'How to read it',
        'howtotext': 'At the top, the app: interface, state and logic. In the middle, what runs on your computer. At the bottom, the Internet. Each label says how two pieces talk.',
        'zones': ['Your app (one .NET process)', 'On your computer', 'Internet'],
        'flowlead': 'Each figure is a sequence diagram: the columns are the layers of the stack, time goes down, and every number has a row in the table with what is sent or received and the line of code.',
        'simple': 'Plain', 'tech': 'Technical', 'call': 'call', 'ret': 'return or event', 'net': 'network',
        'ipc': 'between processes', 'io': 'disk', 'alt': 'alternative path', 'figure': 'Figure', 'n': 'No.',
        'fromto': 'From → to', 'what': 'What is sent or received', 'code': 'Code', 'cut': 'The path stops or changes',
        'files': 'Main files', 'tests': 'Tests', 'traps': 'Watch out', 'more': 'Read more', 'always': 'And always',
        'article': 'docs/articles/architecture.md', 'seq': 'Sequence diagram',
        'scope': 'Calls, paths, fields and messages come from reading the code of that commit. Each figure is a summary and does not show every branch.',
    },
    'es': {
        'title': 'MC Server Launcher: el stack y sus recorridos', 'back': 'Volver a la documentación', 'other': 'English', 'part1': 'I. El stack',
        'part2': 'II. Función a función', 'built': 'Generado desde el commit', 'all': 'Todo', 'where': '¿Dónde toco?',
        'stacklead': 'App nativa .NET 10 + Avalonia (sin Electron). Selecciona una pieza para ver sus conexiones, o elige un recorrido.',
        'howto': 'Cómo se lee',
        'howtotext': 'Arriba, la app: interfaz, estado y lógica. En medio, lo que corre en tu equipo. Abajo, Internet. Cada etiqueta dice cómo se comunican dos piezas.',
        'zones': ['Tu app (un solo proceso .NET)', 'En tu equipo', 'Internet'],
        'flowlead': 'Cada figura es un diagrama de secuencia: las columnas son las capas del stack, el tiempo baja y cada número tiene su fila en la tabla, con lo que se envía o se recibe y la línea de código.',
        'simple': 'Sencillo', 'tech': 'Técnico', 'call': 'llamada', 'ret': 'respuesta o evento', 'net': 'red',
        'ipc': 'entre procesos', 'io': 'disco', 'alt': 'camino alternativo', 'figure': 'Figura', 'n': 'Nº',
        'fromto': 'De → a', 'what': 'Qué se envía o se recibe', 'code': 'Código', 'cut': 'Se corta o cambia el camino',
        'files': 'Archivos principales', 'tests': 'Tests', 'traps': 'Ojo con esto', 'more': 'Seguir leyendo',
        'always': 'Y siempre', 'article': 'docs/articles/architecture.es.md', 'seq': 'Diagrama de secuencia',
        'scope': 'Las llamadas, rutas, campos y mensajes salen de leer el código de ese commit. Cada figura resume y no muestra todas las ramas.',
    },
}


def tr(value, lang):
    return value[lang] if isinstance(value, dict) else value


def esc(text):
    return html.escape(text, quote=True)


# ------------------------------------------------------------------ code references

_sources = {}


def source(path):
    if path not in _sources:
        file = ROOT / path
        _sources[path] = file.read_text(encoding='utf-8-sig').splitlines() if file.is_file() else None
    return _sources[path]


def line_of(ref):
    """First line that is not a comment and holds the needle, looking from `after` when given.

    DiagramReferenceTests applies the same rule; change both together.
    """
    lines = source(ref['path'])
    if lines is None:
        return None
    start = 0
    if 'after' in ref:
        start = next((i for i, line in enumerate(lines) if ref['after'] in line), None)
        if start is None:
            return None
    for number, line in enumerate(lines[start:], start + 1):
        if ref['needle'] in line and not line.lstrip().startswith(('//', '*', '<!--')):
            return number
    return None


def check():
    problems = []
    for flow in DATA['flows']:
        for position, step in enumerate(flow['steps'], 1):
            if line_of(step['ref']) is None:
                problems.append(f"{flow['id']} step {position}: {step['ref']['needle']!r} not in {step['ref']['path']}")
    stack = DATA['stack']
    paths = [p for card in stack['cards'].values() for p in card['files'] + card['tests']]
    paths += [p for task in stack['tasks'] for step in task['steps'] for p in step['files']]
    problems += [f'stack: no such file {p}' for p in sorted(set(paths)) if not (ROOT / p).is_file()]
    if problems:
        sys.exit('Diagrams out of date with the code (edit docs/diagrams/diagrams.json):\n  ' + '\n  '.join(problems))


# ------------------------------------------------------------------ drawing

# Every class starts with d- so that the same SVG can be inlined in the page without clashing.
SVG_CSS = '''
.d-svg{--bg:#f5f6f9;--grid:#e1e5ee;--panel:#fff;--fg:#151a26;--mut:#5a6479;--line:#8993a8;--zone:#1520400a;--zl:#c8cfdd;--hot:#1766d6;--g:#14803f;--o:#b25a09;--p:#6f43c9;font-family:system-ui,-apple-system,Segoe UI,Roboto,sans-serif}
@media (prefers-color-scheme:dark){.d-svg{--bg:#0d1017;--grid:#1a2030;--panel:#141925;--fg:#eef1f7;--mut:#8d97ab;--line:#566079;--zone:#ffffff08;--zl:#2c3447;--hot:#4d9bff;--g:#43d17a;--o:#ff9d4d;--p:#b48cff}}
.d-bg{fill:var(--bg)}.d-grid{fill:none;stroke:var(--grid)}
.d-zone{fill:var(--zone);stroke:var(--zl)}.d-zt{font-size:13px;font-weight:700;fill:var(--fg);text-anchor:end}
.d-tile{fill:#fff;stroke:var(--zl)}.d-mask{fill:var(--bg)}
.d-nm{font-size:13px;font-weight:700;fill:var(--fg);text-anchor:middle}
.d-sb{font:400 10px ui-monospace,Consolas,monospace;fill:var(--mut);text-anchor:middle}
.d-edge path{fill:none;stroke:var(--line);stroke-width:1.5}.d-edge.d-dash path{stroke-dasharray:4 4}
.d-edge text{font:600 10.5px ui-monospace,Consolas,monospace;fill:var(--mut);text-anchor:middle;paint-order:stroke;stroke:var(--bg);stroke-width:6px;stroke-linejoin:round}
.d-head{fill:var(--panel);stroke:var(--zl)}.d-life{stroke:var(--zl);stroke-dasharray:3 5}
.d-msg line,.d-msg path{fill:none;stroke:var(--fg);stroke-width:1.5}
.d-msg text{font:600 11px ui-monospace,Consolas,monospace;fill:var(--fg);paint-order:stroke;stroke:var(--bg);stroke-width:5px;stroke-linejoin:round}
.d-msg.d-plain text{font:600 12px system-ui,-apple-system,Segoe UI,sans-serif}
.d-msg.d-ret line,.d-msg.d-ret path{stroke:var(--mut);stroke-dasharray:6 4}
.d-msg.d-net line,.d-msg.d-net path{stroke:var(--hot)}.d-msg.d-ipc line,.d-msg.d-ipc path{stroke:var(--g)}.d-msg.d-io line,.d-msg.d-io path{stroke:var(--o)}
.d-msg circle{fill:var(--panel);stroke:var(--fg)}.d-msg text.d-num{font:700 10px system-ui,sans-serif;text-anchor:middle;stroke:none}
.d-tip-call{fill:var(--fg)}.d-tip-ret{fill:var(--mut)}.d-tip-net{fill:var(--hot)}.d-tip-ipc{fill:var(--g)}.d-tip-io{fill:var(--o)}.d-tip-edge{fill:var(--line)}
.d-frame rect{fill:var(--zone);stroke:var(--o);stroke-dasharray:5 4}.d-frame text{font-size:11px;font-weight:600;fill:var(--fg)}.d-frame .d-tag{fill:var(--o);font-weight:700}
'''

GLYPHS = {
    'user': 'M12 12a4 4 0 1 0 0-8 4 4 0 0 0 0 8M4 21c0-4 4-6 8-6s8 2 8 6',
    'gear': 'M12 8a4 4 0 1 0 0 8 4 4 0 0 0 0-8M12 2v4M12 18v4M2 12h4M18 12h4M5 5l3 3M16 16l3 3M19 5l-3 3M8 16l-3 3',
    'db': 'M4 6c0-4 16-4 16 0s-16 4-16 0v12c0 4 16 4 16 0V6M4 12c0 4 16 4 16 0',
    'chip': 'M6 6h12v12H6zM9 2v4M15 2v4M9 18v4M15 18v4M2 9h4M2 15h4M18 9h4M18 15h4',
    'tunnel': 'M3 20v-8a9 9 0 0 1 18 0v8M8 20v-7a4 4 0 0 1 8 0v7',
    'box': 'M12 3l9 5v8l-9 5-9-5V8zM3 8l9 5 9-5M12 13v8',
    'news': 'M5 3h14v18H5zM8 8h8M8 12h8M8 16h5',
}
STROKES = {'p': '#7345c9', 'g': '#14803f', 'o': '#c2600a'}


def logo(name, x, y, size):
    # Vectors, never <image>: GitHub's policy for repository SVGs blocks embedded images.
    art = LOGOS[name]
    return f'<svg x="{x}" y="{y}" width="{size}" height="{size}" viewBox="{art["viewBox"]}">{art["body"]}</svg>'


def svg_open(uid, width, height, label, tips):
    markers = ''.join(
        f'<marker id="{uid}-{kind}" viewBox="0 0 10 10" refX="9" refY="5" markerWidth="9" markerHeight="9" '
        f'markerUnits="userSpaceOnUse" orient="auto"><path class="d-tip-{kind}" d="M0 0L10 5L0 10z"/></marker>'
        for kind in tips)
    return (f'<svg xmlns="http://www.w3.org/2000/svg" class="d-svg" viewBox="0 0 {width} {height}" '
            f'width="{width}" height="{height}" role="img" aria-label="{esc(label)}">'
            f'<style>{SVG_CSS}</style><defs><pattern id="{uid}-grid" width="24" height="24" patternUnits="userSpaceOnUse">'
            f'<path class="d-grid" d="M24 0H0V24"/></pattern>{markers}</defs>'
            f'<rect class="d-bg" width="{width}" height="{height}"/><rect width="{width}" height="{height}" fill="url(#{uid}-grid)"/>')


def stack_svg(lang):
    stack, ui = DATA['stack'], UI[lang]
    out = [svg_open('stack', 1200, 730, ui['title'], ['edge'])]
    zones = [(180, 36, 490, 164), (56, 292, 1120, 200), (56, 528, 1120, 154)]
    for (x, y, w, h), name in zip(zones, ui['zones']):
        out.append(f'<rect class="d-zone" x="{x}" y="{y}" width="{w}" height="{h}" rx="12"/>'
                   f'<text class="d-zt" x="{x + w - 14}" y="{y + 20}">{esc(name)}</text>')
    for i, edge in enumerate(stack['edges']):
        dash = ' d-dash' if edge['dashed'] else ''
        out.append(f'<g class="d-edge{dash}" data-edge="{i}"><path d="{edge["path"]}" marker-end="url(#stack-edge)"/></g>')
    # Labels go after every line, so that no line crosses one.
    for i, edge in enumerate(stack['edges']):
        x, y = edge['at']
        out.append(f'<g class="d-edge" data-edge="{i}"><text x="{x}" y="{y}">{esc(tr(edge["label"], lang))}</text></g>')
    for key, node in stack['nodes'].items():
        x, y, icon = node['x'], node['y'], node['icon']
        name = tr(node['name'], lang)
        out.append(f'<g class="d-node" data-node="{key}" tabindex="0" aria-label="{esc(name)}">'
                   f'<rect class="d-tile" x="{x - 32}" y="{y - 32}" width="64" height="64" rx="14"/>')
        if icon in LOGOS:
            out.append(logo(icon, x - 22, y - 22, 44))
        else:
            out.append(f'<path d="{GLYPHS[icon]}" transform="translate({x - 19} {y - 19}) scale(1.6)" fill="none" '
                       f'stroke="{STROKES[node["color"]]}" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round"/>')
        out.append(f'<rect class="d-mask" x="{x - 54}" y="{y + 36}" width="108" height="30"/>'
                   f'<text class="d-nm" x="{x}" y="{y + 48}">{esc(name)}</text>'
                   f'<text class="d-sb" x="{x}" y="{y + 62}">{esc(tr(node["sub"], lang))}</text></g>')
    out.append('</svg>')
    return ''.join(out)


def sequence_svg(flow, lang, level, number):
    lanes = flow['lanes']
    width, column = 1100, 1100 / len(lanes)
    uid = f"{flow['id']}-{level}"

    def centre(lane):
        return round(column * (lanes.index(lane) + .5), 1)

    body, y, count = [], 92, 0
    for step in flow['steps']:
        if step['kind'] == 'alt':
            text = tr(step['when'], lang) + (f" → {tr(step['then'], lang)}" if level == 'tech' else '')
            body.append(f'<g class="d-frame"><rect x="14" y="{y - 6}" width="{width - 28}" height="28" rx="6"/>'
                        f'<text x="24" y="{y + 12}"><tspan class="d-tag">alt  </tspan>{esc(text)}</text></g>')
            y += 40
            continue
        count += 1
        label = tr(step['tech' if level == 'tech' else 'simple'], lang)
        plain = '' if level == 'tech' else ' d-plain'
        text_width = len(label) * (6.7 if level == 'tech' else 6.4)
        a, b, kind = centre(step['from']), centre(step['to']), step['kind']
        body.append(f'<g class="d-msg d-{kind}{plain}" data-step="{flow["id"]}-{count}">')
        if step['from'] == step['to']:
            side = -1 if lanes.index(step['from']) == len(lanes) - 1 else 1
            body.append(f'<path d="M{a} {y}h{34 * side}v18h{-30 * side}" marker-end="url(#{uid}-{kind})"/>')
            x = a + 42 if side > 0 else a - 42 - text_width
            body.append(f'<text x="{x:.0f}" y="{y + 13}">{esc(label)}</text>')
            cx, cy, y = a, y, y + 44
        else:
            direction = 1 if b > a else -1
            body.append(f'<line x1="{a}" y1="{y + 14}" x2="{b - direction * 2}" y2="{y + 14}" marker-end="url(#{uid}-{kind})"/>')
            x = max(8, min(width - text_width - 8, (a + b) / 2 - text_width / 2))
            body.append(f'<text x="{x:.0f}" y="{y + 2}">{esc(label)}</text>')
            cx, cy, y = a, y + 14, y + 42
        body.append(f'<circle cx="{cx}" cy="{cy}" r="9"/><text class="d-num" x="{cx}" y="{cy + 3.5}">{count}</text></g>')

    height = y + 8
    label = f"{UI[lang]['figure']} {number}. {tr(flow['title'], lang)}"
    out = [svg_open(uid, width, height, label, ['call', 'ret', 'net', 'ipc', 'io'])]
    for lane in lanes:
        info, x = DATA['lanes'][lane], centre(lane)
        box = min(column - 14, 158)
        mark = info['logo']
        out.append(f'<line class="d-life" x1="{x}" y1="60" x2="{x}" y2="{height}"/>'
                   f'<rect class="d-head" x="{x - box / 2}" y="8" width="{box}" height="52" rx="9"/>'
                   f'<rect x="{x - box / 2}" y="8" width="{box}" height="4" rx="2" style="fill:var(--{info["color"]})"/>')
        if mark:
            out.append(f'<rect class="d-tile" x="{x - box / 2 + 7}" y="21" width="28" height="28" rx="6"/>'
                       f'{logo(mark, x - box / 2 + 11, 25, 20)}')
        tx = x + (16 if mark else 0)
        out.append(f'<text class="d-nm" x="{tx}" y="33" style="font-size:12px">{esc(tr(info["name"], lang))}</text>'
                   f'<text class="d-sb" x="{tx}" y="49" style="font-size:9.5px">{esc(tr(info["sub"], lang))}</text>')
    return ''.join(out + body + ['</svg>'])


# ------------------------------------------------------------------ the page

PAGE_CSS = '''
:root{--bg:#f5f6f9;--panel:#fff;--fg:#151a26;--mut:#5a6479;--zl:#c8cfdd;--hot:#1766d6;--o:#b25a09;color-scheme:light}
@media (prefers-color-scheme:dark){:root{--bg:#0d1017;--panel:#141925;--fg:#eef1f7;--mut:#8d97ab;--zl:#2c3447;--hot:#4d9bff;--o:#ff9d4d;color-scheme:dark}}
body{margin:0;background:var(--bg);color:var(--fg);font:14px/1.5 system-ui,-apple-system,Segoe UI,Roboto,sans-serif}
main{max-width:1240px;margin:0 auto;padding:24px 16px 40px}
h1{font-size:1.5rem;margin:0}h2{font-size:1.25rem;margin:36px 0 4px;padding-top:16px;border-top:2px solid var(--zl)}
a{color:var(--hot)}p{margin:4px 0 8px}.mut{color:var(--mut)}
.bar{display:flex;flex-wrap:wrap;gap:8px;margin:14px 0 10px;align-items:center}
button{font:600 .82rem system-ui,sans-serif;color:var(--fg);background:var(--panel);border:1px solid var(--zl);border-radius:999px;padding:6px 13px;cursor:pointer}
button[aria-pressed="true"]{background:var(--hot);border-color:var(--hot);color:var(--bg)}
button:focus-visible,.d-node:focus-visible .d-tile{outline:2px solid var(--hot);outline-offset:3px}
.board{overflow-x:auto;border:1px solid var(--zl);border-radius:12px}
.board svg{display:block;width:100%;min-width:880px;height:auto}
.d-node{cursor:pointer}.dim .d-node:not(.on),.dim .d-edge:not(.on){opacity:.22}
.d-node.on .d-tile{stroke:var(--hot);stroke-width:3}
.d-edge.on path{stroke:var(--hot);stroke-width:2.5}.d-edge.on text{fill:var(--hot)}
.step circle{fill:var(--hot)}.step text{font:700 11px system-ui,sans-serif;fill:var(--bg);text-anchor:middle}
#info{margin-top:12px;background:var(--panel);border:1px solid var(--zl);border-radius:10px;padding:14px 16px}
#info h3{margin:0 0 4px}#info ol,#info ul{margin:6px 0 0;padding-left:20px}#info li small{display:block;color:var(--mut)}
.cols{display:grid;grid-template-columns:repeat(auto-fit,minmax(250px,1fr));gap:16px;margin-top:12px}.cols>div{min-width:0}
.legend{display:flex;flex-wrap:wrap;gap:8px 20px;color:var(--mut);margin:8px 0 12px}
.legend span{display:flex;align-items:center;gap:6px}.legend i{width:34px;border-top:2px solid var(--fg)}
.legend i.ret{border-top:2px dashed var(--mut)}.legend i.net{border-color:var(--hot)}.legend i.ipc{border-color:#2fa862}.legend i.io{border-color:var(--o)}
.legend i.alt{height:12px;border:1px dashed var(--o)}
.flow{margin:30px 0;scroll-margin-top:12px}.flow h3{font-size:1.1rem;margin:0}
body.simple .tech,body:not(.simple) .plain{display:none!important}
.d-msg{cursor:pointer}.d-msg.sel line,.d-msg.sel path{stroke-width:3.5}.d-msg.sel circle{fill:var(--hot);stroke:var(--hot)}.d-msg.sel text.d-num{fill:var(--bg)}
.scroll{overflow-x:auto}table{border-collapse:collapse;width:100%;margin-top:10px;font-size:.86rem}
th,td{text-align:left;vertical-align:top;padding:6px 10px;border-bottom:1px solid var(--zl)}th{color:var(--mut)}
td.n{width:2rem;font-variant-numeric:tabular-nums}tr.sel td{background:#4d9bff22}tr.alt td{color:var(--o)}
code{font-family:ui-monospace,Consolas,monospace;font-size:.92em;overflow-wrap:anywhere}
.ref{font:400 .8rem ui-monospace,Consolas,monospace;overflow-wrap:anywhere}
.contract th{width:11rem}
'''

PAGE_JS = r'''
const svg=document.querySelector('#stack svg'),info=document.getElementById('info');
const nodes={};svg.querySelectorAll('[data-node]').forEach(n=>nodes[n.dataset.node]=n);
const link=p=>`<a class="ref" href="${D.blob+p}" title="${p}">${p.split('/').pop()}</a>`;
const list=a=>`<ul>${a.map(x=>`<li>${x}</li>`).join('')}</ul>`;
const edgeParts=i=>svg.querySelectorAll(`[data-edge="${i}"]`);
function reset(pressed){svg.querySelectorAll('.on').forEach(e=>e.classList.remove('on'));svg.querySelectorAll('.step').forEach(e=>e.remove());
 svg.classList.toggle('dim',pressed!==null);
 document.querySelectorAll('#tours button,#tasks button').forEach(b=>b.setAttribute('aria-pressed',b===pressed))}
const intro=info.innerHTML;
function overview(){reset(null);document.querySelector('#tours button').setAttribute('aria-pressed',true);info.innerHTML=intro}
function pick(id){reset(undefined);const rows=[];
 D.edges.forEach((e,i)=>{if(e.from!==id&&e.to!==id)return;edgeParts(i).forEach(g=>g.classList.add('on'));
  nodes[e.from].classList.add('on');nodes[e.to].classList.add('on');rows.push(`${D.nodes[e.from].name} → ${D.nodes[e.to].name}: <code>${e.label}</code>`)});
 nodes[id].classList.add('on');const c=D.cards[id];
 info.innerHTML=`<h3>${D.nodes[id].name}</h3>${D.nodes[id].desc}${list(rows)}`+(c?`<div class="cols"><div><b>${D.ui.files}</b>${list(c.files.map(link))}</div><div><b>${D.ui.tests}</b>${list(c.tests.map(link))}</div><div><b>${D.ui.traps}</b>${list(c.traps)}${c.section?`<b>${D.ui.more}</b>${list([link(D.ui.article)+' · '+c.section])}`:''}</div></div>`:'')}
function tour(t,button){reset(button);t.steps.forEach(([a,b],i)=>{nodes[a].classList.add('on');nodes[b].classList.add('on');
  D.edges.forEach((e,k)=>{if(e.from===a&&e.to===b)edgeParts(k).forEach(g=>g.classList.add('on'))});
  const r=nodes[b].querySelector('.d-tile'),x=+r.getAttribute('x')+64,y=+r.getAttribute('y'),ns='http://www.w3.org/2000/svg';
  const g=document.createElementNS(ns,'g');g.setAttribute('class','step');g.innerHTML=`<circle cx="${x}" cy="${y}" r="10"/><text x="${x}" y="${y+4}">${i+1}</text>`;svg.append(g)});
 info.innerHTML=`<h3>${t.name}</h3><ol>${t.steps.map(s=>`<li>${s[2]}</li>`).join('')}</ol>`}
function task(t,button){reset(button);t.nodes.forEach(id=>nodes[id].classList.add('on'));
 D.edges.forEach((e,i)=>{if(t.nodes.includes(e.from)&&t.nodes.includes(e.to))edgeParts(i).forEach(g=>g.classList.add('on'))});
 info.innerHTML=`<h3>${t.name}</h3><ol>${t.steps.map(s=>`<li>${s.what}<small>${s.files.map(link).join(' · ')}</small></li>`).join('')}</ol><b>${D.ui.always}</b>${list(D.always)}`}
function button(box,text,run){const b=document.createElement('button');b.type='button';b.textContent=text;b.setAttribute('aria-pressed','false');b.onclick=()=>run(b);document.getElementById(box).append(b)}
button('tours',D.ui.all,overview);D.tours.forEach(t=>button('tours',t.name,b=>tour(t,b)));D.tasks.forEach(t=>button('tasks',t.name,b=>task(t,b)));
for(const[id,n]of Object.entries(nodes)){n.onclick=()=>pick(id);n.onkeydown=e=>{if(e.key==='Enter'||e.key===' '){e.preventDefault();pick(id)}}}
overview();if(nodes[location.hash.slice(1)])pick(location.hash.slice(1));
const level=simple=>{document.body.classList.toggle('simple',simple);document.getElementById('lv-s').setAttribute('aria-pressed',simple);document.getElementById('lv-t').setAttribute('aria-pressed',!simple)};
document.getElementById('lv-s').onclick=()=>level(true);document.getElementById('lv-t').onclick=()=>level(false);
document.getElementById('flows').addEventListener('click',e=>{const t=e.target.closest('[data-step]');if(!t||e.target.closest('a'))return;
 const section=t.closest('.flow'),was=t.classList.contains('sel');section.querySelectorAll('.sel').forEach(x=>x.classList.remove('sel'));
 if(!was)section.querySelectorAll(`[data-step="${t.dataset.step}"]`).forEach(x=>x.classList.add('sel'))});
'''


def flow_section(flow, number, lang, blob):
    ui, rows, count = UI[lang], [], 0
    for step in flow['steps']:
        path = step['ref']['path']
        line = line_of(step['ref'])
        ref = f'<a class="ref" href="{blob}{path}#L{line}" title="{path}">{path.split("/")[-1]}:{line}</a>'
        if step['kind'] == 'alt':
            rows.append(f'<tr class="alt"><td class="n">alt</td><td>{esc(tr(step["when"], lang))}</td><td>'
                        f'<code class="tech">{esc(tr(step["then"], lang))}</code><span class="plain">{ui["cut"]}</span></td><td>{ref}</td></tr>')
            continue
        count += 1
        who = ' → '.join(tr(DATA['lanes'][step[end]]['name'], lang) for end in ('from', 'to'))
        data = f'<br>{esc(tr(step["data"], lang))}' if 'data' in step else ''
        rows.append(f'<tr data-step="{flow["id"]}-{count}"><td class="n">{count}</td><td>{esc(who)}</td><td>'
                    f'<span class="tech"><code>{esc(tr(step["tech"], lang))}</code>{data}</span>'
                    f'<span class="plain">{esc(tr(step["simple"], lang))}</span></td><td>{ref}</td></tr>')
    contract = ''.join(f'<tr><th>{esc(tr(k, lang))}</th><td>{esc(tr(v, lang))}</td></tr>' for k, v in flow['contract'])
    heads = ''.join(f'<th>{ui[k]}</th>' for k in ('n', 'fromto', 'what', 'code'))
    return (f'<section class="flow" id="flow-{flow["id"]}"><h3>{ui["figure"]} {number}. {esc(tr(flow["title"], lang))}</h3>'
            f'<p class="mut">{esc(tr(flow["question"], lang))}</p>'
            f'<div class="board tech">{sequence_svg(flow, lang, "tech", number)}</div>'
            f'<div class="board plain">{sequence_svg(flow, lang, "simple", number)}</div>'
            f'<div class="scroll"><table><thead><tr>{heads}</tr></thead><tbody>{"".join(rows)}</tbody></table></div>'
            f'<div class="scroll"><table class="contract"><tbody>{contract}</tbody></table></div></section>')


def page(lang, sha):
    ui, stack = UI[lang], DATA['stack']
    blob = f'{REPO}/blob/{sha}/'

    def localise(value):
        if isinstance(value, dict):
            if set(value) == set(LANGS):
                return value[lang]
            return {k: localise(v) for k, v in value.items()}
        return [localise(v) for v in value] if isinstance(value, list) else value

    script_data = localise(stack)
    script_data.update(blob=blob, ui={k: ui[k] for k in ('all', 'files', 'tests', 'traps', 'more', 'always', 'article')})
    payload = json.dumps(script_data, ensure_ascii=False).replace('</', '<\\/')

    other = 'index.es.html' if lang == 'en' else 'index.html'
    back = '../articles/architecture.html' if lang == 'en' else '../articles/architecture.es.html'
    toc = ''.join(f'<li><a href="#flow-{f["id"]}">{esc(tr(f["title"], lang))}</a></li>' for f in DATA['flows'])
    legend = ''.join(f'<span><i class="{k}"></i>{ui[k]}</span>' for k in ('call', 'ret', 'net', 'ipc', 'io', 'alt'))
    sections = ''.join(flow_section(f, i, lang, blob) for i, f in enumerate(DATA['flows'], 1))
    return f'''<!DOCTYPE html>
<html lang="{lang}"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
<title>{ui['title']}</title><style>{PAGE_CSS}</style></head><body><main>
<p><a href="{back}">&larr; {ui['back']}</a></p>
<h1>{ui['title']}</h1>
<p class="mut">{ui['built']} <a href="{REPO}/commit/{sha}"><code>{sha[:7]}</code></a> · <a href="{other}">{ui['other']}</a> · <a href="#part-1">{ui['part1']}</a> · <a href="#part-2">{ui['part2']}</a></p>
<h2 id="part-1">{ui['part1']}</h2><p class="mut">{ui['stacklead']}</p>
<div class="bar" id="tours"></div><div class="bar" id="tasks"><b class="mut">{ui['where']}</b></div>
<div class="board" id="stack">{stack_svg(lang)}</div>
<section id="info" aria-live="polite"><h3>{ui['howto']}</h3><p>{ui['howtotext']}</p></section>
<h2 id="part-2">{ui['part2']}</h2><p>{ui['flowlead']}</p>
<div class="bar"><button type="button" id="lv-s" aria-pressed="false">{ui['simple']}</button><button type="button" id="lv-t" aria-pressed="true">{ui['tech']}</button></div>
<div class="legend">{legend}</div><ol>{toc}</ol><div id="flows">{sections}</div>
<p class="mut">{ui['scope']}</p>
</main><script>const D={payload};{PAGE_JS}</script></body></html>
'''


def write(path, text):
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text(text if text.endswith('\n') else text + '\n', encoding='utf-8', newline='\n')


def main():
    args = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    args.add_argument('--site', type=Path, help='write the interactive pages here instead of the SVGs')
    args.add_argument('--sha', default='main', help='commit the page links to')
    options = args.parse_args()
    check()
    if options.site:
        write(options.site / 'index.html', page('en', options.sha))
        write(options.site / 'index.es.html', page('es', options.sha))
        print(f'pages written to {options.site}')
        return
    for lang in LANGS:
        write(HERE / 'img' / f'stack.{lang}.svg', stack_svg(lang))
        for number, flow in enumerate(DATA['flows'], 1):
            write(HERE / 'img' / f'{flow["id"]}.{lang}.svg', sequence_svg(flow, lang, 'tech', number))
    print(f'{2 * (len(DATA["flows"]) + 1)} diagrams written')


if __name__ == '__main__':
    main()
