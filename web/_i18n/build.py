#!/usr/bin/env python3
"""
Genera las versiones traducidas de la landing a partir de web/index.html (español),
que es la única fuente de verdad: se edita ese archivo y este script propaga.

    python web/_i18n/build.py

Salida: web/en/index.html, web/de/index.html, web/fr/index.html, web/pt/index.html
y, a continuación, las guías (web/_i18n/guides.py): web/guias/... y web/<xx>/guides/...

Por qué una URL por idioma y no un selector con JavaScript: los buscadores indexan
el HTML que reciben, así que un cambio de textos en cliente les dejaría una sola
versión. Con una URL por idioma más las etiquetas hreflang, cada versión se indexa
por separado y Google sirve la que corresponde a cada usuario.

El script falla si alguna cadena del diccionario ya no existe en el HTML (señal de
que se cambió el español y se olvidó actualizar la traducción), si alguna cadena del
diccionario sobrevive sin traducir en la salida o si un texto que se ve (o que lee un lector de
pantalla) es igual que en español y no está en SAME_TEXT: así, uno nuevo que se añada al HTML no puede
publicarse sin traducir. El CI regenera las páginas y falla si lo generado no coincide con lo publicado.
"""

import datetime
import hashlib
from html import escape
from html.parser import HTMLParser
import json
import pathlib
import re
import sys

import guides      # hermano de este script: genera las guías a partir de la landing ya traducida

BASE_URL = "https://mc-server-launcher.vercel.app"

ROOT = pathlib.Path(__file__).resolve().parent.parent      # web/
SOURCE = ROOT / "index.html"
STRINGS = pathlib.Path(__file__).resolve().parent / "strings.json"
RELEASES = pathlib.Path(__file__).resolve().parent / "releases.json"
LANDING_DATES = pathlib.Path(__file__).resolve().parent / "landing.json"

SPANISH = {"lang": "es", "locale": "es_ES", "label": "Español"}


def hreflang_for(code):
    """Etiqueta hreflang de un idioma: la URL de portugués sigue siendo /pt/, pero es portugués de Brasil."""
    return guides.HREFLANG.get(code, code)


def write_manifests(data, problems):
    """Un manifiesto web por idioma, derivado del español (assets/site.webmanifest, escrito a mano).

    Solo cambian la descripción (de strings.json, "manifest_description"), el idioma y la página
    de inicio: abrir la app instalada desde una página inglesa vuelve a /en/ y no a la española.
    Los iconos y los colores son los del original.
    """
    base = json.loads((ROOT / "assets" / "site.webmanifest").read_text(encoding="utf-8"))
    for code, meta in data.items():
        if code.startswith("_"):
            continue
        description = meta.get("manifest_description")
        if not description:
            problems.append("[%s] strings.json no tiene manifest_description" % code)
            continue
        manifest = dict(base)
        manifest["description"] = description
        manifest["lang"] = hreflang_for(code)
        manifest["start_url"] = "../%s/" % code
        target = ROOT / "assets" / guides.manifest_name(code)
        target.write_text(json.dumps(manifest, indent=2, ensure_ascii=False) + "\n", encoding="utf-8")
        print("%s -> assets/%s" % (code, target.name))


def hreflang_block(languages):
    """Bloque de alternativas que debe ir en TODAS las versiones, la española incluida."""
    lines = ['<link rel="alternate" hreflang="es" href="%s/">' % BASE_URL]
    for code in languages:
        lines.append('<link rel="alternate" hreflang="%s" href="%s/%s/">' % (hreflang_for(code), BASE_URL, code))
    # x-default: la que se sirve a quien no encaje en ningún idioma. Es la inglesa, no la española.
    lines.append('<link rel="alternate" hreflang="x-default" href="%s/en/">' % BASE_URL)
    return "\n".join(lines)


def rewrite_language_links(html, active):
    """Ajusta el selector de idioma: rutas relativas al subdirectorio y marca el activo.

    Casa cada enlace por su atributo hreflang y no por el texto exacto de la etiqueta: los
    enlaces llevan además atributos de analítica (data-goatcounter-*), y una sustitución de
    texto fijo dejaba sin reescribir las rutas de las versiones traducidas (/en/fr/).
    """
    # Desde /xx/ hay que subir un nivel para llegar a la raíz y a los demás idiomas.
    up = "" if active == "es" else "../"

    def fix(m):
        tag = m.group(3)                 # "pt-BR": el idioma de la ruta es la parte anterior al guion
        code = tag.split("-")[0].lower()
        href = up + ("" if code == "es" else code + "/") or "./"
        rest = m.group(2).replace(' class="on"', "")
        if code == active:
            rest = ' class="on"' + rest
        return '<a href="%s"%s hreflang="%s"' % (href, rest, tag)

    return re.sub(r'<a href="([^"]*)"([^>]*?) hreflang="([\w-]+)"', fix, html)


# Los textos que son iguales en español y en otro idioma porque son nombres propios o cifras.
SAME_TEXT = {
    "*": {"MC Server Launcher", "MC-ServerLauncher", "Minecraft", "Windows", "Linux", "macOS",
          "Windows · Linux · macOS", "AppImage · x86_64", "Discord", "GitHub", "YouTube",
          "Vanilla", "Paper", "Purpur", "Fabric", "Forge", "NeoForge", "Pumpkin", "Horizon",
          "Alex", "Kai", "Steve", "survival-friends.gl.joinmc.link", "0 GB", "1 GB", "2,1 GB", "4,2 GB",
          "winget install", "JuanP-G.MC-ServerLauncher",
          "Español", "English", "Deutsch", "Français", "Português (BR)", "ES", "EN", "DE", "FR", "PT"},
    "pt": {"Idioma", "Principal", "Temporada 3", "Domingo, 12:15", "MC Server Launcher para Windows",
           "MC Server Launcher para Linux", "MC Server Launcher para macOS", "Copiar", "Copiado"},
}


class VisibleTexts(HTMLParser):
    """Todo lo que una página enseña o lee en voz alta: los textos y los atributos que llevan texto."""
    ATTRIBUTES = ("alt", "aria-label", "title", "placeholder", "data-n", "data-d", "data-version", "data-done")

    def __init__(self, html):
        super().__init__()
        self.found, self.silent = set(), False
        self.feed(html)

    def handle_starttag(self, tag, attrs):
        self.silent = tag in ("script", "style")
        self.found.update(v.strip() for k, v in attrs if v and k in self.ATTRIBUTES)

    def handle_endtag(self, tag):
        self.silent = False

    def handle_data(self, data):
        if not self.silent:
            self.found.add(data.strip())


def untranslated(spanish, html, code):
    """Los textos de la página que siguen igual que en la española sin tener por qué."""
    same = VisibleTexts(spanish).found & VisibleTexts(html).found
    allowed = SAME_TEXT["*"] | SAME_TEXT.get(code, set())
    return sorted(t for t in same - allowed if re.search(r"[^\W\d_]{2}", t))


def add_release_titles(html, code):
    """Pone en el script de la página los títulos traducidos de las versiones (releases.json).

    Solo los idiomas que GitHub no trae: el título de cada release ya lleva el español y el inglés,
    y site.js elige la mitad que toque. Va en un atributo data-, no en un script en línea.
    """
    data = json.loads(RELEASES.read_text(encoding="utf-8"))
    titles = {tag: by_lang[code] for tag, by_lang in data.items()
              if not tag.startswith("_") and code in by_lang}
    if not titles:
        return html
    marker = ' data-latest="'
    if html.count(marker) != 1:
        sys.exit("ERROR: no se encontró dónde poner los títulos de las versiones en la página")
    value = escape(json.dumps(titles, ensure_ascii=False), quote=True)
    return html.replace(marker, ' data-titles="%s"%s' % (value, marker))


def stamp_version(html):
    """La versión que dicen los datos para buscadores es la última de releases.json, que se rellena en cada release."""
    tags = [t[1:] for t in json.loads(RELEASES.read_text(encoding="utf-8")) if re.fullmatch(r"v\d+(\.\d+)+", t)]
    latest = max(tags, key=lambda t: [int(n) for n in t.split(".")])
    html, count = re.subn(r'("softwareVersion": ")[^"]*"', r'\g<1>%s"' % latest, html)
    if count != 1:
        sys.exit("ERROR: la portada tiene %d «softwareVersion» en sus datos estructurados, y debe tener una" % count)
    return html


def text_hash(html):
    """Resumen de lo que lee una persona o un buscador en la portada: título, descripción y textos visibles."""
    description = re.search(r'<meta name="description" content="([^"]*)"', html).group(1)
    texts = sorted(VisibleTexts(html).found | {description})
    return hashlib.sha256("\n".join(texts).encode("utf-8")).hexdigest()[:16]


def date_landings():
    """Pone en el sitemap la fecha del último cambio de texto de cada portada.

    landing.json guarda el resumen de cada una: si coincide, la fecha se queda como estaba (así el CI
    genera lo mismo cualquier día); si no, es la de hoy. A mano se olvidaba una y otra vez."""
    state = json.loads(LANDING_DATES.read_text(encoding="utf-8")) if LANDING_DATES.exists() else {}
    sitemap = guides.SITEMAP.read_text(encoding="utf-8")
    for code in guides.LANGS:
        path = guides.landing_path(code)
        now = text_hash((ROOT / path / "index.html").read_text(encoding="utf-8"))
        if state.get(code, {}).get("text") != now:
            state[code] = {"modified": datetime.date.today().isoformat(), "text": now}
        entry = re.compile(r"(<loc>%s</loc>\s*<lastmod>)[^<]*" % re.escape("%s/%s" % (BASE_URL, path)))
        sitemap, count = entry.subn(lambda m: m.group(1) + state[code]["modified"], sitemap)
        if count != 1:
            sys.exit("ERROR: sitemap.xml no tiene la entrada de la portada «%s»" % code)
    guides.SITEMAP.write_text(sitemap, encoding="utf-8")
    LANDING_DATES.write_text(json.dumps(state, indent=2) + "\n", encoding="utf-8")


def localize(html, code, meta, mapping):
    """Aplica el diccionario en una sola pasada y adapta rutas, idioma y direcciones."""
    # Una sola pasada con las claves más largas primero: si se sustituyera clave a clave,
    # "Descargar" rompería "Descargar AppImage", y el texto ya traducido podría volver a
    # coincidir con otra clave.
    keys = sorted(mapping, key=len, reverse=True)
    pattern = re.compile("|".join(re.escape(k) for k in keys))
    out = pattern.sub(lambda m: mapping[m.group(0)], html)

    # Las páginas viven en /xx/, así que las imágenes quedan un nivel por encima.
    out = out.replace('"assets/', '"../assets/')
    out = out.replace(', assets/', ', ../assets/')   # el resto de URLs de un srcset

    # Cada idioma tiene su manifiesto (descripción y página de inicio en ese idioma).
    out = out.replace('href="../assets/site.webmanifest"',
                      'href="../assets/%s"' % guides.manifest_name(code))

    out = out.replace('<html lang="es">', '<html lang="%s">' % meta["lang"])
    out = out.replace('content="es_ES"', 'content="%s"' % meta["locale"])
    out = out.replace('href="%s/"' % BASE_URL, 'href="%s/%s/"' % (BASE_URL, code), 1)   # canonical
    out = out.replace('content="%s/"' % BASE_URL, 'content="%s/%s/"' % (BASE_URL, code))  # og:url
    # JSON-LD: la aplicación apunta a la portada de este idioma. La organización y el sitio son uno solo
    # para todos los idiomas (los identifica su @id), así que su dirección no cambia.
    out = re.sub(r'("@type": "SoftwareApplication",(?:(?!</script>).)*?"url": ")%s/"' % re.escape(BASE_URL),
                 lambda m: '%s%s/%s/"' % (m.group(1), BASE_URL, code), out, count=1, flags=re.S)
    out = stamp_demo(add_release_titles(out, code), code)
    return rewrite_language_links(out, code)


# Política de contenido de cada página. Es una etiqueta <meta> porque GitHub Pages no deja poner
# cabeceras; frame-ancestors, report-uri y sandbox no funcionan en una etiqueta, así que aquí no
# se incluyen. Vercel sí las manda: web/vercel.json añade frame-ancestors como cabecera, y se
# suma a esta política en vez de sustituirla.
#
#   script-src   solo el propio sitio. El contador (GoatCounter) ya no se carga de gc.zgo.at: su
#                count.js (ISC, 9 KB, sin dependencias) está copiado en assets/, porque un script de
#                un tercero sin atributo integrity corre con acceso a todo el DOM y esa CDN puede
#                cambiarlo cuando quiera; con integrity, cualquier actualización suya habría roto
#                el contador sin avisar. La página tampoco lleva código en línea (todo está en
#                assets/site.js), así que no hace falta ningún hash y un script inyectado en la
#                página no se ejecuta aunque llegue a escribirse en ella.
#   connect-src  el propio sitio (las herramientas que analizan la página leen robots.txt desde ella), la
#                API de GitHub (el listado de versiones) y el contador.
#   style-src    'unsafe-inline': la página lleva estilos en línea y atributos style; los estilos no
#                ejecutan código, y quitarlos sería reescribir el diseño.
#   base-uri, form-action, object-src, default-src 'none': nada de lo que la página no usa.
CSP = ("default-src 'none'; "
       "script-src 'self'; "
       "connect-src 'self' https://api.github.com https://mc-serverlauncher.goatcounter.com; "
       "img-src 'self' data: https://mc-serverlauncher.goatcounter.com; "
       "style-src 'self' 'unsafe-inline'; "
       "font-src 'self'; "
       "manifest-src 'self'; "
       "base-uri 'none'; form-action 'none'; object-src 'none'")

# La 404 (web/404.html) no hace peticiones de red ni lleva analítica: sin GoatCounter, sin la API de
# GitHub y sin manifiesto. Es la política de arriba recortada a lo que esa página usa de verdad.
CSP_404 = ("default-src 'none'; "
           "script-src 'self'; "
           "img-src 'self' data:; "
           "style-src 'self' 'unsafe-inline'; "
           "font-src 'self'; "
           "base-uri 'none'; form-action 'none'; object-src 'none'")

CSP_TAG = re.compile(r'\n?<meta http-equiv="Content-Security-Policy"[^>]*>')


# Un <script> con código escrito dentro. El JSON-LD no es código, y los que llevan src son archivos.
# HTML no distingue mayúsculas: <SCRIPT> también cuenta (y es lo que marcaba CodeQL).
INLINE_SCRIPT = re.compile(r'<script(?![^>]*\bsrc=)(?![^>]*type="application/ld\+json")[^>]*>',
                           re.IGNORECASE)

# Los archivos que cambian con el sitio llevan en la URL un resumen de su contenido: un navegador
# o una caché intermedia que guardó la versión anterior pide la nueva en cuanto cambia.
VERSIONED_ASSETS = ("site.css", "site.js", "guide.css", "404.css", "404.js", "count.js")
VERSIONED_URL = re.compile(r'assets/(%s)(?:\?v=[0-9a-f]+)?"' % "|".join(re.escape(a) for a in VERSIONED_ASSETS))


# La simulación de la portada (assets/demo/) la carga site.js, así que sus direcciones no son enlaces de la
# página sino dos atributos de su <script>: la hoja de estilos y, en orden, los textos del idioma, los
# iconos y el programa.
DEMO_CSS = re.compile(r'data-demo-css="[^"]*"')
DEMO_JS = re.compile(r'data-demo-js="[^"]*"')


def stamp_demo(html, code):
    """Escribe en la portada de un idioma qué archivos de la simulación tiene que cargar, con su versión."""
    def stamped(name):
        data = (ROOT / "assets" / "demo" / name).read_bytes().replace(b"\r\n", b"\n")
        return "%s?v=%s" % (name, hashlib.sha256(data).hexdigest()[:10])
    scripts = " ".join(stamped(n) for n in ("data.%s.js" % code, "icons.js", "demo.js"))
    html, css = DEMO_CSS.subn('data-demo-css="%s"' % stamped("demo.css"), html)
    html, js = DEMO_JS.subn('data-demo-js="%s"' % scripts, html)
    if css != 1 or js != 1:
        sys.exit("ERROR: la portada no dice dónde está la simulación (data-demo-css, data-demo-js)")
    return html


def asset_versions():
    """Primeros 10 caracteres del sha256 de cada archivo versionado.

    Con los finales de línea normalizados a LF, que es como los guarda git: una copia de trabajo
    de Windows (core.autocrlf) los tiene en CRLF y, sin esto, daría un resumen distinto del que ya
    está en las páginas y reescribiría las 30 solo por haber ejecutado el script."""
    data = lambda name: (ROOT / "assets" / name).read_bytes().replace(b"\r\n", b"\n")
    return {name: hashlib.sha256(data(name)).hexdigest()[:10] for name in VERSIONED_ASSETS}


def stamp_assets(html, versions):
    """Pone (o actualiza) ?v=<resumen> en los enlaces a los archivos versionados."""
    return VERSIONED_URL.sub(lambda m: 'assets/%s?v=%s"' % (m.group(1), versions[m.group(1)]), html)


def apply_csp(html, versions, csp=CSP):
    """Pone (o actualiza) la política de la página y la versión de sus archivos."""
    html = CSP_TAG.sub("", html)
    if INLINE_SCRIPT.search(html):
        sys.exit("ERROR: una página lleva un <script> en línea; la política de contenido no lo permite "
                 "(ponlo en web/assets/site.js)")
    html = stamp_assets(html, versions)
    tag = '<meta http-equiv="Content-Security-Policy" content="%s">' % csp
    if '<meta charset="utf-8">' not in html:
        sys.exit("ERROR: una página no tiene <meta charset> donde poner la política de contenido")
    return html.replace('<meta charset="utf-8">', '<meta charset="utf-8">\n' + tag, 1)


def copy_flags(error_page, landing):
    """Las banderas del selector de idioma de la 404 son las de la portada, no una copia a mano."""
    flags = dict((code, svg) for svg, code in re.findall(
        r'(<svg viewBox="0 0 16 11"[^>]*>(?:(?!</svg>).)*</svg>)<b aria-hidden="true">(\w\w)</b>', landing))
    pattern = re.compile(r'(<button type="button" data-set="(\w\w)"[^>]*>)<svg.*?</svg>')
    page, count = pattern.subn(lambda m: m.group(1) + flags.get(m.group(2).upper(), ""), error_page)
    if count == 0 or count != len(flags) or "" in (flags.get(code.upper(), "")
                                                  for _, code in pattern.findall(error_page)):
        sys.exit("ERROR: las banderas de la 404 y las de la portada no se corresponden")
    return page


def apply_csp_everywhere():
    """Todas las páginas generadas, la landing española incluida; se ejecuta la última."""
    count = 0
    versions = asset_versions()
    for page in sorted(ROOT.rglob("index.html")):
        if any(part.startswith("_") for part in page.relative_to(ROOT).parts):
            continue
        page.write_text(apply_csp(page.read_text(encoding="utf-8"), versions), encoding="utf-8")
        count += 1
    # La página de error vive en la raíz y se llama 404.html (así la sirven Vercel y GitHub Pages).
    error_page = ROOT / "404.html"
    page = copy_flags(error_page.read_text(encoding="utf-8"), SOURCE.read_text(encoding="utf-8"))
    error_page.write_text(apply_csp(page, versions, CSP_404), encoding="utf-8")
    count += 1
    print("Content-Security-Policy y versión de los archivos -> %d páginas" % count)


def main():
    source = SOURCE.read_text(encoding="utf-8")
    data = json.loads(STRINGS.read_text(encoding="utf-8"))
    languages = [k for k in data if not k.startswith("_")]

    # El script reescribe su propio archivo fuente (index.html), así que tiene que poder
    # ejecutarse las veces que haga falta sin acumular cambios: primero se borran las
    # etiquetas hreflang que hubiera de una ejecución anterior y luego se ponen de nuevo.
    source = re.sub(r'\n?<link rel="alternate" hreflang="[^"]*" href="[^"]*">', "", source)

    canonical = '<link rel="canonical" href="%s/">' % BASE_URL
    if canonical not in source:
        sys.exit("ERROR: no se encontró la etiqueta canonical en index.html")
    source = source.replace(canonical, canonical + "\n" + hreflang_block(languages), 1)
    source = stamp_version(source)

    problems = []

    # Versión española: misma página, con hreflang y el selector marcado.
    spanish = stamp_demo(rewrite_language_links(source, "es"), "es")
    SOURCE.write_text(spanish, encoding="utf-8")
    print("es -> index.html")

    for code in languages:
        meta = data[code]
        # Las tarjetas de guía de la landing se traducen con los textos de las propias guías,
        # para que el título de la tarjeta y el de la guía no puedan diverger.
        mapping = dict(meta["strings"])
        mapping.update(guides.landing_strings(code))

        missing = [k for k in mapping if k not in source]
        if missing:
            problems.append("[%s] %d cadenas del diccionario ya no están en el HTML español:\n    - %s"
                            % (code, len(missing), "\n    - ".join(m[:70] for m in missing)))

        out = localize(source, code, meta, mapping)
        for es_href, local_href in guides.landing_hrefs(code).items():
            if es_href not in out:
                problems.append("[%s] la landing no enlaza a la guía %s" % (code, es_href))
            out = out.replace(es_href, local_href)

        # Comprobación de que no queda español: ninguna clave traducida puede sobrevivir.
        leftovers = [k for k, v in mapping.items() if v != k and k in out]
        if leftovers:
            problems.append("[%s] %d cadenas siguen en español en la salida:\n    - %s"
                            % (code, len(leftovers), "\n    - ".join(l[:70] for l in leftovers)))

        same = untranslated(source, out, code)
        if same:
            problems.append("[%s] %d textos están igual que en español (tradúcelos en strings.json o, si es un "
                            "nombre propio, añádelos a SAME_TEXT):\n    - %s" % (code, len(same), "\n    - ".join(same)))

        # Los datos estructurados se inyectan dentro de bloques JSON, así que una comilla
        # recta en una traducción los rompe en silencio y Google descarta el resultado
        # enriquecido. Se validan aquí para que el fallo salte en la generación.
        for i, block in enumerate(re.findall(r'<script type="application/ld\+json">(.*?)</script>',
                                             out, re.DOTALL), 1):
            try:
                json.loads(block)
            except json.JSONDecodeError as err:
                problems.append("[%s] el bloque JSON-LD nº%d no es válido: %s\n"
                                "    Suele ser una comilla recta (\") en alguna traducción; "
                                "usa comillas tipográficas." % (code, i, err))

        target = ROOT / code / "index.html"
        target.parent.mkdir(parents=True, exist_ok=True)
        target.write_text(out, encoding="utf-8")
        print("%s -> %s/index.html  (%d cadenas)" % (code, code, len(mapping)))

    write_manifests(data, problems)

    if problems:
        print("\n".join(problems), file=sys.stderr)
        sys.exit("\nLa generación ha fallado: corrige lo anterior.")
    print("\nTodas las versiones generadas y verificadas.\n")

    # Las guías cortan su estilo y su barra de la landing recién generada, así que van después.
    guides.main()
    date_landings()

    # Lo último: la política y la versión de los archivos, con las páginas ya definitivas.
    apply_csp_everywhere()


if __name__ == "__main__":
    main()
