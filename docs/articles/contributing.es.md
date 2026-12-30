# Cómo contribuir

> Prefer English? Read the [English version](contributing.md).

¡Gracias por querer ayudar! Esta guía explica cómo compilar el proyecto y cómo hacer los cambios más
habituales.

## Requisitos

- **Windows**, **Linux** o **macOS** (la interfaz usa Avalonia, multiplataforma).
- **.NET 10 SDK**.
- *(Solo para generar el instalador)* **Inno Setup 6**.
- *(Solo para recompilar el agente de memoria)* un **JDK 8 o posterior** (`JAVA_HOME` o `javac` en el
  `PATH`) y **Python 3**: `python agent/build.py`. Las pruebas que arrancan una JVM de verdad usan la Java de
  `JAVA_HOME` o del `PATH` (12 o posterior); sin una no tienen nada que ejecutar y pasan, cosa que los
  runners de la CI nunca sufren.

## Compilar y ejecutar

```powershell
git clone https://github.com/JuanP-G/MC-ServerLauncher.git
cd MC-ServerLauncher
dotnet run --project McServerLauncher
```

Ejecutar las pruebas:

```powershell
dotnet test McServerLauncher.Tests/McServerLauncher.Tests.csproj
```

Generar el sitio de documentación en local (esta página):

```powershell
.\docs\build-docs.ps1          # restaura DocFX, compila y sirve en http://localhost:8080
```

## Pruebas

`McServerLauncher.Tests/` es un proyecto de **xUnit** que referencia la app directamente — la lógica
de decisión que merece la pena probar es `internal` a propósito (es implementación, no API) y llega a
las pruebas por `InternalsVisibleTo`, así que renombrar un miembro rompe la compilación en vez de
fallar en ejecución como haría la reflexión.

`.github/workflows/tests.yml` las ejecuta **en todas las ramas** y en **Windows y Linux a la vez**.
Es deliberado: varias usan sockets, named pipes y bloqueos de archivo reales, y .NET los implementa
de forma distinta en cada plataforma (una named pipe es un socket de dominio Unix en Linux). Una
prueba que solo tenga sentido en una plataforma debe saltarse a sí misma en la otra, no comprobar
otra cosa.

Las pruebas que necesitan controles reales de Avalonia usan `AvaloniaFixture`, una única aplicación
headless compartida por toda la ejecución — Avalonia solo se puede inicializar una vez por proceso, y
sus controles hay que tocarlos desde el hilo que la inicializó. Existe porque un fallo se publicó dos
veces y nada más lo pillaba: el selector de tipo informando de la selección *anterior* dentro de su
propio evento de cambio.

Una prueba no debe tocar los datos de quien la ejecuta: dale una carpeta temporal a la clase que escriba (casi
todas la aceptan en un constructor `internal`). `TestDataFolders` lo hace una sola vez para el registro de
fallos, en el que puede escribir cualquier código; no cambies una carpeta estática dentro de una prueba,
porque las demás van en paralelo y también la usan.

Una prueba que necesita un puerto libre se lo pide a `TestPorts.Next()`, nunca al puerto 0 por su cuenta: un
número que el sistema da y recupera puede volver a darlo, incluso en la llamada siguiente, y entonces la prueba
falla sin que haya nada mal en el código.

Van en siete capas, y conviene saber a cuál pertenece una prueba nueva:

| Capa | Ejemplo | Qué ve |
|---|---|---|
| Los modelos solos | `ServerConfigFormatTests`, `ModelNotificationTests` | Qué se escribe en disco; qué propiedades avisan |
| La tabla | `ServerConfigEffectsTests` | Que no se ha quedado ningún campo de la config sin declarar |
| View models, construidos de verdad | `ServerViewModelRefreshTests`, `MainViewModelFlowTests` | Que un cambio en la config llega a la tarjeta, a los paneles y a `servers.json` |
| Controles reales | `ServerSettingsViewTests`, `NewServerCreateFormTests`, `NewServerStepsTests` | Que llega a la pantalla — la mitad que una prueba unitaria no ve |
| Puertas sobre el código | `StartDependencyGateTests`, `StoreHashTests`, `ExportSelectionTests` | Que una promesa se cumple en el propio archivo — sin red, una sola definición |
| El artefacto, ejecutado | `InstallScriptSmokeTests` | Que el script que recibe un jugador funciona de verdad — con bash, en Linux en la CI |
| Una JVM de verdad | `MemoryAgentIntegrationTests` | Que el agente hace lo que dice dentro de una Java, arrancada como la arranca la app |

`ServerViewModel` y `MainViewModel` aceptan una carpeta de datos y no arrancan nada hasta
`Activate()`, así que una prueba puede tener uno sin tocar `%APPDATA%`, Playit ni la red. Las pruebas
nunca llaman a `Activate()`. `ServerModsView` no se puede renderizar en headless (la fuente de
iconos), así que sus enlaces se comprueban leyendo el `.axaml` y mirando el view model por reflexión
— ver `MissingDependencyPanelTests`.

## Estilo de código

Todo el repositorio está escrito con un mismo estilo, y la mayor parte **se aplica sola**: el
`.editorconfig` de la raíz tiene las reglas de formato y de nombres, y Visual Studio, Rider y VS Code
lo leen sin configurar nada. Antes de abrir un pull request:

```powershell
dotnet format McServerLauncher.sln
```

Así no queda nada que discutir en la revisión. El `.gitattributes` zanja igual los finales de línea
—el repositorio guarda LF y a tu copia de trabajo le da lo que espere tu plataforma—, para que quien
trabaje en Windows y quien trabaje en Linux no produzcan nunca un diff donde han cambiado todas las
líneas y no ha cambiado nada.

La plantilla de pull request repite la lista de comprobación, así que nada de esto hay que recordarlo
justo en el momento en que hace falta. Las reglas de abajo son las que conviene saberse, y las pocas
que una herramienta no puede comprobar.

### Nombres

| Qué | Estilo | Ejemplo |
|---|---|---|
| Tipos, métodos, propiedades, eventos | `PascalCase` | `ServerProcessManager`, `EnsureJavaAsync` |
| Campos privados de instancia | `_camelCase` | `private readonly ServerConfig _config;` |
| Campos privados **estáticos** y `const` | `PascalCase`, sin guion bajo | `private static readonly HttpClient Http` |
| Locales y parámetros | `camelCase` | `var levelName = …` |
| Interfaces / parámetros de tipo | `IPascalCase` / `TPascalCase` | `IProgress<string>`, `TResult` |

El guion bajo de las dos primeras filas es justo el motivo de la regla: es como distingues el estado
de la instancia de todo lo demás sin tener que buscar, y por eso un campo `static` **no** lo lleva.

**Los métodos asíncronos acaban en `Async`.** La única excepción es un método `[RelayCommand]`, que
se llama como el botón (`private async Task Start()` → `StartCommand`); el toolkit genera el comando
a partir de ese nombre, y `StartAsyncCommand` se lee peor en todos los sitios donde se enlaza.

Los nombres dicen *para qué sirve la cosa*, no de qué está hecha: `CrossplayService`, no
`GeyserHelper`. Un nombre que necesita un comentario para entenderse es culpa del comentario la mitad
de las veces y del nombre la otra mitad — casi siempre sale mejor arreglar el nombre.

### Declarar estado

- Una clase empieza por sus colaboradores, `private readonly` e inicializados en la misma línea:
  `private readonly ModrinthService _modrinth = new();`. Ese bloque es donde quien lee se entera de
  qué está hecha la clase, y por eso **aquí no se usan constructores primarios**: esconden eso detrás
  de una lista de parámetros.
- El estado enlazable es `[ObservableProperty] private string _searchQuery = string.Empty;` y nada
  más. Nunca un `OnPropertyChanged` escrito a mano.
- Lo derivado es una propiedad con cuerpo de expresión:
  `public bool UpdateAvailable => Update is not null;`
- **Un modelo que se guarda y al que se le escribe mientras está en pantalla es observable.**
  `ServerConfig` y `NotificationSettings` derivan de `ObservableObject`, y una propiedad nueva en
  cualquiera de los dos entra como `[ObservableProperty] private T _foo;` igual que en todas partes.
  No cambia lo que se escribe en disco, y `ServerConfigFormatTests` está para demostrar que sigue
  siendo así. `AppSettings` es la excepción y sigue plano: nada se enlaza a él, porque `SettingsViewModel`
  envuelve los campos que enseña y avisa él mismo de sus cambios.
- **Un campo nuevo en `ServerConfig` necesita una fila en `ServerConfigEffects`**: qué propiedades
  de view model alimenta y qué hay que rehacer, o una línea diciendo por qué no lo enseña nadie.
  `ServerConfigEffectsTests` falla hasta que está, y el fallo dice qué escribir. No es burocracia:
  un campo que se queda fuera enseña la respuesta correcta hasta que alguien edita ese servidor, y
  la equivocada desde entonces hasta que se reinicia la app.
- `var` cuando el tipo ya está en la línea (`var view = new ServerSettingsView(…)`), y el tipo escrito
  cuando no lo está.
- **Un constructor monta; `Activate()` arranca.** Nada que sondee, abra un socket, se suscriba a un
  singleton compartido o vaya a la red va en un constructor: va en `Activate()`, cuyo espejo es
  `ShutdownAsync()`, y los dos tienen que aguantar que se les llame dos veces. `ServerViewModel` y
  `MainViewModel` están partidos así, que es la única razón de que se puedan construir en una prueba.

### Capas

- Mantén la separación **MVVM**: lógica en `Services/` (sin interfaz), estado y comandos enlazables
  en `ViewModels/`, solo code-behind ligero en `Views/`, y datos puros en `Models/`.
- **Las flechas solo apuntan hacia dentro, y `LayerTests` lo obliga.** `Views` puede usar todo,
  `ViewModels` usa `Services` y lo que hay debajo, `Services` usa `Models`, y `Models` no usa nada salvo
  `Localization`. Un view model no toma controles ni selectores de archivos de Avalonia ni crea
  ventanas; por debajo de los view models no hay Avalonia, salvo las imágenes y colores de `Imaging/`.
  No hay lista de excepciones: un view model que necesita una ventana la pide por una interfaz de
  `Shell` (`Dialogs`, `Window`, `Popups`), cuya versión real está en `Views/` y se conecta en
  `AppShell`. Una carpeta nueva de código hay que añadirla a la prueba diciendo qué puede usar. Un
  convertidor va en `Converters/`, no en `ViewModels/`.
- **Un trabajo por clase, y la que empieza a hacer un segundo se parte entonces, no más adelante.**
  `ServerViewModel` llegó a 2.400 líneas a base de funciones pequeñas, y ninguna parecía la que tocaba parar.
  Un área nueva de una pantalla tiene su propio view model, que el grande solo crea y enseña como propiedad
  (`{Binding Tunnel.TunnelAddress}`); una regla va en una clase normal que una prueba pueda construir sola.
  Antes de darle otro trabajo a `ServerViewModel`, `MainViewModel` o `ServerModsViewModel`, pregunta de quién es.
- **Una pieza no conoce a la clase que la creó.** Lo que necesita de su dueña le llega en un *host* pequeño: un
  record de delegados (`ConsoleHost`, `IdleHost`) o una interfaz cuando es mucho (`IPlayerAdminHost`), solo con
  lo que usa. Lo que le cuenta a su dueña es un evento. Pasarle el view model entero partiría el archivo y
  dejaría el nudo como estaba, y ninguna prueba podría construir una sin la otra.
- Una decisión de color se parte en dos: los hex en una clase sin interfaz de `Services/`, los brushes
  de Avalonia al lado en `ViewModels/` — `ConsoleColors`/`ConsolePalette`,
  `NotificationPalette`/`NotificationBrushes`, `ServerTypeCatalog`/`ServerTypeBrushes`. Un color que
  acaba en `settings.json` no puede necesitar un tipo que sepa que Avalonia existe: los que un ajuste trae
  de fábrica están en `Models/DefaultColors`.
- **Los cuatro colores de estado (bien, información, aviso, error) tienen una sola fuente.** En XAML son
  las brochas `Semantic*` de `App.axaml`; en C# son `NotificationPalette.Default*`. No vuelvas a escribir
  el hex: los avisos, los paneles, los puntos de estado y las líneas de consola deben decir "algo ha
  fallado" con el mismo rojo. Y **nada de emojis ni de signos de visto o advertencia en el texto de la
  interfaz**: una marca es un icono (`FluentIcon`, `FluentIcons.Common.Icon`), un estado es un color y
  una palabra. `LocalizationTests` lo comprueba.
- Los estilos que necesita más de una vista van en `Styles/Shared.axaml`, no dentro del
  `<Window.Styles>` de una vista. **Ponle a un estilo compartido un nombre que signifique una sola
  cosa:** dos vistas tuvieron cada una su `Border.card` queriendo decir cosas distintas, y Avalonia
  las mantuvo separadas solo porque eran locales — al unirlas habrían chocado y una vista habría
  cambiado de aspecto sin que fallara nada.
- **Nada de rutas absolutas del equipo.** Usa `Environment.GetFolderPath(...)`; los datos por usuario
  viven en `%APPDATA%\McServerLauncher\`.

### Comentarios y documentación

- **Los comentarios y los nombres del código van en inglés**, en todo lo que lee quien contribuye:
  `McServerLauncher/` (los `.axaml` incluidos), `McServerLauncher.Tests/` y `.github/workflows/`.
  El texto que ve el usuario **no** se escribe a mano: pasa por el sistema de localización (ver
  abajo). Los scripts propios del mantenedor para publicar y para la web (`publish.ps1`,
  `installer/`, `tools/`, `web/_i18n/`) siguen en español, tanto los comentarios como lo que
  imprimen; son la única excepción documentada, no un sitio del que copiar la costumbre.
- Los tipos públicos llevan un resumen XML `///`, y también cualquier miembro cuyo contrato no se
  entienda por el nombre. Es lo que alimenta la referencia de API.
- Un comentario dice **por qué**, no qué. Los que merecen la pena aquí son los que dejan constancia
  de una decisión y de qué pasaba sin ella — "Purpur solo publica un MD5, y este es el motivo de que
  baste" vale un párrafo; "// recorrer los mods" vale un borrado.
- Ajusta los bloques `///` y la prosa a unas **100 columnas**, y el código a unas **110**.

### Reglas de corrección aprendidas a golpes

Cada una está aquí porque saltársela publicó un fallo que ninguna prueba pilló en su momento.

- **Un fallo nunca puede parecer una buena noticia.** Cuando una consulta no se puede hacer, se
  devuelve `null` o un estado distinto — nunca el resultado vacío que también significa «no hay nada
  que hacer». La comprobación de actualizaciones decía «todo está actualizado» sin conexión, y
  Modrinth contestaba a los hashes en mayúsculas con un `200 OK` vacío, así que «Buscar
  actualizaciones» no encontró nada mientras existió. Nadie reporta buenas noticias.
  `UpdateCheckTests` sujeta el tipo de retorno por reflexión justo por eso.
- **Una pregunta, una definición.** Cuando dos sitios responden a lo mismo, se pasan los dos por uno
  y se añade una prueba que falle si aparece una segunda copia. Se ha separado tres veces: el
  emparejamiento de túneles (`PlayitApiService.Match`), los hashes que van a la tienda
  (`ModrinthService.ApiHashes`) y las dependencias que declara un jar (`ContentManifest`). Cada vez
  solo una de las copias aprendió lo que hacía falta.
- **Una clave `.resx` nueva se usa, y una que ya no se usa se borra.** Añádela a los cinco archivos con
  el código que la pide. `LocalizationTests.EveryKeyIsAskedForSomewhere` falla ante una clave que nadie
  nombra; las pocas que se piden construyendo su nombre (`Cmd_`, `Console_Kind`, `MotdColor_`…) están en
  esa prueba, cada una con el sitio donde se arma.
- **Mover una propiedad fuera de un view model es un cambio en las vistas.** Enlazan por nombre
  (`x:CompileBindings="False"`), así que una propiedad que se movió compila y no muestra nada.
  `ViewBindingPathTests` lee todos los `{Binding}` de las vistas, sigue el contexto de datos como lo hace
  Avalonia y falla ante un nombre que su view model ya no tiene; añade ahí una vista cuando crees una.
- **Mover o renombrar una vista, o un miembro de un view model, puede romper los dos grabadores.**
  `promo/recorder` (los vídeos) y `tools/media-recorder` (los GIF del README) abren las vistas reales desde
  fuera de la solución, así que ni las pruebas ni el CI los compilan, y la escena de los mods del primero estuvo
  rota sin que nadie lo supiera. Compílalos: `dotnet build promo/recorder -c Release` y
  `dotnet build tools/media-recorder -c Release`.
- **La prueba de un arreglo tiene que fallar con el código de antes.** Compruébalo: repón un
  momento el archivo anterior (`git show HEAD:<ruta>`, o un segundo worktree), ejecuta la prueba y
  mírala ponerse roja. Sin `git stash`: la lista de stashes la comparten todos los worktrees. Una
  prueba que pasa en los dos casos no demuestra nada, y es fácil escribirla.
- **Lee lo que lee el cargador.** Los mods llevan otros mods dentro (`META-INF/jars/`,
  `META-INF/jarjar/`), y los cargadores traen librerías propias (`mixinextras`). Todo lo que decida
  qué hay instalado tiene que ver las dos cosas, o dará por perdido lo que el servidor carga sin
  problema.
- **Los recursos incrustados con puntos en el nombre necesitan `WithCulture=false` y un
  `LogicalName`.** MSBuild deduce una cultura de los segmentos del nombre, `sh` es una de verdad, e
  `install-mods-unix.sh.in` acabó en silencio en un ensamblado satélite con la compilación en verde.
- **Lo que tiene que sobrevivir a una reconstrucción no puede vivir en lo que se reconstruye.** La
  pestaña de Mods reconstruye sus filas desde el disco después de cada actualización, activación y
  borrado, y las actualizaciones que encontraba una comprobación vivían en las filas — así que
  actualizar un mod hacía desaparecer los botones de todos los demás. Ese estado va en el view model y
  se le devuelve a cada fila nueva.
- **Una opción de la JVM que añade la app va condicionada a la versión de Java.** Una opción que la
  JVM no reconoce le impide arrancar, que es peor que cualquier aviso que se quisiera callar. Ver
  `JavaServerArguments.ImpliedJvmFlags`, y nunca por encima de lo que el usuario puso en sus
  argumentos extra. Lo mismo vale para los flags de memoria y para `-javaagent`: `MemoryProfile` da cada
  uno solo a la Java que lo conoce, `GcLogging` solo si se pudo crear su carpeta y `MemoryAgent` solo si
  su jar está en su sitio y esa Java no lo ha rechazado antes.
- **Lee la consola de un servidor desde el principio del mensaje, después de quitarle los colores.**
  Todos los detectores se anclan en lo que sigue al prefijo del log (un jugador puede escribir cualquier
  cosa en el chat), y Paper envuelve las líneas de entrada y salida en secuencias ANSI incluso por una
  tubería, así que un nombre que empieza con un escape no es un nombre: entraban jugadores y la app no los
  veía. `AnsiEscapes.Strip` se ejecuta una vez, donde entra la salida (`ServerProcessManager`); nada
  aguas abajo debería ver nunca un escape. «El principio del mensaje» es lo que devuelve
  `ConsoleLineClassifier.MessageBody`, nunca un corte propio en `]: `: Minecraft 26.3 empezó a escribir
  los mensajes del sistema como `System chat: Alice joined the game`, y ese método es el único sitio
  donde se quita el prefijo. Un detector que cortara la línea por su cuenta habría dejado de funcionar
  él solo en la 26.3. Cuando salga una versión nueva de Minecraft, lee una consola real de ella antes de
  fiarte de los detectores.
- **Un registro accesorio nunca tumba la app.** La salida del servidor llega por su propio hilo, y una
  excepción que nadie captura ahí termina el lanzador mientras el proceso de Java sigue en marcha con el
  puerto ocupado. El historial de jugadores escribía en disco en ese hilo sin nada alrededor, así que un
  disco lleno o un archivo retenido por un antivirus mataba la app. Todo lo que alimenta una línea de la
  consola y no es la consola misma (historial, estadísticas, avisos) sobrevive a sus propios fallos y lo
  dice una sola vez en el registro (`PlayerEventLog.TryAppend`, `PlayerHistoryViewModel.OnServerLine`).
- **Una regla de nombres tiene dos lectores: el log y el teclado.** Lo que imprime el servidor puede traer
  nombres que el dueño nunca podría teclear: Floodgate registra a un jugador de Bedrock como `.Steve`, y
  una regla escrita para nombres de Java lo sacaba de la lista, así que un servidor con solo jugadores de
  Bedrock parecía vacío y el temporizador de inactividad lo paraba. Leer el log pasa por
  `PlayerNames.IsOnServer`; todo lo que crea un perfil o una ruta a partir de texto tecleado sigue en
  `PlayerNames.IsValid`. El punto es solo el valor por defecto de Floodgate: el dueño puede cambiar
  `username-prefix`, así que `IsOnServer` recibe el prefijo del propio servidor
  (`FloodgateConfig.ReadUsernamePrefix`, que guarda `ServerPlayersViewModel.FloodgatePrefix`), y cada detector
  que lee un nombre lo lleva como último argumento: pásalo, y no dejes el valor por defecto en código
  que sabe qué servidor está leyendo. Un prefijo solo se acepta si está hecho de
  `PlayerNames.PrefixCharacters`, elegidos por lo que no pueden hacer en un comando, en una ruta o en
  el detector de chat; lo que guarda nombres de varios servidores comprueba la forma con
  `PlayerNames.IsStorable` y nombra los archivos con `PlayerNames.FileKey`.
- **Arregla un formato con una línea de un servidor de verdad.** Los analizadores de la sonda de
  velocidad se escribieron primero de memoria de lo que imprime spark, y una ejecución real mostró que
  imprime dos decimales en unas líneas y uno en otras, un `[⚡]` mal codificado en Windows y la coma
  decimal de un equipo en español. Captura la salida, pon las líneas en la prueba y ejecuta el código
  contra un servidor vivo antes de darlo por hecho.
- **Lee la red a través de `AppHttp`, nunca con `GetStringAsync`, `ReadAsStringAsync` ni
  `ReadFromJsonAsync`.** Guardan en memoria todo lo que envíe el servidor y esperan para siempre si se
  queda mudo tras las cabeceras (`HttpClient.Timeout` deja de contar entonces).
  `AppHttp.GetStringCappedAsync`, `ReadCappedStringAsync` y `ReadJsonCappedAsync` acotan el tamaño y se
  rinden tras 30 s de silencio, y `AtomicDownload.ToFileAsync` hace lo mismo con los archivos; envía una
  descarga con `ResponseHeadersRead`. Una prueba falla si una de las tres se llama en otro sitio.
- **Un enlace que sale de una respuesta de API solo se descarga de un host de `TrustedHosts`, y un
  nombre de archivo de una se une con `AtomicDownload.PathIn`.** Llama a
  `AppHttp.RequireAllowedUrl(url, TrustedHosts.X)` antes de la petición y a `RequireAllowedFinalUrl` con
  la respuesta (una redirección puede salir del host); una fuente nueva tiene su propia entrada en
  `TrustedHosts`, no un literal en el sitio de la llamada. Pide la extensión que esperas,
  `PathIn(carpeta, nombre, ".jar")`: así también rechaza `NUL.jar`, `x.jar:stream` y un punto al final,
  que Windows no guardaría tal cual.
- **El agente de memoria se compila con `agent/build.py`, nunca con el `jar` del JDK.** `jar` escribe una
  línea `Created-By` con su propia versión, así que dos máquinas dan dos jars; el script escribe un zip
  determinista, y `agent.yml` más una prueba fallan si el jar del repositorio y su SHA-256 dejan de
  coincidir con lo que compila el código. Tras tocar `agent/src/`, ejecútalo y sube los dos archivos.
- **Los diagramas de arquitectura se generan desde `docs/diagrams/diagrams.json`.** Tiene los dos idiomas
  y, para cada paso, el archivo y el texto del código al que corresponde. Si un cambio mueve o renombra ese
  código, o cambia lo que un recorrido envía o recibe, edita el archivo, ejecuta
  `python docs/diagrams/build.py` y haz commit de `docs/diagrams/img/`. `DiagramReferenceTests` falla si una
  referencia desaparece, y el trabajo `diagrams` de `tests.yml` si las imágenes difieren de una generación
  limpia. La prueba no sabe si un recorrido ahora hace otra cosa: eso le toca a quien lo cambia. Las páginas
  interactivas se generan al publicar.
- **Las páginas traducidas de la web se generan y se suben: ejecuta `python web/_i18n/build.py` tras tocar
  `web/index.html`, `web/_i18n/strings.json`, `web/assets/site.js` o `site.css`.** El script escribe
  `web/en`, `de`, `fr`, `pt`, las guías y el `?v=` de cada archivo con huella; un trabajo `web-pages` de
  `tests.yml` las regenera en un checkout limpio y falla ante cualquier diferencia, así que una fuente
  editada sin pasar el generador no puede llegar a `main`. La simulación de la app que hay en la landing toma sus
  textos de la app: en cada versión, y cuando cambie una pantalla que enseña, ejecuta antes
  `python web/_tools/demo_assets.py` ([visibilidad](visibility.es.md), *La simulación de la app*).
- **Un doble que comparten las pruebas entrega copias.** `FakeBackupHost.Lines` era la lista viva, y una
  prueba que la recorría mientras una copia aún informaba de su progreso fallaba de vez en cuando con
  «Collection was modified». Una propiedad que una prueba lee mientras el código probado aún escribe
  devuelve una instantánea.
- **Lo que lee o reemplaza el mundo lo sostiene de principio a fin.** Las copias, las restauraciones
  y el arranque y la parada de la JVM pasan por la única puerta de `BackupCoordinator`, y cada uno la
  sostiene durante toda la operación, no solo en la parte de «la copia». Cogerla solo alrededor del
  zip dejaba que Parar mandara `stop` dentro de una copia que aún se leía, y que una restauración
  ocurriera con un servidor que se había despertado mientras tanto.
- **El mensaje propio de una excepción no se enseña nunca.** Está escrito para quien programa, en
  inglés o en el idioma del sistema, con rutas y códigos, y salía en mitad de frases en español en
  unos cincuenta sitios. Lanza una `UserFacingException` cuando el mensaje es una frase de los .resx,
  y enseña cualquier fallo con `ErrorMessages.Describe(ex)`, que deja el detalle en el registro.
  `ErrorMessagesTests` falla con un `ex.Message` que no vaya al registro.
- **Lo que edita una copia sigue al original, y lo cambia al final.** La página de configuración
  edita una copia de la config del servidor. Antes leía el original una vez —así que un interruptor
  que la app volvía a apagar seguía encendido, y guardarlo no era un cambio— y copiaba sus campos al
  original antes de escribir los archivos que van con ellos, así que un archivo que fallaba dejaba el
  servidor a medio cambiar. Recoge lo que cambia fuera salvo que el usuario lo haya editado, y cambia
  el original solo cuando todo lo demás está en disco.
- **Scripts escritos para jugadores.** La lógica en una plantilla `.in`, cada línea visible en los
  .resx, y cada marcador sustituido por un mensaje entero y terminado — nunca una cadena de formato.
  Finales de línea por archivo (`.sh` LF, `.bat` CRLF), sin BOM en ningún sitio, y todo `choice` de
  un `.bat` lleva `/t` y `/d`, porque batch no sabe si hay alguien para pulsar una tecla.

## Commits, pull requests e issues

Todo lo que se escribe sobre un cambio sigue una misma forma, para que `git log` se lea como un
historial de decisiones y no como una lista de ediciones. Es **Conventional Commits, en inglés** (los commits
anteriores a esta regla están en español y se quedan como están):

```
type(scope): what changes, told the way you would tell someone

What happened before, and why it was a real problem. What it does now. Why this
way and not the other, with what was rejected.

Closes #12
```

Ejecuta esto una vez y git te abrirá esa forma, con las reglas como comentarios:

```powershell
git config commit.template .gitmessage
```

### El asunto

En inglés, en minúscula, sin punto final, unos **70 caracteres** (90 como tope). Describe el
**problema o el resultado, no el mecanismo** — qué líneas se han movido ya lo dice el diff:

| | |
|---|---|
| **Bien** | `fix(bedrock): the port that did not show up, and the tunnels that overwrote each other` |
| **Mal** | `fix(bedrock): change PickBedrockPort to use accountTunnels` |

Dos cosas relacionadas se unen con `, and`. Si no caben en una frase, son dos commits.

### Tipos

| Tipo | Para |
|---|---|
| `feat` | Algo nuevo que puede hacer el usuario |
| `fix` | Un comportamiento que estaba mal |
| `seg` | Seguridad: verificar, sanear, acotar, cifrar |
| `perf` | Más rápido o más barato, sin cambiar lo que hace |
| `refactor` | Misma conducta, mejor forma |
| `docs` | Documentación — los `.md`, los comentarios `///`, la web |
| `test` | Pruebas, y solo pruebas |
| `ci` | Workflows de GitHub Actions y empaquetado |
| `chore` | Dependencias, tooling, limpieza |
| `release` | Siempre `release: X.Y.Z`, sin ámbito |

`seg` es un tipo propio a propósito, y no un sabor de `fix`. Esta app descarga y ejecuta código en la
máquina del usuario, así que «¿qué hemos cambiado de eso desde la última auditoría?» es una pregunta
que alguien hace cada cierto tiempo — y tiene que poder responderse con
`git log --grep '^seg'` en vez de leyendo cuatrocientos commits. Cómo se hace una auditoría, cuánto
hace de la última y qué encontró cada una: [Auditorías del código](auditing.es.md).

### Ámbitos

El área funcional, en inglés, opcional. Usa uno que ya exista antes de inventar otro, y usa **una
sola forma por concepto** — en el historial hay `notif` y `notificaciones`, que es exactamente para
lo que está esta lista:

`console` · `mods` · `store` · `players` · `server` · `types` · `crossplay` · `bedrock` ·
`playit` · `java` · `paper` · `forge` · `fabric` · `ports` · `backups` · `notifications` · `colours` ·
`updates` · `news` · `settings` · `names` · `security` · `data` · `ui` · `web` · `tests` ·
`ci` · `release` · `network` · `memory` · `wake` · `performance` · `discord`

¿Añades uno que se va a repetir? Añádelo a esta lista en el mismo commit.

### El cuerpo

En inglés, a **80 columnas**, y se espera en todo lo que no sea trivial. Escribe lo que un
`git blame` dentro de dos años necesita y no puede sacar del diff: cuál era el comportamiento
anterior, por qué era un problema de verdad, y qué descartaste por el camino. El historial que ya
hay es la referencia — `git show bf6453a` es un buen ejemplo que leer antes de escribir el primero.

Los pies son `Closes #12`, `Refs #12`, o `BREAKING CHANGE:` con qué se rompe y qué hacer al respecto.

### Pull requests

- **El título y la descripción se escriben en inglés. Siempre.** Da igual el idioma del issue, de los
  commits o de la conversación: un pull request tiene que poder leerlo cualquiera que siga el
  proyecto, y eso incluye a los asistentes de IA, que deben cumplir la misma regla. Los mensajes de
  commit siguen la misma regla.
- **El título tiene la forma del asunto de un commit** — mismos tipos y ámbitos:
  `feat(wake): a Bedrock player now wakes the server too`.
  `.github/pull_request_template.md` rellena el resto, la lista de comprobación incluida.
- La descripción es el cuerpo del commit que habrías escrito para toda la rama.
- Una idea por pull request. El commit de mezcla es `Merge pull request #N from ...`, con el título
  como cuerpo, así que el título es la línea que queda en `git log`.
- Los pull requests abiertos antes de esta regla se tradujeron después; los commits de mezcla que ya
  están en el historial conservan su redacción original.

### Sin atribución a la IA

Usar un asistente está bien; firmar el trabajo con él, no. Nada de `Co-Authored-By` de un asistente o
un modelo, ni pies «Generated with ...», enlaces de sesión o nombres de modelo, en commits, pull
requests, issues, comentarios, notas de versión, código o documentación. En Claude Code está apagado en
`.claude/settings.json`; con otras herramientas, desactiva su atribución o quítala antes de subir.

### Issues

Abrir uno pasa por un formulario (`.github/ISSUE_TEMPLATE/`), uno para un fallo y otro para una
propuesta, cada uno en español y en inglés. **El título es libre**: quien abre el issue escribe uno
corto y llano, sin el prefijo `type(scope):`. Quien lo tría le da la forma del repositorio
(`fix(ámbito): ...`, `feat(ámbito): ...`) antes de ponerse con él, para que `git log` y las auditorías
lo encuentren. Los formularios piden lo mínimo: un solo cuadro obligatorio y el resto opcional.

Una idea que merece guardarse pero no está prevista por ahora se **aparca**: etiqueta `parked`, cerrada
como *not planned*, con un comentario que diga por qué y qué haría que valiera la pena. Sale de la lista
de abiertas sin perderse, y reabrirla es un clic (`label:parked` las encuentra todas).

«Reportar un fallo», en la pantalla Acerca de de la app, abre el formulario de fallo con la versión y
el sistema operativo ya puestos (`AppLinks.NewBugReport`); no se añade nada más y no se envía nada
hasta que la persona pulsa «Submit new issue». Una prueba comprueba que la dirección nombra un formulario y unos
campos que existen.

**Escribe en inglés o en español, el que prefieras** — los dos se leen. Lo que publica el propio
proyecto va en inglés, porque lo lee toda la comunidad: los issues que abre el mantenedor o un
asistente, las respuestas, las etiquetas y sus descripciones, el tablero del proyecto y las vistas
guardadas de issues. Los hallazgos de cada [auditoría](auditing.es.md#publicar) se publican como
issues por la misma razón.

Un **problema de seguridad nunca es un issue público.** [`SECURITY.md`](https://github.com/JuanP-G/MC-ServerLauncher/blob/main/SECURITY.md)
explica el canal privado y enumera los compromisos que ya están asumidos, para que puedas distinguir
un hallazgo de una decisión documentada.

## La documentación es parte del cambio

En este repositorio la documentación es parte del cambio, no trabajo para después:

- Una **función** nueva o distinta → `README.md` y `README.es.md`, los dos.
- Un **servicio, flujo o carpeta** nuevos → `docs/articles/architecture.md` y `architecture.es.md`.
- Una **convención o flujo de trabajo** nuevos → este archivo y `contributing.es.md`, y
  `.github/copilot-instructions.md` y `CLAUDE.md` para que los asistentes de IA sugieran lo mismo que
  pediría una revisión.
- Un **texto nuevo visible para el usuario** → los cinco `.resx` (esto lo comprueba una prueba).
- Un cambio en **cómo se ve la app** → los dos sitios que la enseñan, en el mismo pull request:
  1. Los **GIF y las capturas del README** donde sale, grabados de nuevo: `docs/media/en` y `docs/media/es`,
     y `docs/screenshots`.
  2. La **simulación de la web**: `web/assets/demo/demo.js` y `demo.css` a mano, y después
     `python web/_tools/demo_assets.py` y `python web/_i18n/build.py`
     ([visibilidad](visibility.es.md), *La simulación de la app*).

  `python tools/visual-docs/check.py` dice qué imágenes enseñan cada vista que has cambiado, y el flujo
  `visual-docs.yml` lo ejecuta en cada pull request y falla si falta uno de los dos. Solo ve que ha cambiado
  una vista (`.axaml`), así que, si nada se ve distinto, di por qué en la descripción, una línea para cada uno:
  `No new GIF: <motivo>` y `No demo change: <motivo>`. Una vista nueva se añade a la tabla de ese script. Un
  cambio de aspecto que viene del C# y no de una vista no se detecta: ese le toca a quien lo hace.

Las páginas en inglés y en español son el mismo documento dos veces. Actualizar una y no la otra es
justo como alguien acaba fiándose de una página que va una versión por detrás sin saberlo.

**Sin emojis en la documentación.** Ni en títulos, listas, tablas, formularios de issues ni mensajes
de commit. Un estado se marca con una palabra en negrita (**Funciona**, **No**), y cuando una página
necesita algo visual se usan los iconos de línea de `docs/media/icons/` (24 px, `#2da44e`), como hace
la rejilla de funciones de `README.md`.

## Recetas paso a paso

### Añadir un idioma
1. Copia `Resources/Strings.resx` a `Resources/Strings.<código>.resx` (p. ej. `Strings.it.resx`) y
   traduce cada `<value>`.
2. Añade el código a `<SatelliteResourceLanguages>` en `McServerLauncher.csproj`.
3. Añádelo a la lista `Languages` de `MainViewModel` para que salga en el selector de la barra lateral.

### Añadir un texto traducible
1. Añade la misma entrada `<data name="MiClave">` a **los cinco** archivos `.resx` con la traducción.
2. Úsalo desde XAML como `{loc:Loc MiClave}`, o desde código como `Localizer.Get("MiClave")`
   (usa `Localizer.Format("MiClave", arg)` si tiene huecos `{0}`).

### Añadir un ajuste de `server.properties` a la configuración del servidor
1. Añade el control + etiqueta/descripción en la página que le toca dentro de `Views/ServerSettings`
   (`GameSection`, `WorldSection`, `NetworkSection`…), como un `DockPanel.setting` con el control en
   la clase `ctl`.
2. Átalo a su clave en el constructor de la página con `PropertyBindings` (`Toggle`, `Number`,
   `Choice`) y añade la clave a la fila de esa página en `ServerSettingsPages.All`. Guardar la
   escribe con `ServerPropertiesService.Update`, que conserva el resto del archivo, los comentarios y
   el orden.

### Añadir un tipo de servidor
1. Una fila en `Services/ServerTypeCatalog.cs`: nombre visible, familia (plugins / mods / ninguna),
   color de la insignia y su `CrossplayLevel`. El selector, las insignias, la tienda, la carpeta de
   contenido y las reglas de crossplay leen todos de esa tabla.
2. Una rama en `Services/ServerJarInstaller.cs`, que es el único sitio que sabe cómo se obtiene cada
   tipo. El panel de nuevo servidor y la página Tipo y versión de la configuración llaman los dos ahí.
3. Añade la clave de descripción del tipo a los cinco `.resx` (la línea bajo su nombre en el
   selector).
4. **Nunca renumeres el enum `ServerType`.** `servers.json` lo guarda como entero, así que mover un
   miembro reinterpreta todos los servidores ya guardados en todas las máquinas. Los tipos nuevos van
   al final.
5. **Un tipo que no es Java** (Pumpkin es el primero) pone `Native` en su fila, y lo que trata de Java
   pregunta a `ServerTypeCatalog.IsNative`. Su consola pasa por un normalizador propio
   (`PumpkinConsole`) a la forma que ya leen los detectores, escrito con líneas capturadas del servidor
   real; donde el formato no se pueda reconocer, `ServerProcessManager.PlayerTrackingReliable` tiene
   que ser falso, para que el apagado por inactividad nunca pare un servidor en el que no ve. Un tipo
   cuyo propio proyecto se declara sin terminar pone `Experimental`.

> Resiste la tentación de añadir un `switch` sobre `ServerType` en ningún otro sitio. Seis de ellos
> es lo que sustituyó el catálogo, y un tipo presente en cinco de los seis parecía correcto y se
> comportaba como otra cosa.

### Adaptar la app a un agente nuevo de Playit
**La app se adapta a cada agente estable que publica Playit, y los anteriores siguen funcionando.** Cada uno
actualiza Playit cuando quiere, o nunca: tenga la versión que tenga instalada, la app tiene que conectarse a
ella y enseñar sus túneles.

1. El workflow `playit-agent-watch` abre un issue por cada versión nueva, con los pasos a seguir. No lo dejes
   para más adelante: el instalador de Playit reparte esa versión desde el primer día.
2. Hay dos agentes y los dos tienen que funcionar: **el que descarga la app** (`PlayitAgentRunner`, fijado a
   una versión y a sus hashes) y **el que instaló el usuario** (`PlayitInstalledAgent`, `PlayitManager`,
   `PlayitKeys`), que puede ser de cualquier versión.
3. Busca qué ha cambiado en dónde se guarda la clave y quién puede leerla, en los nombres del servicio, la
   tubería y el socket, y en `IPC_VERSION`. A un agente instalado la app le contesta **en la versión con la que
   saluda**, nunca solo en la más nueva.
4. Añade las líneas de la versión nueva, capturadas del agente real, a `PlayitInstalledAgentTests` y
   `PlayitAgentIpcTests`, y **deja las de las versiones anteriores**: son las que fallan cuando un agente
   antiguo deja de entenderse.
5. Pruébalo con el agente nuevo y con uno anterior de cada protocolo que habla la app (hoy, 1.x con el
   protocolo 2 y 2.x con el 3): su estado, sus túneles y sus direcciones. Escribe en el pull request qué
   versiones se probaron y en qué sistema.
6. Lo que un agente no ofrece se dice en su tarjeta; nunca se enseña como «Playit no está instalado» ni «sin
   túnel».

El único motivo para dejar de admitir una versión es **un agujero de seguridad grave en ella**. Entonces la
app lo dice y pide actualizar Playit, en vez de fallar sin más, y las notas de la versión lo cuentan. Si el
agujero se puede explotar hoy en nuestra app, va primero por `SECURITY.md`.

### Añadir una pantalla, una página o un servicio nuevo
- **La interfaz va dentro de la ventana, nunca en una `Window` nueva.** Una parte de la configuración
  de un servidor es una página en `Views/ServerSettings` que implementa `IServerSettingsSection` y
  edita el `ServerSettingsDraft`; un flujo más grande es un panel que aloja el detalle, como
  `NewServerView` y `ServerSettingsView`. Las confirmaciones se piden en el sitio (el botón de borrar
  el historial en `AdvancedSection` se convierte en la pregunta), no con `MessageBox`. Localiza cada
  texto con `{loc:Loc ...}`. Quedan algunas ventanas de antes (`PlayitApiKeyDialog`,
  `DeleteServerDialog`, `MissingDependenciesDialog`, `MessageBox`) que se están pasando dentro; no añadas
  más. `BlockedLaunchWindow` no es una de ellas: sale cuando no hay ventana principal donde ponerla.
- **View model:** un área nueva tiene el suyo, con un host para lo que necesita de su dueña (mira
  [Capas](#capas)). Pide un diálogo, el portapapeles o un aviso emergente por `Shell`, y recibe la interfaz
  como último argumento opcional si sus pruebas necesitan una falsa. Añade la vista a `ViewBindingPathTests`.
- **Servicio:** añade una clase centrada en `Services/`, sin interfaz, y créala en la clase cuyo trabajo la
  necesita, que rara vez es la más grande.

### Grabar los GIF del README
Un solo comando graba una escena en inglés y en español:

```powershell
python tools/media-recorder/record.py tour
```

Acepta varias escenas, o `all`, y necesita el SDK de .NET 10, Python 3 y Pillow (`pip install Pillow`). Maneja
la ventana real con un ratón y un teclado simulados y no muestra nada en la pantalla.

1. Graba la escena. El resultado queda en `tools/media-recorder/out/en` y `out/es`, que git ignora.
2. **Míralo**: junto a cada GIF hay un `.sheet.png` con sus fotogramas. Una escena puede terminar bien y enseñar
   lo que no es.
3. Ejecuta `python tools/media-recorder/record.py --publish tour`, que no graba nada: copia lo que acabas de mirar
   encima de las imágenes del README. Haz commit de ellas.
   Publica solo las escenas cuya pantalla ha cambiado: cada GIF suma su peso al repositorio para siempre.

| Escena | Qué produce |
|---|---|
| `tour`, `create`, `world`, `internet`, `network`, `mods`, `console`, `chat`, `backups`, `update`, `invite` | El GIF con ese nombre en `docs/media/en` y `docs/media/es` |
| `screenshots` | `main.png`, `players.png`, `player-profile.png`, `player-blocks.png`, `mods-plugins.png`, `new-server.png` y `settings.png` de `docs/screenshots`, que están en inglés |
| `views` | Todas las secciones en reposo, para mirarlas deprisa. No se publica |

`install.gif` y los `modpack-*.png` aún no tienen escena: se capturaron de otra manera.

La web tiene una copia fija de `main.png`, que se ve hasta que carga su simulación y en la imagen de un enlace
compartido. Después de publicar un `main.png` nuevo, ejecuta `python web/_tools/app_screenshot.py`,
`python web/_tools/og_images.py` y `python web/_i18n/build.py`.

- **No toca los datos de quien lo ejecuta.** Cada grabación tiene una carpeta de usuario temporal que se borra al
  acabar, y el grabador se niega a empezar si la app fuera a usar una carpeta de fuera. Los servidores y la
  cuenta de Playit son inventados. También los jugadores: se llaman como las pieles del propio juego y sus caras salen
  de `web/_tools/mc-src/faces.png`, porque las reales serían las de quien tenga ese nombre. Lo que enseña una
  ficha se inventa en `Play.cs`, con las imágenes del juego que ya tiene la simulación de la web.
- **`tour`, `mods`, `create`, `world`, `internet`, `network`, `screenshots` y `views` usan Internet**: la tienda, la lista
  de versiones de Minecraft y el ping a Playit son los reales de ese momento, medidos desde ese ordenador.
- La ventana se carga sin su propio código, que abriría los datos reales. Lo que hace ese código hay que
  repetirlo en `Program.cs` cuando una escena lo necesita, como el resto en gris de una orden en la consola.
- Para algo que se mueve más rápido que un fotograma cada 100 ms, como un mensaje que llega al chat, llama a
  `rec.Follow()` justo después de empezarlo.
- Una escena es un método en `Program.cs`, su nombre en el `switch` de ese archivo y en `GIFS` en `record.py`.
  Cuando dice que un miembro ya no está en la app, es que se renombró: actualiza el grabador.

### Sacar una versión nueva
1. Sube `<Version>` en `McServerLauncher/McServerLauncher.csproj` — es la **fuente única de verdad**.
   `publish.ps1` la lee y se la pasa a Inno Setup. Mantén alineado el fallback `MyAppVersion` del
   `.iss` solo para que una compilación manual/directa con Inno Setup no genere un nombre antiguo.
2. Añade una entrada de **novedades** para que la sección Novedades tenga algo que mostrar tras actualizar:
   - Las notas van en `Resources/Releases/X.Y.Z.json`, escritas como artículos (qué cambia, para quién
     es y, de cada archivo, qué, cómo y por qué). El formato y la lista de pasos están en
     [Notas de versión](release-notes.es.md).
   - Una nueva tupla al principio de `Entries` en `Services/Changelog.cs` (la más nueva primero), con
     `null` como clave: `(new Version(1, 24, 0), null)`. Todas las versiones, también las antiguas, tienen
     su propio archivo.
3. Ejecuta `publish.ps1`. Publica el build self-contained `win-x64`, genera el instalador de Inno
   Setup en `dist/`, escribe `dist/SHA256SUMS.txt` junto a él **y** firma el instalador
   (`dist/…Setup-X.Y.Z.exe.sig2`; pide la contraseña de la clave de firma). Sin la clave avisa y se
   salta la firma — ver [Actualizaciones firmadas](signing.es.md).
   Si falla la publicación o el compilador del instalador, se para ahí, y antes de compilar borra el
   instalador anterior de la misma versión: en `dist/` nunca queda uno viejo como si fuera el nuevo.
   La carpeta de instalación la elige el usuario y puede contener otros archivos, así que el instalador
   nunca la vacía: no añadas una sección `[InstallDelete]` al `.iss`. Apunta en el registro los archivos
   que escribió y la siguiente actualización borra solo los que ya no incluye.
4. Crea la release con **los tres** assets y notas **bilingües**:
   - Titúlala `MC Server Launcher X.Y.Z — español / inglés`: el listado de versiones de la web enseña la
     mitad de su idioma. Añade los títulos en alemán, francés y portugués de Brasil a
     `web/_i18n/releases.json`, ejecuta `python web/_i18n/build.py` y haz commit; hasta entonces esas
     páginas enseñan el inglés.
   ```powershell
   gh release create vX.Y.Z dist/MC-ServerLauncher-Setup-X.Y.Z.exe dist/SHA256SUMS.txt dist/MC-ServerLauncher-Setup-X.Y.Z.exe.sig2
   ```
   - El actualizador de la app busca el asset `.exe` (así que adjúntalo siempre), el
     `SHA256SUMS.txt`, que usa para verificar el instalador antes de ejecutarlo
     (`UpdateService.CheckAsync`), **y** el `.sig2`, que prueba que lo hizo quien publica. Las dos
     comprobaciones son **obligatorias**: sin cualquiera de esos archivos el actualizador rechaza la
     instalación silenciosa y solo abre la página de la release — no los omitas nunca.
> **Antes de cambiar cómo se numeran las versiones, comprueba qué sabe leer la versión instalada.**
> Una release cuyo tag tiene una forma que los clientes antiguos no entienden es invisible para
> ellos por muy correcto que sea el código nuevo — y el código que la entiende viaja *dentro* de esa
> release. Ha pasado dos veces: las pre-releases eran invisibles antes de la 1.10.1, y los tags de
> cuatro números antes de la 1.10.3.1, porque en ambos casos había que cambiar `UpdateService` para
> verlas. La primera release de una forma nueva siempre hay que pasarla a mano; dílo en vez de
> prometer una actualización automática.

> **Numeración.** Una beta lleva un cuarto número que prolonga la estable a la que sigue: tras
> `1.10.3` vienen `1.10.3.1`, `1.10.3.2`, y lo terminado sale como la siguiente estable (`1.11.0`).
> Es así a propósito: numerar las betas según la versión a la que llevan haría que la estable
> quedara por debajo de sus propias betas y dejara tirado a quien las probó.

5. **Si es una beta**, publícala como pre-release desde su rama:
   ```powershell
   gh release create vX.Y.Z --prerelease --target <rama> dist/MC-ServerLauncher-Setup-X.Y.Z.exe dist/SHA256SUMS.txt
   ```
   GitHub deja las pre-releases fuera de `/releases/latest`, así que a quien está en la línea estable no se le
   empuja a una. Desde la 1.10.1 el actualizador lee la *lista* de releases, que es lo que hace que una beta sea
   alcanzable, y avisa de que lo es antes de que se pulse Actualizar. Cualquier versión anterior a la 1.10.1 no
   puede ver betas, así que la primera beta después de una estable hay que pasarla a mano.
6. Publicar la release dispara automáticamente los workflows de **Linux** (`release-linux.yml`) y
   **macOS** (`release-macos.yml`), que generan y adjuntan el `.AppImage` y los dos `.dmg`. No los
   subas a mano — basta con esperar a que terminen los workflows.
   Al relanzar uno a mano construye desde la etiqueta y no sustituye un paquete ya firmado
   (ver [Actualizaciones firmadas](signing.es.md)).
7. **Después, fírmalos**: `tools\signing\sign-release.ps1 -Tag vX.Y.Z`. Los workflows no pueden — la
   clave no debe vivir en GitHub — así que este script espera a los paquetes, comprueba cada uno
   contra su `.sha256`, los firma con tu clave local y sube los `.sig2`. Hasta que se ejecute, quien
   pulse Actualizar en Linux o macOS irá a la página de la release.
8. **Renueva el archivo de avisos**: ejecuta `tools\signing\sign-news.ps1` (sube antes `seq`) y publica
   `web/news.json` con su `.sig`, para que nunca caduque (ver *Publicar un anuncio*). Aunque no haya nada
   que anunciar.
9. **Manda la versión a winget** (solo las estables). Va lo último porque winget descarga el instalador de la
   release, así que tiene que estar ya publicada:
   - Copia la carpeta más nueva de `installer/winget/manifests/j/JuanP-G/MC-ServerLauncher/` a otra llamada `X.Y.Z` y
     cambia, en sus tres archivos, `PackageVersion`, `InstallerUrl`, `InstallerSha256` (la línea del instalador en
     `SHA256SUMS.txt`), `ReleaseNotesUrl` y `PrivacyUrl`. Esta última apunta a **números de línea** del README de esa
     etiqueta: mira dónde empieza y acaba allí el párrafo **Privacy**, porque se mueven con cada cambio.
   - Deja `ProductCode` como está, con sus dos llaves de cierre: es la clave que registra el instalador, y lo
     comprueba `InstallerScriptTests`.
   - Compruébalo con `winget validate --manifest <carpeta>`, y haz commit de la carpeta aquí en un pull request.
   - Copia la misma carpeta a una rama de tu fork de
     [microsoft/winget-pkgs](https://github.com/microsoft/winget-pkgs), en la misma ruta, y abre allí un pull request.
   - Cuando se fusione y se publique, `winget show JuanP-G.MC-ServerLauncher` tiene que decir `X.Y.Z`.

### Publicar un anuncio
Un aviso para todas las apps instaladas (una caída de Playit, un asunto de seguridad, un consejo) va en
`web/news.json`, firmado. La referencia completa es [Anuncios](announcements.es.md); la versión corta:
1. Edita `web/news.json` y sube `seq`. Finales de línea **LF** y sin BOM (`.gitattributes` marca el
   archivo como `-text`, y el script se niega a firmar un archivo con CR: una firma hecha sobre una copia
   CRLF no verificaría sobre la LF que se publica). Una incidencia o un aviso de seguridad necesita `until`;
   uno resuelto necesita `resolvedAt`. Un consejo sin `until` acaba 60 días después de `from`. Escribe el texto en los cinco idiomas (`es`, `en`, `de`, `fr`, `pt`)
   o al menos en `en`, que es el de respaldo.
2. Ejecuta `.\tools\signing\sign-news.ps1`. Pide la contraseña de la clave de firma y escribe
   `web/news.json.sig`. También escribe `expires` (60 días desde ahora): pasada esa fecha el archivo deja
   de dar fe de ser el último y la app dice que la lista está desactualizada, así que **vuelve a firmar
   antes** (subiendo `seq`; cada release es un buen momento), aunque no haya nada nuevo que decir. Sin la clave, para aquí:
   un aviso no puede publicarse sin firmar, la app lo rechazaría.
3. Abre un pull request con los dos archivos. Cuando se fusione, comprueba que la web y GitHub Pages sirven
   los mismos bytes y que la firma verifica a mano (ver [Actualizaciones firmadas](signing.es.md)).
4. Para terminar una incidencia, márcala `resolved` (no la borres) y firma otra vez.

Un aviso que enlaza fuera de la lista de sitios de la app apunta a una página de salto,
`web/go/<nombre>/`, publicada antes de firmarlo (ver *Enlazar a otro sitio* en [Anuncios](announcements.es.md)).

## Sitio de documentación (GitHub Pages)

La referencia de API + estos artículos se publican automáticamente en GitHub Pages mediante
`.github/workflows/docs.yml` en cada push a `main`. El sitio se genera con **DocFX** a partir de los
comentarios `///` y el markdown de `docs/`.

> **Paso único del propietario del repo:** activar Pages en **Settings → Pages → Source: “GitHub
> Actions”**. A partir de ahí, cada push actualiza el sitio solo.
