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
    private int _measureVersion;
    private DiffCardController? _lastCard;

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
        GetWindow().MinSize = new Vector2I(960, 640);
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
        _history = new ChatHistoryStore(Path.Combine(userDir, "history"));
        _indexer = new ProjectIndexer(_settings.Packer);
        _packer = new ContextPackerZeroAlloc(_settings.Packer);
        _patcher = new AtomicDiffPatcher(_audit);
        _buildRunner = new DotnetBuildRunner(_processes, _settings.Build);
        _secrets = new LocalSecretStore(userDir);
        _git = new GitWorkflowService(_processes, _settings.Git, _audit);
        _api = new AnthropicApiBridge(_settings.AnthropicApi, () => _secrets.TryGet(SecretKeys.AnthropicApiKey, out string key) ? key : null);
        _github = new GitHubBridgeClient(_settings.GitHub, () => _secrets.TryGet(SecretKeys.GitHubToken, out string token) ? token : null);
        _audit?.Info(AuditCategory.App, "start", userDir, settings.UsedFallback ? "defaults" : "ok");
    }

    private void BuildLayout()
    {
        var background = new Panel { ThemeTypeVariation = WlmThemeFactory.Background };
        background.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(background);

        // Contenedor que sacude el Zumbido.
        _content = new Control();
        _content.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(_content);

        var margin = new MarginContainer();
        margin.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        foreach (string side in new[] { "margin_left", "margin_right", "margin_top", "margin_bottom" })
        {
            margin.AddThemeConstantOverride(side, 10);
        }

        _content.AddChild(margin);

        var root = new VBoxContainer();
        root.AddThemeConstantOverride("separation", 8);
        margin.AddChild(root);

        root.AddChild(BuildToolbar());

        var split = new HSplitContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        root.AddChild(split);

        var tabs = new TabContainer { CustomMinimumSize = new Vector2(330, 0) };
        split.AddChild(tabs);

        _contactList = GD.Load<PackedScene>(ContactListScene).Instantiate<ContactListView>();
        _contactList.Name = "TAB_CONTACTS";
        tabs.AddChild(_contactList);

        tabs.AddChild(BuildFilesTab());

        _claudeAccount = new ClaudeAccountView { Name = "TAB_CLAUDE" };
        tabs.AddChild(_claudeAccount);

        _chat = GD.Load<PackedScene>(ChatWindowScene).Instantiate<ChatWindowView>();
        _chat.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        split.AddChild(_chat);

        root.AddChild(BuildStatusBar());

        _nudge = new NudgeAnimator { PlaySound = _settings.Nudge.PlaySound };
        AddChild(_nudge);

        _folderDialog = new FileDialog
        {
            FileMode = FileDialog.FileModeEnum.OpenDir,
            Access = FileDialog.AccessEnum.Filesystem,
            UseNativeDialog = true,
            Title = "DIALOG_OPEN_FOLDER",
        };
        _folderDialog.DirSelected += dir => _ = OpenProjectAsync(dir);
        AddChild(_folderDialog);

        _gitHubDialog = new GitHubDialog();
        _gitHubDialog.Initialize(_git, _github, _secrets, _processes, _settings.Git, _audit);
        _gitHubDialog.Committed += message => AddEntry(ChatAuthor.System, ChatEntryKind.Text, LocalizationManager.Format("MSG_COMMITTED", message));
        _gitHubDialog.PullRequestCreated += url => AddEntry(ChatAuthor.System, ChatEntryKind.Text, LocalizationManager.Format("MSG_PR_CREATED", url));
        AddChild(_gitHubDialog);

        _measureTimer = new Godot.Timer { OneShot = true, WaitTime = 0.35 };
        _measureTimer.Timeout += () => _ = MeasureAsync();
        AddChild(_measureTimer);

        _contactList.ContactSelected += OnContactSelected;
        _contactList.UserStatusChanged += OnUserStatusChanged;
        _chat.CopyPackageRequested += text => _ = CopyPackageAsync(text);
        _chat.NudgeRequested += OnNudgeRequested;
        _chat.ApiSendRequested += OnApiSendRequested;
        _chat.ApiCancelRequested += () => _apiCts?.Cancel();
        _claudeAccount.ApiEnableToggled += OnApiEnableToggled;
        _claudeAccount.ApiKeySaveRequested += OnApiKeySave;
        _claudeAccount.ApiKeyDeleteRequested += OnApiKeyDelete;
        _claudeAccount.ApiWarningToggled += alwaysWarn =>
        {
            _settings.AnthropicApi.CostWarningDismissed = !alwaysWarn;
            MessengerConfigProvider.SaveSettings(_settings);
        };
        _fileTree.SelectionChanged += OnSelectionChanged;
        _claudeAccount.OpenClaudeRequested += OpenClaudeWeb;
        _claudeAccount.OpenSettingsRequested += () => OpenClaudeUrl(_settings.ClaudeSettingsUrl);
        _claudeAccount.OpenUrlRequested += OpenClaudeUrl;
        _claudeAccount.AddProjectRequested += OnAddClaudeProject;
        _claudeAccount.RemoveProjectRequested += OnRemoveClaudeProject;
        _claudeAccount.OpenLocalProjectRequested += path => _ = OpenProjectAsync(path);
        _claudeAccount.RemoveRecentRequested += OnRemoveRecentProject;
        _claudeAccount.AutoOpenBrowserChanged += value =>
        {
            _settings.AutoOpenBrowser = value;
            MessengerConfigProvider.SaveSettings(_settings);
        };
    }

    private Control BuildToolbar()
    {
        var bar = new HFlowContainer();
        bar.AddThemeConstantOverride("h_separation", 6);
        bar.AddThemeConstantOverride("v_separation", 6);

        bar.AddChild(ToolbarButton("TOOLBAR_CONNECT_LOCAL", "TOOLBAR_CONNECT_LOCAL_TIP", () => _folderDialog.PopupCentered(new Vector2I(900, 600))));
        bar.AddChild(ToolbarButton("TOOLBAR_GITHUB", "TOOLBAR_GITHUB_TIP", OpenGitHubDialog));
        bar.AddChild(ToolbarButton("TOOLBAR_COPY_PACKAGE", "TOOLBAR_COPY_PACKAGE_TIP", () => _ = CopyPackageAsync(_chat.RequestText)));
        bar.AddChild(ToolbarButton("TOOLBAR_PASTE_PATCH", "TOOLBAR_PASTE_PATCH_TIP", () => _ = PasteResponseAsync()));
        _buildButton = ToolbarButton("TOOLBAR_BUILD", "TOOLBAR_BUILD_TIP", () => _ = BuildProjectAsync());
        bar.AddChild(_buildButton);
        bar.AddChild(ToolbarButton("TOOLBAR_RESET_CHAT", "TOOLBAR_RESET_CHAT_TIP", ShowResetDialog));
        return bar;
    }

    private Control BuildFilesTab()
    {
        var column = new VBoxContainer { Name = "TAB_FILES" };
        column.AddThemeConstantOverride("separation", 8);

        var actions = new HFlowContainer();
        actions.AddThemeConstantOverride("h_separation", 6);
        actions.AddThemeConstantOverride("v_separation", 6);
        actions.AddChild(ToolbarButton("FILES_OPEN_FOLDER", "TOOLBAR_CONNECT_LOCAL_TIP", () => _folderDialog.PopupCentered(new Vector2I(900, 600))));
        actions.AddChild(ToolbarButton("FILES_EXPORT_MAP", "FILES_EXPORT_MAP_TIP", () => _ = ExportMapAsync()));
        column.AddChild(actions);

        _mapMode = new CheckButton { Text = "FILES_USE_PROJECT_MAP", TooltipText = "FILES_USE_PROJECT_MAP_TIP", CustomMinimumSize = new Vector2(0, WlmThemeFactory.MinTouchSize) };
        _mapMode.Toggled += pressed =>
        {
            _state.UseProjectKnowledgeMap = pressed;
            SaveState();
            _ = UpdateMapStatusAsync();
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

        _themeSelector = new OptionButton { TooltipText = "STATUS_THEME", CustomMinimumSize = new Vector2(150, 36) };
        _themeSelector.AddItem("THEME_LIGHT");
        _themeSelector.AddItem("THEME_DARK");
        _themeSelector.AddItem("THEME_NIGHT");
        _themeSelector.ItemSelected += index =>
        {
            _state.Theme = ThemeManager.SupportedThemes[(int)index];
            SaveState();
            ThemeManager.Apply(this, _state.Theme);
        };
        row.AddChild(_themeSelector);

        _localeSelector = new OptionButton { TooltipText = "STATUS_LANGUAGE", CustomMinimumSize = new Vector2(130, 36) };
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

    private static Button ToolbarButton(string key, string tooltipKey, Action onPressed)
    {
        var button = new Button
        {
            Text = key,
            TooltipText = tooltipKey,
            ThemeTypeVariation = WlmThemeFactory.ToolbarButton,
            CustomMinimumSize = new Vector2(WlmThemeFactory.MinTouchSize, WlmThemeFactory.MinTouchSize),
        };
        button.Pressed += onPressed;
        return button;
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
            _ = OpenProjectAsync(_state.LastProjectPath);
        }
        else
        {
            _ = UpdateMapStatusAsync();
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

        SetBusy("BUSY_INDEXING");
        try
        {
            ProjectIndex index = await Task.Run(() => _indexer.Index(directory));
            _index = index;
            WorkspaceStateManager.TouchProject(_state, index.Root);
            WorkspaceStateManager.RetainIndexedSelections(_state, index);
            SaveState();

            _fileTree.ShowIndex(index, _state.CheckedFiles, _state.IncludedFolders);
            _contactList.SetProjectPath(index.Root);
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
            SetBusy(null);
        }
    }

    private void OnSelectionChanged()
    {
        _state.CheckedFiles = _fileTree.GetCheckedFiles();
        _state.IncludedFolders = _fileTree.GetMapFolders();
        SaveState();
        ScheduleMeasure();
        _ = UpdateMapStatusAsync();
    }

    private void OnContactSelected(string id)
    {
        _state.ActiveContactId = id;
        SaveState();
        _chat.SetContact(ActiveContact);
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
        new(Path.GetFileName(_index!.Root), ActiveContact.SystemPrompt, _prompts.DiffProtocol, userRequest, _state.CheckedFiles)
        {
            IncludedFolders = _state.IncludedFolders,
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
        var box = new StyleBoxFlat { BgColor = color, AntiAliasing = true };
        box.SetCornerRadiusAll(7);
        _light.AddThemeStyleboxOverride("panel", box);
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
            return;
        }

        SetBusy("BUSY_PACKING");
        try
        {
            ProjectIndex index = _index;
            ContextPackRequest packRequest = BuildRequest(request);
            ContextPackResult result = await Task.Run(() => _packer.Pack(index, packRequest, _settings.TokenThresholds));
            DisplayServer.ClipboardSet(result.Text!);

            AddEntry(ChatAuthor.User, ChatEntryKind.Text, request);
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

            if (packRequest.InheritedSummary is not null)
            {
                // El resumen ya viaja en este paquete: no repetirlo en los siguientes.
                _state.InheritedSummary = null;
                SaveState();
            }

            AddEntry(ChatAuthor.System, ChatEntryKind.Package, summary);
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
        AddEntry(ChatAuthor.Contact, ChatEntryKind.Text, response);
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
        DiffCardController card = GD.Load<PackedScene>(DiffCardScene).Instantiate<DiffCardController>();
        _chat.AddCard(card);
        card.ShowPlan(plan, parsed.Warnings, _state.BuildAfterPatch);
        card.ApplyRequested += c => _ = ApplyPatchAsync(c);
        card.UndoRequested += OnUndoPatch;
        card.DiscardRequested += OnDiscardPatch;
        _lastCard = card;
    }

    private async Task ApplyPatchAsync(DiffCardController card)
    {
        if (card.Plan is null || _index is null)
        {
            return;
        }

        _state.BuildAfterPatch = card.BuildAfterApply;
        SaveState();
        card.SetState(DiffCardController.CardState.Applying, TranslationServer.Translate(card.BuildAfterApply ? "PATCH_APPLYING_BUILD" : "PATCH_APPLYING"));
        SetBusy(card.BuildAfterApply ? "BUSY_BUILDING" : "BUSY_PATCHING");

        string root = _index.Root;
        Func<CancellationToken, Task<BuildVerification>>? verify = card.BuildAfterApply ? ct => _buildRunner.BuildAsync(root, ct) : null;
        try
        {
            PatchApplyResult result = await _patcher.ApplyAsync(card.Plan, verify);
            if (result.Success)
            {
                card.Transaction = result.Transaction;
                string message = result.Build is null
                    ? TranslationServer.Translate("PATCH_APPLIED")
                    : LocalizationManager.Format("PATCH_APPLIED_BUILT", FormatDuration(result.Build.Duration));
                card.SetState(DiffCardController.CardState.Applied, message);
                AddEntry(ChatAuthor.System, ChatEntryKind.Patch, message + " " + string.Join(", ", card.Plan.Previews.Select(p => p.RelativePath)));
            }
            else
            {
                string detail = result.Build?.Summary is { Length: > 0 } summary ? "\n" + summary : string.Empty;
                card.SetState(DiffCardController.CardState.Failed, result.Message + detail);
                AddEntry(ChatAuthor.System, ChatEntryKind.Patch, result.Message + detail);
            }

            if (_settings.Nudge.Enabled && _settings.Nudge.OnPatchApplied)
            {
                _nudge.Nudge(_content);
            }

            await RefreshIndexAsync();
        }
        finally
        {
            SetBusy(null);
        }
    }

    private void OnUndoPatch(DiffCardController card)
    {
        if (card.Transaction is null)
        {
            return;
        }

        if (card.Transaction.Undo(out string? error))
        {
            card.SetState(DiffCardController.CardState.Undone, TranslationServer.Translate("PATCH_UNDONE"));
            AddEntry(ChatAuthor.System, ChatEntryKind.Patch, TranslationServer.Translate("PATCH_UNDONE"));
            _audit?.Info(AuditCategory.Patch, "undo", string.Join(',', card.Transaction.Files), "ok");
            _ = RefreshIndexAsync();
        }
        else
        {
            card.SetState(DiffCardController.CardState.Applied, error);
        }
    }

    private void OnDiscardPatch(DiffCardController card)
    {
        card.Transaction?.Dispose();
        card.Transaction = null;
        card.SetState(DiffCardController.CardState.Discarded, TranslationServer.Translate("PATCH_DISCARDED"));
    }

    private async Task RefreshIndexAsync()
    {
        if (_index is null)
        {
            return;
        }

        string root = _index.Root;
        _index = await Task.Run(() => _indexer.Index(root));
        WorkspaceStateManager.RetainIndexedSelections(_state, _index);
        _fileTree.ShowIndex(_index, _state.CheckedFiles, _state.IncludedFolders);
        SaveState();
        ScheduleMeasure();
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

        _buildButton.Disabled = true;
        SetBusy("BUSY_BUILDING");
        try
        {
            BuildVerification build = await _buildRunner.BuildAsync(_index.Root);
            string title = build.Success
                ? LocalizationManager.Format("BUILD_OK", FormatDuration(build.Duration))
                : LocalizationManager.Format("BUILD_FAILED", FormatDuration(build.Duration));
            AddEntry(ChatAuthor.System, ChatEntryKind.Build, build.Success ? title : title + "\n```\n" + build.Summary + "\n```");
            _audit?.Write(build.Success ? AuditLevel.Info : AuditLevel.Error, AuditCategory.Build, "dotnet-build", _index.Root, build.Success ? "ok" : "failed");
        }
        catch (System.ComponentModel.Win32Exception)
        {
            AddSystem("MSG_DOTNET_MISSING", persist: false, translate: true);
        }
        finally
        {
            _buildButton.Disabled = false;
            SetBusy(null);
        }

        if (_settings.Nudge.Enabled && _settings.Nudge.OnBuildFinished)
        {
            _nudge.Nudge(_content);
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
        List<string> folders = _state.IncludedFolders;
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
        if (!_state.UseProjectKnowledgeMap)
        {
            _mapStatus.Text = TranslationServer.Translate("MAP_INLINE");
            return;
        }

        if (_index is null || _state.UploadedMapFingerprint is null)
        {
            _mapStatus.Text = TranslationServer.Translate("MAP_NOT_EXPORTED");
            _mapStatus.AddThemeColorOverride("font_color", GetThemeColor("light_amber", WlmThemeFactory.Colors));
            return;
        }

        ProjectIndex index = _index;
        List<string> folders = _state.IncludedFolders;
        string current = await Task.Run(() => _packer.ComputeMapFingerprint(index, folders));
        bool upToDate = current == _state.UploadedMapFingerprint;
        _mapStatus.Text = TranslationServer.Translate(upToDate ? "MAP_UP_TO_DATE" : "MAP_STALE");
        _mapStatus.AddThemeColorOverride("font_color", GetThemeColor(upToDate ? "light_green" : "light_amber", WlmThemeFactory.Colors));
    }

    // ───────────────────────────── Reiniciar chat (heredar resumen) ─────────────────────────────

    private void ShowResetDialog()
    {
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

        _ = _gitHubDialog.OpenForAsync(_index.Root);
    }

    // ───────────────────────────── Tema e idioma en caliente ─────────────────────────────

    private void OnThemeChanged(string id)
    {
        ScheduleMeasure();
        _ = UpdateMapStatusAsync();
    }

    private void OnLocaleChanged()
    {
        _claudeAccount.SetPlan(_settings.ClaudePlan);
        RefreshApiState();
        RefreshClaudeAccount();
        ScheduleMeasure();
        _ = UpdateMapStatusAsync();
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

    private bool HasApiKey => _secrets.TryGet(SecretKeys.AnthropicApiKey, out string key) && key.Length > 0;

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
                MessengerConfigProvider.SaveSettings(_settings);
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
        MessengerConfigProvider.SaveSettings(_settings);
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

        _secrets.Set(SecretKeys.AnthropicApiKey, key);
        _audit?.Info(AuditCategory.Security, "api-key-saved", _secrets.CredentialsPath, "ok");
        AddSystem("API_KEY_STORED", persist: false, translate: true);
        RefreshApiState();
    }

    private void OnApiKeyDelete()
    {
        if (_secrets.Remove(SecretKeys.AnthropicApiKey))
        {
            _audit?.Info(AuditCategory.Security, "api-key-deleted", _secrets.CredentialsPath, "ok");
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

        ConfirmApiCost(() => _ = SendViaApiAsync(requestText));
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

            AddEntry(ChatAuthor.User, ChatEntryKind.Text, request);
            _chat.ClearRequest();
            ApiReply reply = await _api.SendAsync(conversation, turn, _apiCts.Token);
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
                    AddEntry(ChatAuthor.System, ChatEntryKind.Text, LocalizationManager.Format("API_REFUSED", reply.RefusalCategory ?? "-"));
                    AddEntry(ChatAuthor.System, ChatEntryKind.Text, CostLine(reply));
                    return;
            }

            if (packRequest.InheritedSummary is not null)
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

            AddEntry(ChatAuthor.System, ChatEntryKind.Text, CostLine(reply));
            if (_settings.Nudge.Enabled)
            {
                _nudge.Nudge(_content);
            }
        }
        catch (OperationCanceledException)
        {
            AddSystem("API_CANCELLED", persist: false, translate: true);
            _audit?.Info(AuditCategory.Api, "send", contact.Id, "cancelled");
        }
        finally
        {
            _apiCts.Dispose();
            _apiCts = null;
            _chat.SetApiBusy(false);
            SetBusy(null);
            RefreshApiState();
            ScheduleMeasure();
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
            _nudge.Nudge(_content);
        }
    }

    // ───────────────────────────── Utilidades ─────────────────────────────

    private void AddEntry(ChatAuthor author, ChatEntryKind kind, string text)
    {
        ChatEntry entry = _history.Append(HistoryKey, author, kind, text);
        _chat.AddEntry(entry);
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

    private void SaveState()
    {
        try
        {
            _stateManager.Save(_state);
        }
        catch (IOException ex)
        {
            GD.PushWarning("No se pudo guardar el estado: " + ex.Message);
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
        SaveState();
        _audit?.Info(AuditCategory.App, "exit", "-", "ok");
        _apiCts?.Cancel();
        _api?.Dispose();
        _processes?.Dispose();
        _packer?.Dispose();
        _audit?.Dispose();
    }
}
