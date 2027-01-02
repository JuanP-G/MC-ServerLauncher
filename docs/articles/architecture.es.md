# Arquitectura

> Prefer English? Read the [English version](architecture.md).

MC Server Launcher es una app de escritorio en **Avalonia / .NET 10** que sigue el patrón **MVVM**
(con [CommunityToolkit.Mvvm](https://learn.microsoft.com/dotnet/communitytoolkit/mvvm/)) y el tema
Fluent de [Avalonia](https://avaloniaui.net/) (multiplataforma). Gestiona uno o varios servidores de Minecraft sin
archivos `.bat`, ventanas de consola ni editar configuración a mano.

## Vista general

Cómo encajan las piezas. Una flecha se lee *usa*, y cada caja nombra las clases reales que hacen ese
trabajo, así que cada nombre es algo que se puede buscar. El azul es la ventana, el verde los servicios,
el amarillo lo que se guarda en disco y el morado Internet. Las secciones siguientes explican las piezas
una a una.

```mermaid
flowchart LR
    win["MainWindow<br/>MainViewModel"]
    svm["ServerViewModel<br/>uno por servidor"]
    store[("La carpeta de datos de la app<br/>servers.json · settings.json<br/>players/")]
    upd["UpdateService<br/>SelfUpdater"]
    jar["ServerJarInstaller<br/>servidor nuevo, tipo nuevo"]
    run["ServerProcessManager<br/>JavaService · PortService<br/>el proceso java"]
    protect["BackupCoordinator<br/>WorldBackupService<br/>LiveWorldBackup"]
    content["ModrinthService<br/>ModDependencyService<br/>CleanupAdvisor"]
    online["PlayitApiService<br/>PlayitAgentRunner<br/>CrossplayService"]
    wake["WakeOnDemandListener<br/>NetherNetWakeListener<br/>RakNetWakeListener"]
    hist["PlayerHistoryStore"]
    folder[("La carpeta del servidor<br/>mundo · mods · copias")]
    web["Mojang · Paper · Purpur<br/>Fabric · Forge · NeoForge<br/>Pumpkin · Adoptium (Java)"]
    mr["Modrinth · GeyserMC"]
    pl["Playit.gg<br/>a través de playit-proxy"]
    gh["Releases de GitHub"]

    win --> svm
    win --> store
    win --> upd --> gh
    win --> jar --> web
    svm --> run --> folder
    run --> web
    svm --> protect --> folder
    svm --> content --> mr
    svm --> online --> pl
    online --> mr
    svm --> wake
    svm --> hist --> store

    classDef ui fill:#dbeafe,stroke:#2563eb,color:#0f172a
    classDef svc fill:#dcfce7,stroke:#16a34a,color:#0f172a
    classDef disk fill:#fef9c3,stroke:#ca8a04,color:#0f172a
    classDef net fill:#f3e8ff,stroke:#9333ea,color:#0f172a
    class win,svm ui
    class upd,jar,run,protect,content,online,wake,hist svc
    class store,folder disk
    class web,mr,pl,gh net
```

El primer mapa partió del que [GitDiagram](https://gitdiagram.com/juanp-g/mc-serverlauncher) generó por su
cuenta; se completaron las conexiones que dejó fuera y se comprobó cada flecha contra el código. Lo que
pasa al arrancar un servidor tiene su propio mapa en [Arrancar un servidor](#arrancar-un-servidor).

**El stack**: con qué está hecha cada capa y cómo se hablan. La [versión interactiva](https://juanp-g.github.io/MC-ServerLauncher/docs/diagrams/index.es.html) deja tocar cada pieza para ver sus archivos y tests, y trae los diagramas de secuencia de las funciones principales.

[![El stack](../diagrams/img/stack.es.svg)](../diagrams/img/stack.es.svg)

## Capas

El proyecto (`McServerLauncher/`) está organizado por responsabilidad:

| Carpeta | Responsabilidad |
|---|---|
| `Models/` | Datos puros: configuración persistida (`ServerConfig`), ajustes (`AppSettings`), enums (`ServerState`, `PlayitState`). Dos subcarpetas guardan las formas que vienen de fuera: `Modrinth/` (lo que devuelve la API) y `Store/` (lo que enseña la tienda, independientemente de su origen). |
| `Services/` | Toda la lógica sin interfaz: procesos, archivos, red, Java, Playit, puertos, etc. Cada servicio es una clase pequeña y centrada. |
| `Imaging/` | Lo que se lee como imagen o como color, sin nada en pantalla: `ImageCache` (las imágenes de la tienda), `PlayerHeads` (la cara de un jugador desde mc-heads.net, de cuatro en cuatro y solo para nombres que pueda tener una cuenta de Java), `PlayerBust` (la cabeza y los hombros de su ficha, montados con su skin), `GameArt` (la imagen de un bloque, un objeto o una criatura, sobre `GameCatalog`), `GifFrames` (un GIF animado, imagen por imagen), `PictureFit` (hasta qué tamaño se dibuja la imagen de un artículo) y `ColorPalette` (las muestras del selector y cuánto se lee un color). |
| `ViewModels/` | El estado y los comandos a los que se enlaza la interfaz (`MainViewModel`, `ServerViewModel` y uno por zona de su página, uno por panel: `ServerModsViewModel`, `ServerBackupsViewModel`, `ModDetailsViewModel`, y uno por sección de la ventana: `TunnelsViewModel`, `SettingsViewModel`). Estado enlazable y `RelayCommand`s, no controles de Avalonia. |
| `Views/` | Las ventanas, los diálogos y las secciones de la ventana principal en `.axaml` (XAML de Avalonia), y su code-behind ligero. |
| `Localization/` | El sistema de traducción (`Localizer` + la extensión de marcado `{loc:Loc}`). |
| `Behaviors/` | Comportamientos adjuntos: `AutoScrollBehavior` (la consola y el chat siguen la última línea mientras se esté abajo del todo), `ResetScrollBehavior` (una lista vuelve arriba cuando su contenido se *sustituye*, no cuando se añade), las dos sobre `ItemsSourceWatcher` (los cambios de la colección que muestre la lista en cada momento), el color del MOTD en `MinecraftMotd` y el Markdown en `MarkdownBody`. |
| `Controls/` | Controles propios: `Sparkline` para las mini-gráficas de CPU/RAM, `PlayCalendar`, `HourBars` y `ShareBar` (los días que jugó alguien, las horas, y cuánto es una cosa respecto a la que más), `CardGridPanel` (tarjetas de un mismo tamaño, tantas por fila como quepan), `MarqueeText` para los nombres que se deslizan cuando no caben, `ButtonBar` (la barra del panel de servidor nuevo: la casilla del centro pasa a su propia fila si los textos no caben), y las marcas que viajan por los menús (`SlidingIndicator`, `TabUnderline`, `SelectionMarker`). |
| `Converters/` | En qué convierte un enlace un valor: `BoolOpacityConverter`, `ConsoleBrushConverter` y `ConsoleHighlightConverter` (el color de una línea de consola y el resaltado de lo buscado), `NoticeBrushConverter` (el fondo del aviso de instalación), `StepStateConverters` (el color del veredicto de la prueba de conexión) y `WholeNumberConverter` (un ajuste `int` hacia un `NumericUpDown`, cuyo valor es un `decimal?` que es nulo mientras la caja está vacía). Solo los usan las vistas. |
| `Styles/` | `Shared.axaml`: los estilos que necesita más de una vista (`Border.card`, `Border.tile`, el texto de las estadísticas, los botones secundarios…), y `Motion.axaml`: todo el movimiento de la app. Los dos se incluyen desde `App.axaml`. |
| `Resources/` | `Strings*.resx` (traducciones), `app.ico` y los dos archivos de datos de la tienda (`store-tags.json`, `store-summaries.json`). |

> **Los view models pequeños** cuelgan de esos: `PlayerHistoryViewModel` (anota lo que hacen los
> jugadores desde la consola del servidor y muestra la ficha de cada uno;
> lo construye `ServerPlayersViewModel` como `History`), `PlayerListViewModel` (la lista única de la pestaña
> Jugadores, como `List`: todos los del historial, de `usercache.json` o de cualquier lista del servidor, con
> filtros, buscador, de treinta en treinta, en filas o en fichas), `PlayerRowViewModel` (un jugador y lo que se
> le puede hacer; el mismo objeto en la lista, la lista blanca y la ficha, y se conserva entre refrescos para
> no perder un motivo de baneo a medio escribir), `PlayerDetailsViewModel` (la ficha abierta: lee una vez los
> archivos del mundo, fuera del hilo de la interfaz, y da a cada página lo suyo), `StatListViewModel` (una lista
> de la ficha, que enseña unos pocos y se abre entera), `PlayerActivityViewModel` (lo que hizo, visita a
> visita), `GameRowViewModel` (una línea con una imagen del juego), `TunnelRowViewModel` y `TunnelSuggestionViewModel`
> (una línea de la tabla de Túneles y de su panel de «cosas que puedo arreglar»),
> `CleanupSuggestionViewModel` (una fila del panel de limpieza), `ConnectionStepViewModel` y `ProbeRow`
> (un tramo de la prueba de conexión y una fila de su tabla técnica), `ConsoleKindFilter` (un tipo de
> línea de consola como interruptor con contador), `InstalledModFilter` (lo que coincide con el
> buscador de la lista de instalados), `ServerIconImage` (el único sitio donde `server-icon.png` se
> vuelve a leer como imagen, y solo hasta 1024 px de lado), `BulkObservableCollection` (las listas de la consola, que lanzan un solo
> `Reset` en vez de un evento por línea), `AddressRetry` (cuánto esperar entre las primeras
> búsquedas de la dirección del túnel) y `AppSection` (lo que llena la ventana junto al menú lateral).
>
> La mitad sin interfaz de cada decisión de color se deja fuera de `ViewModels/` a propósito, para
> que un ajuste que se serializa a `settings.json` no tenga que saber que Avalonia existe:
> `ConsoleColors` / `ConsolePalette`, `NotificationPalette` / `NotificationBrushes` y
> `ServerTypeCatalog` / `ServerTypeBrushes` son tres casos del mismo reparto — los hex en
> `Services/`, los brushes en `ViewModels/`. El hex que un ajuste trae de fábrica está en
> `Models/DefaultColors`, el único sitio donde se escribe.

> **`ServerConfig` avisa de sus cambios, y los view models comparten la instancia.** Él y
> `NotificationSettings` son los dos tipos de `Models/` que lo hacen: a los dos se les escribe
> mientras otra cosa los está enseñando —una instalación de loader, la semilla leída de la consola,
> la configuración de un servidor al guardarse—. Eran objetos planos, con el argumento de que un
> modelo que se guarda no debería depender de MVVM; ese argumento no sobrevive a mirar que `Models/`
> y `ViewModels/` son carpetas de un mismo ensamblado, así que la dependencia ya estaba, y lo que la
> regla compraba de verdad era una familia de fallos. Nada de lo derivado de la config se recalculaba
> nunca: convertir un servidor cambiaba el disco y dejaba a la app describiendo lo que la carpeta
> había dejado de ser, hasta reiniciarla.
>
> **Esto no cambia `servers.json`.** System.Text.Json por reflexión escribe propiedades públicas;
> las generadas conservan exactamente los nombres que tenían las auto-propiedades; `ObservableObject`
> solo aporta eventos, que no se serializan. El *orden* de las claves no se promete, y nadie lee el
> fichero por posición. `ServerConfigFormatTests` sujeta cada parte de eso: el conjunto exacto de
> claves, que `Type` siga siendo el entero que es el formato, que las dos rutas calculadas con
> `[JsonIgnore]` sigan fuera, y que un fichero escrito por una versión anterior siga abriéndose.
>
> No le pongas nunca a ninguna de las dos un `Clone` hecho con `MemberwiseClone`: copia el delegado
> `PropertyChanged`, así que la copia lanza cambios a los suscriptores del original.
> `NotificationSettings.Clone` es campo a campo, y `AppSettings` —que sí usa `MemberwiseClone`— se
> deja a propósito como objeto plano —ese `MemberwiseClone` guarda una copia con los secretos
> cifrados—: nada se enlaza a él, porque `SettingsViewModel` envuelve los campos que enseña y avisa
> él mismo de sus cambios.

> **Una sola tabla dice qué alimenta cada campo de la config.** `ServerConfigEffects` tiene una fila
> por propiedad de `ServerConfig`: qué propiedades de `ServerViewModel` y de sus view models de mods,
> recursos y crossplay hay que anunciar, y qué hay que rehacer que una notificación no sabe expresar —releer el puerto,
> reescanear la carpeta de contenido, cerrar la ficha de la tienda, volver a buscar, reabrir el
> listener de despertar, recargar los backups—. `ServerViewModel` se suscribe una vez a
> `Config.PropertyChanged` y aplica la fila, en el hilo de interfaz (el crossplay escribe el puerto
> Bedrock desde una continuación en segundo plano). Un campo que no enseña nadie también tiene fila,
> con el motivo escrito.
>
> **`ServerConfigEffectsTests` es lo que sujeta esto.** Toda propiedad escribible de `ServerConfig`
> tiene que aparecer exactamente una vez, y toda propiedad de view model que nombre una fila tiene
> que seguir existiendo. Un campo añadido sin fila falla el día que se escribe, y un renombrado que
> se olvide de la tabla falla en vez de anunciar un nombre que no escucha nadie. Ese es todo el
> asunto: el fallo nunca fue difícil, solo era silencioso.
>
> Persistir no es a propósito uno de los efectos; guardar se queda donde está, una vez, cuando se
> guarda la configuración del servidor.
>
> Esa configuración es una página dentro de la ventana (`ServerSettingsView`, con sus páginas en
> `Views/ServerSettings`), no un diálogo, así que no puede editar la config viva como lo hacía el
> antiguo diálogo de editar: nada modal impide al resto de la app mirarla a medio editar. Los
> controles editan una copia (`ServerSettingsDraft`) y Guardar devuelve solo los campos que
> cambiaron: la config viva se sigue escribiendo mientras tanto —una instalación de loader, la
> semilla leída de la consola— y volcar la copia entera encima lo desharía. Salir de la página con
> algo sin guardar lo impide la propia barra de guardar, no una ventana que pregunta.
>
> Lo que además se cumple en esa página:
>
> - **Una fila por página.** `ServerSettingsPages` guarda el icono, los textos y los campos y claves
>   de `server.properties` de cada página; qué campos puede editar la página sale de las filas
>   (`ServerSettingsPagesTests`).
> - **Primero los archivos, la config viva al final.** Guardar escribe `server.properties`, el icono
>   y la config de Geyser en la carpeta que dice el borrador, y solo entonces copia los campos
>   cambiados a la config viva. Un archivo que no se puede escribir deja el servidor como estaba; cada
>   archivo cuenta como guardado en cuanto se escribe (`ServerSettingsDraftTests`). Lo que hace la
>   ventana tras guardar (escribir `servers.json`, mover el listener de despertar al puerto nuevo) se
>   espera, y un fallo sale en la barra de la página, cuyo Guardar lo reintenta.
> - **Bloqueada mientras guarda.** Los ajustes de un servidor Horizon los escribe otro programa, fuera del
>   hilo de la interfaz (`ServerPropertiesService.UpdateAsync`), así que la ventana sigue respondiendo.
>   Hasta que termina, la página no admite cambios, ni otro Guardar, ni Descartar, ni salir, y su barra
>   dice que está guardando. El resto del guardado sigue en el hilo de la interfaz, en el mismo orden.
> - **Sigue a la config viva.** Un campo que cambia otra cosa con la página abierta (una instalación
>   fallida que vuelve a apagar la multiversión, el puerto Bedrock que eligió crossplay) se recoge
>   salvo que el usuario lo haya editado ahí (`ServerSettingsDraft.ChangedOutside`); la página deja
>   de escuchar al cerrarse (`Detach`).
> - **Puertos y problemas.** `PortOwners` dice qué otro servidor tiene un puerto Java o Bedrock, y
>   cada `SettingsProblem` dice de qué campo es, para que la página de Red lo enseñe bajo su caja.
> - **Un servidor encendido** reescribe `server.properties` con lo que cargó cada vez que se cambia
>   su lista blanca; `PropertiesSavedWhileRunning` vuelve a escribir lo guardado mientras tanto
>   después de ese comando.
> - **Las cajas de números** solo aceptan enteros, en cualquier idioma (`WholeNumberBoxes`): con el
>   lector por defecto, en español `1.5` GB se leía como 15.

> **Un constructor monta; `Activate()` arranca.** `ServerViewModel` y `MainViewModel` se parten en
> dos. El constructor lee —la config, la paleta de consola, los archivos del propio servidor— y no
> deja nada en marcha detrás. `Activate()` es todo lo que sale del objeto: los timers de sondeo, las
> suscripciones al `PlayitManager` / `PlayitAgentRunner` compartidos, la consulta de los túneles, el
> socket de despertar bajo demanda, la comprobación de actualizaciones. `MainWindow` llama a
> `MainViewModel.Activate()` desde `Opened`, y eso llega a todos los servidores; uno registrado más
> tarde lo activa `Register` en el momento.
>
> `ShutdownAsync()` es el espejo exacto, y los dos se pueden llamar dos veces sin daño — `Opened`
> vuelve a dispararse cada vez que la ventana regresa de la bandeja. Por eso se pueden construir en
> una prueba: antes del corte, construir uno arrancaba tres timers, abría un socket y llamaba a la
> red, así que nada que los tocara se podía probar salvo por sus piezas puras.

> **Los view models grandes son fachadas sobre clases pequeñas.** `ServerViewModel` (2.400 líneas en
> su momento más grande) y `ServerModsViewModel` (2.100) guardaban todas las reglas de su pantalla en una
> sola clase. Ahora las reglas viven en clases simples que lanzan eventos, y el view model conserva
> lo que el XAML enlaza —propiedades y comandos— como reenvíos de una línea, porque los enlaces son
> por nombre (`CompileBindings=False`) y renombrar uno rompe la pantalla sin que el compilador avise.
>
> - **Lo que un servidor en marcha decide por sí mismo.** `IdleShutdownController` (con
>   `IdlePolicy`, las reglas puras: cuándo corre la cuenta atrás, cuándo es suficiente, la gracia
>   tras despertar), `WakeOnDemandController`, `StartPreflight` (las comprobaciones antes de
>   arrancar), `PlayerAdmin` (op, ban, whitelist y expulsar: por la consola, o en
>   los archivos del servidor si está parado), `TunnelAddressTracker`
>   (buscar la dirección pública y conservarla) y `ConsoleBuffer` (las líneas, sus filtros y sus
>   cuentas).
> - **Cómo hablan con el view model.** Cada una recibe un pequeño *host*: un record de delegados
>   (`IdleHost`, `WakeHost`, `PreflightHost`, `TunnelHost`) o, en `PlayerAdmin`, `IPlayerAdminHost`,
>   que `ServerPlayersViewModel` implementa de forma explícita. Ninguna conoce Avalonia, así que cada una
>   se prueba sola con un host falso y, donde importa el tiempo, un reloj inyectado
>   (`IdleShutdownControllerTests`, `StartPreflightTests`, `PlayerAdminTests`…).
> - **Un view model por zona de la página del servidor.** `Disk` (`ServerDiskViewModel`),
> `Firewall` (`FirewallNoticeViewModel`), `Console` (`ServerConsoleViewModel`), `Chat` (`ServerChatViewModel`), `Crossplay`
> (`CrossplayViewModel`), `Players` (`ServerPlayersViewModel`), `Tunnel` (`ServerTunnelViewModel`),
> `Invite` (`InviteViewModel`), `JoinNotice` (`JoinNoticeViewModel`), `PcShutdown` (`ServerPcShutdownViewModel`) y `Resources`
> (`ServerResourcesViewModel`: memoria, CPU y velocidad) son propiedades de
> `ServerViewModel` a las que el XAML llega por la ruta (`{Binding Tunnel.TunnelAddress}`). Cada
> uno le pregunta a su servidor solo por medio de su propio record de host; en `ServerViewModel`
> queda lo que el servidor es y su vida: arrancar, parar, reiniciar y lo que pasa cuando cambia
> el estado.
> - **Mods.** `ServerModsViewModel` guarda lo que enlaza la pestaña y reparte cada tarea en una
> clase propia: `InstalledContentIndex` (qué es cada archivo instalado, una respuesta por SHA-1
> compartida por todas), `ModDependencyInstaller` (buscar e instalar lo que un mod necesita),
> `ModInstaller` (instalar un mod y quitar las copias viejas), `ModUpdater` (comprobar y
> actualizar), `LibraryUpdater` (actualizar las librerías cuando un arranque lo pide), `StoreBrowser`
> (la consulta de la página de la tienda y cuál respuesta es la vigente), `CleanupScanner` (los datos del panel de limpieza), `ModpackExporter` (el paquete para
> los jugadores) y `PendingUpdateStore` (las versiones nuevas de la última comprobación). Reciben
> un token en cada llamada y nunca lo guardan, porque `Shutdown()` cambia el del view model. La
> tienda es `ModrinthService`, con los métodos `virtual` para que los tests pongan uno falso en su
> lugar (`FakeModrinthStore`): instalar y actualizar, que no tenían ningún test, ahora los tienen
> (`ModInstallerTests`, `ModUpdaterTests`, `StoreBrowserTests`). Lo que enlaza la pestaña también
> está repartido: `Search` (`StoreSearchViewModel`), `Notice` (`InstallNoticeViewModel`), `Export`
> (`ModpackExportViewModel`), `PlayerPack` (`PlayerPackViewModel`) y `MissingLibraries`
> (`MissingDependenciesViewModel`) son view models propios a los que el XAML llega por la ruta; la
> lista de instalados, actualizar, instalar y la página de detalles se quedan en
> `ServerModsViewModel`.
> - **Lo que queda en las vistas de la ventana.** `MainViewModel` conserva las secciones, la lista
> de servidores, añadir y quitar servidores y el apagado. A su lado: `Detail`
> (`DetailAreaViewModel`: el panel de nuevo servidor, los ajustes de un servidor y las reglas para
> salir de ellos), `Updates` (`AppUpdateViewModel`, sobre `AppUpdateCoordinator`), `NewsFeed`
> (`NewsFeedWatcher`), `Discord` (`DiscordPresenceController`) y `NewServerSetup`; lo que deja un
> servidor quitado va a `RemovedServerLeftovers`. Ningún view model construye un panel: `Detail`
> se lo pide a `IServerPanels`, que le da la ventana, y solo conoce cada uno por `INewServerPanel`
> e `IServerSettingsPanel`. La pregunta antes de quitar un servidor se pide igual.
> Las copias
> automáticas las decide `BackupCoordinator.ClockTick` y el muestreo del proceso es
> `ProcessStatsService`; `ServerViewModel` conserva los temporizadores, y
> `ServerResourcesViewModel` las cifras que enlaza la pantalla.
> - **Servicios que usa más de una pantalla.** `ServerProvisioningService` (crear un servidor o
>   adoptar una carpeta: el panel de nuevo servidor solo lee su formulario), `LoaderChangeService`
>   (convertir un servidor a otro cargador; si la instalación falla, devuelve los mods que apartó) y `AppUpdateCoordinator` (descargar, verificar y dejar
>   lista una actualización detrás de `IUpdateSource`, de modo que la ventana solo cuenta las
>   fases). `PlayitStatus` y `ReachabilitySignal` son las respuestas puras a «cómo se ve el túnel» y
>   «¿pueden entrar?».
> - **Ayudas compartidas.** `AppPaths` (las carpetas de datos), `AppHttp` (el único sitio donde se crea un
>   `HttpClient`), `FileCleanup` (borrar sin lanzar) y `FileModes` (hacer ejecutable un archivo).
> - **Diálogos.** Un view model que tiene que hacer una pregunta, pedir dónde guardar un zip o qué hacer
>   con las dependencias que faltan pasa por `IDialogService` (`Shell.Dialogs` si no le dan otro), cuyas
>   ventanas de verdad están en `Views/AppDialogs` y que en las pruebas es un doble. `Shell` es donde
>   los view models encuentran lo que necesita una ventana: los diálogos, `IAppWindow` (si está oculta,
>   si alguien la mira y su portapapeles) e `IPopups` (las tarjetas de la esquina de la pantalla);
>   `AppShell.Connect` lo rellena al arrancar la app. Ningún view model construye una vista ni un
>   diálogo; una prueba lo comprueba.
>
> Los métodos largos que quedaban se partieron igual, en pasos con nombre que se leen a un solo nivel
> (`ConnectionTestViewModel.RunAsync`, `PlayitAgentRunner.StartAsync`,
> `ServerJarInstaller.InstallAsync`, la descarga de Adoptium, el lector de `mods.toml`, los
> constructores del aviso y del cuadro de mensaje, el renderizador de Markdown). El comportamiento es
> el mismo.

Los datos se guardan **por usuario** en `%APPDATA%\McServerLauncher\`
(`~/.config/McServerLauncher/` en Linux y macOS):

- `servers.json` — la lista de servidores y la configuración de cada uno.
- `settings.json` — ajustes globales (idioma, clave secreta del agente de Playit, última versión vista…).
  Ambos JSON se escriben de forma **atómica** (`AtomicJsonFile`): la versión anterior se conserva
  como `.bak`, y un archivo corrupto se aparta como `.bad` y se recupera desde el `.bak` cuando es
  posible (avisando al usuario al arrancar en vez de perder la lista en silencio). Un archivo que no se
  puede *abrir* (lo tiene un antivirus, faltan permisos) no está corrupto: se reintenta durante medio
  segundo, se deja donde está y no se escribe encima en lo que queda de sesión. Mientras la lista de
  servidores esté en cualquiera de esos estados, no se poda nada de lo guardado por servidor (historial
  de jugadores, libros de contenido, historial de memoria). `whitelist.json` y `banned-players.json`, en
  la carpeta del servidor, siguen la misma regla: se escriben al lado y se mueven encima
  (`PlayerFiles.Write`), y nunca se reescriben si no se pudieron leer.
- `java\` — las versiones de Java que instala la app (Temurin/Adoptium).
- `logs\` — el log de consola persistente (`launcher-yyyy-MM-dd.log`, se poda a los 14 días, 50 MB al día como mucho), y
  `crash-*.log` de `CrashLog` cuando una excepción se escapa de todo manejador (se guardan las 20 más
  recientes). Está enganchado al AppDomain, a las tareas no observadas y al dispatcher de la interfaz; en
  el dispatcher la app lo apunta y sigue, porque cerrarse dejaría sin vigilar los servidores que arrancó.
- `cache\images\` y `cache\store\` — las cachés en disco de la tienda: iconos y capturas de la
  galería (`ImageCache`, se podan a los 30 días) y las respuestas de la API (`StoreCache`). Ambas son
  prescindibles; borrarlas cuesta unas cuantas peticiones y nada más. Su mitad de disco es una sola
  clase (`DiskCache`): nombres a partir de un resumen de la clave, escritura de una vez y poda por
  antigüedad.
- `content\<serverId>\ledger.json` — lo que el panel de limpieza recuerda de los mods de cada servidor:
  cuándo se apagó cada uno, quién necesitaba cada librería y los «Ahora no» (`ContentLedger`). Esto,
  `memory\` y `players\` guardan una carpeta por servidor a través de `PerServerFolders`, el único
  sitio que borra las carpetas de los servidores que ya no están.
- `playit-agent\` — el binario oficial `playitd` de Playit, descargado una vez y fijado a la versión
  que registra la app (`PlayitAgentRunner`).
- `instance.lock` — el bloqueo exclusivo de archivo que mantiene la app en una sola copia por usuario
  (`SingleInstance`).
- `.secret.key` — la clave AES-GCM que cifra los secretos en Linux/macOS (Windows usa DPAPI, así que
  ahí no hay archivo de clave). A su lado queda `.secret.key.lock`: lo tiene abierto quien crea la
  clave, para que dos procesos no acaben con claves distintas.
- *(opcional)* `store-tags.json` / `store-summaries.json` — si existe cualquiera de los dos,
  sustituye a la copia embebida en la app, así que las etiquetas y los resúmenes en lenguaje llano se
  pueden cambiar sin compilar nada.

Además, la carpeta de cada servidor contiene un directorio `backups\` con las copias automáticas del
mundo. No hay rutas fijas del equipo en el código.

## Servicios clave

- **`ProgramOutput`** — lee lo que imprime un programa que se queda abierto (cada servidor y el agente de Playit),
  línea a línea, en dos hilos propios en segundo plano. No con `Process.BeginOutputReadLine`: en Windows se
  queda con dos hilos del pool mientras el programa funciona, y el pool empieza con uno por procesador. Con
  cuatro procesadores, un trabajo nuevo de la app esperaba 2,5 s su turno tras arrancar tres servidores, y
  0,5 s cada vez que el pool volvía a encoger; ahora no espera (`ProgramOutputTests`). Los instaladores, que
  acaban pronto y cuya salida hay que esperar, siguen usando lo del framework.
- **`ServerProcessManager`** — gestiona el ciclo de vida del proceso `java`: lo arranca (sin ventana
  de consola), redirige stdin/stdout/stderr, reemite cada línea por un evento y lo detiene de forma
  limpia enviando `stop` (con kill de respaldo). El kill espera `ServerViewModel.StopTimeout` (60 s),
  el mismo valor para el botón Parar, Reiniciar y cerrar o actualizar la app; al cerrar se daban
  quince segundos, menos de lo que un modpack grande necesita para guardar. Lo que se escribe al servidor
  pasa por `SendCommand`, que convierte en espacio cualquier salto de línea del comando (el servidor lee su
entrada línea a línea, así que un salto era un segundo comando) y solo encola la línea: un único lector la escribe en la entrada del proceso, en
  orden y con un flush por línea, y `StopAsync` encola su `stop` detrás y espera esa escritura. Una JVM
  congelada que no lee congelaba con ella la ventana, porque la escritura ocurría en el hilo de quien llamaba.
  El plazo de la parada cubre también esa escritura, así que un servidor que ya no lee se mata igualmente. Un
  servidor Java cuenta como `Running` solo con su propio mensaje `Done (…s)!`, anclado al principio del mensaje
  de la línea (`IsReadyLine`), y el paso desde `Starting` toma el mismo candado que una parada. Con qué se
  arranca un servidor Java lo dice `JavaServerArguments`, y su entrada es un `ServerCommandPipe`; el gestor
  se queda con el proceso, su estado y sus eventos.
- **Quién libera qué.** Cerrar no es el final: tras una actualización fallida la app vuelve con los mismos
  view models, así que `ShutdownAsync` / `Shutdown()` paran el trabajo pero no sueltan nada. La liberación
  ocurre en el único camino terminal, `MainViewModel.ForgetServerAsync` → `ServerViewModel.Dispose()`, que
  suelta la suscripción a su configuración y libera el gestor de proceso, el coordinador de copias, las páginas de Mods y de soluciones de rendimiento, la
  prueba de conexión y el temporizador de inactividad. `PlayitManager` y `PlayitAgentRunner` son compartidos por
  todos los servidores y viven lo que la app, así que ningún servidor los libera. Los fallos que la app sobrevive
  a propósito (una entrada de caché corrupta, una consulta de puertos que no se pudo hacer) van al registro con
  `Safe.Note(area, qué, error)` en vez de un `catch` vacío. El ejecutor del agente comprueba tras la
  descarga que el usuario no se haya desconectado entretanto, y `CanManageTunnelsAsync` recuerda un sí solo
  para el «tunnel not found» de Playit, no para cualquier fallo que no sea de autenticación.
- **Cerrar la ventana.** `CloseDecision` ordena las respuestas: esconder en la bandeja, retener por
  ajustes sin guardar (una vez por los ajustes en pantalla: guardarlos o descartarlos lo borra, así que
  cada nuevo cambio sin guardar vuelve a retener un cierre), apagar o —mientras ya hay un apagado en marcha— quedarse, porque el apagado termina él
  mismo el proceso. `MainViewModel.ShutdownAllAsync` nunca lanza: intenta cada paso y anota su fallo, así que
  un servidor no deja la lista sin guardar, y responde falso si queda algún proceso en marcha, lo que impide
  instalar una actualización. Tras una actualización que no se pudo aplicar, `ResumeServers` vuelve a activar
  todos los servidores; siguen detenidos.
  Cuando es Windows quien pide cerrar la app (`winget upgrade` o el instalador abierto a mano, que la cierran
  con el Restart Manager), `App.ExitWhenWindowsAsks` toma la misma salida haga lo que haga la X: ni bandeja
  ni retener por ajustes sin guardar. `WindowsCloseGuard` rechaza antes el `WM_CLOSE` que llega después,
  porque también alcanza la ventana oculta con la que Avalonia despierta su hilo, y sin ella nada de lo que
  se esperaba continúa. A los servidores se les pide parar antes que nada: Windows mata la app al cabo
  de medio minuto, y un servidor que ya tiene su `stop` guarda y termina solo.
- **`JavaService`** — detecta los Java instalados y, si ninguno es compatible, descarga el JRE
  Temurin (Adoptium) adecuado para la arquitectura. Elige el Java instalado más cercano al requerido (el
  exacto, o el menor que sea más nuevo), no el primero que encuentra, y un `java` a secas se busca en el
  PATH para recordar su versión como la de cualquier otro. Se usa al crear y al iniciar un servidor. Cada
  servidor pide su propio `JavaService`, así que la descarga de una Java (por versión mayor) pasa por una
  puerta común a todo el proceso: dos servidores que arrancaban a la vez compartían el archivo y la
  carpeta `.partial`, y cada uno borraba lo que escribía el otro. `java -version` y `which` se lanzan con
  `ProcessRunner`, como todo lo que ejecuta un comando corto. `GetRuntime` recuerda la versión, la VM y
  los bits de cada Java junto a su archivo, y `AcceptsFlags` si acepta un juego de flags.
- **`MemoryProfile`**, **`JvmArgs`**, **`MemoryBudget`** — la memoria con la que arranca un servidor: el
  modo que rige, el techo y los flags para su Java, qué argumentos extra le quitan la decisión a la app, y
  los techos de los servidores en marcha o preparándose (ver *Memoria: automática o manual*).
- **`GcLogging`**, **`GcLogLine`**, **`GcLogTail`**, **`MemorySessionTracker`**, **`MemoryHistoryStore`**,
  **`ProcessMemory`** — lo que la app mide de un servidor en marcha (ver *Medir la memoria de un servidor*).
- **`PerformanceParsers`**, **`PerformanceProbe`**, **`PerformanceMonitor`**, **`PerformanceAdvice`**,
  **`PerformancePicks`** — cómo lleva un servidor en marcha su carga y qué hacer al respecto (ver
  *Rendimiento: la tarjeta, la banda y las soluciones*).
- **`MinecraftVersionService`** — lee el manifiesto de versiones de Mojang, resuelve la URL del
  `server.jar` y la versión de Java necesaria, y descarga archivos.
- **Estado de cada túnel**: `PlayitApiService` guarda el agente que informó de él y si está apagado; los
  pendientes se leen aparte y no se crea un segundo túnel mientras haya uno pendiente con el mismo nombre y
  protocolo. La tabla de túneles marca cada
  túnel con el agente cuya clave lo leyó, y `RecentRenames` mantiene un nombre aceptado mientras la respuesta se retrasa.
- **De quién es el túnel**: el panel del servidor sigue al agente dueño de su túnel Java (el de la app o el
  instalado) y avisa si ese está parado o el túnel desactivado (`PlayitStatus`).
- **Activar y desactivar un túnel**: `/tunnels/enable` (la clave de la app puede). Un túnel apagado sigue
  asignado y sin motivo; la señal que se usa es el `active: false` de la lista, porque los datos del agente van con retraso.
- **Mensajes de Playit**: solo `/v1/agents/rundata` trae `notices`; Túneles lo lee cada cinco minutos y solo
  sigue un `resolve_link` si es una página https de `playit.gg`.
- **Avisos de Playit**: el `account_status` de los datos del agente son las líneas ámbar de la tarjeta de
  la cuenta (`PlayitAccountStatus`; un valor desconocido no dice nada), y el `expire_notice` de la lista, el
  aviso en la fila del túnel (`PlayitStatus.ExpiryText`).
- **Lo que añade la lista de la cuenta**: `/tunnels/list` (las dos claves de agente pueden leerla) da los
  límites de puertos, el nombre de cada agente y por qué un túnel no se sirve. Decide además qué túneles
  existen y su dirección, porque la otra respuesta va con retraso; si no se puede leer, se usa solo esa.
  `PlayitPremium` lee el `/shop/prices` público (sin clave). La tabla abierta se relee cada pocos segundos.
  Las direcciones públicas no se pueden cambiar: Playit rechaza las claves de agente en `/domains/assign`.
- **`PlayitApiService`** / **`PlayitPartnerService`** / **`PlayitManager`** — hablan con Playit.gg.
  `PlayitPartnerService` ejecuta el flujo de **código de configuración** de terceros (`create_agent`)
  para obtener una **clave secreta de agente autogestionado por usuario** a partir de un código que
  el usuario pega. La **Api-Key de socio no está en la app** (es pública + open-source): la llamada
  pasa por un pequeño proxy (un Cloudflare Worker, ver `playit-proxy/`) que añade la clave en el
  servidor. El Worker solo acepta el POST de create-agent con la forma que envía la app de
  escritorio (se comprueba cada campo y la petición a Playit se reconstruye con esos campos, nunca
  con los bytes del que llama), rechaza tráfico con origen de navegador y limita intentos por IP
  **antes de leer el cuerpo**: sin el límite configurado se niega a funcionar en vez de trabajar sin
  tope. Ve el código de configuración de un solo uso y la clave que vuelve, y no guarda ninguno: ni
  almacenamiento, ni datos de la petición en sus logs, y los Workers Logs apagados en `wrangler.toml`
  (`PlayitProxyWorkerTests` comprueba ambas cosas); el compromiso se argumenta en
  `playit-proxy/README.md` y está en `SECURITY.md`. Sus tests (`playit-proxy/worker.test.mjs`) se ejecutan dentro de la suite de .NET. El
  variant_id/versión son públicos y van incrustados. `PlayitApiService` usa la clave
  por usuario devuelta (como `agent-key`, fijada con `PlayitKeys.SetAgentKey`) para listar/crear/eliminar
  túneles — con reserva al `playit.toml` heredado o a una clave de escritura pegada. `PlayitManager`
  consulta/arranca/detiene el servicio de fondo (Windows/systemd) y, si no lo hay, reconoce un Playit que
  el usuario abrió a mano (a ese nunca lo arranca ni lo detiene). `PlayitConnection` es el flujo
  compartido de conectar/desconectar que usan los botones de túnel y la sección Túneles; quien lo llama le
  da la pregunta (`IDialogService.AskPlayitAccountAsync`, que enseña el diálogo del código), así que no
  abre ninguna ventana.
  El cliente de la API está en piezas: `PlayitApiService` tiene un método por cada cosa que se le pide a
  Playit, `PlayitReplies` lee las respuestas, `PlayitTransport` manda una petición con una clave sea como
  sea que haya que presentarla, `PlayitKeys` guarda las claves que hay en este equipo y
  `PlayitTunnelCache` es la lista de túneles que comparten todos durante unos segundos.
- **`PortService`** — comprueba qué puertos TCP están en uso, encuentra uno libre y (vía P/Invoke)
  localiza el PID que escucha en un puerto para liberar un servidor colgado (en Windows en la tabla IPv4 y
  luego en la IPv6, porque un servidor en `[::]` solo está en la segunda).
- **`ServerPropertiesService`**, **`PlayersService`**, **`WhitelistService`** — leen/escriben los
  archivos del servidor (`server.properties`, `ops.json`, `banned-players.json`, `whitelist.json`). El
  `server.properties` de un servidor nuevo se escribe con `white-list=false`: Minecraft 26.3 cambió su valor por
  defecto a `true`, y eso dejaba todo servidor nuevo cerrado tras una lista vacía. La pestaña Jugadores la
  enciende y apaga con `whitelist on/off` si está arrancado y en el archivo si está parado, sin tocar nunca
  `whitelist.json`, y añadir un nombre la enciende. Una clave verdadero/falso se lee con
  `ServerPropertiesService.ParseBool`/`GetBool`, como la lee el servidor (solo `true` es verdadero:
  `online-mode=yes` es un servidor sin conexión).
  `PlayersService` también da y quita OP y baneos con el servidor parado. Edita el JSON que hay, así que los
  campos que la app no conoce se conservan, y un archivo que no puede leer es un error y no se toca. La fecha
  de un baneo es la de Minecraft (`+0000`) o la de Pumpkin (`+00:00`): Pumpkin descarta la lista entera por una
  que no entienda. `ReadBans` da el motivo y la fecha de cada baneo; el motivo que Minecraft pone cuando nadie
  escribe uno cuenta como ninguno. Un baneo no quita el OP, tampoco en Minecraft: `PlayerAdmin` lo quita después
  cuando se marca en la pregunta: con el servidor encendido, con la orden siguiente a la del baneo; apagado,
  solo si el baneo se pudo escribir. Lo último que se contestó se guarda en
  `AppSettings.BanTakesOpAway` y vale para todos los servidores.
- **`PlayerUuids`** — qué UUID corresponde a un nombre, que es por lo que se guían las listas: el que ya tienen
  el servidor o el historial (la única forma con un jugador de Bedrock), luego Mojang, o el offline si
  `online-mode` está apagado. Un UUID offline no cuenta en un servidor que comprueba las cuentas.
- **`PlayerNames`** — cómo es un nombre de Minecraft Java (`IsValid`, y `Pattern` para sacar uno de una
  línea). Una sola regla para los cinco sitios que guardaban cada uno su expresión regular; también es lo
  que impide que un nombre lleve un salto de línea a un comando de consola o acabe en una ruta.
- **`ServerDiskUsageService`** — lo que ocupa la carpeta de un servidor, y qué parte es el mundo
  (`level-name` y sus hermanas de Bukkit), las copias, los mods o plugins y los registros. Un recorrido por
  carpeta de primer nivel, fuera del hilo de la interfaz, por longitud de archivo (se puede leer aunque el
  servidor los tenga abiertos), sin seguir enlaces ni uniones. `ServerDiskViewModel` mide al seleccionar el
  servidor, al pararse, al acabar una copia o una restauración y cuando se pide, nunca en el tic de las
  estadísticas, y nunca un servidor que nadie ha mirado.
- **`CommandCatalog`**, **`CommandUsage`**, **`CommandCompleter`**, **`CommandHelpProbe`** — el
  autocompletado de la consola. El catálogo empieza con `Resources/vanilla-commands.txt` (lo que un servidor
  26.2 imprime con `help`) y lo sustituye la respuesta del propio servidor, que se pide la primera vez que se
  escribe en cada arranque; las ramas de un comando (`help time`) se piden cuando hacen falta. Las reglas
  del juego enseñan por qué la fuente es el servidor: 26.x cambió `keepInventory` por `keep_inventory`.
  `CommandUsage` lee la notación de Brigadier (`<valor>`, `(a|b)`, `[opcional]`) y el completador ofrece las
  palabras literales del uso y valores para los huecos que reconoce por su nombre (jugadores y selectores,
  modos de juego, el true/false de una regla); lo demás (ítems, posiciones) no sugiere nada y deja que la
  pista de sintaxis diga qué va ahí. La consulta sigue el patrón de la sonda de velocidad: escribe `help` y
  luego un comando inexistente como marca de final, se queda solo con las líneas con forma de ayuda hasta la
  respuesta a esa marca (o un tiempo límite) y deja pasar todo lo demás (entradas, chat). De Bukkit se leen
  el nombre y la descripción de sus líneas `/nombre: descripción`. `ServerConsoleViewModel.Completion` guarda la
  lista, la selección y el resto en gris; `MainWindow.Completion` lleva Tab, las flechas y Escape hasta él
  en la fase de túnel, antes de que la navegación del foco se quede con Tab.
- **`ChatEntry`**, **`ServerChatViewModel`** — la pestaña Chat. No abre otra vía hacia el servidor: lo que se dice sale
  de las mismas líneas de la consola, que `ChatEntry` lee con los detectores de la propia consola, y una respuesta es un
  `say` escrito en ella. La respuesta se pinta cuando el servidor la repite (`[Server] …`), que es la prueba de que
  se ha dicho; los tipos nativos pueden no repetirla (Pumpkin no lo hacía hasta la 0.3.0), así que con ellos se pinta
  tras tres segundos de silencio. Lo dicho antes de abrir la app sale de `PlayerHistoryStore.RecentChat`, que junta los
  eventos de cada jugador con los mensajes del dueño (`said/server.jsonl`, con los mismos límites; se borra con el
  historial de todos). Las dos mitades se unen en el segundo en que se creó el view model, así que nada sale dos
  veces. La lista se maqueta entera, sin virtualizar: las filas tienen altos distintos y una lista virtualizada calcula a ojo
  las que aún no ha medido, y eso devolvía al final a quien estaba leyendo más arriba. Por eso guarda tan pocas
  (`MaxPast`, `MaxRows`). Cada fila es un view model pequeño de `ChatRows.cs`. Los mensajes del dueño enseñan el icono
  del servidor, o el logo de su tipo si no tiene (`ChatHost.Picture`), y la cara de un jugador abre su ficha de la
  pestaña Jugadores.
- **`ByteSize`** — una sola forma de escribir un tamaño en disco (potencias de 1024; las velocidades de
  la línea siguen en decimal, como los Mb/s que tienen al lado).
- **`MinecraftIds`** — convierte `minecraft:deepslate_diamond_ore` en «Deepslate diamond ore», para cuando no
  se tiene a mano el nombre del propio juego (sin conexión, una versión que no se puede leer). Un bloque de un
  mod conserva su espacio de nombres, porque «Source gem» a secas no dice nada.
- **`GameFiles`**, **`GameCatalog`** — qué aspecto tienen y cómo se llaman las cosas de Minecraft. Un servidor
  solo las conoce por su id, y las imágenes no son de la app para repartirlas, así que salen del juego: del jar
  que ya tenga el launcher oficial o, si no, del de Mojang, que se descarga una vez por versión comprobando su
  hash (`TrustedHosts.MojangGame` y `MojangAssets`). Se guarda un zip con las texturas, los modelos, los logros
  y los nombres en inglés en `cache\game\`; los demás idiomas son un archivo cada uno entre los recursos del
  juego. `GameCatalog` sigue el modelo de un objeto hasta su imagen como hace el juego (desde la 1.21.4, pasando
  por el archivo que dice qué modelo tiene), y lee las de un mod de
  su jar en la carpeta `mods` del servidor, abriéndolo y cerrándolo cada vez: abierto, Windows no dejaría
  actualizar el mod. Sin nada de esto la ficha es la misma, sin imágenes.
- **`PlayerEventParser`**, **`PlayerHistoryStore`**, **`PlayerLogImporter`**, **`PlayerStatsReader`** — el
  historial de jugadores. Un único lector convierte una línea del log en algo que hizo un jugador, hecho con
  los detectores de la propia consola (`NameBefore`, `ChatOf`, `DeathMessageDetector`), y sirve tanto a la
  consola en directo como a la importación, así que no pueden discrepar. Nunca lee la línea de login, que es
  la que lleva la IP, así que el historial no puede guardarla — `AnIpAddressNeverReachesTheDisk` lo comprueba
  en los bytes del disco. Un servidor guarda como mucho 2.000 jugadores (`PlayerHistoryStore.DefaultMaxPlayers`,
  se recorta al pasarse en una décima): se van primero los que no están dentro y menos han jugado, así que un
  enjambre de bots no lo hace crecer sin fin ni echa a los habituales. El importador lee cada log línea a línea en vez de cargarlo entero, se salta un archivo cuyo nombre solo parece el de un log (antes paraba la importación y la daba por hecha) y corta un archivo dañado donde se rompe, conservando lo anterior. El nombre de un jugador de Bedrock lleva el prefijo de Floodgate del servidor, que es
  un punto salvo que el dueño cambie `username-prefix`: **`FloodgateConfig`** lo lee del config del propio
  Floodgate (`plugins/floodgate/` para el plugin, `config/floodgate/` para el mod) una vez por arranque, y el
  view model se lo pasa a cada detector, así que un servidor con `*` ve a `*Steve` entrar, hablar y morir como
  cualquiera (antes solo se aceptaba el punto, y esos jugadores no salían ni en la lista ni en el historial).
  Solo se aceptan prefijos hechos de `PlayerNames.PrefixCharacters` —sin espacio, separador, comilla, `@` ni
  corchete—, y el almacén, que guarda nombres de todos los servidores, comprueba la forma por su cuenta
  (`IsStorable`) y escribe el único carácter que Windows no admite en un nombre de archivo, `*`, como `%2a`
  (`FileKey`). Se guarda en `%APPDATA%\McServerLauncher\players\<idServidor>\`, fuera de la
  carpeta del servidor para no viajar con el mundo ni llenar sus copias: `index.json` con un resumen por
  jugador, y `events/<nombre>.jsonl`, al que solo se añade y que se compacta de una vez cuando pasa el límite
  en una cuarta parte (`PlayerEventLog`, bajo el candado del almacén). Los límites son `PlayerHistorySettings` (acotados, porque settings.json se puede
  editar); al arrancar se borran los eventos viejos, los jugadores que hace mucho que no vienen y el historial
  de servidores quitados. El almacén solo se abre cuando algo lo necesita, nunca al construir un view model
  y ni siquiera al preguntar cuánto ocupa (`SizeOf` lee la carpeta sin abrir nada), así que las pruebas no
  pueden escribir en los datos del usuario. **El historial de un servidor se borra desde la configuración de
  ese servidor**, no desde los ajustes de la app: el historial pertenece a un servidor, y «borrarlo todo»
  desde una pantalla sin ningún servidor delante era un instrumento romo para lo que la gente quiere de
  verdad. La importación va una vez por servidor, fecha cada línea por su archivo (un `.log.gz` por su
  nombre, `latest.log` por su última escritura menos las medianoches que cruza), no toca `latest.log` con el
  servidor en marcha, y solo cierra las sesiones que dejan abiertas sus propios archivos. Las estadísticas se
  leen de `<mundo>/stats/` o, desde la 26.1, `<mundo>/players/stats/`, al abrir una ficha — fuera del hilo de
  la interfaz, porque el lector ahora recorre todos los bloques que un jugador ha roto. `minecraft:mined` es
  exacto; `minecraft:used` es lo más parecido a «bloques colocados», porque Minecraft cuenta usar un objeto y
  no colocarlo, y se enseña tal cual con una línea que lo explica en vez de filtrarlo contra una lista de ids
  de bloques mantenida a mano que se quedaría vieja cada versión. El daño se cuenta en décimas de punto de vida,
  así que los corazones son el número entre veinte.
- **`PlayerDataFiles`**, **`PlayerStateReader`**, **`PlayerAdvancements`**, **`PlayerRanking`**,
  **`PlayerVisits`** — el resto de una ficha. El primero sabe dónde guarda un mundo cada clase de archivo, antes
  y desde la 26.1. El estado (nivel, vida, hambre, modo y sitio) es el de la última vez que se guardó el mundo,
  con unos minutos de retraso para quien está jugando, y por eso se enseña con su fecha. El puesto se saca de
  las estadísticas de todos, hasta 500 jugadores; con más no se dice ninguno. `PlayerVisits` vuelve a juntar los
  eventos sueltos del historial en visitas y no se inventa nada: una visita que nadie vio acabar termina en lo
  último que se sabe de ella, y los días anteriores al evento más antiguo se pintan como desconocidos, no como
  vacíos.
- **`ServerCreationService`** — escribe los archivos iniciales de un servidor nuevo: `eula.txt` (solo cuando
  el usuario marca *Acepto el EULA de Minecraft* junto al botón Crear, que no se activa hasta entonces; antes la
  app lo aceptaba en su nombre),
  `run.bat`/`user_jvm_args.txt` y el `server.properties` mínimo con el puerto elegido. (La descarga
  del jar la hacen `MinecraftVersionService`/`ModLoaderService`/`PaperService` y el puerto lo elige
  `PortService`, todo orquestado por `NewServerView`.) La semilla que se escriba ahí, si se escribe, va
  como `level-seed`, escapada como valor de un properties de Java —la barra invertida duplicada, lo que no es
  ASCII como `\uXXXX`— y **solo se pide al crear**: convertir el tipo o cambiar la versión conserva el
  mundo, así que no queda semilla que elegir.
- **`WorldSeed`**, **`NbtReader`**, **`SeedMapLink`** — la semilla que enseña la página Mundo de la configuración del servidor.
  `level-seed` no lo es: se lee una vez, al generar, y vacío significa aleatoria. La de verdad la guarda el
  mundo, y la ha guardado en tres sitios: `data/minecraft/world_gen_settings.dat` → `data.seed` desde la
  26.1 (un mundo real de la 26.2 no la tenía en `level.dat`), `level.dat` → `Data.WorldGenSettings.seed`
  desde la 1.16, y `Data.RandomSeed` antes. `NbtReader` lee ese único número del NBT comprimido y no lanza
  nunca: una partida dañada o a medio escribir responde «no está», con longitudes y anidamiento acotados.
  Como Minecraft ya la cambió de sitio una vez, la respuesta del servidor al comando `seed` se recuerda en
  `ServerConfig.LastKnownSeed` como respaldo. `SeedMapLink` abre Chunkbase en la versión que cubre la del
  servidor, con una tabla copiada de la web; una versión más nueva que la tabla, o una snapshot, va sin
  `platform` y la web elige la suya más reciente.
- **`ServerTypeCatalog`** — una fila por tipo de servidor: nombre, familia (plugins/mods/ninguna), color de la
  insignia y su `CrossplayLevel`. El selector, las insignias, la tienda de mods, la carpeta de contenido y las reglas
  de crossplay leen de ahí, así que añadir un tipo es una fila y no seis `switch` repartidos.
  El nivel tiene tres valores en vez de sí/no, porque «Geyser publica una versión» y «tu amigo con el móvil puede
  jugar» no son la misma afirmación: `Full` en Paper, Purpur y Fabric; `Partial` en NeoForge — conecta y autentica,
  y a partir de ahí cualquier mod que el cliente necesite tener deja fuera a Bedrock —; y `None` en Vanilla y
  Forge. `CrossplayService.CaveatKey` convierte el nivel en el aviso que muestran el panel de nuevo servidor
  y la página Crossplay de la configuración del servidor.
- **Un servidor nativo (Pumpkin)** — el único tipo que no es un jar que arranca Java, marcado `Native` en el
  catálogo (y `Experimental`, que es la insignia del selector y el aviso antes de crearlo). Todo lo que trata
  de Java pregunta antes a `ServerTypeCatalog.IsNative`; nada hace un `switch` sobre el tipo.
  - **`PumpkinService`** busca la última release *estable* en GitHub, elige el archivo de este sistema (la
    compilación normal, nunca `-v3`, que necesita AVX2) y lo descarga con `VerifiedJarDownload` contra el
    `checksums.sha256` de la propia release. Una release sin ese archivo, o sin línea para el archivo pedido,
    se rechaza. La etiqueta trae la versión de Minecraft (`0.2.2+26.3-26.60` es Java 26.3), así que no se elige.
  - **`PumpkinConfig`** lee de `pumpkin.toml` los pocos valores que la app necesita y escribe el primero de un
    servidor nuevo (puerto, MOTD, semilla, telemetría desactivada). No es una biblioteca de TOML y nunca
    reescribe un archivo que ya existe. `ServerPropertiesService.Read` responde desde él, con los nombres de
    clave de `server.properties`, para una carpeta que tiene `pumpkin.toml` y no `server.properties`: eso es lo
    que da puerto a un servidor Pumpkin en la docena de sitios que lo piden. `Update` se niega a escribir en
    una carpeta así. Su segundo puerto, el que Pumpkin abre para Bedrock (`[networking.bedrock.nethernet]
    address`, UDP y TCP), no tiene nombre en `server.properties`: lo responde `BedrockPortIn`. La pregunta
    «¿qué puerto abre este servidor para Bedrock?» vive en `CrossplayService.BoundBedrockPort` (el de Geyser
    en un servidor Java, el de Pumpkin en el nativo) y alimenta solo lo que distingue puertos: `PortsHeldBy`,
    alrededor del cual eligen los servidores nuevos con Geyser y los nativos, `BedrockPortOwners` y el «quién
    tiene este puerto» de la página de ajustes. A propósito **no** es `EffectiveBedrockPort`, que además es
    la prueba de «¿hay Geyser?» a la que responden el despertador, el aviso del firewall y la tarjeta de
    Bedrock de los ajustes. Un servidor nativo nuevo se escribe con un puerto que elige
    `PickNativeBedrockPort` (libre en TCP y UDP y sin dueño entre los demás servidores), y
    `StartPreflight.BedrockPortIsFree` rechaza un arranque cuyo puerto está tomado, por la configuración de
    otro servidor o por algo abierto ahora mismo, sea o no un reinicio automático. La pantalla de túneles, la
    limpieza al borrar un servidor y el aviso del firewall todavía no conocen el puerto Bedrock de un
    servidor nativo.
  - **`PumpkinConsole`** reescribe cada línea de consola una vez, en `ServerProcessManager`, a la forma que ya
    leen todos los detectores: `14:16:23  INFO Alex joined the game` pasa a `[14:16:23 INFO]: Alex joined the
    game`, y `<chat> Bob: hola` a `<Bob> hola`. `ConsoleLineClassifier` y `PlayerEventParser` no se tocan. El
    servidor está listo en `Started server; took` (no existe `Done (`). Solo se reconoce el formato de log por
    defecto de Pumpkin: con nombres de hilo o rutas de módulo activados, un nombre ya no es lo primero del
    mensaje, así que `ServerProcessManager.PlayerTrackingReliable` es falso en esa ejecución, la consola lo
    dice y el apagado por inactividad no la cuenta como en marcha.
  - **`PlayerFiles`** dice dónde están las listas de jugadores: la raíz en un servidor Java, `data/` en
    Pumpkin, con los mismos nombres de archivo y el mismo formato.
  - `ServerSettingsPages.IsOffered` deja fuera las páginas que solo tratan de Java o de `server.properties`
    (Juego, Mundo, Tipo y versión, Rendimiento, Crossplay); Red y Avanzado muestran una `NativeConfigCard` que
    abre `pumpkin.toml` en lugar de los ajustes que viven ahí.
  - Las líneas de `PumpkinConsoleTests` se capturaron de un Pumpkin real. `PumpkinRealServerTests` arranca y
    para uno con `ServerProcessManager` cuando `MCSL_PUMPKIN_EXE` apunta a un ejecutable, y crea uno desde la
    red con `MCSL_PUMPKIN_DOWNLOAD=1`: ejecútalos cuando salga una versión nueva de Pumpkin.
- **Horizon (experimental)** — un servidor de Minecraft escrito en Rust. Es `Native` en el catálogo, pero a
  diferencia de Pumpkin escribe la consola con el formato de vanilla, así que no se normaliza nada.
  - **`HorizonReleases`** lee la lista de versiones del proyecto, firmada con Ed25519 (comprobada con BouncyCastle):
    rechaza una lista no firmada con la clave fijada, o más antigua que otra que este equipo ya aceptó, y elige la
    Nightly más reciente con archivo para este sistema. Solo se descarga de `TrustedHosts.Horizon`.
  - **`HorizonInstall`** descarga ese archivo, comprueba el tamaño y el SHA-256 que da la lista y lo descomprime en
    una carpeta por versión en los datos de la app, compartida entre servidores. Un fallo no deja carpeta.
  - **`HorizonSetup`** prepara los archivos del juego con el `horizon-prepare` de la propia versión (la copia del
    juego del launcher oficial o, si no la tiene, lo que `HorizonGameFiles` baja de Mojang; el jar de servidor y Java) y monta una carpeta nueva con su `init`. Cada
    servidor se queda con la versión con la que se creó hasta que se actualiza. Una carpeta que ya tiene un servidor Horizon se reconoce por
    la clave `engine.resources` de su `server.toml`; `ServerProvisioningService` prepara la compilación más nueva y
    escribe solo esa clave (y el puerto, si se cambió).
  - **`HorizonUpdate`** pasa un servidor a otra compilación y de vuelta. El servidor apunta a la suya dos veces
    (`ModLoaderVersion` arranca el programa y `engine.resources` de `server.toml` nombra sus archivos del juego) y
    se mueven las dos o ninguna: el programa nuevo tiene que poder leer el archivo de ajustes, o el archivo se
    restaura. La que se deja queda en `PreviousModLoaderVersion`; la que ningún servidor usa ni puede recuperar se
    borra. La tarjeta de la página del cargador primero descarga y prepara, después copia el mundo
    (`before-update`) y por último cambia.
  - **`HorizonConfig`** es `server.toml`, la configuración de verdad, con los nombres de `server.properties`:
    Horizon reescribe `server.properties` a partir de él en cada arranque, así que la app nunca escribe ese archivo.
    Lee tres capas (el último `server.properties`, la tabla `[properties]` y las claves que `server.toml` nombra) y
    guarda con el `config set` del propio Horizon, todos los valores en una llamada, que Horizon comprueba y escribe
    todos o ninguno. `ServerPropertiesService` manda ahí el `Update` de un servidor Horizon, así que las páginas de
    ajustes y el interruptor de la lista blanca funcionan sin cambios. Espera a ese programa, hasta 15 segundos por
    llamada: el código del hilo de la interfaz usa `UpdateAsync`, que lo ejecuta en segundo plano, una escritura a la
    vez por carpeta; un arranque la espera (`WaitForWritesAsync`). `config set` no conoce ningún ajuste del anticheat ni
    del filtro de chat (página Protección): la app cambia solo sus líneas, hace que Horizon vuelva a leer el
    archivo con `config` y, si no lo acepta, restaura el anterior.
    `HorizonLogs` lee el final de sus dos registros.
  - Dos procesos: `horizon-server` vigila y `horizon-client` juega. **`ChildProcess`** encuentra el segundo, para que
    las tarjetas de CPU y RAM cuenten los dos.
  - **`HorizonConsole`** es la lista cerrada de avisos que Horizon escribe por la salida de error; se muestran como
    salida normal y todo lo demás sigue siendo error.
  - Responde a `tick query` como vanilla, así que la tarjeta Rendimiento lo mide. `PerformanceAdvice` no le ofrece
    cambios de ajustes: sus consejos son sobre Java.
- **`ServerJarInstaller`** — el único sitio que sabe cómo se obtiene cada tipo. Lo llaman el panel de nuevo servidor y
  la página Tipo y versión de la configuración; antes la cadena estaba escrita en los dos, y un tipo presente en uno y ausente en el otro
  producía un servidor Vanilla sin decir nada.
- **`Mrpack`** / **`MrpackInstaller`** — el formato de modpack de Modrinth (`.mrpack`). `Mrpack` lee el índice y
  rechaza el pack entero por una ruta que se salga de la carpeta del servidor, una descarga de un sitio fuera de
  `TrustedHosts.ModpackFiles` o un loader que la app no sabe instalar (Quilt entre ellos). `MrpackInstaller` descarga
  y descomprime en una carpeta intermedia y comprueba cada SHA-512 antes de mover nada, así que una descarga fallida
  no cambia nada; el movimiento en sí necesita el servidor parado. Nunca escribe `eula.txt`, las listas de
  operadores, permitidos y vetados, los archivos de arranque ni `libraries/`, solo toma las claves de juego del
  `server.properties` del pack y deja fuera los mods solo de cliente, preguntando al propio jar y a Modrinth, porque los packs reales marcan muchos como necesarios en el servidor. `ServerJarInstaller.InstallAsync` admite la versión exacta del loader que fija un
  pack. `MrpackInstaller.PreviewAsync` lee solo el zip del pack, de modo que el panel de nuevo servidor puede decir lo
  que le falta, si trae un mundo y cuántos de sus mods incluidos no conoce Modrinth, antes de crear nada. También deja
  fuera el mod «Missing Mods Checker», que abriría una ventana y pararía el servidor. `MissingList` lee la lista de
  archivos que el pack no puede traer (solo mods; el campo `where` se normaliza a `mods`).
- **`ModpackCatalog`** / **`ModpackPickerView`** / **`ServerProvisioningService.CreateFromPackAsync`** — el camino *desde un modpack* del panel de
  nuevo servidor. El catálogo busca en Modrinth modpacks con parte de servidor, lista las versiones que traen un
  `.mrpack` y descarga una (comprobada con el hash de Modrinth); `ModpackPickerView` es la búsqueda, la lista de
  versiones y el botón «abrir un archivo», compartida por el panel de nuevo servidor y la pestaña Mods, que le pasan
  un `PackTarget` para filtrar por loader y versión del juego; lo que se instala es lo que declara el archivo, no
  donde lo clasifica Modrinth. `CreateFromPackAsync` prepara primero el pack, así que un mod que no se puede bajar
  para antes de instalar un loader, y luego instala el loader fijado y mueve los archivos.
- **`SinglePlayerWorldReader`** / **`WorldPickerView`** / **`ServerProvisioningService.CreateFromWorldAsync`** — el camino *desde uno de
  tus mundos* del panel de nuevo servidor; ver *Un servidor a partir de un mundo de un jugador* más abajo.
  `SinglePlayerWorldReader` encuentra los mundos y dice qué es cada uno (`SinglePlayerWorld`), `WorldFiles` da los archivos de
  uno igual si es una carpeta que si es un zip, y `NbtDocument` lee y escribe los pocos valores NBT que hacen falta y deja
  los bytes de todo lo demás como estaban.
- **`MissingFilesAssistant`** / **`PendingFiles`** — los archivos que un pack no puede traer (los lista su
  `config/missing_mods_checker.json`, solo mods: un servidor nunca carga sus resource packs). La app abre una página de
  CurseForge cada vez (https en `curseforge.com`, nada más); la persona descarga en su navegador; el asistente solo
  mueve de Descargas un archivo cuyo nombre es exactamente uno de los que pidió el pack, que ha dejado de crecer y que,
  si es un jar o un zip, de verdad es un zip. Nunca se ejecuta nada que traiga el pack. Lo que falta queda en
  `.pending-pack-files.json` en la carpeta del servidor, y la pestaña Mods muestra una banda para retomarlo.
- **`PackIntoServer`** / **`ModpackInstallView`** — añade un pack a un servidor que ya existe, desde el interruptor
  «Modpacks» sobre la tienda de la pestaña Mods (solo Fabric, Forge y NeoForge). Solo se ofrecen packs del loader y de
  la versión de juego del servidor (`PackTarget`), y un `.mrpack` de otra clase se rechaza. `PrepareAsync` prepara el
  pack y cuenta qué cambiaría: un mod del servidor con el mismo nombre o el mismo id (dos versiones de un mod
  impiden arrancar), archivos de configuración que sobrescribiría y un mundo que trae, que nunca se copia. Si algo
  cambia, la persona confirma antes; `Apply` mueve lo sustituido a `.before-modpack/<fecha>/` en vez de borrarlo, y el
  servidor tiene que estar apagado.
- **`ModLoaderService`** / **`PaperService`** / **`PurpurService`** — instalan un mod loader (Fabric/Forge/NeoForge) o un
  build de Paper/Purpur. Purpur solo publica MD5 de sus builds, no SHA-256: HTTPS autentica el origen y el hash está
  para detectar una descarga corrupta, y así queda explicado en el propio servicio. También instalan
  un loader sobre un servidor existente, conservando el mundo. Limitación conocida: el endpoint meta de
  Fabric no publica checksums, así que su jar de servidor no se puede verificar por hash como las
  demás fuentes (Mojang SHA-1, Paper SHA-256…); en su lugar el jar descargado se valida
  estructuralmente (su `install.properties` debe coincidir con las versiones de juego/loader
  pedidas) y se descarta si no cuadra. Supuesto de confianza de Forge: su maven publica un `.sha1`
  junto a cada artefacto pero **desde el mismo servidor** (el ecosistema Forge no tiene firmas
  independientes), así que la verificación obligatoria del hash protege de corrupción, no de un
  servidor comprometido; como el instalador se *ejecuta*, además se valida estructuralmente (debe
  llevar `install_profile.json` o un manifest de installer) antes de que `java -jar` lo toque.
  NeoForge sigue el mismo esquema con un hash mejor: su maven publica un `.sha256` junto a cada
  artefacto, y eso es lo que se comprueba. El supuesto de confianza no cambia — mismo servidor que
  el jar — y sin hash no hay instalación, porque lo siguiente es un `java -jar`. Qué build
  corresponde a cada versión de Minecraft lo decide `NeoForgeVersions`, aparte de la descarga:
  NeoForge no tiene feed de promociones, así que la regla se deduce del número de build y se prueba
  por su cuenta.
- **`ModrinthService`** — busca en Modrinth y descarga mods/plugins (filtrados por el tipo y la
  versión del servidor), y gestiona el flujo de "buscar actualizaciones de mods".
- **`ModDependencyService`** — recorre las dependencias *obligatorias* de una versión, también las de sus
  dependencias, y dice cuáles faltan. Dos detalles de los datos de Modrinth lo condicionan: las dependencias no
  llevan **ningún rango de versiones** (o fijan un id de versión o nombran un proyecto), y por eso «ese proyecto
  ya está instalado» es una respuesta completa y no una aproximación; y `embedded` significa que la dependencia
  ya viene dentro del jar, así que instalarla otra vez produce el fallo de *mod duplicado* del cargador. El
  recorrido (`WalkAsync`) recibe la búsqueda como delegado, de modo que lo que decide se prueba contra una tabla
  y no contra Modrinth el día que se ejecuta la prueba.
- **`ContentManifest` / `ContentDependencyCheck`** — leen lo que cada jar declara de sí mismo (lo que ofrece y
  lo que necesita) y dicen qué falta. Tres formatos: `fabric.mod.json`, `plugin.yml` de Bukkit y el `mods.toml`
  de Forge/NeoForge (un lector por formato: `FabricManifestReader`, `PluginManifestReader` y
  `ModsTomlReader`), sin librería de YAML ni de TOML — solo hacen falta unas listas de nombres, y lo que no se
  entienda cuenta como «no declara nada». **Un jar universal se lee en el formato
  de su servidor**: ViaVersion lleva `plugin.yml` y `fabric.mod.json`, así que Paper y Purpur leen el primero,
  Fabric el segundo y Forge/NeoForge el `mods.toml`, y si falta el suyo se lee lo que haya.
  **Los jars dentro de jars cuentan**: los dos cargadores dejan que
  un mod lleve otros dentro (`META-INF/jars/`, `META-INF/jarjar/`), y `fabric-api` son unos cuarenta módulos
  así, de modo que lo que ofrece un jar anidado se suma al de fuera —siguiendo unos cuantos niveles— y lo que
  necesita no, porque un hueco dentro de un paquete es cosa del cargador. El lector de dependencias de la
  pestaña de Mods pasa por el mismo código en vez de por una copia suya; antes había dos, y solo uno lo sabía.
  **Sin red, a propósito**: es la comprobación que corre al darle a
  Iniciar, y las llamadas de Modrinth que responderían a lo mismo se tragan los errores y devuelven vacío, así
  que sin conexión dirían que no falta nada justo donde equivocarse impide arrancar. Una prueba prohíbe que
  esos dos ficheros mencionen `HttpClient` o `ModrinthService`.
  **Una librería encontrada por su nombre se abre antes de instalarla.** Un jar pide un id de mod y a la
  tienda se le pide la página de ese nombre, que puede ocupar cualquiera: `ModDependencyInstaller` deja el
  fichero aparte y solo lo instala si ofrece ese id, y no descarga nada de lo que pida uno rechazado. Esto
  detecta una página que solo comparte el nombre, no un fichero que declare el id a propósito.
- **`NotificationCatalog` / `NotificationPalette`** — qué nivel y qué icono le toca a cada tipo de aviso, y
  cuáles son los colores por defecto. Misma separación que `ServerTypeCatalog` y `ServerTypeBrushes`: los datos
  sin nada de UI aquí, las brochas de Avalonia en `NotificationBrushes`. Los colores que el usuario cambia
  viven en `NotificationSettings`, que se serializa a `settings.json`. Los valores por defecto fueron más
  saturados; `NotificationPalette.ModerniseColours` pasa al nuevo un color guardado que aún sea igual a uno
  antiguo cuando se cargan `settings.json` y `servers.json`, y deja en paz cualquier otro valor.
- **`ConsoleLineClassifier` / `ConsoleColors`** — de qué va cada línea de consola y de qué color se pinta. El
  origen manda sobre el texto: los mensajes de la app se etiquetan donde se emiten, porque su texto está
  traducido —los prefijos `[Launcher]`, `[Error]` y `[Players]` viven *dentro* de los valores del resx— y un
  clasificador basado en ellos funcionaría en español y dejaría de funcionar en alemán. `stderr` viene marcado
  desde `ServerProcessManager`, que antes lo mezclaba con la salida normal en el mismo manejador, y va en rojo
  salvo las líneas `WARNING:` de la propia JVM, cuyo formato fija Java. Solo `stdout` se lee: el corchete de
  vanilla (nivel en el **segundo**, no en el primero) y el de Paper. **Una línea sin prefijo de log pertenece a
  la entrada de encima** —la lista de mods de Fabric, las líneas bajo un aviso de varias líneas, el mensaje de
  una excepción—, así que toma el nivel de esa entrada en vez de juzgarse sola; el view model le pasa el tipo
  de la línea anterior de stdout. Las trazas se reconocen por su forma (`at x.y(File:1)`, `Caused by:`,
  `... 12 more`), nunca por la sangría: el cargador sangra su lista de mods con tabuladores, y un tabulador
  pintaba de rojo todos los mods. **El chat es cualquier forma que toma un mensaje** (`ChatOf`), no solo
  `<nombre>`: `[Not Secure] <nombre>` (chat sin firmar), `[Server]`/`[Rcon]`/`[@]` (`say` desde la consola,
  RCON o un bloque de comandos), y el `/say` y el `/me` de un jugador (`[Alice] …`, `* Alice …`). Estos dos
  últimos solo cuentan si ese jugador está conectado —el view model le pasa una copia de quién lo está—,
  porque en Paper cada plugin escribe como `[NombreDelPlugin] …`, y el nombre de un plugin es un nombre de
  jugador válido.
  **Nada que escriba un jugador se toma por un suceso.** Cada detector que lee uno —una entrada o una
  salida, el `Saved the game` que espera una copia en caliente, la respuesta a `seed`, el UUID de un
  jugador— compara el mensaje *entero* que da `MessageBody`: el texto tras el **primer** `]: `, que es donde
  acaba el prefijo del propio servidor; todo lo que viene detrás se puede teclear. Buscar la frase en la
  línea no bastaba: un chat como `<Bob> x: Bob left the game` o `<Bob> x]: Saved the game` lleva un trozo
  con forma de prefijo, y sacaba a Bob de la lista de jugadores (y el temporizador de inactividad paraba
  un servidor con gente dentro) o cortaba una copia antes de tiempo. **Desde Minecraft 26.3 el prefijo del
  servidor tiene una segunda parte**: todo mensaje del sistema —una entrada, una salida, una muerte, un
  logro, la respuesta a un comando de consola como `save-all` o `seed`— se escribe como
  `System chat: Alice joined the game` (`MinecraftServer.sendSystemMessage`; hasta la 26.2 era el texto a
  secas). `MessageBody` lo quita, una vez y solo del principio del mensaje, para que todos los detectores
  lean el mismo texto en cualquier versión; `DeathMessageDetector` pasa también por ahí en vez de cortar
  la línea por su cuenta. Sin quitarlo no había nombre delante de ` joined the game`, la lista de
  jugadores se quedaba vacía en todos los servidores 26.3 y el temporizador de inactividad los paraba con
  gente jugando. El chat lo escribe otro método y empieza siempre por quien habla, así que
  `<Bob> System chat: Alice joined the game` sigue siendo Bob hablando (`SystemChatPrefixTests`). Además,
  `ServerViewModel` no reacciona
  a nada de una línea clasificada como chat salvo para guardarla en el historial, y solo escucha el rechazo
  de ruta de Paper mientras el servidor aún no está en marcha. `ConsoleSpoofingTests` fija cada una de esas
  líneas.
- **`BlueMapConsent`** y `JavaServerArguments.ImpliedJvmFlags` — los dos avisos de arranque que la app
  resuelve ella misma, porque le tocan a ella. Desde Java 22 añade `--enable-native-access=ALL-UNNAMED` a la
  línea de comandos que construye: los mods que usan JNA provocan un aviso que dice que un Java futuro
  *bloqueará* la llamada, y una opción desconocida impediría arrancar a una JVM antigua, de ahí el corte por
  versión. `--sun-misc-unsafe-memory-access` no se añade a propósito: sus valores aceptados cambian de una
  versión a otra. Además pasa siempre `ConsoleEncodingFlags` (`stdout.encoding` y compañía en UTF-8, también al
  instalador de Forge) y escribe la entrada del servidor en UTF-8: si no, Java en Windows usa la página de
  códigos del sistema y el ruso o el chino llegaban rotos. `NoWindowFlags` pasa `java.awt.headless=true`: un
  mod que abría su propia ventana (un aviso de mods que faltan, por ejemplo) dejaba el servidor esperando una
  respuesta que la app no veía; ahora falla y la consola dice por qué. Y cuando BlueMap avisa de que su descarga no está aceptada, la app **pregunta** —es aceptar
  bajar ficheros del cliente de Mojang— y si dices que sí cambia ese único valor en `core.conf` y manda
  `bluemap reload`. El resto de avisos de un arranque con mods (refmaps, mixins dirigidos a mods ausentes, un
  valor del registro de Windows, Distant Horizons recomendando ZGC para los FPS del cliente) no le toca
  cambiarlos a la app.
- **`ServerDetectionService`** / **`ExistingServer`** — averiguan qué hay en una carpeta y la adoptan.
  `Detect(carpeta)` devuelve un `ServerDetection` sin tocar nada: el tipo, las versiones de Minecraft y
  del loader, qué arrancar (un jar, o el archivo de argumentos de Forge/NeoForge), el puerto de
  `server.properties`, la memoria de `user_jvm_args.txt` o de los scripts de arranque (saltándose los
  comentarios: el de Forge es casi todo un `-Xmx4G` de ejemplo que nadie eligió), si hay mundo, y los
  jars de la raíz para elegir uno a mano. El *añadir uno que ya tengo* del panel de nuevo servidor lo
  enseña, bloquea lo detectado y solo pregunta el resto; sustituyó al botón *Añadir*, cuyo diálogo
  pedía el nombre del jar a mano y se saltaba el túnel, el crossplay y el arranque. `ExistingServer`
  construye la config con la detección y el formulario (gana la detección) y nunca escribe en la
  carpeta, salvo `server-port` si el usuario lo cambió y `eula.txt` si la carpeta no había aceptado el
  EULA y el usuario marca la casilla que el panel muestra para ello. `DetectAndFill` es una capa fina sobre
  `Detect` que, al arrancar, rellena los servidores guardados antes de que se guardaran el tipo y la
  versión; no toca una config que ya dice su versión. Purpur se mira antes que Paper: antes no
  coincidía con nada, ni siquiera en los servidores que crea esta app.
- **`ServerIconService`** — genera el `server-icon.png` de un servidor: toma cualquier imagen del
  usuario, la recorta al cuadrado centrado y la escala a 64×64 con SkiaSharp. (Quien lo lee de vuelta
  para la vista estilo Minecraft es `ServerViewModel.LoadIcon`.)
- **`BackupCoordinator`** — el orden en que las copias, las restauraciones y el arranque y la parada
  de la JVM tocan el mundo; ver *Copias del mundo* más abajo. Habla con su servidor por `IBackupHost`,
  así que el protocolo se prueba sin Avalonia (`BackupCoordinatorTests`).
- **`WorldBackupService`** — crea y restaura copias zip del mundo del servidor (`<servidor>/backups/`),
  con el Nether y el End que un servidor Bukkit guarda al lado, podando las antiguas según la retención.
  Él decide cuándo y qué; `WorldLayout` sabe dónde está el mundo, `WorldZipWriter` escribe el zip,
  `WorldRestorer` devuelve uno a su sitio y `BackupStateFile` recuerda de qué era copia el último.
- **`LiveWorldBackup`** / **`SaveConfirmation`** / **`BackupSchedule`** — copiar un mundo en el que
  todavía se está jugando: pausar el guardado, reconocer el volcado y decidir cuándo toca
- **`CrashReportService`** — lee `crash-reports/*.txt` para extraer la línea `Description:` y mostrar
  un motivo legible del crash. (La detección del cierre inesperado es el evento `UnexpectedExit` de
  `ServerProcessManager`; la lógica de auto-reinicio vive en `ServerViewModel`.)
- **`ConsoleLogService`** — copia cada línea de consola a `%APPDATA%\McServerLauncher\logs\` para que
  el historial sobreviva a los reinicios (retención de 14 días, comprobada cada vez que cambia el día y no
  solo al arrancar, porque la app puede vivir semanas en la bandeja; y un tope de 50 MB al día, pasado el
  cual una línea lo dice y no se escribe nada más hasta el siguiente — `ConsoleLogLimitsTests`). Una carpeta
  que no se puede abrir se reintenta una vez por minuto, no en cada línea, y una línea que llega tras
  `Dispose` no reabre el archivo.
- **`ProcessStatsService`** — muestrea CPU/RAM del proceso `java` en marcha para las estadísticas en
  vivo y las mini-gráficas `Sparkline`.
- **`ToastService`** — muestra notificaciones emergentes propias — ventanas de Avalonia siempre
  encima en la esquina inferior derecha, solo cuando la app no tiene el foco; no dependen de que el SO
  soporte notificaciones. Una tarjeta lleva un icono en un anillo, lo ocurrido como cabecera de color, el
  nombre del servidor en pequeño junto a la hora y una barra en la base que se vacía según se acaba el
  tiempo. **`ToastLifetime`** es su reloj, sin ventana: cuánto dura (más si es un error), la pausa mientras
  el puntero está sobre la tarjeta y el fundido de cada extremo. Una prueba lo comprueba sin interfaz. Una
  tarjeta es distinta, `ShowCountdown`: lleva un botón, sigue el reloj de otro, se queda hasta que le dicen que
  se vaya y sale también con el sistema silenciado.
- **`SystemNotificationState`** — si Windows quiere que se le enseñe ahora un aviso emergente; lo pregunta
  `ToastService` antes de cada uno, porque el sistema no puede retener las ventanas propias de la app. Lee el
  interruptor de notificaciones (`ToastEnabled` en el registro), `SHQueryUserNotificationState` (pantalla
  completa, presentación, sesión bloqueada) y el modo de notificación de Windows Runtime, el único de los tres
  que informa de No molestar. Lo que no se puede averiguar no silencia nada; el botón de prueba de Ajustes
  enseña sus muestras igualmente.
- **`NotificationPreferences`** — decide qué notificaciones se muestran, combinando los ajustes
  globales (interruptor maestro + por tipo: entra, sale, muerte/baja, caída, reinicio agotado) con
  una posible anulación por servidor (`ServerConfig.UseCustomNotifications`). Las anulaciones por
  servidor se clonan campo a campo desde los ajustes globales para no compartir estado mutable.
  `DeathMessageDetector` detecta las líneas de muerte/baja en la consola para la notificación de
  muertes, exigiendo un nombre de jugador válido seguido inmediatamente por una frase de muerte
  vanilla conocida para reducir falsos positivos de chat o plugins.
- **`SecretProtector`** — cifra los secretos en reposo (DPAPI en Windows, AES-GCM + `.secret.key` en
  Linux/macOS), usado para la clave de agente por usuario de Playit (y la clave de escritura heredada). Si el cifrado falla, la clave **no** se
  persiste (nunca llega texto plano al disco): sigue funcionando durante la sesión, el fallo queda
  en el log diario y se avisa al usuario una vez. El archivo de la clave AES se crea con permisos solo
  para el propietario y se lee con un modo de compartición que tolera al proceso que lo está creando,
  de modo que dos partes de la app que piden la clave a la vez reciben la misma.
- **`DownloadVerifier`** — el verificador de checksums compartido para las descargas (Mojang SHA-1,
  Adoptium/Paper SHA-256, Modrinth SHA-512/SHA-1), que borra el archivo si no cuadra. `VerifyAsync`
  **rechaza un archivo sin hash con el que compararlo**; la única salida es la explícita
  `VerifyIfProvidedAsync`, que solo usa `VerifiedJarDownload` para jars de servidor, donde una fuente
  puede no publicar checksum.
- **Límites de red (`AppHttp`, `AtomicDownload`)** — todo lo que llega de la red se acota antes de
  creérselo. `AppHttp.ReadCappedAsync` lee las respuestas de API y de texto hasta un tope (8 MiB para
  las API, 64 KiB para los archivos pequeños que llevan un checksum o una firma) y `AtomicDownload`
  corta un paquete en su límite (1 GiB por defecto; 500 MiB el instalador, 400 MiB un JRE, 400 MiB un
  jar de servidor, 300 MiB un instalador de loader) y borra el `.part`. Toda lectura, de API o de
  descarga, tiene además un **plazo de silencio** (`AppHttp.ReadIdleTimeout`, 30 s sin un byte, que se
  reinicia con cada lectura que devuelve datos, así que una conexión lenta nunca se corta):
  `HttpClient.Timeout` deja de contar cuando llegan las cabeceras, así que antes una conexión que se
  quedaba muda a medias dejaba el aviso de actualización en «Descargando» para siempre y retenía el
  cerrojo de las novedades. Las llamadas a una API no usan `GetStringAsync`, `ReadAsStringAsync` ni
  `ReadFromJsonAsync`, que guardan en memoria todo lo que llegue (una prueba lo exige): se usa
  `AppHttp.GetStringCappedAsync`, `ReadCappedStringAsync` o `ReadJsonCappedAsync`. Todo enlace que llega dentro
  de una respuesta de API debe ser `https` en el propio host del editor (`AppHttp.RequireAllowedUrl`),
  así que una respuesta hostil no puede mandar a la app a otro servidor. La actualización y el JRE ya
  lo cumplían; ahora también los mods (Modrinth), los jars de Paper, Purpur y vanilla, los artefactos de
  Geyser y las imágenes de la tienda, con las listas en un solo archivo, `TrustedHosts`. Se comprueba la
  dirección pedida y otra vez la que contestó tras las redirecciones (`RequireAllowedFinalUrl`), porque
  una redirección es la forma en que un host de confianza pasa la petición a otro. Un jar de Paper o
  vanilla se rechaza si su API no da checksum (Purpur solo publica un MD5 y puede omitirlo, así que ahí
  sigue siendo opcional). Los clientes retiran las conexiones del grupo a los diez minutos, de modo que
  una sesión larga se entera de que un host ha cambiado.
- **Nombres de versión de una API (`RemoteVersion`)** — una versión del loader o del juego que llega de un
  servidor de descargas se comprueba antes de formar parte de una ruta o una URL; lo que no sea un nombre
  de versión se rechaza.
- **Leer los metadatos de un jar (`ZipEntryReader`)** — las entradas se leen con un límite de tamaño que
  cuenta los bytes que salen de verdad, no lo que dice la cabecera del zip; los jars anidados comparten un
  presupuesto total.
- **Nombres de archivo de una API (`AtomicDownload.PathIn`)** — es la única vía por la que un nombre
  remoto se convierte en ruta: se queda con el último segmento, así que no puede salir de la carpeta, y
  rechaza lo que Windows no guardaría tal cual (`NUL.jar`, `COM1.jar`, `x.jar:stream`, un punto o un
  espacio al final, más de 200 caracteres). Lo que va a la carpeta de mods se pide con
  `PathIn(carpeta, nombre, ".jar")`, de modo que un `.bat` ofrecido como mod es un error y no un archivo
  en la carpeta. `BrowserLauncher` abre también solo la dirección `https`/`http` ya interpretada y
  rechaza la que lleva un usuario delante.
- **`JavaCommandLine`** — Java se lanza con una **lista** de argumentos, nunca con una cadena, de modo
  que un nombre de archivo con comillas o espacios no puede cambiar cuántos argumentos hay. La casilla
  *Argumentos JVM extra* se corta con las mismas reglas que usa el sistema operativo (`Split`) y la
  línea que muestra la consola sale de `Display`, para que lo que se ve sea lo que se leería de vuelta.
- **Bibliotecas del sistema** — las pocas funciones de Win32 que llama la app (`PortService`,
  `SingleInstance`, `SystemMemory`) llevan `DefaultDllImportSearchPaths(System32)`, así que una
  biblioteca colocada junto al ejecutable o en el directorio de trabajo nunca es la que se carga.
- **`Changelog`** — las notas de "novedades" por versión que lista la sección Novedades (ver el
  flujo más abajo).
- **`UpdateService`** / **`SelfUpdater`** — `UpdateService` pregunta a GitHub si hay una release más
  nueva y elige el asset para *esta* plataforma y arquitectura (el instalador de Windows, el AppImage
  de Linux, el `.dmg` de macOS); `SelfUpdater` es quien lo aplica. Lee la **lista** de releases, no
  `/releases/latest`, porque GitHub deja las pre-releases fuera de esa última y una beta publicada
  así sería invisible para la app. Las betas solo se ofrecen con **Ajustes → General → Recibir versiones
  beta** activado (`AppSettings.ReceiveBetas`, desactivado de serie); con él apagado, quien ya esté en una
  beta la conserva hasta la siguiente estable, que la supera. Cambiarlo vuelve a comprobar en el acto, y
  una comprobación que no encuentra nada más nuevo retira lo que ya ofrecía el banner. La verificación contra el asset `SHA256SUMS.txt` de la release es
  **obligatoria**: si el checksum falta o no se puede leer, la actualización in situ se rechaza y se
  abre la página de la release en su lugar. También lo es la **firma** (`UpdateSignature`): el
  checksum viene de la misma release que el paquete y solo prueba que la descarga está entera,
  mientras que el asset `<paquete>.sig2` se comprueba contra claves públicas incluidas en la app y
  hechas con una clave privada que no vive en GitHub. Ver [Actualizaciones firmadas](signing.es.md).
- **`ServerAccessCatalog` / `ServerAccessRules`** — quién puede hacer qué en un servidor *compartido*, sin
  red ni pantalla todavía (fase 1 del [acceso compartido](shared-access.es.md)). `ServerGrant` (en
  `Models/`) es lo que se guarda de una persona: un rol y los permisos añadidos o quitados. Lo que puede
  hacer de verdad lo calcula `Effective` y nunca se guarda. El catálogo es la única tabla de permisos
  (identificadores estables para la red, un nivel de riesgo y la plantilla de cada rol) y `Check` responde si
  una persona puede cambiar el acceso de otra, devolviendo el motivo (`GrantDenial`). Los mods y los
  comandos libres no están en ningún rol salvo el del propietario, porque los dos acaban en código en el
  PC anfitrión. La nube tendrá que llegar a las mismas respuestas con su propio código, y por eso
  `ServerAccessTests` se lee como una especificación.

### Servicios de apoyo

- **`ConnectionProbe`**, **`LineProbe`** y **`JavaAddress`** — las mediciones de la prueba de
  conexión: el ping de estado de Minecraft, la ida y vuelta TCP y la bajada y subida cronometradas,
  y la consulta SRV por DNS sobre HTTPS. Ver *Prueba de conexión* más abajo. `MinecraftWire` escribe
  los paquetes, para el ping y para el despertar bajo demanda por igual.
- **`AppSettingsService`** / **`ServerStorageService`** — los dos dueños del JSON de la app:
  `settings.json` y `servers.json`. Ambos pasan por `AtomicJsonFile` y ambos informan de qué pasó al
  cargar, para que un archivo corrupto salga a la superficie al arrancar en vez de convertirse en una
  lista de servidores vacía. Los dos aceptan una carpeta de datos opcional, y `MainViewModel` acepta
  otra y se la pasa a ambos: sin eso, una prueba que se acerque a cualquiera de los dos archivos lee
  y reescribe el de verdad de quien la esté ejecutando.
- **`AppPreferences`** — entrega los ajustes guardados a los contenedores estáticos que lee el código
  que no tiene view model, al arrancar y cuando la pantalla de Ajustes cambia uno.
- **`AtomicDownload`** / **`AtomicTextFile`** — la misma garantía para los otros dos tipos de
  escritura. Una descarga aterriza en `<destino>.part` y se verifica ahí, así que una interrumpida no
  puede sustituir un archivo que funcionaba por la mitad de otro; un archivo de configuración que es
  de la app se escribe solo cuando de verdad ha cambiado, y nunca a medias.
- **`ErrorMessages`** / **`UserFacingException`** — lo que un fallo dice en pantalla. Una
  `UserFacingException` lleva una frase de los .resx y se enseña tal cual; cualquier otra excepción se
  convierte en una frase propia de la app (un archivo en uso, sin permiso, el disco lleno, sin
  conexión, un código HTTP o «algo ha fallado de forma inesperada»), y la excepción en sí va al
  registro del día. `ErrorMessagesTests` falla si el código vuelve a poner `ex.Message` delante del
  usuario.
- **`DiscordPresenceService`** — la Rich Presence de Discord por su IPC local (`DiscordIpc`: una tubería
  con nombre en Windows y un socket Unix en el resto, Flatpak y Snap incluidos), sin paquetes. `DiscordPresenceController`
  le pasa un `DiscordActivity` cada 5 segundos, lo que respeta el límite de Discord y encuentra un Discord
  abierto después. `DiscordActivity.For` es el único sitio que decide qué sale del equipo: no tiene parámetro
  para la dirección ni para los nombres de jugadores. Que no haya Discord es normal, nunca un error.
  Los dos botones de la tarjeta (web y repositorio, de `AppLinks`) van en el idioma de la app, como el
  resto: Discord no puede enseñar a cada persona el suyo.
- **`LoginStartupService`** — abre la app al iniciar sesión: la clave `Run` del usuario en Windows, una
  entrada de autostart XDG en Linux y un LaunchAgent en macOS, que lanzan esta copia con `--login`. Si está
  activado se lee del sistema cada vez, nunca se guarda, porque el usuario puede quitarlo desde fuera (el
  Administrador de tareas no borra la entrada: la marca en `StartupApproved`; GNOME escribe `Hidden=true`).
  Un arranque solo repara la entrada cuando la copia que abre ya no existe (una AppImage movida), así que una
  segunda copia abierta una vez no se la queda. Un arranque con `--login` y *empezar escondida* construye
  y activa la ventana (`MainWindow.ActivateHidden`) sin mostrarla: el ciclo de vida solo enseña la
  `MainWindow` que tiene al empezar, así que se le entrega un momento después y aparece desde la bandeja.
  Ese arranque pasa además el ciclo de vida a `OnMainWindowClose`: con la ventana principal sin mostrar, el
  primer aviso que se cerrara contaría como la última ventana y terminaría la app. Los
  servidores con `StartWithApp` arrancan en `MainViewModel.Activate`, uno detrás de otro, con sus escuchas
  de despertar ya levantadas. El desinstalador borra el valor de `Run`.
- **`SingleInstance`** — una sola copia en marcha por usuario, y un segundo lanzamiento trae la
  primera al frente. Es una garantía de corrección, no una cuestión de orden: dos copias arrancan
  cada una sus procesos de servidor y sus escuchas de wake, y dos JVM sobre la misma carpeta de mundo
  es como se corrompen los mundos. Un archivo bloqueado responde a "¿hay alguien más?" (el sistema lo
  suelta incluso si matas el proceso, al contrario que un PID file) y una named pipe lleva el aviso
  de "ponte delante".
- **`ServerNameRule`** / **`BukkitPathRule`** — el nombre de la carpeta de un servidor, comprobado
  antes de que sea un servidor que no arranca: lo que Windows prohíbe de entrada (caracteres
  ilegales, nombres reservados de dispositivo, un punto o un espacio al final) y, aparte, los dos
  caracteres desde los que Paper y Purpur se niegan a ejecutarse — incluso cuando están en una
  carpeta *por encima* de la del servidor, que no es nuestra para renombrarla.
- **`LoaderPaths`** — dónde deja cada cargador los archivos que hay que volver a encontrar (el
  directorio de versión y el archivo de argumentos con el que se lanzan Forge y NeoForge). En un solo
  sitio porque lo necesitan el instalador, el lanzador y el detector, y un cargador que falte en uno
  de los tres se instala perfectamente y luego no arranca.
- **`VerifiedJarDownload`** — anunciar el tamaño, descargar de forma atómica, verificar y avisar de
  que está. Compartido por Paper y Purpur, que solo se diferencian en el algoritmo de hash que
  publican.
- **`FileHashCache`** — el SHA-1 de un archivo, recordado mientras el archivo no cambie (la clave es
  ruta + tamaño + fecha de escritura). Si no, la pestaña de mods hashea cada jar dos veces por clic:
  una para buscar actualizaciones y otra para ver qué hay ya instalado.
- **`ContentMigrationService`** — qué pasa con el contenido instalado cuando un servidor cambia de
  familia: la carpeta `mods/` o `plugins/` anterior se aparta en vez de dejarla para que la cargue
  algo que no sabe leerla.
- **`MultiVersionService`** — ViaVersion *y* ViaBackwards, que no son intercambiables: el primero
  admite clientes más nuevos que el servidor y el segundo más antiguos, e instalar solo uno parece
  que la función está rota para la mitad de quienes la prueban. Solo servidores de plugins, y
  deliberadamente independiente del crossplay.
- **`DesktopShortcutService`** — el botón "Añadir al escritorio". Tres cosas distintas según la
  plataforma (un `.lnk`, una entrada `.desktop` que tiene que ser ejecutable y estar marcada como de
  confianza en GNOME, un enlace simbólico al bundle), todas apuntando a desde dónde se está
  ejecutando de verdad esta copia y no a una ruta de instalación supuesta.
- **`WindowBehavior`** — qué hacen minimizar y cerrar, según los ajustes. Estado global aplicado sin
  reiniciar, con la misma forma que `NotificationPreferences.Global` y `ConsolePreferences`.
- **`BrowserLauncher`** — la única manera de abrir un enlace. Solo pasan URLs http(s) absolutas,
  porque en la tienda la URL la escribe el autor de un mod, no nosotros.
- **`AppLinks`** — los sitios a los que la app lleva a la gente (el repositorio, las releases, un issue
  nuevo, la licencia, la web, la página de túneles de Playit, el EULA de Mojang), en una sola lista. La
  dirección del repositorio aparecía solo dentro de las cabeceras de las peticiones y de la comprobación
  de actualizaciones, así que la pantalla Acerca de no tenía de dónde sacarla.
- **`MarkdownParser`** / **`MarkdownBody`** — un lector de Markdown deliberadamente parcial para las
  descripciones largas de Modrinth, y el comportamiento que convierte sus bloques en controles. El
  lector va línea a línea con un método por tipo de bloque; el orden en que `BlockReader.Read` los
  prueba es lo que decide cómo se lee una línea, y `MarkdownParserTests` lo fija. `MarkdownBody` lee
  fuera del hilo de la interfaz y construye `BlocksPerTurn` bloques cada vez, para que una descripción
  larga no congele la ventana; un enlace cuyo texto no dice su sitio lleva el sitio (en punycode)
  detrás, en gris.
- **`MinecraftRange`** — si una versión de Minecraft cumple el rango que declara un mod.

## Flujos importantes

### Arrancar un servidor

```mermaid
%%{init: {"flowchart": {"wrappingWidth": 500, "nodeSpacing": 24, "rankSpacing": 26}}}%%
flowchart TD
    go(["Iniciar · Reiniciar · una llamada a un servidor dormido · un auto-reinicio<br/>No hace nada mientras se restaura una copia o ya hay un arranque en marcha"])
    free["Soltar el listener del encendido (tiene el puerto del servidor)"]

    subgraph prep["Preparando… · Iniciar y Restaurar no están disponibles"]
        s1["1 · Puerto — ¿ocupado? ofrece liberarlo"]
        s2["2 · Ruta — nombres de carpeta que Paper y Purpur rechazan"]
        s3["3 · Geyser — repara una config que escribió una versión anterior"]
        s4["4 · Dependencias — mods a los que les falta algo, sin red"]
        s5["5 · Java — busca o instala un runtime compatible"]
        s6["6 · Copia y lanzamiento — BackupCoordinator toma el mundo"]
    end

    up(["En marcha · la consola llega por lotes"])

    go --> free --> s1 --> s2 --> s3 --> s4 --> s5 --> s6 --> up
```

`ServerViewModel.Start` → `StartInternalAsync`, que se niega mientras se restaura una copia y, si no,
primero suelta el listener del encendido bajo demanda (tiene el puerto del servidor) y después:

1. **Puerto** — refresca puerto/info; si el puerto está ocupado, ofrece liberarlo (`PortService` +
   `TryFreePortAsync`). Un auto-reinicio no pregunta: se rinde y lo dice en la consola. Si quien lo tiene
   es el propio launcher (otro servidor que espera jugadores ahí), no se ofrece cerrar nada.
2. **Ruta** — `TryFixRejectedPathAsync`: Paper y Purpur se niegan a arrancar desde una carpeta cuya
   ruta tiene un carácter que no saben manejar (`BukkitPathRule`), y la app ofrece renombrar la
   carpeta en vez de dejar que falle.
3. **Geyser** — con el crossplay activado, `CrossplayService.RepairConfig` corrige una configuración de
   Geyser que escribió una versión anterior de la app.
4. **Dependencias** — `CheckContentDependenciesAsync`: los mods o plugins a los que les falta algo se
   avisan antes de arrancar, no como un crash después. Los jars se leen en el grupo de hilos.
5. **Java** — `EnsureCompatibleJavaAsync` (usa `JavaService` para leer el Java requerido del jar e
   instalarlo si hace falta).
6. **Memoria, copia y lanzamiento** — fuera del hilo de la interfaz, `PlanMemory` le pregunta a la
   Java qué es y decide los flags de memoria, y en el mismo paso aparta el techo en `MemoryBudget` (ver
   *Memoria: automática o manual* más abajo); después `BackupCoordinator.StartAsync` toma el mundo
   (esperando a cualquier copia que siga leyéndolo), hace la copia de arranque si las copias están
   activadas y el mundo ya no es el de la última copia, y llama a `ServerProcessManager.Start` **sin
   soltarlo**, para que ninguna copia se cuele entre medias. Si la copia falla, se dice en la consola y el servidor arranca
   igualmente. La línea de comandos es los flags de memoria, los flags que añade la propia app
   (`ImpliedJvmFlags`), los `ExtraJvmArgs` del servidor y el jar (o el fichero de argumentos de
   Forge/NeoForge modernos); los argumentos extra van detrás de los de la app, así que los valores del
   usuario ganan. Todos los servidores arrancan además con `-Djava.awt.headless=true`
   (`JavaServerArguments.NoWindowFlags`) salvo que los argumentos extra ya lo fijen, de modo que un mod
   que quiere abrir una ventana falla con un mensaje en vez de esperar una respuesta que nadie ve. Un arranque que aún se preparaba cuando la app empieza a cerrarse ya no lanza nada.

Todo ello puede durar minutos con un mundo grande que copiar, y el estado sigue siendo Detenido mientras
tanto, así que `IsPreparing` está activo del primer paso al último: la lista y la cabecera dicen
*Preparando…* en ámbar, Iniciar y Restaurar no están
disponibles, y un segundo arranque (otro intento de entrar con el servidor dormido, un auto-reinicio)
no hace nada (`StartPreparationTests`). Si algún paso para el arranque, el listener del encendido bajo
demanda se vuelve a levantar y la memoria apartada se devuelve
(`finally`). La salida de la
consola llega de vuelta por el evento `OutputReceived` hacia `ConsoleLines`, **por lotes**: las líneas de
los hilos del proceso se encolan y una sola tarea del dispatcher se lleva todas las que llegaron antes de
ejecutarse, con un único `AddRange` (un modpack cargando imprime miles, y una tarea por línea hacía que la
ventana fuera a tirones). Las líneas de la propia app se escriben en el hilo de la interfaz y aparecen al
instante (`ConsoleBatchingTests`).

El mapa de arriba muestra las decisiones; el diagrama de secuencia de abajo, qué envía cada capa a la siguiente.

**Diagrama de secuencia: arrancar un servidor.** Qué envía y recibe cada capa, paso a paso. [Versión interactiva](https://juanp-g.github.io/MC-ServerLauncher/docs/diagrams/index.es.html#flow-start-server), con la línea de código de cada paso.

[![Arrancar un servidor](../diagrams/img/start-server.es.svg)](../diagrams/img/start-server.es.svg)

### Memoria: automática o manual
Cada servidor tiene un `MemoryMode`. **Automática** (la de serie) deja que la app dimensione el heap;
**Manual** pasa `-Xms{MinRamGb}G -Xmx{MaxRamGb}G` igual que siempre. La decisión es `MemoryProfile.Plan`,
una función pura, y `ServerResourcesViewModel.PlanMemory` reúne lo que necesita antes de cada arranque.

- **Por qué.** Un `-Xms`/`-Xmx` fijo compromete todo lo que el heap llegó a ocupar y se lo queda: medido
  con bots en la 26.2, un servidor vacío se quedaba en 3,5-4,7 GB. Con un heap inicial pequeño, el GC
  periódico de G1 y márgenes de heap libre bajos, los mismos servidores volvían a 0,9-1,1 GB con el mismo
  tick.
- **Los flags**, cada uno solo desde la Java en la que es definitivo, porque una JVM se niega a arrancar
  con una opción que no conoce:

  | Java | Automática añade |
  |---|---|
  | desconocida, 8-11, OpenJ9 | `-Xms128M -Xmx{C}M` |
  | 12-24 | + `-XX:G1PeriodicGCInterval=15000 -XX:MinHeapFreeRatio=10 -XX:MaxHeapFreeRatio=30` |
  | 25+ | + `-XX:+UseCompactObjectHeaders` |

  `JavaService.GetRuntime` lee la versión, la VM (OpenJ9 recibe solo el tamaño del heap) y si es de 32
  bits (techo de 1 GB, avisado en la consola). `JavaService.AcceptsFlags` ejecuta `java <flags> -version`
  una vez por Java y juego de flags; si los rechaza, se quitan primero las cabeceras compactas y luego las
  opciones de G1, y la consola lo dice.
- **El techo** (`C`) es un límite, no una reserva: solo se compromete lo que se usa. Es holgado a propósito
  (con 768 MB el servidor de prueba se quedó sin memoria, con 1 GB el tick sufrió): 4 GB hasta 30 mods
  (Vanilla, Paper y Purpur cuentan como ninguno), 6 GB hasta 100 y 8 GB por encima. Un servidor pasado por
  la actualización conserva su `MaxRamGb` antiguo si es mayor.
- **El presupuesto.** `MemoryBudget` guarda los techos de los servidores en marcha o preparándose; entre todos pueden usar
  la mitad del equipo (`SystemMemory.TotalMb`), o todo menos 2 GB con *Este PC es solo para servidores* en
  Ajustes (`MemoryPreferences.DedicatedMachine`). Un servidor que no cabe recibe lo que queda, nunca menos
  de un suelo (1,5 GB, 2,5 GB con mods), y nunca se le impide arrancar. Los servidores en Manual reservan su
  `MaxRamGb`. Mirar lo que queda y cogerlo es un solo paso, `MemoryBudget.PlanAndReserve`: por separado, dos
  servidores arrancados casi a la vez veían la misma memoria libre y recibían los dos toda. Un arranque que
  acaba sin proceso devuelve su parte (`MemoryReservationTests`).
- **Migración.** `MemoryMode` admite null: null es un servidor guardado antes de que existiera la elección.
  Funciona en Automática y enseña una banda de una línea en su cabecera (`ShowMemoryNotice`) con
  *Entendido* y *Volver a manual (mín–máx GB)*; Automática nunca escribe `MinRamGb`/`MaxRamGb`, así que la
  vuelta atrás es solo cambiar el modo. Un servidor nativo (Horizon, Pumpkin) no tiene heap de Java y
  nunca la enseña.
- **Los argumentos del usuario mandan sobre el modo.** `JvmArgs.SetsMemory` encuentra argumentos extra que
  fijan el heap, eligen un recolector distinto de G1 o ajustan cómo se devuelve la memoria (`-Xmx`,
  `-XX:+UseZGC`, el `-XX:+AlwaysPreTouch` de Aikar…); ese servidor va en Manual diga lo que diga, y la
  página Rendimiento explica por qué. `-XX:+UseG1GC` solo no cuenta. `run.bat` y `user_jvm_args.txt`
  mantienen los números de Manual para arrancar fuera de la app.
- **El techo aprende.** La estimación es solo por dónde empieza un servidor. `MemoryLearner` (puro) lee las
  últimas ejecuciones del historial de memoria y calcula el siguiente techo: una ejecución cuenta si duró 20
  minutos, tuvo un jugador y su heap vivo se quedó por debajo del 85 % de su techo (la que llegó al 85 % la
  frenó el techo, así que enseña el techo y no la necesidad, y cuenta como presión); el siguiente techo es 1,6
  × el p95 del pico vivo de las últimas diez que cuentan, redondeado hacia arriba a 512 MB y nunca por debajo
  del suelo. **Baja** solo con al menos tres ejecuciones que cuentan y como mucho 1 GB por arranque; **sube**
  al momento: ×1,5 tras quedarse sin memoria, 1 GB o ×1,25 (lo que sea mayor) tras otra presión, también en
  el reinicio tras un crash (el siguiente arranque espera a que se escriba el historial de la ejecución que
  acaba de terminar). Solo se aprende de ejecuciones en Automático y el presupuesto sigue teniendo la última
  palabra. Una subida puntual desde la página de Rendimiento se suma encima.
- **Presión.** `MemoryPressure` (puro, con la hora dada por quien llama) dice que un servidor va corto de
  memoria a partir del log de GC, tras 3 minutos de gracia: más del 75 % del techo vivo tras cada limpieza
  durante 2 minutos (al menos tres), el recolector con el servidor parado más del 10 % de los últimos 2
  minutos, una limpieza completa que nadie pidió (se mantiene 5 minutos) o quedarse sin memoria. Un
  `System.gc()` forzado no cuenta. Alimenta la tarjeta Rendimiento y la banda, que dice cuánta memoria tendrá
  el servidor tras reiniciar (con el mismo plan que usará el arranque), y la ejecución se guarda como
  `Pressured`, que es lo que lee el aprendiz.
- **El agente de memoria.** Con menos del 15 % de la memoria del PC libre, a un servidor Automático se le puede
  pedir que devuelva memoria antes. `agent/` contiene un agente de Java 8 sin dependencias (una clase, unos 10
  KB) que la app incrusta como `Resources/agent/mcsl-agent.jar`, copia a la carpeta oculta de memoria del
  servidor (`MemoryAgent.Install`, que comprueba su SHA-256) y carga con el flag relativo
  `-javaagent:.mcserverlauncher-memory/mcsl-agent.jar=.mcserverlauncher-memory`. **La app decide y el agente
  solo ejecuta:** cada 10 s `MemoryAgentPolicy` (pura) compara la memoria libre del equipo con el 15 % y el
  25 % y escribe `control` (como mucho 1 KB de `clave=valor`; solo `MinHeapFreeRatio`, `MaxHeapFreeRatio` y
  `G1PeriodicGCInterval`, cada uno validado, y un máximo por debajo del mínimo descarta los dos). Un servidor
  sin nadie aprieta por debajo del 15 % libre (márgenes 5/15 %, una limpieza periódica cada 5 s); con jugadores
  espera al 10 %; todo vuelve a 10/30 % y 15 s por encima del 25 %. El agente lee `control` cada 5 s, lo aplica
  con `HotSpotDiagnosticMXBean.setVMOption` (por reflexión, a través de la interfaz exportada, así que también
  carga donde ese módulo falta) y escribe `status.json` (heap reservado y en uso, lo vivo tras las últimas
  limpiezas, las opciones vigentes, el último error) escribiendo un archivo temporal y renombrándolo; la
  tarjeta de RAM prefiere ese informe al log de GC cuando es reciente. No abre sockets, nunca llama a
  `System.gc()`, y `premain` atrapa cualquier `Throwable`, porque uno que escapara impediría arrancar el
  servidor. **Se puede apagar de tres maneras:** un servidor Manual (o con argumentos propios que fijan la
  memoria) nunca lo lleva, ni una Java que no sea HotSpot o sea anterior a la 12; el ajuste *Ajustar la memoria
  en caliente* en Ajustes; y `MCSL_NO_AGENT=1` en el entorno. Si la JVM no puede cargarlo (los tres mensajes que
  escribe se buscan al principio de la línea, que el chat de un jugador nunca ocupa) y el servidor muere en el
  primer minuto, el par de esa Java y este agente se anota en
  `%APPDATA%\McServerLauncher\memory-agent-failures.json`, la consola lo dice y el servidor arranca de nuevo
  sin él, ahora y en cada arranque posterior.
- **Compilar el agente.** `python agent/build.py` (o `agent/build.ps1`, `agent/build.sh`) compila con
  `--release 8` y escribe el jar con un zip determinista pequeño (sin comprimir, fechas y permisos fijos,
  entradas en orden fijo): el `jar` del JDK escribe una línea `Created-By` con su versión, así que dos JDK daban
  dos jars. La clase en sí es idéntica byte a byte en JDK 21 y 25. El jar y su SHA-256 están en el repositorio,
  `.github/workflows/agent.yml` lo recompila y falla si los bytes difieren, y una prueba compara la copia
  incrustada en la app con `agent/mcsl-agent.jar.sha256`; así ni `publish.ps1` ni los workflows de release
  necesitan un JDK.

### Medir la memoria de un servidor
Un proceso visto desde fuera dice cuánta memoria ocupa, no cuánta necesita: entre una limpieza y la
siguiente el heap está lleno de basura. Solo el recolector sabe qué ha sobrevivido, así que la app le pide a
la JVM un log de GC y lo lee mientras el servidor corre. Nada de esto cambia cómo arranca un servidor: es la
evidencia con la que las fases siguientes dimensionan el techo.

- **El log.** `GcLogging.FlagsFor` añade `-Xlog:gc:file=.mcserverlauncher-memory/gc.log:uptime,level,tags:
  filecount=2,filesize=8M` en un HotSpot desde Java 11, tanto en Automática como en Manual, salvo que los
  argumentos extra ya configuren `-Xlog`. La ruta es relativa a la carpeta del servidor (`-Xlog` separa sus
  partes con dos puntos y una letra de unidad lo rompería), la carpeta se crea antes y se borran los archivos
  de la ejecución anterior; si no se puede crear, el flag no se pone, porque un log que no se abre impide
  que la JVM arranque. La carpeta oculta queda fuera del mundo, así que las copias de seguridad no la leen.
- **Leerlo.** `GcLogLine` es un analizador puro de las pausas de G1, Serial y Parallel y de las
  colecciones mayores de ZGC. Solo las colecciones young, mixed, full y major dicen qué está vivo; Remark y
  Cleanup solo cuestan tiempo, y un `System.gc()` se anota pero nunca cuenta como necesidad. `GcLogTail`
  sigue el archivo mientras la JVM lo escribe: una línea a medias espera, una rotación o un archivo más
  corto vuelve a empezar por arriba, y cada llamada lee 256 KB como mucho, fuera del hilo de la interfaz.
- **La cifra.** La tarjeta de RAM muestra la memoria privada del proceso (`ProcessMemory`: bytes privados
  en Windows, las páginas privadas de `smaps_rollup` en Linux, el working set en el resto y con ZGC, cuyo
  heap no cuentan los bytes privados), no el working set del Administrador de tareas. Debajo, *Java: X de Y*
  es lo que está en uso tras la última limpieza y lo que Java tiene reservado al sistema.
- **El historial.** `MemorySessionTracker` es puro y recibe las horas como argumentos. Empieza con el
  proceso, así que los picos del arranque cuentan, y guarda el pico y el p95 de lo que siguió vivo (un
  histograma en pasos de 1 MB, no una lista), la memoria comprometida y privada máximas, el tiempo en
  recolección, las colecciones completas y forzadas, los fallos de evacuación, jugadores, distancias, mods,
  el techo y cómo acabó. Cuando el servidor se detiene, `MemoryHistoryStore` guarda las últimas 30
  ejecuciones de cada servidor en `%APPDATA%\McServerLauncher\memory\<id>\history.json`, que se poda con
  los servidores igual que el registro de contenido. Una ejecución sin colecciones ni falta de memoria no se
  guarda.

### Rendimiento: la tarjeta, la banda y las soluciones
La quinta tarjeta dice cómo lo lleva el servidor; una banda de una línea aparece bajo la cabecera solo
mientras algo va mal durante un rato; *Ver soluciones*, en la banda, abre una página que sustituye a las
pestañas.

- **Leer la consola.** `PerformanceParsers` lee el aviso `Can't keep up!` del propio servidor y las
  respuestas de `spark tps`, del `tick query` de vanilla y del `tps` de Paper. Todo se ancla al principio del
  mensaje (`ConsoleLineClassifier.MessageBody`), así que un jugador que escriba lo mismo en el chat no cuenta
  para nada. Los formatos se fijaron con salidas reales (Fabric con spark 1.10, Paper 26.2) y hay tres
  trampas: la etiqueta `[⚡]` de spark llega como `?` o como bytes mal leídos en Windows, Paper colorea su
  consola con secuencias ANSI dentro de la línea, y los decimales siguen la configuración regional (`20,0`).
  Vanilla imprime las últimas líneas de `tick query` sin prefijo de log, y spark imprime los TPS con uno *o*
  dos decimales.
- **Preguntar.** `PerformanceProbe.Candidates` elige los comandos que pueden funcionar en el servidor, el
  mejor primero: spark (instalado, o incluido en Paper y Purpur desde 1.21), `tick query` (1.20.3 en
  adelante) y el `tps` de Paper. Cada 30 s (un tick de cada 15 del temporizador de 2 s, contado antes del
  recorte con la ventana en la bandeja) el modelo de vista escribe el comando y, durante cinco segundos,
  `OnServerLine` ofrece cada línea a la sonda *lo primero*: las que son la respuesta se tragan, así que no
  llegan ni a la consola, ni al log en disco, ni al historial de jugadores. Un comando desconocido, o tres
  preguntas sin respuesta, pasan al siguiente; lo que escriba el dueño desarma la sonda para que vea lo que
  pidió. Las respuestas van al emisor de la consola, así que los operadores dentro del juego no las ven
  (comprobado con un operador conectado a Paper).
- **Juzgar.** `PerformanceMonitor` es puro y recibe la hora como argumento. Solo avisa de problemas que
  duran: no se juzga nada en los 2 minutos posteriores a `Done` (al servidor se le pregunta desde los
  primeros segundos y la tarjeta muestra la cifra en gris, y los silencios de ese rato no cuentan contra el
  comando), ni mientras se hace una copia
  (`BackupCoordinator.CopyingChanged`) ni 30 s después. TPS por debajo de 18 o MSPT por encima de 50 es
  Saturado, por debajo de 19,5 o por encima de 40 es Justo, tras dos lecturas malas de spark y tres de los
  demás; tres `Can't keep up!` en 5 minutos es Saturado, uno o dos Justo, y un retraso de más de un minuto es
  un salto de reloj (el PC despertando) y se ignora; CPU al 90 % durante 2 minutos es Saturado y al 75 %
  durante 3 Justo; quedarse sin memoria es Saturado al momento. La memoria se juzga con el log de GC mediante
  `MemoryPressure` (ver *Memoria: automática o manual*), nunca con el working set, y por sí sola solo da Justo.
- **La tarjeta y la banda.** `ServerResourcesViewModel.Performance.cs` alimenta al monitor con la misma muestra que
  alimenta las tarjetas de CPU y RAM (muestrear dos veces estropearía la cifra de CPU). La tarjeta muestra los
  TPS cuando se pueden medir y una palabra (Bien, Justo, Saturado) si no; la banda es una línea de 26 px con
  puntos suspensivos, ámbar o roja, que se cierra hasta el siguiente arranque.
- **La página de soluciones.** `PerformanceSolutionsViewModel` sustituye a las pestañas del servidor (así
  también sirve en Vanilla, que no tiene pestaña Mods) y ofrece, cada cosa con un botón y la nota de que se
  aplica al reiniciar: `PerformanceAdvice` (una función pura) baja la distancia de simulación a 6 (4 si está
  saturado) y la de visión a 10 (8), nunca por debajo de la de simulación; más memoria solo cuando la causa es
  la memoria y el PC puede prestarla (2 GB más, dejando 2 GB libres, como mucho tres cuartas partes del
  equipo y 32 GB; `SystemMemory.AvailableMb` lee `GlobalMemoryStatusEx` o `/proc/meminfo`). En un servidor
  Manual la subida pasa a ser su máximo; en uno Automático es puntual para el siguiente arranque, guardada en
  el historial de memoria (`NextStartBoostMb`) y nunca en los ajustes del servidor. Si `spigot.yml` fija una
  distancia en Paper, `PaperDistanceOverride` lo dice en vez de ofrecer un cambio que no haría nada. Los
  mods salen de `Resources/performance-picks.json` (lithium, ferrite-core, modernfix, krypton, scalablelux,
  canary, chunky y spark; nada que cambie cómo se juega, y sin C2ME), filtrados por cargador, por lo
  instalado y por conflictos, y solo se muestran si Modrinth tiene una versión para el cargador y la versión
  del servidor. Instalar pasa por `ServerModsViewModel.InstallModAsync`, como cualquier otra instalación.

### La ventana: secciones, el panel de nuevo servidor y el movimiento
La ventana principal es un **menú lateral** de cinco secciones —Servidores, Túneles, Novedades, Ajustes,
Acerca de— que comparten una celda de `MainWindow` y se cambian por `IsVisible` (`MainViewModel.Section`), así
que cada una conserva su estado (la consola su scroll, un formulario a medias su texto) mientras otra
está en pantalla.

- **Servidores** es la lista y el detalle del servidor elegido. **«+ Nuevo»** abre `NewServerView` en
  el detalle en lugar de un diálogo: un clic en una tarjeta elige de dónde sale el servidor (hecho
  aquí, una carpeta que ya tiene uno, un modpack o un mundo de un jugador) y pasa a un único formulario en dos columnas. Lanza
  `Completed(NewServerResult)` o `Cancelled`, y `MainViewModel.FinishNewServerAsync` (con `NewServerSetup`) hace los mismos
  pasos tras cualquiera de los dos orígenes. Lo que comprueba antes de escribir nada, y en qué orden, es
  `NewServerChecks`; el panel lee sus controles, enseña lo que le devuelve y está repartido por tareas
  (`NewServerView.Pack.cs`, `NewServerView.Existing.cs`, `NewServerView.World.cs`). Un rechazo o una pregunta no son una ventana:
  salen en una franja encima de los botones (`NoticeStrip`, que pinta un `NoticeViewModel` al que el
  panel espera), con el formulario cerrado mientras una pregunta aguarda respuesta. Elegir un servidor con el panel abierto enseña ese
  servidor y guarda el panel como borrador (`HasNewServerDraft`); una descarga ya empezada sigue y el
  servidor entra en la lista al terminar. La tarjeta de arriba de cada servidor (`ServerCardView`) es
  también la vista previa de la página **Apariencia** de su configuración (`AppearanceSection`), que
  edita la imagen, el nombre y el MOTD como dos líneas con estilo letra a letra (`MotdDocument`);
  `WakeSign` escribe el «entra para encenderlo» que enseñan tanto el listener del servidor dormido
  como esa vista previa. El lápiz del cartel abre esa página y **Configurar** abre la configuración
  donde se dejó: una sola página para lo que antes eran tres diálogos.
  - **Los colores del MOTD** (`AppearanceSection.Colors.cs`). La barra de formato lee lo que tiene el
    texto donde está el cursor —su color con nombre, sus formatos pulsados— y abre, dentro de la
    tarjeta, los 16 códigos, los recientes, un degradado entre dos colores repartido letra a letra
    (`MotdDocument.SetGradient`) y, donde `MotdDocument.HexWorksOn` dice que el servidor lo muestra
    (Paper y Purpur desde la 1.16), un color RGB libre escrito en la forma larga `§x§R§R§G§G§B§B`; en
    los demás, el degradado cae al más cercano de los 16. La barra se actualiza con
    `Dispatcher.UIThread.Post`, nunca desde los eventos de la propia caja: mientras se maneja una
    tecla la caja mueve el cursor antes de avisar del texto nuevo, y leer el documento en ese momento
    —con el cursor pasado de su final— lanzaba desde dentro de la tecla y dejaba letras perdidas o
    repetidas.
- **Túneles** (`TunnelsViewModel`/`TunnelsView`) lee a la vez todas las claves de Playit que la app
  encuentra —el agente de la app, el `playit.toml` de un agente instalado, una clave guardada—, junta
  lo que ve cada una (`TunnelInventory`) y ofrece los arreglos que puede hacer. La cuenta se lee una
  vez poco después de arrancar (`PrefetchAsync`, un segundo tras el inicio), para que la pantalla
  salga llena la primera vez, y de nuevo cada vez que se abre. La tarjeta de la cuenta dice si está
  conectada y si algún agente reenvía tráfico de verdad, y muestra cada vía de entrada en su propia
  línea (el agente de la app, el Playit instalado, una clave guardada antigua) con su estado y sus
  botones. Un Playit abierto a mano, sin servicio (`playitd.exe` o un `playit-windows-…exe`), se detecta por
  su proceso, distinguiéndolo del agente de la app por la ruta (`PlayitManager.IsHandStartedAgent`), y
  figura como activo sin botones de parar.
  Un Playit instalado cuya clave no se puede leer sigue estando instalado: desde el agente 1.1.0 su
  servicio de Windows deja `%ProgramData%\playit_gg` solo para SYSTEM y Administradores (y en Linux la
  clave es del usuario `playit`), así que la tarjeta se guía por el servicio y conserva sus botones; solo
  sin servicio y sin clave dice que no hay Playit. La ventana de Playit (`playit-gui.exe`) no es un agente.
  Los túneles de ese Playit los da el propio servicio (`PlayitInstalledAgent`): en Windows responde a
  cualquier usuario con sesión iniciada en la tubería `playitd-system`; en Linux, a los del grupo `playit` en
  `/run/playit/playitd.sock` (su instalador añade a quien lo instala desde la 2.x), en el idioma que lee
  `PlayitAgentIpc`. Se le pregunta siempre que no se pueda leer la clave del propio servicio, aunque haya otra
  en la carpeta del usuario: la 0.17 dejaba ahí una, que deja de ser la del servicio al volver a vincular Playit.
  Solo se envía `subscribe`, en la versión con la que saluda el servicio (2 en los agentes 1.x, 3 en los
  2.x), porque la misma tubería acepta órdenes de pararlo o cambiarle la clave. La respuesta no trae el
  nombre ni el protocolo de cada túnel (`PlayitTunnel.KnowsProtocol`), así que `TunnelInventory` toma el
  protocolo del servidor que usa el puerto, y como no hay clave con la que cambiarlos, esas filas son de
  solo lectura y nunca se dan por duplicadas. La clave de la app no cubre ese hueco: `/tunnels/list` cuenta los
  puertos de toda la cuenta, pero solo lista los túneles del agente que pregunta, aunque se pidan los de otro por
  su id. Por eso la fila dice que el agente es el instalado en este PC, y un guion con una explicación al pasar el
  ratón ocupa el lugar del nombre, y el del protocolo cuando el puerto no lo aclara.
  Solo si el usuario pulsa **Ver nombres** lee `PlayitInstalledKey` esa clave: la app lo explica, el sistema pide
  permiso de administrador, y un programa del sistema (`type` de `cmd`, o `pkexec cat`) lee el archivo y lo
  entrega por una tubería o por su salida, nunca con otro archivo. La app comprueba con Playit que la clave es la
  del agente en marcha y la guarda cifrada (`AppSettings.PlayitInstalledSecretKey`). Se olvida con **Olvidar
  clave**, cuando Playit la rechaza o cuando ese Playit se ha enlazado a otro agente. Va después del archivo del
  servicio y antes de uno viejo en la carpeta del usuario (`PlayitKeys.InstalledFrom`). El servicio de Playit tiene
  esos nombres y no los pasa; si algún día lo hace, esto debería desaparecer.
  `PlayitTunnelCache.WithInstalledAsync` los suma a lo que
  leen las claves, para las tarjetas de los servidores y antes de crear un túnel. Mientras está apagado se
  conservan los últimos túneles que dio, así que sus servidores dicen que su agente está parado. Si ese
  Playit está y no puede decirlo (parado, sin conexión, por encima del límite de agentes de la cuenta, sin
  permiso, abierto a mano), la tarjeta dice cuál es el motivo y la lista es una `PartialTunnelList`: lo que
  contiene se cree, y un túnel que falte en ella no se da por inexistente, para no invitar a crear otro. `PlayitAccountStatus` toma esas decisiones como función pura; `TunnelLaneViewModel` solo las
  viste para la vista. Hasta que Playit responde la primera vez, el titular dice que está comprobando.
  Encima de la tabla, una línea dice cómo va la **red de Playit**; su botón cambia la pantalla por la
  página de la red (`IsNetworkPage`, una página de la misma vista con su vuelta atrás, no una ventana).
  Playit no tiene página de estado, así que `PlayitNetworkService` la mide como lo hace ping.playit.gg, sin
  cuenta: el servidor de prueba de cada región (`https://{código}.rt.playit.gg`) responde con el centro de
  datos que lo atendió (`{"dc":"madrid-2","dc_id":37}`), y unas peticiones `HEAD` cronometradas después dan
  la mediana del ping y el jitter. `POST api.playit.gg/info/pops` dice qué centros de datos están caídos y
  `/query/region` a qué región va este equipo, que la página marca. `PlayitNetworkCatalog` guarda las 22
  regiones y qué centros de datos son de cada una (la tabla que trae ping.playit.gg) y juzga cada respuesta
  como función pura: una región atendida desde un centro de datos de otra va **redirigida** (el
  2026-11-14, Polonia por Estocolmo), una que no responde o que Playit da por caída está **sin respuesta**,
  y un id que la tabla no conoce nunca cuenta como redirigida. Mide al abrir la pantalla, como mucho cada
  tres minutos, y cuando se pide; nunca en segundo plano.
- **Novedades** (`NewsViewModel`/`NewsView`) lista la versión que espera a instalarse (con el mismo
  *Actualizar ahora* de la banda), los avisos del archivo firmado (ver *Anuncios* más abajo) y las notas
  de cada versión que esta compilación conoce (`Changelog.All`). A la izquierda, la lista (primero los
  avisos, tres hasta *Ver más*, y después una fila por versión); a la derecha, el artículo de la entrada
  elegida. Las notas de una versión son un archivo estructurado, `Resources/Releases/X.Y.Z.json` (ver
  [Notas de versión](release-notes.es.md)), que lee `ReleaseNotesParser` a través de
  `ReleaseNotesCatalog`; `NewsEntries`, puro, convierte notas y avisos en las filas, los filtros y lo que
  afecta a los servidores del usuario. `GifFrames` lee las animaciones de un artículo. Cada imagen es una `NewsMediaCard`, colocada según el `mediaLayout` de la nota (`GalleryPanel`, `SidePanel` o miniaturas), y `NewsLightbox` la amplía dentro de la sección. `NewsBoard` decide, como función pura, qué se lista y qué está sin leer;
  `NewsState` recuerda lo leído en un archivo propio, `news-state.json`, y no en los ajustes. Mientras
  hay algo sin leer, el menú lateral lleva una marca (`Views/NewsBadge`: un número, un punto, un punto
  que late o nada, a elegir en Ajustes). Abrir la sección lo da por leído, pero las entradas conservan su
  propia marca hasta que acaba la visita o se pulsa *Marcar todo como leído*, para que haya algo que mirar
  en una lista recién abierta. Con **Mostrar anuncios** apagado la sección es solo el historial y nada
  marca el menú.
- **Ajustes** (`SettingsViewModel`/`SettingsView`) guarda al cambiar; no hay diálogo. Sus páginas
  son General, Notificaciones, Anuncios (el interruptor general, el estilo que usa el menú con una muestra
  en vivo, dónde sale la banda de un aviso urgente, si además notifica y qué tipos se quieren), Colores y
  Jugadores (el historial). Un color se edita con
  `Views/ColorChooser`: una paleta elegida para leerse bien sobre las superficies oscuras
  (`Imaging/ColorPalette`), el espectro y la barra de tono de `Avalonia.Controls.ColorPicker` si se
  piden, y una línea que dice si el color se va a leer —contraste WCAG contra el fondo de la consola,
  4,5 para el texto de la consola y 3 para los colores de las notificaciones—. La caja `#RRGGBB` se
  queda, y un código a medio escribir nunca llega al ajuste: un color tecleado se usa y se guarda tras
  medio segundo sin escribir, o en el momento al salir de la página. Un ajuste que no se puede escribir
  (disco lleno, el archivo en manos de otro programa) pone un aviso arriba de la página que dice por
  qué, hasta que un guardado funciona.
- **Acerca de** (`AboutView`) enseña la versión, la búsqueda de actualizaciones y los enlaces.
  `UpdateCheck` separa las respuestas que puede tener *Buscar actualizaciones* —al día, hay una
  nueva, no se pudo preguntar—, que antes se veían igual. «No se pudo preguntar» incluye que GitHub
  conteste con un error (el límite de peticiones manda 403 o 429, una caída 5xx) o con algo que no es
  la lista de versiones: `UpdateService.CheckAsync` lanza en esos casos y solo devuelve null cuando
  preguntó y no hay nada más nuevo. Si no, el límite de peticiones se leía como «al día» y quitaba
  una actualización que ya estaba ofrecida.

El **movimiento** vive en un solo archivo, `Styles/Motion.axaml`, y un test impide que una vista
declare el suyo. Los menús tienen una sola marca que se desliza hasta lo elegido en lugar de una por
elemento: `Controls/SlidingIndicator` coloca un `Border` y deja que una transición lo mueva, y sus dos
subclases dicen dónde —`TabUnderline` bajo el título de la pestaña elegida, `SelectionMarker` al lado
o detrás del hijo de un panel con la clase `on` (el menú lateral, las páginas de Ajustes)—.
`Behaviors/BeaconBehavior` da a «+ Nuevo» su recordatorio periódico alternando dos clases que
arrancan una animación de estilo corta, y el halo de la marca que late en Novedades
(`Border.newspulse`) también está ahí. En el chat, un mensaje que llega mientras alguien mira entra deslizándose
desde su lado, los de los jugadores desde la izquierda y los del dueño desde la derecha (`Grid.arriving`), y el resto
de la conversación sube para hacerle sitio (`StackPanel.flow`): `ServerChatView` la baja lo mismo que se ha
desplazado la lista y una transición la devuelve. Lo que ya estaba al abrir la pestaña no se mueve.

> **Los fotogramas no pueden depender del idioma.** Avalonia lee `Cue` y `KeySpline` con la cultura del
> sistema: en un Windows en español `Cue="96.4%"` y `KeySpline="0.45,0,0.25,1"` no se entienden y la
> animación se queda en su primer fotograma sin avisar. Solo porcentajes enteros y sin `KeySpline`
> (la curva se dibuja con más fotogramas); `MotionTests` lo comprueba.

### Crear un servidor

`ServerProvisioningService` resuelve la versión, consigue el Java, instala el servidor y escribe sus primeros archivos.

**Diagrama de secuencia: crear un servidor.** Qué envía y recibe cada capa, paso a paso. [Versión interactiva](https://juanp-g.github.io/MC-ServerLauncher/docs/diagrams/index.es.html#flow-create-server), con la línea de código de cada paso.

[![Crear un servidor](../diagrams/img/create-server.es.svg)](../diagrams/img/create-server.es.svg)

### Un servidor a partir de un mundo de un jugador
El panel de nuevo servidor enseña los mundos de la carpeta `saves` del jugador, y acepta cualquier otra carpeta o un
`.zip`. Por defecto el servidor recibe **una copia** y en el original no se escribe nunca: `WorldFiles` solo sabe abrir
archivos para leerlos, y los comparte con quien más los tenga abiertos.

`WorldImporter` copia en dos pasos, como se instala un modpack: `StageAsync` copia a una carpeta propia dentro de la del
servidor, y `Commit` la pone en su sitio de una vez. Se rechazan un mundo abierto en el juego, uno que cambió mientras se
copiaba, un archivo cuya suma de comprobación no cuadra y un zip inseguro o que dice ocupar un tamaño increíble, y el
servidor nunca llega a tener medio mundo. Lo que un servidor no hace por sí mismo se hace en la copia:

- **El inventario y la posición del dueño** (`WorldOwnerFile`). Hasta la 1.21.11 el juego guarda a su dueño dentro de
  `level.dat`, donde un servidor no mira, así que el jugador se pasa a `playerdata/<id>.dat`. Los bytes se mueven, no se
  reescriben.
- **Las reglas** (`WorldSettings`). El modo de juego, la dificultad y el modo extremo se escriben en `server.properties`,
  que manda sobre el mundo: sin ellas, un mundo en Creativo y Pacífico salió en Supervivencia y con monstruos.
- **El Nether y el End** se quedan donde los tiene el juego (`DIM-1`, `DIM1`, o `dimensions/` desde la 26.1). Paper y
  Purpur los sacan de ahí ellos solos en el primer arranque.
- **La versión** (`WorldVersionOrder`). Una más antigua que la del mundo se rechaza, porque lo daña y el juego no siempre
  lo dice. Las fechas de salida por sí solas dan un orden equivocado, así que la última palabra la tiene el jar ya descargado.

**El mismo mundo en vez de una copia** (`SharedWorld`, `CreateAroundWorldAsync`) es una opción del formulario, apagada de
serie. `level-name` recibe la ruta entera de la carpeta y `ServerConfig.SharedWorldFolder` recuerda que lo hizo la app;
los dos tienen que coincidir o el servidor se trata como uno con mundo propio. La app hace una copia de seguridad al crear
el servidor. Antes de cada arranque (`StartPreflight.SharedWorldIsReadyAsync`, y `SharedWorld.HandOver` justo antes de
lanzarlo) pregunta si el juego tiene el mundo abierto y si su versión sigue siendo la del servidor. Paper, Purpur y los
tipos nativos quedan fuera, porque mueven las dimensiones a donde el juego ya no las encuentra; y también macOS, donde .NET
no puede preguntar por el bloqueo que Minecraft mantiene sobre `session.lock`.

**Cuando el jugador abre ese mundo en el juego**, con el servidor parado, `SharedWorldWatch` lo nota por ese bloqueo, cada
dos segundos, y `LanAnnouncements` escucha el mensaje de *Abrir en LAN* del juego, en `224.0.2.60:4445` y solo si sale de
este ordenador. `WakeOnDemandController` se lo dice entonces a quien vea el servidor en su lista, y nunca lo arranca encima
del mundo abierto. Cuando ya está abierto en LAN, `LanRelay` ocupa el puerto del servidor y pasa cada jugador al juego: la
dirección y el túnel que ya tienen los amigos siguen sirviendo. El juego no conoce la lista blanca ni los baneos del
servidor, así que los consulta el relé con el nombre del inicio de sesión, y luego el propio juego comprueba la cuenta. Los
jugadores de Bedrock no pueden entrar así. Lo fijan `SharedWorldTests` y `SharedWorldInGameTests`.

### Java automático
Al **crear**, `NewServerView` pide a `MinecraftVersionService` el Java necesario y llama a
`JavaService.EnsureJavaAsync`. Al **iniciar**, `ServerViewModel` lee la versión de Java embebida en
`server.jar` (`version.json`) e instala/usa un runtime compatible, guardando la ruta en
`ServerConfig.JavaPath`.

Dos huecos en lo que publica Adoptium marcan las reglas (`JavaCompatibilityTests`, `ArmPlatformTests`).
**No hay Java 16**, que es lo que declaran Minecraft 1.17 y 1.17.1, así que 17 cuenta como compatible
con 16 y es lo que se descarga. Y **no hay JRE ARM** de Java 8, 16 ni 17 para Windows, ni de 8 para
macOS: en esos dos sistemas un equipo ARM pide primero `aarch64` y, si no hay, `x64`, que Windows 11
emula y macOS ejecuta con Rosetta; Linux no tiene ese recurso. El agente de Playit sigue el mismo
razonamiento en Windows ARM y usa la build x64.

### Túnel de Playit
La primera vez que el usuario conecta Playit, `MainViewModel.EnsurePlayitAgentAsync` muestra el
diálogo de código de configuración (abre `playit.gg/l/setup-third-party` solo al pulsar), canjea el
código pegado con `PlayitPartnerService.CreateAgentAsync` por una clave secreta de agente por
usuario y la guarda cifrada. Si la clave no se pudo cifrar, o la cuenta supera su límite de agentes,
se dice en una franja en lo alto de la ventana (`NoticeStrip`, la misma que usa el panel de nuevo
servidor) que no detiene nada, no en un diálogo. Al crear un servidor (o con el botón "Crear túnel"), `MainViewModel`
llama a `PlayitApiService.EnsureMinecraftTunnelAsync` con esa clave. La dirección pública la detecta
periódicamente `ServerTunnelViewModel` con `GetTunnelAsync`, emparejando por puerto local **y
protocolo**: un servidor con crossplay tiene dos túneles, así que toda búsqueda pasa por
`PlayitApiService.Match`, la única definición de «el mismo túnel». La lista de túneles se comparte
entre servidores tras una caché de 25 segundos para que N servidores no hagan N llamadas; la ráfaga
corta de consultas posterior a crear un túnel pasa `fresh: true` para saltársela, porque playit tarda
unos segundos en publicar la dirección y si no la primera respuesta vacía se les serviría a los
reintentos; crear un túnel lanza esa misma ráfaga en el lado de Java, que antes esperaba al
temporizador de 30 segundos. `/agents/rundata` responde por un solo agente, así que la lista se arma con todas
las claves que tiene este equipo (el agente de la app y el que instaló el usuario; `FetchFromEveryKeyAsync`):
un túnel en cualquiera de los dos es el del servidor, crear uno mira primero los dos para no hacer un segundo
en el mismo puerto, y un agente al que no se llega convierte toda la respuesta en «no se pudo preguntar» en
vez de «no hay túnel». La caja de la dirección es de solo lectura — enseña lo que Playit ha
asignado, no una preferencia — y la línea de debajo es `TunnelAddressState` (`Waiting` / `NoTunnel` /
`Ready` / `Failed` / `NoKey` / `InstalledSilent` / `Off`), la hermana de `BedrockAddressState`: tres situaciones distintas se dibujaban
como una sola caja vacía.
Sin ninguna clave con la que preguntar, la línea es `NoKey` en vez de `Failed`: no promete un reintento
que no puede funcionar. `InstalledSilent` es la lista incompleta de arriba: puede que el túnel lo tenga el
Playit instalado, y la dirección guardada se conserva. Cuando la cuenta responde y el túnel no está, la dirección se vacía en vez
de conservarse (`TunnelAddressSync`): un servidor con crossplay cuyo puerto Bedrock se había movido
seguía enseñando la dirección del túnel que había dejado, que para entonces llevaba a otro servidor.
Solo una petición que falla conserva la última dirección. Con Playit apagado en el servidor el estado es
`Off`, no una espera que no terminaría nunca.

**La dirección propia del dueño.** Quien abrió el puerto en el router escribe `ServerConfig.OwnAddress` en la
página de red de la configuración, y desde entonces es `ServerTunnelViewModel.PublicAddress`: lo que enseña la
caja, copia Copiar, manda `InviteViewModel` y prueba la prueba de conexión. Va antes que la de Playit, esté
Playit encendido o no, y es un campo aparte porque el seguimiento de arriba escribe encima de `TunnelAddress`.
Las barras de señal no piden entonces un túnel. La app ni averigua la dirección ni abre el puerto, y Bedrock
sigue con la de Playit.

Una clave leída del `playit.toml` de un
agente instalado puede leer la cuenta pero no cambiarla —renombrar y borrar responden
`NotAllowedWithReadOnly` con cualquier esquema de autenticación—, así que
`PlayitApiService.CanManageTunnelsAsync` lo averigua sin cambiar nada (renombra un id que no
existe), y Túneles manda esos cambios a playit.gg en vez de fallar al hacerlos.
Cumplimiento de las reglas de terceros de Playit: el navegador solo se abre al pulsar, un aviso
indica que la app no está afiliada a Playit y el usuario siempre puede acceder a su cuenta de Playit
directamente. Un agente autogestionado solo reenvía tráfico mientras su proceso corre, así que
`PlayitAgentRunner` descarga el binario oficial `playitd` de Playit (una vez, fijado a la versión
registrada) y lo ejecuta como proceso hijo oculto mientras la app está abierta y conectada — el usuario
no instala nada. La clave va en un archivo que se le pasa con `--secret-path`, nunca en la línea de
comandos (donde otros procesos y herramientas de registro la pueden leer); el archivo nace legible solo
por su dueño (0600 en Unix, desde que se crea y no restringido después) y se borra en cuanto el agente
dice que lo ha leído (lo lee una vez, al arrancar) o cuando se para, lo que llegue antes. El agente
corre con `--ipc stdio`: no abre ningún socket ni tubería con nombre, habla con la app en líneas JSON
por su propia entrada y salida estándar (`PlayitAgentChannel`, que interpreta `PlayitAgentIpc`) y se
para cuando se cierra su entrada, que es como lo para la app y también lo que pasa si la app muere.
Su estado en pantalla es el que él dice, no una suposición: un agente cuya clave Playit ya no acepta
sigue vivo esperando otra, y antes salía como activo porque su proceso seguía en marcha. Ahora una
clave rechazada se muestra como tal y el agente se para; si la cuenta tiene más agentes de los que
permite, o no llega a Playit, se le deja reintentar solo y la tarjeta dice por qué. Lo que cuenta un
agente en marcha —sus túneles, los avisos de Playit, los contadores de tráfico— se guarda en
`PlayitAgentRunner.Report` y `Traffic` para lo que lo necesite después, y `AskAsync` le manda
cualquier otra petición que ofrezca su protocolo. Como ese binario nativo es el código de
más privilegio que descarga la app, se **verifica contra un SHA-256 fijado en el código** (el de la
versión pinneada) antes de ejecutarse — al descargar y también al reutilizar una copia en caché — y
se borra/falla si no coincide, igual que el resto de descargas (`DownloadVerifier`). Un solo agente
sirve todos sus túneles. No disponible en macOS (Playit no publica binario de macOS); ahí el usuario
ejecuta Playit por su cuenta. Como la versión está fijada, nada la adelanta sola:
`.github/workflows/playit-agent-watch.yml` pregunta a GitHub una vez al día por la última versión
estable de Playit y, si es más nueva que la fijada, abre un issue asignado al dueño con la versión,
los hashes de los assets que usa la app y los pasos para actualizar
(`tools/playit-agent/check-release.sh`). Avisa cuando aparece un asset `playitd-` junto a uno que usa
la app, que es como la 2.0 convirtió el asset de Windows en el CLI. La actualización sigue siendo a
mano.

**Diagrama de secuencia: conectar Playit.** Qué envía y recibe cada capa, paso a paso. [Versión interactiva](https://juanp-g.github.io/MC-ServerLauncher/docs/diagrams/index.es.html#flow-connect-playit), con la línea de código de cada paso.

[![Conectar Playit](../diagrams/img/connect-playit.es.svg)](../diagrams/img/connect-playit.es.svg)

**Diagrama de secuencia: crear el túnel.** Qué envía y recibe cada capa, paso a paso. [Versión interactiva](https://juanp-g.github.io/MC-ServerLauncher/docs/diagrams/index.es.html#flow-create-tunnel), con la línea de código de cada paso.

[![Crear el túnel](../diagrams/img/create-tunnel.es.svg)](../diagrams/img/create-tunnel.es.svg)

### Prueba de conexión
La página de red de la configuración (y **Probar conexión** en la tarjeta de Playit del detalle, que
la abre y la lanza) mide por separado cada tramo que cruzan los paquetes de un jugador, con
`ConnectionProbe`, `LineProbe` y `JavaAddress`, y `ConnectionTestViewModel` convierte los números en una frase por paso y un
veredicto:

- **el servidor solo** — un ping de lista de servidores (SLP) a `127.0.0.1`;
- **el internet de este equipo** — una ida y vuelta TCP a Cloudflare, y luego una bajada y una
  subida cronometradas contra `speed.cloudflare.com` (sin cuenta; lo que sube son bytes al azar);
- **el túnel de Java** — SLP a la dirección pública, con el puerto del registro SRV
  `_minecraft._tcp` preguntado al DNS sobre HTTPS de Cloudflare, porque .NET no resuelve SRV. La dirección
  se parte como `host`, `host:puerto`, `[v6]:puerto` o una IPv6 sola, un puerto fuera de 1–65535 no es un
  puerto, una dirección sin nombre se salta la consulta, y una cadena de la respuesta no puede ser más
  larga que el paquete que la trae (`MinecraftWire.ReadString`).
  Con una dirección propia del dueño (`OwnAddress`) el paso hace el ping a esa. Que no responda es un aviso,
  no un fallo: muchos routers no dejan que un equipo llegue a su propia dirección pública desde dentro, con el
  puerto abierto. Tampoco se califica cuánto tarda, porque la respuesta no llegó a salir de casa. Esa dirección
  se ve en la página pero no va en el informe que se copia, porque suele ser la IP de una casa;
- **Bedrock** — con crossplay, una conexión TCP a la señalización NetherNet de Geyser en este equipo. No
  por el túnel: con túnel pero señalización integrada, Geyser no está preparado para él, así que el paso
  avisa en vez de aprobar. Con `signaling.mode: nxs` no escucha nada en local y el paso
  se salta; con `hybrid` se omite el aviso.

Solo se cronometra el eco del ping, como hace el juego: el JSON de estado lleva el icono y a través de
un túnel mide transferencia, no latencia. **Todo saludo lleva un número de protocolo real, nunca el
`-1` que mandan las herramientas de estado**: medido contra un túnel de verdad, el borde de Playit
para Minecraft lee el saludo y corta la conexión en milisegundos si el protocolo es `-1` o el host es
una IP. Un servidor preguntado con el protocolo N puede devolver N como el suyo, así que el informe no
lo enseña. Con el servidor apagado solo se mide el internet; la prueba lo dice y ofrece encenderlo y
repetir, y nunca lo enciende sola. Esa oferta espera mientras el servidor se prepara (`IsPreparing`,
cuando su estado todavía dice Parado), y un arranque que ya está en marcha se espera, no se repite.
Una prueba de velocidad que no midió nada lo dice en vez de culpar al retraso. La prueba se para
cuando la página de red desaparece y cuando el servidor se apaga del todo, y cada paso vuelve a su
nombre. El informe que copia va en el idioma de la app.

La prueba solo se ejecuta cuando se pide, y la parte de velocidad mueve datos de verdad: hasta 25 MB de
bajada y 10 MB de subida (cada sentido se corta además a los 6 segundos), sin comprobar si la conexión es de
datos medidos. El registro SRV solo se consulta para la dirección del túnel del servidor, o la propia del dueño si es un dominio, y se sigue como
lo seguiría el propio juego.

### Actualización in-app + novedades
Al arrancar, `AppUpdateViewModel.CheckForUpdatesAsync` pide a `UpdateService` la release más nueva y el
asset de esta plataforma. El botón **Actualizar** (`UpdateNowCommand`) lo descarga, lo verifica
contra el `SHA256SUMS.txt` de la release **y** contra la firma de quien publica (`UpdateSignature`, ver
[Actualizaciones firmadas](signing.es.md)), detiene los servidores y se lo pasa a `SelfUpdater`.

**Todas las plataformas se actualizan solas; lo que cambia es el mecanismo.** Windows ejecuta el
instalador en silencio, Linux sustituye el AppImage desde el que está corriendo la app y macOS monta
el `.dmg` y reemplaza el bundle `.app`. Lo que comparten es la forma: no se toca nada hasta que hay
en disco un paquete completo y verificado por checksum y por firma, y cualquier fallo deja la instalación actual
funcionando. Hay instalaciones que no pueden sustituirse a sí mismas — un AppImage que root movió a
`/opt`, un bundle en una ubicación de solo lectura, la app arrancada con `dotnet run` — y
`SelfUpdater.Blocker` lo dice; esas, y una release que no traiga nada para esta plataforma, caen en
abrir la página de la release. Cualquier otro fallo (una descarga cortada, un disco lleno, un instalador
que no arranca) primero deja el aviso como estaba, dice por qué con `ErrorMessages` y solo después abre
la página. La comprobación periódica se salta su vuelta mientras una actualización descarga o se
instala, así que nunca escribe su oferta encima del progreso del aviso.

**Una actualización se puede cancelar mientras descarga.** El aviso cambia *Actualizar* por *Cancelar* en
cuanto empieza a bajar el paquete (`AppUpdateViewModel.CanCancelUpdate`); el botón cancela el token que entra
en `AppUpdateCoordinator.DownloadAndVerifyAsync`, así que la descarga se detiene, la carpeta se borra y el
aviso vuelve como estaba, sin diálogo y sin abrir la página de la release (eso es para los fallos).
Cancelar desaparece en el punto sin retorno, justo antes de que se empiecen a cerrar los servidores para
el cambio.

**El paquete se comprueba otra vez en el momento de usarlo.** Entre que se verifica y que se ejecuta
está en la carpeta temporal, y un programa que ya corra como este usuario podría cambiarlo por otro que
luego se ejecutaría con los derechos que pide el instalador. Por eso `AppUpdateCoordinator` entrega un
`VerifiedPackage` (la ruta **y** el SHA-256 que cubre la firma) y cada plataforma lo comprueba una vez más:

- **Windows** — ya no se escribe ningún script junto al instalador. `SelfUpdater` arranca una segunda
  copia de la app (`--apply-update <pid> <sha256> <instalador>`, que atiende `UpdateHelper` al principio
  de `Program.Main`, antes del bloqueo de instancia única). Vive en la carpeta de instalación, donde solo
  un administrador puede escribir; espera a que la app salga, acepta solo un archivo dentro de una de las
  carpetas de descarga `mcsl-…` de la propia app, lo abre de forma que nadie pueda escribir, renombrar ni
  borrarlo, calcula su hash por ese mismo manejador y lo lanza **sin soltarlo**, así que los bytes que se
  comprobaron son los que se ejecutan. Si algo no cuadra (otro archivo, el usuario rechaza el aviso) vuelve
  a arrancar la app.
- **Linux** — se calcula el hash de la copia que va a sustituir al AppImage, no el del original.
- **macOS** — no se repite: el script corre como el usuario y reemplaza una app que el usuario ya puede
  reemplazar, así que un archivo cambiado no gana ningún privilegio. El script corre cuando la app ya ha
  salido, así que siempre deja una app abierta: una imagen que no se monta descarta el paquete y reabre la
  que había, y una copia que falla restituye el bundle anterior.

**Qué hace el instalador de Windows con la carpeta.** La elige el usuario y puede contener cosas que no son de la app,
así que nunca la vacía (`installer/MC-ServerLauncher.iss`, sin `[InstallDelete]`). Cada instalación apunta en
`HKLM\SOFTWARE\MC Server Launcher\Installer` los archivos que escribió; la siguiente, **después de copiar**, borra solo
los apuntados que ya no incluye, y las carpetas que así queden vacías. No borra nada fuera de la carpeta ni detrás de
un enlace, ignora un registro hecho para otra carpeta y una instalación cancelada o fallida no borra nada. Las
instalaciones hasta la 1.23.4 no tienen registro: su primera actualización no borra nada. La desinstalación lo quita.

Tras actualizar, `MainWindow.Opened` llama a `MainViewModel.OpenNewsIfUpdated`, que compara la versión
en ejecución con `AppSettings.LastVersionSeen` y, si el usuario ha actualizado, abre la sección
**Novedades** con cada versión que aún no había visto desplegada y con la etiqueta *Nueva*
(`NewsBoard`, a partir de `Changelog.All`). No hace nada en una instalación nueva, que no tiene una
versión anterior con la que comparar, ni con los anuncios apagados. Las notas eran antes una ventana
(`WhatsNewDialog`); una tarjeta de la sección avisa a quien actualizó desde entonces de que se han
movido y apunta a Ajustes (`AppSettings.NewsMoveNoticeSeen` recuerda la respuesta).

**Diagrama de secuencia: actualizar la app.** Qué envía y recibe cada capa, paso a paso. [Versión interactiva](https://juanp-g.github.io/MC-ServerLauncher/docs/diagrams/index.es.html#flow-update-app), con la línea de código de cada paso.

[![Actualizar la app](../diagrams/img/update-app.es.svg)](../diagrams/img/update-app.es.svg)

### Anuncios: el archivo de avisos firmado
El proyecto puede decirle a todas las apps instaladas que algo está pasando (una caída de Playit, un asunto
de seguridad, un consejo) mediante `web/news.json`, firmado. El artículo [Anuncios](announcements.es.md)
tiene el formato y la receta para publicar; esto es cómo está montado en la app.

- **`NewsFeedService`** (`Services/`) descarga `news.json` y `news.json.sig` de dos sitios por orden (la
  web, luego GitHub Pages), con petición condicional y un límite de 64 KiB. **No se acepta nada antes de
  comprobarlo**: la firma tiene que verificarse sobre los bytes exactos con `UpdateSignature.VerifyNews`
  (las claves de las actualizaciones, con otra cabecera), el archivo tiene que leerse bien y su `seq` no
  puede ser menor que el más alto aceptado alguna vez, y su `expires` firmado no puede haber pasado. Solo
  entonces se sustituyen el archivo y la firma en `cache/`, y el ETag se guarda lo último. La copia guardada
  se **vuelve a verificar cada vez que se lee**, y su caducidad también (`IsExpired`, con el reloj, así que
  una copia que pasó su fecha en el disco está desfasada sin tocar la red). Nunca lanza: devuelve un
  `NewsFeedStatus`: *Ok*, *NotModified*, *NoFeed* (todos los sitios dijeron que no está, que es un proyecto
  sin nada que decir), *Failed* o *Expired* (un archivo bien firmado que ya pasó su fecha, y que también
  rechaza un *304* para una copia caducada), y un fallo nunca se convierte en «no hay avisos». Una copia
  caducada se conserva y sus avisos siguen listados, con su propia tarjeta (`News_FeedExpired*`, no la de
  «no se pudo comprobar»).
- **`NewsFeedParser`** es puro. Un aviso inválido se salta por su cuenta; el texto pasa por
  `UntrustedText.Clean` (una línea, sin caracteres de control, cortado a su límite), los enlaces tienen que
  ser `https` de cinco sitios, y una incidencia o un aviso de seguridad sin `until` se descarta, con el
  resto limitado a 30 días desde `from`. Un consejo sin `until` acaba 60 días después de `from`.
  `style` y `brand` solo cambian cómo se ve un aviso: un valor que no conoce da el aspecto normal y
  conserva el aviso, así una app posterior puede añadir uno sin que las anteriores lo descarten.
- **`NewsBoard`** también es puro, y decide todo lo que muestra la pantalla a partir de los avisos, el
  equipo (`NewsContext`: sistema, versión, si usa túneles, idioma), el reloj y los ajustes del usuario:
  qué avisos se listan y en qué orden, qué está sin leer (por clave `id:estado`, así una incidencia que pasa
  a *Resuelta* vuelve a contar), para cuál es la banda (el aviso urgente más reciente que sigue en marcha y
  no se cerró) y a cuáles se debe una notificación. **`NewsState`** recuerda lo leído, lo cerrado y lo
  anunciado en `news-state.json`.
- **`NewsFeedWatcher`** es el pegamento que necesita el resto de la ventana. `Start`, que llama
  `MainViewModel.Activate` y nunca el constructor, mira el archivo una vez y luego cada 5 minutos con un
  `DispatcherTimer` (y, con una copia de más de 2 minutos, al abrir la sección o al volver la ventana al
  frente mediante `OnWindowActivated`; el propio temporizador se salta una mirada justo después de otra); con **Mostrar anuncios**
  apagado no hay temporizador ni petición. Para quién es un aviso se calcula **aquí y no se envía nunca**:
  saber si el equipo usa túneles depende de la cuenta de los ajustes (`PlayitConnection`), así que se
  calcula en el vigilante y se le pasa al tablón como un valor simple. La banda
  (`ShowNewsBand`, en `MainWindow.axaml`) se queda en `MainViewModel`, dueño de la sección de la que
  depende; del vigilante es la notificación (`NotifyNewsOnce`): una vez por aviso y
  estado, dado por tratado aunque no salga ningún toast, así uno que el usuario eligió no recibir o que
  la banda ya dijo no aparece luego.
- **Pruebas**: nunca tocan la red ni la carpeta de datos: `NewsFeedServiceTests` usa un manejador falso y
  un reloj inyectado, `NewsFeedWiringTests` ejecuta un `MainViewModel` real sobre una carpeta temporal con
  `NewsFeed.Start()` en lugar de `Activate()`, y el toast y la comprobación «usa túneles» son costuras.

### Copias del mundo (backups)
`WorldBackupService` zipea el mundo de un servidor en `<servidor>/backups/` a demanda y de forma
automática: antes de cada arranque (la red de seguridad principal — cubre también Restart y el
auto-reinicio tras un crash), después de un stop manual limpio, antes de restaurar, y cada cierto
tiempo mientras el servidor está en marcha. `ServerBackupsView` las lista y puede restaurar
cualquiera (tomando antes una copia de seguridad por si acaso); restaurar sigue exigiendo el servidor
parado, porque borra la carpeta del mundo y desempaqueta otra en su lugar.

Vanilla y los cargadores de mods guardan todas las dimensiones dentro de la carpeta del mundo. **Paper y
Purpur**, como todo servidor Bukkit, guardan el Nether y el End al lado, en `<mundo>_nether` y
`<mundo>_the_end`, y esas carpetas se quedaban fuera de todas las copias.
`WorldLayout.DimensionsBeside` las encuentra en disco (no por el tipo de servidor: uno convertido
desde Paper las sigue teniendo) y entran en el zip bajo una carpeta reservada,
`.mcserverlauncher-dimensions/_nether|_the_end/`, con el mundo en la raíz como siempre: cualquier zip
anterior se restaura igual que antes y no toca las dimensiones que haya en disco
(`BukkitDimensionBackupTests`).

**Las carpetas enlazadas** (junctions, enlaces simbólicos) se siguen: quien haya llevado `region` o una
dimensión a otro disco la tiene igualmente en la copia, y la consola las nombra cada vez
(`Msg_BackupLinkedFoldersFmt`). Al restaurar quedan carpetas normales en su lugar, dentro del mundo; lo que
apuntaban los enlaces se queda como estaba. Uno que vuelve a una carpeta que se está leyendo se salta:
antes daba vueltas hasta que la ruta era demasiado larga y fallaba la copia entera
(`BackupLinkedFoldersTests`).

Un zip se escribe como `<nombre>.zip.tmp` y solo pasa a `.zip` cuando está completo: una copia cortada
(la app que se cierra, un fallo que el reintento no cubre) se quedaba en la lista como una copia más.
Cualquier fallo borra el temporal, y la siguiente copia barre los que dejó una ejecución caída. Las
fechas de archivo que el formato zip no admite (fuera de 1980–2107) se recortan, como hacía
`ZipFile.CreateFromDirectory`: un solo archivo de 1970 hacía fallar todas las copias, y con ellas todos
los arranques.

Los nombres no latinos sobreviven a los ficheros que rodean al servidor: `GetLevelName` decodifica los
escapes `\uXXXX` que el servidor puede guardar, el MOTD de un servidor nuevo se escribe escapado y
`run.bat` cambia a UTF-8 (`chcp 65001`) cuando la ruta de Java o el nombre del jar lo necesitan. Una copia
que se salta porque falta la carpeta de `level-name` habiendo otro mundo lo dice en la consola.

Qué carpeta es esa lo dice `level-name`, un valor de un archivo que la app no escribió, así que
`WorldLayout.WorldFolderFor` solo acepta una que quede **estrictamente dentro de la carpeta del
servidor y fuera de `backups/`** (`worlds/survival` vale). Con `level-name=.` restaurar borraba el
servidor entero, incluido el zip que iba a leer; `..` o una ruta absoluta llegaban fuera de él. Con un
valor así, restaurar se niega antes de tocar nada, y la copia lo dice en la consola y se salta en vez de
impedir que el servidor arranque (`BackupLevelNameTests`). La única excepción es el mundo que un
servidor comparte con el juego del jugador, y solo si la ruta es exactamente la que apuntó la app
(`SharedWorld.FolderOf`).

El cambio en sí es todo o nada (`WorldRestorer.ReplaceWorld`): el zip se desempaqueta junto al
mundo como `<mundo>.restoring`, y solo una copia completa ocupa su lugar, renombrando. Antes se borraba
el mundo primero y se desempaquetaba en la carpeta vacía, así que un zip dañado o un disco lleno dejaban
medio mundo. El mundo y sus dimensiones hermanas se cambian como una sola unidad: si una no se puede
colocar, todas las que ya se cambiaron vuelven atrás. Pase lo que pase, no queda ninguna carpeta
`.restoring`.

**Quién toca el mundo y cuándo** es cosa de `BackupCoordinator`, con una regla: lo que lee o reemplaza
el mundo, o hace que la JVM empiece o deje de escribirlo, sostiene la misma puerta de principio a fin.
Antes cada orden cogía la puerta solo para «la copia», y eso dejaba huecos:

- **Parar, Reiniciar, la parada por inactividad y cerrar la app** mandaban `stop` mientras una copia
  por reloj seguía zipeando. El servidor escribía el mundo al apagarse dentro de una copia que se
  estaba leyendo, la copia de parada se rechazaba por «ya hay una en curso» y el zip roto quedaba
  apuntado como igual al mundo. Ahora una parada toma la puerta primero (una copia por reloj se corta,
  porque la de parada la sustituye; una manual se espera, con una línea en la consola), manda `stop`,
  apunta el mundo y hace su copia dentro de la misma retención. Una caída mientras espera no se
  reinicia.
- **Un arranque** la sostiene desde su copia hasta lanzar la JVM (ver *Arrancar un servidor*).
- **Restaurar** vuelve a preguntar, dentro de la puerta, si el servidor sigue parado y sin prepararse:
  la confirmación puede quedarse abierta mientras alguien que pulsa Unirse, o un reinicio tras una
  caída, lo arranca. Después activa `IsRestoring`, que cierra el listener de despertar e impide
  cualquier arranque: el botón, un despertar o un reinicio automático (`RestoreSafetyTests`).
- **Cerrar la app** solo corta la copia en curso. Una actualización fallida vuelve con los mismos
  servidores, que tienen que poder seguir copiando.
- **Una parada que nadie pidió** (una caída, `stop` escrito) apunta el mundo cuando nada más lo está
  leyendo.

Copiar un servidor **arrancado** pasa por `LiveWorldBackup`, porque zipear un mundo mientras la JVM
escribe en él da una copia rota. Antes se le pide a Minecraft que lo suelte: `save-off`,
`save-all flush`, esperar a que el servidor diga `Saved the game` (lo reconoce `SaveConfirmation`,
anclado tras el prefijo del log para que un jugador no pueda falsearlo por el chat), zip, `save-on`.
El último paso va en un `finally`: una copia que falla es una molestia, pero un servidor al que se le
queda el guardado apagado pierde todo lo jugado hasta que alguien lo reinicie. Si la confirmación no
llega en 30 s se copia igualmente, pero esa copia no queda anotada como el mundo actual, así que la
siguiente parada o arranque vuelve a copiar.

`BackupSchedule` decide cuándo toca la siguiente automática, y responde `Skip` cuando el intervalo ha
pasado pero nadie ha jugado desde la anterior — un servidor encendido toda la noche casi no cambia,
así que copiarlo cada hora solo llenaría el disco. Una copia pedida mientras otra sostiene el mundo se
rechaza en vez de ponerse en cola, y la pestaña dice que el mundo está ocupado (antes decía que aún no
había mundo).

Las copias del arranque y de la parada también se saltan cuando **nadie ha tocado el mundo desde la
anterior**. Un servidor que se duerme vacío lo despierta cualquiera que pulse Unirse, y cada vez que se
dormía y se despertaba dejaba una copia `--stop` y otra `--start` del mismo mundo aunque nadie llegara a
entrar; con unas cuantas, la retención ya había borrado todas las copias en las que alguien había
jugado. Comparar archivos no basta: un servidor arrancado escribe su mundo aunque no haya nadie
(`level.dat` guarda `LastPlayed`, los chunks del spawn avanzan), así que tras cualquier sesión los
archivos son otros. Se usan dos señales:

- **Mientras corre**, `BackupCoordinator.PlayedSinceBackup` dice si el mundo ha podido cambiar: ha
  entrado alguien, o se ha escrito en la consola un comando que `WorldCommand.Touches` no sabe que es
  inofensivo (`list`, `say`, baneos, OPs y la lista blanca lo son; cualquier otro, incluidos los de
  plugins, no). Empieza a true y vuelve a true tras cada parada; solo lo limpia un arranque cuya copia
  se hizo o ya estaba al día, y una copia en marcha lo limpia salvo que siga habiendo alguien dentro.
- **En disco**, cada copia escribe `backups/last-backup.json`: el nombre del zip y una huella del mundo
  (ruta, tamaño y fecha de cada archivo menos `session.lock`, con las dimensiones de Bukkit, más las
  rutas de las propias carpetas), tomada **antes** del zip, para que describa lo que hay en él y no un
  mundo que el servidor arrancado volvió a escribir mientras tanto. `WorldBackupService.IsUpToDate`
  solo es true si ese zip sigue existiendo y el mundo sigue igual, así que tocar el mundo a mano con el
  servidor parado, o apuntar `level-name` a otro, sigue dando copia. Tras una parada sin nadie,
  `MarkUnchanged` vuelve a tomar la huella del mundo frente al mismo zip: lo que el servidor escribe al
  pararse no cuenta. Nunca sustituye a una copia que no existe, y nunca se aplica a un servidor con
  RCON activo (`enable-rcon=true`), donde un `/fill` puede llegar sin que entre nadie.

Lo que esto no ve: una granja en los chunks del spawn, que avanzan sin nadie cerca, o un plugin con
temporizador. Esos cambios esperan a la próxima vez que alguien juegue. La comprobación y la copia se
hacen dentro de la misma retención, y la consola dice *Copia de seguridad saltada* cuando se la salta
(`UnchangedWorldBackupTests`, `SkipUnchangedBackupTests`, `WorldCommandTests`).

La retención cuenta **por separado** las automáticas (`start`, `stop`, `auto`) y las del usuario
(`manual`, `before-restore`). Una sola cuenta dejó de servir el día que empezaron a hacerse copias
por reloj: de noche, las copias horarias llenaban todo el cupo y la que alguien había hecho a mano
antes de probar algo era la primera en irse. Los zips que la app no escribió no se borran nunca.

La pestaña de copias lo dice, porque una lista plana no lo decía: se leía como «cinco de cada tipo» y
faltando la mitad, cuando era el montón automático lleno. `ServerBackupsViewModel` enseña cada montón
frente a su cupo, el espacio que ocupan y cuándo toca la próxima (`ServerViewModel.NextAutoBackupUtc`,
solo con el servidor en marcha, que es cuando empieza el reloj), las ordena por días en el idioma de la
app con un filtro y marca la más antigua de un montón lleno como la que su próxima copia
borrará. Los campos de retención y del reloj le llegan por `ConfigEffect.ReloadBackups`.

**Diagrama de secuencia: copiar el mundo con el servidor encendido.** Qué envía y recibe cada capa, paso a paso. [Versión interactiva](https://juanp-g.github.io/MC-ServerLauncher/docs/diagrams/index.es.html#flow-live-backup), con la línea de código de cada paso.

[![Copiar el mundo con el servidor encendido](../diagrams/img/live-backup.es.svg)](../diagrams/img/live-backup.es.svg)

### Auto-reinicio tras un crash
Cuando un servidor se cierra inesperadamente, `ServerProcessManager` emite su evento `UnexpectedExit`
y `ServerViewModel` lo reinicia con un presupuesto (unos pocos intentos dentro de una ventana de
estabilidad) para evitar bucles de crash. `CrashReportService` lee el crash report del servidor para
sacar un motivo legible, que va a la **consola** junto al código de salida; las notificaciones
(`ToastService`, una por el crash y otra si el presupuesto se agota) son genéricas y solo salen cuando
la ventana no está delante. El reinicio toma la cuenta de apagados al atender el crash y la comprueba
tras la pausa, así que cerrar la app (o quitar el servidor) durante esa pausa no lanza nada.

### Bandeja del sistema
`App` instala un `TrayIcon`. Dos ajustes (Ajustes → General) deciden qué hace la ventana, y los dos se
leen a través de `WindowBehavior`:

- **Minimizar a la bandeja** (`MinimizeToTray`, **activado** por defecto): minimizar oculta la ventana
  en la bandeja en vez de dejarla en la barra de tareas.
- **Cerrar a la bandeja** (`CloseToTray`, **desactivado** por defecto): la **X** oculta la ventana en
  vez de salir. Desactivado, la X sale tras parar los servidores limpiamente.

Junto a ellos, **Este PC es solo para servidores** (`DedicatedServerMachine`, **desactivado** por defecto)
deja que los servidores con memoria Automática compartan toda la memoria del equipo menos 2 GB, en vez de
la mitad.

En ambos casos los servidores siguen corriendo con la ventana oculta. Donde no hay bandeja desde la que
volver (`App.TrayAvailable` es falso), los dos se ignoran. El menú de la bandeja restaura la ventana
(**Mostrar**) o cierra de verdad (**Salir** → `MainWindow.RequestExit`, que hace el apagado limpio).

### Jugar desde Bedrock (crossplay)
Una casilla, y tres cosas que tienen que encajar — que es justo por lo que hacerlo a mano sale mal.
`CrossplayService.InstallAsync` instala **Geyser** en el servidor (desde Modrinth, por la misma ruta
de instalación verificada que cualquier otro mod o plugin) para que entienda a los clientes de
Bedrock, y **Floodgate** para que esos jugadores no tengan que tener cada uno Minecraft: Java.
Floodgate se parte según el origen: Modrinth lleva las builds de Fabric y NeoForge, y solo la web de
descargas de GeyserMC (`GeyserDownloadsApi`) lleva la de Spigot que necesitan Paper y Purpur.

Después, en un servidor que lo haya pedido (`BedrockNetherNet`), el **segundo túnel**: Java es TCP
y Bedrock es UDP, y uno no puede llevar al otro, así que `MainViewModel` crea un túnel `nethernet` junto al
de Java. `CrossplayService.PickBedrockPort` elige el
puerto local (19132 es solo un punto de partida — se ocupa en cuanto hay dos servidores), evitando
tanto los puertos de otros servidores registrados como los que ya tiene la cuenta de Playit del
usuario. Un servidor con crossplay que se queda en el puerto 0 usa de verdad el 19132, y
`CrossplayService.EffectiveBedrockPort` lo cuenta así: contarlo como libre es como dos servidores
acabaron detrás de un solo túnel Bedrock. El puerto se cambia en *Configurar*, que rechaza uno que
ya tenga otro servidor y reescribe a la vez `servers.json` y la configuración de Geyser, y Túneles
ofrece mover un servidor fuera de un túnel Bedrock que comparte.

Por último, `GeyserConfigService` escribe lo que Geyser no puede deducir solo: `auth-type` (un
servidor con Floodgate que se queda en `online` rechaza a todos los jugadores de Bedrock), el puerto
UDP local y **`broadcast-port`** — detrás de un túnel, el puerto al que se conecta la gente es el
público del túnel, y el launcher es el único componente que conoce los dos números porque es quien
creó el túnel. También pone **`transport`** en `nethernet`: Bedrock 26.60 y posteriores no se conectan de otra forma.
El launcher escribía `both` sin `webrtc-port`; RakNet y NetherNet necesitan cada uno su puerto UDP, así que
Geyser escribía «NetherNet will not start!» y arrancaba solo RakNet. Ese `both` se sustituye, igual que un
valor que falte, esté comentado o sea `raknet`; `nethernet`, y `both` con un `webrtc-port` distinto, se
respetan.

Detrás de un **túnel NetherNet** no hay `broadcast-port`. `GeyserConfigService.SetPlayitSignaling` escribe
`signaling.mode: nxs`, la dirección de Playit, el token del túnel, `stun-discovery: false` y
`advanced.nxs.assisted-joins: true` (sin él nadie de fuera de la red conecta). El token se lee de
`/tunnels/list` y solo se escribe en la configuración de Geyser: nunca está en `PlayitTunnel`, en
`servers.json` ni en la consola. Al apagar la opción vuelve a `builtin`; `RepairConfig` no toca la
señalización. El túnel antiguo `minecraft-bedrock` puede compartir puerto local y protocolo con el nuevo, así
que `PlayitApiService.Match` lo ignora, la pantalla de Túneles ofrece borrarlo y al quitar el servidor se
borran los dos. Los jugadores escriben el puerto 19132 muestre lo que muestre el túnel. Solo probado a mano
desde el PC que aloja el servidor.

`RepairConfig` vuelve a aplicarlo todo cuando una reinstalación resetea el
archivo, y dice en la consola cuál de las dos cosas cambió.

Ningún archivo de configuración puede abrir el Firewall de Windows, y es lo otro con lo que tropiezan
los jugadores de Bedrock en LAN o VPN (Radmin, Hamachi): el aviso «¿permitir java.exe?» de Windows
cubre los perfiles de red marcados en ese momento, normalmente solo el privado, y una VPN suele ser
pública. Por eso la página Crossplay lleva una tarjeta **Firewall de Windows** (solo en Windows, y solo
para un servidor con crossplay guardado como activado, porque necesita el puerto de Bedrock
guardado). `WindowsFirewallService` lee las reglas por la interfaz COM del firewall, que no pide
permisos de administrador, y enseña uno de tres estados: el puerto está cerrado, están las reglas del
propio launcher, u otra regla ya lo cubre. Una regla cuenta como cobertura solo si es una entrada
permitida y activa para ese puerto y ese protocolo en todos los perfiles, y no está limitada a un
programa, un servicio, una app de la Tienda, un usuario o equipo, unas direcciones o puertos remotos
ni un tipo de adaptador: las reglas que Windows guarda para las apps de la Tienda no nombran ningún
programa y en una máquina de pruebas hacían que cualquier puerto pareciera ya abierto hasta que se
distinguieron.

El botón crea dos reglas (TCP y UDP, `MC Server Launcher - Bedrock <puerto> (TCP|UDP)`) por puerto, no
por programa, en todos los perfiles, y el mismo botón las quita; al borrar un servidor no se quita
nada, para que borrar nunca provoque un aviso de administrador. Cambiar el firewall sí exige
permisos de administrador, así que el servicio ejecuta `cmd.exe /c netsh advfirewall firewall ...`
con el verbo `runas` y Windows muestra su propia confirmación, que nada dentro de la app puede
sustituir; la tarjeta avisa de que va a salir. La línea de comandos se construye solo con el puerto,
un `int` comprobado entre 1 y 65535; `cmd` se arranca desde `System32` con esa carpeta como directorio
de trabajo para que `netsh` no se encuentre en otro sitio, y el resultado se juzga volviendo a leer
las reglas, no por el código de salida de una cadena de comandos.

La amplitud de la regla es una decisión, no un descuido: todos los perfiles, porque Windows suele clasificar
una VPN como Radmin o Hamachi como red pública y esos son los jugadores para los que existe el botón; sin
programa, porque un servidor puede cambiar de Java; y sin filtro de direcciones, porque las de los
jugadores no se saben de antemano. Solo se crea cuando el usuario pulsa el botón, para un puerto, y el
mismo botón la quita.

La tarjeta solo ofrece el botón; el launcher también avisa cuando importa. Una **franja** de una línea en
la página del servidor (`FirewallNoticeViewModel`) aparece solo cuando el firewall de verdad dejaría
fuera a los jugadores de Bedrock. El launcher no puede ver un paquete descartado, así que
`FirewallDiagnosis` lo deduce: por cada red a la que está conectado el equipo (las redes conectadas del
Network List Manager, traducidas a su perfil), si ese perfil tiene el firewall activo y descarta el tráfico
entrante no pedido, el programa que ocupa el puerto necesita una regla que lo deje pasar en ese perfil, por
TCP y UDP en el caso de Java y solo por TCP en el del oyente del servidor dormido del propio launcher.
Cuenta una regla de puerto o una regla para la ruta real de ese programa (un `java` suelto se resuelve por
el `PATH`, porque comparar solo nombres de archivo daba por buena la regla de cualquier `java.exe` de la
máquina); no cuentan las reglas de apps de la Tienda ni las limitadas a usuarios, equipos, direcciones o
adaptadores. Una regla de **bloqueo** se señala aparte, porque gana a cualquier regla de permiso y un
permiso nuevo no cambiaría nada: entonces el botón abre la consola del firewall de Windows en vez de crear
nada, y desde la app no se borra ninguna regla. La comprobación se hace al abrir la página, tras un
arranque cuando Geyser ha tenido tiempo de escuchar (un servidor que corre sin escuchar aún en el puerto
nunca se achaca al firewall) y cuando cambian crossplay o el puerto. Nombra las redes, puede arreglar el
caso de regla que falta con la misma confirmación de administrador que la tarjeta, y se descarta con «No me
hace falta»: el descarte se guarda como firma del problema (`ServerConfig.FirewallNoticeDismissed`), así
que el aviso vuelve ante un problema distinto y solo se calla para ese.

Dos tipos de red se dejan fuera para que el aviso no moleste a quien no tiene ningún problema. Una cuyos
adaptadores solo tienen direcciones autoasignadas (169.254.x.x, una VPN sin sesión iniciada) no se nombra
nunca. Y cuando la configuración de Geyser manda a los jugadores por un túnel NetherNet de Playit
(`signaling.mode` `nxs` o `hybrid` con un `endpoint` de `playit.gg` o `ply.gg`), solo se avisa de las redes públicas,
que es donde suele caer una VPN. Un túnel RakNet antiguo no cuenta, porque los clientes actuales no
pueden entrar por él. Para un servidor al que se llega solo de otra forma que el launcher no puede ver está
el descarte.

Lo bien que funcione todo esto es una propiedad del tipo de servidor, no una promesa:
`ServerTypeCatalog` lleva un `CrossplayLevel` de tres valores, y el panel de nuevo servidor y la
página Crossplay de la configuración enseñan la advertencia antes de marcar la casilla. En Fabric, otra casilla instala **Hydraulic**
(`HydraulicService`) para que los bloques y objetos que añaden los mods se conviertan para los
clientes de Bedrock; es solo para Fabric porque Hydraulic dejó de publicar builds de NeoForge en
febrero de 2026. El único fallo que no se puede evitar — un servidor NeoForge rechazando la conexión
sin mods de Geyser — al menos se reconoce en la consola y se explica en el idioma del usuario con
`CrossplayDiagnostics`.

### Dormirse vacío y despertar cuando alguien entra
Dos mitades, las dos por servidor y las dos desactivadas por defecto.

**Dormirse** es `IdleShutdownController.Check` (las reglas son `IdlePolicy`), llamado desde el mismo tick que refresca la lista
de jugadores: en cuanto un servidor lleva `ServerConfig.IdleShutdownMinutes` sin nadie dentro, se
detiene solo, anunciándolo en la consola y como notificación. La ventana enseña una cuenta atrás en
vivo (`IdleCountdownText`), y un servidor recién despertado tiene un periodo de gracia para que nunca
se le pare antes de que a nadie le dé tiempo a entrar. Esa gracia cuenta desde que el servidor
despertado está listo (`WakeOnDemandController.ServerReady`), no desde la llamada: un servidor con
mods puede tardar en arrancar más que toda la gracia, y antes llegaba a estar listo, se veía vacío y
sin tiempo, y se paraba antes de que su jugador lo hubiera visto.

**«Sin nadie dentro» lo dice la consola, y la última palabra la tiene el servidor.** La lista de
jugadores se lee de las líneas de entrada y salida, y esa lectura ha fallado más de una vez —un
nombre de Floodgate que la app no reconocía, el prefijo `System chat: ` de Minecraft 26.3—, y
fallaría igual con un plugin que oculte el mensaje de entrada o con un nombre que la app no acepte.
Cada vez la lista se quedó vacía y se paró un servidor con gente dentro. Por eso, cuando se agota el
reloj, el controlador pregunta al propio servidor (`IdleHost.AskServer` →
`ConnectionProbe.PlayersOnlineAsync`): el ping de estado que manda la lista de servidores de
cualquier cliente, al puerto del servidor en esta máquina (o a `server-ip` si está atado a una sola
dirección). Es la cuenta que lleva el servidor, así que no depende de ninguna línea del log, es
igual en todos los tipos de servidor, y un jugador de Bedrock que entró por Geyser está en ella. Si
dice que hay alguien, no se para nada, la consola lo dice una vez (`Msg_IdleHeldFmt`) y el reloj
vuelve a empezar. Si dice que no hay nadie, se para. **No contestar no es una respuesta**
(`enable-status=false`, un proxy que espera antes una cabecera PROXY): entonces vale la cuenta de la
consola, como antes, y una respuesta sin número de jugadores es «sin respuesta», nunca cero
(`SlpReply.PlayersKnown`). Lo fijan `IdleShutdownControllerTests` e `IdleAsksTheServerTests`.

**Apagar también el PC** («Apagar el PC al vaciarse», `Pc_*`) es ese mismo reloj más alguien que mira todos los
servidores. `ServerPcShutdownViewModel` es el interruptor de un servidor. Vive solo en memoria, así que es para
una vez, y cambia cuánto espera el reloj (`IdleMinutes`): nada hasta que alguien haya jugado (`PlayitProbe` no
cuenta; un servidor que despierta solo puede seguir durmiéndose), y después los minutos del servidor, o 10. La
parada es la de siempre, con su copia. `PcShutdownViewModel`, uno para toda la app, pregunta una vez por segundo
si todos los servidores con el interruptor puesto han terminado y no hay nada más en marcha: ningún servidor
encendido, arrancando o parándose, y ningún mundo ocupado por una copia (`BackupCoordinator.IsWorldInUse`).
Entonces cuenta dos minutos en una franja sobre todas las secciones y en una tarjeta (`IPopups.Countdown`), y
vuelve a esperar en cuanto algo de eso deja de cumplirse: basta con que alguien despierte el servidor. Más de 15
segundos entre dos miradas es un ordenador que estaba dormido, y los dos minutos empiezan de nuevo.

Al final la app se cierra primero, como al actualizarse (`MainViewModel.TurnOffPcAsync`): `ShutdownAllAsync`, luego
la orden, y después el proceso termina solo. Si siguiera abierta le pedirían cerrarse como a cualquier programa, y
contesta «todavía no» (`App.ExitWhenWindowsAsks`). Si la orden se rechaza, se vuelve a vigilar los servidores y una
franja dice por qué. La orden es `PcPower`: `shutdown /s /t 0` en Windows, donde cualquier otro tiempo implicaría
`/f` y cerraría los programas sin dejarles guardar, `systemctl poweroff` en Linux y el `shut down` de System
Events, con `osascript`, en macOS. **Solo la conecta `App.StartApp`** (si no, `MainViewModel.PowerOff` es nulo), así
que ninguna prueba ni grabación puede apagar el ordenador en el que corre. `PcShutdownTests` fija las reglas con un reloj y un interruptor propios.

macOS solo deja que una app hable con System Events si el usuario lo ha permitido, así que la pregunta
(`PcPower.AskPermissionAsync`) sale al activar el interruptor, con alguien delante para contestar, y no al acabar los
dos minutos. Hasta que se contesta no cuenta nada; si la respuesta es no, el interruptor se quita y una franja dice
dónde cambiarlo. `NSAppleEventsUsageDescription`, en el `Info.plist` del paquete (`release-macos.yml`), es lo que
permite a macOS preguntar: sin él rechaza a la app en silencio. La app solo lleva firma ad hoc, así que una
actualización puede hacer que macOS olvide la respuesta y vuelva a preguntar.

**El visitante de Playit no es una persona.** Una cuenta llamada `PlayitProbe` entra cada pocas horas en
los servidores con túnel para buscar malware en sus paquetes de recursos. `PlayitProbe` (la clase) la
distingue por el nombre: no lanza aviso al entrar ni al salir, ni cuando la lista blanca la rechaza; no
cuenta para el reloj de inactividad (también se descuenta de lo que responde el servidor, pero solo
mientras la consola la muestra dentro), y no despierta un servidor dormido, haya lista blanca o no. La
lista de jugadores, el historial y la consola la siguen mostrando, porque en un servidor con
`online-mode=false` cualquiera puede usar ese nombre, y no se le impide entrar, porque no se sabe qué
hace Playit con un servidor que la rechaza.

**Despertar** es `WakeOnDemandListener`, que ocupa el puerto del servidor mientras este está parado y
habla la parte pequeña y estable del protocolo de Minecraft necesaria para ser honesto al respecto:
el handshake, el estado de la lista de servidores (para que la lista muestre *"Apagado · entra para
encenderlo"* con su icono y su límite de jugadores reales) y el disconnect de login (para que quien
pulse Entrar reciba un mensaje mientras arranca). **Lo que lo despierta es pulsar Entrar**, no que le
hagan ping — el cliente repite el ping cada pocos segundos mientras la pantalla de multijugador está
abierta, así que despertar con una petición de estado arrancaría el servidor una y otra vez para
gente que ni siquiera está jugando. Con un túnel de Playit este socket es accesible desde internet,
así que todo lo que lee se trata como hostil: longitudes acotadas, una fecha límite por conexión y un
tope de cuántas hay a la vez. Esto último es `BoundedTcpListener`, que comparten este listener y el de
Bedrock de más abajo: el tope (dieciséis, y cuatro desde una misma dirección, para que una sola máquina
no pueda quedarse con todas; este ordenador no cuenta, porque todo el que entra por un túnel de Playit
llega desde él), un bucle de aceptación que apunta el fallo y reintenta en vez de terminar, un hilo propio por conexión, el tiempo de espera de lectura y la fecha
límite viven en un solo sitio, y cada listener solo dice qué habla por la conexión.

**Quién puede despertarlo** lo decide `WakePolicy`. El listener lee el nombre del Login Start del
cliente y pregunta; con la lista blanca del servidor activada, solo lo despierta alguien que esté en
ella o en `ops.json`, y a cualquier otro se le dice que el servidor solo se enciende para su lista
blanca. Los escáneres que buscan servidores de Minecraft entran por rutina, y cada uno arrancaba el
servidor y la copia que va delante del arranque. El nombre es el que dice el cliente: Mojang solo lo
verifica cuando el servidor de verdad atiende la conexión, así que quien conozca un nombre de la lista
puede despertarlo igualmente, y luego el servidor lo echa. La regla frena a los escáneres, que es para
lo que está; no es un control de acceso. Sin lista blanca no cambia nada, y si los ajustes del servidor no se
pueden leer no lo despierta nadie hasta que se pueda.
`ServerConfig.WakeOnlyForWhitelist` (activado de serie, una casilla bajo *Encenderlo cuando alguien
intente entrar*) deja al dueño abrirlo a cualquiera igualmente.

**Los jugadores de Bedrock también lo despiertan**, con `NetherNetWakeListener`, cuando el servidor
tiene crossplay. Desde Bedrock 26.60 el cliente empieza con HTTP normal por TCP a la dirección que
le han dado, y solo después juega por WebRTC sobre UDP; Geyser contesta esa petición en el mismo
número que su puerto de Bedrock. Mientras el servidor duerme no contesta nadie, la conexión se
rechaza y el cliente muestra un error genérico. Por eso el controlador ocupa también ese puerto TCP
(salvo que sea el de Java, que ya está ocupado), responde a `GET /v1/join` con el estado del servidor
y trata `POST /v1/join/{id}` —la oferta del cliente— como el intento de entrar. La oferta en sí no se
puede responder de verdad, porque es un handshake WebRTC con una identidad firmada, así que el POST se
rechaza con un 503 y el jugador reintenta unos segundos después, cuando Geyser ya está en marcha. Dos
decisiones que conviene conocer: el GET solo no despierta nada, por lo mismo que un ping de Java
tampoco; y no se consulta `WakePolicy`, porque el nombre del jugador va dentro de esa identidad firmada
y aquí no se lee, así que un intento de Bedrock despierta el servidor aunque este solo se encienda para
su lista blanca. Los escáneres de Bedrock que existen mandan un ping RakNet, no este intercambio.
Un jugador que entra por un túnel NetherNet de Playit llega por la señalización de Playit y no por ese
puerto TCP, así que no se espera que lo despierte (sin probar).

**El cliente de Bedrock que habla RakNet** —uno antiguo, y las plataformas que aún lo usen— es cosa de
`RakNetWakeListener`, en el lado UDP del mismo número de puerto. Hasta que existió, ese cliente veía
un servidor dormido como apagado y no podía despertarlo. Habla los dos mensajes sin conexión de
RakNet y nada más: un *unconnected ping* (lo que manda el cliente para pintar su lista) recibe un pong
cuya primera línea es el nombre del servidor y el aviso de «dormido», y no despierta nada; un *open
connection request* (lo que manda al pulsar Entrar) despierta el servidor y no se contesta, porque a
ese nivel no hay forma de decir «arrancando, vuelve a intentarlo»: el cliente se rinde a los pocos
segundos y el jugador entra cuando Geyser ya está en marcha. Como el bucle de aceptación de TCP, el de
recepción apunta un fallo y reintenta al segundo hasta que se para. UDP añade un problema que TCP no tiene:
la dirección de origen se puede falsificar, así que todo lo que contesta se puede apuntar a un
tercero. Por eso el pong es pequeño y está racionado (veinte por segundo), un intento de entrar solo
cuenta si lleva la marca mágica de RakNet y el relleno que manda un cliente real (un paquete
falsificado de un byte no lleva ninguno de los dos), y el despertar también está racionado. Sin
verificar con un cliente RakNet real: los tests hablan el protocolo por un socket de verdad, y la
versión y el número de protocolo del pong son informativos.

Los tres puertos se sueltan a la vez antes de arrancar el servidor (`WakeOnDemandController.Stop`), o
Geyser encontraría el suyo ocupado; el de UDP espera a su hilo de recepción, porque el puerto no está
libre hasta que este lo suelta. Mientras duerme, el programa que escucha en el puerto de Bedrock por
TCP *y* por UDP es el lanzador, y eso es lo que pregunta ahora la comprobación del Firewall de Windows
(`FirewallNoticeViewModel.FirewallOwners`). No cubre: el descubrimiento en la red local ni lo que enseña el
cliente ante un rechazo, porque ninguno de los dos protocolos define un mensaje.

Un jugador de Java al que otro servidor manda aquí con `/transfer` (desde la 1.20.5) llega con el
estado siguiente 3 en vez de 2 e inicia sesión igual; el listener trata los dos como un intento de
entrar.

Un servidor que comparte el mundo del propio jugador hace algo más mientras está parado; ver *Un servidor a partir de un
mundo de un jugador*.

Dormirse y despertarse sin que nadie entre **no deja copias**: la parada ve que nadie ha jugado y el
arranque encuentra el mundo igual que en la última copia (ver *Copias del mundo*).

**Diagrama de secuencia: despertar un servidor dormido.** Qué envía y recibe cada capa, paso a paso. [Versión interactiva](https://juanp-g.github.io/MC-ServerLauncher/docs/diagrams/index.es.html#flow-wake-server), con la línea de código de cada paso.

[![Despertar un servidor dormido](../diagrams/img/wake-server.es.svg)](../diagrams/img/wake-server.es.svg)

### La tienda: búsqueda, etiquetas y lenguaje llano
`StoreSearchViewModel` (con `StoreBrowser`, que arma la consulta y sabe cuál respuesta es la vigente) pide a `ModrinthService` resultados ya filtrados por el cargador y la versión
del servidor — un resultado que el servidor no puede ejecutar es peor que ninguno, porque se instala
y luego el servidor no levanta. Dónde funciona un proyecto *no* es un filtro oculto: la tienda lista
también los mods solo de cliente (Sodium, MaLiLib, un minimapa — cerca de un tercio de los de Fabric
para 26.2, que un viejo facet `server_side` descartaba sin avisar), les pone insignia y ofrece una
opción *Dónde funciona* (todos, para el servidor, solo cliente) sobre el facet `environment` de
Modrinth. Excluir las dos palabras de solo cliente en vez de listar el resto conserva los proyectos
que no dicen nada. Cada resultado se convierte en un `StoreItem`, la forma independiente
del origen con la que trabaja el resto de la tienda, y entonces se le añaden dos cosas que Modrinth
no da:

- **`StoreTagService`** lo convierte en las etiquetas propias de la app. Las categorías de Modrinth
  son gruesas (casi la mitad de los mods de servidor más usados están en "utility") y no responden a
  lo que más le importa a quien lleva un servidor — si los jugadores tienen que instalarlo también —
  así que las categorías, unas reglas por palabras clave y el lado cliente/servidor se combinan a
  través de `Resources/store-tags.json`. Cada regla suma puntos y una etiqueta se aplica desde 2: una
  categoría vale 3 (1,5 si el autor marcó más de cuatro temas, porque esos autores lo marcan todo) y
  una palabra clave 3 en el título o 2 en la descripción. Las palabras clave son **palabras enteras**
  (`optimiz*` admite cualquier terminación), nunca subcadenas — la versión por subcadenas encontraba
  "sword" en "password" y "tps" en "https" — y `equipment` de Modrinth es una etiqueta propia, no
  "combate". Una librería va primero y deja sitio a una etiqueta más, las etiquetas solo de plugin no
  se dan a los mods, y un proyecto que no puntúa no lleva etiquetas y enseña la línea de su autor en
  vez de una suposición (`StoreTagServiceTests` guarda los proyectos reales que salieron mal).
- **`StoreSummaryService`** responde a "¿qué le hace esto a mi servidor?" en el idioma del usuario,
  desde un catálogo escrito a mano (`Resources/store-summaries.json`, generado por
  `tools/generate-store-summaries.py`) con una frase de reserva construida con lo que Modrinth sí
  dice. Es una consulta local: sin petición, sin clave, y funciona sin conexión.

Un mod solo de cliente no hace nada en un servidor (Fabric lo salta; Forge y NeoForge pueden negarse
a arrancar por él), así que instalarlo lo lleva al **paquete para jugadores**: `ClientPack` lo guarda
en `%APPDATA%\McServerLauncher\content\<idDelServidor>\client`, junto al registro del servidor y por
la misma razón — el servidor nunca lo lee, las copias de seguridad no lo llevan y
`ContentLedgerStore.PruneOrphans` lo borra con el servidor. El mismo instalador hace la descarga, la
comprobación y las dependencias (una librería que ya está en `mods/` satisface a un mod del paquete y
no se baja dos veces), y la exportación añade los jars del paquete al zip bajo `mods/`, saltándose la
tabla de solo servidor, que trata de los jars del servidor y no de lo que alguien puso ahí para los
jugadores.

Unas reglas que leen un título y una línea de descripción no distinguen un mod de mochilas de uno de
armaduras, así que además hay un **catálogo hecho fuera de la app**. `tools/store-catalog/build_catalog.py`
lista los proyectos más descargados de Modrinth para las últimas versiones de Minecraft y, por cada uno
nuevo o cambiado, le hace a un *modelo de decisión* (Clef de Cloudflare, o cualquiera que hable el mismo
protocolo, Jev incluido) una pregunta cerrada — ¿de cuál de los temas de la app trata? — y a un modelo de
texto una frase corta en inglés y después, en una segunda petición que lleva los nombres del propio
Minecraft (`tools/store-catalog/glossary.json`), sus traducciones a los otros cuatro idiomas. El modelo
de decisión las comprueba (¿dice algo que no está en el texto?, ¿cada traducción es la misma frase?), y
una respuesta que no se puede leer deja la entrada anterior como estaba. El texto del autor
es una entrada hostil: solo se lee su principio, al modelo que escribe se le dice que son datos, y una
frase con una dirección web o una invitación se descarta. Los proyectos que Modrinth ya no tiene se borran
del catálogo. Nunca se llama desde la app: un flujo diario con la cuota
gratuita de Workers AI publica `store-catalog.json.gz` en la rama `catalog`, y `StoreCatalogService` lo
descarga como mucho una vez al día, con su ETag, a `cache\store-catalog.json.gz`. Es el mismo tipo de
petición que la comprobación de actualizaciones — anónima, de solo lectura, sin nada del usuario ni del
servidor — y la tienda funciona sin conexión con la última copia. Lo que dice nunca pasa por encima de
una persona (`store-summaries.json` va primero) ni de la idea que la app tiene de una etiqueta (un tema
desconocido o de otro tipo se salta), y un archivo demasiado grande, de un formato más nuevo o a medio
romper se ignora entero. Tras un cambio de modelo o de preguntas, los temas se miden antes contra 190
proyectos etiquetados a mano (`tools/store-catalog/golden_set.json`) y no se publica nada por debajo del
80 %; los resúmenes no se puntúan.

Los dos archivos se pueden sustituir por una copia en la carpeta de datos del usuario, así que las
etiquetas y los resúmenes se cambian sin compilar. Abrir un resultado muestra `ModDetailsViewModel` —
galería, versiones, dependencias, enlaces y proyectos relacionados — pintado en dos pasadas, para que
lo que ya traía el resultado de búsqueda aparezca al instante y el resto llegue cuando vuelvan sus
peticiones. `StoreCache` (memoria, luego disco, luego red) e `ImageCache` son lo que hace que volver
atrás y abrir algo otra vez no cueste nada, y lo que hace que un proyecto ya visto se abra sin
conexión. `ImageCache` decodifica cada imagen al tamaño al que se dibuja —iconos y miniaturas a 256 px en
su lado más largo como mucho, capturas a 1600— leyendo antes las dimensiones de la cabecera, así que una imagen que
dice tener decenas de miles de píxeles de lado se rechaza en vez de decodificarse, y su caché en memoria
tiene un presupuesto de 96 MB además del tope de entradas (`ImageCacheBudgetTests`). Leer, decodificar y escribir se hace en el grupo de hilos.

**Diagrama de secuencia: instalar un mod.** Qué envía y recibe cada capa, paso a paso. [Versión interactiva](https://juanp-g.github.io/MC-ServerLauncher/docs/diagrams/index.es.html#flow-install-mod), con la línea de código de cada paso.

[![Instalar un mod](../diagrams/img/install-mod.es.svg)](../diagrams/img/install-mod.es.svg)

### Cambiar el tipo de un servidor
La página **Tipo y versión** de la configuración (`LoaderSection`) convierte el servidor en el sitio, **conservando el mundo**: de
Vanilla a un cargador o a un servidor de plugins, de un cargador a otro, o de cualquiera de ellos de
vuelta a Vanilla. Ofrece la misma lista que el panel de nuevo servidor (el `ServerTypePicker`
compartido) e instala por el mismo `ServerJarInstaller`, así que los dos ya no pueden separarse — se
separaron, y un tipo presente en uno y ausente en el otro producía en silencio un servidor Vanilla.
La advertencia sobre el botón depende de la *dirección* del cambio, porque las direcciones no son
igual de seguras: ganar un cargador es aditivo, y bajar a Vanilla o cruzar de familia no lo es. El
contenido que la familia nueva no sabe leer lo aparta `ContentMigrationService` en vez de dejar que
falle al cargar.

La conversión escribe en el `ServerConfig` que la app ya está mostrando, y **nadie pide después
ningún refresco**. La config avisa de cada campo que ha cambiado, `ServerConfigEffects` dice lo que
ese campo cuesta, y la insignia, la versión, la pestaña de Mods, sus fichas de filtro, la lista de
instalados —la carpeta de la familia vieja acaba de apartarse— y la búsqueda de la tienda van
solos. La página de configuración da por guardados los campos instalados
(`ServerSettingsDraft.Adopt`), así que un Descartar posterior no puede devolver el jar viejo.

La página no es modal, así que la instalación se protege sola: no está disponible con el servidor
encendido o preparándose, el servidor no arranca mientras se instala (`ServerViewModel.IsConverting`)
y la configuración no se puede guardar ni dejar hasta que termine. La carpeta y la RAM se leen una
vez, al pulsar Instalar.

Antes esto reconstruía el view model entero, y solo cuando había cambiado el *tipo* y el servidor
estaba parado. Convertir Fabric 1.21.1 a Fabric 1.21.4 no cambiaba entonces nada en pantalla, y el
navegador seguía ofreciendo mods elegidos para una versión que el servidor ya no ejecutaba — que es
lo que hacía fallar una instalación minutos después, lejos de la conversión que lo causó. Un
refresco general al cerrar el antiguo diálogo de editar fue el primer arreglo; también se ha ido, porque dejarlo
significaría que la app nunca ejerce el mecanismo que lo sustituyó.

### Darle la lista de mods a tus jugadores
`ModpackExportViewModel.ExportModpack` es el selector de archivos y nada más; `ModpackExporter.BuildAsync`
(al que reenvía `BuildModpackAsync`) recibe una ruta, así que la parte que merece pruebas corre sin ventana. `ModpackWriter` monta el zip entrada
a entrada, leyendo cada jar de donde ya está —antes montaba una copia del paquete entero bajo
`%TEMP%`— y escribiendo cada archivo de texto con sus propios finales de línea. Lo monta en `<destino>.part` y lo
mueve sobre el archivo final solo cuando está entero, así que una exportación fallida deja intacto el
paquete anterior. El paquete lleva los
jars y un archivo de instrucciones traducido que nombra el servidor, su tipo y su versión de
Minecraft, y los pasos para ese tipo. Es la respuesta a "¿qué les mando a mis amigos para que puedan
entrar?", que si no significa explicar la instalación de un cargador por chat.

**Lo que el paquete deja fuera.** Un servidor con mods suele llevar jars que al jugador no le sirven
de nada —Geyser y Floodgate para el crossplay de Bedrock, un plugin de permisos, un mod de copias de
seguridad—, megabytes que descarga y copia a su carpeta de mods para nada. `ExportSelection` lo
decide con dos fuentes que por separado no bastan: lo que declara el jar
(`ContentManifest.ContentSide`, leído del `environment` de `fabric.mod.json` o del `side` de
`mods.toml`) y el `client_side` de Modrinth. La regla es asimétrica y cabe en una frase: **un jar se
queda fuera cuando alguna de las dos fuentes dice que es solo de servidor y ninguna dice que el
cliente lo necesita.** Un jar que se declara de cliente no se cae nunca. Declararse de *ambos* lados
no cuenta para nada, y averiguarlo costó un modpack de verdad: la primera carpeta a la que se apuntó
tenía once mods y los once escribían `environment: "*"`, Floodgate incluido — un autenticador de
Bedrock que no hace nada en un cliente. Es lo que escribe la plantilla, así que leerlo como una
afirmación del autor dejaba la función incapaz de excluir nada. Por encima de la tabla hay tres
reglas: unos metadatos que digan que el proyecto no funciona en ningún lado se
ignoran por rotos, lo que necesite un jar que se queda vuelve a entrar de forma transitiva, y un
paquete nunca se vacía. La tienda tiene cuatro segundos y después el paquete se monta solo con los
jars, que excluye estrictamente menos; el aviso lo dice. Nada de `ExportSelection` toca la red, y hay
una prueba que lo comprueba contra el archivo.

Al terminar, un cartel descartable bajo la lista de instalados nombra lo que se ha quedado fuera, con
un botón que rehace el mismo zip incluyéndolo todo. A propósito después y no un diálogo antes: un
diálogo le cobra un clic al caso normal para servir al raro, y las instrucciones dentro del paquete
llevan la misma nota, porque el paquete tiene que explicarse a quien lo recibe. El botón no aparece
en servidores de plugins, donde el paquete es un zip que el jugador no puede usar para nada.

**Los scripts del paquete.** Junto a los jars van `install-mods-windows.bat` e
`install-mods-unix.sh`, para que recibir un paquete no sean cuatro pasos a mano cuyo tercero es
donde se borran los mods de alguien. `InstallScriptBuilder` rellena una plantilla guardada como
`EmbeddedResource` (`Resources/scripts/*.in`) con los mensajes de los `.resx`: la forma es código y
el texto está traducido, así que cada frase hereda las comprobaciones de paridad y la lógica no
hereda ninguna. Cada marcador se sustituye por un mensaje entero y terminado —nunca por una cadena
de formato—, así que ninguna traducción puede colar un metacarácter de shell, y el escapado de
`ShellSafe`/`BatchSafe` lo respalda.

Los scripts **apartan y no borran nunca nada del jugador** —lo único que eliminan es el instalador
del cargador que ellos mismos se han descargado, ver más abajo—. Los jars que ya estaban van a una carpeta
`mods-backup-<marca>` hermana de la de mods (hermana, para que el cargador no la reescanee), un
movimiento fallido para en seco en vez de dejar media instalación, y la marca de tiempo se calcula al
exportar porque `%DATE%` en un `.bat` sale con el formato local — que en media Europa mete barras
dentro de un nombre de carpeta. **Listan las carpetas que existen de verdad** y dejan elegir:
encontrar `.minecraft` demuestra que el launcher oficial se instaló alguna vez, nunca que sea el que
se va a usar, así que cada instancia de Prism, MultiMC, CurseForge o Modrinth App que aparezca se
ofrece con su propio nombre. El `.sh` dibuja esa lista como un menú que se recorre con las flechas;
batch no sabe leer teclas de dirección —eso pide PowerShell, que los proveedores de correo bloquean
igual y que choca con la política de ejecución—, así que el `.bat` usa `choice.exe`: una sola tecla,
sin Enter, con todas las opciones a la vista. Los dos colorean su salida, y el `.bat` solo en
consolas lo bastante nuevas como para interpretar los códigos en vez de imprimirlos. Cada `choice`
lleva tiempo de espera y valor por defecto, porque batch no tiene forma de preguntar si hay alguien
escuchando y si no se quedaría esperando una tecla que no puede llegar. `MCSL_MODS_DIR` se salta
todo, y el `.sh` no pregunta nunca sin terminal — que es lo que evita que se cuelgue con una tubería,
y lo que lo hace probable.

**Instalar el cargador.** Cuando falta el perfil, el script ofrece instalarlo en vez de limitarse a
nombrar una web. `ClientLoaderInstall` resuelve al exportar el instalador y su hash publicado desde
el maven del propio cargador, así que el script no tiene ninguna versión que averiguar: Fabric por su
CLI `client`, Forge y NeoForge por `--installClient`. Busca Java en el `PATH` y, si no está, dentro
de la carpeta `runtime` del propio Minecraft, que es donde el lanzador oficial guarda un JRE que la
mayoría de jugadores no sabe que tiene. **La descarga se verifica contra ese hash antes de pasársela
a Java**, y se borra si no coincide — lo único que estos scripts pueden borrar, y hay una prueba que
enuncia la regla con esa precisión. Si el instalador no se puede resolver al montar el paquete,
sencillamente no va, y el script vuelve a limitarse a avisar: un paquete peor, no uno roto. Lo mismo
ocurre si la dirección, las versiones o el hash llevan algo más que letras, números y unos pocos
separadores (`CanGoInAScript`): se escriben en un script que se ejecuta en el ordenador de un
jugador. Las plantillas se rellenan de una sola pasada, así que ningún valor se lee como marcador. `InstallScriptSmokeTests` ejecuta el script de verdad sobre un
`old.jar` plantado y comprueba que sigue existiendo después. El bit de ejecución se pone, pero nada
depende de él: la invocación documentada es `bash install-mods-unix.sh`, que no lo necesita y además
esquiva la cuarentena de macOS.

### Invitar a un amigo y decir quién no pudo entrar
**Invitar.** `Invitation` es puro: con las direcciones, la versión, el tipo y si hacen falta mods, escribe el mensaje
para quien juega en Java, en Bedrock o no se sabe. `InviteViewModel` lo enseña, prepara el zip con el mismo
`ModpackExporter` de la pestaña Mods en una carpeta temporal del servidor y lo rehace solo si los mods han cambiado.
`InviteSender` abre la app elegida por su propio enlace (`whatsapp:`, `tg:`, `discord:`, `mailto:`) y, si no está
instalada, su web. **Ningún enlace de esas apps admite un archivo**, así que el zip va al portapapeles y las
instrucciones dicen que se pegue; Discord tampoco admite texto, y el mensaje va primero al portapapeles y el zip
después. La app nunca envía nada: eso lo pulsa la persona.

La página de ayuda es `AppLinks.JoinGuide(idioma)`, una dirección fija por idioma. La del servidor va solo en el
mensaje, nunca en ese enlace, y una prueba lo comprueba.

**Quién no pudo entrar.** `JoinRejection.Read` lee la consola y dice quién y por qué. Las frases son las que se
capturaron de servidores reales, no las que uno esperaría. Una línea que no se reconoce se enseña con lo que dijo el
servidor, sin inventar el motivo. Un cliente con otra versión de Minecraft no deja ninguna línea, así que de él no se
puede avisar: por eso la invitación lleva la versión. `JoinNoticeViewModel` se queda con el último rechazo, ofrece un arreglo solo cuando lo
hay (añadir a la lista blanca, quitar el baneo, subir el límite, mandar los mods) y se quita solo cuando esa persona
entra o el servidor se para. Un «Disconnected» a secas no es un rechazo: solo se enseña en un servidor cuyos jugadores
pueden necesitar mods, y como posibilidad. Un nombre de Bedrock no ofrece ni lista blanca ni mods.

Las tres vistas (`InviteButton`, `InviteView`, `JoinNoticeView`) son controles sueltos: `MainWindow` solo los coloca.
Con la invitación abierta, ocupa el sitio de las cifras, la dirección y las pestañas.

### Una sola copia en marcha
`Program.Main` reclama `SingleInstance` antes que nada. Si otra copia ya tiene el bloqueo, esta le
avisa por la named pipe para que se ponga delante y sale sin llegar a crear una ventana. Eso es una
garantía de corrección, no orden: una segunda copia arranca sus propios procesos de servidor,
escuchas de wake y temporizadores de inactividad, muestra como parado un servidor que la primera
tiene corriendo, y pulsar Iniciar entonces significa dos JVM escribiendo sobre la misma carpeta de
mundo.

Si la otra copia tiene el bloqueo pero no contesta (se está cerrando, está parando servidores o se ha
colgado), el arranque reintenta dos segundos y después, en vez de salir en silencio, abre
`BlockedLaunchWindow` en lugar de la app. Su `BlockedLaunchViewModel` vuelve a preguntar cada dos
segundos con `Program.RetryBlockedLaunch`: si la otra copia responde, aparece su ventana y esta se
cierra; si el bloqueo queda libre, este arranque lo toma y `App` construye la ventana principal como
siempre. A los 30 segundos sin respuesta dice que puede estar colgada y ofrece abrir el administrador
de tareas del sistema. Un arranque al iniciar sesión nunca la muestra: ya hay una copia en marcha, que
es todo lo que buscaba.

### Buscar actualizaciones de mods/plugins
`ModUpdater` (con `InstalledContentIndex` para saber qué es cada archivo) pide a `ModrinthService` identificar cada archivo instalado en Modrinth y marcar
los que tienen una versión más nueva; el usuario actualiza cada uno con un clic (descarga verificada
con checksum vía `DownloadVerifier`, conservando su estado activado/desactivado).

El mismo barrido responde a una segunda pregunta con los mismos hashes: qué **librerías faltan**.
`GetVersionsByHashAsync` dice qué *es* cada jar (id de proyecto y dependencias declaradas, al contrario que el
endpoint de actualizaciones, que dice qué podría sustituirlo), `ModDependencyService` calcula qué hace falta y
no está, y el panel ofrece instalarlo. Instalar un mod resuelve sus dependencias igual, en el mismo clic — que
es el arreglo del cargador de Fabric negándose a arrancar por un `fabric-api` que nadie pidió instalar.

Tres detalles que escondieron un fallo mucho tiempo cada uno, y cada uno tiene ya su prueba:

- **Los hashes van a Modrinth en minúsculas**, a través de `ModrinthService.ApiHashes`. La app los
  calcula en mayúsculas y Modrinth los compara tal cual, respondiendo `{}` con un `200 OK` sano; hasta
  la 1.12.3 la búsqueda de actualizaciones no había encontrado ninguna y el panel de librerías que
  faltan no se había enseñado nunca.
- **«Todo está actualizado» significa que la tienda lo ha dicho.** `GetLatestVersionsByHashAsync`
  devuelve `null` cuando no ha podido preguntar a Modrinth, y la pestaña dice que no ha podido
  comprobarlo — en vez de hacer pasar un fallo por una buena noticia, que es lo que hacía antes.
- **Lo que ya hay en la carpeta incluye lo que va dentro de sus jars.** `ModIdsProvidedIn` cuenta los
  módulos anidados en `fabric-api` y las librerías que llevan otros mods, y se salta los jars
  desactivados, así que ni el escaneo ni la instalación ofrecen una segunda copia de algo ya cargado.

**Las actualizaciones que encuentra una comprobación las guarda el panel, no las filas.** La lista se
reconstruye desde el disco después de cada actualización, activación o borrado, y las versiones nuevas
vivían solo en las filas que se tiraban — así que actualizar un mod de cinco hacía desaparecer los
otros cuatro hasta la siguiente comprobación. Se guardan por la ruta del jar activado (así desactivar
un mod conserva su actualización) y con el tamaño y la fecha que vio la comprobación (así un jar
cambiado a mano no recibe la actualización encontrada para el archivo que era), y se descartan si
cambian el cargador o la versión de Minecraft del servidor, porque todas las respuestas eran para otra
cosa. Una comprobación que la tienda no pudo responder los deja como estaban (antes los borraba
primero, y quedaba un botón de **Actualizar todas** sin nada detrás), y un jar que desaparece mientras
se pregunta a la tienda se salta en vez de lanzar una excepción. Windows no deja renombrar un jar que el
servidor en marcha tiene abierto, así que activarlo lo dice en vez de devolver el interruptor sin
explicación. **Actualizar todas** las recorre una detrás de otra por el mismo código que el botón de cada
fila, con la lista desactivada mientras tanto; un jar en uso para la tanda, porque significa que el
servidor está en marcha y todos los demás fallarían igual.

**Las librerías pueden actualizarse solas al encender** (`ServerConfig.AutoUpdateLibraries`, desactivado
por defecto). `ServerViewModel.PassPreflightAsync` llama a `LibraryUpdater` antes de la comprobación de
dependencias, solo en un arranque que alguien pidió (nunca un reinicio automático ni la apertura de la
app) y solo en un servidor con carpeta de contenido, versión de Minecraft y JVM. Elige los jars activados
cuyo id está en `CleanupAdvisor.KnownLibraryIds` y los pasa por `ModUpdater`, así que la descarga, el
checksum y el cambio de archivo son el mismo código que el del botón. Tiene su propio `PendingUpdateStore`:
una comprobación sustituye todo el conjunto que recibe, y compartir el de la pestaña Mods borraría las
actualizaciones mostradas de todos los demás mods. Los mods normales se dejan fuera a propósito, porque una
versión nueva puede necesitar que se actualicen otros a la vez. Si la tienda no responde o una descarga
falla, quedan los jars que funcionaban y se dice en la consola; el arranque nunca se rechaza.

**Actualizar o reinstalar deja una sola copia del mod: la nueva.** `ContentReplacement` decide qué otros
jars son el mismo mod: los que Modrinth pone en el mismo proyecto, los que se dan a sí mismos el mismo id
(`ContentManifest.Manifest.Id`: el `id` de Fabric, el primer `modId` de `mods.toml`, el `name` de un plugin; no
los alias de `provides` ni lo que va anidado, porque un mod que lleva `fabric-api` dentro no *es* `fabric-api`)
y el nombre nuevo con `.disabled`. El id se lee del propio archivo, así que funciona sin conexión y con jars que
la tienda no conoce; antes, si `GetVersionsByHashAsync` no contestaba, la versión vieja se quedaba sin avisar.
Se quitan **todas o ninguna**: primero se renombran a `*.mcsl-removing` y, si una está en uso (el servidor la
tiene abierta), se devuelven las demás y se retira la descarga nueva — salvo que esta haya sobrescrito un archivo
del mismo nombre, o que alguna no se haya podido devolver, porque entonces es la única copia en su sitio. Lo que
quede renombrado lo barre el siguiente refresco (`SweepLeftovers`). Las rutas se comparan como las compara el
sistema (`FilePaths`): Linux distingue `Sodium.jar` de `sodium.jar`. En Linux y macOS un archivo abierto se puede renombrar, así que allí el servidor en marcha
cuenta por sí mismo como «en uso».

Lo que la tienda dice que es cada jar sale de un solo sitio, `InstalledContentIndex`: una respuesta por
SHA-1 para la sesión, «desconocido» apuntado solo cuando la tienda sí contestó, y un jar cuenta como su proyecto
solo si es el archivo principal de su versión — si no, un módulo o un jar de fuentes publicado al lado se
borraría al instalar el principal. El aviso de una
actualización solo dice que se ha actualizado, porque quitar la versión vieja es lo que significa actualizar, y
nombra cualquier *otra* copia que se haya ido con ella; una instalación nombra todo lo que quitó. Los instaladores de Crossplay, Hydraulic y
MultiVersion pasan por lo mismo (`ContentInstall.InstallReplacingAsync`), solo por id, porque Floodgate para
Paper e Hydraulic vienen de GeyserMC y Modrinth no los conoce; Hydraulic además no descarga Fabric API si ya
hay una activa. Descargan por un solo camino cada uno —`ContentInstall.InstallFromModrinthAsync`, que coge el
archivo principal de la versión como hace la tienda, e `InstallFromGeyserAsync`, verificado con el SHA-256 que
publica GeyserMC— y la pestaña de Mods se recarga salgan bien o no. `ContentManifestCache` guarda lo leído de cada jar por ruta, tamaño y fecha, como
`FileHashCache`, para no reabrir toda la carpeta en cada mod de **Actualizar todas**.

Lo que dice el botón de cada resultado de la tienda (**Instalar**, **Instalado**, **Actualizar**, o un pequeño
**Instalado** apagado para un mod desactivado) sale de `InstallStateResolver`: calcula el hash de los jars de la
carpeta, averigua qué son con `InstalledContentIndex` y pregunta a la tienda una sola vez por la última versión
de los activos (se recuerda diez minutos y se descarta si cambia el tipo o la versión del servidor). Un jar que
la tienda no conoce sigue mostrando **Instalar**. `ServerModsViewModel.InstallState.cs` lo ejecuta tras cada
refresco de la lista de instalados y tras cada búsqueda, y la tarjeta y la página de detalles comparten un solo
control, `InstallStateButton`. **Actualizar** instala exactamente la versión que encontró la comprobación, y una
instalación nueva se apunta en el índice al instante, así que el botón cambia sin esperar a otra consulta.

### Limpieza sugerida
Un panel ámbar encima de la lista de instalados ofrece quitar lo que el servidor ya no necesita. **Solo lo
propone**: las filas vienen marcadas y esperan al botón —salvo «ningún mod instalado la necesita», el motivo
más débil, que viene sin marcar— y «Ahora no» las esconde 30 días. Se pliega a su línea de título. Una fila
solo quita su archivo si sigue siendo el que vio la búsqueda (mismo tamaño y fecha), y no se quita nada
mientras corre **Actualizar todas**. `CleanupAdvisor` decide
(puro, probado sin red); los datos los reúne `CleanupScanner` y la parte del panel (`ServerModsViewModel.Cleanup.cs`) pinta la respuesta.

- **Librerías que nadie usa.** Una librería es lo que está en una lista escrita a mano (`KnownLibraryIds`) o lo
  que Modrinth clasifica *solo* como `library`. La categoría sola no vale: JEI y malilib están las dos en
  «library, utility», y proponer quitar JEI porque «ningún mod lo necesita» es justo la sugerencia que hace
  perder la confianza. Lo que la sigue necesitando es todo lo que no es librería, **activado o no** (un mod
  apagado puede volver a encenderse), a través de cualquier forma de mencionarla —
  `ContentManifest.Manifest.References`: dependencias, `recommends`/`suggests`, `softdepend`, opcionales, el
  bloque `dependencies:` de `paper-plugin.yml`— y de la lista de dependencias de Modrinth, siguiendo cadenas de
  librerías. Una referencia se resuelve primero por la librería que *es* ese id (`OwnProvides`), luego por la
  que representa (un módulo `fabric-*-vN` es fabric-api) y solo al final por la que lo lleva dentro: malilib
  incluye tres módulos de Fabric API y, al revés, parecía usada por todo mod que usara esos módulos. Sin
  respuesta de Modrinth no se sugiere ninguna librería.
- **Mods apagados más de 30 días.** Apagar renombra el jar y no cambia sus fechas, así que el día se apunta.
- **`ContentLedger`**, en `%APPDATA%\McServerLauncher\content\<id>\ledger.json`, guarda eso: cuándo se apagó
  cada jar (los que ya estaban apagados cuentan desde que se ven por primera vez, y el panel dice «al menos
  desde»), quién usaba cada librería la última vez —lo que permite decir «solo la usaba Litematica»— y los
  «Ahora no». **Nada de esto se lee ni se escribe hasta que se abre la pestaña**: el panel se construye para
  todos los servidores y en las pruebas, y no tiene por qué tocar los datos del usuario ni preguntar a Modrinth.
  Se escribe solo cuando algo cambia, y los registros de servidores quitados se borran al arrancar.

## Localización

Todo el texto visible está en `Resources/Strings.resx` (español, idioma neutral/base) más los
archivos satélite `Strings.en.resx`, `Strings.pt.resx`, `Strings.fr.resx`, `Strings.de.resx`. El
código los lee con `Localizer.Get("Clave")`, o `Localizer.Format("Clave", args)` si el texto lleva huecos `{0}`
(la plantilla se analiza una vez y se guarda por su propio texto, así que un cambio de idioma en marcha sigue
cogiendo la correcta; el resultado es el de `string.Format(Localizer.Get("Clave"), args)`); el XAML usa la
extensión de marcado `{loc:Loc Clave}`. El idioma activo viene de `AppSettings.Language` y se aplica
en `App.OnFrameworkInitializationCompleted` antes de crear ninguna ventana, por eso cambiar de idioma
requiere reiniciar.
Mira [Cómo contribuir](contributing.es.md) para añadir un idioma o un texto nuevo.
