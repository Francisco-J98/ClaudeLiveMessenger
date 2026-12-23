# Claude Live Messenger

Aplicación de escritorio en **Godot 4.8 (.NET) + .NET 10 / C# 14** con la estética clásica de Windows Live Messenger
que hace de puente entre tus proyectos (carpeta local o repositorio de GitHub) y **Claude Pro en el navegador**
(claude.ai). Su objetivo es gastar el mínimo de tokens por mensaje para que las sesiones largas no agoten el límite
de uso de tu plan, sin pagar la API. Si lo prefieres, un **modo API opcional** (desactivado por defecto y de pago
aparte) trae las respuestas directas al chat.

> Documentación en inglés y francés: [USER_MANUAL_EN](docs/USER_MANUAL_EN.md) · [USER_MANUAL_FR](docs/USER_MANUAL_FR.md).

| Lista de contactos | Ventana de conversación |
|---|---|
| ![Lista de contactos](docs/screenshots/12-lista-contactos-msn.png) | ![Ventana de conversación](docs/screenshots/13-ventana-conversacion.png) |

## Resumen ejecutivo

| Problema | Solución en CLM |
|---|---|
| Pegar archivos enteros en claude.ai agota el límite de Claude Pro | **Mapa de Firmas** (clases y miembros públicos sin cuerpos) + solo los archivos que marcas. En el propio repo de CLM: ~8.600 tokens frente a ~86.000 (≈90 % de ahorro). |
| Copiar a mano las respuestas de Claude rompe código | **Parches SEARCH/REPLACE** con vista previa rojo/verde, aplicación **todo o nada**, `dotnet build` automático y **rollback** si no compila. |
| Los chats largos se vuelven caros | **Mapa como conocimiento del Proyecto** de claude.ai (se sube una vez) y **Reiniciar chat (heredar resumen)**. |
| Los PR de Godot se llenan de `.uid` y metadatos | **Higiene de Git**: excluye `.uid` huérfanos y marca solo los archivos relevantes antes de commit, push y PR. |
| Copiar y pegar en cada ida y vuelta cansa | **Modo API opcional** (desactivado por defecto): la respuesta llega directa al chat, con el mapa en la **caché de prompts** y un **contador de coste** por mensaje. Avisa de que usa créditos de pago aparte de Pro (**OK**, **OK y no volver a mostrar**, **Cancelar**). |
| Los tokens de GitHub acaban en el repositorio | El PAT se guarda **cifrado (AES-256-GCM, clave con DPAPI en Windows / 0600 en Linux)** en `user://credentials.secret.json`, fuera de cualquier repo. |

La app **no inicia sesión en Claude ni lee tu cuenta**: usa la sesión de claude.ai que ya tengas en tu navegador.
Tu plan y tu uso se consultan en *Ajustes → Uso* de claude.ai (la pestaña **Claude** de la app tiene un botón directo).

## Arquitectura visual

```mermaid
flowchart LR
    subgraph CLM["Claude Live Messenger (Godot 4.8 .NET)"]
        UI["UI estilo WLM<br/>contactos · chat · archivos · Claude"]
        Packer["ContextPackerZeroAlloc<br/>mapa de firmas + archivos marcados"]
        Patcher["AtomicDiffPatcher<br/>vista previa · todo o nada · rollback"]
        Git["GitWorkflowService<br/>+ GitHubBridgeClient"]
    end
    Disk[("Proyecto local")]
    Browser["claude.ai en tu navegador<br/>(Claude Pro)"]
    GH["GitHub REST API"]

    Disk --> Packer --> UI
    UI -- "portapapeles: paquete" --> Browser
    Browser -- "portapapeles: bloques SEARCH/REPLACE" --> UI
    UI --> Patcher --> Disk
    Patcher -- "dotnet build" --> Disk
    UI --> Git -- "commit · push · PR" --> GH
```

Detalle completo en [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md).

## Requisitos previos

| Requisito | Versión | Para qué |
|---|---|---|
| Godot Engine **.NET** (no la edición estándar) | 4.8 | Ejecutar y exportar la app |
| .NET SDK | 10.0 | Compilar la app y, en tus proyectos, `dotnet build` tras parchear |
| Git | ≥ 2.31 | Commit, push y PR (opcional si solo trabajas en local) |
| Navegador con sesión en claude.ai | — | Plan Claude Pro (o superior) |
| Sistema operativo | Windows 10/11 o Linux x86_64 | Android quedó fuera de alcance |

## Instalación rápida

```bash
# 1. Descomprime el zip y entra en la carpeta
cd ClaudeLiveMessenger

# 2. Restaura y compila (descarga los paquetes NuGet)
dotnet build ClaudeLiveMessenger.csproj

# 3. Abre el proyecto en Godot 4.8 .NET y pulsa F5
#    (o desde terminal)
godot --path .
```

Para exportar un ejecutable: en Godot, *Proyecto → Exportar…* con los perfiles **Windows Desktop** o **Linux** ya
incluidos (necesitas las plantillas de exportación de Godot 4.8 .NET). Los perfiles ya incluyen `config/*.json`.

## Inicio en 3 pasos

1. **Conectar directorio local** → elige la carpeta de tu proyecto. En la pestaña **Archivos**, marca en *Enviar
   completo* solo los archivos que vas a tocar. El semáforo de la barra de estado indica los tokens (verde < 5k,
   ámbar < 25k, rojo ≥ 25k).
2. Elige un contacto IA (Arquitecto, Revisor Zero-GC o Pruebas), escribe tu petición y pulsa **Copiar paquete
   Claude Pro**. Se abre claude.ai: pega con `Ctrl+V` y envía.
3. Copia la respuesta de Claude y pulsa **Pegar respuesta y parchear** → revisa el rojo/verde → **Aplicar todo**.
   Si no compila, los archivos se restauran solos.

Para sesiones largas, sube `project_map.md` (botón **Exportar mapa**) al conocimiento de tu Proyecto de claude.ai.
Lo explica paso a paso el [manual de usuario](docs/USER_MANUAL_ES.md).

## Pruebas

```bash
# Lógica pura (xUnit v3): 207 casos, incluidas mediciones de asignaciones con GC.GetAllocatedBytesForCurrentThread()
dotnet run --project tests/ClaudeLiveMessenger.Tests

# Motor (GdUnit4): temas, idiomas y escenas. GODOT_BIN = ruta del ejecutable de Godot 4.8 .NET
GODOT_BIN=/ruta/a/Godot_v4.8-stable_mono_linux.x86_64 dotnet test ClaudeLiveMessenger.csproj --settings .runsettings
```

## Documentación

| Documento | Contenido |
|---|---|
| [docs/USER_MANUAL_ES.md](docs/USER_MANUAL_ES.md) · [EN](docs/USER_MANUAL_EN.md) · [FR](docs/USER_MANUAL_FR.md) | Manual de usuario completo |
| [docs/REQUIREMENTS.md](docs/REQUIREMENTS.md) | Requisitos funcionales y no funcionales, matriz de trazabilidad |
| [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md) | Diagramas, flujo de datos y decisiones de diseño |
| [docs/SECURITY_AUDIT.md](docs/SECURITY_AUDIT.md) | Controles de seguridad y riesgos residuales |
| [docs/CHANGELOG.md](docs/CHANGELOG.md) | Versiones y formato del registro de auditoría |
| [docs/PLAN.md](docs/PLAN.md) | Plan de las 5 fases y árbol de archivos |

## Licencia y marcas

Proyecto original: no usa arte, sonidos ni logotipos de Windows Live Messenger; avatares, colores y sonidos se
generan con nodos y código. "Claude" y "claude.ai" son marcas de Anthropic; esta herramienta no está afiliada a
Anthropic ni a Microsoft.
