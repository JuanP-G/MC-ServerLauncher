# MC Server Launcher

**[English](README.md) · Español**

[![Versión](https://img.shields.io/github/v/release/JuanP-G/MC-ServerLauncher?label=versi%C3%B3n&color=2da44e)](https://github.com/JuanP-G/MC-ServerLauncher/releases/latest)
[![Licencia](https://img.shields.io/badge/licencia-MIT-8b949e)](LICENSE)
[![Pruebas](https://img.shields.io/github/actions/workflow/status/JuanP-G/MC-ServerLauncher/tests.yml?label=pruebas)](https://github.com/JuanP-G/MC-ServerLauncher/actions/workflows/tests.yml)
[![Discord](https://img.shields.io/badge/Discord-%C3%BAnete%20a%20la%20comunidad-5865F2?logo=discord&logoColor=white)](https://discord.gg/zS6u7CPxh8)
<a href="https://deepwiki.com/JuanP-G/MC-ServerLauncher"><img src="docs/media/buttons/badge-ask-es.svg" alt="Pregúntale al código en DeepWiki"></a>
<a href="https://gitdiagram.com/juanp-g/mc-serverlauncher"><img src="docs/media/buttons/badge-map-es.svg" alt="Mapa de la arquitectura en GitDiagram"></a>

Crea, configura y comparte **servidores de Minecraft** en **Windows, Linux y macOS** desde una app — **sin
archivos `.bat`, ventanas de consola ni configuraciones a mano**.

<p align="center">
  <img src="docs/media/es/tour.gif" width="900" alt="Un paseo por la app: la consola de un servidor encendido, su chat, sus jugadores, la tienda de plugins, Túneles, Novedades y Ajustes">
</p>

<p align="center">
  <a href="https://github.com/JuanP-G/MC-ServerLauncher/releases/latest"><img src="docs/media/buttons/download-es.svg" width="250" alt="Descargar para Windows, Linux y macOS"></a>
  <a href="https://mc-server-launcher.vercel.app"><img src="docs/media/buttons/website-es.svg" width="250" alt="Página web"></a>
  <a href="https://juanp-g.github.io/MC-ServerLauncher/docs/"><img src="docs/media/buttons/docs-es.svg" width="250" alt="Documentación: guía y referencia de API"></a>
</p>

<p align="center">¿Te está sirviendo? <b>Una estrella en este repositorio</b> (arriba a la derecha) es gratis y ayuda a que otras personas lo encuentren.</p>

## Qué puedes hacer

<table>
<tr><td width="33%"><img src="docs/media/icons/server.svg" width="28" height="28" alt=""><br><b>Crear un servidor en 2 minutos</b><br>Vanilla, Paper, Purpur, Fabric, NeoForge, Forge, Pumpkin u Horizon. La app pone hasta el Java.</td><td width="33%"><img src="docs/media/icons/puzzle.svg" width="28" height="28" alt=""><br><b>Mods y plugins de Modrinth</b><br>Ya filtrados por tu versión, y cada uno con lo que necesita.</td><td width="33%"><img src="docs/media/icons/globe.svg" width="28" height="28" alt=""><br><b>Jugar con amigos por Internet</b><br>Túnel de Playit.gg: una dirección, sin abrir puertos.</td></tr>
<tr><td width="33%"><img src="docs/media/icons/smartphone.svg" width="28" height="28" alt=""><br><b>Desde Bedrock también</b><br>Móvil, consola y Windows 10/11, con una casilla.</td><td width="33%"><img src="docs/media/icons/users.svg" width="28" height="28" alt=""><br><b>Jugadores con ficha</b><br>OPs, baneos, lista blanca e historial de cada jugador.</td><td width="33%"><img src="docs/media/icons/hard-drive.svg" width="28" height="28" alt=""><br><b>Copias del mundo</b><br>Al arrancar, al parar y cada hora mientras se juega.</td></tr>
<tr><td width="33%"><img src="docs/media/icons/moon.svg" width="28" height="28" alt=""><br><b>Se duerme y se despierta</b><br>Se apaga sin nadie dentro y arranca cuando alguien entra.</td><td width="33%"><img src="docs/media/icons/terminal.svg" width="28" height="28" alt=""><br><b>Una consola que se lee</b><br>Colores por tipo de línea, filtros con contador y buscador.</td><td width="33%"><img src="docs/media/icons/refresh.svg" width="28" height="28" alt=""><br><b>Se actualiza sola</b><br>Cada descarga, comprobada con su SHA-256.</td></tr>
</table>

Todo en **una sola ventana**, en español, inglés, portugués, francés y alemán.

**Guías paso a paso en la web:**
[un servidor con mods](https://mc-server-launcher.vercel.app/guias/crear-servidor-minecraft-con-mods/) ·
[hostearlo gratis sin abrir puertos](https://mc-server-launcher.vercel.app/guias/hostear-servidor-minecraft-gratis-sin-abrir-puertos/) ·
[un servidor que se apaga solo cuando está vacío](https://mc-server-launcher.vercel.app/guias/servidor-minecraft-se-apaga-solo-cuando-esta-vacio/) ·
[descargar el jar oficial del servidor](https://mc-server-launcher.vercel.app/guias/descargar-servidor-minecraft-jar-oficial/) ·
[mejor gestor de servidores para Windows](https://mc-server-launcher.vercel.app/guias/mejor-gestor-servidores-minecraft-windows/) ·
[entrar en el servidor de un amigo](https://mc-server-launcher.vercel.app/guias/entrar-servidor-minecraft-errores/)

## Cómo se hace

Pulsa cada apartado para verlo en marcha.

<details>
<summary><img src="docs/media/icons/download.svg" width="20" height="20" alt="" align="absmiddle"> <b>Instalar la app</b></summary>

<br>

1. Descarga **`MC-ServerLauncher-Setup-x.y.z.exe`** de la **[última versión](https://github.com/JuanP-G/MC-ServerLauncher/releases/latest)**.
2. Ábrelo y pulsa **Siguiente** hasta **Finalizar**. Crea el acceso directo del escritorio y del menú Inicio.
3. Abre la app. **No necesitas instalar .NET ni Java**: la app se encarga.

<img src="docs/media/es/install.gif" width="612" alt="El instalador: carpeta de destino, acceso directo, listo para instalar y terminado">

**¿Prefieres la terminal?** En Windows también se instala con [winget](https://learn.microsoft.com/es-es/windows/package-manager/winget/):

```powershell
winget install JuanP-G.MC-ServerLauncher
```

Para actualizarla así, `winget upgrade JuanP-G.MC-ServerLauncher`. Si tienes la 1.24.2 o una anterior, apaga antes tus servidores:
esas versiones pueden no pararlos bien cuando winget cierra la app.

> La primera vez, Windows puede mostrar un aviso de SmartScreen (app nueva, aún sin certificado de firma de Windows): pulsa
> *Más información → Ejecutar de todas formas*.
>
> **Linux:** descarga el `.AppImage` de la misma versión. **macOS:** el `.dmg`; como aún no está firmada por
> Apple, la primera vez **clic derecho en la app → Abrir**.

</details>

<details>
<summary><img src="docs/media/icons/server.svg" width="20" height="20" alt="" align="absmiddle"> <b>Crear un servidor</b></summary>

<br>

**«+ Nuevo»** → **Crear uno nuevo** → un nombre, el tipo y la versión → marca **Acepto el EULA de Minecraft** →
**Crear servidor**. La app descarga el servidor oficial, comprueba su huella, prepara el puerto y lo arranca.

<img src="docs/media/es/create.gif" width="900" alt="Crear un servidor Paper desde el panel de nuevo servidor">

¿Ya tienes uno? **Añadir uno que ya tengo** reconoce la carpeta (tipo, versión, puerto y memoria) y no cambia
nada en ella.

**A partir de un mundo de un jugador** — el mismo panel enseña los mundos de tu Minecraft, en lista o en tarjetas,
o abre otra carpeta o un `.zip`. Por defecto el servidor recibe una **copia** y el tuyo no se toca; conservas el
inventario y la posición. También puedes elegir **El mismo mundo**: el servidor abre tu propia carpeta, nunca a la
vez que el juego, y si abres ese mundo en Minecraft con la app en marcha y activas **LAN** en **Opciones del
mundo** (**Abrir en LAN** en versiones más antiguas), tus amigos entran por la dirección del servidor.

<img src="docs/media/es/world.gif" width="900" alt="Convertir un mundo de un jugador en servidor">

</details>

<details>
<summary><img src="docs/media/icons/puzzle.svg" width="20" height="20" alt="" align="absmiddle"> <b>Instalar un modpack</b></summary>

<br>

Dos formas, para modpacks de Modrinth (`.mrpack`) de **Fabric, Forge y NeoForge**:

- **Un servidor nuevo desde un modpack** — **«+ Nuevo»** → **Desde un modpack** → busca o abre un `.mrpack` →
  **Elegir**. El tipo, la versión de Minecraft y el loader los pone el pack; tú pones el nombre, el puerto y la
  memoria.
- **En un servidor que ya tienes** — en su pestaña **Mods**, cambia **Mods | Modpacks**. Solo salen los packs que
  encajan con tu loader y tu versión. Apaga el servidor, pulsa **Añadir al servidor**, y tus mods y tu mundo se
  quedan: si el pack sustituyera un mod o un ajuste tuyo, te lo dice antes, y lo que sustituye se guarda en
  `.before-modpack/`, nunca se borra.

<img src="docs/media/es/modpack-tab.png" width="900" alt="El interruptor Modpacks en la pestaña Mods de un servidor, con los modpacks que encajan">

- **Si el pack no puede llevar un mod** (los que solo están en CurseForge), la app abre la página de ese archivo,
  tú pulsas descargar, y ella lo recoge de Descargas y lo pone en `mods`. Puedes dejarlo para luego.
- **Nada de lo que trae el pack se ejecuta nunca** — cada descarga se comprueba con el SHA-512 del pack, cada ruta
  se comprueba, y la app solo abre páginas de `curseforge.com`.

La guía completa, con los límites y qué hacer si algo falla: [Instalar modpacks](docs/articles/modpacks.es.md).

</details>

<details>
<summary><img src="docs/media/icons/puzzle.svg" width="20" height="20" alt="" align="absmiddle"> <b>Instalar mods o plugins</b></summary>

<br>

En la pestaña **Mods** (o **Plugins**), busca, pulsa **Instalar** y ya está: se descarga la versión que encaja
con tu servidor, con las librerías que necesite. El botón pasa entonces a **Instalado**, así siempre ves qué hay ya
en el servidor.

<img src="docs/media/es/mods.gif" width="900" alt="Buscar Lithium en Modrinth, instalarlo y ver cómo el botón pasa a Instalado">

</details>

<details>
<summary><img src="docs/media/icons/terminal.svg" width="20" height="20" alt="" align="absmiddle"> <b>Escribir comandos en la consola</b></summary>

<br>

Empieza a escribir en la caja de comandos y **se completa mientras escribes**, como el chat del juego: una lista
con lo que encaja y qué es cada opción. **Tab** coge la de arriba, las flechas eligen otra y debajo se queda el
uso del comando. Los comandos de mods y plugins también salen, porque vienen del `help` del propio servidor.

<img src="docs/media/es/console.gif" width="900" alt="Escribir time set en la caja de comandos: la lista de lo que encaja, Tab para coger cada palabra y el uso debajo">

</details>

<details>
<summary><img src="docs/media/icons/chat.svg" width="20" height="20" alt="" align="absmiddle"> <b>Hablar con tus jugadores</b></summary>

<br>

La pestaña **Chat** enseña solo la conversación: lo que escriben tus jugadores, quién entra y quién se va. Escribe en
la caja y lo lee en el juego todo el que esté dentro, firmado por el servidor. En la conversación, tus mensajes llevan el
icono del servidor, y al pulsar la cara de un jugador se abre su ficha. Un número en la pestaña dice cuántos mensajes te
quedan por leer.

<img src="docs/media/es/chat.gif" width="900" alt="La pestaña Chat marca un mensaje sin leer; se abre, se contesta a la pregunta de un jugador y responden dos">

</details>

<details>
<summary><img src="docs/media/icons/globe.svg" width="20" height="20" alt="" align="absmiddle"> <b>Jugar con amigos por Internet</b></summary>

<br>

Con Playit.gg activado, la dirección pública **aparece sola** a los pocos segundos; pulsa **Copiar** y pásasela a
tus amigos. **Túneles** enseña todos los túneles de tu cuenta y arregla los que sobran.

<img src="docs/media/es/internet.gif" width="900" alt="La dirección de Playit aparece, se copia, y la sección Túneles con sus arreglos">

</details>

<details>
<summary><img src="docs/media/icons/users.svg" width="20" height="20" alt="" align="absmiddle"> <b>Invitar a un amigo</b></summary>

<br>

**Invitar**, al lado de la dirección, prepara el mensaje: la dirección, la versión, el tipo de servidor y si hacen
falta mods. Si juegas también con Bedrock, dile con qué juega tu amigo y el mensaje lleva solo lo suyo. Luego eliges
**WhatsApp, Discord, Telegram, el correo** o solo copiar, y **tú lo envías**: la app nunca manda nada. Si el servidor
tiene mods, prepara también el zip con ellos y su instalador, que se pega en el chat con Ctrl+V. En Discord se pegan
los dos, primero el mensaje y luego el zip; la app dice los pasos.

Y si alguien no consigue entrar, la app dice **quién y por qué** (no está en la lista blanca, está baneado, el
servidor está lleno o le faltan los mods), con el botón que lo arregla cuando lo hay. Si lo que falla es la versión de
Minecraft, el servidor no lo cuenta: por eso el mensaje dice cuál hace falta.

<img src="docs/media/es/invite.gif" width="900" alt="Un jugador sin los mods no puede entrar, el aviso lo dice, y desde Invitar se le mandan el mensaje y el zip">

El mensaje enlaza a [una página de ayuda](https://mc-server-launcher.vercel.app/guias/entrar-servidor-minecraft-errores/) con los pasos para entrar y qué
significa cada error. Esa página no recibe la dirección de tu servidor.

</details>

<details>
<summary><img src="docs/media/icons/globe.svg" width="20" height="20" alt="" align="absmiddle"> <b>Mirar la red de Playit</b></summary>

<br>

Si tus amigos no consiguen conectar o van con lag, mira en **Túneles**: una línea dice si la red de Playit va bien y
por dónde sales. **Ver red de Playit** mide todas sus regiones desde tu ordenador, con tu ping a cada una, y marca
las que están reencaminadas o no responden. No hace falta cuenta.

<img src="docs/media/es/network.gif" width="900" alt="De Túneles a la página de la red de Playit: cada región con el ping medido desde este ordenador">

</details>

<details>
<summary><img src="docs/media/icons/hard-drive.svg" width="20" height="20" alt="" align="absmiddle"> <b>Hacer y restaurar copias</b></summary>

<br>

Las copias automáticas se hacen solas. Para una a mano, **Copia de seguridad ahora** en la pestaña **Copias de
seguridad**; **Restaurar** devuelve el mundo a ese momento (con el servidor detenido, tras pedirte confirmación;
antes se guarda el mundo actual, por si te arrepientes).

<img src="docs/media/es/backups.gif" width="900" alt="Hacer una copia a mano: el contador sube y la copia nueva entra en la lista, cada una con su botón Restaurar">

</details>

<details>
<summary><img src="docs/media/icons/refresh.svg" width="20" height="20" alt="" align="absmiddle"> <b>Actualizar la app</b></summary>

<br>

Cuando hay una versión nueva sale un aviso arriba: **Actualizar** la descarga, la comprueba y la instala
(mientras descarga, el botón es **Cancelar**). Al volver a abrirse, la sección **Novedades** te cuenta qué ha cambiado. Funciona igual en Windows, Linux y macOS.

En Windows, desde la 1.23.5, actualizar solo toca lo que puso la propia app: cualquier otra cosa que haya en su
carpeta de instalación se queda donde está, también al pasar desde una versión anterior (los instaladores hasta la
1.23.4 sí vaciaban esa carpeta).

<img src="docs/media/es/update.gif" width="900" alt="El aviso de actualización, la descarga con su botón Cancelar y, ya instalada, la sección Novedades">

</details>

## Todas las funciones

<details>
<summary><b>Servidores</b> — crear, añadir, tipos, arrancar, apariencia, semillas, dormir</summary>

<br>

- **Todo en una ventana**: un menú lateral con **Servidores**, **Túneles**, **Novedades**, **Ajustes** y **Acerca de**. Crear o
  añadir un servidor se hace junto a la lista, y se puede dejar a medias y retomar; la configuración de un
  servidor se abre en el mismo sitio, nunca en un diálogo.
- **Varios servidores** a la vez, cada uno con su configuración y una **etiqueta de tipo** (Vanilla / Paper /
  Purpur / Fabric / NeoForge / Forge / Pumpkin / Horizon).
- **Crear un servidor** automáticamente: eliges **tipo** (cada tarjeta con el logo de su proyecto), **versión** (lista oficial de Mojang) y **puerto**,
  y aceptas el EULA de Minecraft; la app descarga el servidor correcto, prepara `run.bat` / `server.properties` e
  instala el **Java** adecuado (Temurin) si hace falta. Fabric, Forge y NeoForge usan **mods**; Paper y Purpur
  usan **plugins**. El mismo panel puede **usar una carpeta que ya existe**: reconoce el tipo, la versión de
  Minecraft y del loader, el puerto y la memoria, y no cambia nada en la carpeta.
- **Convertir uno de tus mundos en servidor** — desde los mundos de tu Minecraft, otra carpeta o un `.zip`. El servidor
  recibe una copia, con tu inventario, tu posición y las reglas del mundo, y nunca una versión más antigua que la del
  mundo. O abre **el mismo mundo** en el que juegas: la app nunca lo arranca mientras el juego lo tiene abierto, y cuando
  pulsas **Abrir en LAN** tus amigos entran por la dirección del servidor. Para eso hace falta Vanilla, Fabric, Forge o
  NeoForge en la misma versión del mundo, y no está disponible en macOS; un jugador de Bedrock no puede entrar en un
  mundo abierto en el juego.
- **Cambiar el tipo de un servidor** — a Paper/Purpur/Fabric/Forge/NeoForge o de vuelta a Vanilla,
  **conservando el mundo**, con avisos por colores de lo que puede afectar cada cambio.
- **Pumpkin (experimental)** — [Pumpkin](https://github.com/Pumpkin-MC/Pumpkin) es un servidor de Minecraft
  escrito en Rust: un ejecutable, sin Java, y con jugadores de Java y de Bedrock en el mismo servidor sin
  Geyser. La app descarga su última versión estable (verificada con las sumas de la propia release), lo
  arranca, lo para, sigue quién juega, lo despierta y lo apaga cuando está vacío, y copia su mundo. Va marcado
  como **Experimental** porque lo dice su propio proyecto: faltan partes del juego, y no carga plugins de
  Paper ni mods. En qué se distingue de los demás tipos:
  - **No se elige versión de Minecraft**: cada versión de Pumpkin sirve una (la 0.2.2 es Java 26.3).
  - **No tiene `server.properties`**. El puerto, el MOTD, el máximo de jugadores y las reglas del juego están
    en `pumpkin.toml`, que la app lee y te abre pero no reescribe. No se muestran las páginas Juego, Mundo,
    Tipo y versión, Rendimiento ni Crossplay, ni la memoria, el Java o la tienda de mods.
  - El `pumpkin.toml` que escribe la app **desactiva la telemetría anónima de Pumpkin**; actívala en el
    archivo si la quieres.
  - **Su puerto de Bedrock se elige por ti.** Pumpkin abre un puerto (UDP y TCP) para los jugadores de Bedrock,
    y por defecto es el 19132, el mismo desde el que empiezan los servidores con Geyser. Un servidor Pumpkin
    nuevo se escribe con un puerto que ningún otro servidor de la app tiene, los servidores nuevos con Geyser
    se apartan de él, y un arranque que chocaría se rechaza con una línea en la consola que nombra al otro
    servidor y propone un puerto libre, en vez de que Pumpkin se cierre y se reinicie una y otra vez. Si
    cambias `address` en `[networking.bedrock.nethernet]` de `pumpkin.toml`, la app lo sigue.
  - Todavía no se puede añadir una carpeta que ya tenga un servidor Pumpkin, y un jugador de Bedrock no puede
    despertar un Pumpkin dormido (uno de Java sí).
  - Si cambias `[logging]` en `pumpkin.toml`, la app deja de saber quién entra, lo dice en la consola y
    **no apaga ese servidor por inactividad**.
- **Horizon (experimental)** — [Horizon](https://gitlab.com/horizon-rust/horizon) es un servidor de Minecraft
  escrito en Rust que necesita muy poca memoria: unos **400 MB vacío y 580 MB al entrar un jugador**, medido en un
  PC con Windows con la Nightly del 2026-12-06. La app descarga la última Nightly de la lista firmada del proyecto,
  crea el servidor, lo arranca y lo para, copia su mundo y mide sus TPS. Es un proyecto muy joven, así que faltarán
  partes del juego. En qué se distingue de los demás tipos:
  - Horizon prepara sus archivos del juego a partir de **la copia de Minecraft 26.3 de tu launcher oficial**, sin
    cambiarla. Si el launcher no la tiene, la app descarga de Mojang lo que hace falta (unos 130 MB). El primer servidor tarda un rato y ocupa cerca de 1 GB; los siguientes los reutilizan.
  - Sus ajustes están en **`server.toml`**. Juego, Mundo, Red y el MOTD son las mismas páginas que en cualquier
    servidor, y Rendimiento tiene dos interruptores propios de Horizon; la app los guarda con el `config set` del
    propio Horizon, que comprueba cada valor. Con el servidor encendido, Horizon aplica algunos al momento y el resto al reiniciar. Una página **Protección** reúne el anticheat y el filtro de chat de Horizon: qué hace cada
    comprobación (lo impide, solo lo anota o no lo vigila), baneos, silencios y las últimas líneas de sus registros. El resto
    del archivo se cambia a mano: Avanzado lo abre. No se muestran la página de Java ni la tienda de mods.
  - Uno nuevo arranca **sin lista blanca**. Se queda en la versión con la que se creó hasta que la actualices: en
    Tipo y versión, **Actualizar** prepara la compilación más nueva, copia el mundo y pasa el servidor a ella, y se
    puede volver a la anterior.
  - Se puede añadir una carpeta que ya tenga un servidor Horizon: la app prepara su compilación más nueva y hace que
    el `server.toml` de la carpeta la use, sin tocar el mundo ni los demás ajustes. No se puede cambiar un servidor
    existente a Horizon. Solo se ha probado en Windows.
- **Memoria automática** — la app decide cuánta memoria puede usar cada servidor y le da a Java las
  opciones para que devuelva la que no necesita: un servidor vacío medido en **1 GB en vez de 3,5-4,7 GB**,
  con el mismo tick. Entre todos los servidores usan como mucho la mitad del PC, o todo menos 2 GB si es
  solo para servidores. **Manual** mantiene el mínimo y el máximo que escribas, y tus propios argumentos de
  Java siempre mandan. En Automática el techo **aprende**: baja despacio según lo que el servidor demuestra
  necesitar (nunca más de 1 GB por arranque, y solo tras tres sesiones de verdad) y sube al momento cuando se
  queda corto, y la banda dice cuánta memoria tendrá tras reiniciar. Si al propio PC le queda poca memoria
  libre, un agente diminuto dentro del servidor (incrustado en la app, sin descargas) le hace devolver memoria
  antes, empezando por los servidores vacíos, y lo suelta cuando el PC vuelve a tener hueco; se apaga desde
  Ajustes.
- **Iniciar / Detener / Reiniciar** con parada limpia que guarda el mundo; detecta y libera un **puerto
  ocupado**; **CPU, RAM, tiempo activo y puerto** en vivo. La RAM es la memoria que el servidor ocupa de
  verdad en tu PC (no el total compartido del Administrador de tareas), con lo que Java tiene en uso debajo.
- **Rendimiento** — una quinta tarjeta dice cómo lo lleva el servidor (TPS cuando se pueden medir, o Bien /
  Justo / Saturado), medido desde los primeros segundos y luego cada 30 s con spark, `tick query` o el `tps` de
  Paper sin ensuciar la consola. Los 2 primeros minutos la cifra sale en gris y sin valorar. Una
  banda de una línea aparece solo cuando algo va mal durante un rato, y *Ver soluciones* ofrece arreglos con un
  clic: bajar las distancias, darle más memoria si es la causa y el PC puede, y mods que lo aceleran sin
  cambiar el juego.
- **Tarjeta estilo Minecraft** — icono, MOTD con colores, `jugadores/máx` y señal. Su lápiz abre
  **Apariencia**: la imagen, el nombre y las dos líneas del MOTD —los 16 colores con su nombre, los recientes,
  **degradados**, negrita, cursiva, subrayado y tachado, y **cualquier color hex** en Paper y Purpur— con la
  propia tarjeta como vista previa. La barra de formato enseña lo que ya tiene el texto donde está el cursor.
- **Toda la configuración de un servidor en una página** — **Configurar** la abre dentro de la ventana,
  ordenada en Apariencia · Juego (partida, mundo) · Servidor (tipo y versión, rendimiento, red, crossplay) ·
  Automático (encendido, copias, avisos) · Avanzado, con cada ajuste de `server.properties` explicado en
  claro. Los cambios esperan en una barra que solo aparece cuando hay algo que guardar, y salir con cambios
  sin guardar se frena ahí mismo. En una ventana estrecha el índice pasa a una tira de chips.
- **Semillas** — elígela al crear el servidor, mira la real en su configuración y ábrela en el mapa de
  Chunkbase, en la versión de ese servidor, con un clic.
- **Se apaga y se enciende solo** — un servidor puede **apagarse a los N minutos sin nadie dentro** y
  **volver a encenderse cuando alguien intenta entrar**. Mientras duerme, la lista dice *«Apagado · entra para
  encenderlo»* y quien pulse Entrar recibe un mensaje mientras arranca. Hay **cuenta atrás** hasta el apagado y
  un margen tras despertar. **Antes de apagar, la app pregunta al propio servidor cuántos jugadores tiene**, así
  que un servidor con gente dentro no se apaga aunque su entrada no haya salido en la consola. Si el servidor tiene lista blanca, solo lo despiertan los nombres de la lista (u ops),
  así que los escáneres de Internet no; el nombre no se verifica hasta que el servidor arranca, y entonces este
  echa a quien use uno prestado. **PlayitProbe**, el jugador que manda Playit para buscar malware, ni despierta
  el servidor ni lo mantiene encendido. Con crossplay, un jugador de Bedrock que intente entrar también lo despierta,
  tenga lista blanca o no (su nombre no se puede leer en ese momento), se conecte su cliente de la forma
  nueva (NetherNet) o de la antigua (RakNet, que solo entra si la mantienes en la configuración de Geyser; no se espera que funcione por el túnel NetherNet); el
  primer intento se rechaza y entra unos segundos después. Por servidor y **desactivado de serie**.
- **Apaga el PC cuando se ha ido todo el mundo** — para la noche en que tus amigos están en otra zona horaria.
  Pulsa **Apagar el PC al vaciarse** junto al estado del servidor: cuando alguien haya jugado y el servidor pase
  vacío sus minutos sin jugadores (10 si no tiene), se apaga, se guarda su mundo y después se apaga el PC. Dos
  minutos antes sale una **cuenta atrás con Cancelar** en la app y en la esquina de la pantalla, aunque los avisos
  estén silenciados. Espera si hay otro servidor encendido o se está haciendo una copia de seguridad, y si un amigo
  despierta el servidor en esos dos minutos, se anula hasta que se vaya. Es **para una sola vez**: nunca se
  recuerda. En Windows no se fuerza el cierre de los programas con algo sin guardar, así que uno de ellos puede
  dejar el PC encendido; en Linux el sistema no les pregunta, así que guarda antes tu trabajo. macOS hace como
  Windows, y al activarlo te pide un permiso: deja que la app controle **System Events**. Con el PC apagado, nadie
  puede despertar un servidor.
- **Se enciende con la app, y la app con el ordenador** — marca un servidor con **Encender al abrir la app**
  y arranca cada vez que se abre el launcher; activa **Abrir con Windows** en los ajustes (al iniciar sesión
  en Linux y macOS) y el launcher se abre solo, escondido en la bandeja si quieres, así que después de
  reiniciar esos servidores vuelven y los dormidos vuelven a escuchar. Las dos cosas **desactivadas de serie**.
- **Antes de arrancar se comprueba que no falte nada** — si a un mod o plugin le falta una dependencia, se
  avisa **al darle a Iniciar**, con la opción de instalarla y arrancar. Se lee de los propios jars, así que
  funciona **sin conexión**. Para mods de Fabric y Forge/NeoForge y plugins de Paper y Purpur.

</details>

<details>
<summary><b>Mods y plugins</b> — tienda, dependencias, actualizaciones, modpack para tus amigos</summary>

<br>

- **Tienda de mods y plugins** — busca en **Modrinth** dentro de la app, ya **filtrado por el tipo y la
  versión de tu servidor**. Cada resultado trae un **resumen en lenguaje claro y en tu idioma**, y avisa cuando
  además hay que instalarlo en el cliente. La **ficha completa** (galería, versiones, dependencias, enlaces y
  mods relacionados) se abre sin salir de la app, y el **panel de Filtros** combina varias categorías.
  **Instala** con un clic y **activa/desactiva** o borra lo instalado; lo instalado tiene su propio buscador.
- **Cada resultado enseña lo que ya tienes** — el botón dice **Instalar**, **Instalado** (en verde, nada que
  hacer), **Actualizar** (hay una versión más nueva que encaja con tu servidor; un clic instala justo esa) o, si
  lo apagaste, un **Instalado** tenue con un icono de encendido que lo vuelve a activar. Funciona incluso con un
  jar que copiaste a mano, porque se reconoce por su huella. Un mod que solo funciona en el cliente dice **Al
  paquete**: va al paquete de tus jugadores, no al servidor.
- **Instalar un mod trae lo que necesita** — las librerías de las que depende (Fabric API y compañía) se
  instalan con él, también las de sus dependencias. Solo las *obligatorias*, y nunca una segunda copia.
- **Actualizaciones** — **buscar actualizaciones** dice qué hay nuevo y qué librerías faltan; se actualiza de
  uno en uno o con **Actualizar todas**. **No queda basura**: la versión vieja y cualquier otra copia del mismo
  mod (un duplicado con otro nombre, una copia desactivada) se borran, también sin conexión. Opcionalmente
  (**desactivado** por defecto, por servidor, en Encendido) las **librerías** (Fabric API y similares) se
  actualizan cada vez que enciendes el servidor a mano; los mods normales nunca se tocan sin ti, y un
  arranque tras una caída o al abrir la app no actualiza nada.
- **Limpieza sugerida** — la app avisa de lo que ya sobra: **librerías que ningún mod usa** (con el motivo,
  p. ej. «solo la usaba Litematica, que ya no está») y **mods apagados hace más de un mes**. Solo lo propone:
  marcas, pulsas y se quita; «Ahora no» lo esconde 30 días.
- **Instalar un modpack** — un servidor nuevo hecho desde un modpack de Modrinth, o un modpack añadido a un
  servidor que ya tienes, con solo los que encajan con tu loader y tu versión. Tus mods y tu mundo se quedan, lo que
  se sustituye se aparta, y los archivos que un pack no puede llevar se piden uno a uno mientras la app vigila tu
  carpeta de Descargas. Mira [Instalar modpacks](docs/articles/modpacks.es.md).
- **Manda a tus amigos un modpack listo** — un botón comprime los mods con instrucciones en su idioma. Los
  que solo hacen algo en el servidor (Geyser, Floodgate, un mod de copias) **se dejan fuera solos**, y la app
  te dice cuáles. El paquete lleva un **script para Windows, Linux y macOS** que encuentra las carpetas de
  mods —incluida cada instancia de Prism, MultiMC, CurseForge o Modrinth App—, lo copia todo y aparta lo que
  hubiera, **sin borrar nada**. Si falta Fabric, Forge o NeoForge, **se ofrece a instalarlo**, comprobando la
  descarga contra el hash publicado por el propio cargador.

</details>

<details>
<summary><b>Internet, Bedrock y otras versiones</b> — Playit.gg, Túneles, Geyser, ViaVersion</summary>

<br>

- **Abre tu servidor a Internet con Playit.gg** — conecta tu cuenta desde **Túneles** pegando un **código de
  configuración** de un solo uso. La app **crea el túnel y ejecuta el agente de Playit por ti** — **tú no
  instalas nada** — y la dirección **aparece sola** en segundos. La app no contiene ningún secreto propio (la
  credencial vive en un pequeño proxy). El panel del servidor sigue al agente dueño de su túnel, y avisa si
  ese está parado o el túnel desactivado. La tabla de túneles muestra lo mismo de cada uno.
- **Túneles** — todos los túneles de tu cuenta en una tabla: marca los que no llevan a nada, los repetidos y
  los puertos compartidos, con un botón para arreglar cada uno, y deja renombrarlos, borrarlos, desactivarlos o activarlos. Avisa en la fila cuando Playit anuncia que
  va a desactivar o borrar un túnel, y en la tarjeta de la cuenta dice lo que Playit informa que falla en la cuenta
  o en un agente (correo sin verificar, agente desactivado…) y enseña los mensajes
  del propio Playit, con un botón para resolverlos en playit.gg. Cada fila
  nombra el agente que lo lleva y dice por qué no tiene dirección. Muestra cuántos puertos usa tu cuenta, no
  crea un túnel que no quepa, enlaza a Playit Premium (con el precio que da Playit) cuando no queda ninguno y
  se actualiza sola mientras está abierta. Si ya tienes Playit instalado en el PC, la tarjeta de la cuenta dice
  si corre como servicio, está apagado o lo abriste tú a mano (se muestra como activo y no se toca). Las
  versiones recientes de Playit no dejan leer su clave: la app pide entonces los túneles al propio servicio de Playit y los
  muestra, y los cambios se hacen en playit.gg. Ese servicio no dice sus nombres:
  **Ver nombres** los lee con permiso de administrador, solo si tú quieres. En Linux tu usuario tiene que estar en el grupo `playit`; si no lo está, la
  tarjeta te da el comando.
- **Tu propia dirección** — si abriste el puerto en tu router, escribe tu IP o tu dominio en la página *Red y acceso*
  del servidor: la app la enseña, la copia, la pone en las invitaciones y la prueba en lugar de la de Playit. No abre
  el puerto por ti, y es para jugadores de Java.
- **Red de Playit** — una línea en **Túneles** dice si la red de Playit va bien y por dónde sales;
  **Ver red de Playit** abre las 22 regiones con tu ping a cada una, el centro de datos que responde y cuáles
  van redirigidas (las atiende otro centro de datos) o no responden. Tu región va marcada y **Copiar prueba
  de ping** te da un enlace para pasárselo a un amigo con lag. No hace falta cuenta.
- **Prueba de conexión** — **Probar conexión** en la tarjeta de Playit mide cada tramo por separado —tu
  servidor, tu internet (latencia, bajada y subida, con Cloudflare), el túnel de Java (o tu propia dirección) y, con crossplay, si
  Geyser acepta conexiones de Bedrock en este PC— y dice en una frase si el retraso viene de tu PC, de tu línea
  o del túnel. Los detalles técnicos (mín/media/máx,
  jitter, pérdida, pico de transmisión, muestras) están a un clic, con un informe para copiar. La parte de
  velocidad gasta hasta unos 35 MB de datos, conviene saberlo en una conexión de datos medidos.
- **Jugar también desde Bedrock** — una casilla instala Geyser y Floodgate, elige un puerto UDP libre y
  configura Geyser. El puerto de Bedrock se cambia
  en la configuración de cada servidor (Red y acceso), y nunca se le da el mismo a dos. Los jugadores de
  Bedrock salen en la lista de jugadores y en el historial con el nombre que les da Floodgate, sea cual sea el
  prefijo que pongas en su configuración (`.` por defecto, también `*` y similares). Depende del tipo de servidor:

  | Tipo | Desde Bedrock | Por qué |
  |---|---|---|
  | **Paper**, **Purpur** | **Funciona** | Los plugins solo corren en el servidor: el cliente de Bedrock no necesita nada. |
  | **Fabric** | **Funciona** | Con la casilla de contenido de mods: Hydraulic convierte lo que añaden los mods. |
  | **NeoForge** | **A veces** | Conecta, pero cualquier mod que el cliente necesite tener deja fuera a Bedrock, y Hydraulic ya no publica para NeoForge. |
  | **Vanilla**, **Forge** | **No** | Geyser no publica ninguna versión para ellos. |
  | **Pumpkin** | **Por sí mismo** | Habla Bedrock de forma nativa, así que no se instala Geyser. Su soporte de Bedrock aún está en desarrollo. |
  | **Horizon** | **No** | La app no le monta Bedrock. |

- **Bedrock sin tocar Geyser ni Windows** — la app escribe el `transport` de Geyser como `nethernet`, que es
  lo que necesitan Bedrock 26.60 y posteriores, y lo vuelve a poner si una reinstalación lo resetea (`both` se
  respeta si le diste a NetherNet un `webrtc-port` propio). **Para quien entre desde fuera de tu red**, activa el
  **túnel NetherNet** en la página Crossplay del servidor (necesita Playit; apagado por defecto): la app crea el
  túnel y configura Geyser sola, y los jugadores escriben la dirección del túnel con el puerto 19132. Playit lo
  considera experimental, ocupa un puerto UDP de tu cuenta y con él un jugador de Bedrock no puede despertar el
  servidor dormido. Aún no se ha probado desde otra red. Quienes estén en tu red, entren por VPN o con el puerto
  abierto no necesitan nada de eso. En Windows, la
  página **Crossplay** del servidor tiene una tarjeta **Firewall de Windows** que abre el puerto de Bedrock por
  TCP y UDP en todas las redes con un botón (Windows pide confirmar como administrador): el aviso que Windows
  muestra para `java.exe` suele cubrir solo la red privada, y Radmin o Hamachi cuentan como pública. Una franja
  de una línea en la página del servidor aparece solo cuando el firewall de verdad dejaría fuera a los jugadores
  de Bedrock en una red a la que estás conectado: nombra la red y ofrece el mismo botón, o abre la consola del
  firewall de Windows cuando una regla bloquea el puerto. Una red sin dirección real se ignora, y con un túnel
  NetherNet de Playit solo se mencionan las redes públicas. **No me hace falta** la oculta para ese problema.
- **Que los de Bedrock vean el contenido de los mods** — en **Fabric**, otra casilla instala Hydraulic (de
  GeyserMC) y Fabric API. Sus autores lo consideran de desarrollo muy temprano, y la app lo dice.
- **Jugar desde otras versiones de Minecraft** — una casilla instala ViaVersion y ViaBackwards (solo en
  servidores de plugins).

</details>

<details>
<summary><b>Jugadores, consola y avisos</b> — historial, consola de colores, notificaciones</summary>

<br>

- **Jugadores** — todos los que conoce el servidor en una sola lista, con su cara, en filas o en fichas:
  filtra por conectados, operadores o baneados, y da o quita OP, expulsa, banea (con un motivo que leerán y
  que queda a la vista) y desbanea sin abrir su ficha. Al banear a un operador, una casilla decide si pierde
  también el OP. El OP y los baneos también funcionan con el servidor apagado. La
  lista blanca tiene su propio interruptor: apagada deja entrar a cualquiera y guarda los nombres; añadir a
  alguien la enciende. Los servidores nuevos empiezan con ella apagada (Minecraft 26.3 la trae encendida).
- **Una ficha para cada jugador** — su skin, nivel, vida, hambre y dónde estaba la última vez que se guardó el
  mundo, y cinco páginas: un **resumen** (tiempo jugado, su puesto entre todos los del servidor, qué días y a
  qué hora juega), **bloques y objetos** (lo que mina, coloca, fabrica, rompe, recoge y tira, y los minerales que
  ha encontrado), **combate** (a qué mata y qué lo mata), **viajes y logros**, y su **actividad**, visita a
  visita, con el chat. Cada lista se abre entera, con su propio scroll. Los bloques, objetos y criaturas llevan
  la imagen del propio juego y su nombre en tu idioma, y los de un mod salen de su jar.
- **Historial de jugadores** — todos los que han entrado alguna vez, con su última conexión. Se rellena la primera vez
  con los logs antiguos, ocupa poco (500 eventos y 90 días por jugador de serie, y unos 2.000 jugadores como mucho por servidor) y se queda en tu equipo. **La IP
  no se guarda nunca.**
- **Chat** — lo que escriben tus jugadores en el juego, como una conversación, con sus caras, quién entra y quién se va,
  y una caja para contestar a todos como el servidor. Al abrirlo están los últimos 100 mensajes de días anteriores, con los mismos
  límites que el historial de jugadores. Si un plugin cambia cómo se escribe el chat en la consola, puede que la app no
  reconozca sus mensajes: siguen estando en la consola.
- **Consola legible** — cada línea con su color (errores, avisos, chat, entradas y salidas, comandos, y lo
  que dice la app aparte de lo que dice el servidor), **un filtro por categoría con su contador** y lo que
  buscas **marcado dentro de la línea**. La app **resuelve los avisos de arranque que le tocan**: activa el
  acceso nativo en Java 22+ y pregunta una vez si aceptas la descarga de BlueMap. Con una caja de comandos que
  **se completa mientras escribes**, como el chat del juego: lo que encaja en una lista con qué es cada
  opción, la más probable en gris dentro de la caja, **Tab** para aceptarla, las flechas para elegir otra y
  la sintaxis del comando debajo. Los comandos, incluidos los de mods y plugins, salen del propio `help`
  del servidor (se le pregunta sin hacer ruido la primera vez que escribes, así que su respuesta no ensucia
  la consola; sí queda en el log del servidor), los jugadores de quién está conectado y quién ha jugado, y
  un panel de **ayuda de comandos**.
- **Notificaciones** — cuando un jugador entra o sale, alguien muere (PvP), el servidor se cae, el reinicio
  automático se rinde, un servidor se apaga o se enciende solo, o abres en el juego un
  mundo que comparte un servidor. Por tipo, de forma global y **por servidor**.
  En Windows callan cuando calla el sistema: No molestar, notificaciones apagadas, un juego a pantalla completa o
  una presentación. Solo la cuenta atrás para apagar el PC sale de todas formas.
- **Cada aviso se distingue de un vistazo** — un color apagado y un icono por tipo, con lo ocurrido en la
  cabecera y el servidor en pequeño junto a la hora. Una barra en la base marca lo que queda; si dejas el
  puntero sobre la tarjeta, se detiene. Los colores se cambian en Ajustes, de una paleta pensada para el fondo
  oscuro o con el selector completo, que avisa si van a costar leerse.

</details>

<details>
<summary><b>Copias, ajustes y comodidad</b></summary>

<br>

- **Copias de seguridad del mundo** — antes de cada arranque, en cada parada y, si lo dejas puesto, cada hora
  mientras se juega; en Paper y Purpur, con el Nether y el End que guardan junto al mundo. Para copiar un
  servidor arrancado se le pide antes a Minecraft que vuelque el mundo a disco, así que la copia nunca queda
  a medias; parar el servidor espera a una copia que aún esté leyendo el mundo; y si nadie ha jugado ni tocado el mundo desde la anterior, se
  salta, también la de arrancar y la de parar, así que un servidor que se duerme y se despierta sin que entre
  nadie no acumula copias del mismo mundo. Las que haces a mano se cuentan aparte, así que el reloj nunca las
  borra. La pestaña **Copias** enseña cada montón frente a su cupo, el espacio que ocupan y cuándo toca la
  próxima, las ordena por días y marca la que la próxima copia sustituirá. **Copia ahora** y **Restaurar** con un clic. Las carpetas que hayas enlazado dentro del mundo (junction o enlace simbólico) van incluidas, y al restaurar quedan como carpetas normales.
- **Cuánto ocupa** — bajo el estado del servidor, lo que ocupa su carpeta en el disco; en
  **Configurar → Almacenamiento**, cuánto es el mundo, las copias, los mods o plugins y los registros, con un
  botón para abrir la carpeta. Se mide en segundo plano, también con el servidor encendido.
- **Ajustes dentro de la ventana** — idioma, bandeja del sistema, **añadir al escritorio**, notificaciones,
  anuncios, colores e historial de jugadores, cada cosa en su página. Se guarda al momento.
- **Novedades, también dentro de la ventana** — cada versión como un artículo con imágenes, filtros y una marca en lo que afecta a tus servidores, con la recién
  instalada ya abierta, y una marca en el menú mientras haya algo sin leer. Encima, los **avisos** que el
  proyecto puede publicar, firmados con la misma clave que las actualizaciones: una caída de Playit, un asunto
  de seguridad, un consejo. Una incidencia que sigue en marcha tiene además una banda bajo la barra de título y
  una notificación, y un aviso puede limitarse a quien usa túneles. En **Ajustes → Anuncios** eliges cómo se ve
  la marca, dónde sale la banda y de qué quieres enterarte (o desactivas los anuncios, lo que también corta las
  peticiones).
- **No estorba** — minimiza o cierra **a la bandeja** y tus servidores siguen; abrir la app otra vez recupera
  esa ventana en vez de abrir una segunda copia (si esa copia está cerrándose o colgada, una ventanita lo
  dice y la espera). También puede abrirse al iniciar sesión, directamente en la
  bandeja.
- **Presencia en Discord** — si Discord está abierto, tu perfil muestra lo que alojas: un servidor con su
  nombre, tipo, versión y jugadores; varios, solo cuántos son. Nunca la dirección ni los nombres de los
  jugadores, y nada mientras no haya ninguno encendido. Quien la vea tiene además dos botones, **Descargar la app**
  y **Ver en GitHub**. Toda la tarjeta sale en el idioma de tu app (puede que Discord no te enseñe tus botones). Se activa sola, avisa la primera vez y se apaga en
  **Ajustes → General**.
- **Se actualiza sola en las tres plataformas** — la descarga se **verifica contra su SHA-256 publicado** antes
  de instalarla, y después la sección **Novedades** cuenta qué ha cambiado.
- **Multi-idioma** — español, inglés, portugués, francés y alemán.

</details>

## Capturas

<details>
<summary><b>Ver las capturas</b></summary>

<br>

**La ventana: menú lateral, lista de servidores y uno arrancado**

![Vista principal](docs/screenshots/main.png)

**Nuevo servidor, dentro de la ventana**

![Panel de nuevo servidor](docs/screenshots/new-server.png)

**Buscador de mods y plugins**

![Buscador de mods y plugins, con el estado de cada resultado: Instalado, Al paquete, Actualizar, Instalar y apagado](docs/screenshots/mods-plugins.png)

**Gestión de jugadores**

![Gestión de jugadores](docs/screenshots/players.png)

**La ficha de un jugador**

![La ficha de un jugador: su skin, nivel, vida y posición, sus cifras, y los días y las horas a los que juega](docs/screenshots/player-profile.png)

![Los bloques y objetos de un jugador, con una de las listas abierta entera](docs/screenshots/player-blocks.png)

**Configuración del servidor**

![La configuración de un servidor, dentro de la ventana](docs/screenshots/settings.png)

</details>

## Compatibilidad

| Windows x64 | Windows ARM64 | Linux x64 | macOS (Apple Silicon e Intel) |
|---|---|---|---|
| Instalador `.exe` | Por emulación x64 | AppImage | DMG |

## Para desarrolladores

<details>
<summary><b>Compilar, documentación, datos y contribuir</b></summary>

<br>

```powershell
git clone https://github.com/JuanP-G/MC-ServerLauncher.git
cd MC-ServerLauncher
dotnet run --project McServerLauncher

# Compilación self-contained (sin que instalen nada):
dotnet publish McServerLauncher -c Release -r win-x64 --self-contained
```

Hecha con **Avalonia / .NET 10**. El instalador de Windows es **solo x64** (Inno Setup
`ArchitecturesAllowed=x64compatible`); no hay build aparte x86 ni ARM64 nativo.

**Documentación:** arquitectura, guía de contribución y la **referencia de API**, publicadas con DocFX en
**https://juanp-g.github.io/MC-ServerLauncher/docs/**.

**Explorar el código:** para orientarte antes de abrir el primer archivo, el
[artículo de arquitectura](https://juanp-g.github.io/MC-ServerLauncher/docs/articles/architecture.es.html) empieza
con dos mapas (cómo encajan las piezas y qué pasa al arrancar un servidor), y dos webs dibujan el repositorio
por su cuenta: [**DeepWiki**](https://deepwiki.com/JuanP-G/MC-ServerLauncher), una wiki por temas cuyas páginas
enumeran los archivos de los que salen y donde puedes hacerle preguntas al código, y
[**GitDiagram**](https://gitdiagram.com/juanp-g/mc-serverlauncher), un diagrama clicable de toda la app. Las dos
las escribe una IA: pueden equivocarse y los diagramas de DeepWiki no siempre se dibujan, así que cuando
discrepen del artículo de arquitectura, manda el artículo.

> **Consejo: ¿dudas sobre cómo funciona algo?** En [DeepWiki](https://deepwiki.com/JuanP-G/MC-ServerLauncher) hay un chat con
> una IA que conoce todo el repositorio y te contesta citando los archivos de donde sale cada cosa. Por ejemplo:
>
> - «¿Cómo se restaura una copia sin perder el mundo?»
> - «¿Dónde se decide cuándo se duerme un servidor?»
> - «¿Qué tengo que tocar para añadir un tipo de servidor?»

**Datos:** en `%APPDATA%\McServerLauncher\` (`~/.config/McServerLauncher/` en Linux y macOS): `servers.json`,
`settings.json`, lo que has leído en Novedades en `news-state.json`, el `java\` que instala la app, los `logs\` de consola (14 días, 50 MB al día como mucho), la `cache\` de la tienda, de los anuncios y de los jugadores (en `cache\game\`, las imágenes y los nombres del juego), lo que recuerda
el panel de limpieza en `content\`, lo que la app ha aprendido de la memoria de cada servidor en `memory\` (sus últimas 30 sesiones, y en `memory-agent-failures.json` las versiones de Java que rechazaron el agente de memoria), el agente en `playit-agent\`, el `instance.lock` que mantiene una sola copia abierta y, en Linux/macOS,
`.secret.key` con su `.secret.key.lock`. Cada servidor guarda sus copias en su carpeta `backups\`, y una carpeta oculta `.mcserverlauncher-memory\`
junto a su mundo con el log de GC (dos archivos rotativos, 16 MB como mucho) y el jar del agente de memoria con dos archivos pequeños; la copia
del mundo nunca la lee.

**Privacidad:** no se envía nada a ningún sitio para recogerlo — no hay telemetría. Lo que queda en este
equipo: el historial de jugadores (entradas, salidas, muertes, logros y, salvo que lo desactives en Ajustes →
Jugadores, el chat, con lo que escribes como servidor; 90 días por defecto, nunca IPs) y los logs de consola de arriba, que guardan **todas** las
líneas —el chat y las IPs de las líneas de conexión incluidos— digan lo que digan los ajustes del historial.
A qué servicios pide cosas la app, y qué ven además de tu IP: Mojang, Paper, Purpur, Fabric, Forge, NeoForge, Pumpkin y Horizon
(descargas del servidor; Mojang, además, el nombre de un jugador cuando lo añades a la whitelist, le das OP o lo baneas sin que el servidor lo haya visto nunca, y, la primera
vez que abres una ficha en cada versión de Minecraft, el archivo de esa versión y sus nombres en tu idioma, para las imágenes de bloques y objetos), Modrinth y GeyserMC
(mods y plugins), Adoptium (Java), GitHub (actualizaciones, y el catálogo de temas y resúmenes de la tienda, un
archivo público que se baja como mucho una vez al día), Playit (túneles; al vincular una cuenta, el código de un solo uso y la clave que devuelve Playit pasan por el
proxy propio del proyecto, un Worker de Cloudflare que añade la clave de socio y no guarda ninguna de las dos, ver `playit-proxy/`), **mc-heads.net** (la cara de cada jugador que se ve en la pestaña Jugadores y en el chat mientras lo tengas abierto, y la skin de la ficha que abras, pedidas por su nombre) y la
propia web del proyecto (`mc-server-launcher.vercel.app`, con `juanp-g.github.io` de respaldo), que sirve el
archivo firmado de [anuncios](https://juanp-g.github.io/MC-ServerLauncher/docs/articles/announcements.es.html):
una petición sin tu versión, tu idioma ni ningún identificador, una vez al arrancar y cada 5 minutos (unos cientos de bytes si nada cambió), y ninguna
si desactivas **Mostrar anuncios** en Ajustes. Qué avisos te tocan se decide en tu equipo. A **Cloudflare** solo se le pregunta cuando haces la prueba
de conexión: por la velocidad, y por el puerto que hay tras el nombre de tu túnel o de tu propio dominio.

**Flags de Java extra:** la app no tiene un campo para ellos, pero cada servidor de `servers.json` tiene
una entrada `ExtraJvmArgs` (vacía por defecto) que se añade a la línea de comandos de Java tras los flags
de memoria, para flags como los de Aikar. Si fijan la memoria (`-Xmx`, un recolector distinto de G1, cómo se
devuelve la memoria) el servidor va en modo de memoria **Manual** y la app no toca su memoria, y si configuran
`-Xlog` la app no pide su propio log de GC. Edítala con la app cerrada, porque la app reescribe el fichero
mientras funciona.

**Contribuir:** los pull requests son bienvenidos. Empieza por **[CONTRIBUTING.md](CONTRIBUTING.md)**, la
versión corta de la [guía completa](https://juanp-g.github.io/MC-ServerLauncher/docs/articles/contributing.es.html):
cómo compilar y probar, el estilo de código y la regla de que la documentación se mueve con el código, en los
dos idiomas.

</details>

## Licencia

**[MIT](LICENSE)**: úsalo, modifícalo y redistribúyelo, incluso con fines comerciales, manteniendo el aviso de
copyright. Se ofrece tal cual, sin garantías. El software de terceros está en [NOTICE](NOTICE).

*Minecraft* es una marca de Mojang Studios / Microsoft; este proyecto no está afiliado a ellos ni cuenta con su
respaldo. Los archivos del servidor, los entornos de Java, los mods y el agente de Playit.gg que descarga la
app pertenecen a sus dueños y mantienen sus propias licencias.
