# User manual · Claude Live Messenger

Version 0.1.0 · Windows and Linux · [Español](USER_MANUAL_ES.md) · [Français](USER_MANUAL_FR.md)

> Screenshots show the Spanish interface unless noted; every label is listed below in English. Switch the app
> language from the status bar (section 12).

## Contents

1. [What it is and how it works with Claude Pro](#1-what-it-is-and-how-it-works-with-claude-pro)
2. [Installation](#2-installation)
3. [Initial setup](#3-initial-setup)
4. [The two windows](#4-the-two-windows)
5. [Connecting a local folder](#5-connecting-a-local-folder)
6. [The token-saving workflow](#6-the-token-saving-workflow)
7. [Long sessions: map in the Project and reset with summary](#7-long-sessions-map-in-the-project-and-reset-with-summary)
8. [The Claude tab and active Projects](#8-the-claude-tab-and-active-projects)
9. [Examples: side A (CLM) vs side B (claude.ai)](#9-examples-side-a-clm-vs-side-b-claudeai)
10. [GitHub: commit, push and Pull Request](#10-github-commit-push-and-pull-request)
11. [The Nudge](#11-the-nudge)
12. [Themes and languages](#12-themes-and-languages)
13. [Customizing AI contacts](#13-customizing-ai-contacts)
14. [Troubleshooting](#14-troubleshooting)
15. [Optional API mode (paid)](#15-optional-api-mode-paid)
16. [Shortcuts, file filter and error recovery](#16-shortcuts-file-filter-and-error-recovery)

---

## 1. What it is and how it works with Claude Pro

Claude Live Messenger (CLM) prepares the minimum Claude needs from your project, puts it on the clipboard for you to
paste into **claude.ai**, and safely applies the changes Claude sends back.

- **It never signs in to Claude or reads your account.** It relies on the claude.ai session already open in your
  browser. If there is no session, claude.ai asks you to sign in when you paste; CLM works the same either way.
- **By default it does not use the Anthropic API** and spends no credits: everything goes through your Pro (or
  higher) plan. [API mode](#15-optional-api-mode-paid) is optional, paid separately and off by default.
- **Your plan and usage** are shown in claude.ai → *Settings → Usage*. CLM's **Claude** tab has a direct button.

Each cycle has two sides:

- **Side A, CLM:** pick files, type the request, copy the package; then paste the reply, review and apply.
- **Side B, claude.ai:** paste the package, Claude answers with change blocks, you copy the reply.

The order in which you open them doesn't matter. If you open CLM first, copying the package opens the browser for you
(when enabled). If claude.ai is already open, turn off *Open the browser when copying the package* and paste into
your tab.

## 2. Installation

**Requirements**

| Software | Version | Required |
|---|---|---|
| Godot Engine **.NET** | 4.8 | Yes, to run from source (not needed with an exported executable) |
| .NET SDK | 10.0 | Yes to build CLM, and for CLM to build **your** projects after patching |
| Git | 2.31 or later | Only for commit, push and PR |
| Browser signed in to claude.ai | — | Yes |

**From source**

1. Unzip the archive.
2. In the folder, run `dotnet build ClaudeLiveMessenger.csproj`.
3. Open the folder with Godot 4.8 .NET and press **F5** (or run `godot --path .`).

**Building an executable**

In Godot, *Project → Export…*, choose **Windows Desktop** or **Linux** and click *Export Project*. You need the
Godot 4.8 .NET export templates (*Editor → Manage Export Templates*).

## 3. Initial setup

CLM works out of the box. Settings live in your user folder:

- Windows: `%APPDATA%\Godot\app_userdata\Claude Live Messenger\`
- Linux: `~/.local/share/godot/app_userdata/Claude Live Messenger/`

If there is no `messenger_settings.json` there, the values from `config/messenger_settings.json` are used. To change
something, copy that whole file into your user folder and edit it while the app is closed.

| Setting | Purpose | Default |
|---|---|---|
| `claude_web_url` | Page opened on copy when no Project is linked | `https://claude.ai/new` |
| `claude_project_url` | Default claude.ai Project URL (optional) | empty |
| `claude_plan` | Plan name shown in the Claude tab | `Pro` |
| `auto_open_browser` | Open the browser when copying the package (also in the Claude tab) | `true` |
| `token_thresholds` | Green/amber limits of the traffic light | 5000 / 25000 |
| `packer.max_file_bytes` | Larger files are never sent in full | 256 KiB |
| `packer.ignored_directories` / `ignored_extensions` | Noise that is not indexed | `.godot`, `bin`, `obj`, `.uid`… |
| `build.timeout_seconds` | Maximum time for `dotnet build` | 300 |
| `git.default_base_branch` | Base branch for PRs | `main` |
| `nudge.*` | When the Nudge shakes and plays | all on |
| `audit.enabled` | Audit log in `logs/audit.jsonl` | `true` |

Theme, language, last project and checked files are saved automatically in `workspace_state.json`.

## 4. The two windows

As in Messenger, there are two windows: the **contact list**, which is the main window, and the **conversation
window**, which opens when you click a contact or when a message arrives (for instance after connecting a folder).
Closing the conversation only hides it; closing the contact list quits the application.

> Screenshots 01 to 11 in this manual come from the previous single-window version. Buttons and texts are the same;
> only their distribution between the two windows changed.

### Contact list

![Contact list](screenshots/12-lista-contactos-msn.png)

- **Header:** your avatar, your status (*Online*, *Coding*, *Away*) and the active folder as personal message. It
  stays visible on all three tabs.
- **Connect local folder** (Ctrl+O) and **Connect GitHub** (Ctrl+G).
- **Contacts:** the collapsible **AI contacts** group: *Claude Opus - Architect* (design and changes), *Claude Opus -
  Zero-GC Reviewer* (performance and security) and *Claude Sonnet - Tests* (xUnit tests). Each one adds its own
  System Prompt to the package. One click opens its conversation.
- **Files:** the project tree with checkboxes.
- **Claude:** your plan, claude.ai shortcuts and your Projects.
- **Footer:** the **Theme** and **Language** selectors.

### Conversation window

![Conversation window](screenshots/13-ventana-conversacion.png)

| Button | What it does |
|---|---|
| **Copy Claude Pro package** | Put context + request on the clipboard and open Claude |
| **Paste reply and patch** | Read Claude's reply and preview the changes |
| **Build project (dotnet build)** | Build the connected project |
| **Reset chat (carry summary)** | Start a new chat carrying a summary of the current one |

Below are the conversation with the contact (their avatar top right, yours bottom right), the request box, **Copy
package** and **Nudge**. The Nudge shakes the whole window, like the original; on Wayland, where the system does not
let applications move windows, it shakes the content.

**Status bar:** traffic light and estimated tokens, savings percentage, full files and map files.

Each button's shortcut works in the window that contains it.

## 5. Connecting a local folder

1. Click **Connect local folder** and choose the project's root folder (where the `.csproj` or `project.godot` is).
2. The chat confirms: *Project connected: path (N useful files, M skipped).*
3. Open the **Files** tab:

![Files tab](screenshots/02-archivos.png)

| Column | Meaning |
|---|---|
| **Send in full** | The whole file travels in the package. Check **only** what Claude must modify or read in detail. |
| **Map** | Folders included in the Signature Map. None checked = whole project. Useful in large projects to focus on one area. |

**The traffic light** (status bar) estimates the package tokens in real time:

- 🟢 Green: under 5,000 tokens. Ideal.
- 🟠 Amber: under 25,000. Acceptable; check whether some checked file is unnecessary.
- 🔴 Red: 25,000 or more. Uncheck files or limit the map by folder.

**What is the Signature Map?** An index of the public classes, methods and properties of every `.cs` file, without
the code inside. With it Claude knows what exists and where, doesn't invent methods, and can ask you for a file by path.

## 6. The token-saving workflow

1. Pick an **AI contact** in the Contacts tab.
2. Type the request in the box at the bottom (be specific: what you want and in which files).
3. Click **Copy package** (or **Copy Claude Pro package**). The chat shows the tokens and savings.
4. In claude.ai, paste with `Ctrl+V` and send.
5. Claude answers with blocks like this:

   ```text
   FILE: src/Player.cs
   <<<<<<< SEARCH
       public void Damage(int amount) { _hp -= amount; }
   =======
       public void Damage(int amount) { _hp = System.Math.Max(0, _hp - amount); }
   >>>>>>> REPLACE
   ```

6. Copy the **whole** reply (claude.ai's copy button on the message works) and click **Paste reply and patch**.
7. Review the **Patch** card in red (removed) and green (added):

![Patch preview](screenshots/06-tema-oscuro-parche.png)

8. Keep **Build afterwards (rollback on failure)** checked and click **Apply all**.
   - If it builds: *Patch applied and built in X s* and the Nudge plays. **Undo** becomes available.
   - If it doesn't: every file goes back to its previous state and you see the exact compiler error. Paste it into
     claude.ai so Claude fixes it.

![Rollback after a build error](screenshots/05-rollback-compilacion.png)

**Golden rules**

- All or nothing: if a single block doesn't match, no file is written.
- If you edited a file after seeing the preview, CLM detects it and won't overwrite it.
- **Discard** closes the card without touching anything.
- Claude can only write **inside** the project folder. Paths like `../` are blocked and logged.

## 7. Long sessions: map in the Project and reset with summary

### Map as Project knowledge (recommended)

1. In claude.ai, create a **Project** for your repository.
2. In CLM, **Files** tab → **Export map**. `project_map.md` is created and copied to the clipboard.
3. Upload it to the claude.ai Project **knowledge**.
4. Check **Map already uploaded to claude.ai Project**. From then on each package carries only your request and the
   checked files.
5. When public signatures change (new or renamed classes or methods…), CLM warns: *Public signatures changed: export
   and upload the map again.* Editing only the code inside a method doesn't require re-uploading.

### Map as knowledge vs uploading every file

| | Map + checked files | Every file as knowledge |
|---|---|---|
| Size | ~10 % of the project (≈8,600 vs ≈86,000 tokens on the CLM repo) | 100 % |
| What Claude sees | Everything that exists and where; full code only for checked files | All the code |
| Cost per message | Low: your usage limit lasts much longer | High: the limit runs out sooner |
| Updating | Only when public signatures change (CLM warns you) | After every patch, or Claude works on stale code and SEARCH blocks fail |
| When to use | Default: long sessions, branches, medium and large projects | Small, stable projects |

If Claude needs a file you didn't check, it will ask for it by path: check it and copy the package again.

### Reset chat (carry summary)

As a chat grows, every new message drags the whole history along. To cut it:

1. Click **Reset chat (carry summary)** → **Copy summary request**.
2. Paste it into the **current** claude.ai chat. Claude returns a short summary (goal, decisions, files, status and
   next steps).
3. Paste that summary into the box and click **Reset chat**.
4. Open a **new** chat in claude.ai (inside the same Project). The first package will carry the summary.

## 8. The Claude tab and active Projects

![Claude tab](screenshots/07-noche-oled-cuenta-claude.png)

- **Claude Pro · session in your browser:** a reminder that CLM never signs in. The plan name comes from `claude_plan`.
- **Open claude.ai** and **Settings and usage** (to check your plan and how much of your limit is left).
- **Open the browser when copying the package:** turn it off if you prefer pasting into a tab you already have open.
- **Active claude.ai Projects:** add each Project's name and URL (copy it from the browser bar,
  `https://claude.ai/project/…`). With **Link to the current folder**, copying a package from that folder opens its
  Project directly. **Remove from list** only removes it from CLM.
- **Recent local projects:** click to reopen a folder. The **✕** button (*Remove from recents*) removes it from the
  list only: the folder and its files stay untouched on disk, and you can open it again with **Connect local
  folder**. If it was the last folder opened, it no longer reopens at startup. The folder that is open right now
  cannot be removed (its ✕ is disabled): open another one first.

Only `https://claude.ai` URLs are accepted; anything else is rejected.

## 9. Examples: side A (CLM) vs side B (claude.ai)

### Working session

| Side A · CLM | Side B · claude.ai |
|---|---|
| Open CLM: project, checked files, contact, theme and language are restored. | The Project already has `project_map.md` as knowledge. |
| Files tab: check only what you'll touch. The traffic light shows the size. | — |
| Type the request and click **Copy package**. | Paste and send. Claude answers with SEARCH/REPLACE blocks. |
| **Paste reply and patch** → review → **Apply all** (builds or rolls back). | — |
| Repeat. When done: **Connect GitHub** → commit, push and PR. | — |

### A single request ("health must not go below 0")

| Side A · CLM | Side B · claude.ai |
|---|---|
| *Architect* contact. Check `Player.cs`. Request: "Health must not go below 0; add `IsAlive`". **Copy package** (~1,500 tokens). | Paste. Claude returns only the block for `Player.cs`. |
| Paste the reply → red/green → **Apply all** → builds → Nudge. | — |

### Project review

| Side A · CLM | Side B · claude.ai |
|---|---|
| *Zero-GC Reviewer* contact. Check no files (or limit the map to `scripts/core`). Request: "Review avoidable allocations and security risks; tell me which files you want to see in full". | Claude analyses the map and asks for specific files by path. |
| Check those files and copy the package again. | Claude answers with findings and fix blocks. |
| Apply the patches as usual. | — |

### New feature (save system)

| Side A · CLM | Side B · claude.ai |
|---|---|
| *Architect* contact. Check the files it must integrate with. Request: "Design a JSON save system; create the new files". | Claude answers with **create** blocks (empty SEARCH) and modifications. |
| The preview shows new files in green tagged *create*. Apply and build. | — |
| Switch to *Sonnet - Tests*, check the new files and ask for tests. | Claude creates the tests under `tests/`. |
| If the chat grows long: **Reset chat (carry summary)**. | Continue in a new chat in the same Project. |

## 10. GitHub: commit, push and Pull Request

![GitHub dialog](screenshots/08-dialogo-github.png)

**Set up the token (once)**

1. Click **Connect GitHub** → **Create token**. GitHub opens.
2. Create a *fine-grained* token limited to your repositories, with **Contents** and **Pull requests** set to
   *read and write*, and an expiry date.
3. Paste it and click **Save token**. You'll see *Connected as @your-user*.

The token is stored **encrypted** in your user folder (`credentials.secret.json`), never in the project. To remove
it: **Sign out of GitHub**.

**Publishing changes**

1. CLM detects the repository (`origin` must be `https://github.com/user/repo`) and the current branch.
2. The **Changes** list comes pre-filtered:
   - Checked: relevant files (`.cs`, `.tscn`, `.json`, `.md`, `.csproj`, `.tres`, `.csv`…) and the `.uid` of those files.
   - Greyed out and excluded: orphan `.uid` files (their file no longer exists).
   - Unchecked: other files (you can check them yourself).
3. Review **Branch** (defaults to `clm/date-time`), **PR base**, **Message** (also the PR title) and the optional
   description. Check **Open as draft** if you like.
4. **Commit only** creates the branch and the local commit. **Commit, push & open PR** also pushes the branch,
   creates the Pull Request and opens it in the browser.

## 11. The Nudge

The **Nudge** button shakes the window and plays a chime, just like the classic Messenger. It also fires by itself
when a build finishes and when a patch is applied, so you can look elsewhere while you wait. Configure it under
`nudge` (`enabled`, `on_build_finished`, `on_patch_applied`, `play_sound`).

## 12. Themes and languages

In the status bar, bottom right:

- **Windows XP theme:** the look of MSN Messenger 7 with the Luna style: lavender blue background, nearly square
  corners, blue-grey borders and an orange highlight on hover.

  ![Windows XP theme](screenshots/15-tema-xp-conversacion.png)
- **Theme:** *Light (Aero)* (WLM Classic Daylight), *Dark* (Dark Slate, cyan accents) and *OLED night* (pure black, amber
  accents for night work). Switches instantly, no restart.
- **Language:** Español, English and Français. Also instant.

Both are remembered for next time.

![OLED night in French](screenshots/09-noche-frances.png)

## 13. Customizing AI contacts

Copy `config/system_prompts.json` into your user folder and edit it while the app is closed. Each contact has `id`,
`display_name`, `model_hint`, `status_message`, `avatar_color` and `system_prompt`. You can add more contacts (for
example "Claude - Docs"). New contacts are shown with the text you write; the three built-in ones are translated
automatically.

Keep, in every `system_prompt`, the instruction to answer **only with diff-protocol blocks**: that is what keeps
replies short.

## 14. Troubleshooting

| Message or symptom | Cause | Fix |
|---|---|---|
| *The clipboard is empty: copy Claude's reply first.* | The reply wasn't copied | Copy the whole reply in claude.ai and click **Paste reply and patch** again |
| *Some blocks can't be applied: nothing will be written.* | A SEARCH doesn't match (Claude worked on stale code) or appears more than once | Check that file under **Send in full**, copy the package again and ask Claude to redo that block. If you use the map in the Project, check it isn't stale |
| *El archivo ya existe…* (file already exists) | Claude tried to create an existing file | Ask it to modify the file with SEARCH/REPLACE |
| *Ruta rechazada (OutsideRoot / Rooted…)* (path rejected) | The reply pointed outside the project | Expected: CLM blocks it for safety. Ask Claude for project-relative paths |
| Rollback after **Apply all** | The patch doesn't build | Paste the error shown by CLM into claude.ai and apply the fix |
| *dotnet was not found…* | .NET 10 SDK missing or not on PATH | Install it and restart CLM. You can also uncheck **Build afterwards** |
| *git was not found…* | Git missing or not on PATH | Install Git 2.31+ |
| *This folder is not a Git repository.* | The folder has no `.git` | Run `git init` or connect the repository's root folder |
| *The 'origin' remote is not an HTTPS github.com repository…* | `origin` is SSH or another server | Local commits only, or switch to HTTPS: `git remote set-url origin https://github.com/user/repo.git` |
| *The token doesn't work…* / 401 or 403 errors | Expired token or missing permissions | Create a new one with **Contents** and **Pull requests** read and write |
| *The configured Claude URL is not https://claude.ai…* | Mistyped URL in settings or in a Project | Fix `claude_web_url`, `claude_project_url` or the Project URL |
| *Public signatures changed: export and upload the map again.* | The Project map is stale | **Export map** and replace the file in the Project knowledge |
| Red traffic light | Too many full files or map too large | Uncheck files or limit the map by folder; upload the map to the Project |
| claude.ai asks you to sign in | No session in that browser | Sign in to claude.ai; CLM needs nothing else |
| The Nudge is silent | Sound off or no audio device | Check `nudge.play_sound` and the system audio |

Per-block patch errors (such as the two above) come from the patch engine and are currently shown in Spanish.

**Audit log:** `logs/audit.jsonl` in your user folder records patches, builds, Git and security events (never the
token). Its format is described in [CHANGELOG.md](CHANGELOG.md#especificación-del-registro-de-auditoría).

## 15. Optional API mode (paid)

![Paid credits warning](screenshots/10-aviso-creditos-api.png)

CLM's normal workflow is copy and paste with Claude Pro. If you want replies to arrive **straight in the CLM chat**,
with no copy and paste, you can turn on API mode. It is **off by default** and changes nothing in the Pro workflow:
**Copy package** works as before.

> **It costs money on top of your subscription.** The Anthropic API is billed per use with credits from the
> Anthropic Console (platform.claude.com), not through your Pro plan. Every send may use credits.

### Turning it on

1. Create a key in the Anthropic Console (*API keys*) and add credit to the account.
2. In CLM, **Claude** tab → **Anthropic API (optional)**: paste the key and click **Save key**. It is stored encrypted
   in your user folder (like the GitHub token), never in `messenger_settings.json`. **Delete key** removes it from
   this computer.
3. Turn on **Use the API**. The paid credits warning appears with three buttons:
   - **OK:** continue; you'll be warned again next time.
   - **OK and don't show again:** continue and stop warning (tick **Always warn about paid credits** to bring it back).
   - **Cancel:** nothing is turned on.

The same warning appears every time you click **Send via API**, unless you chose not to see it again.

### Using it

Type your request and click **Send via API** (below *Copy package*). While it waits, the button becomes **Cancel
sending**. The reply shows up in the chat as if you had pasted it: if it contains change blocks, you get the same
red/green card with **Apply all**, build and rollback.

![API reply with its cost](screenshots/11-modo-api-respuesta.png)

Each reply is followed by a cost line: model, input tokens (and how many came from the cache), output tokens, the
message's estimated cost and the session total. The total also appears in the Claude tab. It is an estimate based on
the prices in `messenger_settings.json`; the real bill is in the Anthropic Console.

### How it saves tokens

- The **Signature Map** and the contact's instructions go into the **prompt cache**: the first send writes them
  (slightly more expensive than normal input) and later sends, within about 5 minutes of each other, read them at 5%
  of the price.
- Each message only adds the ticked files and the request. The API conversation remembers previous turns (up to
  `max_conversation_turns`) so you can say "it doesn't build, fix it".
- Switching contact or model, or a change in the map, starts a new API conversation (the chat tells you). **Reset
  chat** clears it too.
- In API mode the map always travels through the API, even if the claude.ai Project map is turned on.

### Models and settings

Each contact names its model in `api_model` (`system_prompts.json`): both Opus contacts use `claude-opus-5-5` and
*Sonnet - Tests* uses `claude-sonnet-5-5`. In `messenger_settings.json` → `anthropic_api`:

| Key | Default | What it does |
|---|---|---|
| `enabled` | `false` | API mode on |
| `cost_warning_dismissed` | `false` | `true` after "OK and don't show again" |
| `base_url` | `https://api.anthropic.com` | HTTPS only (HTTP only to this computer, for testing) |
| `default_model` | `claude-opus-5-5` | Model for contacts without `api_model` |
| `max_tokens` | `16000` | Reply cap |
| `effort` | `medium` | `low`, `medium`, `high`, `xhigh` or `max`: more effort, better replies and more tokens |
| `refusal_fallback` | `true` | If a safety filter declines the request, Anthropic retries it on another model; both attempts are billed and added to the counter |
| `max_conversation_turns` | `12` | Turns remembered before starting over |
| `prices` | 2026-12 rates | USD per million tokens (`input`, `output`, `cache_write`, `cache_read`) for the counter |

### API mode errors

| Message | Cause | Fix |
|---|---|---|
| *Save your API key in the Claude tab…* | No key | Save it under **Anthropic API (optional)** |
| *the key is invalid or was revoked* | Wrong key or deleted in the Console | Create a new one and save it |
| *rate limit reached* | Request limit or no credit | Wait or add credit in the Console |
| *the service is overloaded* | Error 529 | Send again in a while |
| *Claude declined the request…* | Safety filter | Rephrase the request or use the Pro workflow |
| *The reply hit the token limit…* | `max_tokens` too low | Raise it or ask for smaller changes |
| *base_url must be HTTPS…* | `base_url` points to HTTP | Set it back to `https://api.anthropic.com` |

---

## 16. Shortcuts, file filter and error recovery

### Keyboard shortcuts

| Shortcut | Action |
|---|---|
| Ctrl+O | Connect local folder |
| Ctrl+G | Connect GitHub |
| Ctrl+Shift+C | Copy Claude Pro package |
| Ctrl+Shift+V | Paste reply and patch |
| Ctrl+B | Build project |
| F5 | Refresh the file list |
| Ctrl+Enter (in the request box) | Copy the package, or send it through the API when API mode is on |

On macOS use Cmd instead of Ctrl.

### Files tab

- **Filter by name or path:** type part of a name and only matching files stay visible, with their folders
  expanded. The filter never changes a checkbox; clearing it puts the folders back as they were.
- **Uncheck all:** unchecks every file. Map folders are left as they are.
- **Refresh (F5):** re-reads the folder after you add, delete or change files outside the application. Your
  checkboxes and expanded folders are kept.

### When patching goes wrong

| What you see | What happened | What to do |
|---|---|---|
| *Bloque SEARCH/REPLACE sin cerrar… la respuesta está cortada* (patch engine messages are in Spanish) | You copied the reply before Claude finished, or Claude hit its limit | Ask Claude to continue or repeat the change and copy the whole reply. Nothing was written |
| The build fails and **Apply all** is still enabled | The files were restored | Send the error to Claude, or untick *Build afterwards* and apply again if the failure is unrelated to the patch |
| *El archivo no es texto UTF-8…* | The file is binary or uses another encoding | Convert it to UTF-8 or edit it by hand |
| *Wait for the current operation to finish…* | A build, a patch or an API reply is in progress | Wait for it (or cancel the API send) before switching contact or project |
| *ATENCIÓN: no se pudieron restaurar…* | The disk or an antivirus blocked the write during rollback | The message names the folder that still holds the original copies; copy them back by hand |
