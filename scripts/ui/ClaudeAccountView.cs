using ClaudeLiveMessenger.Core;
using Godot;

namespace ClaudeLiveMessenger.UI;

/// <summary>
/// Pestaña "Claude": plan declarado, aviso de que la sesión vive en el navegador, accesos a claude.ai y a sus ajustes,
/// Proyectos activos de claude.ai (registrados por el usuario y vinculables a la carpeta actual) y proyectos locales recientes.
/// </summary>
public partial class ClaudeAccountView : ScrollContainer
{
    private Label _plan = null!;
    private VBoxContainer _projects = null!;
    private VBoxContainer _recent = null!;
    private LineEdit _newName = null!;
    private LineEdit _newUrl = null!;
    private CheckBox _linkToCurrent = null!;
    private Label _addError = null!;

    public event Action? OpenClaudeRequested;

    public event Action? OpenSettingsRequested;

    public event Action<string>? OpenUrlRequested;

    public event Action<string, string, bool>? AddProjectRequested;

    public event Action<string>? RemoveProjectRequested;

    public event Action<string>? OpenLocalProjectRequested;

    /// <summary>Pide quitar una carpeta de los recientes (solo de la lista; los archivos no se tocan).</summary>
    public event Action<string>? RemoveRecentRequested;

    public event Action<bool>? AutoOpenBrowserChanged;

    private CheckButton _autoOpen = null!;
    private CheckButton _apiEnabled = null!;
    private CheckBox _apiWarn = null!;
    private LineEdit _apiKey = null!;
    private Label _apiKeyStatus = null!;
    private Label _apiSession = null!;

    /// <summary>El usuario pulsó el interruptor del modo API (el controlador muestra el aviso y decide).</summary>
    public event Action<bool>? ApiEnableToggled;

    /// <summary>Guardar la clave API escrita (se cifra en LocalSecretStore).</summary>
    public event Action<string>? ApiKeySaveRequested;

    public event Action? ApiKeyDeleteRequested;

    /// <summary>Marcar o desmarcar "Mostrar siempre el aviso de créditos".</summary>
    public event Action<bool>? ApiWarningToggled;

    public override void _Ready()
    {
        HorizontalScrollMode = ScrollMode.Disabled;
        var column = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        column.AddThemeConstantOverride("separation", 8);
        AddChild(column);

        // Cuenta.
        var account = new PanelContainer { ThemeTypeVariation = WlmThemeFactory.Header };
        column.AddChild(account);
        var accountColumn = new VBoxContainer();
        account.AddChild(accountColumn);
        _plan = new Label { ThemeTypeVariation = WlmThemeFactory.TitleLabel, AutoTranslateMode = AutoTranslateModeEnum.Disabled };
        accountColumn.AddChild(_plan);
        accountColumn.AddChild(new Label { Text = "CLAUDE_SESSION_NOTE", ThemeTypeVariation = WlmThemeFactory.MutedLabel, AutowrapMode = TextServer.AutowrapMode.WordSmart });
        var accountButtons = new HFlowContainer();
        accountButtons.AddThemeConstantOverride("h_separation", 6);
        accountButtons.AddChild(MakeButton("CLAUDE_OPEN", () => OpenClaudeRequested?.Invoke()));
        accountButtons.AddChild(MakeButton("CLAUDE_SETTINGS", () => OpenSettingsRequested?.Invoke()));
        accountColumn.AddChild(accountButtons);
        _autoOpen = new CheckButton { Text = "CLAUDE_AUTO_OPEN", TooltipText = "CLAUDE_AUTO_OPEN_TIP", CustomMinimumSize = new Vector2(0, WlmThemeFactory.MinTouchSize) };
        _autoOpen.Toggled += pressed => AutoOpenBrowserChanged?.Invoke(pressed);
        accountColumn.AddChild(_autoOpen);

        // Modo API opcional (de pago por uso). Desactivado por defecto.
        var api = new PanelContainer { ThemeTypeVariation = WlmThemeFactory.Card };
        column.AddChild(api);
        var apiColumn = new VBoxContainer();
        apiColumn.AddThemeConstantOverride("separation", 6);
        api.AddChild(apiColumn);
        apiColumn.AddChild(new Label { Text = "API_SECTION", ThemeTypeVariation = WlmThemeFactory.TitleLabel });
        apiColumn.AddChild(new Label { Text = "API_NOTE", ThemeTypeVariation = WlmThemeFactory.MutedLabel, AutowrapMode = TextServer.AutowrapMode.WordSmart });
        _apiEnabled = new CheckButton { Text = "API_ENABLE", TooltipText = "API_ENABLE_TIP", CustomMinimumSize = new Vector2(0, WlmThemeFactory.MinTouchSize) };
        _apiEnabled.Toggled += pressed => ApiEnableToggled?.Invoke(pressed);
        apiColumn.AddChild(_apiEnabled);
        _apiKey = new LineEdit { PlaceholderText = "API_KEY_PLACEHOLDER", Secret = true, CustomMinimumSize = new Vector2(0, WlmThemeFactory.MinTouchSize) };
        apiColumn.AddChild(_apiKey);
        var keyButtons = new HFlowContainer();
        keyButtons.AddThemeConstantOverride("h_separation", 6);
        keyButtons.AddChild(MakeButton("API_KEY_SAVE", () =>
        {
            string key = _apiKey.Text.Trim();
            _apiKey.Text = string.Empty;
            if (key.Length > 0)
            {
                ApiKeySaveRequested?.Invoke(key);
            }
        }));
        keyButtons.AddChild(MakeButton("API_KEY_DELETE", () => ApiKeyDeleteRequested?.Invoke()));
        apiColumn.AddChild(keyButtons);
        _apiKeyStatus = new Label { ThemeTypeVariation = WlmThemeFactory.MutedLabel, AutowrapMode = TextServer.AutowrapMode.WordSmart };
        apiColumn.AddChild(_apiKeyStatus);
        _apiWarn = new CheckBox { Text = "API_ALWAYS_WARN", ButtonPressed = true, CustomMinimumSize = new Vector2(0, WlmThemeFactory.MinTouchSize) };
        _apiWarn.Toggled += pressed => ApiWarningToggled?.Invoke(pressed);
        apiColumn.AddChild(_apiWarn);
        _apiSession = new Label { AutowrapMode = TextServer.AutowrapMode.WordSmart, AutoTranslateMode = AutoTranslateModeEnum.Disabled };
        apiColumn.AddChild(_apiSession);

        // Proyectos activos de claude.ai.
        column.AddChild(new Label { Text = "CLAUDE_PROJECTS", ThemeTypeVariation = WlmThemeFactory.MutedLabel });
        _projects = new VBoxContainer();
        _projects.AddThemeConstantOverride("separation", 4);
        column.AddChild(_projects);

        var add = new PanelContainer { ThemeTypeVariation = WlmThemeFactory.Card };
        column.AddChild(add);
        var addColumn = new VBoxContainer();
        addColumn.AddThemeConstantOverride("separation", 6);
        add.AddChild(addColumn);
        addColumn.AddChild(new Label { Text = "CLAUDE_ADD_PROJECT", AutowrapMode = TextServer.AutowrapMode.WordSmart });
        _newName = new LineEdit { PlaceholderText = "CLAUDE_PROJECT_NAME", CustomMinimumSize = new Vector2(0, WlmThemeFactory.MinTouchSize) };
        _newUrl = new LineEdit { PlaceholderText = "https://claude.ai/project/…", CustomMinimumSize = new Vector2(0, WlmThemeFactory.MinTouchSize) };
        _linkToCurrent = new CheckBox { Text = "CLAUDE_LINK_CURRENT", ButtonPressed = true, CustomMinimumSize = new Vector2(0, WlmThemeFactory.MinTouchSize) };
        _addError = new Label { Visible = false, AutowrapMode = TextServer.AutowrapMode.WordSmart };
        addColumn.AddChild(_newName);
        addColumn.AddChild(_newUrl);
        addColumn.AddChild(_linkToCurrent);
        addColumn.AddChild(_addError);
        addColumn.AddChild(MakeButton("CLAUDE_ADD_BUTTON", () =>
        {
            string url = _newUrl.Text.Trim();
            if (_newName.Text.Trim().Length == 0 || !WorkspaceStateManager.IsClaudeUrl(url))
            {
                _addError.Text = "CLAUDE_ADD_INVALID";
                _addError.Visible = true;
                _addError.AddThemeColorOverride("font_color", GetThemeColor("light_red", WlmThemeFactory.Colors));
                return;
            }

            _addError.Visible = false;
            AddProjectRequested?.Invoke(_newName.Text.Trim(), url, _linkToCurrent.ButtonPressed);
            _newName.Text = string.Empty;
            _newUrl.Text = string.Empty;
        }));

        // Proyectos locales recientes.
        column.AddChild(new Label { Text = "CLAUDE_RECENT_LOCAL", ThemeTypeVariation = WlmThemeFactory.MutedLabel });
        _recent = new VBoxContainer();
        _recent.AddThemeConstantOverride("separation", 4);
        column.AddChild(_recent);
    }

    public void SetAutoOpenBrowser(bool value) => _autoOpen.SetPressedNoSignal(value);

    /// <summary>Refleja el estado del modo API sin disparar eventos.</summary>
    public void SetApiState(bool enabled, bool hasKey, bool alwaysWarn)
    {
        _apiEnabled.SetPressedNoSignal(enabled);
        _apiWarn.SetPressedNoSignal(alwaysWarn);
        _apiKeyStatus.Text = hasKey ? "API_KEY_SAVED" : "API_KEY_MISSING";
    }

    /// <summary>Coste acumulado de la sesión (texto ya formateado y traducido).</summary>
    public void SetApiSessionCost(string text) => _apiSession.Text = text;

    public void SetPlan(string plan) =>
        _plan.Text = string.Format(System.Globalization.CultureInfo.InvariantCulture, TranslationServer.Translate("CLAUDE_PLAN"), plan);

    public void ShowProjects(IReadOnlyList<ClaudeProjectLink> projects, string? currentLocalRoot)
    {
        foreach (Node child in _projects.GetChildren())
        {
            child.QueueFree();
        }

        if (projects.Count == 0)
        {
            _projects.AddChild(new Label { Text = "CLAUDE_NO_PROJECTS", ThemeTypeVariation = WlmThemeFactory.MutedLabel, AutowrapMode = TextServer.AutowrapMode.WordSmart });
            return;
        }

        foreach (ClaudeProjectLink project in projects)
        {
            bool linked = currentLocalRoot is not null && project.LocalProjectPath is not null
                && ProjectIndexer.PathComparer.Equals(project.LocalProjectPath, currentLocalRoot);
            var row = new HBoxContainer();
            string label = project.Name + (linked ? "  · " + TranslationServer.Translate("CLAUDE_LINKED") : string.Empty);
            var open = new Button
            {
                Text = label,
                TooltipText = project.Url + (project.LocalProjectPath is null ? string.Empty : "\n↔ " + project.LocalProjectPath),
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                Alignment = HorizontalAlignment.Left,
                ClipText = true,
                CustomMinimumSize = new Vector2(0, WlmThemeFactory.MinTouchSize),
                ThemeTypeVariation = WlmThemeFactory.ContactButton,
                AutoTranslateMode = AutoTranslateModeEnum.Disabled,
            };
            if (linked)
            {
                open.AddThemeColorOverride("font_color", GetThemeColor("accent", WlmThemeFactory.Colors));
            }

            string url = project.Url;
            open.Pressed += () => OpenUrlRequested?.Invoke(url);
            row.AddChild(open);

            var remove = new Button { Text = "✕", TooltipText = "CLAUDE_REMOVE", CustomMinimumSize = new Vector2(WlmThemeFactory.MinTouchSize, WlmThemeFactory.MinTouchSize), AutoTranslateMode = AutoTranslateModeEnum.Disabled };
            remove.Pressed += () => RemoveProjectRequested?.Invoke(url);
            row.AddChild(remove);
            _projects.AddChild(row);
        }
    }

    /// <param name="recentProjects">Carpetas recientes, de la más reciente a la más antigua.</param>
    /// <param name="currentLocalRoot">Carpeta abierta ahora: no se puede quitar mientras esté abierta.</param>
    public void ShowRecent(IReadOnlyList<string> recentProjects, string? currentLocalRoot)
    {
        foreach (Node child in _recent.GetChildren())
        {
            child.QueueFree();
        }

        if (recentProjects.Count == 0)
        {
            _recent.AddChild(new Label { Text = "CLAUDE_NO_RECENT", ThemeTypeVariation = WlmThemeFactory.MutedLabel, AutowrapMode = TextServer.AutowrapMode.WordSmart });
            return;
        }

        foreach (string path in recentProjects)
        {
            bool isOpen = currentLocalRoot is not null && ProjectIndexer.PathComparer.Equals(path, currentLocalRoot);
            var row = new HBoxContainer();
            var button = new Button
            {
                Text = Path.GetFileName(path.TrimEnd('/', '\\')),
                TooltipText = path,
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                Alignment = HorizontalAlignment.Left,
                ClipText = true,
                CustomMinimumSize = new Vector2(0, WlmThemeFactory.MinTouchSize),
                ThemeTypeVariation = WlmThemeFactory.ContactButton,
                AutoTranslateMode = AutoTranslateModeEnum.Disabled,
            };
            string target = path;
            button.Pressed += () => OpenLocalProjectRequested?.Invoke(target);
            row.AddChild(button);

            var remove = new Button
            {
                Text = "✕",
                TooltipText = isOpen ? "CLAUDE_RECENT_REMOVE_OPEN" : "CLAUDE_RECENT_REMOVE",
                Disabled = isOpen,
                CustomMinimumSize = new Vector2(WlmThemeFactory.MinTouchSize, WlmThemeFactory.MinTouchSize),
                AutoTranslateMode = AutoTranslateModeEnum.Disabled,
            };
            remove.Pressed += () => RemoveRecentRequested?.Invoke(target);
            row.AddChild(remove);
            _recent.AddChild(row);
        }
    }

    private static Button MakeButton(string key, Action onPressed)
    {
        var button = new Button { Text = key, CustomMinimumSize = new Vector2(0, WlmThemeFactory.MinTouchSize) };
        button.Pressed += onPressed;
        return button;
    }
}
