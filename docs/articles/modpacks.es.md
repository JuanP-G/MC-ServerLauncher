# Instalar modpacks

> Prefer English? Read the [English](modpacks.md) version.

Un **modpack** es un conjunto de mods, ajustes y a veces un mundo, preparado por otra persona para que todo
funcione junto. MC Server Launcher instala los de Modrinth, el archivo **`.mrpack`**. Hay dos formas de usarlo:

- **[Crear un servidor nuevo desde un modpack](#crear-un-servidor-nuevo-desde-un-modpack)**: la app monta el
  servidor entero.
- **[Añadir un modpack a un servidor que ya tienes](#añadir-un-modpack-a-un-servidor-que-ya-tienes)**: tus mods y
  tu mundo se quedan, y el pack se añade encima.

Sirve para packs de **Fabric, Forge y NeoForge**. Los de Quilt se rechazan porque la app no hace servidores Quilt.

## Crear un servidor nuevo desde un modpack

1. Pulsa **+ Nuevo** y elige la tercera tarjeta, **Desde un modpack**.

   ![Las tres formas de empezar un servidor](../media/es/modpack-origin.png)

2. Busca en Modrinth, o pulsa **Abrir un .mrpack** si ya tienes el archivo. Pulsa **Elegir** en el que quieras.
   La app descarga el archivo del pack y lo lee.

   ![Buscando modpacks](../media/es/modpack-search.png)

3. La pantalla de detalles sale ya rellena: el **tipo**, la **versión de Minecraft** y la **versión del loader**
   las pone el pack, así que no se ofrecen. Puedes cambiar la versión del pack (se elige la última versión
   estable), el nombre, el puerto y la memoria, y hay que aceptar el EULA de Minecraft como siempre.

   ![Los detalles de un modpack](../media/es/modpack-details.png)

4. Pulsa **Crear servidor**. La app instala la Java y el loader que hacen falta, descarga todos los archivos que
   lista el pack, comprueba cada uno con la huella que el pack declara y lo coloca todo.

En la pantalla de detalles pueden salir dos cosas:

- **Un aviso de mods que Modrinth no conoce.** Esos mods vienen empaquetados dentro del archivo, así que la app
  no puede rastrearlos hasta la página de su autor. Se instalan tal como vienen. Usa solo packs de gente de
  confianza.
- **Una nota de que el pack trae su propio mundo.** En un servidor nuevo es lo normal: pasa a ser el mundo del
  servidor.

### Cuando el modpack no viene completo

Algunos packs no pueden llevar todos sus mods. Un mod que solo se distribuye por CurseForge no se puede incluir,
así que el pack lo apunta y espera que el jugador lo descargue. Si pasa, lo ves antes de que se cree nada:

![Un modpack al que le faltan archivos](../media/es/modpack-incomplete.png)

- **Crear igualmente** crea el servidor y luego te pide los archivos que faltan de uno en uno (mira
  [Traer los archivos que faltan](#traer-los-archivos-que-faltan)). El servidor no arrancará hasta que estén.
- **Elegir otro modpack** vuelve a la lista.

## Añadir un modpack a un servidor que ya tienes

En un servidor **Fabric, Forge o NeoForge**, la pestaña **Mods** tiene un interruptor sobre la tienda:
**Mods | Modpacks**. Los servidores de plugins (Paper, Purpur), Vanilla, Pumpkin y Horizon no lo muestran, porque
no hay nada que un modpack pueda rellenar.

![El interruptor Modpacks en la pestaña Mods de un servidor](../media/es/modpack-tab.png)

1. Cambia a **Modpacks**. La lista solo enseña packs hechos para **el loader y la versión de Minecraft de tu
   servidor**. Si abres un `.mrpack` de otra clase, la app dice para qué es y qué usa tu servidor, y se para.
2. Pulsa **Elegir** (o **Abrir un .mrpack**). Sale un resumen del pack.

   ![Revisando el pack antes de añadirlo](../media/es/modpack-review.png)

3. **El servidor tiene que estar apagado.** Si está encendido, la app te pide apagarlo antes, porque un servidor
   en marcha tiene sus archivos abiertos.
4. Pulsa **Añadir al servidor**. El pack se descarga junto al servidor, se comprueba y se compara con lo que
   tienes.

Tus mods y tu mundo se quedan donde están. Si el pack cambiaría algo tuyo, te lo dice antes de escribir nada:

![Lo que cambiaría el pack](../media/es/modpack-conflicts.png)

- **Mods tuyos que se sustituirían.** Cuenta como el mismo mod si el pack trae un archivo con el mismo nombre, o
  el mismo mod con otro nombre (una versión anterior suya). Dos copias de un mod impiden que el servidor
  arranque, así que gana la versión del pack.
- **Archivos de configuración que se sobrescribirían**, por ejemplo uno de `config/` que tengáis los dos.
- **Un mundo.** Si el pack trae uno, **no se copia**. Tu servidor sigue con el suyo.

Pulsa **Continuar** para seguir o **Cancelar** para dejarlo todo como estaba. Cuando nada tuyo cambia, el pack se
añade directamente.

![El pack está añadido](../media/es/modpack-done.png)

### Deshacerlo

Lo que un pack sustituyó se **mueve, no se borra**, a `.before-modpack/<fecha y hora>/` dentro de la carpeta del
servidor, con su estructura de carpetas original. Para volver atrás, apaga el servidor, borra lo que añadió el
pack y copia de nuevo los archivos de esa carpeta a su sitio.

## Traer los archivos que faltan

Cuando un pack lista archivos que no puede llevar, la app te ayuda a conseguirlos de uno en uno:

1. Muestra **Archivo N de M** con el nombre del archivo.
2. **Abrir la página** abre la página de ese archivo en CurseForge, en tu navegador. Allí pulsas el botón de
   descarga.
3. La app vigila tu carpeta de **Descargas**. Cuando el archivo termina de bajar, lo **mueve** a la carpeta `mods`
   del servidor y pasa al siguiente.

**Dejarlo para luego** conserva la lista. La pestaña **Mods** del servidor muestra entonces una banda que dice
cuántos archivos faltan, con **Traerlos ahora** para retomarlo donde lo dejaste. La lista se guarda en la carpeta
del servidor (`.pending-pack-files.json`), así que sobrevive a cerrar la app.

Solo se piden **mods**. Los packs también listan resource packs y shaders para los jugadores; un servidor nunca
los carga, así que la app no los pide.

La app es estricta con lo que coge de Descargas. Solo mueve un archivo cuyo nombre es **exactamente** uno de los
que pidió el pack, que ha dejado de crecer y que de verdad es un `.jar` o `.zip` válido. Una descarga a medias, un
archivo con un nombre parecido o cualquier otra cosa de esa carpeta se deja en paz.

## Qué se instala y qué no

| Parte del pack | Qué hace la app |
|---|---|
| Mods con descarga indicada | Los descarga, comprueba su SHA-512 con el del pack y los instala |
| Carpetas `overrides/` y `server-overrides/` | Se copian (la segunda gana a la primera) |
| Carpeta `client-overrides/` | Se ignora: es para los jugadores |
| Mods que solo funcionan en el juego de un jugador | Se **dejan fuera**, porque basta uno para que un servidor no arranque |
| El mod *Missing Mods Checker* | Se **deja fuera**: abre una ventana y detiene el servidor, y la app pide esos archivos ella misma |
| El `server.properties` del pack | Solo se toman los **ajustes de juego** (dificultad, modo de juego, PvP, distancia de visión y similares). El puerto, el nombre, quién puede entrar, el modo online y RCON son siempre tuyos |
| `eula.txt`, operadores, whitelist, bans | Un pack nunca los escribe |
| Cualquier `.jar`, `.bat`, `.sh` o `.exe` en la raíz del servidor, y la carpeta `libraries` | Un pack nunca los escribe: son lo que lanza la app |
| Un mundo | Se conserva en un servidor nuevo; **nunca se copia** sobre uno existente |

## Seguridad

Un modpack es un archivo hecho por un desconocido, y la app lo trata así:

- **Nada de lo que viene con un pack se ejecuta nunca.** La app hace sus propias acciones limitadas: descargar,
  comprobar y mover archivos, y abrir una página de CurseForge en tu navegador. Si el pack trae un script o un
  programa auxiliar, no se ejecuta.
- Cada descarga se comprueba con la huella que declara el pack, y solo desde los servidores que un modpack usa de
  verdad. Un archivo con la huella equivocada se rechaza y el pack entero se rechaza.
- Cada ruta del pack se comprueba antes de escribir nada. Un pack que intente escribir fuera de la carpeta del
  servidor, o sobre un archivo protegido, se rechaza entero.
- Las páginas que abre la app son solo `https` de `curseforge.com`.
- Los servidores arrancan con el **modo headless** de Java activado, para que un mod no pueda abrir una ventana en
  tu ordenador. Esto vale para todos los servidores que lanza la app, no solo los de un modpack.
- Los mods del pack que Modrinth no conoce se cuentan y se avisan, como se ha explicado.

Un mod sigue siendo código que se ejecuta en tu servidor con los permisos del servidor. La app no puede saber si un
mod es dañino. Elige packs de autores de confianza.

## Límites

- Solo packs **`.mrpack` de Modrinth**. Los de CurseForge no están soportados.
- Solo Fabric, Forge y NeoForge.
- **Instala**; no actualiza. El servidor recuerda el nombre y la versión del pack, pero todavía no hay un
  «actualizar este modpack». Para pasar a una versión más nueva, añade el pack nuevo otra vez y lee la pantalla de
  cambios.
- Los packs grandes necesitan más memoria. El modo de memoria automático elige una cantidad razonable; si un pack
  grande se queda corto, súbela en los ajustes del servidor.

## Si algo falla

**La lista sale vacía o corta.** Solo enseña packs para el loader y la versión exactos de tu servidor, y solo los
que tienen parte de servidor. Prueba el buscador, o abre un `.mrpack` que hayas descargado tú.

**«Este modpack es para Minecraft X con Y, y este servidor usa...»** El archivo se hizo para otra versión u otro
loader. Un pack no se puede pasar de una versión a otra: crea un servidor nuevo desde él.

**El servidor no arranca tras añadir un pack.** Mira en la pestaña Mods si sale la banda de archivos que faltan; el
servidor no arrancará hasta que estén. Si no es eso, lee la consola del servidor: el loader dice qué mod falló.
Puedes deshacer el cambio desde `.before-modpack`.

**«No se pudo escribir un archivo del modpack».** Un archivo está en uso, casi siempre porque el servidor está
encendido. Apágalo y vuelve a intentarlo.

**¿Dónde ha ido mi mod viejo?** Si un pack lo sustituyó, está en `.before-modpack/`.
