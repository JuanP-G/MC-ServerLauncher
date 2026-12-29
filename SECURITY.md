# Security Policy · Política de seguridad

**English · [Español](#informar-de-una-vulnerabilidad)**

## Reporting a vulnerability

**Please do not open a public issue.** Use GitHub's private reporting instead:

**[Report a vulnerability](https://github.com/JuanP-G/MC-ServerLauncher/security/advisories/new)**

This matters more here than in most desktop apps, because MC Server Launcher **downloads and
executes code on the user's machine**: Java runtimes from Adoptium, server jars from Mojang, Paper
and Purpur, mod-loader *installers* that are run with `java -jar`, mods and plugins from Modrinth,
and Playit's own `playitd` binary. Anything that lets one of those be substituted, or that gets a
checksum check skipped, is worth reporting privately first.

Please include what you would need yourself: the version, the platform, what an attacker would have
to control, and what they would get. A proof of concept is welcome; working exploit code is not
required.

### What is already assumed

Some things are documented trade-offs rather than findings, and each is argued in the service that
owns it (see [Architecture](https://juanp-g.github.io/MC-ServerLauncher/docs/articles/architecture.html)):

- **Fabric** publishes no checksum for its server jar, so it is validated structurally instead.
- **Purpur** publishes only an MD5; HTTPS from its own API is what authenticates the build, and the
  hash is there to catch a truncated download.
- **Forge** publishes a `.sha1` from the same server as the artifact, so the check protects against
  corruption, not against that server being compromised. Same for NeoForge with a `.sha256`.
- **The app's own updates** are checked twice. `SHA256SUMS.txt` (`<package>.sha256` on Linux and
  macOS) comes from the same GitHub release as the package, so it only catches a corrupted download.
  What protects against a compromised account or release is the **signature** (`<package>.sig2`, tied
  to the version and the file name), made with a private key that does not live on GitHub and checked
  against the public keys built into the app; without a valid one nothing is installed. The limits are
  in [Signed updates](https://juanp-g.github.io/MC-ServerLauncher/docs/articles/signing.html):
  versions before the first signed one (1.21.1) check nothing, apps on 1.21.1 read an older signature
  that is tied to no version and that releases after 1.24.0 no longer publish (they open the release
  page instead of updating), and a signature proves who published a package, not that the build was
  clean. Windows `.exe` code signing (Authenticode) is not done.
- **The announcements file** (`news.json`) is fetched from the project's website and from GitHub Pages,
  and it is **signed with the same key as the updates**, under a different header so one kind of
  signature cannot pass as the other. The app verifies the signature over the exact bytes before it
  reads anything, refuses a file whose `seq` is lower than one it already accepted, and verifies its
  saved copy again each time it is read. What a notice can do is limited by design: text, and a link
  to four hosts (`github.com`, `playit.gg` and the project's two sites); it never runs or downloads
  anything. It is not a guarantee of freshness (whoever can block the network can keep an app on the
  last file it saw), and a leaked key would let its holder show false notices until a release removes
  it. Details in [Announcements](https://juanp-g.github.io/MC-ServerLauncher/docs/articles/announcements.html)
  and [Signed updates](https://juanp-g.github.io/MC-ServerLauncher/docs/articles/signing.html).
- **The store catalogue** (topics and one-line summaries of popular mods and plugins) is downloaded from
  this repository's `catalog` branch over HTTPS and is **not signed** (open as
  [#297](https://github.com/JuanP-G/MC-ServerLauncher/issues/297)): whoever can write to that branch
  decides what it says. What it can do is limited: the app reads it as data, with a size cap before and
  after unpacking, takes only topics it already knows and sentences of up to 400 characters on one line,
  and a summary written by hand in the app comes first. It holds no address to download from and nothing
  that runs, so the worst case is a store card with a false or misleading sentence or label.
- **The memory agent** is code that runs *inside* the JVM of every Automatic server. It is ours (one
  class, about 10 KB, no dependencies), embedded in the app instead of downloaded, and rebuilt byte for
  byte from `agent/` by a CI check; its SHA-256 is verified each time it is copied into a server's
  folder, and a JVM that cannot load it makes the app start the server without it. It opens no
  connection and reads only a 1 KB `control` file in the server's own hidden folder, applying three
  heap options after validating them. Whoever can write there can already run anything as the server,
  so the file is not a new boundary. It can be turned off in Settings or with `MCSL_NO_AGENT=1`.

- **The Playit setup-code proxy** (`playit-proxy/`) is a Cloudflare Worker on the maintainer's own
  `workers.dev` address, and while a user links Playit it sees two values: the one-time setup code and
  the agent key Playit returns. It stores neither, logs no request data and has Workers Logs off (a test
  checks both), but whoever controls that Cloudflare account could change it, so it is trust in the
  project, like the signed updates. It can reach nothing but `create_agent`, and the key it hands back
  only opens tunnels on that user's own account: deleting the agent in the Playit dashboard cuts it
  off. A domain of the project's own would not remove this (the partner key has to live on some
  server), so it is not planned. Details in `playit-proxy/README.md`.
- **The key of a Playit the user installed** is kept by Playit for administrators only. The app reads it only
  when the user presses **Show names** and accepts the system's prompt, and then keeps a copy encrypted for that
  user, like its own key. That does lower the bar: a program running as the user, which could not read Playit's
  file, could decrypt the copy. With it one can do what Playit lets that agent's key do: list its tunnels, run an
  agent in its place and, if the key can write, create or delete its tunnels. **Forget key** deletes the copy, the
  settings' backup included; deleting the agent in the Playit dashboard cuts the key
  off. Without the button nothing is read.

A report that one of these is not a cryptographic guarantee is already known. A report that one of
them is *not being enforced at all* is a real finding.

### Supported versions

Only the **latest release** is supported. Fixes ship in a new version rather than as patches to old
ones, and the app updates itself on all three platforms.

---

<a name="español"></a>

## Informar de una vulnerabilidad

**Por favor, no abras un issue público.** Usa el canal privado de GitHub:

**[Informar de una vulnerabilidad](https://github.com/JuanP-G/MC-ServerLauncher/security/advisories/new)**

Aquí importa más que en la mayoría de aplicaciones de escritorio, porque MC Server Launcher
**descarga y ejecuta código en la máquina del usuario**: runtimes de Java de Adoptium, jars de
servidor de Mojang, Paper y Purpur, *instaladores* de cargadores de mods que se ejecutan con
`java -jar`, mods y plugins de Modrinth, y el propio binario `playitd` de Playit. Cualquier cosa que
permita sustituir uno de ellos, o que consiga saltarse una comprobación de checksum, merece un
informe privado antes que nada.

Incluye lo que necesitarías tú: la versión, la plataforma, qué tendría que controlar un atacante y
qué conseguiría. Una prueba de concepto es bienvenida; un exploit funcionando no hace falta.

### Lo que ya está asumido

Algunas cosas son compromisos documentados y no hallazgos, y cada uno está argumentado en el
servicio que lo aplica (ver
[Arquitectura](https://juanp-g.github.io/MC-ServerLauncher/docs/articles/architecture.es.html)):

- **Fabric** no publica checksum de su jar de servidor, así que se valida su estructura.
- **Purpur** solo publica un MD5; lo que autentica la build es el HTTPS de su propia API, y el hash
  está para detectar una descarga truncada.
- **Forge** publica un `.sha1` desde el mismo servidor que el artefacto, así que la comprobación
  protege de una corrupción, no de que ese servidor esté comprometido. Lo mismo con NeoForge y su
  `.sha256`.
- **Las actualizaciones de la propia app** se comprueban dos veces. `SHA256SUMS.txt`
  (`<paquete>.sha256` en Linux y macOS) viene de la misma release de GitHub que el paquete, así que
  solo detecta una descarga dañada. Lo que protege de una cuenta o una release comprometidas es la
  **firma** (`<paquete>.sig2`, atada a la versión y al nombre del archivo), hecha con una clave
  privada que no vive en GitHub y comprobada contra las claves públicas incluidas en la app; sin una
  válida no se instala nada. Los límites están en
  [Actualizaciones firmadas](https://juanp-g.github.io/MC-ServerLauncher/docs/articles/signing.es.html):
  las versiones anteriores a la primera firmada (la 1.21.1) no comprueban nada, las apps en la 1.21.1
  aún leen una firma anterior que no va atada a ninguna versión, y una firma prueba quién publicó un
  paquete, no que la build estuviera limpia. La firma de código del `.exe` de Windows (Authenticode)
  no está hecha.
- **El archivo de anuncios** (`news.json`) se baja de la web del proyecto y de GitHub Pages, y está
  **firmado con la misma clave que las actualizaciones**, con otra cabecera para que una firma no valga
  como la otra. La app verifica la firma sobre los bytes exactos antes de leer nada, rechaza un archivo
  cuyo `seq` sea menor que uno que ya aceptó, y vuelve a verificar su copia guardada cada vez que la lee.
  Lo que puede hacer un aviso está limitado por diseño: texto, y un enlace a cuatro sitios
  (`github.com`, `playit.gg` y las dos webs del proyecto); nunca ejecuta ni descarga nada. No garantiza
  frescura (quien pueda bloquear la red puede dejar a una app con el último archivo que vio), y una clave
  filtrada permitiría a quien la tenga mostrar avisos falsos hasta que una release la quite. Los detalles
  están en [Anuncios](https://juanp-g.github.io/MC-ServerLauncher/docs/articles/announcements.es.html)
  y en [Actualizaciones firmadas](https://juanp-g.github.io/MC-ServerLauncher/docs/articles/signing.es.html).
- **El catálogo de la tienda** (temas y resúmenes de una línea de los mods y plugins populares) se baja de
  la rama `catalog` de este repositorio por HTTPS y **no va firmado** (pendiente en
  [#297](https://github.com/JuanP-G/MC-ServerLauncher/issues/297)): quien pueda escribir en esa rama decide
  lo que dice. Lo que puede hacer está limitado: la app lo lee como datos, con un tope de tamaño antes y
  después de descomprimirlo, solo acepta temas que ya conoce y frases de hasta 400 caracteres en una sola
  línea, y un resumen escrito a mano en la app tiene prioridad. No lleva ninguna dirección de descarga ni
  nada que se ejecute, así que lo peor es una tarjeta de la tienda con una frase o etiqueta falsa o
  engañosa.
- **El agente de memoria** es código que se ejecuta *dentro* de la JVM de cada servidor Automático. Es
  nuestro (una clase, unos 10 KB, sin dependencias), va incrustado en la app en vez de descargarse, y una
  comprobación de la CI lo recompila byte a byte desde `agent/`; su SHA-256 se verifica cada vez que se
  copia a la carpeta de un servidor, y si una JVM no puede cargarlo la app arranca el servidor sin él. No
  abre ninguna conexión y solo lee un archivo `control` de 1 KB en la carpeta oculta del propio servidor,
  y aplica tres opciones de heap tras validarlas. Quien pueda escribir ahí ya puede ejecutar lo que quiera
  como el servidor, así que el archivo no es una frontera nueva. Se apaga en Ajustes o con
  `MCSL_NO_AGENT=1`.

- **El proxy del código de configuración de Playit** (`playit-proxy/`) es un Cloudflare Worker en la
  dirección `workers.dev` del propio mantenedor, y mientras un usuario enlaza Playit ve dos valores: el
  código de un solo uso y la clave de agente que devuelve Playit. No guarda ninguno, no registra datos de
  la petición y tiene los Workers Logs apagados (un test comprueba ambas cosas), pero quien controle esa
  cuenta de Cloudflare podría cambiarlo, así que es confianza en el proyecto, como con las
  actualizaciones firmadas. No llega a nada más que `create_agent`, y la clave que devuelve solo abre
  túneles en la cuenta de ese usuario: borrar el agente en el panel de Playit la corta. Un dominio
  propio del proyecto no lo quitaría (la clave de socio tiene que vivir en algún servidor), así que no
  está previsto. Los detalles, en `playit-proxy/README.md`.
- **La clave de un Playit que instaló el usuario** la guarda Playit solo para administradores. La app la lee
  únicamente si el usuario pulsa **Ver nombres** y acepta el permiso del sistema, y entonces guarda una copia
  cifrada para ese usuario, como su propia clave. Eso sí baja el listón: un programa que se ejecute como el
  usuario, que no podía leer el archivo de Playit, podría descifrar la copia. Con ella se puede hacer lo que Playit permita a la clave de ese agente: listar sus
  túneles, poner en marcha un agente en su lugar y, si la clave puede escribir, crear o borrar sus túneles.
  **Olvidar clave** borra la copia, también la de la copia de seguridad de los ajustes; borrar el agente en el panel de Playit anula la clave. Sin pulsar el botón no se lee nada.

Un informe que diga que esto no es una garantía criptográfica ya se sabe. Un informe que diga que
alguno de ellos **no se está comprobando** sí es un hallazgo.

### Versiones con soporte

Solo la **última versión publicada**. Los arreglos salen en una versión nueva, no como parches sobre
las antiguas, y la app se actualiza sola en las tres plataformas.
