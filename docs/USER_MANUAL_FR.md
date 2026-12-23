# Manuel d'utilisation · Claude Live Messenger

Version 0.1.0 · Windows et Linux · [Español](USER_MANUAL_ES.md) · [English](USER_MANUAL_EN.md)

> Les captures montrent l'interface en espagnol sauf indication contraire ; chaque libellé est donné ci-dessous en
> français. La langue de l'application se change depuis la barre d'état (section 12).

## Sommaire

1. [Présentation et fonctionnement avec Claude Pro](#1-présentation-et-fonctionnement-avec-claude-pro)
2. [Installation](#2-installation)
3. [Configuration initiale](#3-configuration-initiale)
4. [Les deux fenêtres](#4-les-deux-fenêtres)
5. [Connecter un dossier local](#5-connecter-un-dossier-local)
6. [Le flux d'économie de jetons](#6-le-flux-déconomie-de-jetons)
7. [Sessions longues : carte dans le Projet et réinitialisation avec résumé](#7-sessions-longues--carte-dans-le-projet-et-réinitialisation-avec-résumé)
8. [L'onglet Claude et les Projets actifs](#8-longlet-claude-et-les-projets-actifs)
9. [Exemples : côté A (CLM) et côté B (claude.ai)](#9-exemples--côté-a-clm-et-côté-b-claudeai)
10. [GitHub : commit, push et Pull Request](#10-github--commit-push-et-pull-request)
11. [Le Wizz](#11-le-wizz)
12. [Thèmes et langues](#12-thèmes-et-langues)
13. [Personnaliser les contacts IA](#13-personnaliser-les-contacts-ia)
14. [Résolution des erreurs fréquentes](#14-résolution-des-erreurs-fréquentes)
15. [Mode API facultatif (payant)](#15-mode-api-facultatif-payant)
16. [Raccourcis, filtre de fichiers et récupération après erreur](#16-raccourcis-filtre-de-fichiers-et-récupération-après-erreur)

---

## 1. Présentation et fonctionnement avec Claude Pro

Claude Live Messenger (CLM) prépare le strict nécessaire de votre projet pour Claude, le place dans le presse-papiers
pour que vous le colliez dans **claude.ai**, puis applique en toute sécurité les modifications renvoyées par Claude.

- **Il ne se connecte jamais à Claude et ne lit pas votre compte.** Il s'appuie sur la session claude.ai déjà ouverte
  dans votre navigateur. Sans session, claude.ai vous demandera de vous connecter au moment de coller ; CLM fonctionne
  de la même façon.
- **Par défaut, il n'utilise pas l'API d'Anthropic** et ne consomme aucun crédit : tout passe par votre forfait Pro
  (ou supérieur). Le [mode API](#15-mode-api-facultatif-payant) est facultatif, payant à part et désactivé par défaut.
- **Votre forfait et votre utilisation** se consultent dans claude.ai → *Paramètres → Utilisation*. L'onglet
  **Claude** de CLM propose un bouton direct.

Chaque cycle comporte deux côtés :

- **Côté A, CLM :** vous choisissez les fichiers, écrivez la demande et copiez le paquet ; ensuite vous collez la
  réponse, vérifiez et appliquez.
- **Côté B, claude.ai :** vous collez le paquet, Claude répond avec des blocs de modification, vous copiez la réponse.

L'ordre d'ouverture n'a pas d'importance. Si vous ouvrez CLM d'abord, copier le paquet ouvre le navigateur
automatiquement (si l'option est active). Si claude.ai est déjà ouvert, désactivez *Ouvrir le navigateur en copiant
le paquet* et collez dans votre onglet.

## 2. Installation

**Prérequis**

| Logiciel | Version | Obligatoire |
|---|---|---|
| Godot Engine **.NET** | 4.8 | Oui, pour lancer depuis les sources (inutile avec un exécutable exporté) |
| SDK .NET | 10.0 | Oui pour compiler CLM, et pour que CLM compile **vos** projets après un patch |
| Git | 2.31 ou plus | Uniquement pour commit, push et PR |
| Navigateur connecté à claude.ai | — | Oui |

**Depuis les sources**

1. Décompressez l'archive.
2. Dans le dossier, exécutez `dotnet build ClaudeLiveMessenger.csproj`.
3. Ouvrez le dossier avec Godot 4.8 .NET et appuyez sur **F5** (ou lancez `godot --path .`).

**Créer un exécutable**

Dans Godot, *Projet → Exporter…*, choisissez **Windows Desktop** ou **Linux** puis *Exporter le projet*. Il faut
les modèles d'exportation de Godot 4.8 .NET (*Éditeur → Gérer les modèles d'exportation*).

## 3. Configuration initiale

CLM fonctionne sans réglage. Les paramètres se trouvent dans votre dossier utilisateur :

- Windows : `%APPDATA%\Godot\app_userdata\Claude Live Messenger\`
- Linux : `~/.local/share/godot/app_userdata/Claude Live Messenger/`

En l'absence de `messenger_settings.json` à cet endroit, les valeurs de `config/messenger_settings.json` sont
utilisées. Pour modifier un réglage, copiez ce fichier en entier dans votre dossier utilisateur et éditez-le
application fermée.

| Réglage | Rôle | Par défaut |
|---|---|---|
| `claude_web_url` | Page ouverte à la copie quand aucun Projet n'est lié | `https://claude.ai/new` |
| `claude_project_url` | URL d'un Projet claude.ai par défaut (facultatif) | vide |
| `claude_plan` | Nom du forfait affiché dans l'onglet Claude | `Pro` |
| `auto_open_browser` | Ouvrir le navigateur en copiant le paquet (aussi dans l'onglet Claude) | `true` |
| `token_thresholds` | Limites vert/ambre du feu tricolore | 5000 / 25000 |
| `packer.max_file_bytes` | Les fichiers plus gros ne sont jamais envoyés en entier | 256 Kio |
| `packer.ignored_directories` / `ignored_extensions` | Bruit non indexé | `.godot`, `bin`, `obj`, `.uid`… |
| `build.timeout_seconds` | Durée maximale de `dotnet build` | 300 |
| `git.default_base_branch` | Branche de base des PR | `main` |
| `nudge.*` | Quand le Wizz vibre et sonne | tout activé |
| `audit.enabled` | Journal d'audit dans `logs/audit.jsonl` | `true` |

Le thème, la langue, le dernier projet et les fichiers cochés sont enregistrés automatiquement dans
`workspace_state.json`.

## 4. Les deux fenêtres

Comme dans Messenger, il y a deux fenêtres : la **liste de contacts**, qui est la fenêtre principale, et la
**fenêtre de conversation**, qui s'ouvre quand vous cliquez sur un contact ou quand un message arrive (par exemple
après la connexion d'un dossier). Fermer la conversation ne fait que la masquer ; fermer la liste de contacts quitte
l'application.

> Les captures 01 à 11 de ce manuel viennent de la version précédente, à fenêtre unique. Les boutons et les textes
> sont les mêmes ; seule leur répartition entre les deux fenêtres a changé.

### Liste de contacts

![Liste de contacts](screenshots/12-lista-contactos-msn.png)

- **En-tête :** votre avatar, votre statut (*En ligne*, *En train de coder*, *Absent*) et le dossier actif comme
  message personnel. Il reste visible dans les trois onglets.
- **Connecter un dossier local** (Ctrl+O) et **Connecter GitHub** (Ctrl+G).
- **Contacts :** le groupe repliable **Contacts IA** : *Claude Opus - Architecte* (conception et modifications),
  *Claude Opus - Réviseur Zero-GC* (performances et sécurité) et *Claude Sonnet - Tests* (tests xUnit). Chacun ajoute
  son propre System Prompt au paquet. Un clic ouvre sa conversation.
- **Fichiers :** l'arborescence du projet avec des cases à cocher.
- **Claude :** votre forfait, les raccourcis vers claude.ai et vos Projets.
- **Pied :** les sélecteurs de **Thème** et de **Langue**.

### Fenêtre de conversation

![Fenêtre de conversation](screenshots/13-ventana-conversacion.png)

| Bouton | Action |
|---|---|
| **Copier le paquet Claude Pro** | Place contexte + demande dans le presse-papiers et ouvre Claude |
| **Coller la réponse et patcher** | Lit la réponse de Claude et prévisualise les modifications |
| **Compiler le projet (dotnet build)** | Compile le projet connecté |
| **Réinitialiser le chat (hériter du résumé)** | Démarre un nouveau chat avec un résumé de l'actuel |

En dessous se trouvent la conversation avec le contact (son avatar en haut à droite, le vôtre en bas), la zone de
demande, **Copier le paquet** et **Wizz**. Le Wizz secoue toute la fenêtre, comme l'original ; sous Wayland, où le
système n'autorise pas le déplacement des fenêtres, il secoue son contenu.

**Barre d'état :** feu tricolore et jetons estimés, pourcentage d'économie, fichiers complets et fichiers de la carte.

Le raccourci de chaque bouton fonctionne dans la fenêtre qui le contient.

## 5. Connecter un dossier local

1. Cliquez sur **Connecter un dossier local** et choisissez le dossier racine du projet (celui du `.csproj` ou de
   `project.godot`).
2. Le chat confirme : *Projet connecté : chemin (N fichiers utiles, M ignorés).*
3. Ouvrez l'onglet **Fichiers** :

![Onglet Fichiers](screenshots/02-archivos.png)

| Colonne | Signification |
|---|---|
| **Envoyer en entier** | Le fichier complet part dans le paquet. Cochez **uniquement** ce que Claude doit modifier ou lire en détail. |
| **Carte** | Dossiers inclus dans la Carte des signatures. Aucun coché = tout le projet. Utile dans les gros projets pour cibler une zone. |

**Le feu tricolore** (barre d'état) estime les jetons du paquet en temps réel :

- 🟢 Vert : moins de 5 000 jetons. Idéal.
- 🟠 Ambre : moins de 25 000. Acceptable ; vérifiez si un fichier coché est superflu.
- 🔴 Rouge : 25 000 ou plus. Décochez des fichiers ou limitez la carte par dossier.

**Qu'est-ce que la Carte des signatures ?** Un index des classes, méthodes et propriétés publiques de tous les `.cs`,
sans le code interne. Grâce à elle, Claude sait ce qui existe et où, n'invente pas de méthodes et peut vous demander
un fichier par son chemin.

## 6. Le flux d'économie de jetons

1. Choisissez un **contact IA** dans l'onglet Contacts.
2. Écrivez la demande dans la zone du bas (précise : ce que vous voulez et dans quels fichiers).
3. Cliquez sur **Copier le paquet** (ou **Copier le paquet Claude Pro**). Le chat affiche les jetons et l'économie.
4. Dans claude.ai, collez avec `Ctrl+V` et envoyez.
5. Claude répond avec des blocs comme celui-ci :

   ```text
   FILE: src/Player.cs
   <<<<<<< SEARCH
       public void Damage(int amount) { _hp -= amount; }
   =======
       public void Damage(int amount) { _hp = System.Math.Max(0, _hp - amount); }
   >>>>>>> REPLACE
   ```

6. Copiez **toute** la réponse (le bouton de copie du message dans claude.ai convient) et cliquez sur **Coller la
   réponse et patcher**.
7. Vérifiez la carte **Patch** en rouge (supprimé) et vert (ajouté) :

![Aperçu du patch](screenshots/06-tema-oscuro-parche.png)

8. Laissez **Compiler ensuite (retour arrière en cas d'échec)** coché et cliquez sur **Tout appliquer**.
   - Si la compilation réussit : *Patch appliqué et compilé en X s* et le Wizz retentit. **Annuler** devient disponible.
   - Sinon : tous les fichiers reviennent à leur état précédent et vous voyez l'erreur exacte du compilateur.
     Collez-la dans claude.ai pour que Claude la corrige.

![Retour arrière après une erreur de compilation](screenshots/05-rollback-compilacion.png)

**Règles d'or**

- Tout ou rien : si un seul bloc ne correspond pas, aucun fichier n'est écrit.
- Si vous avez modifié un fichier après l'aperçu, CLM le détecte et ne l'écrase pas.
- **Ignorer** ferme la carte sans rien toucher.
- Claude ne peut écrire **qu'à l'intérieur** du dossier du projet. Les chemins comme `../` sont bloqués et journalisés.

## 7. Sessions longues : carte dans le Projet et réinitialisation avec résumé

### La carte comme connaissance du Projet (recommandé)

1. Dans claude.ai, créez un **Projet** pour votre dépôt.
2. Dans CLM, onglet **Fichiers** → **Exporter la carte**. `project_map.md` est créé et copié dans le presse-papiers.
3. Téléversez-le dans les **connaissances** du Projet claude.ai.
4. Cochez **Carte déjà téléversée dans le Projet claude.ai**. Dès lors, chaque paquet ne contient que votre demande
   et les fichiers cochés.
5. Quand des signatures publiques changent (classes ou méthodes nouvelles ou renommées…), CLM prévient : *Des
   signatures publiques ont changé : exportez et téléversez à nouveau la carte.* Modifier uniquement le code interne
   d'une méthode n'oblige pas à la téléverser de nouveau.

### Carte comme connaissance ou tous les fichiers

| | Carte + fichiers cochés | Tous les fichiers comme connaissance |
|---|---|---|
| Taille | ~10 % du projet (≈8 600 contre ≈86 000 jetons sur le dépôt de CLM) | 100 % |
| Ce que voit Claude | Tout ce qui existe et où ; le code complet seulement des fichiers cochés | Tout le code |
| Coût par message | Faible : votre limite d'utilisation dure bien plus longtemps | Élevé : la limite s'épuise plus vite |
| Mise à jour | Seulement quand les signatures publiques changent (CLM vous prévient) | Après chaque patch, sinon Claude travaille sur du code périmé et les SEARCH échouent |
| Quand l'utiliser | Par défaut : sessions longues, branches, projets moyens et grands | Petits projets stables |

Si Claude a besoin d'un fichier non coché, il le demandera par son chemin : cochez-le et copiez de nouveau le paquet.

### Réinitialiser le chat (hériter du résumé)

Quand un chat s'allonge, chaque nouveau message traîne tout l'historique. Pour couper :

1. Cliquez sur **Réinitialiser le chat (hériter du résumé)** → **Copier la demande de résumé**.
2. Collez-la dans le chat **actuel** de claude.ai. Claude renvoie un résumé court (objectif, décisions, fichiers,
   état et prochaines étapes).
3. Collez ce résumé dans la zone et cliquez sur **Réinitialiser le chat**.
4. Ouvrez un **nouveau** chat dans claude.ai (dans le même Projet). Le premier paquet contiendra le résumé.

## 8. L'onglet Claude et les Projets actifs

![Onglet Claude](screenshots/07-noche-oled-cuenta-claude.png)

- **Claude Pro · session dans votre navigateur :** rappel que CLM ne se connecte jamais. Le nom du forfait vient de
  `claude_plan`.
- **Ouvrir claude.ai** et **Paramètres et utilisation** (pour voir votre forfait et ce qu'il reste de votre limite).
- **Ouvrir le navigateur en copiant le paquet :** désactivez-le si vous préférez coller dans un onglet déjà ouvert.
- **Projets claude.ai actifs :** ajoutez le nom et l'URL de chaque Projet (copiez-la depuis la barre du navigateur,
  `https://claude.ai/project/…`). Avec **Lier au dossier actuel**, copier le paquet de ce dossier ouvre directement
  son Projet. **Retirer de la liste** le supprime uniquement de CLM.
- **Projets locaux récents :** cliquez pour rouvrir un dossier. Le bouton **✕** (*Retirer des récents*) le retire
  uniquement de la liste : le dossier et ses fichiers restent intacts sur le disque et vous pouvez le rouvrir avec
  **Connecter un dossier local**. S'il s'agissait du dernier dossier ouvert, il ne se rouvre plus au démarrage. Le
  dossier ouvert en ce moment ne peut pas être retiré (son ✕ est désactivé) : ouvrez-en un autre d'abord.

Seules les URL `https://claude.ai` sont acceptées ; toute autre est refusée.

## 9. Exemples : côté A (CLM) et côté B (claude.ai)

### Session de travail

| Côté A · CLM | Côté B · claude.ai |
|---|---|
| Vous ouvrez CLM : projet, fichiers cochés, contact, thème et langue sont restaurés. | Le Projet contient déjà `project_map.md` dans ses connaissances. |
| Onglet Fichiers : cochez seulement ce que vous allez toucher. Le feu indique la taille. | — |
| Écrivez la demande et cliquez sur **Copier le paquet**. | Collez et envoyez. Claude répond avec des blocs SEARCH/REPLACE. |
| **Coller la réponse et patcher** → vérifiez → **Tout appliquer** (compile ou revient en arrière). | — |
| Recommencez. À la fin : **Connecter GitHub** → commit, push et PR. | — |

### Une demande ponctuelle (« la vie ne doit pas passer sous 0 »)

| Côté A · CLM | Côté B · claude.ai |
|---|---|
| Contact *Architecte*. Cochez `Player.cs`. Demande : « La vie ne doit pas passer sous 0 ; ajoute `IsAlive` ». **Copier le paquet** (~1 500 jetons). | Collez. Claude renvoie uniquement le bloc de `Player.cs`. |
| Collez la réponse → rouge/vert → **Tout appliquer** → compile → Wizz. | — |

### Revue du projet

| Côté A · CLM | Côté B · claude.ai |
|---|---|
| Contact *Réviseur Zero-GC*. Aucun fichier coché (ou carte limitée à `scripts/core`). Demande : « Passe en revue les allocations évitables et les risques de sécurité ; dis-moi quels fichiers tu veux voir en entier ». | Claude analyse la carte et demande des fichiers précis par chemin. |
| Cochez ces fichiers et copiez de nouveau le paquet. | Claude répond avec ses constats et des blocs de correction. |
| Appliquez les patchs comme d'habitude. | — |

### Nouvelle fonctionnalité (système de sauvegarde)

| Côté A · CLM | Côté B · claude.ai |
|---|---|
| Contact *Architecte*. Cochez les fichiers avec lesquels il doit s'intégrer. Demande : « Conçois un système de sauvegarde JSON ; crée les nouveaux fichiers ». | Claude répond avec des blocs de **création** (SEARCH vide) et des modifications. |
| L'aperçu montre les nouveaux fichiers en vert avec l'étiquette *créer*. Appliquez, ça compile. | — |
| Passez à *Sonnet - Tests*, cochez les nouveaux fichiers et demandez les tests. | Claude crée les tests sous `tests/`. |
| Si le chat s'allonge : **Réinitialiser le chat (hériter du résumé)**. | Continuez dans un nouveau chat du même Projet. |

## 10. GitHub : commit, push et Pull Request

![Fenêtre GitHub](screenshots/08-dialogo-github.png)

**Préparer le jeton (une fois)**

1. Cliquez sur **Connecter GitHub** → **Créer un jeton**. GitHub s'ouvre.
2. Créez un jeton *fine-grained* limité à vos dépôts, avec **Contents** et **Pull requests** en *lecture et
   écriture*, et une date d'expiration.
3. Collez-le et cliquez sur **Enregistrer le jeton**. Vous verrez *Connecté en tant que @votre-compte*.

Le jeton est stocké **chiffré** dans votre dossier utilisateur (`credentials.secret.json`), jamais dans le projet.
Pour le supprimer : **Se déconnecter de GitHub**.

**Publier les modifications**

1. CLM détecte le dépôt (`origin` doit être `https://github.com/utilisateur/depot`) et la branche actuelle.
2. La liste **Modifications** est déjà filtrée :
   - Cochés : fichiers pertinents (`.cs`, `.tscn`, `.json`, `.md`, `.csproj`, `.tres`, `.csv`…) et les `.uid` de ces fichiers.
   - Grisés et exclus : `.uid` orphelins (leur fichier n'existe plus).
   - Non cochés : autres fichiers (vous pouvez les cocher).
3. Vérifiez **Branche** (par défaut `clm/date-heure`), **Base de la PR**, **Message** (aussi titre de la PR) et la
   description facultative. Cochez **Ouvrir en brouillon** si vous le souhaitez.
4. **Commit seulement** crée la branche et le commit local. **Commit, push et ouvrir la PR** envoie aussi la
   branche, crée la Pull Request et l'ouvre dans le navigateur.

## 11. Le Wizz

Le bouton **Wizz** fait vibrer la fenêtre et joue un son, comme dans le Messenger d'autrefois. Il se déclenche aussi
tout seul à la fin d'une compilation et après l'application d'un patch, pour que vous puissiez faire autre chose en
attendant. Il se règle dans `nudge` (`enabled`, `on_build_finished`, `on_patch_applied`, `play_sound`).

## 12. Thèmes et langues

Dans la barre d'état, en bas à droite :

- **Thème Windows XP :** l'apparence de MSN Messenger 7 avec le style Luna : fond bleu lavande, coins presque
  droits, bordures gris-bleu et surbrillance orange au survol.

  ![Thème Windows XP](screenshots/15-tema-xp-conversacion.png)
- **Thème :** *Clair (Aero)* (WLM Classic Daylight), *Sombre* (Dark Slate, accents cyan) et *Nuit OLED* (noir pur, accents
  ambre pour le travail de nuit). Changement instantané, sans redémarrage.
- **Langue :** Español, English et Français. Instantané également.

Les deux sont mémorisés pour la prochaine fois.

![Nuit OLED en français](screenshots/09-noche-frances.png)

## 13. Personnaliser les contacts IA

Copiez `config/system_prompts.json` dans votre dossier utilisateur et éditez-le application fermée. Chaque contact
possède `id`, `display_name`, `model_hint`, `status_message`, `avatar_color` et `system_prompt`. Vous pouvez en
ajouter (par exemple « Claude - Documentation »). Les nouveaux contacts s'affichent avec le texte que vous écrivez ;
les trois contacts fournis sont traduits automatiquement.

Conservez dans chaque `system_prompt` la consigne de répondre **uniquement avec des blocs du protocole de diff** :
c'est ce qui garde les réponses courtes.

## 14. Résolution des erreurs fréquentes

| Message ou symptôme | Cause | Solution |
|---|---|---|
| *Le presse-papiers est vide : copiez d'abord la réponse de Claude.* | La réponse n'a pas été copiée | Copiez toute la réponse dans claude.ai et cliquez de nouveau sur **Coller la réponse et patcher** |
| *Certains blocs ne peuvent pas être appliqués : rien ne sera écrit.* | Un SEARCH ne correspond pas (Claude a travaillé sur du code périmé) ou apparaît plusieurs fois | Cochez ce fichier dans **Envoyer en entier**, copiez de nouveau le paquet et demandez à Claude de refaire ce bloc. Si vous utilisez la carte dans le Projet, vérifiez qu'elle est à jour |
| *El archivo ya existe…* (fichier déjà existant) | Claude a tenté de créer un fichier existant | Demandez-lui de le modifier avec SEARCH/REPLACE |
| *Ruta rechazada (OutsideRoot / Rooted…)* (chemin refusé) | La réponse visait l'extérieur du projet | Normal : CLM le bloque par sécurité. Demandez à Claude des chemins relatifs au projet |
| Retour arrière après **Tout appliquer** | Le patch ne compile pas | Collez dans claude.ai l'erreur affichée par CLM et appliquez la correction |
| *dotnet est introuvable…* | SDK .NET 10 absent ou hors du PATH | Installez-le et relancez CLM. Vous pouvez aussi décocher **Compiler ensuite** |
| *git est introuvable…* | Git absent ou hors du PATH | Installez Git 2.31+ |
| *Ce dossier n'est pas un dépôt Git.* | Le dossier n'a pas de `.git` | Exécutez `git init` ou connectez le dossier racine du dépôt |
| *Le dépôt distant 'origin' n'est pas un dépôt HTTPS github.com…* | `origin` est en SSH ou sur un autre serveur | Commits locaux uniquement, ou passez en HTTPS : `git remote set-url origin https://github.com/utilisateur/depot.git` |
| *Le jeton ne fonctionne pas…* / erreurs 401 ou 403 | Jeton expiré ou sans les autorisations | Créez-en un autre avec **Contents** et **Pull requests** en lecture et écriture |
| *L'URL Claude configurée n'est pas https://claude.ai…* | URL mal saisie dans les réglages ou dans un Projet | Corrigez `claude_web_url`, `claude_project_url` ou l'URL du Projet |
| *Des signatures publiques ont changé…* | La carte du Projet est périmée | **Exporter la carte** et remplacez le fichier dans les connaissances du Projet |
| Feu rouge | Trop de fichiers complets ou carte trop grande | Décochez des fichiers ou limitez la carte par dossier ; téléversez la carte dans le Projet |
| claude.ai demande de se connecter | Pas de session dans ce navigateur | Connectez-vous à claude.ai ; CLM n'a besoin de rien d'autre |
| Le Wizz est muet | Son désactivé ou aucun périphérique audio | Vérifiez `nudge.play_sound` et l'audio du système |

Les erreurs de bloc du moteur de patch (comme les deux ci-dessus) s'affichent pour l'instant en espagnol.

**Journal d'audit :** `logs/audit.jsonl` dans votre dossier utilisateur enregistre les patchs, les compilations, Git
et les événements de sécurité (jamais le jeton). Son format est décrit dans
[CHANGELOG.md](CHANGELOG.md#especificación-del-registro-de-auditoría).

## 15. Mode API facultatif (payant)

![Avertissement de crédits payants](screenshots/10-aviso-creditos-api.png)

Le flux normal de CLM est le copier-coller avec Claude Pro. Si vous voulez que la réponse arrive **directement dans
le chat** de CLM, sans copier-coller, vous pouvez activer le mode API. Il est **désactivé par défaut** et ne change
rien au flux Pro : **Copier le paquet** fonctionne comme avant.

> **Il coûte de l'argent en plus de votre abonnement.** L'API Anthropic est facturée à l'usage avec les crédits de
> la console Anthropic (platform.claude.com), pas avec votre forfait Pro. Chaque envoi peut consommer des crédits.

### L'activer

1. Créez une clé dans la console Anthropic (*API keys*) et ajoutez du crédit au compte.
2. Dans CLM, onglet **Claude** → **API Anthropic (facultative)** : collez la clé et cliquez sur **Enregistrer la
   clé**. Elle est stockée chiffrée dans votre dossier utilisateur (comme le jeton GitHub), jamais dans
   `messenger_settings.json`. **Supprimer la clé** l'efface de cet ordinateur.
3. Activez **Utiliser l'API**. L'avertissement de crédits payants s'affiche avec trois boutons :
   - **OK :** continue ; vous serez averti la prochaine fois.
   - **OK et ne plus afficher :** continue et n'avertit plus (cochez **Toujours avertir des crédits payants** pour
     le rétablir).
   - **Annuler :** rien n'est activé.

Le même avertissement s'affiche à chaque clic sur **Envoyer via l'API**, sauf si vous avez choisi de ne plus le voir.

### L'utiliser

Écrivez la requête et cliquez sur **Envoyer via l'API** (sous *Copier le paquet*). Pendant l'attente, le bouton
devient **Annuler l'envoi**. La réponse apparaît dans le chat comme si vous l'aviez collée : si elle contient des
blocs de modification, vous obtenez la même carte rouge/vert avec **Tout appliquer**, compilation et rollback.

![Réponse via l'API avec son coût](screenshots/11-modo-api-respuesta.png)

Sous chaque réponse figure une ligne de coût : modèle, jetons en entrée (et combien venaient du cache), jetons en
sortie, coût estimé du message et total de la session. Le total apparaît aussi dans l'onglet Claude. C'est une
estimation fondée sur les prix de `messenger_settings.json` ; la facture réelle est dans la console Anthropic.

### Comment il économise des jetons

- La **Carte des signatures** et les instructions du contact vont dans le **cache de prompts** : le premier envoi
  les écrit (un peu plus cher que l'entrée normale) et les suivants, à moins de 5 minutes d'intervalle environ, les
  lisent à 5 % du prix.
- Chaque message n'ajoute que les fichiers cochés et la requête. La conversation API garde les tours précédents
  (jusqu'à `max_conversation_turns`) pour que vous puissiez dire « ça ne compile pas, corrige-le ».
- Changer de contact ou de modèle, ou une modification de la carte, démarre une nouvelle conversation API (le chat
  l'indique). **Réinitialiser le chat** la vide aussi.
- En mode API, la carte passe toujours par l'API, même si la carte du Projet claude.ai est activée.

### Modèles et réglages

Chaque contact indique son modèle dans `api_model` (`system_prompts.json`) : les deux Opus utilisent
`claude-opus-5-5` et *Sonnet - Tests* utilise `claude-sonnet-5-5`. Dans `messenger_settings.json` → `anthropic_api` :

| Clé | Par défaut | Rôle |
|---|---|---|
| `enabled` | `false` | Mode API activé |
| `cost_warning_dismissed` | `false` | `true` après « OK et ne plus afficher » |
| `base_url` | `https://api.anthropic.com` | HTTPS uniquement (HTTP seulement vers cet ordinateur, pour les tests) |
| `default_model` | `claude-opus-5-5` | Modèle des contacts sans `api_model` |
| `max_tokens` | `16000` | Plafond de la réponse |
| `effort` | `medium` | `low`, `medium`, `high`, `xhigh` ou `max` : plus d'effort, de meilleures réponses et plus de jetons |
| `refusal_fallback` | `true` | Si un filtre de sécurité refuse la requête, Anthropic la relance sur un autre modèle ; les deux tentatives sont facturées et ajoutées au compteur |
| `max_conversation_turns` | `12` | Tours mémorisés avant de repartir de zéro |
| `prices` | tarifs 2026-12 | USD par million de jetons (`input`, `output`, `cache_write`, `cache_read`) pour le compteur |

### Erreurs du mode API

| Message | Cause | Solution |
|---|---|---|
| *Enregistrez votre clé API dans l'onglet Claude…* | Pas de clé | Enregistrez-la dans **API Anthropic (facultative)** |
| *la clé est invalide ou a été révoquée* | Clé erronée ou supprimée dans la console | Créez-en une autre et enregistrez-la |
| *limite d'utilisation atteinte* | Limite de requêtes ou plus de crédit | Patientez ou ajoutez du crédit dans la console |
| *le service est surchargé* | Erreur 529 | Renvoyez un peu plus tard |
| *Claude a refusé la requête…* | Filtre de sécurité | Reformulez la requête ou utilisez le flux Pro |
| *La réponse a atteint la limite de jetons…* | `max_tokens` trop bas | Augmentez-le ou demandez des changements plus petits |
| *base_url doit être en HTTPS…* | `base_url` pointe vers HTTP | Remettez `https://api.anthropic.com` |

---

## 16. Raccourcis, filtre de fichiers et récupération après erreur

### Raccourcis clavier

| Raccourci | Action |
|---|---|
| Ctrl+O | Connecter un dossier local |
| Ctrl+G | Connecter GitHub |
| Ctrl+Maj+C | Copier le paquet Claude Pro |
| Ctrl+Maj+V | Coller la réponse et patcher |
| Ctrl+B | Compiler le projet |
| F5 | Actualiser la liste des fichiers |
| Ctrl+Entrée (dans la zone de demande) | Copier le paquet, ou l'envoyer par l'API si le mode API est actif |

Sur macOS, utilisez Cmd à la place de Ctrl.

### Onglet Fichiers

- **Filtrer par nom ou chemin :** saisissez une partie du nom et seuls les fichiers correspondants restent
  visibles, dossiers dépliés. Le filtre ne modifie aucune case ; en l'effaçant, les dossiers reprennent leur état.
- **Tout décocher :** décoche tous les fichiers. Les dossiers de la carte ne changent pas.
- **Actualiser (F5) :** relit le dossier après un ajout, une suppression ou une modification hors de
  l'application. Vos cases et les dossiers dépliés sont conservés.

### En cas de problème pendant un patch

| Ce que vous voyez | Ce qui s'est passé | Que faire |
|---|---|---|
| *Bloque SEARCH/REPLACE sin cerrar… la respuesta está cortada* (les messages du moteur de patchs sont en espagnol) | La réponse a été copiée avant la fin, ou Claude a atteint sa limite | Demandez à Claude de continuer ou de répéter le changement, puis copiez toute la réponse. Rien n'a été écrit |
| La compilation échoue et **Tout appliquer** reste actif | Les fichiers ont été restaurés | Envoyez l'erreur à Claude, ou décochez *Compiler ensuite* et appliquez de nouveau si l'échec est sans rapport avec le patch |
| *El archivo no es texto UTF-8…* | Le fichier est binaire ou utilise un autre encodage | Convertissez-le en UTF-8 ou modifiez-le à la main |
| *Attendez la fin de l'opération en cours…* | Une compilation, un patch ou une réponse de l'API est en cours | Attendez la fin (ou annulez l'envoi par l'API) avant de changer de contact ou de projet |
| *ATENCIÓN: no se pudieron restaurar…* | Le disque ou un antivirus a bloqué l'écriture pendant la restauration | Le message indique le dossier qui contient encore les copies d'origine ; recopiez-les à la main |
