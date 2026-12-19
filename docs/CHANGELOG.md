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
