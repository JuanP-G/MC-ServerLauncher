#!/usr/bin/env python3
"""
Genera las guías de la web (cola larga de búsquedas) en los cinco idiomas a partir de
una sola fuente por guía: web/_i18n/guides/<id>.json, con el español como referencia
estructural y las demás lenguas debajo.

    python web/_i18n/guides.py        # solo las guías (necesita las landings ya generadas)
    python web/_i18n/build.py         # landing + traducciones + guías, todo de una vez

Salida: web/guias/<slug>/index.html (español) y web/<xx>/guides/<slug>/index.html, más la página
que las reúne todas en cada idioma (web/guias/index.html y web/<xx>/guides/index.html).
También reescribe las entradas de las guías en web/sitemap.xml (entre los marcadores
guides:start y guides:end) y escribe web/llms.txt, el resumen para los asistentes de IA.

Cómo se reutiliza el estilo sin duplicarlo: la hoja de estilos, el escenario, la barra, la
sección de descargas, la ayuda de las dudas, el pie y el script se recortan de la landing YA traducida de cada
idioma (web/index.html, web/en/index.html...). Así una guía hereda cualquier cambio de la
landing en la siguiente generación, y los textos de la interfaz (menú, descargas, pie)
salen traducidos sin repetirlos aquí. Solo lo que es propio de la guía vive en este módulo.

Falla (y no escribe nada a medias) si a algún idioma le falta una cadena, si la estructura
de una traducción no coincide con la del español, si queda un texto idéntico al español
sin traducir, o si algún enlace interno no se resuelve.
"""

import html
import json
import pathlib
import posixpath
import re
import sys
import unicodedata

BASE_URL = "https://mc-server-launcher.vercel.app"
LANGS = ["es", "en", "de", "fr", "pt"]
LOCALES = {"es": "es_ES", "en": "en_US", "de": "de_DE", "fr": "fr_FR", "pt": "pt_BR"}
# Etiqueta hreflang / atributo lang: la ruta sigue siendo /pt/, pero es portugués de Brasil.
HREFLANG = {"pt": "pt-BR"}

HERE = pathlib.Path(__file__).resolve().parent
ROOT = HERE.parent                      # web/
GUIDES_DIR = HERE / "guides"
UI_FILE = GUIDES_DIR / "_ui.json"
SITEMAP = ROOT / "sitemap.xml"

# Cadenas que pueden ser idénticas al español sin que sea un olvido (nombres propios, cifras).
SAME_OK_MAX_LEN = 24


def fail(msg):
    sys.exit("ERROR en las guías: " + msg)


# ---------------------------------------------------------------- rutas y direcciones

def landing_path(code):
    return "" if code == "es" else code + "/"


def manifest_name(code):
    """Archivo (dentro de assets/) del manifiesto de un idioma: el español es el escrito a mano
    y el resto los genera build.py con su descripción y su página de inicio."""
    return "site.webmanifest" if code == "es" else "site.%s.webmanifest" % code


def guide_path(code, slug):
    """Ruta (desde la raíz del sitio, con barra final) de una guía en un idioma."""
    return "guias/%s/" % slug if code == "es" else "%s/guides/%s/" % (code, slug)


def index_path(code):
    """Ruta de la página que reúne todas las guías de un idioma."""
    return "guias/" if code == "es" else "%s/guides/" % code


def rel(src, dst):
    """Enlace relativo de una página (directorio) a otra, como el resto de la web."""
    s, d = src.strip("/"), dst.strip("/")
    r = posixpath.relpath(d or ".", s or ".")
    return "./" if r == "." else r + "/"


def up_prefix(path):
    """Prefijo para subir de una página hasta la raíz (donde vive assets/)."""
    return "../" * len([p for p in path.split("/") if p])


# ---------------------------------------------------------------- carga y validación

def load():
    if not UI_FILE.exists():
        fail("falta " + str(UI_FILE))
    ui = json.loads(UI_FILE.read_text(encoding="utf-8"))
    guides = {}
    for f in sorted(GUIDES_DIR.glob("*.json")):
        if f.name.startswith("_"):
            continue
        guides[f.stem] = json.loads(f.read_text(encoding="utf-8"))
    if not guides:
        fail("no hay ninguna guía en " + str(GUIDES_DIR))
    # El orden en que se enseñan en la portada, en el menú y en su página: por el campo "order".
    return ui, dict(sorted(guides.items(), key=lambda item: item[1].get("order", 99)))


def shape(node):
    """Forma de un contenido con los textos vaciados: lo que debe coincidir entre idiomas."""
    if isinstance(node, dict):
        return {k: shape(v) for k, v in node.items()}
    if isinstance(node, list):
        return [shape(v) for v in node]
    return "s"


def leaves(node, path=""):
    if isinstance(node, dict):
        for k, v in node.items():
            yield from leaves(v, "%s.%s" % (path, k))
    elif isinstance(node, list):
        for i, v in enumerate(node):
            yield from leaves(v, "%s[%d]" % (path, i))
    else:
        yield path, node


def check_lengths(problems, where, content):
    """El título y la descripción de una página, con la medida en que un buscador los enseña enteros."""
    title, desc = content.get("title", ""), content.get("description", "")
    if len(title) > 78:
        problems.append("%s: el title mide %d (>78): Google lo corta" % (where, len(title)))
    if not 70 <= len(desc) <= 175:
        problems.append("%s: la description mide %d (debe estar entre 70 y 175)" % (where, len(desc)))


def validate(ui, guides):
    problems = []

    for code in LANGS:
        if code not in ui:
            problems.append("_ui.json: falta el idioma %s" % code)
    if not problems:
        base = shape(ui["es"])
        for code in LANGS[1:]:
            if shape(ui[code]) != base:
                problems.append("_ui.json[%s]: las claves no coinciden con las del español" % code)
                continue
            es_texts = dict(leaves(ui["es"]))
            for path, text in leaves(ui[code]):
                if len(text) > SAME_OK_MAX_LEN and es_texts[path] == text:
                    problems.append("_ui.json[%s] sin traducir (igual que el español) en %s" % (code, path))
        for code in LANGS:
            check_lengths(problems, "_ui.json[%s].index" % code, ui[code].get("index", {}))

    slugs_seen = {}
    for gid, g in guides.items():
        for code in LANGS:
            if code not in g or code not in g.get("slug", {}):
                problems.append("[%s] falta el idioma %s (contenido o slug)" % (gid, code))
        if any(c not in g or c not in g.get("slug", {}) for c in LANGS):
            continue
        needed = ("order", "published", "modified", "minutes", "icon") + (("howto_minutes",) if g.get("howto", True) else ())
        for key in needed:
            if key not in g:
                problems.append("[%s] falta el campo %s" % (gid, key))
        base = shape(g["es"])
        for code in LANGS:
            slug = g["slug"][code]
            if not re.fullmatch(r"[a-z0-9]+(-[a-z0-9]+)*", slug):
                problems.append("[%s/%s] slug no válido: %r" % (gid, code, slug))
            if (code, slug) in slugs_seen:
                problems.append("[%s/%s] slug repetido con %s" % (gid, code, slugs_seen[(code, slug)]))
            slugs_seen[(code, slug)] = gid
            if code != "es" and shape(g[code]) != base:
                problems.append("[%s/%s] la estructura no coincide con la del español "
                                "(mismos bloques, mismos pasos, mismas preguntas)" % (gid, code))
            for path, text in leaves(g[code]):
                if not isinstance(text, str) or not text.strip():
                    problems.append("[%s/%s] cadena vacía en %s" % (gid, code, path))
                elif code != "es" and len(text) > SAME_OK_MAX_LEN:
                    es_text = dict(leaves(g["es"])).get(path)
                    if es_text == text:
                        problems.append("[%s/%s] sin traducir (igual que el español) en %s"
                                        % (gid, code, path))
            check_lengths(problems, "[%s/%s]" % (gid, code), g[code])
            if not g.get("need", {}).get(code):
                problems.append("[%s/%s] falta «need» (para qué sirve la guía, en pocas palabras)" % (gid, code))
    if problems:
        print("\n".join(problems), file=sys.stderr)
        fail("%d problemas; corrígelos y vuelve a ejecutar." % len(problems))


# ---------------------------------------------------------------- piezas de HTML

def esc(text):
    return html.escape(text, quote=True)


def plain(text):
    """Texto sin etiquetas, para los datos estructurados y las metaetiquetas."""
    return html.unescape(re.sub(r"<[^>]+>", "", text))


def resolve_links(text, code, gid, guides, src_path):
    """Sustituye {home} y {guide:id} por enlaces relativos desde la página que se genera."""
    def one(m):
        token = m.group(1)
        if token == "home":
            return rel(src_path, landing_path(code))
        if token.startswith("guide:"):
            target = token[6:]
            if target not in guides:
                fail("[%s/%s] enlace a una guía que no existe: %s" % (gid, code, target))
            return rel(src_path, guide_path(code, guides[target]["slug"][code]))
        fail("[%s/%s] marcador desconocido: {%s}" % (gid, code, token))
    out = re.sub(r"\{([a-z]+(?::[a-z0-9-]+)?)\}", one, text)
    if "{" in out or "}" in out:
        fail("[%s/%s] llave sin resolver en: %s" % (gid, code, out[:80]))
    return out


def format_date(iso, ui_lang):
    y, m, d = iso.split("-")
    return ui_lang["date"].format(d=int(d), month=ui_lang["months"][int(m) - 1], y=y)


def anchor(text, used):
    """Dirección de un apartado sacada de su título (#instalar-los-mods), sin repetir ninguna."""
    flat = unicodedata.normalize("NFKD", plain(text).replace("ß", "ss")).encode("ascii", "ignore").decode().lower()
    base = re.sub(r"[^a-z0-9]+", "-", flat).strip("-") or "apartado"
    name, n = base, 2
    while name in used:
        name, n = "%s-%d" % (base, n), n + 1
    used.append(name)
    return name


def render_blocks(blocks, ui_lang, code, gid, guides, src_path):
    """El cuerpo de la guía y su índice: [(dirección, título)] de cada apartado."""
    r = lambda t: resolve_links(t, code, gid, guides, src_path)
    out, toc, used = [], [], ["inicio", "descargas", "faqs", "demo", "menu", "land"]
    for b in blocks:
        (kind, val), = b.items()
        if kind == "h2":
            toc.append((anchor(val, used), r(val)))
            out.append('<h2 class="g-h2" id="%s">%s</h2>' % toc[-1])
        elif kind == "p":
            out.append("<p>%s</p>" % r(val))
        elif kind == "ul":
            out.append("<ul>%s</ul>" % "".join("<li>%s</li>" % r(i) for i in val))
        elif kind == "tip":
            out.append('<aside class="tip"><strong>%s</strong><p>%s</p></aside>'
                       % (esc(ui_lang["tip"]), r(val)))
        elif kind == "table":
            head = val["head"]
            rows = "".join(
                "<tr>%s</tr>" % "".join(
                    '<%s data-label="%s">%s</%s>' % ("th scope=\"row\"" if j == 0 else "td", esc(head[j]), r(c),
                                                  "th" if j == 0 else "td")
                    for j, c in enumerate(row))
                for row in val["rows"])
            out.append('<div class="tbl"><table><thead><tr>%s</tr></thead><tbody>%s</tbody></table></div>'
                       % ("".join("<th scope=\"col\">%s</th>" % esc(h) for h in head), rows))
        elif kind == "steps":
            items = "".join(
                '<li><b class="n" aria-hidden="true">%d</b><div><h3>%s</h3><p>%s</p></div></li>'
                % (i, r(s["name"]), r(s["text"])) for i, s in enumerate(val, 1))
            out.append('<ol class="steps">%s</ol>' % items)
        else:
            fail("[%s/%s] tipo de bloque desconocido: %s" % (gid, code, kind))
    return "\n".join(out), toc


def json_ld(data):
    return '<script type="application/ld+json">\n%s\n</script>' % json.dumps(data, ensure_ascii=False, indent=2)


# La misma identidad en todas las páginas: los @id son los de los datos estructurados de la portada.
PUBLISHER = {"@type": "Organization", "@id": BASE_URL + "/#organization", "name": "MC Server Launcher",
             "url": BASE_URL + "/", "logo": BASE_URL + "/assets/brand-logo.png"}
APP = {"@type": "SoftwareApplication", "@id": BASE_URL + "/#app", "name": "MC-ServerLauncher", "url": BASE_URL + "/"}
WEBSITE = {"@id": BASE_URL + "/#website"}


def breadcrumbs(code, ui_lang, last=None):
    """Portada › Guías › (la guía, si es una)."""
    steps = [(ui_lang["home"], landing_path(code)), (ui_lang["guides"], index_path(code))] + ([last] if last else [])
    return {"@context": "https://schema.org", "@type": "BreadcrumbList",
            "itemListElement": [{"@type": "ListItem", "position": i, "name": name, "item": "%s/%s" % (BASE_URL, path)}
                                for i, (name, path) in enumerate(steps, 1)]}


def structured_data(gid, g, code, ui_lang, guides, url, src_path):
    content = g[code]
    steps = [b["steps"] for b in content["blocks"] if "steps" in b]
    resolve = lambda t: plain(resolve_links(t, code, gid, guides, src_path))
    image = "%s/assets/og/%s.jpg" % (BASE_URL, code)
    author = {"@type": "Person", "name": "JuanP-G", "url": "https://github.com/JuanP-G"}
    data = [
        {
            "@context": "https://schema.org", "@type": "Article",
            "headline": content["h1"], "description": content["description"],
            "inLanguage": HREFLANG.get(code, code), "url": url, "mainEntityOfPage": url, "image": image,
            "datePublished": g["published"], "dateModified": g["modified"],
            "author": author,
            "publisher": PUBLISHER, "about": APP, "isPartOf": WEBSITE,
        },
        {
            "@context": "https://schema.org", "@type": "FAQPage", "inLanguage": HREFLANG.get(code, code),
            "mainEntity": [{"@type": "Question", "name": resolve(q["q"]),
                            "acceptedAnswer": {"@type": "Answer", "text": resolve(q["a"])}}
                           for q in content["faq"]],
        },
        breadcrumbs(code, ui_lang, (content["h1"], src_path)),
    ]
    if g.get("howto", True):
        # La guía descrita como procedimiento (HowTo) usa su último bloque de pasos, que es el de la app.
        data.insert(1, {
            "@context": "https://schema.org", "@type": "HowTo",
            "name": content["h1"], "description": content["description"], "inLanguage": HREFLANG.get(code, code),
            "totalTime": "PT%dM" % g["howto_minutes"],
            "estimatedCost": {"@type": "MonetaryAmount", "currency": "EUR", "value": "0"},
            "tool": [{"@type": "HowToTool", "name": "MC-ServerLauncher"}],
            "step": [{"@type": "HowToStep", "position": i, "name": resolve(s["name"]),
                      "text": resolve(s["text"])} for i, s in enumerate(steps[-1], 1)],
        })
    return data


# CSS propio de las guías, en assets/guide.css; va después de assets/site.css (el tema y los componentes).
GUIDE_CSS = """
/* ---------- GUIDES ---------- */
/* The front page's design with long text: the landscape with the headline, and under it, in the dark of the
   ground, the text with its contents at the side. */
.ghero{position:relative; overflow-x:clip; padding-block:clamp(40px,8vh,84px) clamp(250px,34vh,330px)}
.ghero .wrap{position:relative; z-index:1}
.ghero .land{z-index:0}
.ghero .lead{max-width:42em}
.ghero .btn{margin-top:4px}
.crumbs{display:flex; flex-wrap:wrap; gap:4px 10px; align-items:center; margin-bottom:22px; font-size:14px; color:#CBD8E8;
  text-shadow:0 1px 3px rgba(3,8,16,.9)}
.crumbs a:hover{color:var(--mc-green)}
.crumbs [aria-current]{color:#fff}
.g-title{max-width:20em; margin:0 0 20px; font-family:var(--f-mc); font-weight:400; font-size:24px; line-height:1.3;
  text-shadow:3px 3px 0 var(--mc-shadow),0 2px 24px rgba(3,8,16,.6); -webkit-font-smoothing:none; text-wrap:balance}
.g-meta{margin:18px 0 26px; color:#CBD8E8; font-size:14px; text-shadow:0 1px 3px rgba(3,8,16,.9)}

/* ---------- CONTENTS AND TEXT ---------- */
.gbody{display:grid; gap:30px}
.isl.deep .guide-body{padding-top:0; padding-bottom:56px}
.toc{align-self:start; padding:18px 20px; background:var(--panel); box-shadow:var(--bevel)}
.toc b{display:block; margin-bottom:8px; font:600 14px/1.4 var(--f-body); color:#fff}
.toc ol{list-style:none; margin:0; padding:0}
.toc a{display:block; padding:7px 0 7px 13px; border-left:3px solid var(--line); font-size:14.5px; line-height:1.4; color:var(--soft)}
.toc a:hover{color:#fff}
.toc a.here{border-color:var(--mc-green); color:#fff}
.prose{max-width:760px; text-align:left}
.prose p,.prose li{color:#C9D3DE; font-size:17px; line-height:1.72}
.prose p{margin:0 0 16px}
.prose a{color:var(--mc-green); text-decoration:underline; text-underline-offset:3px}
.prose a:hover{color:#fff}
.prose strong{color:#fff}
.prose code{padding:2px 6px; font-size:.92em; background:#1D2430}
.prose ul{margin:0 0 18px; padding-left:22px}
.prose ul ::marker{color:var(--mc-green)}
.prose li{margin-bottom:8px}
.g-h2{margin:58px 0 16px; scroll-margin-top:calc(var(--nav-h) + 28px); font-family:var(--f-mc); font-weight:400; font-size:24px;
  line-height:1.3; text-shadow:3px 3px 0 var(--mc-shadow); -webkit-font-smoothing:none; text-wrap:balance}
.prose>.g-h2:first-child{margin-top:0}

/* The number of each step sits in a slot, like the count of a stack. */
.prose .steps{list-style:none; margin:8px 0 28px; padding:0; display:grid; gap:18px}
.steps li{display:grid; grid-template-columns:auto minmax(0,1fr); gap:16px; margin:0}
.steps .n{display:grid; place-items:center; width:44px; height:44px; margin-top:2px; font-family:var(--f-mc); font-weight:400; font-size:24px;
  -webkit-font-smoothing:none; color:var(--mc-green); background:#0C1017; box-shadow:inset 2px 2px 0 #000,inset -2px -2px 0 rgba(255,255,255,.18)}
.steps h3{margin:0 0 6px; font-size:18px; font-weight:700; line-height:1.35; color:#fff}
.steps p{margin:0}

.tip{margin:22px 0; padding:18px 22px; background:var(--panel); box-shadow:inset 4px 0 0 var(--mc-green),0 0 0 2px #000}
.tip strong{display:block; margin-bottom:4px; font:600 15px/1.4 var(--f-body)}
.tip p{margin:0; font-size:16px; line-height:1.6}

.tbl{margin:8px 0 24px; padding:4px 10px; overflow-x:auto; background:var(--panel); box-shadow:var(--bevel)}
.tbl table{width:100%; border-collapse:collapse; font-size:15px; line-height:1.55}
.tbl th,.tbl td{padding:10px 12px; text-align:left; vertical-align:top; color:#C9D3DE; border-bottom:1px solid var(--line)}
.tbl thead th{color:#fff; font-weight:700; border-bottom:2px solid var(--line)}
.tbl tbody th{color:#fff; font-weight:700; white-space:nowrap}
.tbl tbody th:has(code){width:36%; white-space:normal}
.tbl code{white-space:normal; overflow-wrap:anywhere}
.tbl tbody tr:last-child>*{border-bottom:0}

/* ---------- ALL THE GUIDES ---------- */
/* The list of the front page with room for what each one solves, how long it takes and when it was checked. */
.sh .lead+.lead{margin-top:16px}
.gl.all a{grid-template-columns:64px minmax(0,1fr) auto; gap:22px; padding-block:26px}
.gl.all a>img{width:64px; height:64px; padding:10px}
.gl.all a>img.iso{padding:8px}
.gl.all .need{display:block; margin-bottom:5px; font-size:14px; font-weight:600; line-height:1.4; color:var(--mc-green)}
.gl.all h3{font-size:20px; line-height:1.35}
.gl.all small{margin-top:6px; font-size:16px; line-height:1.55}
.gl.all .when{display:block; margin-top:10px; font-size:14px; line-height:1.4; color:#9FB0C3}

/* ---------- SIZES ---------- */
@media (min-width:700px){ .g-title{font-size:32px} }
@media (min-width:1300px) and (min-height:820px){ .g-title{font-size:40px} }
@media (min-width:1000px){
  .gbody{grid-template-columns:270px minmax(0,1fr); gap:clamp(48px,6vw,96px)}
  .toc{position:sticky; top:calc(var(--nav-h) + 32px)}
}
/* On a phone every row of a table is a card with the name of the column before each value. */
@media (max-width:640px){
  .ghero{padding-bottom:250px}
  .steps li{grid-template-columns:1fr; gap:10px}
  .prose p,.prose li{font-size:16px}
  .tbl{overflow:visible; padding:0; background:none; box-shadow:none}
  .tbl table,.tbl tbody,.tbl tr,.tbl th,.tbl td{display:block}
  .tbl thead{position:absolute; left:-9999px}
  .tbl tr{margin-bottom:14px; padding:10px 0; background:var(--panel); box-shadow:var(--bevel)}
  .tbl th,.tbl td{border:0; padding:5px 14px; white-space:normal}
  .tbl td::before{content:attr(data-label); display:block; color:#9FB4CC; font-size:12px; letter-spacing:.04em; text-transform:uppercase}
  .tbl tbody th,.tbl tbody th:has(code){width:auto; font-size:17px; padding-top:8px}
  .gl.all a{grid-template-columns:48px minmax(0,1fr); gap:14px; align-items:start}
  .gl.all a>img{width:48px; height:48px; padding:7px}
  .gl.all a>img.iso{padding:5px}
  .gl.all a>i{display:none}
  .gl.all h3{font-size:18px}
  .gl.all small{font-size:15px}
}
"""


def cut_chrome(landing):
    """Recorta de la landing ya traducida las piezas que comparte con las guías."""
    def between(start, end, what, include_end=False):
        i = landing.find(start)
        j = landing.find(end, i + len(start)) if i >= 0 else -1
        if i < 0 or j < 0:
            fail("no se encontró %s en la landing: ¿ha cambiado su estructura?" % what)
        return landing[i:j + (len(end) if include_end else 0)]

    def stylesheet_link():
        m = re.search(r'<link rel="stylesheet" href="[^"]*assets/site\.css[^"]*">', landing)
        if m is None:
            fail("no se encontró el enlace a la hoja de estilos en la landing: ¿ha cambiado su estructura?")
        return m.group(0)

    ask = re.search(r'<a class="btn btn-discord"[^>]*>.*?</a>', landing, re.S)
    if ask is None:
        fail("no se encontró el botón de Discord de las dudas en la landing: ¿ha cambiado su estructura?")

    return {
        "ask": ask.group(0),
        "css": stylesheet_link(),
        "noscript": between("<noscript>", "</noscript>", "el bloque noscript", True),
        "top": between("<body>", "<main>", "la cabecera")[len("<body>"):],
        "downloads": between('<section id="descargas">', "</section>", "la sección de descargas", True),
        # El titular de las dudas con su invitación a preguntar; las preguntas son las de cada guía.
        "faq_head": re.search(r'<section id="faqs">.*?(<div class="sh">.*?</div>)', landing, re.S).group(1),
        "tail": landing[landing.index("<footer>"):],
    }


def fix_assets(text, up):
    return re.sub(r'"(?:\.\./)?assets/', '"%sassets/' % up, text)


def from_page(text, code, path, present, lang_target):
    """Un trozo de la landing (la barra, el pie), con sus enlaces vistos desde otra página.

    Las secciones que la página también tiene (`present`) se quedan en ella y las demás llevan a la
    landing; los enlaces a otras páginas se recalculan desde aquí; el selector de idioma lleva a esta misma
    página en cada idioma (`lang_target`: idioma -> ruta). Lo que pide la simulación se quita: solo está
    en la landing."""
    home = rel(path, landing_path(code))

    def one(m):
        before, href, rest = m.groups()
        lang = re.search(r'hreflang="(\w+)', rest)
        if lang:
            href = rel(path, lang_target(lang.group(1).lower()))
        elif href == "#inicio":
            href = home
        elif href.startswith("#"):
            href = href if href[1:] in present else home + href
        elif not re.match(r"https?:", href):
            href = rel(path, landing_path(code) + href)
        return '<a%shref="%s"%s>' % (before, href, rest)

    text = re.sub(r'<a( (?:[^>]*? )?)href="([^"]*)"([^>]*)>', one, text)
    return re.sub(r' data-demo(?:-css|-js)?="[^"]*"', "", text)


def localized_downloads(downloads, gid):
    """La sección de descargas, contando los clics como de esta guía."""
    return re.sub(r'data-goatcounter-click="(descarga[\w-]+|historial-releases)"',
                  r'data-goatcounter-click="guia-%s-\1"' % gid, downloads)


def alternates(path_of):
    """Las versiones de una página en cada idioma (`path_of`: idioma -> ruta), ella incluida."""
    lines = ['<link rel="alternate" hreflang="%s" href="%s/%s">' % (HREFLANG.get(c, c), BASE_URL, path_of(c)) for c in LANGS]
    lines.append('<link rel="alternate" hreflang="x-default" href="%s/%s">' % (BASE_URL, path_of("es")))
    return "\n".join(lines)


def page_head(code, path, path_of, content, source, data, css, article=None):
    """Desde el doctype hasta las hojas de estilo. `article`: fechas de publicación y revisión, si es una guía."""
    times = ('<meta property="article:published_time" content="%s">\n'
             '<meta property="article:modified_time" content="%s">\n' % article) if article else ""
    return """<!doctype html>
<html lang="%(lang)s">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
<!-- Página generada por web/_i18n/guides.py a partir de web/_i18n/guides/%(source)s.
     No se edita a mano: se cambia la fuente y se vuelve a ejecutar python web/_i18n/build.py. -->
<title>%(title)s</title>
<meta name="description" content="%(desc)s">
<link rel="canonical" href="%(url)s">
%(alternates)s
<meta name="theme-color" content="#070B14">
<meta name="robots" content="index, follow, max-image-preview:large">
<link rel="icon" href="%(up)sassets/icons/favicon-32.png" type="image/png" sizes="32x32">
<link rel="icon" href="%(up)sassets/icons/icon-192.png" type="image/png" sizes="192x192">
<link rel="apple-touch-icon" href="%(up)sassets/icons/apple-touch-icon.png">
<link rel="manifest" href="%(up)sassets/%(manifest)s">
<meta name="author" content="JuanP-G">

<meta property="og:type" content="%(type)s">
<meta property="og:locale" content="%(locale)s">
<meta property="og:site_name" content="MC-ServerLauncher">
<meta property="og:title" content="%(h1)s">
<meta property="og:description" content="%(desc)s">
<meta property="og:url" content="%(url)s">
<meta property="og:image" content="%(og)s">
<meta property="og:image:type" content="image/jpeg">
<meta property="og:image:width" content="1200">
<meta property="og:image:height" content="630">
%(times)s<meta name="twitter:card" content="summary_large_image">
<meta name="twitter:title" content="%(h1)s">
<meta name="twitter:description" content="%(desc)s">
<meta name="twitter:image" content="%(og)s">

<link rel="preload" as="font" type="font/woff2" href="%(up)sassets/fonts/inter-latin.woff2" crossorigin>
<link rel="preload" as="font" type="font/woff" href="%(up)sassets/mc/minecraft.woff" crossorigin>

%(ld)s

%(css)s
<link rel="stylesheet" href="%(up)sassets/guide.css">
""" % {"lang": HREFLANG.get(code, code), "source": source, "title": esc(content["title"]),
       "desc": esc(content["description"]), "url": "%s/%s" % (BASE_URL, path), "alternates": alternates(path_of),
       "up": up_prefix(path), "manifest": manifest_name(code), "type": "article" if article else "website",
       "locale": LOCALES[code], "h1": esc(content["h1"]), "og": "%s/assets/og/%s.jpg" % (BASE_URL, code),
       "times": times, "ld": "\n".join(json_ld(d) for d in data), "css": fix_assets(css, up_prefix(path))}


def crumbs_nav(code, ui_lang, path, current, middle=True):
    """La ruta de navegación que se ve: la misma que declaran los datos estructurados."""
    link = '\n        <a href="%s">%s</a><span aria-hidden="true">›</span>'
    out = link % (rel(path, landing_path(code)), esc(ui_lang["home"]))
    if middle:
        out += link % (rel(path, index_path(code)), esc(ui_lang["guides"]))
    return ('<nav class="crumbs" aria-label="%s">%s\n        <span aria-current="page">%s</span>\n      </nav>'
            % (esc(ui_lang["crumbs"]), out, esc(current)))


def icon(g, up):
    iso = ' class="iso"' if g["icon"].startswith("iso_") else ""
    return ('<img%s src="%sassets/mc/%s" alt="" width="48" height="48" loading="lazy">'
            % (iso, up, g["icon"].replace(".png", ".webp")))


def guide_header(gid, g, code, ui_lang, guides, path):
    """Ruta de navegación, titular, entradilla, fecha y botón, sobre el paisaje."""
    content = g[code]
    r = lambda t: resolve_links(t, code, gid, guides, path)
    meta = "%s · %s" % (ui_lang["updated"].format(date=format_date(g["modified"], ui_lang)),
                        ui_lang["read"].format(n=g["minutes"]))
    cta_attrs = 'data-goatcounter-click="guia-%s-cta" data-goatcounter-title="Guía %s: descargar"' % (gid, gid)
    return """
  <section class="ghero">
    <div class="wrap">
      %s
      <h1 class="g-title">%s</h1>
      <p class="lead">%s</p>
      <p class="g-meta">%s</p>
      <a class="btn btn-primary btn-lg" %s href="#descargas">%s</a>
    </div>
    <div class="land" id="land" aria-hidden="true"></div>
  </section>
""" % (crumbs_nav(code, ui_lang, path, content["crumb"]), r(content["h1"]), r(content["lead"]), esc(meta), cta_attrs,
       esc(content["cta"]))


def guide_text(gid, g, code, ui_lang, guides, path):
    """El texto, con su índice al lado."""
    body, toc = render_blocks(g[code]["blocks"], ui_lang, code, gid, guides, path)
    entries = "\n".join('          <li><a href="#%s">%s</a></li>' % (name, plain(title)) for name, title in toc)
    return """
    <section class="guide-body">
      <div class="wrap gbody">
        <nav class="toc" aria-label="%s">
          <b>%s</b>
          <ol>
%s
          </ol>
        </nav>
        <div class="prose">
%s
        </div>
      </div>
    </section>
""" % (esc(ui_lang["toc"]), esc(ui_lang["toc"]), entries, body)


def faq_section(gid, content, code, guides, path, chrome):
    r = lambda t: resolve_links(t, code, gid, guides, path)
    faq = "\n".join(
        '          <details><summary>%s</summary><p>%s</p></details>' % (r(q["q"]), r(q["a"]))
        for q in content["faq"])
    return """
    <section id="faqs">
      <div class="wrap split2">
        %s
        <div class="ql">
%s
        </div>
      </div>
    </section>
""" % (chrome["faq_head"].replace('click="dudas-discord"', 'click="guia-%s-dudas-discord"' % gid), faq)


def more_section(gid, code, ui_lang, guides, path):
    """Otras guías: enlaces entre guías, que es lo que hace de ellas una red y no páginas sueltas."""
    rows = "\n".join(
        '          <a data-goatcounter-click="guia-%s-mas-%s" data-goatcounter-title="Guía %s: más %s" href="%s">'
        '%s<div><h3>%s</h3><small>%s</small></div><i aria-hidden="true">→</i></a>'
        % (gid, oid, gid, oid, rel(path, guide_path(code, og["slug"][code])), icon(og, up_prefix(path)),
           esc(og[code]["card_title"]), esc(og[code]["card_desc"]))
        for oid, og in guides.items() if oid != gid)
    return """
    <section class="gmore">
      <div class="wrap split2">
        <div class="sh">
          <h2 class="h2 build">%s</h2>
          <p class="lead">%s</p>
          <a class="btn" data-goatcounter-click="guia-%s-todas" data-goatcounter-title="Guía %s: todas las guías" href="%s">%s</a>
        </div>
        <div class="gl">
%s
        </div>
      </div>
    </section>
""" % (esc(ui_lang["more_title"]), esc(ui_lang["more_lead"]), gid, gid, rel(path, index_path(code)),
       esc(ui_lang["see_all"]), rows)


def assemble(head, code, path, chrome, present, lang_target, main):
    """Una página completa: cabecera propia, y la barra y el pie de la landing."""
    up = up_prefix(path)
    piece = lambda text: fix_assets(from_page(text, code, path, present, lang_target), up)
    return (head + chrome["noscript"] + "\n\n</head>\n<body>\n" + piece(chrome["top"]) + main + "\n\n" + piece(chrome["tail"]))


ISLE = '\n  <div class="isl deep">\n    <canvas class="ground" aria-hidden="true"></canvas>\n%s\n  </div>\n'


def build_page(gid, g, code, ui, guides, chrome):
    ui_lang, content = ui[code], g[code]
    path_of = lambda c: guide_path(c, g["slug"][c])
    path = path_of(code)
    data = structured_data(gid, g, code, ui_lang, guides, "%s/%s" % (BASE_URL, path), path)
    head = page_head(code, path, path_of, content, gid + ".json", data, chrome["css"], (g["published"], g["modified"]))
    main = ('<main id="inicio">\n<article>' + guide_header(gid, g, code, ui_lang, guides, path)
            + ISLE % (guide_text(gid, g, code, ui_lang, guides, path)
                      + faq_section(gid, content, code, guides, path, chrome)
                      + more_section(gid, code, ui_lang, guides, path)).strip("\n")
            + "</article>\n\n  " + fix_assets(localized_downloads(chrome["downloads"], gid), up_prefix(path)) + "\n</main>")
    return path, assemble(head, code, path, chrome, {"descargas", "faqs"}, path_of, main)


def build_index(code, ui, guides, chrome):
    """La página que reúne todas las guías de un idioma: qué resuelve cada una y por cuál empezar."""
    ui_lang, content = ui[code], ui[code]["index"]
    path = index_path(code)
    url = "%s/%s" % (BASE_URL, path)
    data = [{
        "@context": "https://schema.org", "@type": "CollectionPage",
        "name": content["h1"], "description": content["description"], "inLanguage": HREFLANG.get(code, code),
        "url": url, "isPartOf": WEBSITE, "about": APP, "publisher": PUBLISHER,
        "dateModified": max(g["modified"] for g in guides.values()),
        "mainEntity": {"@type": "ItemList", "itemListElement": [
            {"@type": "ListItem", "position": i, "name": g[code]["h1"],
             "url": "%s/%s" % (BASE_URL, guide_path(code, g["slug"][code]))}
            for i, g in enumerate(guides.values(), 1)]},
    }, breadcrumbs(code, ui_lang)]
    rows = "\n".join(
        '          <a data-goatcounter-click="guias-%s" data-goatcounter-title="Todas las guías: %s" href="%s">'
        '%s<div><span class="need">%s</span><h3>%s</h3><small>%s</small><span class="when">%s · %s</span></div>'
        '<i aria-hidden="true">→</i></a>'
        % (gid, gid, rel(path, guide_path(code, g["slug"][code])), icon(g, up_prefix(path)), esc(g["need"][code]),
           esc(g[code]["card_title"]), esc(g[code]["card_desc"]), esc(ui_lang["read"].format(n=g["minutes"])),
           esc(ui_lang["updated"].format(date=format_date(g["modified"], ui_lang))))
        for gid, g in guides.items())
    ask = re.sub(r"(</svg>)[^<]*(</a>)", lambda m: m.group(1) + esc(content["ask"]) + m.group(2),
                 chrome["ask"].replace('click="dudas-discord"', 'click="guias-discord"').replace("Dudas: Discord", "Todas las guías: Discord"))
    main = """<main id="inicio">

  <section class="ghero">
    <div class="wrap">
      %s
      <h1 class="g-title">%s</h1>
      <p class="lead">%s</p>
    </div>
    <div class="land" id="land" aria-hidden="true"></div>
  </section>
""" % (crumbs_nav(code, ui_lang, path, ui_lang["guides"], middle=False), esc(content["h1"]), esc(content["lead"]))
    main += ISLE % ("""
    <section id="guias">
      <div class="wrap split2">
        <div class="sh">
          <h2 class="h2 build">%s</h2>
          <p class="lead">%s</p>
          <p class="lead">%s</p>
          %s
        </div>
        <div class="gl all">
%s
        </div>
      </div>
    </section>""" % (esc(content["pick"]), esc(content["pick_lead"]), esc(content["help"]), ask, rows)).strip("\n")
    main += "\n  " + fix_assets(localized_downloads(chrome["downloads"], "todas"), up_prefix(path)) + "\n</main>"
    head = page_head(code, path, index_path, content, "_ui.json", data, chrome["css"])
    return path, assemble(head, code, path, chrome, {"descargas", "guias"}, index_path, main)


# ---------------------------------------------------------------- sitemap, landing, IndexNow

def all_urls():
    """Todas las direcciones de las guías, para IndexNow y el sitemap."""
    _, guides = load()
    return (["%s/%s" % (BASE_URL, index_path(c)) for c in LANGS]
            + ["%s/%s" % (BASE_URL, guide_path(c, g["slug"][c])) for g in guides.values() for c in LANGS])


def sitemap_block(guides):
    """La página de todas las guías y cada guía, en los cinco idiomas."""
    entries = []

    def add(path_of, modified, main, other):
        alts = "\n".join(
            '    <xhtml:link rel="alternate" hreflang="%s" href="%s/%s"/>' % (HREFLANG.get(c, c), BASE_URL, path_of(c))
            for c in LANGS)
        alts += '\n    <xhtml:link rel="alternate" hreflang="x-default" href="%s/%s"/>' % (BASE_URL, path_of("es"))
        for c in LANGS:
            entries.append("""  <url>
    <loc>%s/%s</loc>
    <lastmod>%s</lastmod>
    <changefreq>monthly</changefreq>
    <priority>%s</priority>
%s
  </url>""" % (BASE_URL, path_of(c), modified, main if c == "es" else other, alts))

    add(index_path, max(g["modified"] for g in guides.values()), "0.8", "0.7")
    for g in guides.values():
        add(lambda c, g=g: guide_path(c, g["slug"][c]), g["modified"], "0.8", "0.7")
    return "\n\n".join(entries)


def write_sitemap(guides):
    text = SITEMAP.read_text(encoding="utf-8")
    pattern = re.compile(r"(<!-- guides:start[^>]*-->).*?(\n[ \t]*<!-- guides:end -->)", re.S)
    if not pattern.search(text):
        fail("faltan los marcadores guides:start / guides:end en sitemap.xml")
    SITEMAP.write_text(pattern.sub(lambda m: m.group(1) + "\n\n" + sitemap_block(guides) + "\n" + m.group(2),
                                   text, 1), encoding="utf-8")


LLMS = ROOT / "llms.txt"
REPO_URL = "https://github.com/JuanP-G/MC-ServerLauncher"
LANG_NAMES = {"es": "Spanish", "en": "English", "de": "German", "fr": "French", "pt": "Brazilian Portuguese"}


def llms_text(guides):
    """web/llms.txt (formato de llmstxt.org): qué es la app, en inglés, para los asistentes de IA.

    Sale de la portada inglesa ya generada (funciones y preguntas frecuentes) y de las
    guías, así que no hay un segundo texto que mantener: cambia solo cuando cambian ellas."""
    landing = landing_file("en").read_text(encoding="utf-8")

    def section(sid):
        m = re.search(r'<section id="%s"[^>]*>(.*?)</section>' % sid, landing, re.S)
        if not m:
            fail("llms.txt: falta la sección #%s en la portada inglesa" % sid)
        return m.group(1)

    features = re.findall(r'<h4>(.*?)</h4>\s*<p>(.*?)</p>', section("caracteristicas"))
    faq = re.findall(r'<summary>(.*?)</summary>\s*<p>(.*?)</p>', section("faqs"))
    if len(features) < 12 or len(faq) < 5:
        fail("llms.txt: no se encuentran las funciones o las preguntas de la portada inglesa")
    what_is = next((a for q, a in faq if q.startswith("What is")), None)
    if what_is is None:
        fail("llms.txt: falta la pregunta «What is MC Server Launcher?» en la portada inglesa")

    out = ["# MC Server Launcher", "", "> " + plain(what_is), ""]
    out += ["Desktop app for Windows, Linux and macOS, in English, Spanish, Portuguese, French and German. "
            "Free and open source under the MIT licence. The website below is the official one.", ""]
    out += ["## Main pages", ""]
    for code in LANGS:
        out.append("- [Website in %s](%s/%s): what the app does, downloads and FAQ"
                   % (LANG_NAMES[code], BASE_URL, landing_path(code)))
    out += ["- [Downloads](%s/releases/latest): Windows installer (also `winget install JuanP-G.MC-ServerLauncher`), "
            "Linux AppImage and macOS DMG" % REPO_URL,
            "- [Source code](%s): GitHub repository, issues and release notes" % REPO_URL,
            "- [Documentation](https://juanp-g.github.io/MC-ServerLauncher/docs/): user guide, architecture and API",
            ""]
    out += ["## Guides", "",
            "- [All the guides](%s/%s): what each one solves" % (BASE_URL, index_path("en"))]
    for gid, g in guides.items():
        out.append("- [%s](%s/%s): %s" % (plain(g["en"]["card_title"]), BASE_URL, guide_path("en", g["slug"]["en"]),
                                           plain(g["en"]["description"])))
        out.append("  Also in: " + ", ".join("[%s](%s/%s)" % (LANG_NAMES[c], BASE_URL, guide_path(c, g["slug"][c]))
                                            for c in LANGS if c != "en"))
    out += ["", "## Features", ""]
    out += ["- %s: %s" % (plain(t), plain(d)) for t, d in features]
    out += ["", "## FAQ", ""]
    for q, a in faq:
        out += ["### " + plain(q), "", plain(a), ""]
    return "\n".join(out).rstrip("\n") + "\n"


def landing_strings(code):
    """Textos de las guías en la landing: (español -> idioma), para build.py."""
    ui, guides = load()
    out = {ui["es"][k]: ui[code][k] for k in ("see_all", "all")}
    for g in guides.values():
        out[g["es"]["card_title"]] = g[code]["card_title"]
        out[g["es"]["card_desc"]] = g[code]["card_desc"]
    return out


def landing_hrefs(code):
    """Enlaces de la landing española a cada guía -> el mismo enlace en la landing de `code`."""
    _, guides = load()
    pairs = [(index_path("es"), index_path(code))]
    pairs += [(guide_path("es", g["slug"]["es"]), guide_path(code, g["slug"][code])) for g in guides.values()]
    return {'href="%s"' % es: 'href="%s"' % rel(landing_path(code), local) for es, local in pairs}


# ---------------------------------------------------------------- principal

def landing_file(code):
    return ROOT / "index.html" if code == "es" else ROOT / code / "index.html"


def main():
    ui, guides = load()
    validate(ui, guides)

    # Se escribe aquí y no a mano: vive en este archivo, junto a las plantillas que usan sus clases.
    (ROOT / "assets" / "guide.css").write_text(
        "/* Estilos propios de las guías. Lo genera web/_i18n/guides.py (GUIDE_CSS): no se edita aquí. */\n"
        + GUIDE_CSS.lstrip("\n"), encoding="utf-8", newline="\n")

    chromes = {}
    for code in LANGS:
        f = landing_file(code)
        if not f.exists():
            fail("falta %s: ejecuta primero python web/_i18n/build.py" % f)
        chromes[code] = cut_chrome(f.read_text(encoding="utf-8"))

    pages = []
    for gid, g in guides.items():
        for code in LANGS:
            pages.append((gid, code) + build_page(gid, g, code, ui, guides, chromes[code]))

    pages += [("todas", code) + build_index(code, ui, guides, chromes[code]) for code in LANGS]

    # Comprobación final de cada página antes de escribir ninguna.
    for gid, code, path, page in pages:
        cta = "guias-discord" if gid == "todas" else "guia-%s-cta" % gid
        for needle in ('<link rel="canonical"', 'hreflang="x-default"', 'data-goatcounter-click="%s"' % cta,
                       'data-goatcounter-click="guia-%s-descarga-win"' % gid, 'application/ld+json',
                       '<meta name="description"'):
            if needle not in page:
                fail("[%s/%s] la página generada no contiene %s" % (gid, code, needle))
        for i, block in enumerate(re.findall(r'<script type="application/ld\+json">(.*?)</script>', page, re.S), 1):
            json.loads(block)
        if page.count("<h1") != 1:
            fail("[%s/%s] debe haber exactamente un h1" % (gid, code))
        if re.search(r"\{(home|guide:[a-z0-9-]+)\}", page):
            fail("[%s/%s] queda un marcador sin resolver" % (gid, code))

    for gid, code, path, page in pages:
        target = ROOT / path / "index.html"
        target.parent.mkdir(parents=True, exist_ok=True)
        target.write_text(page, encoding="utf-8")
        print("guía %-11s %s -> %sindex.html" % (gid, code, path))
    write_sitemap(guides)
    print("sitemap.xml actualizado con %d páginas de guías" % len(pages))
    LLMS.write_text(llms_text(guides), encoding="utf-8", newline="\n")
    print("llms.txt actualizado")


if __name__ == "__main__":
    main()
