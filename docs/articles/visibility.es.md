# Visibilidad y estadísticas

> Read this in [English](visibility.md).

Cómo se mide quién llega a la web y quién descarga la app, y dónde conviene estar para que más gente
la encuentre. La app no lleva telemetría y no se va a añadir sin que sea opcional y explícita: aquí solo se
mide la web y lo que GitHub ya publica.

## Qué se mide y con qué

| Qué | Herramienta | Qué guarda |
| --- | --- | --- |
| Visitas a la web, país, idioma, dispositivo, de dónde llegan | [GoatCounter](https://www.goatcounter.com) | Sin cookies ni banner. No guarda la IP. Gratis para proyectos sin ánimo de lucro. |
| Clics en Descargar (por sistema), GitHub, Issues, cambio de idioma | Eventos de GoatCounter (`data-goatcounter-click` en `web/index.html`) | Un contador por botón, sin datos personales. |
| Qué guía lleva a una descarga | Eventos `guia-<id>-cta`, `guia-<id>-descarga-win/linux/mac`, `guia-<id>-mas-<otra>` y `guia-<id>-landing` | Igual: un contador por botón y por guía. |
| Descargas reales de cada instalador | Contadores de GitHub Releases | Total acumulado por archivo. |
| Visitas, clones y referrers del repositorio | API de tráfico de GitHub | Solo los últimos 14 días. |

Un clic en «Descargar» no es una descarga: la persona puede cancelar en GitHub. Las **descargas reales**
salen de los contadores de las releases; los clics sirven para comparar botones y sistemas.

## Puesta en marcha (una sola vez)

1. **GoatCounter.** Crea la cuenta en goatcounter.com con el código `mc-serverlauncher` (la web ya apunta
   a `https://mc-serverlauncher.goatcounter.com`). Si ese código estuviera ocupado, elige otro y cámbialo
   en `web/index.html` (una línea con `data-goatcounter`), y ejecuta `python web/_i18n/build.py`.
   Opcional: en *Settings → Site* activa «Allow adding visitors to this site...» para tener un panel
   público; es un buen gesto de transparencia.
2. **Foto diaria de GitHub.** El workflow `stats.yml` guarda cada día descargas y estrellas en la rama
   `stats`. Para guardar también el tráfico hace falta un secreto: crea un token personal con permiso de
   escritura en este repositorio y guárdalo en *Settings → Secrets and variables → Actions* con el
   nombre `TRAFFIC_TOKEN`. La API de tráfico no acepta el token que GitHub da a los workflows.
   Para que las visitas de la web entren en la misma foto, crea un token de la API de GoatCounter
   (*Settings → API*, solo «Read statistics» y solo este sitio) y guárdalo como secreto `GOATCOUNTER_TOKEN`.
3. **Lanzarlo ya**, sin esperar a mañana: pestaña *Actions → Daily statistics snapshot → Run workflow*.

## Leer los datos

```bash
git fetch origin stats
git worktree add ../stats-data origin/stats
python tools/stats_report.py ../stats-data
```

Muestra descargas por sistema y versión, cuánto han crecido en 7 y 30 días (aparece `n/d` hasta que
haya fotos de esa antigüedad), visitas al repositorio y de dónde vienen. Los CSV (`downloads.csv`,
`checksums.csv`, `repo.csv`, `views.csv`, `clones.csv`, `referrers.csv`, `paths.csv`) se abren tal cual en una
hoja de cálculo.

`checksums.csv` separa las actualizaciones de las descargas nuevas: cuando la app se actualiza baja también la
suma de su paquete (`SHA256SUMS.txt` en Windows, `<paquete>.sha256` en Linux y macOS), y casi nadie más lo hace.
Es una estimación, porque los robots bajan un par de veces cada archivo de una versión; en macOS son la mayor
parte de la cuenta. Mira cuánto crece, no el total.

## Dónde estar para que te encuentren

- **Google Search Console**: ya verificada. Revisa *Rendimiento* para ver con qué búsquedas aparece.
- **Bing Webmaster Tools** (lo que usa Edge): entra con la misma cuenta de Google e **importa** la
  propiedad desde Search Console. `web/_i18n/ping-indexnow.py` ya avisa de los cambios a Bing por IndexNow.
- **AlternativeTo**: la ficha aún muestra capturas del diseño antiguo. Sustitúyelas por las de
  `docs/screenshots/` y actualiza la descripción con las novedades. Los cambios exigen una cuenta con
  sesión iniciada (*Suggest changes*), así que no se pueden automatizar.
- **Gestores de paquetes**: poder instalar con `winget install` es descubrimiento gratis y de confianza. La app
  está ahí desde la 1.24.1 como `JuanP-G.MC-ServerLauncher`; el README y la web dan el comando. Hay que volver a
  mandar cada versión, o winget seguirá ofreciendo la anterior: paso 9 de *Sacar una versión nueva* en
  [Contribuir](contributing.es.md). Scoop y Chocolatey funcionan de forma parecida y siguen pendientes.
- **Listados con tráfico propio**: Softpedia, MajorGeeks, SourceForge, Flathub (para el AppImage).
- **Comunidades**: r/admincraft, r/Minecraft (con las normas de autopromoción de cada una), Modrinth.

## Asistentes de IA

Desde finales de octubre de 2026 también llega gente desde ChatGPT (`chatgpt.com` entre los orígenes de
GoatCounter, y entre los del repositorio). Los asistentes que buscan en la web no tienen un índice propio
de todo: ChatGPT y Copilot se apoyan sobre todo en Bing, Gemini y los resúmenes con IA de Google en Google,
y Claude en Brave Search. Así que estar bien indexado en cada buscador es casi todo el trabajo; el resto es
que se hable de la app en sitios que leen (Reddit, foros, AlternativeTo, listas de GitHub, YouTube).

- **Bing Webmaster Tools → Rendimiento de IA** (beta) cuenta cuántas veces citan la web Copilot y sus
  socios, por página y por pregunta. Medido el 2026-12-10: 901 citas en tres meses.
- **La indexación en Google** es el punto débil: el 2026-12-10 Google tenía 10 de las 30 páginas indexadas
  y la mayoría de las guías como «Rastreada/Descubierta: actualmente sin indexar». Lo que suele moverlo son
  enlaces desde otras webs; por eso los README enlazan las guías.
- **`web/llms.txt`** es un resumen en texto plano para los asistentes ([llmstxt.org](https://llmstxt.org)):
  qué es la app, las guías en cada idioma, las funciones y las preguntas frecuentes. Lo escribe `guides.py`
  a partir de la portada inglesa y de las guías, así que nunca se edita a mano. Todavía son pocos los
  asistentes que se sabe que lo leen; mantenerlo no cuesta nada.
- `robots.txt` deja entrar a todos los rastreadores, también a los de los asistentes. Bloquearlos sacaría
  la web de sus respuestas.

## El nombre de la marca en los buscadores

Medido el 2026-12-02. Buscando «mc server launcher» la web sale entre las primeras (posición media 2,4 en
Search Console a tres meses). Escrito junto, «mcserverlauncher», Google propone la grafía separada y, si se
insiste en la junta, la web no sale en la primera página: ese nombre exacto es de otro proyecto
([MCServerLauncher](https://github.com/MCSLTeam/MCServerLauncher-Future), de MCSLTeam). Bing sí la pone
primera. Lo que se hizo en la web: `alternateName` con la grafía «MC Server Launcher» en los datos estructurados, la
pregunta «¿Qué es MC Server Launcher?» (que aclara que no tiene relación con MCSL ni con las apps llamadas
MC Server Manager) y enlaces al canal de YouTube y a AlternativeTo (`sameAs`). Desde el 2026-12-10 hay además un
bloque `Organization` con el logo (`web/assets/brand-logo.png`): ChatGPT llegó a mostrar la imagen de «MC Server
Manager by Natchland» al hablar de esta app. Ese archivo es el logo de siempre y no cambia con los iconos de
temporada (como el de Navidad), para que los buscadores vean siempre la misma imagen. Eso no
garantiza ganar el nombre junto; lo que más pesa son los enlaces y menciones desde otros sitios, y un
dominio propio con la marca.

El 2026-12-30 Google seguía poniendo **Vercel** como nombre del sitio en sus resultados, en vez de la marca. Ese
nombre lo elige él; lo que recomienda cuando no usa el preferido es dar el dominio como alternativa, así que
`mc-server-launcher.vercel.app` está en el `alternateName` del bloque `WebSite`. Puede tardar semanas en notarse, y
un subdominio de `vercel.app` quizá no se lo quite nunca: un dominio propio sí.

## Cómo ve la web cada buscador

Medido el 2026-12-30, tres meses:

| | Google | Bing |
| --- | --- | --- |
| Páginas indexadas | 8 de las 30 que conocía (el informe va unos días por detrás) | 30 |
| Clics / impresiones | 62 / 1.640 | 65 / 3.000 |
| Enlaces desde otras webs | 4 (GitHub y AlternativeTo) | ninguno en su lista |
| Citas de su asistente | sin medir | 1.100 |

Google no da ningún error, solo «Descubierta» y «Rastreada: actualmente sin indexar»: conoce las páginas y todavía
no cree que merezcan la pena. Eso lo cambian los enlaces desde otras webs, no más páginas. **No añadas guías
mientras la mayoría de las que hay esté fuera del índice.** Brave también tiene la web, y DuckDuckGo usa los
resultados de Bing. La documentación de GitHub Pages no daba ningún resultado en Google.

**Una sola dirección por página.** Todas acaban en `/`, y `"trailingSlash": true` en `web/vercel.json` lleva la
dirección sin barra a la buena. Hasta el 2026-12-30 respondían las dos y, como los enlaces entre páginas son
relativos, las guías enlazadas desde `/en` o `/guias/<slug>` llevaban a direcciones que no existen; Bing había
recogido varias. No actives `cleanUrls`: redirigiría el archivo con el que Google comprueba de quién es la web.

**`x-default` es el inglés.** Es la página que se ofrece a quien no habla ninguno de los cinco idiomas, y la web
aparece en 98 países.

**Títulos de hasta 60 caracteres y descripciones de hasta 155**, que es más o menos lo que cabe en un resultado;
`build.py` solo rechaza lo que se pasa de largo. El título de una guía no lleva la marca para dejarle todo el sitio
a lo que la gente busca: la marca va en la descripción. No cuentes con que el buscador ponga el nombre aparte (Google
sigue diciendo «Vercel», mira *El nombre de la marca en los buscadores*). Las portadas sí la llevan, porque la gente
busca la marca.

## Estrellas en GitHub

Se piden con un enlace, sin más: bajo las descargas y al final de la portada (eventos
`descargas-estrella` y `final-estrella` en GoatCounter) y en el README. No se dan estrellas
automáticamente: haría falta permiso de escritura en la cuenta de cada persona, va contra las normas de
GitHub sobre actividad no auténtica y rompe la confianza que se busca al no llevar telemetría.

## Guías para búsquedas concretas

La landing compite por «servidor de Minecraft», una búsqueda muy disputada. Las guías apuntan a
búsquedas largas y específicas, donde una página dedicada puede ganar. Hay seis, cada una en los cinco
idiomas (30 páginas), y una página por idioma que las reúne (`/guias/`, `/en/guides/`, `/de/guides/`,
`/fr/guides/`, `/pt/guides/`):

| Guía (`id`) | Búsqueda a la que responde | Español |
| --- | --- | --- |
| `mods` | crear un servidor de Minecraft con mods | `/guias/crear-servidor-minecraft-con-mods/` |
| `gratis` | hostear un servidor gratis sin abrir puertos | `/guias/hostear-servidor-minecraft-gratis-sin-abrir-puertos/` |
| `dormir` | servidor que se apaga solo cuando está vacío | `/guias/servidor-minecraft-se-apaga-solo-cuando-esta-vacio/` |
| `descargar` | descargar el servidor de Minecraft (jar oficial) | `/guias/descargar-servidor-minecraft-jar-oficial/` |
| `comparativa` | mejor gestor de servidores de Minecraft para Windows | `/guias/mejor-gestor-servidores-minecraft-windows/` |
| `entrar` | cómo entrar en el servidor de un amigo, y qué significa cada error | `/guias/entrar-servidor-minecraft-errores/` |

`entrar` es además la página a la que enlaza el mensaje de **Invitar** de la app (`AppLinks.JoinGuide`): si cambia un
slug, cámbialo también ahí (`InvitationTests` lo comprueba) y deja una redirección, porque el enlace ya está en chats
de la gente. Nunca recibe la dirección del servidor.

Las demás lenguas viven en `/en/guides/`, `/de/guides/`, `/fr/guides/` y `/pt/guides/`, cada una con su
propio título, descripción, `canonical`, `hreflang` (las cinco versiones más `x-default`) y datos
estructurados (`Article`, `HowTo`, `FAQPage` y `BreadcrumbList`; `comparativa` no lleva `HowTo` porque no es un procedimiento). Google ya no pinta el resultado
enriquecido de `HowTo` y `FAQPage` en la mayoría de sitios, pero los datos siguen ayudando a entender la
página. La página que las reúne es una `CollectionPage` con las guías como `ItemList`. La app, el sitio y el editor
son los mismos tres `@id` en todas (`#app`, `#website`, `#organization`), así que un buscador o un asistente lee las
40 páginas como un solo proyecto.

**Dónde está el texto.** Cada guía es un único archivo, `web/_i18n/guides/<id>.json`, con los cinco
idiomas dentro; el español marca la estructura (bloques, pasos y preguntas). Las páginas no se editan a
mano. `python web/_i18n/build.py` genera landing, traducciones y guías de una vez, y la plantilla recorta
la hoja de estilos, el escenario, la barra, las descargas y el pie de la propia landing ya traducida, así
que las guías heredan sus cambios y su traducción de la interfaz sin repetirlos.

**Estilos y script son archivos.** El CSS y el JavaScript de la landing son `web/assets/site.css` y
`web/assets/site.js`, y el CSS propio de las guías es `web/assets/guide.css` (se genera desde `GUIDE_CSS` en
`guides.py`); las páginas los enlazan, así que el navegador guarda, para todo el sitio, una
sola copia. `build.py` pone `?v=<resumen>` en esas URLs, de modo que un cambio llega a los visitantes en el acto.
Lo que cambia con el idioma (la etiqueta «ÚLTIMA», el formato de las fechas, el aviso de listado no disponible)
viaja en atributos `data-` de la etiqueta del script, traducidos con `strings.json` como cualquier otro texto. La
política de contenido ya no necesita hashes de script (`script-src 'self'`, nada más), y la generación falla
si una página lleva código en línea.

**La simulación de la app.** La ventana de la cabecera de la landing no es una imagen: es una copia pequeña de la app
que funciona (`web/assets/demo/demo.js` y `demo.css`), con servidores inventados y nada real detrás. La página llega
con la captura, que es también lo que ven los buscadores y quien no tiene JavaScript, y `site.js` carga la copia cuando
la página ya ha terminado y el navegador está libre (en el móvil, solo si se pide), así que no hace más lenta la página. Sus textos son los de la propia app:
`python web/_tools/demo_assets.py` los toma de `Strings*.resx`, de las notas de versión y de los resúmenes de la
tienda, y escribe `data.<idioma>.js`. Lo que la app no tiene (los nombres de los servidores, el chat) está en
`web/_i18n/demo.json`, en los cinco idiomas. **Ejecútalo, y después `build.py`, en cada versión**, y también cuando
cambie una pantalla que la copia enseña: si no, la web sigue mostrando la versión anterior. Si cambia el aspecto de
una pantalla, hay que cambiarlo a mano en `demo.js`.

**El resto del decorado.** Cada escena de la landing es ante todo texto: los inventarios, el suelo que se puede picar y
la antorcha son adornos que añade `site.js`, ocultos a los lectores de pantalla. Con «reducir movimiento» activado no
se mueve nada y todo está en su sitio desde el principio.

**Contador y cabeceras.** El `count.js` de GoatCounter (licencia ISC, 9 KB) está copiado en `web/assets/count.js` y
se sirve desde el propio sitio: un script de otro dominio sin atributo `integrity` corre con la página entera a su
alcance y su dueño puede cambiarlo cuando quiera, y con `integrity` cada actualización suya habría roto el contador
sin avisar. Para actualizarlo se descarga de nuevo de `https://gc.zgo.at/count.js`, se sustituye el archivo y se
ejecuta `build.py` (que le pone su `?v=`). `web/vercel.json` pone en Vercel las cabeceras de seguridad
(`X-Content-Type-Options`, `Referrer-Policy`, `Permissions-Policy`, `X-Frame-Options` y `frame-ancestors`, que no
funciona en una etiqueta `<meta>`) y cachea un año solo lo que lleva `?v=` en la dirección; las imágenes y el
listado de novedades conservan su dirección al cambiar y no se marcan como inmutables. GitHub Pages ignora ese
archivo y la copia del paso «Assemble site» no lo lleva. Cada idioma tiene su manifiesto
(`web/assets/site.<idioma>.webmanifest`, generado por `build.py` a partir del español, con su descripción en
`strings.json` y su página de inicio).

**La página 404.** `web/404.html` es lo que Vercel y GitHub Pages sirven, con estado 404 de verdad, para cualquier
dirección que no exista a cualquier profundidad, así que todas sus rutas son absolutas desde la raíz (una relativa se
resolvería contra la dirección que falló). Lleva los cinco idiomas en un solo archivo; `web/assets/404.js` elige uno
por el prefijo de la dirección (`/en/`, `/de/`, ...) y, si no hay, el español, y la página no cuenta nada (sin
GoatCounter). `build.py` le pone su propia política de contenido y los `?v=`. GitHub Pages sirve el proyecto bajo
`/MC-ServerLauncher/`, así que el paso «Assemble site» de `.github/workflows/docs.yml` antepone ese prefijo a todo
`href`/`src` absoluto de su copia del archivo. La ilustración (`web/assets/404/hero.webp`) está generada con IA con el
aspecto de Minecraft; el «404» de piedra (`code.webp`) sale de la textura de piedra del juego con
`web/_tools/make_404_art.py`.

**Qué se comprueba al generar.** La generación falla, sin escribir nada, si a un idioma le falta una
cadena, si su estructura no coincide con la del español, si algún texto largo es idéntico al español (sin
traducir), si un `title` pasa de 78 caracteres o una `description` se sale de 70–175, o si un enlace
interno `{guide:id}` no existe. También reescribe las entradas de las guías en `sitemap.xml` (entre los
marcadores `guides:start` y `guides:end`) y las tarjetas de la sección «Guías» de la landing. En la landing falla
además si un texto que se ve o se lee en voz alta (`alt`, `aria-label`...) es igual que en español: una frase nueva no
puede publicarse sin traducir. Los nombres propios y las cifras que de verdad coinciden van en `SAME_TEXT`, en
`build.py`. Una clave corta de `strings.json` lleva lo que la rodea (`>Guías<`) para no casar dentro de otra frase.

**Qué buscaba la gente (22 de octubre de 2026).** Search Console, últimos 28 días: 12 clics, 177 impresiones
y posición media 16,8. Las consultas con clics son de marca (`mc server launcher`, `server launcher`); las de
cola larga ya aparecen sin clics aún (`minecraft server mods download`, `minecraft server descargar`,
`how to add mods to minecraft server`). En consecuencia:

- `mods`: el H1 lleva «añadir mods a un servidor de Minecraft» / «how to add mods to a Minecraft server», hay una
  sección «Dónde descargar mods para un servidor de Minecraft» y una pregunta «¿Cómo añado mods…?» en las preguntas
  frecuentes. La URL no cambia para no perder lo ya indexado. Desde el 2026-12-30 el título dice «cómo crear un
  servidor de Minecraft con mods»: en Bing la guía en español salía hacia la posición 7 con un CTR del 0,74 %, en
  búsquedas que preguntan cómo crear el servidor.
- `descargar`: nueva, para «minecraft server descargar» y «download minecraft server jar».
- `comparativa`: nueva, para «mejor gestor / launcher de servidores de Minecraft para Windows». Cada dato de
  la tabla sale de la web oficial de cada proyecto, consultada el 22 de octubre de 2026 (Crafty Controller,
  Pterodactyl, AMP y MCSManager). Lo que no se pudo comprobar no se afirma: de AMP solo se dice que es de pago
  y que los precios están en su web. Si se actualiza, vuelve a mirar sus webs y cambia la fecha del texto.
- Las tres guías antiguas llevan «MC Server Launcher» (el nombre que muestra la ventana de la app) en la
  descripción, y enlazan a `descargar` y `comparativa` desde su última sección.

**Portugués de Brasil.** La versión `/pt/` está escrita en portugués de Brasil (`pt-BR`: «você», «hospedar»,
«baixar»), porque las búsquedas de Bing y GoatCounter en portugués son brasileñas («criar servidor de minecraft»).
La URL sigue siendo `/pt/` y la clave interna `pt`; lo que cambia es la etiqueta: `hreflang="pt-BR"` (landing,
guías y `sitemap.xml`), `<html lang="pt-BR">`, `og:locale` `pt_BR` y `inLanguage` en los datos estructurados.
Esa correspondencia vive en `HREFLANG` de `guides.py`. Los nombres de botones entre «» son los de la propia app,
que sigue en portugués de Portugal.

**Añadir una guía.** Crea `web/_i18n/guides/<id>.json` copiando una existente (slugs, fechas, `icon`, `order`, la
necesidad que resuelve en `need` y los cinco idiomas), añádela en español a los tres sitios de `web/index.html` que
listan las guías (el menú, la sección `#guias` y el pie), con `card_title` / `card_desc` como texto y
la ruta del slug en español como enlace, y ejecuta `python web/_i18n/build.py`. La página que las reúne se actualiza
sola. `ping-indexnow.py` la recoge sola. Los bloques disponibles son `h2`, `p`, `ul`,
`tip`, `steps` y `table` (cuatro columnas máximo; en el móvil se apila). Con `"howto": false` la guía no
genera `HowTo`; si no, este usa su último bloque `steps`. Cambia `modified` cuando la edites de
verdad: es lo que ve el sitemap. La fecha de las cinco portadas va sola: `build.py` guarda un
resumen del texto de cada una en `web/_i18n/landing.json` y, cuando el texto cambia, pone la fecha de hoy ahí y en
`web/sitemap.xml`. También saca `softwareVersion`, el de los datos estructurados, de la versión más nueva de
`web/_i18n/releases.json`.

**Tras publicar.** En Search Console, *Inspección de URLs → Solicitar indexación* con las cinco direcciones
en español (las demás las descubre por el sitemap y el `hreflang`), y `python web/_i18n/ping-indexnow.py`
para Bing, **una vez desplegado** (`--dry-run` solo lista las direcciones, sin enviar nada). Espera unas semanas y mira en *Rendimiento* qué consultas traen impresiones a cada guía; en
GoatCounter, qué guía acaba en un clic de descarga.

## Cuando una cifra no cuadra

- GoatCounter suele mostrar menos visitas que otras herramientas porque no cuenta bots ni rastrea a quien
  bloquea scripts de terceros; es lo esperable en una medición que respeta la privacidad.
- Los contadores de descargas incluyen las que haces tú al probar una release.
