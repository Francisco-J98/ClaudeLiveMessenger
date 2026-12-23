# Auditoría de seguridad · Claude Live Messenger 0.1.0

**Fecha:** 2026-12-18 · **Ámbito:** código de `scripts/`, configuración, `.gitignore` y flujo con claude.ai/GitHub.
**Modelo de amenaza:** la respuesta pegada desde Claude, el contenido del portapapeles, los archivos del proyecto
y los ajustes JSON se consideran **no confiables** (Zero-Trust local). El sistema operativo y la cuenta del
usuario se consideran confiables.

## 1. Resumen de controles

| ID | Control | Amenaza | Implementación | Verificación |
|---|---|---|---|---|
| SEC-01 | Validación de rutas | Path traversal y sobrescritura fuera del proyecto | `PathGuard` | `PathGuardTests`, `AtomicDiffPatcherTests.PathTraversalIsBlockedAndAudited` |
| SEC-02 | Ejecución segura de procesos | Inyección de comandos | `ProcessTreeManager` | `ProcessTreeManagerTests` |
| SEC-03 | Credenciales cifradas | Fuga del PAT en repos o a otros usuarios | `LocalSecretStore` | `LocalSecretStoreTests` |
| SEC-04 | PAT fuera de argumentos y configuración de git | Fuga del PAT por `ps`, `.git/config` o registros | `GitHubBridgeClient.PushBranchAsync` | Revisión de código, `GitHubBridgeClientTests` |
| SEC-05 | Ocultación de secretos en auditoría | Fuga del PAT en `audit.jsonl` | `AuditLogger.Redact` | `AuditLoggerTests.RedactsKnownSecretFormats` |
| SEC-06 | `.gitignore` estricto | Commit accidental de secretos, copias y registros | `.gitignore` | §5 |
| SEC-07 | Parches todo o nada con detección de cambios externos | Estado corrupto o sobrescritura de ediciones del usuario | `AtomicDiffPatcher` | `AtomicDiffPatcherTests` |
| SEC-08 | Lista blanca de URLs al abrir el navegador | Apertura de URLs o rutas locales arbitrarias | `WorkspaceStateManager.IsClaudeUrl`, `GitHubDialog` | `WorkspaceStateManagerTests` |
| SEC-09 | Validación de nombres de rama y URLs de repositorio | Inyección de opciones en git y llamadas a hosts no esperados | `GitHubBridgeClient.IsValidBranchName`, `TryParseRepositoryUrl` | `GitHubBridgeClientTests` |
| SEC-10 | Límites de tamaño | Agotamiento de memoria | `max_file_bytes`, `MaxCapturedChars`, rotación de auditoría | `ProcessTreeManagerTests`, `AuditLoggerTests` |
| SEC-11 | Higiene de Git | PR con `.uid` huérfanos o archivos no relevantes | `GitWorkflowService.Review` | `GitWorkflowServiceTests` |
| SEC-12 | Modo API opcional y desactivado por defecto, con aviso de coste | Gasto de créditos de pago sin que el usuario lo sepa | `AnthropicApiSettings.Enabled = false`, `ApiCostWarningPolicy` | `AnthropicApiBridgeTests.ApiModeIsDisabledByDefault`, `ApiCostTests.CostWarningChoices` |
| SEC-13 | Clave API cifrada y solo hacia HTTPS | Fuga de la clave de Anthropic en archivos, registros o por HTTP | `LocalSecretStore` (`anthropic_api_key`), `AnthropicApiBridge.IsAllowedBaseUrl`, `AuditLogger.Redact` | `AnthropicApiBridgeTests` (`OnlyHttpsOrLoopbackEndpointsReceiveTheKey`, `InsecureEndpointNeverReceivesTheKey`, `MissingKeyNeverCallsTheApi`, `UnauthorizedIsAFailureWithoutLeakingTheKey`) |

## 2. Prevención de Path Traversal (SEC-01)

Toda ruta que llega de Claude (bloques `FILE:`/`DELETE:`/diff), del portapapeles o de la configuración pasa por
`PathGuard.TryResolve` antes de leer o escribir:

1. Rechaza rutas vacías y caracteres inválidos o `\0` (`InvalidCharacters`).
2. Rechaza rutas absolutas y con unidad (`/etc/x`, `C:\x`, `C:x`) (`Rooted`).
3. Combina con la raíz y normaliza con **`Path.GetFullPath`**; exige que el resultado quede dentro de la raíz con
   comparación por separador, de modo que `/proyecto-malo` no pasa por ser prefijo de `/proyecto` (`OutsideRoot`).
4. Recorre los componentes existentes y rechaza enlaces simbólicos o *junctions* que apunten fuera (`SymlinkEscape`).

Un rechazo bloquea el plan completo (no se escribe nada) y queda en auditoría como
`{"category":"security","action":"path-rejected",…}`.

## 3. Ejecución de procesos (SEC-02)

- `UseShellExecute = false` siempre y argumentos solo con **`ProcessStartInfo.ArgumentList`**: no existe
  concatenación de líneas de comandos en ningún punto del código.
- Lista blanca de ejecutables: `git` y `dotnet` (nombres simples resueltos por `PATH` o rutas absolutas cuyo nombre
  esté permitido). Cualquier otro ejecutable se rechaza antes de crear el proceso.
- Entorno endurecido: `GIT_TERMINAL_PROMPT=0` (git nunca pide credenciales de forma interactiva), `GIT_EDITOR=true`,
  `DOTNET_CLI_TELEMETRY_OPTOUT=1`, `DOTNET_NOLOGO=1`.
- Tiempo máximo y cancelación matan el **árbol completo** de procesos; la salida capturada se limita a 1 Mi
  caracteres por flujo.
- Las rutas de archivo se pasan a git después de `--` (`git add -- rutas`) para que ninguna se interprete como opción.
- `OS.ShellOpen` solo se usa con URLs HTTPS de `claude.ai`, `github.com` y la página fija de creación de tokens de
  GitHub, nunca con rutas ni con texto recibido de Claude.

## 4. Almacenamiento cifrado de credenciales (SEC-03, SEC-04, SEC-05)

| Aspecto | Detalle |
|---|---|
| Ubicación | `user://credentials.secret.json` y `user://master.key`, fuera de cualquier repositorio |
| Cifrado | AES-256-GCM, nonce aleatorio de 12 bytes por escritura, etiqueta de 16 bytes, datos asociados `CLM-CREDENTIALS-V1`, byte de versión de formato |
| Clave maestra en Windows | 32 bytes aleatorios protegidos con **DPAPI** (`DataProtectionScope.CurrentUser`, con entropía propia) |
| Clave maestra en Linux | 32 bytes aleatorios en un archivo creado con permisos **0600** (como `~/.ssh`) |
| Escritura | Atómica (temporal y renombrado); en Unix el archivo nace ya con 0600 |
| Manipulación | Un archivo alterado falla la autenticación GCM y se trata como credencial ausente |
| Uso del PAT con la API | Cabecera `Authorization: Bearer` en `HttpClient` HTTPS (se rechaza `api_base_url` sin HTTPS) |
| Uso del PAT con `git push` | Variables de entorno `GIT_CONFIG_COUNT/KEY_0/VALUE_0` → `http.https://github.com/.extraheader` (git ≥ 2.31). No aparece en argumentos (visibles en `ps`), en la URL ni en `.git/config` |
| Registros | `AuditLogger.Redact` sustituye por `***` los valores con prefijos `ghp_`, `gho_`, `ghu_`, `ghs_`, `ghr_`, `github_pat_` y `sk-ant-` |
| Clave de la API de Anthropic | Solo si el usuario activa el modo API. Se guarda en el mismo almacén cifrado (`anthropic_api_key`), nunca en `messenger_settings.json`; el campo de la interfaz es secreto y se vacía al guardar; **Borrar clave** la elimina |
| Uso de la clave con la API | SDK oficial `Anthropic` 13.22.0 sobre HTTPS. `base_url` se fija en los ajustes (por defecto `https://api.anthropic.com`) y no se toma de variables de entorno; si no es HTTPS (salvo HTTP hacia loopback, para pruebas) la clave no se envía. La clave se pasa explícitamente al cliente, que así no busca otras credenciales del sistema |

**Permisos recomendados del PAT:** token *fine-grained* limitado a los repositorios necesarios, con *Contents* y
*Pull requests* en lectura y escritura, y con caducidad.

## 4 bis. Modo API de Anthropic (SEC-12, SEC-13)

- **Desactivado por defecto** (`anthropic_api.enabled: false`). Mientras lo esté, la app no crea peticiones a la API
  y el botón **Enviar por API** no se muestra.
- **Aviso de créditos de pago** al activarlo y en cada envío, con **OK**, **OK y no volver a mostrar** y
  **Cancelar**. «No volver a mostrar» se guarda en `cost_warning_dismissed` y se puede revertir desde la pestaña
  Claude. Cancelar no activa ni envía nada.
- **Qué sale del equipo:** lo mismo que en el flujo Pro (instrucciones del contacto, Mapa de Firmas, lista de
  archivos, archivos marcados y petición), ahora hacia `api.anthropic.com` en lugar del portapapeles. Nunca la clave
  de GitHub ni otras credenciales.
- **Coste visible:** cada respuesta muestra tokens y coste estimado (incluidos los reintentos de `refusal_fallback`,
  que se suman con el precio de su modelo). El registro de auditoría guarda modelo, tokens y coste, nunca el
  contenido ni la clave.
- **Respuestas de la API:** se tratan igual que una respuesta pegada: texto plano en la interfaz y parches solo tras
  la vista previa, con `PathGuard` y aplicación todo o nada.
- **Conversación en memoria:** los turnos API no se escriben en disco (el historial visible ya se guardaba antes);
  se descartan al cerrar la app o con **Reiniciar chat**.

## 5. Reglas de `.gitignore` (SEC-06)

| Grupo | Patrones | Motivo |
|---|---|---|
| Secretos | `*.secret.json`, `credentials*.json`, `*.key`, `*.pem`, `*.pfx`, `.env`, `.env.*` | Ninguna credencial puede acabar versionada aunque se copie por error dentro del proyecto |
| Parcheador | `*.bak`, `*.clmtmp`, `*.orig`, `*.rej` | Copias de seguridad y temporales de aplicación atómica |
| Registros | `audit*.jsonl`, `logs/` | El registro de auditoría contiene rutas locales |
| Godot | `.godot/`, `.import/` | Caché del editor |
| .NET | `bin/`, `obj/`, `TestResults/`, `*.binlog`, `.vs/`, `.idea/`, `.vscode/`, `*.user`, `*.suo` | Artefactos de compilación e IDE |
| Exportaciones | `/export/`, `/builds/`, `*.pck`, `*.exe`, `*.x86_64` | Binarios |
| Pruebas de motor | `gdunit4_testadapter*/` | Carpeta temporal del adaptador de GdUnit4 |

Los `.uid` **sí** se versionan (Godot 4.4+ los usa como referencias estables). Los huérfanos se filtran en la app
antes de cada commit (SEC-11).

## 6. Integridad de los parches (SEC-07)

- La vista previa se calcula sin tocar el disco; cualquier bloque inválido invalida el plan completo.
- Antes de escribir se comprueba que cada archivo sigue igual que cuando se generó la vista previa (`StaleFile`).
- Se crean copias `.bak` de todos los archivos afectados y se escribe; si una escritura o la compilación falla, se
  restauran **todos** y se borran los creados.
- `Deshacer` solo restaura si los archivos no se han modificado después del parche; si cambiaron, avisa y no toca nada.
- Un bloque `SEARCH/REPLACE` sin cerrar (respuesta cortada) invalida el archivo: nunca se aplica un cambio a medias.
- Solo se parchean archivos de texto UTF-8 válido y sin bytes nulos; los demás se rechazan en la vista previa.
- Cualquier excepción al escribir o al compilar dispara la reversión. La reversión intenta restaurar **todos** los
  archivos aunque alguno falle, informa de los que no pudo restaurar y conserva sus `.bak`.
- La caché de firmas guarda la ruta ya validada y con ella solo consulta tamaño y fecha; si el archivo cambió, la
  ruta vuelve a pasar por `PathGuard` antes de leer el contenido (prueba
  `CachedFileReplacedBySymlinkOutsideTheProjectIsNotRead`).
- Un almacén de credenciales ilegible nunca devuelve datos: leer falla, y guardar una credencial nueva lo sustituye
  por uno vacío con clave maestra nueva.

## 7. Riesgos residuales y limitaciones

| Riesgo | Valoración | Mitigación / nota |
|---|---|---|
| Malware ejecutándose con tu usuario puede leer `master.key` (Linux) o desproteger DPAPI (Windows) | Aceptado | Fuera del modelo de amenaza; lo mismo ocurre con `~/.ssh` y con los gestores de credenciales de git |
| `dotnet build` ejecuta código de MSBuild del proyecto (targets, generadores) | Aceptado | Compila solo proyectos que tú conectas; revisa en la vista previa los cambios a `.csproj`/`.targets` antes de aplicarlos |
| El portapapeles es visible para otras aplicaciones | Aceptado | El paquete no contiene credenciales; no copies secretos en los archivos marcados |
| La ruta de DPAPI no se ha ejecutado en Windows dentro de esta entrega | Abierto | El código está protegido con `OperatingSystem.IsWindows()` y compila sin avisos de plataforma (CA1416); las pruebas automáticas se ejecutaron en Linux. Verificar en Windows antes de distribuir |
| Paquetes GdUnit4 en versión preliminar (5.1.0-rc7) | Bajo | Solo se compilan en `Debug`; no llegan a `ExportRelease` (comprobado con `--export-pack`) |
| El texto de Claude se muestra en la UI | Bajo | Se muestra como texto plano (sin BBCode ni HTML); nunca se ejecuta |
| El contador de coste es una estimación | Bajo | Usa los precios de `anthropic_api.prices`; si un modelo no tiene precio muestra «precio desconocido». La factura real está en la consola de Anthropic |
| La llamada real a `api.anthropic.com` no se ejecutó en esta entrega (no había clave) | Abierto | Petición, respuesta, rechazos, errores y coste se verificaron con un servidor HTTP falso (xUnit y la app real en Godot). Verificar con una clave propia antes de depender del modo API |

## 8. Lista de comprobación para revisiones futuras

- [ ] Ninguna llamada nueva a `Process.Start` fuera de `ProcessTreeManager`.
- [ ] Ninguna ruta nueva de lectura/escritura que no pase por `PathGuard`.
- [ ] Ningún `OS.ShellOpen` con datos sin validar.
- [ ] Ningún secreto nuevo fuera de `LocalSecretStore`; nuevos prefijos añadidos a `AuditLogger.SecretPrefixes`.
- [ ] Ninguna llamada a la API de Anthropic fuera de `AnthropicApiBridge`, ni sin pasar por el aviso de créditos y el ajuste `enabled`.
- [ ] `dotnet build` con `TreatWarningsAsErrors` y pruebas xUnit + GdUnit4 en verde.
