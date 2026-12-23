# Especificación de requisitos · Claude Live Messenger 0.2.0

## 1. Alcance

Herramienta de escritorio (Windows y Linux) que prepara contexto mínimo de un proyecto para **Claude Pro en
claude.ai**, aplica de forma atómica los cambios que Claude devuelve y publica el resultado en GitHub.

**Fuera de alcance (decisiones del propietario del producto):**

- **Android / tableta.** Se retiró durante la Fase 1. La interfaz mantiene objetivos táctiles de 44×44 px, pero no
  hay preset de exportación Android ni se ha probado en tableta.
- **API de Anthropic como flujo principal.** El flujo por defecto es copiar/pegar con Claude Pro web para no pagar
  créditos de API. Desde la versión 0.2.0 existe un **modo API opcional** (RF-25 a RF-28), desactivado por defecto y
  con aviso de créditos de pago.
- **Inicio de sesión en Claude desde la app.** No existe una vía oficial: la sesión vive en el navegador.

Prioridades: **M** = obligatorio, **S** = conveniente.

## 2. Requisitos funcionales (RF)

| ID | Requisito | Prio. |
|---|---|---|
| RF-01 | Conectar una carpeta local, indexarla y filtrar ruido (`.godot/`, `.git/`, `bin/`, `obj/`, `.uid`, `.import`, binarios) según `messenger_settings.json`. | M |
| RF-02 | Árbol de archivos con dos columnas de casillas: *Enviar completo* (archivo entero en el paquete) y *Mapa* (carpetas incluidas en el mapa de firmas). | M |
| RF-03 | Generar el **Mapa de Firmas** de C# (tipos y miembros públicos/protegidos sin cuerpos ni comentarios). | M |
| RF-04 | Estimar tokens en tiempo real (`~chars/4`) con semáforo verde < 5k, ámbar < 25k y rojo ≥ 25k (umbrales configurables). | M |
| RF-05 | **Copiar paquete Claude Pro**: protocolo de diff + System Prompt del contacto + mapa (o referencia a él) + archivos marcados + resumen heredado + petición, al portapapeles. | M |
| RF-06 | Abrir claude.ai al copiar si `auto_open_browser` está activo: la URL del Proyecto vinculado a la carpeta; si no hay, `claude_project_url`; si está vacía, `claude_web_url`. Solo URLs `https://claude.ai`. | M |
| RF-07 | **Pegar respuesta y parchear**: extraer bloques `FILE:` + `SEARCH/REPLACE`, `DELETE:` y diff unificado del portapapeles. | M |
| RF-08 | Vista previa interactiva rojo/verde por archivo con estadísticas `+añadidas -eliminadas`. | M |
| RF-09 | Aplicación **todo o nada** con copias `.bak`; `dotnet build` opcional tras aplicar; **rollback** automático si falla, mostrando el error del compilador. | M |
| RF-10 | **Deshacer** el último parche aplicado. | M |
| RF-11 | Compilar el proyecto conectado con `dotnet build` desde la barra de herramientas. | M |
| RF-12 | Tres contactos IA (Arquitecto, Revisor Zero-GC, Pruebas) con System Prompt propio en `system_prompts.json`. | M |
| RF-13 | Historial de chat persistente en JSON por contacto y por proyecto. | M |
| RF-14 | Bloques de código con botón **Copiar**. | M |
| RF-15 | **Zumbido**: sacudida de la ventana y sonido al pulsarlo, al terminar una compilación o al aplicar un parche (configurable). | M |
| RF-16 | **Reiniciar chat (heredar resumen)**: pedir a Claude un resumen, pegarlo y enviarlo en el primer paquete del chat nuevo. | M |
| RF-17 | **Exportar mapa** (`project_map.md`) para el conocimiento de un Proyecto de claude.ai, con huella que avisa cuando cambian las firmas públicas. | S |
| RF-18 | Pestaña **Claude**: plan configurado, nota de sesión, botones a claude.ai y Ajustes/uso, lista de Proyectos de claude.ai vinculables a carpetas y proyectos locales recientes. | S |
| RF-19 | **Conectar GitHub**: guardar PAT cifrado, detectar repositorio y rama, listar cambios con higiene `.uid`, crear rama, commit, push y abrir Pull Request (opcionalmente borrador). | M |
| RF-20 | Excluir `.uid` huérfanos y desmarcar por defecto los archivos no relevantes antes del commit. | M |
| RF-21 | Cuatro temas intercambiables en caliente: Claro Aero (`#F4F7FA`/`#FFFFFF`/`#1E293B`), Oscuro (`#16181D`/`#1E222A`, cian), Noche OLED (`#000000`/`#1A1A1A`, ámbar) y Windows XP, estilo Luna de MSN Messenger 7 (`#D6DFF7`/`#FFFFFF`, bordes `#7F9DB9`, esquinas de 3 px). | M |
| RF-22 | Tres idiomas en caliente (es_ES, en, fr) desde `localization/translations.csv`. | M |
| RF-23 | Restaurar al iniciar: último proyecto, archivos marcados, carpetas del mapa, contacto activo, tema, idioma, estado y opciones. | M |
| RF-24 | Registro de auditoría local de parches, compilaciones, Git, GitHub, contexto y eventos de seguridad. | M |
| RF-25 | **Modo API opcional**, desactivado por defecto: con él activo, **Enviar por API** manda el paquete a la API de Anthropic y la respuesta entra en el chat y en el flujo de parches igual que una respuesta pegada. | S |
| RF-26 | **Aviso de créditos de pago** al activar el modo API y al enviar por la API, con **OK**, **OK y no volver a mostrar** y **Cancelar**; la opción de no volver a mostrarlo se puede revertir. | M |
| RF-27 | **Caché de prompts**: instrucciones y Mapa de Firmas en un prefijo estable con `cache_control`; cada turno solo envía archivos marcados y petición. | S |
| RF-28 | **Contador de coste** por mensaje y por sesión (tokens de entrada, de caché y de salida y USD estimados con precios configurables). | S |

## 3. Requisitos no funcionales (RNF)

### Rendimiento y Zero-GC

| ID | Requisito |
|---|---|
| RNF-01 | Rutas calientes (formateo de contadores, extracción de firmas, medición del paquete) sin asignaciones en el heap tras el calentamiento, verificado con `GC.GetAllocatedBytesForCurrentThread()`. |
| RNF-02 | Uso de `ReadOnlySpan<char>`, `ArrayPool<char>.Shared`, `SearchValues<T>` e `ISpanFormattable.TryFormat`. |
| RNF-03 | Sincronización con `System.Threading.Lock` en lectura de archivos, compilación, red y auditoría. |
| RNF-04 | UI en `low_processor_mode`: solo redibuja cuando algo cambia. |
| RNF-05 | Ahorro de tokens del 85–90 % frente a enviar el proyecto completo en proyectos C# típicos (medido: ~90 % en el propio repositorio). |

### Seguridad (Zero-Trust local)

| ID | Requisito |
|---|---|
| RNF-10 | Toda ruta leída o escrita se valida con `Path.GetFullPath` dentro de la raíz del proyecto, rechazando rutas absolutas, caracteres inválidos y escapes por enlaces simbólicos. |
| RNF-11 | Procesos solo con `UseShellExecute = false` y `ArgumentList`, con lista blanca de ejecutables (`git`, `dotnet`). |
| RNF-12 | Credenciales solo en `user://credentials.secret.json`, cifradas con AES-256-GCM; nunca en archivos versionables. |
| RNF-13 | `.gitignore` estricto para secretos, claves, copias `.bak`, temporales y registros. |
| RNF-14 | El PAT nunca aparece en argumentos de procesos, en `.git/config` ni en el registro de auditoría. |
| RNF-15 | La clave de la API de Anthropic solo se guarda cifrada en `LocalSecretStore`, solo viaja por HTTPS y nunca aparece en ajustes, registros ni mensajes de error. |

### Compatibilidad y calidad

| ID | Requisito |
|---|---|
| RNF-20 | Godot 4.8 .NET (`Godot.NET.Sdk/4.8.0`), `net10.0`, C# 14, `Nullable` y `TreatWarningsAsErrors`. |
| RNF-21 | Windows 10/11 y Linux x86_64 con ratón; controles de al menos 44×44 px. |
| RNF-22 | La app funciona sin Git y sin GitHub (solo flujo local); avisa si faltan `dotnet` o `git`. |
| RNF-23 | Pruebas automáticas: xUnit v3 para la lógica pura y GdUnit4 para el motor. |
| RNF-24 | Sin arte, sonido ni marcas de terceros: todo se genera con nodos, colores y síntesis. |

## 4. Matriz de trazabilidad

| Requisito | Implementación | Verificación |
|---|---|---|
| RF-01 | `ProjectIndexer`, `PackerSettings` | `ProjectIndexerTests` |
| RF-02 | `FileTreeSelector` | Captura `02-archivos.png` |
| RF-03 | `CSharpSignatureExtractor` | `CSharpSignatureExtractorTests` |
| RF-04, RNF-05 | `ContextPackerZeroAlloc.Measure`, `FormatHelperZeroAlloc` | `ContextPackerZeroAllocTests`, `FormatHelperZeroAllocTests` |
| RF-05 | `ContextPackerZeroAlloc.Pack`, `system_prompts.json` | `ContextPackerZeroAllocTests` |
| RF-06 | `MessengerController.OpenClaudeWeb`, `WorkspaceStateManager.IsClaudeUrl` | `WorkspaceStateManagerTests` (URLs válidas/ inválidas) |
| RF-07 | `PatchParser` | `PatchParserTests` |
| RF-08 | `DiffCardController` | Capturas `03` y `06` |
| RF-09, RF-10 | `AtomicDiffPatcher`, `PatchTransaction` | `AtomicDiffPatcherTests` (incluye `dotnet build` real con rollback) |
| RF-11 | `DotnetBuildRunner` | `DotnetBuildRunnerTests` |
| RF-12 | `system_prompts.json`, `ContactListView`, `ContactText` | GdUnit4 (escenas), captura `01` |
| RF-13 | `ChatHistoryStore` | `ChatHistoryStoreTests` |
| RF-14 | `MessageSegmenter`, `ChatWindowView` | `MessageSegmenterTests` |
| RF-15 | `NudgeAnimator` | Prueba manual (sonido y sacudida) |
| RF-16 | `ContextPackerZeroAlloc.BuildHandoffRequest`, `InheritedSummary` | `ContextPackerZeroAllocTests` |
| RF-17 | `ExportSignatureMap`, `ComputeMapFingerprint` | `ContextPackerZeroAllocTests` |
| RF-18 | `ClaudeAccountView`, `ClaudeProjectLink` | `WorkspaceStateManagerTests`, captura `07` |
| RF-19 | `GitHubDialog`, `GitWorkflowService`, `GitHubBridgeClient` | `GitWorkflowServiceTests` (repo real), `GitHubBridgeClientTests` (HTTP simulado), captura `08` |
| RF-20 | `GitWorkflowService.Review` | `GitWorkflowServiceTests` |
| RF-21 | `WlmPalette`, `WlmThemeFactory`, `ThemeManager` | GdUnit4 `ThemeAndLocaleEngineTests`, capturas `06`, `07`, `09` |
| RF-22 | `LocalizationManager`, `translations.csv` | GdUnit4 `Locale_switch_translates_keys_in_three_languages` |
| RF-23 | `WorkspaceStateManager` | `WorkspaceStateManagerTests` |
| RF-24 | `AuditLogger` | `AuditLoggerTests` |
| RF-25 | `AnthropicApiBridge`, `ChatWindowView`, `ClaudeAccountView`, `MessengerController.SendViaApiAsync` | `AnthropicApiBridgeTests` (HTTP simulado), prueba de extremo a extremo en Godot con servidor falso, captura `11` |
| RF-26 | `ApiCostWarningPolicy`, `MessengerController.ConfirmApiCost` | `ApiCostTests.CostWarningChoices`, GdUnit4 (traducciones), captura `10` |
| RF-27 | `ContextPackResult.StableContextChars`, `AnthropicApiBridge.BuildRequest` | `ContextPackerZeroAllocTests.ApiSplitKeepsTheMapStableAndOnlyTheTurnVolatile`, `AnthropicApiBridgeTests.RequestCachesTheSignatureMapAndSendsOnlyTheTurn` |
| RF-28 | `ApiCostCalculator`, `FormatHelperZeroAlloc.TryFormatUsd` | `ApiCostTests`, `AnthropicApiBridgeTests.FallbackIterationsAreBilledAtEachModelsPrice` |
| RNF-01/02 | Utilidades y núcleo | Pruebas de asignaciones en `FormatHelperZeroAllocTests`, `CSharpSignatureExtractorTests`, `ContextPackerZeroAllocTests` |
| RNF-03 | `AuditLogger`, `ProcessTreeManager`, `AtomicDiffPatcher`, `ChatHistoryStore` | Revisión de código |
| RNF-10 | `PathGuard` | `PathGuardTests`, `AtomicDiffPatcherTests` (traversal) |
| RNF-11 | `ProcessTreeManager` | `ProcessTreeManagerTests` |
| RNF-12/14 | `LocalSecretStore`, `GitHubBridgeClient.PushBranchAsync`, `AuditLogger.Redact` | `LocalSecretStoreTests`, `AuditLoggerTests` |
| RNF-15 | `LocalSecretStore`, `AnthropicApiBridge.IsAllowedBaseUrl` | `AnthropicApiBridgeTests` |
| RNF-13 | `.gitignore` | [SECURITY_AUDIT.md](SECURITY_AUDIT.md) §5 |
| RNF-20 | `ClaudeLiveMessenger.csproj` | Compilación limpia (0 avisos) |
| RNF-23 | `tests/` | 207 casos xUnit + 12 GdUnit4 |
