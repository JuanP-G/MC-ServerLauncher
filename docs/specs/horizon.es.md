# Horizon como tipo de servidor: especificación y plan

Estado: 2026-12-11. Las fases 1 a 3, con la parte de README y arquitectura de la fase 6, están en la app (#264, en
una sola pull request en vez de una por fase), y la fase 4, el editor de ajustes, va detrás: las páginas de ajustes
de siempre guardan en `server.toml` con `config set`. De la fase 5, las copias usan las de la app y
actualizar y volver atrás están en Tipo y versión. La web no está hecha, y un 26.3 que falte en el launcher oficial se descarga de Mojang. Versión en inglés: [horizon.md](horizon.md) (mantener las
dos a la par).

## 1. Qué es Horizon y por qué encaja

Horizon es una reescritura de Minecraft Java 26.3 en Rust. Su servidor, `horizon-server`, no necesita Java para
ejecutarse, tiene un único archivo de ajustes (`server.toml`) y admite clientes vanilla 26.3. El motivo de
añadirlo: alojar servidores en ordenadores de gama muy baja.

- Código: https://gitlab.com/horizon-rust/horizon (LGPL-3.0 o posterior; el código antiguo, también MIT).
- Web: https://playhorizon.dev
- No es oficial ni está afiliado a Mojang o Microsoft. Sin plugins ni mods de Java. Solo Minecraft 26.3.

**Historia.** GitHub dejó de mostrar `horizon-rust` hacia el 24 de noviembre de 2026. El proyecto se mudó a GitLab
y a su propio servidor de descargas, `dl.playhorizon.dev`. La primera versión de esta hoja estuvo en espera hasta
entonces.

## 2. Distribución

- Solo hay compilaciones **Nightly**, con etiqueta `nightly-<fecha>-<commit>`. No existe canal estable.
- `https://dl.playhorizon.dev/dist/releases.json` es un sobre: un `payload` en base64 y `signatures` Ed25519 en
  base64, cada una sobre `horizon dist v2 releases\n` seguido de los bytes del payload.
- Clave de las releases (de `packaging/server/releases-list-keys.txt`):
  `m++JJAsVOqwwVfOArWR4yvwctB7mxJbeapvFs2ZcUfw=`.
- El payload lleva `format` 2, `role` `releases`, `epoch`, `seq` (solo sube), `issued_at`, `bases`
  (`https://dl.playhorizon.dev/{tag}/{file}`) y `tags`, cada una con sus `files` (`name`, `sha256`, `size`).
- El 7 de diciembre la lista ofrecía dos nightlies (3 y 6 de diciembre). La del 22 de noviembre ya no estaba, así
  que una compilación fijada dentro de la app dejaría de poder instalarse.
- El proyecto dice que el esquema aún se está construyendo: una clave raíz firma archivos de "roles" que nombran
  las claves de las releases. La app fija la clave de las releases; si Horizon la cambia, hará falta actualizar la
  app y esta debe decirlo.

| Plataforma de la app | Archivo | Estado |
|---|---|---|
| Windows x64 | `horizon-windows-x64.zip` (84 MB) | **Probado** |
| Linux x86-64 | `horizon-server-linux-x86_64.tar.gz` | En la lista firmada, sin probar |
| macOS Apple silicon | `horizon-macos-arm64.zip` | **No está en la lista firmada** del 7 de diciembre: no se ofrece |
| macOS Intel | `horizon-macos-x64.zip` | **No está en la lista firmada** del 7 de diciembre: no se ofrece |

El archivo de Windows trae `horizon-server.exe`, `horizon-prepare.exe` y `horizon-client.exe`. El servidor es un
supervisor que arranca `horizon-client.exe` como motor, así que hace falta el archivo entero (unos 220 MB
descomprimido). Hay que comprobar qué plataformas ofrece de verdad la lista firmada antes de mostrar el tipo en
ellas.

## 3. Resultados de la fase 0 (7 de diciembre de 2026, `nightly-2026-12-06-11cd443`, Windows x64)

Carpeta aislada, solo 127.0.0.1, cada descarga comprobada por hash y firma de la lista verificada.

| Pregunta | Resultado |
|---|---|
| Preparación | Unos **30 s** con Java 25. 280 MB de archivos preparados más 404 MB de trabajo en `.local`. |
| Qué necesita | El `server.jar` 26.3, el cliente, el JSON de versión, las librerías y los assets (leídos del launcher oficial). |
| JSON de versión | **Falló al principio.** Mojang republicó la 26.3 ese día y la compilación no conocía la copia del launcher. Funciona descargando de Mojang el JSON que fija `research-lock.json` y pasándolo con `--version-json`. |
| Progreso | `--progress json`: `{"fraction": 0..1}`, `{"message": ...}`, `{"error": ...}`. |
| Arranque | **Unos 4 s**, en el primer y el segundo arranque. La compilación de noviembre tardó 119 s; no sabemos a qué se debe la diferencia. |
| Línea de listo | La de vanilla: `Done (3.688s)! For help, type "help"`. Las respuestas a comandos empiezan por `System chat: `. |
| Memoria | De 340 a 358 MB (proceso motor), **sin jugadores y sin ningún chunk cargado**. Es un mínimo, no una cifra con carga. |
| En reposo | El servidor se pausa solo cuando está vacío. |
| Estado | `status --json`: `phase`, `pid`, `engine_pid`, `sample.rss_bytes`, `sample.cpu_percent`, `sample.game.tps`, `mspt`, `paused`, `players`. |
| Comandos | `cmd list`, `players --json`, `backup`, `backups --json` funcionan. Una copia tardó menos de 1 s. |
| Parada | `stop` por la entrada estándar guarda y sale con código 0 en menos de 1 s. |
| Capacidades | `horizon-prepare --launch-api` imprime en JSON las opciones admitidas y las versiones de Minecraft y Java. |

Pendiente: que entre un cliente real, un equipo modesto, carga con jugadores y plataformas distintas de Windows x64.

## 4. Decisiones

| Tema | Decisión |
|---|---|
| Archivos del juego | La app automatiza la preparación; el usuario ve el progreso. |
| Canal de descarga | **Lista firmada de releases** (7 de diciembre; sustituye a "nightly fijada por hash"). Se verifica la firma y después el SHA-256 y el tamaño de cada archivo. Se rechaza una lista con un `seq` menor que la última aceptada. |
| Ed25519 | .NET no trae verificador: se añade `BouncyCastle.Cryptography`. |
| Alcance de la v1 | Completo: editor de `server.toml`, copias y restauración, actualización y vuelta atrás, TPS y RAM. |
| Cliente de Mojang | Usar una 26.3 completa del launcher oficial; si no, descargar de Mojang con su SHA-1. El JSON de versión es siempre el fijado, descargado por SHA-1. |
| Tipo | `Native`, `Experimental` con aviso, familia `None`, crossplay `None`. |

## 5. Riesgos

1. **Cambia deprisa.** Cualquier nightly puede cambiar el comportamiento, y la app instala compilaciones que aquí
   nadie ha probado. Conservar la anterior para volver atrás y hacer copia antes de actualizar.
2. **Un único servidor de descargas, el del proyecto.** Si `dl.playhorizon.dev` cae no hay otra fuente. Los
   servidores ya instalados deben seguir funcionando sin conexión.
3. **Un cambio de clave** impide instalar hasta que se actualice la app.
4. **Mojang republicando** el JSON de versión: resuelto descargando el fijado.
5. **"Gama muy baja" sin demostrar** hasta medir en un equipo modesto con jugadores.
6. **Disco:** unos 900 MB por versión de Horizon (binarios, recursos y archivos de trabajo). Se comparte entre
   servidores, una copia por versión, nunca una por servidor.
7. **Licencia:** LGPL-3.0 o posterior. La app descarga del servidor del proyecto y no redistribuye nada.
8. **Los archivos de Mojang** no se publican ni redistribuyen; el usuario acepta el EULA antes de ejecutar nada.

## 6. Diseño en la app

- `Services/HorizonReleases.cs`: descargar la lista, verificar la firma, rechazar retrocesos y elegir la nightly
  más nueva con archivo para esta plataforma. `Services/HorizonInstall.cs`: descarga con control de tamaño y hash,
  extracción segura y una carpeta por versión.
- `Services/HorizonPrepareService.cs`: JSON de versión fijado en `research-lock.json`, `server.jar`, archivos del
  launcher o descargas, Java 25 y `horizon-prepare --progress json`.
- `Services/HorizonConfig.cs`, `HorizonControl.cs`, `HorizonConsole.cs`: `server.toml`, la CLI y la lectura de la
  consola.
- `ServerType.Horizon` al final del enum (es un formato de archivo).

Valores que la app escribe en `server.toml`:

- `panel.bind = ""`: el puerto fijo 8130 choca con un segundo servidor.
- `backups.every = "0"` mientras la app programe sus propias copias. En la fase 5 se decide si usar en su lugar
  `backup` y `restore` de Horizon.
- El anticheat y el filtro de chat vienen activados y no son vanilla: se muestran en el editor. Hecho como una página Protección propia (interruptores, modo y baneo de cada comprobación,
  silencios y los registros); `config set` no admite esas claves, así que la app escribe sus líneas y comprueba el archivo con `config`.
- No editar nunca `server.properties`; el servidor lo reescribe desde `server.toml`.
- No llamar a `horizon-server update` ni `rollback`: las versiones las gestiona la app.
- Parar con `stop` por la entrada estándar o con `horizon-server stop`, nunca matando solo el supervisor. Contar la
  memoria de los dos procesos.

## 7. Plan (un PR por fase)

El tipo no aparece en la app hasta que se fusione la fase 3, para que nadie pueda crear un servidor que no arranca.

| Fase | Contenido | Hecha cuando |
|---|---|---|
| 0 | Prueba | Hecha (sección 3). |
| 1 | Lista de releases, firma, descarga e instalación. Sin interfaz. | Pasan las pruebas: firma, retroceso, plataforma, hash, tamaño, rutas peligrosas. |
| 2 | Preparación. Sin interfaz. | Desde cero queda preparada una carpeta de recursos; un fallo la deja limpia. |
| 3 | Tipo, selector, textos en cinco idiomas, arranque, consola, estado | Crear, arrancar, entrar con un cliente 26.3 real y parar. |
| 4 | Editor de configuración en el detalle del servidor | Los cambios se guardan y se aplican al reiniciar. |
| 5 | Copias, actualización y vuelta atrás | Restauración y vuelta atrás probadas. |
| 6 | README, arquitectura y web, en los dos idiomas | La documentación coincide con la app. |

## 8. Fuera de alcance

Los mods nativos de Horizon, su panel web, proxies, integración con Discord, Bedrock, clientes 26.2, Linux ARM, y
su cliente y launcher.

## 9. Fuentes

- https://gitlab.com/horizon-rust/horizon (`docs/hosting.md`, `docs/server.md`, `docs/security.md`,
  `packaging/server/install.ps1`)
- https://playhorizon.dev/docs/hosting
- https://dl.playhorizon.dev/dist/releases.json
