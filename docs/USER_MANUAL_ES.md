# Manual de usuario · Claude Live Messenger

Versión 0.1.0 · Windows y Linux · [English](USER_MANUAL_EN.md) · [Français](USER_MANUAL_FR.md)

## Índice

1. [Qué es y cómo trabaja con Claude Pro](#1-qué-es-y-cómo-trabaja-con-claude-pro)
2. [Instalación](#2-instalación)
3. [Configuración inicial](#3-configuración-inicial)
4. [Las dos ventanas](#4-las-dos-ventanas)
5. [Conectar una carpeta local](#5-conectar-una-carpeta-local)
6. [El flujo de ahorro de tokens](#6-el-flujo-de-ahorro-de-tokens)
7. [Sesiones largas: mapa en el Proyecto y reinicio con resumen](#7-sesiones-largas-mapa-en-el-proyecto-y-reinicio-con-resumen)
8. [La pestaña Claude y los Proyectos activos](#8-la-pestaña-claude-y-los-proyectos-activos)
9. [Ejemplos: lado A (CLM) frente a lado B (claude.ai)](#9-ejemplos-lado-a-clm-frente-a-lado-b-claudeai)
10. [GitHub: commit, push y Pull Request](#10-github-commit-push-y-pull-request)
11. [El Zumbido](#11-el-zumbido)
12. [Temas e idiomas](#12-temas-e-idiomas)
13. [Personalizar contactos IA](#13-personalizar-contactos-ia)
14. [Resolución de errores frecuentes](#14-resolución-de-errores-frecuentes)
15. [Modo API opcional (de pago)](#15-modo-api-opcional-de-pago)
16. [Atajos, filtro de archivos y recuperación de errores](#16-atajos-filtro-de-archivos-y-recuperación-de-errores)

---

## 1. Qué es y cómo trabaja con Claude Pro

Claude Live Messenger (CLM) prepara lo mínimo que Claude necesita de tu proyecto, lo deja en el portapapeles para
que lo pegues en **claude.ai**, y aplica con seguridad los cambios que Claude te devuelve.

- **No inicia sesión en Claude ni lee tu cuenta.** Usa la sesión de claude.ai que tengas abierta en tu navegador.
  Si no hay sesión, claude.ai te pedirá entrar al pegar; CLM sigue funcionando igual.
- **Por defecto no usa la API de Anthropic** ni gasta créditos: todo pasa por tu suscripción Pro (o superior). El
  [modo API](#15-modo-api-opcional-de-pago) es opcional, de pago aparte y viene desactivado.
- **Tu plan y tu uso** se consultan en claude.ai → *Ajustes → Uso*. La pestaña **Claude** de CLM tiene un botón
  directo.

Hay dos lados en cada ciclo:

- **Lado A, CLM:** eliges archivos, escribes la petición, copias el paquete; luego pegas la respuesta, revisas y aplicas.
- **Lado B, claude.ai:** pegas el paquete, Claude responde con bloques de cambio y tú copias la respuesta.

El orden en que abres las dos cosas da igual. Si abres CLM primero, al copiar el paquete se abre el navegador solo
(si está activado). Si ya tienes claude.ai abierto, desactiva *Abrir el navegador al copiar el paquete* y pega en
tu pestaña.

## 2. Instalación

**Requisitos**

| Programa | Versión | Obligatorio |
|---|---|---|
| Godot Engine **.NET** | 4.8 | Sí, para ejecutar desde el código (no hace falta con un ejecutable exportado) |
| .NET SDK | 10.0 | Sí para compilar CLM; y para que CLM compile **tus** proyectos tras parchear |
| Git | 2.31 o superior | Solo para commit, push y PR |
| Navegador con sesión en claude.ai | — | Sí |

**Desde el código**

1. Descomprime el zip.
2. En la carpeta, ejecuta `dotnet build ClaudeLiveMessenger.csproj`.
3. Abre la carpeta con Godot 4.8 .NET y pulsa **F5** (o ejecuta `godot --path .`).

**Crear un ejecutable**

En Godot, *Proyecto → Exportar…*, elige **Windows Desktop** o **Linux** y pulsa *Exportar proyecto*. Necesitas las
plantillas de exportación de Godot 4.8 .NET (*Editor → Administrar plantillas de exportación*).

## 3. Configuración inicial

CLM funciona sin tocar nada. Los ajustes viven en tu carpeta de usuario:

- Windows: `%APPDATA%\Godot\app_userdata\Claude Live Messenger\`
- Linux: `~/.local/share/godot/app_userdata/Claude Live Messenger/`

Si allí no hay `messenger_settings.json`, se usan los valores de `config/messenger_settings.json`. Para cambiar algo,
copia ese archivo completo a tu carpeta de usuario y edítalo con la app cerrada.

| Ajuste | Para qué sirve | Por defecto |
|---|---|---|
| `claude_web_url` | Página que se abre al copiar si no hay Proyecto vinculado | `https://claude.ai/new` |
| `claude_project_url` | URL de un Proyecto de claude.ai por defecto (opcional) | vacío |
| `claude_plan` | Texto del plan que muestra la pestaña Claude | `Pro` |
| `auto_open_browser` | Abrir el navegador al copiar el paquete (también en la pestaña Claude) | `true` |
| `token_thresholds` | Límites del semáforo verde/ámbar | 5000 / 25000 |
| `packer.max_file_bytes` | Archivos mayores no se envían completos | 256 KiB |
| `packer.ignored_directories` / `ignored_extensions` | Ruido que no se indexa | `.godot`, `bin`, `obj`, `.uid`… |
| `build.timeout_seconds` | Tiempo máximo de `dotnet build` | 300 |
| `git.default_base_branch` | Rama base de los PR | `main` |
| `nudge.*` | Cuándo suena y vibra el Zumbido | todo activado |
| `audit.enabled` | Registro de auditoría en `logs/audit.jsonl` | `true` |

El tema, el idioma, el último proyecto y los archivos marcados se guardan solos en `workspace_state.json`.

## 4. Las dos ventanas

Como en Messenger, hay dos ventanas: la **lista de contactos**, que es la ventana principal, y la **ventana de
conversación**, que se abre al pulsar un contacto o cuando llega un mensaje (por ejemplo al conectar una carpeta).
Cerrar la conversación solo la oculta; cerrar la lista de contactos cierra la aplicación.

> Las capturas 01 a 11 de este manual son de la versión anterior, de una sola ventana. Los botones y los textos son
> los mismos; solo cambia su reparto entre las dos ventanas.

### Lista de contactos

![Lista de contactos](screenshots/12-lista-contactos-msn.png)

- **Cabecera:** tu avatar, tu estado (*Conectado*, *Programando*, *Ausente*) y la carpeta activa como mensaje
  personal. Sigue a la vista en las tres pestañas.
- **Conectar directorio local** (Ctrl+O) y **Conectar GitHub** (Ctrl+G).
- **Contactos:** el grupo plegable **Contactos IA**: *Claude Opus - Arquitecto* (diseño y cambios), *Claude Opus -
  Revisor Zero-GC* (rendimiento y seguridad) y *Claude Sonnet - Pruebas* (tests xUnit). Cada uno añade su propio
  System Prompt al paquete. Un clic abre su conversación.
- **Archivos:** el árbol del proyecto con casillas.
- **Claude:** tu plan, accesos a claude.ai y tus Proyectos.
- **Pie:** selectores de **tema** e **idioma**.

### Ventana de conversación

![Ventana de conversación](screenshots/13-ventana-conversacion.png)

| Botón | Qué hace |
|---|---|
| **Copiar paquete Claude Pro** | Empaqueta contexto + petición en el portapapeles y abre Claude |
| **Pegar respuesta y parchear** | Lee la respuesta de Claude y muestra la vista previa de cambios |
| **Compilar proyecto (dotnet build)** | Compila el proyecto conectado |
| **Reiniciar chat (heredar resumen)** | Empieza un chat nuevo llevándote un resumen del actual |

Debajo están la conversación con el contacto (su avatar arriba a la derecha y el tuyo abajo), la caja de petición,
**Copiar paquete** y **Zumbido**. El Zumbido sacude la ventana entera, como el original; en Wayland, donde el sistema
no deja mover ventanas, sacude su contenido.

**Barra de estado:** semáforo y tokens estimados, porcentaje de ahorro, archivos completos y archivos del mapa.

Los atajos de cada botón funcionan en la ventana que lo contiene.

## 5. Conectar una carpeta local

1. Pulsa **Conectar directorio local** y elige la carpeta raíz del proyecto (donde está el `.csproj` o `project.godot`).
2. El chat confirma: *Proyecto conectado: ruta (N archivos útiles, M descartados)*.
3. Abre la pestaña **Archivos**:

![Pestaña Archivos](screenshots/02-archivos.png)

| Columna | Significado |
|---|---|
| **Enviar completo** | El archivo viaja entero en el paquete. Marca **solo** los que Claude tiene que modificar o leer en detalle. |
| **Mapa** | Carpetas que entran en el Mapa de Firmas. Ninguna marcada = todo el proyecto. Útil en proyectos grandes para centrarte en una zona. |

**El semáforo** (barra de estado) estima los tokens del paquete en tiempo real:

- 🟢 Verde: menos de 5.000 tokens. Ideal.
- 🟠 Ámbar: menos de 25.000. Aceptable; revisa si sobra algún archivo marcado.
- 🔴 Rojo: 25.000 o más. Desmarca archivos o limita el mapa por carpetas.

**¿Qué es el Mapa de Firmas?** Un índice con las clases, métodos y propiedades públicos de todos los `.cs`, sin el
código de dentro. Con él Claude sabe qué existe y dónde, no inventa métodos y puede pedirte un archivo por su ruta.

## 6. El flujo de ahorro de tokens

1. Elige un **contacto IA** en la pestaña Contactos.
2. Escribe la petición en la caja de abajo (concreta: qué quieres y en qué archivos).
3. Pulsa **Copiar paquete** (o **Copiar paquete Claude Pro**). El chat muestra los tokens y el ahorro.
4. En claude.ai, pega con `Ctrl+V` y envía.
5. Claude responde con bloques como este:

   ```text
   FILE: src/Player.cs
   <<<<<<< SEARCH
       public void Damage(int amount) { _hp -= amount; }
   =======
       public void Damage(int amount) { _hp = System.Math.Max(0, _hp - amount); }
   >>>>>>> REPLACE
   ```

6. Copia **toda** la respuesta (el botón de copiar del mensaje de claude.ai sirve) y pulsa **Pegar respuesta y parchear**.
7. Revisa la tarjeta **Parche** en rojo (se quita) y verde (se añade):

![Vista previa del parche](screenshots/06-tema-oscuro-parche.png)

8. Deja marcado **Compilar después (rollback si falla)** y pulsa **Aplicar todo**.
   - Si compila: *Parche aplicado y compilado en X s* y suena el Zumbido. **Deshacer** queda disponible.
   - Si no compila: todos los archivos vuelven a su estado anterior y verás el error exacto del compilador.
     Pégalo en claude.ai para que lo corrija.

![Rollback por error de compilación](screenshots/05-rollback-compilacion.png)

**Reglas de oro**

- Todo o nada: si un solo bloque no encaja, no se escribe ningún archivo.
- Si editaste un archivo después de ver la vista previa, CLM lo detecta y no lo pisa.
- **Descartar** cierra la tarjeta sin tocar nada.
- Claude solo puede escribir **dentro** de la carpeta del proyecto. Rutas como `../` se bloquean y quedan registradas.

## 7. Sesiones largas: mapa en el Proyecto y reinicio con resumen

### Mapa como conocimiento del Proyecto (recomendado)

1. En claude.ai crea un **Proyecto** para tu repositorio.
2. En CLM, pestaña **Archivos** → **Exportar mapa**. Se genera `project_map.md` y se copia al portapapeles.
3. Súbelo al **conocimiento** del Proyecto de claude.ai.
4. Marca **Mapa ya subido al Proyecto de claude.ai**. Desde ese momento cada paquete solo lleva tu petición y los
   archivos marcados.
5. Si cambian firmas públicas (clases o métodos nuevos, renombrados…), CLM avisa: *Cambiaron firmas públicas: vuelve
   a exportar y subir el mapa*. Cambiar solo el código de dentro de un método no obliga a resubirlo.

### Mapa como conocimiento frente a subir todos los archivos

| | Mapa + archivos marcados | Todos los archivos como conocimiento |
|---|---|---|
| Tamaño | ~10 % del proyecto (≈8.600 frente a ≈86.000 tokens en el repo de CLM) | 100 % |
| Qué ve Claude | Todo lo que existe y dónde; el código completo solo de lo marcado | Todo el código |
| Coste por mensaje | Bajo: el límite de uso dura mucho más | Alto: el límite se agota antes |
| Actualización | Solo al cambiar firmas públicas (CLM avisa) | Tras cada parche, o Claude trabajará con código viejo y los SEARCH fallarán |
| Cuándo usarlo | Por defecto: sesiones largas, ramas, proyectos medianos y grandes | Proyectos pequeños y estables |

Si Claude necesita un archivo que no marcaste, te lo pedirá por su ruta: márcalo y vuelve a copiar el paquete.

### Reiniciar chat (heredar resumen)

Cuando un chat se alarga, cada mensaje nuevo arrastra todo el historial. Para cortar:

1. Pulsa **Reiniciar chat (heredar resumen)** → **Copiar petición de resumen**.
2. Pégala en el chat **actual** de claude.ai. Claude devuelve un resumen corto (objetivo, decisiones, archivos,
   estado y próximos pasos).
3. Pega ese resumen en el cuadro y pulsa **Reiniciar chat**.
4. Abre un chat **nuevo** en claude.ai (dentro del mismo Proyecto). El primer paquete llevará el resumen.

## 8. La pestaña Claude y los Proyectos activos

![Pestaña Claude](screenshots/07-noche-oled-cuenta-claude.png)

- **Claude Pro · sesión en tu navegador:** recuerda que CLM no inicia sesión. El nombre del plan sale de `claude_plan`.
- **Abrir claude.ai** y **Ajustes y uso** (para ver tu plan y cuánto límite te queda).
- **Abrir el navegador al copiar el paquete:** desactívalo si prefieres pegar en una pestaña que ya tienes abierta.
- **Proyectos activos de claude.ai:** añade el nombre y la URL de cada Proyecto (cópiala de la barra del navegador,
  `https://claude.ai/project/…`). Con **Vincular a la carpeta actual**, al copiar el paquete de esa carpeta se abre
  directamente su Proyecto. **Quitar de la lista** solo lo borra de CLM.
- **Proyectos locales recientes:** clic para reabrir una carpeta. El botón **✕** (*Quitar de recientes*) la quita
  solo de la lista: la carpeta y sus archivos siguen intactos en el disco y puedes volver a abrirla con **Conectar
  directorio local**. Si era la última carpeta abierta, deja de reabrirse al iniciar. La carpeta abierta ahora no se
  puede quitar (su ✕ aparece desactivado): abre otra antes.

Solo se aceptan URLs `https://claude.ai`; cualquier otra se rechaza.

## 9. Ejemplos: lado A (CLM) frente a lado B (claude.ai)

### Ejemplo de trabajo (sesión normal)

| Lado A · CLM | Lado B · claude.ai |
|---|---|
| Abres CLM: se restauran el proyecto, los archivos marcados, el contacto, el tema y el idioma. | El Proyecto ya tiene `project_map.md` como conocimiento. |
| Pestaña Archivos: marcas solo lo que vas a tocar. El semáforo muestra el tamaño. | — |
| Escribes la petición y pulsas **Copiar paquete**. | Pegas y envías. Claude responde con bloques SEARCH/REPLACE. |
| **Pegar respuesta y parchear** → revisas → **Aplicar todo** (compila o vuelve atrás). | — |
| Repites el ciclo. Al terminar: **Conectar GitHub** → commit, push y PR. | — |

### Ejemplo de petición ("que la vida no baje de 0")

| Lado A · CLM | Lado B · claude.ai |
|---|---|
| Contacto *Arquitecto*. Marcas `Player.cs`. Petición: «La vida no debe bajar de 0; añade `IsAlive`». **Copiar paquete** (~1.500 tokens). | Pegas. Claude devuelve solo el bloque de `Player.cs`. |
| Pegas la respuesta → rojo/verde → **Aplicar todo** → compila → Zumbido. | — |

### Ejemplo de revisión del proyecto

| Lado A · CLM | Lado B · claude.ai |
|---|---|
| Contacto *Revisor Zero-GC*. No marcas archivos (o limitas el mapa a `scripts/core`). Petición: «Revisa asignaciones evitables y riesgos de seguridad; dime qué archivos quieres ver completos». | Claude analiza el mapa y te pide archivos concretos por ruta. |
| Marcas esos archivos y vuelves a copiar el paquete. | Claude responde con hallazgos y bloques de corrección. |
| Aplicas los parches como siempre. | — |

### Ejemplo de nueva funcionalidad (sistema de guardado)

| Lado A · CLM | Lado B · claude.ai |
|---|---|
| Contacto *Arquitecto*. Marcas los archivos con los que debe integrarse. Petición: «Diseña un sistema de guardado en JSON; crea los archivos nuevos». | Claude responde con bloques de **creación** (SEARCH vacío) y modificaciones. |
| La vista previa muestra los archivos nuevos en verde con la etiqueta *crear*. Aplicas y compila. | — |
| Cambias a *Sonnet - Pruebas*, marcas los archivos nuevos y pides los tests. | Claude crea los tests bajo `tests/`. |
| Si el chat se alarga: **Reiniciar chat (heredar resumen)**. | Sigues en un chat nuevo del mismo Proyecto. |

## 10. GitHub: commit, push y Pull Request

![Diálogo de GitHub](screenshots/08-dialogo-github.png)

**Preparar el token (una vez)**

1. Pulsa **Conectar GitHub** → **Crear token**. Se abre GitHub.
2. Crea un token *fine-grained* limitado a tus repositorios, con permisos **Contents** y **Pull requests** en
   *lectura y escritura*, y con caducidad.
3. Pégalo en el campo y pulsa **Guardar token**. Verás *Conectado como @tu-usuario*.

El token se guarda **cifrado** en tu carpeta de usuario (`credentials.secret.json`), nunca en el proyecto. Para
borrarlo: **Cerrar sesión de GitHub**.

**Publicar cambios**

1. CLM detecta el repositorio (`origin` debe ser `https://github.com/usuario/repo`) y la rama actual.
2. La lista **Cambios** ya viene filtrada:
   - Marcados: archivos relevantes (`.cs`, `.tscn`, `.json`, `.md`, `.csproj`, `.tres`, `.csv`…) y los `.uid` de esos archivos.
   - Excluidos en gris: `.uid` huérfanos (su archivo ya no existe).
   - Sin marcar: otros archivos (puedes marcarlos tú).
3. Revisa **Rama** (por defecto `clm/fecha-hora`), **Base del PR**, **Mensaje** (también título del PR) y la
   descripción opcional. Marca **Abrir como borrador** si quieres.
4. **Solo commit** hace la rama y el commit local. **Commit, push y abrir PR** además sube la rama, crea el Pull
   Request y lo abre en el navegador.

## 11. El Zumbido

El botón **Zumbido** sacude la ventana y suena un aviso, como en el Messenger clásico. Además suena solo al terminar
una compilación y al aplicar un parche, para que puedas mirar otra cosa mientras esperas. Se configura en
`nudge` (`enabled`, `on_build_finished`, `on_patch_applied`, `play_sound`).

## 12. Temas e idiomas

En la barra de estado, abajo a la derecha:

- **Tema Windows XP:** el aspecto de MSN Messenger 7 con el estilo Luna: fondo azul lavanda, esquinas casi rectas,
  bordes gris azulado y resaltado naranja al pasar el ratón.

  ![Tema Windows XP](screenshots/15-tema-xp-conversacion.png)
- **Tema:** *Claro (Aero)* (WLM Classic Daylight), *Oscuro* (Dark Slate, acentos cian) y *Noche OLED* (negro puro, acentos
  ámbar para trabajar de noche). Cambia al instante, sin reiniciar.
- **Idioma:** Español, English y Français. También al instante.

Ambos se recuerdan para la próxima vez.

![Noche OLED en francés](screenshots/09-noche-frances.png)

## 13. Personalizar contactos IA

Copia `config/system_prompts.json` a tu carpeta de usuario y edítalo con la app cerrada. Cada contacto tiene `id`,
`display_name`, `model_hint`, `status_message`, `avatar_color` y `system_prompt`. Puedes añadir más contactos (por
ejemplo, «Claude - Documentación»). Los contactos nuevos se muestran con el texto que escribas; los tres de serie
se traducen solos.

Mantén en cada `system_prompt` la indicación de responder **solo con bloques del protocolo de diff**: es lo que
mantiene las respuestas cortas.

## 14. Resolución de errores frecuentes

| Mensaje o síntoma | Causa | Solución |
|---|---|---|
| *El portapapeles está vacío: copia antes la respuesta de Claude.* | No se copió la respuesta | Copia la respuesta completa en claude.ai y vuelve a pulsar **Pegar respuesta y parchear** |
| *Hay bloques que no se pueden aplicar: no se escribirá nada.* | Un SEARCH no coincide (Claude trabajó con código viejo) o se repite en el archivo | Marca ese archivo en **Enviar completo**, vuelve a copiar el paquete y pide a Claude que rehaga ese bloque. Si usas el mapa en el Proyecto, comprueba que no esté desactualizado |
| *El archivo ya existe: usa un bloque SEARCH…* | Claude intentó crear un archivo que ya existe | Pídele que lo modifique con SEARCH/REPLACE |
| *Ruta rechazada (OutsideRoot / Rooted…)* | La respuesta apuntaba fuera del proyecto | Normal: CLM lo bloquea por seguridad. Pide a Claude rutas relativas al proyecto |
| Rollback tras **Aplicar todo** | El parche no compila | Pega el error que muestra CLM en claude.ai y aplica la corrección |
| *No se encontró dotnet…* | Falta el SDK de .NET 10 o no está en el PATH | Instálalo y reinicia CLM. También puedes desmarcar **Compilar después** |
| *No se encontró git…* | Git no instalado o fuera del PATH | Instala Git 2.31+ |
| *Esta carpeta no es un repositorio Git.* | La carpeta no tiene `.git` | Ejecuta `git init` o conecta la carpeta raíz del repositorio |
| *El remoto 'origin' no es un repositorio HTTPS de github.com…* | `origin` es SSH u otro servidor | Solo commit local, o cambia a HTTPS: `git remote set-url origin https://github.com/usuario/repo.git` |
| *El token no funciona…* / error 401 o 403 | Token caducado o sin permisos | Crea otro con **Contents** y **Pull requests** de lectura y escritura |
| *La URL de Claude configurada no es https://claude.ai…* | URL mal escrita en ajustes o en un Proyecto | Corrige `claude_web_url`, `claude_project_url` o la URL del Proyecto |
| *Cambiaron firmas públicas: vuelve a exportar y subir el mapa.* | El mapa del Proyecto está desactualizado | **Exportar mapa** y sustituye el archivo en el conocimiento del Proyecto |
| Semáforo en rojo | Demasiados archivos completos o mapa demasiado grande | Desmarca archivos o limita el mapa por carpetas; sube el mapa al Proyecto |
| claude.ai pide iniciar sesión | No hay sesión en ese navegador | Inicia sesión en claude.ai; CLM no necesita nada más |
| No suena el Zumbido | Sonido desactivado o sin dispositivo de audio | Revisa `nudge.play_sound` y el audio del sistema |

**Registro de auditoría:** `logs/audit.jsonl` en tu carpeta de usuario registra parches, compilaciones, Git y
eventos de seguridad (nunca el token). Su formato está en [CHANGELOG.md](CHANGELOG.md#especificación-del-registro-de-auditoría).

## 15. Modo API opcional (de pago)

![Aviso de créditos de pago](screenshots/10-aviso-creditos-api.png)

El flujo normal de CLM es copiar y pegar con Claude Pro. Si quieres que la respuesta llegue **directa al chat** de
CLM, sin copiar y pegar, puedes activar el modo API. Está **desactivado por defecto** y no cambia nada del flujo Pro:
el botón **Copiar paquete** sigue igual.

> **Cuesta dinero aparte de tu suscripción.** La API de Anthropic se paga por uso con créditos de la consola de
> Anthropic (platform.claude.com), no con tu plan Pro. Cada envío puede consumir créditos.

### Activarlo

1. Crea una clave en la consola de Anthropic (*API keys*) y añade crédito a la cuenta.
2. En CLM, pestaña **Claude** → **API de Anthropic (opcional)**: pega la clave y pulsa **Guardar clave**. Se guarda
   cifrada en tu carpeta de usuario (igual que el token de GitHub), nunca en `messenger_settings.json`. **Borrar
   clave** la elimina de este equipo.
3. Activa **Usar la API**. Aparece el aviso de créditos de pago con tres botones:
   - **OK:** continúa y volverá a avisarte la próxima vez.
   - **OK y no volver a mostrar:** continúa y no vuelve a avisar (lo recuperas marcando **Avisar siempre de los
     créditos de pago**).
   - **Cancelar:** no se activa nada.

El mismo aviso aparece cada vez que pulsas **Enviar por API**, salvo que hayas elegido no volver a verlo.

### Usarlo

Escribe la petición y pulsa **Enviar por API** (debajo de *Copiar paquete*). Mientras espera, el botón cambia a
**Cancelar envío**. La respuesta aparece en el chat como si la hubieras pegado: si trae bloques de cambio, verás la
misma tarjeta rojo/verde con **Aplicar todo**, compilación y rollback.

![Respuesta por la API con su coste](screenshots/11-modo-api-respuesta.png)

Debajo de cada respuesta hay una línea de coste: modelo, tokens de entrada (y cuántos vinieron de la caché), tokens
de salida, coste estimado del mensaje y total de la sesión. El total también se ve en la pestaña Claude. Es una
estimación con los precios de `messenger_settings.json`; la factura real está en la consola de Anthropic.

### Cómo ahorra tokens

- El **Mapa de Firmas** y las instrucciones del contacto van en la **caché de prompts**: el primer envío los escribe
  (algo más caro que la entrada normal) y los siguientes, durante unos 5 minutos entre envíos, los leen al 5 % del
  precio.
- Cada mensaje solo añade los archivos marcados y la petición. La conversación API recuerda los turnos anteriores
  (hasta `max_conversation_turns`) para que puedas decir «no compila, arréglalo».
- Si cambias de contacto, de modelo o el mapa cambia, empieza una conversación API nueva (te lo indica el chat).
  **Reiniciar chat** también la vacía.
- En modo API el mapa siempre viaja por la API, aunque tengas activado el mapa en el Proyecto de claude.ai.

### Modelos y ajustes

Cada contacto indica su modelo en `api_model` (`system_prompts.json`): los dos Opus usan `claude-opus-5-5` y
*Sonnet - Pruebas* usa `claude-sonnet-5-5`. En `messenger_settings.json` → `anthropic_api`:

| Clave | Por defecto | Qué hace |
|---|---|---|
| `enabled` | `false` | Modo API activado |
| `cost_warning_dismissed` | `false` | `true` tras «OK y no volver a mostrar» |
| `base_url` | `https://api.anthropic.com` | Solo HTTPS (HTTP solo hacia la propia máquina, para pruebas) |
| `default_model` | `claude-opus-5-5` | Modelo de los contactos sin `api_model` |
| `max_tokens` | `16000` | Tope de la respuesta |
| `effort` | `medium` | `low`, `medium`, `high`, `xhigh` o `max`: más esfuerzo, mejores respuestas y más tokens |
| `refusal_fallback` | `true` | Si un filtro de seguridad rechaza la petición, Anthropic la reintenta en otro modelo; ambos intentos se cobran y se suman al contador |
| `max_conversation_turns` | `12` | Turnos que se recuerdan antes de empezar de cero |
| `prices` | tarifas de 2026-12 | USD por millón de tokens (`input`, `output`, `cache_write`, `cache_read`) para el contador |

### Errores del modo API

| Mensaje | Causa | Solución |
|---|---|---|
| *Guarda tu clave API en la pestaña Claude…* | No hay clave | Guárdala en **API de Anthropic (opcional)** |
| *la clave no es válida o fue revocada* | Clave errónea o borrada en la consola | Crea otra y guárdala |
| *límite de uso alcanzado* | Límite de peticiones o sin crédito | Espera o añade crédito en la consola |
| *el servicio está saturado* | Error 529 | Vuelve a enviar en un rato |
| *Claude ha rechazado la petición…* | Filtro de seguridad | Reformula la petición o usa el flujo Pro |
| *La respuesta llegó al límite de tokens…* | `max_tokens` corto | Súbelo o pide cambios más pequeños |
| *base_url debe ser HTTPS…* | `base_url` apunta a HTTP | Vuelve a `https://api.anthropic.com` |

---

## 16. Atajos, filtro de archivos y recuperación de errores

### Atajos de teclado

| Atajo | Acción |
|---|---|
| Ctrl+O | Conectar directorio local |
| Ctrl+G | Conectar GitHub |
| Ctrl+Mayús+C | Copiar paquete Claude Pro |
| Ctrl+Mayús+V | Pegar respuesta y parchear |
| Ctrl+B | Compilar proyecto |
| F5 | Actualizar la lista de archivos |
| Ctrl+Intro (en el cuadro de la petición) | Copiar el paquete, o enviarlo por API si el modo API está activo |

En macOS usa Cmd en lugar de Ctrl.

### Pestaña Archivos

- **Filtrar por nombre o ruta:** escribe parte del nombre y solo quedan a la vista los archivos que coinciden, con
  sus carpetas desplegadas. El filtro no cambia ninguna marca; al borrarlo, las carpetas vuelven a como estaban.
- **Desmarcar todo:** quita la marca de todos los archivos. Las carpetas del mapa no cambian.
- **Actualizar (F5):** vuelve a leer la carpeta si has creado, borrado o cambiado archivos fuera de la aplicación.
  Tus marcas y las carpetas desplegadas se conservan.

### Si algo sale mal al parchear

| Qué ves | Qué ha pasado | Qué hacer |
|---|---|---|
| *Bloque SEARCH/REPLACE sin cerrar… la respuesta está cortada* | Copiaste la respuesta antes de que Claude terminara, o Claude llegó a su límite | Pide a Claude que continúe o que repita el cambio y copia la respuesta entera. No se ha escrito nada |
| La compilación falla y **Aplicar todo** sigue activo | Los archivos se han restaurado | Envía el error a Claude, o desmarca *Compilar después* y vuelve a aplicar si el fallo no tiene que ver con el parche |
| *El archivo no es texto UTF-8…* | El archivo es binario o usa otra codificación | Conviértelo a UTF-8 o edítalo a mano |
| *Espera a que termine la operación en curso…* | Hay una compilación, un parche o una respuesta de la API en marcha | Espera a que termine (o cancela el envío por API) antes de cambiar de contacto o de proyecto |
| *ATENCIÓN: no se pudieron restaurar…* | El disco o un antivirus bloqueó la escritura durante la reversión | El mensaje indica la carpeta donde siguen las copias originales; cópialas encima a mano |
