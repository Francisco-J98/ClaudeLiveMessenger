# Claude Live Messenger: plan de construcción

Godot 4.8 (.NET) · `Godot.NET.Sdk/4.8.0` · .NET 10 (`net10.0`) · C# 14 · Desktop Windows/Linux.

## Árbol objetivo

```
ClaudeLiveMessenger/
├── project.godot                         [F1]
├── ClaudeLiveMessenger.csproj            [F1]
├── .gitignore · .gitattributes · .editorconfig   [F1]
├── config/
│   ├── messenger_settings.json           [F1]
│   └── system_prompts.json               [F1]
├── scripts/
│   ├── utilities/
│   │   ├── ProcessTreeManager.cs         [F1]
│   │   ├── GitHubBridgeClient.cs         [F1]
│   │   ├── FormatHelperZeroAlloc.cs      [F1]
│   │   ├── JsonConfigLoader.cs           [F1]
│   │   ├── MessengerConfigModels.cs      [F1]  (modelos + contexto System.Text.Json generado)
│   │   ├── LocalSecretStore.cs           [F1]
│   │   ├── AuditLogger.cs                [F1]
│   │   ├── PathGuard.cs                  [F1]  (anti Path Traversal, reutilizado por el parcheador)
│   │   └── PooledCharBuffer.cs           [F2]  (búfer reutilizable de ArrayPool)
│   ├── godot/                                  (único código que depende del motor fuera de la UI)
│   │   ├── GodotPaths.cs                 [F2]  (res:// y user:// → rutas absolutas)
│   │   └── MessengerConfigProvider.cs    [F2]  (ajustes de user:// con respaldo en res://config)
│   ├── core/
│   │   ├── ProjectIndexer.cs             [F2]
│   │   ├── CSharpSignatureExtractor.cs   [F2]  (Mapa de Firmas sin Roslyn, Zero-GC)
│   │   ├── ContextPackerZeroAlloc.cs     [F2]  (paquete, filtro por carpeta, mapa para Proyecto, resumen heredado)
│   │   ├── PatchModels.cs · PatchParser.cs [F2] (SEARCH/REPLACE, DELETE y unified diff)
│   │   ├── AtomicDiffPatcher.cs          [F2]  (vista previa, Todo o Nada, rollback, Deshacer)
│   │   ├── DotnetBuildRunner.cs          [F2]
│   │   ├── WorkspaceStateManager.cs      [F2]
│   │   ├── ChatHistoryStore.cs           [F3]
│   │   ├── ThemeManager.cs               [F4]
│   │   ├── LocalizationManager.cs        [F4]
│   │   └── GitWorkflowService.cs         [F4]  (higiene .uid, commit, push, PR)
│   └── ui/
│       ├── MessengerController.cs        [F3]  (raíz de composición y flujo completo)
│       ├── ContactListView.cs · ChatWindowView.cs · FileTreeSelector.cs [F3]
│       ├── DiffCardController.cs         [F3]
│       ├── NudgeAnimator.cs              [F3]  (sacudida + sonido sintetizado, sin archivos de audio)
│       ├── AvatarView.cs                 [F3]  (avatares dibujados con nodos y colores)
│       ├── ClaudeAccountView.cs          [F4]  (pestaña Claude: plan, sesión, Proyectos activos)
│       ├── GitHubDialog.cs               [F4]  (token cifrado, cambios con higiene .uid, commit/push/PR)
│       ├── ContactText.cs                [F4]  (nombres de contactos traducibles)
│       └── WlmPalette.cs · WlmThemeFactory.cs [F3→F4] (paletas Claro/Oscuro/Noche OLED)
├── scenes/
│   ├── MainShell.tscn                    [F3]
│   ├── ContactListView.tscn              [F3]
│   ├── ChatWindowView.tscn               [F3]
│   └── components/
│       ├── DiffPreviewCard.tscn          [F3]
│       └── FileTreeSelector.tscn         [F3]
├── assets/themes/
│   ├── theme_wlm_light.tres              [F4]
│   ├── theme_wlm_dark.tres               [F4]
│   └── theme_wlm_night.tres              [F4]
├── localization/translations.csv         [F3→F4] (149 claves es_ES/en/fr)
├── export_presets.cfg                    [F4]  (Windows y Linux; incluye config/*.json en el .pck)
├── .runsettings                          [F4]  (GdUnit4: necesita GODOT_BIN)
├── tests/
│   ├── ClaudeLiveMessenger.Tests/        [F1→F4]  xUnit v3, lógica pura
│   └── engine/                           [F4]     GdUnit4, escenas/temas/idiomas (solo Debug)
├── README.md                             [F5]
└── docs/
    ├── PLAN.md · REQUIREMENTS.md · ARCHITECTURE.md · SECURITY_AUDIT.md · CHANGELOG.md   [F5]
    ├── USER_MANUAL_ES.md · USER_MANUAL_EN.md · USER_MANUAL_FR.md                       [F5]
    └── screenshots/                      [F3–F4]
```

## Fases

| Fase | Contenido | Estado |
|------|-----------|--------|
| 1 | Configuración, .gitignore, JSON de ajustes y prompts, utilidades base, tests xUnit | ✅ Entregada |
| 2 | Núcleo: `ProjectIndexer`, `ContextPackerZeroAlloc` (Mapa de Firmas + archivos marcados + estimador de tokens, filtro por carpeta, mapa como conocimiento de Proyecto, resumen heredado), `AtomicDiffPatcher` (SEARCH/REPLACE y unified diff, backup, `dotnet build`, rollback, Deshacer), `WorkspaceStateManager`, `GodotPaths` | ✅ Entregada |
| 3 | Interfaz estilo WLM: lista de contactos, ventana de chat, tarjeta de parches rojo/verde, árbol de archivos con checkboxes, toolbar táctil (44×44 px), Zumbido, historial JSON, textos es/en/fr | ✅ Entregada |
| 4 | Temas (Claro, Oscuro, Noche OLED) en caliente, 3 idiomas (es_ES, en, fr), flujo GitHub (repo/rama, commit, push, PR con filtro de `.uid` huérfanos), salto a Claude Web, tests GdUnit4 | ✅ Entregada |
| 5 | README, REQUIREMENTS, ARCHITECTURE (Mermaid), SECURITY_AUDIT, CHANGELOG, manuales ES/EN/FR | ✅ Entregada |

## Decisiones de la Fase 1

- **Tests:** xUnit v3 para toda la lógica pura (no necesita el motor, mide asignaciones con
  `GC.GetAllocatedBytesForCurrentThread()` de forma fiable y corre en CI). GdUnit4 se añade en la
  Fase 4 solo para lo que necesita el motor (escenas, temas, idiomas).
- **Utilidades sin dependencia de Godot:** reciben rutas absolutas; `GodotPaths` (F2) traduce `user://`.
  Así el mismo código se compila en el juego y en los tests.
- **Credenciales:** AES-256-GCM. Clave maestra protegida con DPAPI en Windows y con permisos `0600` en Linux.
  Se guardan en `user://` (fuera de cualquier repositorio).
- **Push autenticado:** el PAT se pasa a git como cabecera HTTP por variables de entorno
  (`GIT_CONFIG_COUNT`, git ≥ 2.31), nunca en argumentos ni en `.git/config`.
- **Protocolo de respuesta de Claude:** bloques `FILE:` + `SEARCH/REPLACE` definidos en `config/system_prompts.json`.

## Flujo para sesiones largas con Claude Pro (Fase 2)

1. **Mapa en el Proyecto de claude.ai:** "Exportar mapa" genera `project_map.md` (con huella). Se sube una vez como conocimiento
   del Proyecto y se activa `use_project_knowledge_map`: desde entonces cada paquete lleva solo los archivos marcados y la petición.
   Si la huella actual difiere de `uploaded_map_fingerprint`, la app avisa de que hay que resubirlo (solo cambia al tocar firmas
   públicas, no cuerpos).
2. **Filtro por carpeta:** `included_folders` limita el mapa y la lista de archivos a la zona de trabajo.
3. **Reiniciar Chat (Heredar Resumen):** la app da el mensaje `handoff_prompt` para pegarlo en el chat viejo; el resumen que
   devuelve Claude se pega en la app y viaja en el siguiente paquete como "Resumen heredado".
4. **Archivos marcados sin quitar comentarios:** así los bloques SEARCH coinciden con el disco. Solo se recortan espacios finales,
   y el parcheador tolera esa diferencia.

## Fase 3: cómo está construida la interfaz

- Las escenas `.tscn` son raíces con su script; cada vista construye sus nodos en C# (`_Ready`). Así todo el árbol
  de nodos está tipado y lo comprueba el compilador.
- Los textos de los controles son claves de traducción: Godot los retraduce solo al cambiar de idioma.
- El historial de chat es por contacto **y** por proyecto (`user://history/<contacto>--<hash>.json`).
- Argumentos de prueba (tras `--`): `--open=<carpeta>`, `--paste=<archivo>`, `--apply`, `--tab=files`,
  `--screenshot=<png>`. Las capturas de `docs/screenshots/` se generaron así con Godot 4.8 real (Xvfb + OpenGL).

## Fase 4: temas, idiomas, cuenta Claude y GitHub

- **Temas en caliente:** `ThemeManager.Apply` asigna el `Theme` a la raíz; las vistas que pintan a mano (avatares,
  tarjetas de parche) se repintan en `NotificationThemeChanged`. Los `.tres` de `assets/themes/` se regeneran con
  `-- --export-themes` y se pueden retocar en el editor.
- **Idiomas:** selector en la barra de estado; textos de controles como claves de traducción, más claves
  `CONTACT_<ID>_NAME/STATUS` para los contactos de serie (los que añadas en `system_prompts.json` se muestran tal cual).
- **Pestaña Claude:** plan (de `claude_plan`), aviso honesto de que la sesión vive en el navegador, botones para abrir
  claude.ai y Ajustes/uso, interruptor `auto_open_browser`, Proyectos de claude.ai (nombre + URL, opcionalmente vinculados
  a la carpeta local: "Copiar paquete" abre ese Proyecto) y proyectos locales recientes.
- **GitHub:** `GitWorkflowService` lee `git status --porcelain -z` y clasifica en relevantes, `.uid` acompañantes,
  `.uid` huérfanos (excluidos) y otros (sin marcar). El diálogo hace rama, `add`, commit, push (PAT por cabecera vía
  `GIT_CONFIG_COUNT`) y abre el PR con la API REST.
- **Exportación:** `export_presets.cfg` incluye `config/*.json` (comprobado con `--export-pack`).
- **Pruebas de motor:** GdUnit4 (`gdUnit4.api` 5.1.0-rc7 + `gdUnit4.test.adapter` 3.2.0) en `tests/engine/`, compiladas
  solo en Debug para que no lleguen al ejecutable exportado. 5.1.0-rc7 es la primera con soporte declarado para .NET 10
  y Godot ≥ 4.7; la estable 5.0.0 no lo declara.

## Cómo compilar y probar

```bash
dotnet build ClaudeLiveMessenger.csproj
dotnet run --project tests/ClaudeLiveMessenger.Tests

# Pruebas de motor (GdUnit4). GODOT_BIN = ruta del ejecutable Godot 4.8 .NET
GODOT_BIN=/ruta/Godot_v4.8-stable_mono_linux.x86_64 dotnet test ClaudeLiveMessenger.csproj --settings .runsettings
```
