# Registro de cambios

El formato sigue [Keep a Changelog 1.1.0](https://keepachangelog.com/es-ES/1.1.0/) y el proyecto usa
[Versionado Semántico 2.0.0](https://semver.org/lang/es/).

## [Sin publicar]

### Añadido
- **Modo API opcional (de pago), desactivado por defecto.** Con él activo, el botón **Enviar por API** manda el
  paquete a la API de Anthropic con el SDK oficial (`Anthropic` 13.22.0) y la respuesta entra en el chat y en la
  vista previa de parches como si se hubiera pegado. El flujo Claude Pro (copiar y pegar) no cambia.
- **Aviso de créditos de pago** al activar el modo API y en cada envío, con **OK**, **OK y no volver a mostrar** y
  **Cancelar** (`anthropic_api.cost_warning_dismissed`; se revierte con *Avisar siempre de los créditos de pago*).
- **Caché de prompts**: instrucciones (`system[0]`) y Mapa de Firmas con la lista de archivos (`system[1]`, con
  `cache_control`) forman un prefijo estable; cada turno solo envía archivos marcados y petición, con caché
  automática del historial. Conversación API en memoria por contacto y proyecto (`ApiConversation`, *append-only*).
- **Contador de coste** por mensaje y por sesión (tokens de entrada, de caché y de salida y USD estimados), con
  precios editables en `anthropic_api.prices` y suma de los reintentos de `refusal_fallback`.
- Sección **API de Anthropic (opcional)** en la pestaña Claude: interruptor, clave cifrada en `LocalSecretStore`
  (`anthropic_api_key`), borrar clave y coste de la sesión. Botón **Cancelar envío** mientras se espera.
- Ajustes `anthropic_api` en `messenger_settings.json` y `api_model` por contacto en `system_prompts.json`
  (`claude-opus-5-5` para los Opus y `claude-sonnet-5-5` para *Sonnet - Pruebas*).
- Categoría de auditoría `api` y acciones `security/api-key-saved`, `security/api-key-deleted`.
- `FormatHelperZeroAlloc.TryFormatUsd` (sin asignaciones).
- Argumentos `--api-warning` y `--api-send=<archivo>` para capturas y pruebas automáticas.
- Textos `API_*`, `CHAT_SEND_API*`, `CHAT_API_CANCEL` y `BUSY_API` en es_ES, en y fr.
- Pruebas: `AnthropicApiBridgeTests` (HTTP simulado: petición con caché, conversación, rechazo, reintento en otro
  modelo, clave ausente, 401 sin filtrar la clave, solo HTTPS), `ApiCostTests` (precios, aviso, formato sin
  asignaciones), `ContextPackerZeroAllocTests.ApiSplitKeepsTheMapStableAndOnlyTheTurnVolatile` y la traducción
  del aviso en la prueba de motor. Manuales con la sección 15 y capturas `10` y `11`.

### Cambiado
- El bloque `## Resumen heredado de la sesión anterior` va ahora después del mapa y de *Otros archivos* (antes iba
  antes del mapa), para que el prefijo en caché no cambie. El contenido del paquete Pro es el mismo.
- Pestaña Claude: botón **✕ Quitar de recientes** en cada proyecto local reciente. Solo edita
  `workspace_state.json` (`WorkspaceStateManager.RemoveRecentProject`); nunca borra la carpeta ni sus archivos. Si
  era el último proyecto abierto, deja de reabrirse al iniciar y se descartan sus selecciones, mapa subido y resumen
  heredado. La carpeta abierta no se puede quitar mientras siga abierta.
- Mensaje «Aún no hay proyectos locales recientes» cuando la lista está vacía.
- Textos `CLAUDE_RECENT_REMOVE`, `CLAUDE_RECENT_REMOVE_OPEN` y `CLAUDE_NO_RECENT` en es_ES, en y fr.
- Pruebas: tres casos xUnit en `WorkspaceStateManagerTests` (no toca el disco, olvida el último proyecto, persiste
  tras guardar y cargar) y la traducción nueva en la prueba de motor de idiomas.

## [0.4.0] · 2026-12-23 · Tema Windows XP

### Añadido
- **Cuarto tema, «Windows XP»** (`xp`): el aspecto de MSN Messenger 7 con el estilo Luna. Fondo azul lavanda
  `#D6DFF7`, tarjetas blancas, bordes `#7F9DB9`, esquinas de 3 px como máximo (`WlmPalette.MaxCornerRadius`) y
  resaltado naranja al pasar el ratón. Se elige en el selector de tema, sin reiniciar, y convive con los tres
  anteriores. Recurso `assets/themes/theme_wlm_xp.tres`, texto `THEME_XP` y capturas `14` y `15`.

### Cambiado
- El tema claro se llama ahora «Claro (Aero)» en los tres idiomas. Su identificador sigue siendo `light`.

## [0.3.0] · 2026-12-23 · Interfaz de dos ventanas, como Messenger

### Cambiado
- **La ventana principal es ahora la lista de contactos** (estrecha y alta, 420×780): cabecera con avatar, estado y
  mensaje personal siempre visible, botones *Conectar directorio local* y *Conectar GitHub*, pestañas Contactos,
  Archivos y Claude, y los selectores de tema e idioma al pie.
- **La conversación vive en su propia ventana del sistema**, con su barra de acciones (copiar paquete, pegar y
  parchear, compilar, reiniciar chat), el hilo, la caja de petición y la barra del semáforo de tokens. Se abre al
  pulsar un contacto o cuando llega un mensaje; su título es «<contacto> - Conversación». Cerrarla solo la oculta.
- **El Zumbido sacude la ventana de conversación entera** (`NudgeAnimator.Nudge(Window, Control)`). Si la ventana
  está incrustada o el sistema no deja moverla (Wayland), se sacude el contenido como antes.
- El grupo **Contactos IA** se puede plegar.
- `project.godot`: `window/subwindows/embed_subwindows=false` y tamaño inicial 420×780.
- `--screenshot=<archivo>` guarda además la conversación en `<archivo>-chat.png`.
- Texto `CHAT_WINDOW_TITLE` en es_ES, en y fr. Capturas `12` y `13`; las capturas 01 a 11 son de la interfaz anterior.

### Sin verificar
- Probado en Linux (X11 bajo Xvfb). En Windows y macOS no se ha ejecutado; en plataformas sin ventanas secundarias
  (Android, fuera del alcance) Godot incrusta la conversación dentro de la ventana principal.

## [0.2.0] · 2026-12-23 · Auditoría de rendimiento, robustez y uso

Revisión completa del código en busca de errores silenciosos, cuellos de botella, basura para el recolector, fugas
de memoria y mejoras de uso. Comprobado en Linux con Godot 4.8 y .NET 10: 0 avisos, 207 casos xUnit y 10 GdUnit4 en
verde, y recorrido de la aplicación real (parche correcto, parche que no compila y respuesta cortada).

### Corregido (errores silenciosos)
- **Respuesta de Claude cortada:** un bloque `SEARCH/REPLACE` sin cerrar se aplicaba con lo que hubiera llegado.
  Ahora el archivo se marca con error («la respuesta está cortada») y no se escribe nada.
- **Archivos que no son UTF-8:** un archivo con bytes nulos o UTF-8 no válido se reescribía y quedaba dañado. Ahora
  se rechaza en la vista previa.
- **Reversión incompleta:** si al restaurar un archivo fallaba la escritura, se abandonaba el resto y se informaba
  de éxito. Ahora se intenta restaurar todos, con reintentos, se dice cuáles no se pudieron y se conservan sus `.bak`.
- **Excepción inesperada al escribir o al compilar:** dejaba archivos a medio parchear. Ahora siempre se revierte.
- **Compilación fallida sin segunda oportunidad:** tras revertir, la tarjeta quedaba inservible. Ahora **Aplicar
  todo** se vuelve a activar para reintentar (por ejemplo sin compilar, o tras arreglar el proyecto).
- **Procesos que dejan hijos vivos** (por ejemplo el servidor de compilación de `dotnet`): la app esperaba a que
  cerrasen la salida, hasta el tiempo máximo. Ahora espera como mucho 3 s tras terminar el proceso (medido: de 12,0 s
  a 3,0 s con un hijo que vive 12 s).
- **Envío por API cortado a los 100 s:** el `HttpClient` propio tenía el tiempo máximo por defecto. Ahora manda
  `timeout_seconds`, y un corte de red o un tiempo agotado se muestran como error de red y no como excepción.
- **Excepciones perdidas en la interfaz:** las operaciones asíncronas lanzadas desde botones no observaban sus
  errores. Ahora todas pasan por `Run(Task)`, que los muestra en el chat y los registra en la auditoría.
- **Carreras al cambiar de proyecto o de contacto:** un indexado lento podía pisar al proyecto recién abierto, y la
  respuesta de la API o el resultado de un parche podían acabar en el historial de otro contacto. Ahora cada
  operación lleva versión y el resultado se guarda en la conversación que lo originó; mientras hay una llamada a la
  API, un parche o una compilación no se puede cambiar de contacto ni de proyecto (aviso `MSG_BUSY_WAIT`).
- **Compilar y parchear a la vez** ya no es posible (competían por los mismos archivos).
- **Almacén de credenciales ilegible** (clave maestra perdida o archivo dañado): guardar una credencial nueva
  fallaba para siempre. Ahora `Set` empieza un almacén vacío; leer sigue sin devolver nunca datos manipulados.
- **Historial dañado:** un JSON corrupto se sobrescribía en el siguiente guardado. Ahora se conserva como
  `<archivo>.corrupt`.
- **Auditoría:** un fallo de disco al escribir el registro tumbaba la operación en curso; ahora se cuenta
  (`FailedWrites`) y se sigue. Escribir tras cerrar la app ya no lanza.
- **Filtro de archivos:** al borrar el filtro se restaura el plegado de carpetas anterior (detectado por la nueva
  prueba de motor).
- `1000k tokens` pasa a mostrarse como `1.0M`.

### Rendimiento, GC y memoria
- **Caché de firmas por archivo** en `ContextPackerZeroAlloc` (clave: tamaño y fecha de modificación). Cada clic
  en una casilla recalculaba el estimador y la huella del mapa leyendo y analizando todos los `.cs`. Medido con 300
  archivos (8,7 MB): de 317,7 ms y ~600 kB de asignaciones por clic a 9,1 ms y ~39 kB. Un archivo cambiado, o
  sustituido por un enlace simbólico hacia fuera del proyecto, se vuelve a validar y a leer.
- **Guardado diferido:** `workspace_state.json` se escribía entero en cada clic y el historial en cada mensaje, en
  el hilo de la interfaz. Ahora se agrupan (0,4 s) y el historial se escribe en segundo plano; al cerrar se vuelca.
- **Aplicar parches fuera del hilo de la interfaz** (lectura, copias `.bak` y escritura).
- **Hilo del chat acotado:** 120 nodos como máximo en todo momento (antes 200 y solo al recargar el historial); se
  liberan también las cabeceras de grupo huérfanas.
- **Fugas:** las tarjetas de parche retenían el contenido completo de todos los archivos (antes y después) mientras
  siguieran en el hilo; ahora lo sueltan al descartarse, deshacerse o salir del hilo. Las transacciones liberan sus
  copias al cerrarse. Las copias `.bak` abandonadas de más de 7 días se purgan al arrancar.
- **Menos basura por fotograma:** `AvatarView` y el semáforo reutilizan su `StyleBoxFlat`, y no se redibuja si el
  valor no cambia; el árbol de archivos no se reconstruye si el listado es idéntico y guarda en caché la selección.
- Salida de procesos capturada con un búfer acotado propio (`BoundedCapture`).

### Añadido (uso)
- **Filtro** de archivos por nombre o ruta, botón **Desmarcar todo** y botón **Actualizar** (F5) en la pestaña
  Archivos. Al reindexar se conservan las carpetas desplegadas.
- **Atajos de teclado:** Ctrl+O conectar carpeta, Ctrl+G GitHub, Ctrl+Mayús+C copiar paquete, Ctrl+Mayús+V pegar
  respuesta y parchear, Ctrl+B compilar, F5 actualizar, Ctrl+Intro enviar la petición desde el cuadro de texto
  (copia el paquete, o lo envía por API si el modo API está activo). En macOS, Cmd en lugar de Ctrl.
- **Guía de tres pasos** en las conversaciones vacías.
- El estimador de tokens se actualiza mientras se escribe la petición.
- Diálogo de GitHub: Intro en el campo del token lo guarda; no se pueden lanzar dos «Commit, push y PR» a la vez.
- Textos `MSG_BUSY_WAIT`, `FILES_REFRESH*`, `FILES_FILTER`, `FILES_CLEAR_SELECTION*` y `CHAT_EMPTY_HINT` en es_ES,
  en y fr.
- Pruebas: `RobustnessRegressionTests` (27 casos xUnit) y `UiBehaviourEngineTests` (4 casos GdUnit4).

### Sin verificar en esta entrega
- Windows (incluida la ruta DPAPI) y macOS: todo se ejecutó en Linux.
- Llamada real a `api.anthropic.com`: no había clave; el cambio de tiempo máximo se probó con el servidor falso.
- Android sigue fuera del alcance.

## [0.1.0] · 2026-12-18

Primera versión completa, entregada en cinco fases.

### Añadido

**Fase 1 · Base y utilidades**
- `ClaudeLiveMessenger.csproj` (Godot.NET.Sdk 4.8.0, `net10.0`, C# 14, `Nullable`, `TreatWarningsAsErrors`).
- `config/messenger_settings.json` y `config/system_prompts.json` (protocolo de diff, petición de resumen y tres
  contactos IA).
- Utilidades: `ProcessTreeManager`, `GitHubBridgeClient`, `LocalSecretStore`, `AuditLogger`, `PathGuard`,
  `JsonConfigLoader` (Source Generators), `FormatHelperZeroAlloc`, `PooledCharBuffer`.
- `.gitignore` estricto, `.editorconfig`, `.gitattributes`.

**Fase 2 · Núcleo**
- `ProjectIndexer`, `CSharpSignatureExtractor` (Mapa de Firmas sin Roslyn) y `ContextPackerZeroAlloc` (paquete,
  estimador de tokens y semáforo, filtro por carpetas, exportación de `project_map.md` con huella, resumen heredado).
- `PatchParser` (SEARCH/REPLACE, `DELETE:` y diff unificado) y `AtomicDiffPatcher` (vista previa, todo o nada,
  `.bak`, `dotnet build`, rollback y Deshacer).
- `DotnetBuildRunner`, `WorkspaceStateManager`, `GodotPaths`.

**Fase 3 · Interfaz**
- Lista de contactos, ventana de chat con avatares, historial JSON por contacto y proyecto, bloques de código con
  botón Copiar, tarjeta de parches rojo/verde, árbol de archivos con casillas, barra de herramientas táctil
  (44×44 px), Zumbido con sacudida y sonido sintetizado, textos en es_ES, en y fr.

**Fase 4 · Temas, idiomas, cuenta Claude y GitHub**
- `ThemeManager` con Claro, Oscuro y Noche OLED en caliente; `assets/themes/*.tres`.
- Selector de tema e idioma en la barra de estado; contactos IA traducibles.
- Pestaña Claude: plan, nota de sesión, accesos a claude.ai y Ajustes/uso, Proyectos de claude.ai vinculables a
  carpetas locales y proyectos recientes.
- `GitWorkflowService` y diálogo GitHub: token cifrado, revisión de cambios con higiene `.uid`, rama, commit, push y
  Pull Request.
- Pruebas de motor con GdUnit4, `export_presets.cfg` (Windows y Linux, con `config/*.json`) y `.runsettings`.

**Fase 5 · Documentación**
- `README.md`, `REQUIREMENTS.md`, `ARCHITECTURE.md`, `SECURITY_AUDIT.md`, este `CHANGELOG.md` y manuales de
  usuario en español, inglés y francés.
- Auditoría de token guardado/eliminado, `push` y Pull Request desde el diálogo de GitHub.

### Eliminado del alcance
- Android/tableta y uso de la API de Anthropic (decisiones del propietario del producto).

### Limitaciones conocidas
- Los mensajes de error por bloque del motor de parches (`AtomicDiffPatcher`) solo están en español.
- La protección de la clave maestra con DPAPI no se ha ejecutado en Windows en esta entrega (las pruebas se
  ejecutaron en Linux).
- Las pruebas de motor usan GdUnit4 5.1.0-rc7 (preliminar): es la primera versión que declara soporte para
  .NET 10 y Godot ≥ 4.7.

---

# Especificación del registro de auditoría

`AuditLogger` escribe un registro local en formato **JSON Lines** (un objeto JSON por línea, UTF-8, sin BOM).

| Aspecto | Valor |
|---|---|
| Archivo | `user://logs/audit.jsonl` |
| Rotación | Al superar `audit.max_file_bytes` (por defecto 5 MiB) se renombra a `audit.1.jsonl` (sustituye al anterior) y se empieza uno nuevo |
| Activación | `audit.enabled` en `messenger_settings.json` (por defecto `true`) |
| Concurrencia | Escrituras serializadas con `System.Threading.Lock`; cada línea se vuelca al disco al escribirse |
| Secretos | `target` y `details` pasan por `AuditLogger.Redact` (prefijos `ghp_`, `gho_`, `ghu_`, `ghs_`, `ghr_`, `github_pat_`, `sk-ant-` → `***`) |

## Campos

| Campo | Tipo | Obligatorio | Descripción |
|---|---|---|---|
| `ts` | cadena ISO 8601 (UTC) | sí | Momento del evento |
| `level` | `info` · `warning` · `error` | sí | Gravedad |
| `category` | ver tabla de categorías | sí | Área de la operación |
| `action` | cadena | sí | Operación concreta |
| `target` | cadena | sí | Ruta, rutas separadas por comas, repositorio o URL afectada |
| `outcome` | cadena | sí | Resultado (`ok`, `failed`, `rolled-back`, `rejected`, motivo de rechazo…) |
| `details` | cadena | no | Información adicional (líneas añadidas/eliminadas, resumen del error, huella…) |

## Categorías y acciones

| `category` | `action` | `outcome` posibles | `details` |
|---|---|---|---|
| `app` | `start` | `ok`, `defaults` (no había ajustes de usuario) | — |
| `app` | `exit` | `ok` | — |
| `context` | `open-project` | `ok` | número de archivos útiles |
| `context` | `copy-package` | `ok` | caracteres y número de archivos completos |
| `context` | `export-map` | `ok` | huella del mapa |
| `patch` | `write` | `ok` | `+añadidas -eliminadas` |
| `patch` | `build` | `ok`, `rolled-back` | resumen del error del compilador si hubo rollback |
| `patch` | `apply` | etapa del fallo: `Validation`, `StaleFile`, `Write`, `Build` | mensaje |
| `patch` | `undo` | `ok` | — |
| `security` | `path-rejected` | `Empty`, `InvalidCharacters`, `Rooted`, `OutsideRoot`, `SymlinkEscape` | — |
| `security` | `open-browser` | `rejected` | — |
| `security` | `token-saved`, `token-removed` | `ok` | — (el token nunca se registra) |
| `build` | `dotnet-build` | `ok`, `failed` | — |
| `git` | `switch`, `add`, `commit` | `ok`, `failed` | primera línea del error de git |
| `git` | `push` | `ok`, `failed` | — |
| `github` | `pull-request` | `ok` | URL del PR |
| `github` | `commit-push-pr` | `failed` | mensaje del error |
| `api` | `enable`, `disable` | `ok` | — |
| `api` | `cost-warning` | `dismissed` | — |
| `api` | `send` | `completed`, `truncated`, `refused`, `failed`, `missingkey`, `cancelled` | `in=… cw=… cr=… out=… usd=…` (tokens de entrada, escritura y lectura de caché, salida y coste estimado; `fallback` si hubo reintento). Nunca el contenido ni la clave |
| `security` | `api-key-saved`, `api-key-deleted` | `ok` | — (la clave nunca se registra) |

## Ejemplos

```json
{"ts":"2026-12-18T12:00:00.0000000+00:00","level":"info","category":"context","action":"copy-package","target":"/home/ana/juego","outcome":"ok","details":"34512 chars, 2 files"}
{"ts":"2026-12-18T12:03:10.1120000+00:00","level":"info","category":"patch","action":"write","target":"src/Calc.cs,src/Player.cs","outcome":"ok","details":"+4 -2"}
{"ts":"2026-12-18T12:03:12.9040000+00:00","level":"error","category":"patch","action":"build","target":"src/Calc.cs,src/Player.cs","outcome":"rolled-back","details":"src/Player.cs(9,45): error CS0103: The name 'Mathf' does not exist in the current context"}
{"ts":"2026-12-18T12:04:00.0000000+00:00","level":"warning","category":"security","action":"path-rejected","target":"../../etc/passwd","outcome":"OutsideRoot"}
{"ts":"2026-12-18T12:10:41.5000000+00:00","level":"info","category":"git","action":"push","target":"ana/juego:clm/20261218-1210","outcome":"ok"}
{"ts":"2026-12-18T12:10:43.0200000+00:00","level":"info","category":"github","action":"pull-request","target":"ana/juego#12","outcome":"ok","details":"https://github.com/ana/juego/pull/12"}
{"ts":"2026-12-18T15:20:09.4807433+00:00","level":"info","category":"api","action":"send","target":"claude-opus-5-5","outcome":"completed","details":"in=312 cw=11850 cr=0 out=420 usd=0.068898"}
```

Para consultarlo: `jq 'select(.category=="patch")' audit.jsonl` o cualquier herramienta que lea JSON Lines.
