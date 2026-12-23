# Actualizaciones firmadas

> Read this in [English](signing.md).

Cómo sabe la app que una actualización la ha publicado quien mantiene el proyecto, y qué hacer cuando la
clave que lo demuestra se pierde, se filtra o toca cambiarla. La misma clave firma el archivo de
[anuncios](announcements.es.md), que tiene [su propia sección](#avisos-firmados) más abajo. Seguimiento en
[#33](https://github.com/JuanP-G/MC-ServerLauncher/issues/33).

## Por qué un checksum no bastaba

El actualizador descarga el paquete de la release de GitHub y lo compara con un checksum
(`SHA256SUMS.txt`, o `<paquete>.sha256`) que viene **de la misma release**. Eso detecta una descarga
dañada o truncada. No detecta una cuenta o una release comprometidas: quien pueda subir el paquete puede
subir también su hash, y en Windows el instalador se ejecuta después en silencio y con elevación.

Una firma cierra ese hueco porque la clave que la hace **no vive en GitHub**.

## Qué se firma y cómo se comprueba

| | |
| --- | --- |
| Algoritmo | ECDSA sobre P-256 con SHA-256 |
| Qué se firma | Un mensaje corto con el formato, la **versión**, el **nombre del archivo** y el SHA-256 del paquete (más abajo), para el `.exe`, el `.AppImage` y cada `.dmg` |
| Dónde está la firma | Un asset `<paquete>.sig2` en la misma release: la firma DER, en base64, como texto |
| Dónde está la clave pública | En la app: `UpdateSignature.TrustedKeys` (SubjectPublicKeyInfo, base64) |
| Dónde está la clave privada | En el equipo de quien mantiene el proyecto, cifrada, fuera del repositorio y de GitHub |

ECDSA P-256 es lo que trae .NET, así que el camino de actualización **no añade ningún paquete**, y es lo
que producen `openssl` y `cosign`, así que cualquiera puede comprobar una release a mano (más abajo).

En `AppUpdateViewModel.UpdateNow`, por medio de `AppUpdateCoordinator`, antes de instalar nada:

1. Se leen el checksum y la firma. **Los dos son obligatorios**: si falta alguno o no se puede leer, la
   actualización se rechaza y se abre la página de la release, como ya pasaba con el checksum.
2. Se descarga el paquete y se comprueba su checksum.
3. `UpdateSignature.Verify` comprueba la firma contra cada clave de confianza. Si ninguna la acepta, el
   paquete se borra, se avisa al usuario y se abre la página de la release. No se instala nada.

`Verify` nunca lanza una excepción por una entrada mala: el archivo de firma se descarga del mismo sitio
donde escribiría un atacante, y un fallo sería una forma de saltarse la comprobación.

La verificación se hace al descargar el paquete, y el archivo espera después en una carpeta temporal donde
el usuario puede escribir. Por eso el SHA-256 que cubre la firma viaja con él (`VerifiedPackage`) y se
comprueba otra vez en el momento de ejecutarlo: en Windows lo hace `UpdateHelper`, que mantiene el
instalador abierto mientras calcula el hash y lo lanza, y en Linux sobre la copia que se va a instalar. Es
el hash firmado y no el del archivo de checksums, que no va firmado. La firma no se repite ahí: demuestra
quién publicó la release, y la segunda comprobación demuestra que el archivo que se ejecuta es el que se
demostró. Ver [Arquitectura](architecture.es.md).

### El mensaje firmado

La firma no es de los bytes del paquete solos sino de cuatro líneas, unidas con `\n` y sin nada después de
la última (`UpdateSignature.SignedMessage` y `tools\signing\sign-package.ps1` arman el mismo texto):

```
mcsl-update-v1
1.21.2
MC-ServerLauncher-Setup-1.21.2.exe
<el SHA-256 del paquete, en minúsculas>
```

Con la versión dentro, una release antigua que se firmó bien en su día no verifica cuando se vuelve a
ofrecer bajo una etiqueta más nueva (la etiqueta la elige quien tiene permiso de escritura), y con el
nombre del archivo dentro, la firma del `.dmg` no vale como la del `.exe`. La primera línea nombra el
formato, para que un formato posterior no se confunda con este.

`sign-package.ps1` solo firma lo que puede ser un paquete: antes de pedir la contraseña rechaza un
archivo de menos de 1 MB o que empiece por `mcsl-`, como los mensajes que verifica la app. Con varios
archivos, si rechaza uno no firma ninguno.

### El `.sig` anterior

Las apps en la 1.21.1 leen `<paquete>.sig`, una firma de los bytes del paquete solos, y no saben nada de
`.sig2`. Hasta la 1.24.0 cada release publicaba **los dos**, para que esas apps pudieran seguir
actualizándose. Desde la release siguiente a la 1.24.0 solo se publica `.sig2`: una app que siga en la
1.21.1 no encuentra el `.sig`, rechaza la instalación silenciosa y abre la página de la release, desde la
que se puede descargar la versión nueva a mano. Las apps posteriores a la 1.21.1 leen solo `.sig2` y
nunca recurren a `.sig`: si lo hicieran, quitar un asset rebajaría la comprobación a la más débil.

## Publicar una release

1. `publish.ps1` construye el instalador y, si existe la clave, lo firma: `dist/…Setup-X.Y.Z.exe.sig2`.
   Adjúntalo a la release junto al `.exe` y al `SHA256SUMS.txt`.
2. Publicar la release dispara los workflows de Linux y macOS, que adjuntan el AppImage, los dos `.dmg` y
   sus `.sha256`. **No pueden firmar**: eso pondría la clave en GitHub.
3. Cuando terminen, ejecuta `tools\signing\sign-release.ps1 -Tag vX.Y.Z`. Espera a los paquetes, los
   descarga, comprueba cada uno (abajo), imprime los hashes, pide una vez la contraseña de la clave, los
   firma y sube los `.sig2`. Con `-CheckOnly` se para tras las comprobaciones y no firma nada.

Antes de firmar, el script exige a cada paquete que coincida con su `.sha256` (la descarga está entera)
**y** que su hash esté en el log del workflow que lo construye, en una ejecución de esa etiqueta o en una
lanzada a mano desde `main`. El `.sha256` sale de la misma release que el paquete, así que por sí solo
dejaría firmar un archivo cambiado en la release. GitHub guarda los logs 90 días: pasado ese plazo una
release no se puede volver a firmar sin reconstruirla.

Entre el paso 2 y el 3 (unos cinco minutos) quien pulse Actualizar en Linux o macOS irá a la página de
la release en vez de actualizarse: el fallo seguro.

Los dos workflows construyen desde la etiqueta de la release, también al lanzarlos a mano (*Run
workflow*, con la etiqueta). **No sustituyen un paquete firmado**: una build nueva no coincidiría con su
firma. Para reconstruirlo a propósito, borra su `.sig2` (y su `.sig`, en las releases hasta la 1.24.0) de
la release, lanza el workflow y vuelve a firmar.

Este flujo firma **lo que GitHub Actions construyó**. La comprobación del log no sirve si el repositorio o
un workflow estaban manipulados al construir, así que si dudas alguna vez de la build, mírala antes de
escribir la contraseña.

## Avisos firmados

El archivo del que la app lee sus [anuncios](announcements.es.md) (`web/news.json`) se firma con la
**misma clave** y se comprueba contra las mismas `UpdateSignature.TrustedKeys`, pero con otra cabecera, así
una firma de un instalador no vale como la del archivo ni al revés:

```
mcsl-news-v1
<el SHA-256 del archivo, en minúsculas>
```

`UpdateSignature.NewsMessage` y `tools\signing\sign-news.ps1` arman las mismas dos líneas, unidas por `\n`
y sin nada tras la última. La firma, en base64, está en `web/news.json.sig`. No lleva versión ni nombre de
archivo porque el archivo no es un paquete; lo que impide que se sirva otra vez uno viejo es el número
`seq` de dentro, que la app nunca acepta menor que el más alto que ha visto.

Lo que se firma son los **bytes tal cual están**, no el JSON leído y vuelto a escribir. Es el único sitio
donde una firma puede romperse sin que nadie toque el archivo: quien contribuya a este repositorio puede
tener git convirtiendo los finales de línea (`core.autocrlf`), y una firma hecha sobre una copia CRLF no
verifica sobre la LF que se publica. `.gitattributes` marca `web/news.json` y su `.sig` como `-text` para que git no
toque ninguno, y `sign-news.ps1` se niega a firmar un archivo con retorno de carro o con marca de orden de
bytes.

La app comprueba la firma **antes** de leer nada, y vuelve a comprobar la copia guardada cada vez que la
lee. Lo que puede hacer un aviso está limitado por diseño: es texto y un enlace a cinco sitios; nunca
ejecuta ni descarga nada. La lista completa de lo que se comprueba está en
[Anuncios](announcements.es.md#cómo-se-comprueba).

No hay una segunda clave. Cuando se [cambia la clave](#cambiarla), firma los avisos con la que confían todas
las apps instaladas: durante un cambio es la **vieja** hasta el paso 4, porque las apps anteriores a la
release N no llegan a conocer la nueva y mostrarían *No se pudo comprobar si hay avisos*.

## La clave

Se crea una vez con `tools\signing\new-key.ps1`. Pide una contraseña (12 caracteres como mínimo), escribe
la clave privada cifrada en `%USERPROFILE%\.mcsl-signing\` (o en `MCSL_SIGNING_DIR`) e imprime la clave
pública que hay que pegar en `UpdateSignature.TrustedKeys`.

Quien copie ese archivo puede probar contraseñas contra él todo el tiempo que quiera, así que lo protegen
dos cosas. Cada intento cuesta 600.000 vueltas de PBKDF2 (OpenSSL usa 2.048 si no se le dice), y la
contraseña debe ser **aleatoria**: la de un gestor de contraseñas, o cinco palabras elegidas al azar. Una
más larga pero adivinable no es mejor.

Una clave creada antes de esto usa el valor por defecto. `tools\signing\reencrypt-key.ps1` la pasa a
600.000 vueltas (`-NewPassword` cambia además la contraseña). La clave no cambia, así que no hay que volver
a firmar nada; después renueva tu copia de seguridad.

Guarda una **copia de seguridad fuera del equipo** (un adjunto en un gestor de contraseñas, un disco
cifrado). Si la clave se pierde, todas las apps instaladas siguen confiando en ella y no se puede firmar
nada con ella: nadie podría actualizar desde la app y todos tendrían que reinstalar a mano.

### Cambiarla

`TrustedKeys` es una lista para poder sustituir una clave sin dejar a nadie atrás. Una app instalada solo
confía en las claves con las que se publicó, así que el orden importa:

1. Crea la clave nueva (en otro `MCSL_SIGNING_DIR`; el script se niega a sobrescribir).
2. **Release N**: `TrustedKeys = [nueva, vieja]`, y los paquetes se firman con la clave **vieja**, porque
   las apps que van a instalar la N solo confían en esa.
3. **Release N+1**: firmada con la **nueva**. Las apps que estén en la N confían en las dos.
4. Cuando ya no quede nadie en la N−1 o anteriores, quita la clave vieja de la lista.

### Si la clave se filtra

Las apps instaladas siguen confiando en ella, así que quien la tenga puede firmar una actualización que
aceptarían. La única solución es una release que la quite de `TrustedKeys`, firmada con la última vez que
se use la clave filtrada, así que hay que sacarla rápido; publica además un aviso de seguridad. Por eso la
clave va cifrada y fuera de GitHub. Hasta entonces, quien la tenga podría firmar también avisos falsos;
son texto y un enlace a cinco sitios, mucho menos que una actualización, pero llegan a todas las apps
instaladas.

## Lo que esto no cubre

- **Las versiones anteriores a la primera firmada** (la 1.21.1, publicada el 2026-10-24, es la primera)
  no comprueban nada. La protección empieza con la actualización *posterior* a la que lleva la clave;
  instalar esa primera sigue dependiendo del checksum.
- **Las apps en la 1.21.1** comprueban el `.sig` anterior, que no va atado a ninguna versión. Las
  releases posteriores a la 1.24.0 ya no lo publican, así que esas apps no pueden actualizarse solas
  (abren la página de la release), pero una release antigua hasta la 1.24.0, bien firmada, seguiría
  pasando para ellas. Las apps que leen `.sig2` no se ven afectadas.
- **Authenticode** (firmar el `.exe` de Windows con un certificado de código, lo que además quita el aviso
  de SmartScreen) es un paso aparte y opcional que **no está hecho**. Necesita un certificado que no es
  gratuito, salvo programas para proyectos de código abierto.
- **La app de macOS solo lleva firma ad hoc**, como dice el workflow; la notarización necesita una cuenta
  de Apple Developer.
- **Lo que firma quien mantiene el proyecto es lo que produjo la build.** Una firma demuestra quién
  publicó, no que la build estuviera limpia.
- **La frescura de los avisos.** Una firma demuestra quién escribió `news.json`, no que sea el último;
  `seq` impide que se sirva un archivo más viejo tras haber visto uno más nuevo, pero quien pueda
  bloquear la red puede dejar a una app con el último que vio.

## Comprobar una release a mano

Con la clave pública escrita en un PEM (`BEGIN PUBLIC KEY`, el base64 de `UpdateSignature.cs` cortado en
líneas de 64 columnas, `END PUBLIC KEY`):

```bash
V=1.21.2; F=MC-ServerLauncher-x86_64.AppImage
printf 'mcsl-update-v1\n%s\n%s\n%s' "$V" "$F" "$(sha256sum "$F" | cut -d' ' -f1)" > message.txt
base64 -d "$F.sig2" > sig.der
openssl dgst -sha256 -verify public.pem -signature sig.der message.txt
```

Imprime `Verified OK` cuando el paquete es el que se firmó, para esa versión y ese nombre.

### Comprobar el archivo de avisos a mano

La misma clave pública, sobre el archivo exactamente como lo sirve la web (descárgalo con `curl -o`, que no
cambia nada):

```bash
F=news.json
curl -fsS -o "$F" https://mc-server-launcher.vercel.app/news.json
curl -fsS -o "$F.sig" https://mc-server-launcher.vercel.app/news.json.sig
printf 'mcsl-news-v1\n%s' "$(sha256sum "$F" | cut -d' ' -f1)" > message.txt
base64 -d "$F.sig" > sig.der
openssl dgst -sha256 -verify public.pem -signature sig.der message.txt
```

Repítelo con `https://juanp-g.github.io/MC-ServerLauncher/news.json` tras publicar un aviso: las dos
direcciones tienen que servir los mismos bytes, y un CRLF en cualquier parte del archivo se nota aquí como un
fallo.
