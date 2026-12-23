# Arquitectura · Claude Live Messenger

## 1. Vista general por capas

El código se divide en cuatro capas. Las dos inferiores **no dependen de Godot**, así que se compilan igual dentro
del juego y en el proyecto de pruebas xUnit (que enlaza sus fuentes).

```mermaid
flowchart TB
    subgraph UI["scripts/ui · Godot (Control)"]
        MC["MessengerController<br/>raíz de composición"]
        CLV["ContactListView"]
        CWV["ChatWindowView"]
        FTS["FileTreeSelector"]
        DCC["DiffCardController"]
        CAV["ClaudeAccountView"]
        GHD["GitHubDialog"]
        NA["NudgeAnimator"]
        TF["WlmPalette · WlmThemeFactory · AvatarView · ContactText"]
    end
    subgraph GD["scripts/godot · adaptadores"]
        GP["GodotPaths<br/>user:// y res://"]
        MCP["MessengerConfigProvider"]
    end
    subgraph CORE["scripts/core · lógica de dominio"]
        PI["ProjectIndexer"]
        CSE["CSharpSignatureExtractor"]
        CP["ContextPackerZeroAlloc"]
        PP["PatchParser"]
        ADP["AtomicDiffPatcher"]
        DBR["DotnetBuildRunner"]
        GWS["GitWorkflowService"]
        WSM["WorkspaceStateManager"]
        CHS["ChatHistoryStore · MessageSegmenter"]
        TM["ThemeManager · LocalizationManager (Godot)"]
    end
    subgraph UT["scripts/utilities · base sin Godot"]
        PTM["ProcessTreeManager"]
        GHB["GitHubBridgeClient"]
        LSS["LocalSecretStore"]
        AL["AuditLogger"]
        PG["PathGuard"]
        JCL["JsonConfigLoader + MessengerJsonContext"]
        FH["FormatHelperZeroAlloc · PooledCharBuffer"]
    end

    UI --> GD
    UI --> CORE
    GD --> UT
    CORE --> UT
```

`ThemeManager` y `LocalizationManager` están en `core/` porque así lo fija la estructura del proyecto, pero usan la
API de Godot y por eso se excluyen del proyecto xUnit; se prueban con GdUnit4.

## 2. Flujo de datos principal

```mermaid
sequenceDiagram
    actor U as Usuario
    participant UI as CLM (UI)
    participant IX as ProjectIndexer
    participant CP as ContextPackerZeroAlloc
    participant CB as Portapapeles
    participant BR as claude.ai (navegador)
    participant PP as PatchParser
    participant AP as AtomicDiffPatcher
    participant DB as dotnet build

    U->>UI: Conectar directorio local
    UI->>IX: Index(raíz, PackerSettings)
    IX-->>UI: ProjectIndex (archivos útiles / ignorados)
    U->>UI: marca archivos y escribe la petición
    UI->>CP: Measure() en cada cambio (semáforo)
    U->>UI: Copiar paquete Claude Pro
    UI->>CP: Pack(índice, petición)
    CP-->>CB: protocolo + prompt + mapa + archivos + petición
    UI->>BR: OS.ShellOpen(URL del Proyecto o claude_web_url)
    U->>BR: Ctrl+V y enviar
    BR-->>U: bloques FILE / SEARCH / REPLACE
    U->>CB: copia la respuesta
    U->>UI: Pegar respuesta y parchear
    UI->>PP: Parse(texto)
    UI->>AP: Plan(raíz, parches)
    AP-->>UI: vista previa rojo/verde
    U->>UI: Aplicar todo
    UI->>AP: ApplyAsync(plan, compilar=true)
    AP->>AP: PathGuard + .bak + escritura
    AP->>DB: dotnet build
    alt compila
        DB-->>AP: OK
        AP-->>UI: PatchTransaction (Deshacer disponible) + Zumbido
    else falla
        DB-->>AP: errores
        AP->>AP: restaura los .bak
        AP-->>UI: rollback + error exacto del compilador
    end
```

### 2 bis. Modo API opcional (desactivado por defecto)

```mermaid
sequenceDiagram
    actor U as Usuario
    participant UI as CLM (UI)
    participant CP as ContextPackerZeroAlloc
    participant AB as AnthropicApiBridge
    participant SS as LocalSecretStore
    participant API as api.anthropic.com

    U->>UI: Enviar por API
    UI->>U: aviso de créditos (OK / OK y no volver a mostrar / Cancelar)
    U->>UI: OK
    UI->>CP: Pack(MapMode = Inline, StableFileList = true)
    CP-->>UI: texto + InstructionsChars + StableContextChars
    UI->>AB: SendAsync(conversación, turno)
    AB->>SS: TryGet(anthropic_api_key)
    AB->>API: POST /v1/messages (system[0] instrucciones, system[1] mapa con cache_control, mensajes)
    API-->>AB: respuesta + usage (escritura/lectura de caché, iteraciones)
    AB-->>UI: ApiReply (texto, estado, ApiCostEstimate)
    UI->>UI: mismo camino que «Pegar respuesta y parchear» + línea de coste + Zumbido
```

- La conversación API (`ApiConversation`) vive en memoria por contacto y proyecto y es *append-only*: los bloques de
  la respuesta (incluido el razonamiento) se devuelven tal cual en el siguiente turno. Si cambian el modelo, las
  instrucciones o el mapa, o se llega a `max_conversation_turns`, empieza otra.
- El coste se calcula con `usage.iterations` cuando existe (un reintento de `refusal_fallback` se cobra con el
  precio de su modelo) y si no con `usage`.

## 3. Flujo de GitHub

```mermaid
sequenceDiagram
    actor U as Usuario
    participant D as GitHubDialog
    participant S as LocalSecretStore
    participant G as GitWorkflowService
    participant P as ProcessTreeManager (git)
    participant H as GitHubBridgeClient
    participant API as api.github.com

    U->>D: Conectar GitHub
    D->>S: TryGet(github_pat)
    D->>H: GetAuthenticatedUserAsync / GetRepositoryAsync
    H->>API: GET /user, GET /repos/{owner}/{repo}
    D->>G: GetStatus (git status --porcelain=v1 -z)
    G-->>D: Review: relevantes · .uid acompañantes · .uid huérfanos (excluidos) · otros (sin marcar)
    U->>D: Commit, push y abrir PR
    D->>G: switch -c rama · add -- rutas · commit -m
    G->>P: ArgumentList, UseShellExecute=false
    D->>H: PushBranchAsync (PAT por GIT_CONFIG_* en el entorno)
    H->>P: git push origin rama
    D->>H: CreatePullRequestAsync
    H->>API: POST /repos/{owner}/{repo}/pulls
    API-->>D: html_url → se abre en el navegador
```

## 4. Formato del paquete para Claude

```text
# Contexto: <proyecto>
## Instrucciones                     ← diff_protocol + system_prompt del contacto (system_prompts.json)
## Mapa de firmas                    ← el mapa, o la referencia a project_map.md si ya está en el Proyecto
## Otros archivos                    ← rutas sin contenido, si list_other_files
## Resumen heredado de la sesión anterior   ← solo tras "Reiniciar chat"
## Archivos completos                ← solo los marcados en "Enviar completo" (### ruta + bloque de código)
## Petición
```

Claude responde con:

```text
FILE: src/Player.cs
<<<<<<< SEARCH
    public void Damage(int amount) { _hp -= amount; }
=======
    public void Damage(int amount) { _hp = System.Math.Max(0, _hp - amount); }
>>>>>>> REPLACE
DELETE: src/Obsoleto.cs
```

`PatchParser` también acepta diff unificado (`--- a/` / `+++ b/` / `@@`).

En modo API el mismo texto se divide en tres partes: `# Contexto` + `## Instrucciones` (`system[0]`), `## Mapa de
firmas` + `## Otros archivos` (`system[1]`, en la caché de prompts) y el resto (`## Resumen heredado`, `## Archivos
completos`, `## Petición`) como mensaje del turno. Por eso el resumen heredado va después del mapa: así el prefijo
en caché no cambia entre peticiones.

## 5. Persistencia

| Archivo (en `user://`) | Contenido | Escritor |
|---|---|---|
| `messenger_settings.json` | Ajustes del usuario (si no existe, se usa `res://config/`) | `MessengerConfigProvider` |
| `workspace_state.json` | Último proyecto, archivos marcados, carpetas del mapa, contacto, tema, idioma, estado, Proyectos de claude.ai, recientes | `WorkspaceStateManager` |
| `history/<contacto>--<hash>.json` | Historial por contacto y proyecto | `ChatHistoryStore` |
| `credentials.secret.json` + `master.key` | PAT y clave de la API de Anthropic cifrados, y clave maestra | `LocalSecretStore` |
| `logs/audit.jsonl` (+ `audit.1.jsonl`) | Registro de auditoría | `AuditLogger` |

`user://` es `%APPDATA%\Godot\app_userdata\Claude Live Messenger\` en Windows y
`~/.local/share/godot/app_userdata/Claude Live Messenger/` en Linux. Todas las escrituras JSON son atómicas
(archivo temporal y renombrado) mediante `JsonConfigLoader.SaveFileAtomic`.

El estado del espacio de trabajo se guarda agrupado (0,4 s después del último cambio) y el historial se escribe en
segundo plano con el mismo retardo; al cerrar la aplicación ambos se vuelcan de inmediato (`SaveStateNow`,
`ChatHistoryStore.Flush`). Un historial ilegible se conserva como `<archivo>.corrupt` y un almacén de credenciales
ilegible se sustituye por uno vacío al guardar una credencial nueva. Las copias `.bak` de parches que quedaron sin
cerrar se purgan al arrancar pasados 7 días (`AtomicDiffPatcher.PurgeStaleBackups`).

## 6. Decisiones de diseño

| # | Decisión | Motivo | Alternativa descartada |
|---|---|---|---|
| D1 | Copiar/pegar con Claude Pro web como flujo por defecto; la API solo como opción desactivada | Petición del propietario: usar la suscripción y no pagar créditos salvo que se elija | Solo API, o API activada por defecto |
| D14 | SDK oficial `Anthropic` (13.22.0) para el modo API | Tipos y errores mantenidos por Anthropic; nada de llamadas HTTP escritas a mano | `HttpClient` con JSON propio |
| D15 | Mapa en `system` con `cache_control` y caché automática del historial | El mapa se paga entero una vez y luego al 5 % mientras la caché siga viva | Reenviar el mapa sin caché en cada mensaje |
| D16 | `claude-opus-5-5` por defecto, `claude-sonnet-5-5` para el contacto de pruebas, esfuerzo `medium` | Equilibrio calidad/coste; todo configurable en `api_model` y `anthropic_api` | Fijar el modelo en código |
| D2 | Extractor de firmas propio sobre `ReadOnlySpan<char>` | Cero dependencias, sin asignaciones tras el calentamiento y basta para firmas | Roslyn (`Microsoft.CodeAnalysis.CSharp`): ~10 MB y asignaciones por árbol sintáctico |
| D3 | Protocolo SEARCH/REPLACE como formato principal | Claude lo produce de forma fiable; no depende de números de línea | Solo diff unificado (frágil con números de línea) |
| D4 | Aplicación todo o nada con `.bak` en disco y comprobación de archivos obsoletos | Un parche multiarchivo a medias deja el proyecto sin compilar | Escritura archivo por archivo |
| D5 | Mapa como conocimiento del Proyecto de claude.ai con huella FNV-1a | Se sube una vez; la huella solo cambia si cambian firmas públicas | Enviar el mapa en cada mensaje |
| D6 | Archivos marcados sin quitar comentarios (solo espacios finales) | Los SEARCH deben coincidir con el disco | Minificar (rompe la coincidencia) |
| D7 | UI construida en C# dentro de `_Ready`, escenas `.tscn` mínimas | Árbol de nodos tipado y comprobado por el compilador | Escenas grandes editadas a mano |
| D8 | Temas generados por código (`WlmThemeFactory`) y exportados a `.tres` | Una sola fuente de verdad; los `.tres` siguen siendo editables | Tres `.tres` mantenidos a mano |
| D9 | Claves de traducción como texto de los controles | Godot retraduce solo al cambiar el idioma | Reasignar textos a mano |
| D10 | PAT por variables `GIT_CONFIG_COUNT/KEY/VALUE` | No aparece en `ps`, en argumentos ni en `.git/config` | URL con token o *credential helper* |
| D11 | xUnit v3 para la lógica y GdUnit4 solo para el motor | xUnit mide asignaciones de forma fiable y no necesita Godot | Todo en GdUnit4 |
| D12 | Pruebas GdUnit4 compiladas solo en `Debug` | Ni el código de prueba ni sus paquetes llegan a `ExportRelease` | Proyecto de pruebas separado (soportado solo desde 5.1.0-rc7) |
| D17 | Caché de firmas por archivo (tamaño + fecha de modificación) en `ContextPackerZeroAlloc` | El estimador y la huella del mapa se recalculan en cada clic; con 300 archivos pasa de 318 ms a 9 ms | Recalcular siempre, o vigilar el disco con `FileSystemWatcher` |
| D18 | Guardado agrupado del estado y escritura del historial en segundo plano | Ni un clic ni un mensaje deben esperar al disco | Escribir en el hilo de la interfaz en cada cambio |
| D19 | Tras terminar un proceso se espera su salida 3 s como máximo | Un proceso nieto que hereda la tubería (servidor de compilación) no debe colgar la app | Esperar al cierre de la tubería |
| D20 | Dos ventanas del sistema: la lista de contactos es la ventana raíz y la conversación es un nodo `Window` no incrustado, hijo de `MessengerController` | Es la esencia de Messenger; un solo controlador y un solo `ChatWindowView` que cambia de contacto mantienen el estado simple | Una ventana por contacto (varios hilos y tarjetas vivos a la vez) o una sola ventana partida |
| D13 | Sonido del Zumbido sintetizado (`AudioStreamWav`) y avatares dibujados | Sin recursos de terceros | Archivos de audio o imagen |

## 7. Concurrencia

- Las operaciones largas (indexar y medir con `Task.Run`; parches, compilación, Git y red con `async`/`await`) no
  bloquean la interfaz; las continuaciones vuelven al hilo principal mediante el contexto de sincronización de Godot.
- Cada servicio con estado compartido usa su propio `System.Threading.Lock` (`AuditLogger`, `LocalSecretStore`,
  `ProcessTreeManager`, `AtomicDiffPatcher`, `ContextPackerZeroAlloc`, `ChatHistoryStore`, `WorkspaceStateManager`).
- `ProcessTreeManager` aplica tiempo máximo y cancelación matando el árbol completo de procesos, y limita la salida
  capturada.
- Las operaciones lanzadas desde la interfaz pasan por `Run(Task)`, que muestra y audita cualquier excepción. Abrir
  un proyecto y calcular el estado del mapa llevan un contador de versión: si llega un resultado antiguo, se descarta.
- Mientras hay una llamada a la API, un parche o una compilación en curso (`IsConversationLocked`) no se cambia de
  contacto ni de proyecto, y cada entrada del chat se guarda en la conversación que la originó.
- Compilar y aplicar parches se excluyen entre sí; el parche se aplica en `Task.Run`.
