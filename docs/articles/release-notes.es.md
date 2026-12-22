# Notas de versión

*(English version: [release-notes.md](release-notes.md))*

Lo que la app cuenta de una versión vive en un archivo por versión, escrito como **artículos**: cada
cambio se explica para quien le importa y para quien quiere saber cómo se hizo. La sección Novedades de
la app los muestra, y las notas de la release de GitHub se escriben desde el mismo archivo.

Todas las versiones tienen su archivo, también las antiguas: se pasaron desde su texto plano, con
etiquetas y los cinco idiomas. Las claves de recurso `Whatsnew_x_y_z` ya no existen.

## Dónde está

`McServerLauncher/Resources/Releases/X.Y.Z.json`, incrustado en la app. La versión también va al
principio de `Entries` en `Services/Changelog.cs`, con `null` en lugar de una clave de recurso.

`ReleaseNotesParser` lo lee y rechaza lo que no entiende, nombrando el campo
(`$.notes[0].changes[1].why: missing`). `ReleaseNotesTests` analiza todos los archivos, así que un
error se descubre al ejecutar las pruebas y nunca en la pantalla de una persona.

## El archivo

```json
{
  "schema": 1,
  "version": "1.23.4",
  "date": "2026-12-04",
  "notes": [ { "id": "console-utf8", "kind": "fix", "...": "..." } ]
}
```

Una versión es una lista de **notas**, una por cada cambio que merezca explicación. Las correcciones
pequeñas pueden compartir nota.

| Campo | Obligatorio | Qué es |
| --- | --- | --- |
| `id` | sí | Minúsculas, cifras y guiones. Único dentro de la versión. |
| `kind` | sí | `feature`, `improvement`, `fix` o `security`: el color y la palabra de la etiqueta. |
| `areas` | sí | Qué toca, de la lista de abajo. El filtro de Novedades y la audiencia se hacen con ellas. |
| `title` | sí | Una línea. |
| `summary` | sí | Dos frases que dicen qué cambia y por qué le importa a alguien. |
| `sections` | no | Pares `{ heading, body }`: qué pasaba, qué cambia, para quién es. |
| `steps` | no | `{ title, items }`: qué tiene que hacer la persona, en orden. Solo si tiene que hacer algo. |
| `callout` | no | Un recuadro final, `note` o `important`. Solo si la persona tiene que hacer algo o andar con cuidado; «no hay que hacer nada» no merece recuadro. |
| `audience` | no | A quién va dirigida: `{ serverType, tunnel }`. Todo campo puesto debe coincidir; sin audiencia es para todos. |
| `media` | no | Imágenes: `image`, `gif` o `compare` (un antes y un después con una barra que se arrastra). |
| `mediaLayout` | no | Cómo se colocan las imágenes: `gallery` (la de por defecto), `showcase` o `side`. Ver *Imágenes*. |
| `changes` | no | La parte técnica, abajo. |
| `prs` | no | Números de pull request. Los que nombra un cambio se añaden solos. |

Áreas: `servers`, `console`, `tunnels`, `playit`, `bedrock`, `java`, `mods`, `backups`, `performance`,
`network`, `security`, `interface`, `updates`, `docs`. Una nueva se añade a `KnownAreas` en
`ReleaseNotesParser`, para que un error de tecleo no cree una sin querer.

### Textos e idiomas

Todo texto es un objeto con un idioma por clave: `{ "es": "…", "en": "…" }`. **Español e inglés son
obligatorios**; `pt`, `fr` y `de` son opcionales y caen al inglés, la misma regla que el archivo de
avisos. Un texto en un idioma que la app no tiene se rechaza.

### La parte técnica

Cada entrada de `changes` es un archivo de la versión y responde a tres preguntas, porque el diff ya
enseña *qué* líneas se movieron:

- **what**: qué hace ahora el archivo, en una frase;
- **how**: cómo funciona, lo bastante para leer el diff sin perderse;
- **why**: qué iba mal antes, o qué se probó y se descartó.

`file` es una ruta dentro del repositorio y `status` es `new` o `modified`. `pr` une el cambio con su
pull request. La app enlaza cada archivo con su lugar en la etiqueta de la versión (`ReleaseLinks.File`),
de modo que el enlace sigue mostrando lo que salió en la versión cuando `main` ya ha avanzado, y cada
pull request con su lista de archivos cambiados.

### Imágenes

Las entradas de `media` nombran archivos por su nombre simple (sin carpetas). Un `compare` tiene `file`
(antes) y `after` (después). Todas llevan `caption`: es lo que lee un lector de pantalla.

Cada nota elige su estilo con `mediaLayout`:

| Valor | Lo que ve quien lee | Va bien para |
| --- | --- | --- |
| `gallery` | Imágenes enmarcadas con su pie, dos por fila cuando caben. Un `compare` ocupa la fila entera. | Casi todas las notas. |
| `showcase` | Una imagen grande y miniaturas debajo para cambiarla. | Varias capturas de la misma pantalla. |
| `side` | El resumen y luego cada sección con una imagen al lado, alternando de lado; en una ventana estrecha la imagen va debajo de su texto. Las imágenes que se quedan sin texto, y todo `compare`, van después como galería. | Un recorrido, una imagen por sección. |

Una imagen nunca se dibuja más grande de como se hizo, ni más alta que 420 unidades: captúrala al tamaño
al que se deba leer. Quien lee puede ampliar cualquiera dentro de la app.

### Dónde se leen las notas

Novedades muestra la lista a la izquierda y el artículo a la derecha. **Resumen** es el resumen, las
secciones, los pasos y las imágenes; **Técnico** es cada cambio con su archivo, qué, cómo y por qué, y
enlaces al archivo y a la pull request. El botón **Filtrar** despliega los chips (todo, novedades,
correcciones, seguridad, avisos, «me afecta»). «Me afecta» y la marca verde salen de `audience`: la app lo
compara con los servidores de la persona, así que un artículo sobre servidores Paper solo se marca a quien
tiene uno. Las imágenes van en `Resources/Releases/Media/X.Y.Z/` y se incluyen en la app. Una grabación que
muestra el texto de la app va en la carpeta de su idioma (`es/`, `en/`, `pt/`, `fr/`, `de/`; el inglés es el de reserva, y luego la carpeta de la versión). Un
GIF se mueve mientras su artículo está en pantalla.

## Lista de pasos de una versión

1. Crea `Resources/Releases/X.Y.Z.json`. Parte del archivo de la versión anterior.
2. Añade `(new Version(X, Y, Z), null)` al principio de `Entries`.
3. Ejecuta las pruebas: comprueban que el archivo se lee, que su nombre es su versión y que la tabla lo lista.
4. Escribe la release de GitHub desde el mismo archivo: su resumen y luego una línea por nota con sus pull
   requests.
