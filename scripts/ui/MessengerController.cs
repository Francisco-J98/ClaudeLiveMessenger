using System.Globalization;
using ClaudeLiveMessenger.Core;
using ClaudeLiveMessenger.GodotAdapters;
using ClaudeLiveMessenger.Utilities;
using Godot;

namespace ClaudeLiveMessenger.UI;

/// <summary>
/// Raíz de <c>MainShell.tscn</c> y raíz de composición: crea los servicios, monta la toolbar, la lista de contactos,
/// el árbol de archivos y la ventana de chat, y conecta el flujo Claude Pro Web:
/// copiar paquete → pegar respuesta → vista previa → aplicar (con <c>dotnet build</c> y rollback) → deshacer.
/// <para>Argumentos de usuario (tras <c>--</c>), pensados para documentación y pruebas automáticas:
/// <c>--open=&lt;carpeta&gt;</c> abre un proyecto; <c>--paste=&lt;archivo&gt;</c> procesa ese archivo como si fuera
/// la respuesta de Claude en el portapapeles; <c>--apply</c> pulsa "Aplicar todo" en la última tarjeta;
/// <c>--tab=files|claude</c> muestra esa pestaña; <c>--api-warning</c> muestra el aviso de créditos de pago (no envía nada); <c>--api-send=&lt;archivo&gt;</c> envía ese texto por la API (solo si el modo API está activado, con el mismo aviso); <c>--theme=light|dark|night</c> y <c>--locale=es_ES|en|fr</c> fuerzan
/// tema e idioma; <c>--export-themes</c> regenera los .tres de <c>assets/themes</c>; <c>--screenshot=&lt;png&gt;</c> guarda una captura y cierra.</para>
/// </summary>
public partial class MessengerController : Control
{
    private const string ContactListScene = "res://scenes/ContactListView.tscn";
    private const string ChatWindowScene = "res://scenes/ChatWindowView.tscn";
    private const string FileTreeScene = "res://scenes/components/FileTreeSelector.tscn";
    private const string DiffCardScene = "res://scenes/components/DiffPreviewCard.tscn";

    private MessengerSettings _settings = new();
    private SystemPromptCatalog _prompts = new();
    private WorkspaceStateManager _stateManager = null!;
    private WorkspaceState _state = new();
    private AuditLogger? _audit;
    private ProcessTreeManager _processes = null!;
    private ProjectIndexer _indexer = null!;
    private ContextPackerZeroAlloc _packer = null!;
    private AtomicDiffPatcher _patcher = null!;
    private DotnetBuildRunner _buildRunner = null!;
    private ChatHistoryStore _history = null!;
    private LocalSecretStore _secrets = null!;
    private GitWorkflowService _git = null!;
    private GitHubBridgeClient _github = null!;
    private ProjectIndex? _index;
    private AnthropicApiBridge _api = null!;
    private readonly Dictionary<string, ApiConversation> _apiConversations = new(StringComparer.Ordinal);
    private ApiCostEstimate _apiSessionCost = ApiCostEstimate.Zero;
    private CancellationTokenSource? _apiCts;

    private Control _content = null!;
    private Window _chatWindow = null!;
    private ContactListView _contactList = null!;
    private ChatWindowView _chat = null!;
    private FileTreeSelector _fileTree = null!;
    private ClaudeAccountView _claudeAccount = null!;
    private GitHubDialog _gitHubDialog = null!;
    private OptionButton _themeSelector = null!;
    private OptionButton _localeSelector = null!;
    private NudgeAnimator _nudge = null!;
    private FileDialog _folderDialog = null!;
    private Godot.Timer _measureTimer = null!;
    private Panel _light = null!;
    private Label _tokens = null!;
    private Label _busy = null!;
    private Label _mapStatus = null!;
    private CheckButton _mapMode = null!;
    private Button _buildButton = null!;
    private Button _refreshButton = null!;
    private Godot.Timer? _saveTimer;
    private StyleBoxFlat? _lightBox;
    private int _measureVersion;
    private int _openVersion;
    private int _mapStatusVersion;
    private bool _packing;

    /// <summary>Hay un parche aplicándose o un <c>dotnet build</c> en marcha: no se lanza otro a la vez.</summary>
    private bool _buildOrPatchBusy;
    private DiffCardController? _lastCard;

    /// <summary>
    /// Mientras se espera a la API o se aplica un parche no se cambia de conversación ni de proyecto: la respuesta
    /// o el resultado acabarían en el chat equivocado.
    /// </summary>
    private bool IsConversationLocked => _apiCts is not null || _buildOrPatchBusy;

    /// <summary>El historial es por contacto y proyecto: cada proyecto tiene su propia conversación.</summary>
    private string HistoryKey
    {
        get
        {
            string contact = ActiveContact.Id;
            if (_index is null)
            {
                return contact;
            }

            ulong hash = 14695981039346656037UL;
            foreach (char c in _index.Root)
            {
                hash = (hash ^ c) * 1099511628211UL;
            }

            return contact + "--" + (hash & 0xFFFFFFFF).ToString("x8", CultureInfo.InvariantCulture);
        }
    }

    private AiContactDefinition ActiveContact =>
        _prompts.Contacts.FirstOrDefault(c => c.Id == _state.ActiveContactId)
        ?? _prompts.Contacts.FirstOrDefault()
        ?? new AiContactDefinition { Id = "claude", DisplayName = "Claude", SystemPrompt = string.Empty };

    public override void _Ready()
    {
        GetWindow().MinSize = new Vector2I(360, 560);
        InitializeServices();
        LocalizationManager.Apply(_state.Locale);
        Dictionary<string, string> args = ParseUserArgs();
        if (args.ContainsKey("export-themes"))
        {
            foreach (string path in ThemeManager.ExportAll())
            {
                GD.Print("Tema exportado: " + path);
            }

            GetTree().Quit();
            return;
        }

        if (args.TryGetValue("theme", out string? theme) && ThemeManager.SupportedThemes.Contains(theme))
        {
            _state.Theme = theme;
        }

        if (args.TryGetValue("locale", out string? locale) && LocalizationManager.SupportedLocales.Contains(locale))
        {
            _state.Locale = locale;
            LocalizationManager.Apply(locale);
        }

        ThemeManager.Apply(this, _state.Theme);
        ThemeManager.ThemeChanged += OnThemeChanged;
        BuildLayout();
        RestoreWorkspace(autoOpenLastProject: !args.ContainsKey("open"));
        HandleCommandLine(args);
    }

    public override void _Notification(int what)
    {
        if (what == NotificationWMCloseRequest || what == NotificationPredelete)
        {
            Shutdown();
        }
    }

    // ───────────────────────────── Inicialización ─────────────────────────────

    private void InitializeServices()
    {
        ConfigLoadResult<MessengerSettings> settings = MessengerConfigProvider.LoadSettings();
        _settings = settings.Value;
        _prompts = MessengerConfigProvider.LoadPrompts().Value;

        string userDir = GodotPaths.UserDataDirectory;
        _audit = _settings.Audit.Enabled ? new AuditLogger(Path.Combine(userDir, "logs"), _settings.Audit.MaxFileBytes) : null;
        _processes = new ProcessTreeManager();
        _stateManager = new WorkspaceStateManager(GodotPaths.UserFile(WorkspaceStateManager.FileName));
        _state = _stateManager.Load();
        _history = new ChatHistoryStore(Path.Combine(userDir, "history"), writeDelay: TimeSpan.FromMilliseconds(400));
        _indexer = new ProjectIndexer(_settings.Packer);
        _packer = new ContextPackerZeroAlloc(_settings.Packer);
        _patcher = new AtomicDiffPatcher(_audit);
        _buildRunner = new DotnetBuildRunner(_processes, _settings.Build);
        _secrets = new LocalSecretStore(userDir);
        _git = new GitWorkflowService(_processes, _settings.Git, _audit);
        _api = new AnthropicApiBridge(_settings.AnthropicApi, () => _secrets.TryGetOrDefault(SecretKeys.AnthropicApiKey, out string key) ? key : null);
        _github = new GitHubBridgeClient(_settings.GitHub, () => _secrets.TryGetOrDefault(SecretKeys.GitHubToken, out string token) ? token : null);
        _audit?.Info(AuditCategory.App, "start", userDir, settings.UsedFallback ? "defaults" : "ok");

        // Copias .bak de sesiones anteriores: su "Deshacer" ya no existe y antes se acumulaban sin límite.
        AtomicDiffPatcher patcher = _patcher;
        _ = Task.Run(() => patcher.PurgeStaleBackups(AtomicDiffPatcher.DefaultBackupRetention));
    }

    private void BuildLayout()
    {
        var background = new Panel { ThemeTypeVariation = WlmThemeFactory.Background };
        background.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(background);

        // Ventana principal: la lista de contactos de Messenger (estrecha y alta). La cabecera con tu avatar, tu
        // estado y el mensaje personal queda siempre a la vista, encima de las pestañas.
        var root = new VBoxContainer();
        root.AddThemeConstantOverride("separation", 8);
        AddChild(Padded(root));

        _contactList = GD.Load<PackedScene>(ContactListScene).Instantiate<ContactListView>();
        _contactList.Name = "TAB_CONTACTS";

        var tabs = new TabContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        root.AddChild(tabs);
        tabs.AddChild(_contactList); // ya en el árbol: su _Ready ha creado la cabecera
        Control header = _contactList.Header;
        header.Reparent(root);
        root.MoveChild(header, 0);
        Control mainToolbar = BuildMainToolbar();
        root.AddChild(mainToolbar);
        root.MoveChild(mainToolbar, 1);

        tabs.AddChild(BuildFilesTab());

        _claudeAccount = new ClaudeAccountView { Name = "TAB_CLAUDE" };
        tabs.AddChild(_claudeAccount);

        root.AddChild(BuildOptionsBar());

        // Ventana de conversación: se abre al pulsar un contacto o cuando llega un mensaje, como en Messenger.
        _chatWindow = new Window
        {
            Title = "Claude Live Messenger",
            Size = new Vector2I(880, 700),
            MinSize = new Vector2I(620, 480),
            Visible = false,
        };
        _chatWindow.CloseRequested += _chatWindow.Hide;
        AddChild(_chatWindow);

        var chatBackground = new Panel { ThemeTypeVariation = WlmThemeFactory.Background };
        chatBackground.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        _chatWindow.AddChild(chatBackground);

        // Contenedor que sacude el Zumbido cuando no se puede mover la ventana del sistema.
        _content = new Control();
        _content.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        _chatWindow.AddChild(_content);

        var chatRoot = new VBoxContainer();
        chatRoot.AddThemeConstantOverride("separation", 8);
        _content.AddChild(Padded(chatRoot));

        chatRoot.AddChild(BuildToolbar());

        _chat = GD.Load<PackedScene>(ChatWindowScene).Instantiate<ChatWindowView>();
        _chat.SizeFlagsVertical = SizeFlags.ExpandFill;
        chatRoot.AddChild(_chat);

        chatRoot.AddChild(BuildStatusBar());

        _nudge = new NudgeAnimator { PlaySound = _settings.Nudge.PlaySound };
        AddChild(_nudge);

        _folderDialog = new FileDialog
        {
            FileMode = FileDialog.FileModeEnum.OpenDir,
            Access = FileDialog.AccessEnum.Filesystem,
            UseNativeDialog = true,
            Title = "DIALOG_OPEN_FOLDER",
        };
        _folderDialog.DirSelected += dir => Run(OpenProjectAsync(dir));
        AddChild(_folderDialog);

        _gitHubDialog = new GitHubDialog();
        _gitHubDialog.Initialize(_git, _github, _secrets, _processes, _settings.Git, _audit);
        _gitHubDialog.Committed += message => AddEntry(ChatAuthor.System, ChatEntryKind.Text, LocalizationManager.Format("MSG_COMMITTED", message));
        _gitHubDialog.PullRequestCreated += url => AddEntry(ChatAuthor.System, ChatEntryKind.Text, LocalizationManager.Format("MSG_PR_CREATED", url));
        AddChild(_gitHubDialog);

        _measureTimer = new Godot.Timer { OneShot = true, WaitTime = 0.35 };
        _measureTimer.Timeout += () => Run(MeasureAsync());
        AddChild(_measureTimer);

        // Guardado del estado agrupado: marcar veinte archivos seguidos ya no son veinte escrituras a disco.
        _saveTimer = new Godot.Timer { OneShot = true, WaitTime = 0.4 };
        _saveTimer.Timeout += SaveStateNow;
        AddChild(_saveTimer);

        _contactList.ContactSelected += OnContactSelected;
        _contactList.UserStatusChanged += OnUserStatusChanged;
        _chat.CopyPackageRequested += text => Run(CopyPackageAsync(text));
        _chat.RequestTextChanged += ScheduleMeasure;
        _chat.NudgeRequested += OnNudgeRequested;
        _chat.ApiSendRequested += OnApiSendRequested;
        _chat.ApiCancelRequested += () => _apiCts?.Cancel();
        _claudeAccount.ApiEnableToggled += OnApiEnableToggled;
        _claudeAccount.ApiKeySaveRequested += OnApiKeySave;
        _claudeAccount.ApiKeyDeleteRequested += OnApiKeyDelete;
        _claudeAccount.ApiWarningToggled += alwaysWarn =>
        {
            _settings.AnthropicApi.CostWarningDismissed = !alwaysWarn;
            SaveSettings();
        };
        _fileTree.SelectionChanged += OnSelectionChanged;
        _claudeAccount.OpenClaudeRequested += OpenClaudeWeb;
        _claudeAccount.OpenSettingsRequested += () => OpenClaudeUrl(_settings.ClaudeSettingsUrl);
        _claudeAccount.OpenUrlRequested += OpenClaudeUrl;
        _claudeAccount.AddProjectRequested += OnAddClaudeProject;
        _claudeAccount.RemoveProjectRequested += OnRemoveClaudeProject;
        _claudeAccount.OpenLocalProjectRequested += path => Run(OpenProjectAsync(path));
        _claudeAccount.RemoveRecentRequested += OnRemoveRecentProject;
        _claudeAccount.AutoOpenBrowserChanged += value =>
        {
            _settings.AutoOpenBrowser = value;
            SaveSettings();
        };
    }

    private static MarginContainer Padded(Control child)
    {
        var margin = new MarginContainer();
        margin.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        foreach (string side in new[] { "margin_left", "margin_right", "margin_top", "margin_bottom" })
        {
            margin.AddThemeConstantOverride(side, 10);
        }

        margin.AddChild(child);
        return margin;
    }

    /// <summary>Acciones de la ventana de contactos: conectar una carpeta y GitHub.</summary>
    private Control BuildMainToolbar()
    {
        var bar = new HFlowContainer();
        bar.AddThemeConstantOverride("h_separation", 6);
        bar.AddThemeConstantOverride("v_separation", 6);
        bar.AddChild(ToolbarButton("TOOLBAR_CONNECT_LOCAL", "TOOLBAR_CONNECT_LOCAL_TIP", ShowFolderDialog, KeyShortcut(Key.O)));
        bar.AddChild(ToolbarButton("TOOLBAR_GITHUB", "TOOLBAR_GITHUB_TIP", OpenGitHubDialog, KeyShortcut(Key.G)));
        return bar;
    }

    /// <summary>
    /// Abre la ventana de conversación junto a la lista de contactos. Con <paramref name="focus"/> la trae al frente
    /// (clic en un contacto); sin él solo la muestra si estaba cerrada (ha llegado un mensaje).
    /// </summary>
    private void ShowConversation(bool focus)
    {
        if (_shutdown)
        {
            return;
        }

        if (!_chatWindow.Visible)
        {
            Window main = GetWindow();
            if (!_chatWindow.IsEmbedded())
            {
                _chatWindow.Position = main.Position + new Vector2I(main.Size.X + 16, 0);
            }

            _chatWindow.Show();
            if (focus)
            {
                _chat.FocusRequest();
            }
        }
        else if (focus)
        {
            _chatWindow.GrabFocus();
            _chat.FocusRequest();
        }
    }

    private void UpdateConversationTitle() =>
        _chatWindow.Title = TranslationServer.Translate(ContactText.NameSource(ActiveContact)) + " - " + TranslationServer.Translate("CHAT_WINDOW_TITLE");

    /// <summary>Acciones de la ventana de conversación.</summary>
    private Control BuildToolbar()
    {
        var bar = new HFlowContainer();
        bar.AddThemeConstantOverride("h_separation", 6);
        bar.AddThemeConstantOverride("v_separation", 6);

        bar.AddChild(ToolbarButton("TOOLBAR_COPY_PACKAGE", "TOOLBAR_COPY_PACKAGE_TIP", () => Run(CopyPackageAsync(_chat.RequestText)), KeyShortcut(Key.C, shift: true)));
        bar.AddChild(ToolbarButton("TOOLBAR_PASTE_PATCH", "TOOLBAR_PASTE_PATCH_TIP", () => Run(PasteResponseAsync()), KeyShortcut(Key.V, shift: true)));
        _buildButton = ToolbarButton("TOOLBAR_BUILD", "TOOLBAR_BUILD_TIP", () => Run(BuildProjectAsync()), KeyShortcut(Key.B));
        bar.AddChild(_buildButton);
        bar.AddChild(ToolbarButton("TOOLBAR_RESET_CHAT", "TOOLBAR_RESET_CHAT_TIP", ShowResetDialog));
        return bar;
    }

    private void ShowFolderDialog() => _folderDialog.PopupCentered(new Vector2I(900, 600));

    /// <summary>
    /// Atajo Ctrl+tecla (Cmd en macOS). Godot lo muestra en el tooltip del botón y lo atiende aunque el foco esté en
    /// la caja de petición.
    /// </summary>
    private static Shortcut KeyShortcut(Key key, bool shift = false, bool control = true)
    {
        var input = new InputEventKey { Keycode = key, ShiftPressed = shift };
        if (control)
        {
            input.CommandOrControlAutoremap = true;
        }

        return new Shortcut { Events = [input] };
    }

    private Control BuildFilesTab()
    {
        var column = new VBoxContainer { Name = "TAB_FILES" };
        column.AddThemeConstantOverride("separation", 8);

        var actions = new HFlowContainer();
        actions.AddThemeConstantOverride("h_separation", 6);
        actions.AddThemeConstantOverride("v_separation", 6);
        actions.AddChild(ToolbarButton("FILES_OPEN_FOLDER", "TOOLBAR_CONNECT_LOCAL_TIP", ShowFolderDialog));
        _refreshButton = ToolbarButton("FILES_REFRESH", "FILES_REFRESH_TIP", () => Run(RefreshIndexAsync(announce: true)), KeyShortcut(Key.F5, control: false));
        actions.AddChild(_refreshButton);
        actions.AddChild(ToolbarButton("FILES_EXPORT_MAP", "FILES_EXPORT_MAP_TIP", () => Run(ExportMapAsync())));
        column.AddChild(actions);

        _mapMode = new CheckButton { Text = "FILES_USE_PROJECT_MAP", TooltipText = "FILES_USE_PROJECT_MAP_TIP", CustomMinimumSize = new Vector2(0, WlmThemeFactory.MinTouchSize) };
        _mapMode.Toggled += pressed =>
        {
            _state.UseProjectKnowledgeMap = pressed;
            SaveState();
            Run(UpdateMapStatusAsync());
            ScheduleMeasure();
        };
        column.AddChild(_mapMode);

        _mapStatus = new Label { ThemeTypeVariation = WlmThemeFactory.MutedLabel, AutowrapMode = TextServer.AutowrapMode.WordSmart, AutoTranslateMode = AutoTranslateModeEnum.Disabled };
        column.AddChild(_mapStatus);

        _fileTree = GD.Load<PackedScene>(FileTreeScene).Instantiate<FileTreeSelector>();
        _fileTree.SizeFlagsVertical = SizeFlags.ExpandFill;
        column.AddChild(_fileTree);
        return column;
    }

    private Control BuildStatusBar()
    {
        var bar = new PanelContainer { ThemeTypeVariation = WlmThemeFactory.StatusBar };
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 10);
        bar.AddChild(row);

        _light = new Panel { CustomMinimumSize = new Vector2(14, 14), SizeFlagsVertical = SizeFlags.ShrinkCenter };
        row.AddChild(_light);
        SetLight(GetThemeColor("text_muted", WlmThemeFactory.Colors));

        _tokens = new Label { Text = "STATUS_NO_PROJECT", SizeFlagsHorizontal = SizeFlags.ExpandFill, TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis };
        row.AddChild(_tokens);

        _busy = new Label { ThemeTypeVariation = WlmThemeFactory.MutedLabel, AutoTranslateMode = AutoTranslateModeEnum.Disabled };
        row.AddChild(_busy);
        return bar;
    }

    /// <summary>Pie de la ventana de contactos: tema e idioma.</summary>
    private Control BuildOptionsBar()
    {
        var bar = new PanelContainer { ThemeTypeVariation = WlmThemeFactory.StatusBar };
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 8);
        bar.AddChild(row);

        _themeSelector = new OptionButton { TooltipText = "STATUS_THEME", CustomMinimumSize = new Vector2(0, 36), SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _themeSelector.AddItem("THEME_LIGHT");
        _themeSelector.AddItem("THEME_DARK");
        _themeSelector.AddItem("THEME_NIGHT");
        _themeSelector.AddItem("THEME_XP");
        _themeSelector.ItemSelected += index =>
        {
            _state.Theme = ThemeManager.SupportedThemes[(int)index];
            SaveState();
            ThemeManager.Apply(this, _state.Theme);
        };
        row.AddChild(_themeSelector);

        _localeSelector = new OptionButton { TooltipText = "STATUS_LANGUAGE", CustomMinimumSize = new Vector2(0, 36), SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _localeSelector.AddItem("Español");
        _localeSelector.AddItem("English");
        _localeSelector.AddItem("Français");
        _localeSelector.ItemSelected += index =>
        {
            _state.Locale = LocalizationManager.SupportedLocales[(int)index];
            SaveState();
            LocalizationManager.Apply(_state.Locale);
            OnLocaleChanged();
        };
        row.AddChild(_localeSelector);
        return bar;
    }

    private static Button ToolbarButton(string key, string tooltipKey, Action onPressed, Shortcut? shortcut = null)
    {
        var button = new Button
        {
            Text = key,
            TooltipText = tooltipKey,
            ThemeTypeVariation = WlmThemeFactory.ToolbarButton,
            CustomMinimumSize = new Vector2(WlmThemeFactory.MinTouchSize, WlmThemeFactory.MinTouchSize),
        };
        if (shortcut is not null)
        {
            button.Shortcut = shortcut;
            button.ShortcutInTooltip = true;
        }

        button.Pressed += onPressed;
        return button;
    }

    /// <summary>
    /// Ejecuta una operación asíncrona lanzada desde un botón o un temporizador. Antes se descartaba la tarea
    /// (<c>_ = …Async()</c>), así que cualquier excepción desaparecía sin dejar rastro y el botón "no hacía nada".
    /// Ahora el error se muestra en el chat y queda en el registro de auditoría.
    /// </summary>
    private async void Run(Task task)
    {
        try
        {
            await task;
        }
        catch (OperationCanceledException)
        {
            // Cancelación pedida por el usuario o por el cierre de la app.
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            ReportError(ex);
        }
    }

    private void ReportError(Exception ex)
    {
        GD.PushError(ex.ToString());
        if (_shutdown || !IsInstanceValid(this) || !IsInsideTree())
        {
            return;
        }

        _audit?.Error(AuditCategory.App, "unhandled", ex.GetType().Name, "failed", ex.Message);
        AddSystem(LocalizationManager.Format("MSG_ERROR", ex.Message));
    }

    private void RestoreWorkspace(bool autoOpenLastProject)
    {
        _contactList.SetUserName(System.Environment.UserName);
        _contactList.SetUserStatus(_state.UserStatus);
        _contactList.SetContacts(_prompts.Contacts);
        _contactList.SetActive(ActiveContact.Id);
        _contactList.SetProjectPath(_state.LastProjectPath);
        _chat.SetUser(System.Environment.UserName, StatusColor(_state.UserStatus));
        _chat.SetContact(ActiveContact);
        UpdateConversationTitle();
        _chat.ShowHistory(_history.Get(HistoryKey));
        _mapMode.SetPressedNoSignal(_state.UseProjectKnowledgeMap);
        _themeSelector.Select(Math.Max(0, IndexOf(ThemeManager.SupportedThemes, _state.Theme)));
        _localeSelector.Select(Math.Max(0, IndexOf(LocalizationManager.SupportedLocales, _state.Locale)));
        _claudeAccount.SetPlan(_settings.ClaudePlan);
        _claudeAccount.SetAutoOpenBrowser(_settings.AutoOpenBrowser);
        RefreshClaudeAccount();
        RefreshApiState();

        if (autoOpenLastProject && _state.LastProjectPath is not null && Directory.Exists(_state.LastProjectPath))
        {
            Run(OpenProjectAsync(_state.LastProjectPath));
        }
        else
        {
            Run(UpdateMapStatusAsync());
        }
    }

    private static Dictionary<string, string> ParseUserArgs()
    {
        var args = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (string arg in OS.GetCmdlineUserArgs())
        {
            if (!arg.StartsWith("--", StringComparison.Ordinal))
            {
                continue;
            }

            int equals = arg.IndexOf('=', StringComparison.Ordinal);
            if (equals < 0)
            {
                args[arg[2..]] = string.Empty;
            }
            else
            {
                args[arg[2..equals]] = arg[(equals + 1)..];
            }
        }

        return args;
    }

    private async void HandleCommandLine(Dictionary<string, string> args)
    {
        if (args.TryGetValue("open", out string? open))
        {
            await OpenProjectAsync(open);
        }

        if (args.TryGetValue("tab", out string? tab) && _fileTree.GetParent() is Control filesTab && filesTab.GetParent() is TabContainer tabs)
        {
            Control? target = tab switch
            {
                "files" => filesTab,
                "claude" => _claudeAccount,
                _ => null,
            };
            if (target is not null)
            {
                tabs.CurrentTab = target.GetIndex();
            }
        }

        if (args.ContainsKey("github"))
        {
            OpenGitHubDialog();
        }

        if (args.ContainsKey("api-warning"))
        {
            ConfirmApiCost(static () => { });
        }

        if (args.TryGetValue("paste", out string? paste) && File.Exists(paste))
        {
            await ProcessResponseAsync(await File.ReadAllTextAsync(paste));
        }

        if (args.TryGetValue("api-send", out string? apiSend) && File.Exists(apiSend) && _settings.AnthropicApi.Enabled)
        {
            OnApiSendRequested(await File.ReadAllTextAsync(apiSend));
            while (_apiCts is not null)
            {
                await ToSignal(GetTree().CreateTimer(0.2), SceneTreeTimer.SignalName.Timeout);
            }
        }

        if (args.ContainsKey("apply") && _lastCard is not null)
        {
            await ApplyPatchAsync(_lastCard);
        }

        if (!args.TryGetValue("screenshot", out string? screenshot))
        {
            return;
        }

        await ToSignal(GetTree().CreateTimer(2.0), SceneTreeTimer.SignalName.Timeout);
        Image image = GetViewport().GetTexture().GetImage();
        image.SavePng(screenshot);
        if (_chatWindow.Visible)
        {
            // La conversación es otra ventana: su captura va a "<nombre>-chat.png".
            _chatWindow.GetTexture().GetImage().SavePng(Path.ChangeExtension(screenshot, null) + "-chat.png");
        }

        GetTree().Quit();
    }

    // ───────────────────────────── Proyecto y selección ─────────────────────────────

    private async Task OpenProjectAsync(string directory)
    {
        if (!Directory.Exists(directory))
        {
            AddSystem(LocalizationManager.Format("MSG_FOLDER_NOT_FOUND", directory));
            return;
        }

        if (IsConversationLocked)
        {
            AddSystem("MSG_BUSY_WAIT", persist: false, translate: true);
            return;
        }

        // Si se abren dos carpetas seguidas, solo cuenta la última: la indexación lenta de la primera ya no
        // puede terminar después y dejar su árbol y su historial sobre los de la segunda.
        int version = ++_openVersion;
        SetBusy("BUSY_INDEXING");
        try
        {
            ProjectIndex index = await Task.Run(() => _indexer.Index(directory));
            if (version != _openVersion || _shutdown)
            {
                return;
            }

            _index = index;
            WorkspaceStateManager.TouchProject(_state, index.Root);
            WorkspaceStateManager.RetainIndexedSelections(_state, index);
            SaveState();

            _fileTree.ShowIndex(index, _state.CheckedFiles, _state.IncludedFolders);
            _contactList.SetProjectPath(index.Root);
            _lastCard = null;
            _chat.ShowHistory(_history.Get(HistoryKey));
            RefreshClaudeAccount();
            AddSystem(LocalizationManager.Format("MSG_PROJECT_CONNECTED", index.Root, index.Entries.Count, index.SkippedFiles), persist: false);
            _audit?.Info(AuditCategory.Context, "open-project", index.Root, "ok", index.Entries.Count.ToString(CultureInfo.InvariantCulture));
            ScheduleMeasure();
            await UpdateMapStatusAsync();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AddSystem(LocalizationManager.Format("MSG_ERROR", ex.Message));
        }
        finally
        {
            if (version == _openVersion)
            {
                SetBusy(null);
            }
        }
    }

    private void OnSelectionChanged()
    {
        _state.CheckedFiles = _fileTree.GetCheckedFiles();
        _state.IncludedFolders = _fileTree.GetMapFolders();
        SaveState();
        ScheduleMeasure();
        Run(UpdateMapStatusAsync());
    }

    private void OnContactSelected(string id)
    {
        ShowConversation(focus: true);
        if (id == ActiveContact.Id)
        {
            return; // ya es el contacto activo: no se reconstruye el hilo (ni se pierden las tarjetas de parche)
        }

        if (IsConversationLocked)
        {
            _contactList.SetActive(ActiveContact.Id);
            AddSystem("MSG_BUSY_WAIT", persist: false, translate: true);
            return;
        }

        _state.ActiveContactId = id;
        SaveState();
        _lastCard = null;
        _chat.SetContact(ActiveContact);
        UpdateConversationTitle();
        _chat.ShowHistory(_history.Get(HistoryKey));
        ScheduleMeasure();
    }

    private void OnUserStatusChanged(string status)
    {
        _state.UserStatus = status;
        SaveState();
        _chat.SetUser(System.Environment.UserName, StatusColor(status));
    }

    private ContextPackRequest BuildRequest(string userRequest) =>
        // Copias: la petición se procesa en otro hilo mientras la interfaz puede seguir cambiando las listas
        // (antes eso lanzaba "Collection was modified" en segundo plano y el semáforo dejaba de actualizarse).
        new(Path.GetFileName(_index!.Root), ActiveContact.SystemPrompt, _prompts.DiffProtocol, userRequest, [.. _state.CheckedFiles])
        {
            IncludedFolders = [.. _state.IncludedFolders],
            MapMode = _state.UseProjectKnowledgeMap ? SignatureMapMode.ProjectKnowledgeReference : SignatureMapMode.Inline,
            InheritedSummary = _state.InheritedSummary,
        };

    // ───────────────────────────── Estimador de tokens ─────────────────────────────

    private void ScheduleMeasure() => _measureTimer.Start();

    private async Task MeasureAsync()
    {
        if (_index is null)
        {
            _tokens.Text = "STATUS_NO_PROJECT";
            _tokens.AutoTranslateMode = AutoTranslateModeEnum.Always;
            SetLight(GetThemeColor("text_muted", WlmThemeFactory.Colors));
            return;
        }

        int version = ++_measureVersion;
        ProjectIndex index = _index;
        ContextPackRequest request = BuildRequest(_chat.RequestText);
        ContextPackResult result = await Task.Run(() => _packer.Measure(index, request, _settings.TokenThresholds));
        if (version != _measureVersion)
        {
            return; // llegó una medición más reciente
        }

        Span<char> tokens = stackalloc char[FormatHelperZeroAlloc.MaxFormattedLength];
        FormatHelperZeroAlloc.TryFormatTokens(result.EstimatedTokens, tokens, out int written);
        _tokens.AutoTranslateMode = AutoTranslateModeEnum.Disabled;
        _tokens.Text = LocalizationManager.Format(
            "STATUS_TOKENS",
            tokens[..written].ToString(),
            result.SavingsPercent.ToString("0", CultureInfo.InvariantCulture),
            result.CheckedFilesIncluded,
            result.SignatureFiles);
        SetLight(LightColor(result.Light));
    }

    private Color LightColor(TokenTrafficLight light) => light switch
    {
        TokenTrafficLight.Green => GetThemeColor("light_green", WlmThemeFactory.Colors),
        TokenTrafficLight.Amber => GetThemeColor("light_amber", WlmThemeFactory.Colors),
        _ => GetThemeColor("light_red", WlmThemeFactory.Colors),
    };

    private void SetLight(Color color)
    {
        if (_lightBox is null)
        {
            _lightBox = new StyleBoxFlat { AntiAliasing = true };
            _lightBox.SetCornerRadiusAll(7);
            _light.AddThemeStyleboxOverride("panel", _lightBox);
        }

        _lightBox.BgColor = color;
    }

    // ───────────────────────────── Copiar paquete ─────────────────────────────

    private async Task CopyPackageAsync(string requestText)
    {
        if (_index is null)
        {
            AddSystem("MSG_CONNECT_FIRST", persist: false, translate: true);
            return;
        }

        string request = requestText.Trim();
        if (request.Length == 0)
        {
            AddSystem("MSG_WRITE_REQUEST", persist: false, translate: true);
            _chat.FocusRequest();
            return;
        }

        if (_packing)
        {
            return; // doble clic: un solo paquete, una sola pestaña del navegador
        }

        _packing = true;
        SetBusy("BUSY_PACKING");
        try
        {
            ProjectIndex index = _index;
            string historyKey = HistoryKey;
            ContextPackRequest packRequest = BuildRequest(request);
            ContextPackResult result = await Task.Run(() => _packer.Pack(index, packRequest, _settings.TokenThresholds));
            DisplayServer.ClipboardSet(result.Text!);

            AddEntry(ChatAuthor.User, ChatEntryKind.Text, request, historyKey);
            Span<char> tokens = stackalloc char[FormatHelperZeroAlloc.MaxFormattedLength];
            FormatHelperZeroAlloc.TryFormatTokens(result.EstimatedTokens, tokens, out int written);
            string summary = LocalizationManager.Format(
                "MSG_PACKAGE_COPIED",
                tokens[..written].ToString(),
                result.SavingsPercent.ToString("0", CultureInfo.InvariantCulture),
                result.CheckedFilesIncluded);
            if (result.Skipped.Count > 0)
            {
                summary += "\n" + LocalizationManager.Format("MSG_PACKAGE_SKIPPED", string.Join(", ", result.Skipped.Select(s => s.RelativePath)));
            }

            if (packRequest.InheritedSummary is not null && _state.InheritedSummary == packRequest.InheritedSummary)
            {
                // El resumen ya viaja en este paquete: no repetirlo en los siguientes.
                _state.InheritedSummary = null;
                SaveState();
            }

            AddEntry(ChatAuthor.System, ChatEntryKind.Package, summary, historyKey);
            _audit?.Info(AuditCategory.Context, "copy-package", index.Root, "ok", $"{result.PackedChars} chars, {result.CheckedFilesIncluded} files");
            _chat.ClearRequest();
            ScheduleMeasure();

            if (_settings.AutoOpenBrowser)
            {
                OpenClaudeWeb();
            }
        }
        finally
        {
            _packing = false;
            SetBusy(null);
        }
    }

    /// <summary>
    /// Abre el Proyecto de claude.ai vinculado a la carpeta actual o, si no hay, la URL de los ajustes.
    /// </summary>
    private void OpenClaudeWeb() =>
        OpenClaudeUrl(WorkspaceStateManager.LinkedClaudeProject(_state, _index?.Root)?.Url ?? _settings.ResolveClaudeUrl());

    /// <summary>Solo abre URL HTTPS de claude.ai (nunca rutas locales ni otros dominios).</summary>
    private void OpenClaudeUrl(string url)
    {
        if (WorkspaceStateManager.IsClaudeUrl(url))
        {
            OS.ShellOpen(new Uri(url).AbsoluteUri);
        }
        else
        {
            _audit?.Warning(AuditCategory.Security, "open-browser", url, "rejected");
            AddSystem("MSG_BAD_CLAUDE_URL", persist: false, translate: true);
        }
    }

    // ───────────────────────────── Pegar respuesta y parchear ─────────────────────────────

    private Task PasteResponseAsync()
    {
        string response = DisplayServer.ClipboardGet();
        if (string.IsNullOrWhiteSpace(response))
        {
            AddSystem("MSG_CLIPBOARD_EMPTY", persist: false, translate: true);
            return Task.CompletedTask;
        }

        return ProcessResponseAsync(response);
    }

    private async Task ProcessResponseAsync(string response)
    {
        string historyKey = HistoryKey;
        AddEntry(ChatAuthor.Contact, ChatEntryKind.Text, response, historyKey);
        PatchParseResult parsed = PatchParser.Parse(response);
        if (parsed.IsEmpty)
        {
            foreach (string warning in parsed.Warnings)
            {
                AddSystem(warning, persist: false);
            }

            return;
        }

        if (_index is null)
        {
            AddSystem("MSG_CONNECT_FIRST", persist: false, translate: true);
            return;
        }

        string root = _index.Root;
        PatchPlan plan = await Task.Run(() => _patcher.Prepare(root, parsed));
        if (historyKey != HistoryKey || _shutdown)
        {
            return; // se cambió de conversación mientras se preparaba la vista previa: la respuesta queda en su historial
        }

        DiffCardController card = GD.Load<PackedScene>(DiffCardScene).Instantiate<DiffCardController>();
        _chat.AddCard(card);
        card.ShowPlan(plan, parsed.Warnings, _state.BuildAfterPatch);
        card.ApplyRequested += c => Run(ApplyPatchAsync(c));
        card.UndoRequested += OnUndoPatch;
        card.DiscardRequested += OnDiscardPatch;
        _lastCard = card;
    }

    private async Task ApplyPatchAsync(DiffCardController card)
    {
        if (!IsInstanceValid(card) || card.Plan is null || _index is null)
        {
            return;
        }

        if (_buildOrPatchBusy)
        {
            // Dos compilaciones a la vez sobre el mismo proyecto se pisan los archivos de obj/: una fallaría y el
            // parche se revertiría sin motivo.
            AddSystem("MSG_BUSY_WAIT", persist: false, translate: true);
            return;
        }

        PatchPlan plan = card.Plan;
        bool build = card.BuildAfterApply;
        string historyKey = HistoryKey;
        string root = plan.Root;
        _buildOrPatchBusy = true;
        _buildButton.Disabled = true;
        _state.BuildAfterPatch = build;
        SaveState();
        card.CanRetry = false;
        card.SetState(DiffCardController.CardState.Applying, TranslationServer.Translate(build ? "PATCH_APPLYING_BUILD" : "PATCH_APPLYING"));
        SetBusy(build ? "BUSY_BUILDING" : "BUSY_PATCHING");

        Func<CancellationToken, Task<BuildVerification>>? verify = build ? ct => _buildRunner.BuildAsync(root, ct) : null;
        try
        {
            // En un hilo de trabajo: comprobar, copiar y escribir los archivos ya no congela la ventana.
            PatchApplyResult result = await Task.Run(() => _patcher.ApplyAsync(plan, verify));
            bool cardAlive = IsInstanceValid(card) && !card.IsQueuedForDeletion();
            if (result.Success)
            {
                string message = result.Build is null
                    ? TranslationServer.Translate("PATCH_APPLIED")
                    : LocalizationManager.Format("PATCH_APPLIED_BUILT", FormatDuration(result.Build.Duration));
                if (cardAlive)
                {
                    card.Transaction = result.Transaction;
                    card.SetState(DiffCardController.CardState.Applied, message);
                }
                else
                {
                    result.Transaction?.Dispose();
                }

                AddEntry(ChatAuthor.System, ChatEntryKind.Patch, message + " " + string.Join(", ", plan.Previews.Select(p => p.RelativePath)), historyKey);
            }
            else
            {
                string detail = result.Build?.Summary is { Length: > 0 } summary ? "\n" + summary : string.Empty;
                if (cardAlive)
                {
                    card.CanRetry = result.CanRetry;
                    card.SetState(DiffCardController.CardState.Failed, result.Message + detail);
                }

                AddEntry(ChatAuthor.System, ChatEntryKind.Patch, result.Message + detail, historyKey);
            }

            if (_settings.Nudge.Enabled && _settings.Nudge.OnPatchApplied)
            {
                _nudge.Nudge(_chatWindow, _content);
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Antes, una excepción aquí dejaba la tarjeta en "Aplicando…" para siempre.
            if (IsInstanceValid(card) && !card.IsQueuedForDeletion())
            {
                card.SetState(DiffCardController.CardState.Failed, ex.Message);
            }

            _audit?.Error(AuditCategory.Patch, "apply", root, "exception", ex.Message);
            AddSystem(LocalizationManager.Format("MSG_ERROR", ex.Message));
        }
        finally
        {
            _buildOrPatchBusy = false;
            _buildButton.Disabled = false;
            SetBusy(null);
        }

        await RefreshIndexAsync();
    }

    private void OnUndoPatch(DiffCardController card)
    {
        if (card.Transaction is null)
        {
            return;
        }

        if (_buildOrPatchBusy)
        {
            AddSystem("MSG_BUSY_WAIT", persist: false, translate: true);
            return;
        }

        string files = string.Join(',', card.Transaction.Files);
        if (card.Transaction.Undo(out string? error))
        {
            card.ReleaseResources();
            card.SetState(DiffCardController.CardState.Undone, TranslationServer.Translate("PATCH_UNDONE"));
            AddEntry(ChatAuthor.System, ChatEntryKind.Patch, TranslationServer.Translate("PATCH_UNDONE"));
            _audit?.Info(AuditCategory.Patch, "undo", files, "ok");
            Run(RefreshIndexAsync());
        }
        else
        {
            card.SetState(DiffCardController.CardState.Applied, error);
        }
    }

    private void OnDiscardPatch(DiffCardController card)
    {
        card.ReleaseResources();
        card.SetState(DiffCardController.CardState.Discarded, TranslationServer.Translate("PATCH_DISCARDED"));
    }

    /// <summary>Vuelve a indexar el proyecto abierto (tras un parche, o con F5 si los archivos cambiaron fuera).</summary>
    private async Task RefreshIndexAsync(bool announce = false)
    {
        if (_index is null)
        {
            if (announce)
            {
                AddSystem("MSG_CONNECT_FIRST", persist: false, translate: true);
            }

            return;
        }

        string root = _index.Root;
        int version = _openVersion;
        ProjectIndex index;
        try
        {
            index = await Task.Run(() => _indexer.Index(root));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // La carpeta se movió o se desmontó: se avisa en lugar de fallar en silencio.
            AddSystem(LocalizationManager.Format("MSG_ERROR", ex.Message));
            return;
        }

        if (version != _openVersion || _shutdown)
        {
            return; // mientras tanto se abrió otro proyecto
        }

        _index = index;
        WorkspaceStateManager.RetainIndexedSelections(_state, index);
        _fileTree.ShowIndex(index, _state.CheckedFiles, _state.IncludedFolders);
        SaveState();
        ScheduleMeasure();
        if (announce)
        {
            AddSystem(LocalizationManager.Format("MSG_PROJECT_CONNECTED", index.Root, index.Entries.Count, index.SkippedFiles), persist: false);
        }

        await UpdateMapStatusAsync();
    }

    // ───────────────────────────── Compilar ─────────────────────────────

    private async Task BuildProjectAsync()
    {
        if (_index is null)
        {
            AddSystem("MSG_CONNECT_FIRST", persist: false, translate: true);
            return;
        }

        if (_buildOrPatchBusy)
        {
            return;
        }

        string root = _index.Root;
        string historyKey = HistoryKey;
        _buildOrPatchBusy = true;
        _buildButton.Disabled = true;
        SetBusy("BUSY_BUILDING");
        try
        {
            BuildVerification build = await _buildRunner.BuildAsync(root);
            string title = build.Success
                ? LocalizationManager.Format("BUILD_OK", FormatDuration(build.Duration))
                : LocalizationManager.Format("BUILD_FAILED", FormatDuration(build.Duration));
            AddEntry(ChatAuthor.System, ChatEntryKind.Build, build.Success ? title : title + "\n```\n" + build.Summary + "\n```", historyKey);
            _audit?.Write(build.Success ? AuditLevel.Info : AuditLevel.Error, AuditCategory.Build, "dotnet-build", root, build.Success ? "ok" : "failed");
        }
        catch (System.ComponentModel.Win32Exception)
        {
            AddSystem("MSG_DOTNET_MISSING", persist: false, translate: true);
        }
        finally
        {
            _buildOrPatchBusy = false;
            _buildButton.Disabled = false;
            SetBusy(null);
        }

        if (_settings.Nudge.Enabled && _settings.Nudge.OnBuildFinished && !_shutdown)
        {
            _nudge.Nudge(_chatWindow, _content);
        }
    }

    // ───────────────────────────── Mapa para el Proyecto de claude.ai ─────────────────────────────

    private async Task ExportMapAsync()
    {
        if (_index is null)
        {
            AddSystem("MSG_CONNECT_FIRST", persist: false, translate: true);
            return;
        }

        ProjectIndex index = _index;
        List<string> folders = [.. _state.IncludedFolders];
        SignatureMapExport export = await Task.Run(() => _packer.ExportSignatureMap(index, Path.GetFileName(index.Root), folders));

        string directory = Path.Combine(GodotPaths.UserDataDirectory, "exports");
        Directory.CreateDirectory(directory);
        string path = Path.Combine(directory, ContextPackerZeroAlloc.ProjectMapFileName);
        await File.WriteAllTextAsync(path, export.Text);
        DisplayServer.ClipboardSet(export.Text);

        _state.UploadedMapFingerprint = export.Fingerprint;
        SaveState();
        AddSystem(LocalizationManager.Format("MSG_MAP_EXPORTED", path, export.SignatureFiles), persist: true);
        _audit?.Info(AuditCategory.Context, "export-map", path, "ok", export.Fingerprint);
        OS.ShellShowInFileManager(path);
        await UpdateMapStatusAsync();
    }

    private async Task UpdateMapStatusAsync()
    {
        int version = ++_mapStatusVersion;
        if (!_state.UseProjectKnowledgeMap)
        {
            _mapStatus.Text = TranslationServer.Translate("MAP_INLINE");
            _mapStatus.RemoveThemeColorOverride("font_color"); // no arrastrar el ámbar o verde del modo anterior
            return;
        }

        if (_index is null || _state.UploadedMapFingerprint is null)
        {
            _mapStatus.Text = TranslationServer.Translate("MAP_NOT_EXPORTED");
            _mapStatus.AddThemeColorOverride("font_color", GetThemeColor("light_amber", WlmThemeFactory.Colors));
            return;
        }

        ProjectIndex index = _index;
        List<string> folders = [.. _state.IncludedFolders];
        string current = await Task.Run(() => _packer.ComputeMapFingerprint(index, folders));
        if (version != _mapStatusVersion || _shutdown)
        {
            return; // hay una comprobación más reciente en curso
        }

        bool upToDate = current == _state.UploadedMapFingerprint;
        _mapStatus.Text = TranslationServer.Translate(upToDate ? "MAP_UP_TO_DATE" : "MAP_STALE");
        _mapStatus.AddThemeColorOverride("font_color", GetThemeColor(upToDate ? "light_green" : "light_amber", WlmThemeFactory.Colors));
    }

    // ───────────────────────────── Reiniciar chat (heredar resumen) ─────────────────────────────

    private void ShowResetDialog()
    {
        if (IsConversationLocked)
        {
            AddSystem("MSG_BUSY_WAIT", persist: false, translate: true);
            return;
        }

        var dialog = new ConfirmationDialog { Title = "RESET_TITLE", OkButtonText = "RESET_CONFIRM", MinSize = new Vector2I(560, 420) };
        var column = new VBoxContainer();
        column.AddThemeConstantOverride("separation", 8);
        dialog.AddChild(column);

        column.AddChild(new Label { Text = "RESET_STEP1", AutowrapMode = TextServer.AutowrapMode.WordSmart });
        var copy = new Button { Text = "RESET_COPY_REQUEST", CustomMinimumSize = new Vector2(0, WlmThemeFactory.MinTouchSize) };
        copy.Pressed += () => DisplayServer.ClipboardSet(ContextPackerZeroAlloc.BuildHandoffRequest(_prompts.HandoffPrompt));
        column.AddChild(copy);

        column.AddChild(new Label { Text = "RESET_STEP2", AutowrapMode = TextServer.AutowrapMode.WordSmart });
        var summary = new TextEdit
        {
            PlaceholderText = "RESET_SUMMARY_PLACEHOLDER",
            CustomMinimumSize = new Vector2(0, 160),
            SizeFlagsVertical = SizeFlags.ExpandFill,
            WrapMode = TextEdit.LineWrappingMode.Boundary,
        };
        column.AddChild(summary);

        dialog.Confirmed += () =>
        {
            string text = summary.Text.Trim();
            _state.InheritedSummary = text.Length > 0 ? text : null;
            SaveState();
            _history.Clear(HistoryKey);
            _apiConversations.Remove(HistoryKey);
            _lastCard = null;
            _chat.ShowHistory([]);
            AddSystem(TranslationServer.Translate(text.Length > 0 ? "MSG_CHAT_RESET_WITH_SUMMARY" : "MSG_CHAT_RESET"), persist: true);
            ScheduleMeasure();
            dialog.QueueFree();
        };
        dialog.Canceled += dialog.QueueFree;
        AddChild(dialog);
        dialog.PopupCentered();
    }

    // ───────────────────────────── Cuenta Claude y GitHub ─────────────────────────────

    private void OnAddClaudeProject(string name, string url, bool linkToCurrent)
    {
        if (WorkspaceStateManager.AddClaudeProject(_state, name, url, linkToCurrent ? _index?.Root : null))
        {
            SaveState();
            RefreshClaudeAccount();
        }
    }

    private void OnRemoveClaudeProject(string url)
    {
        _state.ClaudeProjects.RemoveAll(p => p.Url == url);
        SaveState();
        RefreshClaudeAccount();
    }

    /// <summary>Quita una carpeta de los recientes. Solo cambia workspace_state.json: no borra nada en disco.</summary>
    private void OnRemoveRecentProject(string path)
    {
        if (_index is not null && ProjectIndexer.PathComparer.Equals(path, _index.Root))
        {
            return; // la carpeta abierta se vuelve a registrar al abrirse; la interfaz ya lo impide
        }

        if (WorkspaceStateManager.RemoveRecentProject(_state, path))
        {
            SaveState();
        }

        RefreshClaudeAccount();
    }

    private void RefreshClaudeAccount()
    {
        _claudeAccount.ShowProjects(_state.ClaudeProjects, _index?.Root);
        _claudeAccount.ShowRecent(_state.RecentProjects, _index?.Root);
    }

    private void OpenGitHubDialog()
    {
        if (_index is null)
        {
            AddSystem("MSG_CONNECT_FIRST", persist: false, translate: true);
            return;
        }

        Run(_gitHubDialog.OpenForAsync(_index.Root));
    }

    // ───────────────────────────── Tema e idioma en caliente ─────────────────────────────

    private void OnThemeChanged(string id)
    {
        ScheduleMeasure();
        Run(UpdateMapStatusAsync());
    }

    private void OnLocaleChanged()
    {
        UpdateConversationTitle();
        _claudeAccount.SetPlan(_settings.ClaudePlan);
        RefreshApiState();
        RefreshClaudeAccount();
        ScheduleMeasure();
        Run(UpdateMapStatusAsync());
    }

    private static int IndexOf(IReadOnlyList<string> list, string value)
    {
        for (int i = 0; i < list.Count; i++)
        {
            if (list[i] == value)
            {
                return i;
            }
        }

        return -1;
    }

    // ───────────────────────────── Modo API (opcional, de pago) ─────────────────────────────

    private bool HasApiKey => _secrets.TryGetOrDefault(SecretKeys.AnthropicApiKey, out string key) && key.Length > 0;

    private void RefreshApiState()
    {
        AnthropicApiSettings api = _settings.AnthropicApi;
        _claudeAccount.SetApiState(api.Enabled, SafeHasApiKey(), !api.CostWarningDismissed);
        _chat.SetApiMode(api.Enabled);
        _claudeAccount.SetApiSessionCost(api.Enabled || _apiSessionCost.InputTokens > 0
            ? LocalizationManager.Format("API_SESSION_COST", FormatCost(_apiSessionCost), FormatTokens(_apiSessionCost.InputTokens + _apiSessionCost.CacheWriteTokens + _apiSessionCost.CacheReadTokens), FormatTokens(_apiSessionCost.OutputTokens))
            : string.Empty);
    }

    private bool SafeHasApiKey()
    {
        try
        {
            return HasApiKey;
        }
        catch (System.Security.Cryptography.CryptographicException)
        {
            return false;
        }
    }

    /// <summary>
    /// Aviso de créditos de pago con «OK», «OK y no volver a mostrar» y «Cancelar». Si el usuario ya eligió no
    /// volver a verlo, continúa directamente.
    /// </summary>
    private void ConfirmApiCost(Action proceed, Action? cancel = null)
    {
        if (!ApiCostWarningPolicy.ShouldShow(_settings.AnthropicApi))
        {
            proceed();
            return;
        }

        var dialog = new ConfirmationDialog
        {
            Title = "API_WARN_TITLE",
            DialogText = "API_WARN_TEXT",
            DialogAutowrap = true,
            OkButtonText = "API_WARN_OK",
            CancelButtonText = "API_WARN_CANCEL",
            MinSize = new Vector2I(520, 0),
        };
        const string dontShowAction = "ok_dont_show_again";
        dialog.AddButton("API_WARN_OK_DONT_SHOW", false, dontShowAction);
        bool handled = false;

        void Finish(ApiCostWarningChoice choice)
        {
            if (handled)
            {
                return;
            }

            handled = true;
            bool go = ApiCostWarningPolicy.Resolve(_settings.AnthropicApi, choice);
            if (choice == ApiCostWarningChoice.OkDontShowAgain)
            {
                SaveSettings();
                _audit?.Info(AuditCategory.Api, "cost-warning", "-", "dismissed");
            }

            dialog.Hide();
            dialog.QueueFree();
            RefreshApiState();
            if (go)
            {
                proceed();
            }
            else
            {
                cancel?.Invoke();
            }
        }

        dialog.Confirmed += () => Finish(ApiCostWarningChoice.Ok);
        dialog.Canceled += () => Finish(ApiCostWarningChoice.Cancel);
        dialog.CustomAction += action =>
        {
            if (action == dontShowAction)
            {
                Finish(ApiCostWarningChoice.OkDontShowAgain);
            }
        };
        AddChild(dialog);
        dialog.PopupCentered();
    }

    private void OnApiEnableToggled(bool enable)
    {
        if (!enable)
        {
            SetApiEnabled(false);
            return;
        }

        ConfirmApiCost(() => SetApiEnabled(true), RefreshApiState);
    }

    private void SetApiEnabled(bool enabled)
    {
        _settings.AnthropicApi.Enabled = enabled;
        SaveSettings();
        _audit?.Info(AuditCategory.Api, enabled ? "enable" : "disable", "-", "ok");
        RefreshApiState();
        if (enabled && !SafeHasApiKey())
        {
            AddSystem("API_NO_KEY", persist: false, translate: true);
        }
    }

    private void OnApiKeySave(string key)
    {
        if (!key.StartsWith("sk-ant-", StringComparison.Ordinal))
        {
            AddSystem("API_KEY_INVALID", persist: false, translate: true);
            return;
        }

        try
        {
            _secrets.Set(SecretKeys.AnthropicApiKey, key);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.Cryptography.CryptographicException)
        {
            AddSystem(LocalizationManager.Format("MSG_ERROR", ex.Message));
            return;
        }

        _audit?.Info(AuditCategory.Security, "api-key-saved", _secrets.CredentialsPath, "ok");
        AddSystem("API_KEY_STORED", persist: false, translate: true);
        RefreshApiState();
    }

    private void OnApiKeyDelete()
    {
        try
        {
            if (_secrets.Remove(SecretKeys.AnthropicApiKey))
            {
                _audit?.Info(AuditCategory.Security, "api-key-deleted", _secrets.CredentialsPath, "ok");
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.Cryptography.CryptographicException)
        {
            // Almacén ilegible: se elimina entero, que es lo que el usuario está pidiendo.
            _secrets.Clear();
            _audit?.Warning(AuditCategory.Security, "api-key-deleted", _secrets.CredentialsPath, "store-reset", ex.Message);
        }

        AddSystem("API_KEY_REMOVED", persist: false, translate: true);
        RefreshApiState();
    }

    private void OnApiSendRequested(string requestText)
    {
        if (!_settings.AnthropicApi.Enabled || _apiCts is not null)
        {
            return;
        }

        if (_index is null)
        {
            AddSystem("MSG_CONNECT_FIRST", persist: false, translate: true);
            return;
        }

        if (requestText.Trim().Length == 0)
        {
            AddSystem("MSG_WRITE_REQUEST", persist: false, translate: true);
            return;
        }

        if (!SafeHasApiKey())
        {
            AddSystem("API_NO_KEY", persist: false, translate: true);
            return;
        }

        ConfirmApiCost(() => Run(SendViaApiAsync(requestText)));
    }

    private async Task SendViaApiAsync(string requestText)
    {
        if (_index is null || _apiCts is not null)
        {
            return;
        }

        string request = requestText.Trim();
        ProjectIndex index = _index;
        string historyKey = HistoryKey;
        AiContactDefinition contact = ActiveContact;
        AnthropicApiSettings api = _settings.AnthropicApi;
        _apiCts = new CancellationTokenSource();
        _chat.SetApiBusy(true);
        SetBusy("BUSY_API");
        try
        {
            // En modo API el mapa siempre viaja (en la caché de prompts), aunque esté activado el mapa del Proyecto web.
            ContextPackRequest packRequest = BuildRequest(request) with { MapMode = SignatureMapMode.Inline, StableFileList = true };
            ContextPackResult pack = await Task.Run(() => _packer.Pack(index, packRequest, _settings.TokenThresholds));
            (string instructions, string stable, string turn) = AnthropicApiBridge.SplitPackage(pack);

            if (!_apiConversations.TryGetValue(historyKey, out ApiConversation? conversation))
            {
                conversation = new ApiConversation();
                _apiConversations[historyKey] = conversation;
            }

            string model = AnthropicApiBridge.ResolveModel(contact, api);
            if (conversation.Prepare(model, instructions, stable, api.MaxConversationTurns))
            {
                AddSystem("API_CONVERSATION_RESTARTED", persist: false, translate: true);
            }

            AddEntry(ChatAuthor.User, ChatEntryKind.Text, request, historyKey);
            _chat.ClearRequest();
            ApiReply reply = await _api.SendAsync(conversation, turn, _apiCts.Token);
            if (_shutdown)
            {
                return;
            }

            _apiSessionCost = _apiSessionCost.Add(reply.Cost);
            _audit?.Write(
                reply.Status is ApiReplyStatus.Completed or ApiReplyStatus.Truncated ? AuditLevel.Info : AuditLevel.Warning,
                AuditCategory.Api,
                "send",
                reply.Model,
                reply.Status.ToString().ToLowerInvariant(),
                FormattableString.Invariant($"in={reply.Cost.InputTokens} cw={reply.Cost.CacheWriteTokens} cr={reply.Cost.CacheReadTokens} out={reply.Cost.OutputTokens} usd={reply.Cost.Usd?.ToString(CultureInfo.InvariantCulture) ?? "?"}{(reply.FellBack ? " fallback" : string.Empty)}"));

            switch (reply.Status)
            {
                case ApiReplyStatus.MissingKey:
                    AddSystem("API_NO_KEY", persist: false, translate: true);
                    return;
                case ApiReplyStatus.Failed:
                    AddSystem(LocalizationManager.Format("API_ERROR", TranslationServer.Translate("API_ERROR_" + reply.ErrorKind.ToString().ToUpperInvariant()), reply.ErrorDetail ?? string.Empty), persist: false);
                    return;
                case ApiReplyStatus.Refused:
                    AddEntry(ChatAuthor.System, ChatEntryKind.Text, LocalizationManager.Format("API_REFUSED", reply.RefusalCategory ?? "-"), historyKey);
                    AddEntry(ChatAuthor.System, ChatEntryKind.Text, CostLine(reply), historyKey);
                    return;
            }

            if (packRequest.InheritedSummary is not null && _state.InheritedSummary == packRequest.InheritedSummary)
            {
                _state.InheritedSummary = null;
                SaveState();
            }

            await ProcessResponseAsync(reply.Text.Length > 0 ? reply.Text : TranslationServer.Translate("API_EMPTY_REPLY"));
            if (reply.Status == ApiReplyStatus.Truncated)
            {
                AddSystem("API_TRUNCATED", persist: true, translate: true);
            }

            if (reply.FellBack)
            {
                AddSystem(LocalizationManager.Format("API_FELL_BACK", reply.Model), persist: true);
            }

            AddEntry(ChatAuthor.System, ChatEntryKind.Text, CostLine(reply), historyKey);
            if (_settings.Nudge.Enabled)
            {
                _nudge.Nudge(_chatWindow, _content);
            }
        }
        catch (OperationCanceledException)
        {
            if (!_shutdown)
            {
                AddSystem("API_CANCELLED", persist: false, translate: true);
            }

            _audit?.Info(AuditCategory.Api, "send", contact.Id, "cancelled");
        }
        finally
        {
            _apiCts?.Dispose();
            _apiCts = null;
            if (!_shutdown)
            {
                _chat.SetApiBusy(false);
                SetBusy(null);
                RefreshApiState();
                ScheduleMeasure();
            }
        }
    }

    /// <summary>Línea de coste del mensaje: modelo, tokens (con caché) y dólares estimados.</summary>
    private string CostLine(ApiReply reply) => LocalizationManager.Format(
        "API_COST_LINE",
        reply.Model,
        FormatTokens(reply.Cost.InputTokens + reply.Cost.CacheWriteTokens + reply.Cost.CacheReadTokens),
        FormatTokens(reply.Cost.CacheReadTokens),
        FormatTokens(reply.Cost.OutputTokens),
        FormatCost(reply.Cost),
        FormatCost(_apiSessionCost));

    private static string FormatTokens(long tokens)
    {
        Span<char> buffer = stackalloc char[FormatHelperZeroAlloc.MaxFormattedLength];
        return FormatHelperZeroAlloc.TryFormatTokens(tokens, buffer, out int written) ? buffer[..written].ToString() : tokens.ToString(CultureInfo.InvariantCulture);
    }

    private static string FormatCost(ApiCostEstimate cost)
    {
        if (cost.Usd is not { } usd)
        {
            return TranslationServer.Translate("API_COST_UNKNOWN");
        }

        Span<char> buffer = stackalloc char[FormatHelperZeroAlloc.MaxFormattedLength];
        return FormatHelperZeroAlloc.TryFormatUsd(usd, buffer, out int written) ? buffer[..written].ToString() : string.Empty;
    }

    // ───────────────────────────── Zumbido ─────────────────────────────

    private void OnNudgeRequested()
    {
        AddEntry(ChatAuthor.User, ChatEntryKind.Nudge, TranslationServer.Translate("MSG_NUDGE_SENT"));
        if (_settings.Nudge.Enabled)
        {
            _nudge.Nudge(_chatWindow, _content);
        }
    }

    // ───────────────────────────── Utilidades ─────────────────────────────

    /// <summary>
    /// Guarda la entrada en el historial de <paramref name="historyKey"/> (por defecto, la conversación visible) y la
    /// pinta solo si esa conversación sigue en pantalla. Así el resultado de una operación larga nunca acaba en el
    /// chat de otro contacto o proyecto.
    /// </summary>
    private void AddEntry(ChatAuthor author, ChatEntryKind kind, string text, string? historyKey = null)
    {
        string current = HistoryKey;
        string target = historyKey ?? current;
        ChatEntry entry = _history.Append(target, author, kind, text);
        if (target == current && !_shutdown)
        {
            _chat.AddEntry(entry);
            ShowConversation(focus: false);
        }
    }

    private void AddSystem(string text, bool persist = false, bool translate = false)
    {
        string message = translate ? TranslationServer.Translate(text) : text;
        if (persist)
        {
            AddEntry(ChatAuthor.System, ChatEntryKind.Text, message);
        }
        else
        {
            _chat.AddEntry(new ChatEntry { Author = ChatAuthor.System, Kind = ChatEntryKind.Text, Text = message });
            ShowConversation(focus: false);
        }
    }

    private void SetBusy(string? key)
    {
        _busy.Text = key is null ? string.Empty : TranslationServer.Translate(key);
    }

    private Color StatusColor(string status) => GetThemeColor(
        status switch
        {
            "coding" => "status_coding",
            "away" => "status_away",
            _ => "status_online",
        },
        WlmThemeFactory.Colors);

    private static string FormatDuration(TimeSpan duration)
    {
        Span<char> buffer = stackalloc char[FormatHelperZeroAlloc.MaxFormattedLength];
        return FormatHelperZeroAlloc.TryFormatDuration(duration, buffer, out int written) ? buffer[..written].ToString() : string.Empty;
    }

    /// <summary>Pide guardar el estado; las peticiones seguidas se agrupan en una sola escritura.</summary>
    private void SaveState()
    {
        if (_saveTimer is null || _shutdown || !_saveTimer.IsInsideTree())
        {
            SaveStateNow();
        }
        else
        {
            _saveTimer.Start();
        }
    }

    private void SaveStateNow()
    {
        try
        {
            _stateManager.Save(_state);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            GD.PushWarning("No se pudo guardar el estado: " + ex.Message);
        }
    }

    private void SaveSettings()
    {
        try
        {
            MessengerConfigProvider.SaveSettings(_settings);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            GD.PushWarning("No se pudieron guardar los ajustes: " + ex.Message);
            _audit?.Warning(AuditCategory.App, "save-settings", "-", "failed", ex.Message);
        }
    }

    private bool _shutdown;

    private void Shutdown()
    {
        if (_shutdown || _stateManager is null)
        {
            return;
        }

        _shutdown = true;
        ThemeManager.ThemeChanged -= OnThemeChanged;
        SaveStateNow();
        _audit?.Info(AuditCategory.App, "exit", "-", "ok");
        _apiCts?.Cancel();
        _history?.Dispose(); // vuelca al disco los mensajes aún pendientes de escribir
        _api?.Dispose();
        _processes?.Dispose();
        _packer?.Dispose();
        _audit?.Dispose();
    }
}
