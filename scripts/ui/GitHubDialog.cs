using System.Globalization;
using ClaudeLiveMessenger.Core;
using ClaudeLiveMessenger.Utilities;
using Godot;

namespace ClaudeLiveMessenger.UI;

/// <summary>
/// "Conectar GitHub": token cifrado (PAT), repositorio y rama detectados del proyecto, revisión de cambios con
/// filtro de <c>.uid</c> huérfanos y botón <c>Commit, Push y abrir PR</c> en un clic (0 tokens de IA).
/// </summary>
public partial class GitHubDialog : AcceptDialog
{
    private const string TokenUrl = "https://github.com/settings/personal-access-tokens/new";

    private GitWorkflowService _git = null!;
    private GitHubBridgeClient _github = null!;
    private LocalSecretStore _secrets = null!;
    private ProcessTreeManager _processes = null!;
    private GitSettings _gitSettings = null!;
    private AuditLogger? _audit;
    private string _root = string.Empty;
    private string? _owner;
    private string? _repo;
    private string? _currentBranch;
    private bool _refreshing;
    private bool _refreshAgain;
    private bool _running;

    private Label _account = null!;
    private HBoxContainer _tokenRow = null!;
    private LineEdit _token = null!;
    private Button _logout = null!;
    private Label _repoLabel = null!;
    private Tree _changes = null!;
    private Label _hygiene = null!;
    private LineEdit _branch = null!;
    private OptionButton _base = null!;
    private LineEdit _message = null!;
    private TextEdit _body = null!;
    private CheckBox _draft = null!;
    private Button _commitOnly = null!;
    private Button _commitPushPr = null!;
    private RichTextLabel _log = null!;

    public event Action<string>? PullRequestCreated;

    public event Action<string>? Committed;

    public void Initialize(GitWorkflowService git, GitHubBridgeClient github, LocalSecretStore secrets, ProcessTreeManager processes, GitSettings gitSettings, AuditLogger? audit)
    {
        _audit = audit;
        _git = git;
        _github = github;
        _secrets = secrets;
        _processes = processes;
        _gitSettings = gitSettings;
    }

    public override void _Ready()
    {
        Title = "GITHUB_TITLE";
        MinSize = new Vector2I(760, 680);
        OkButtonText = "GITHUB_CLOSE";

        var scroll = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        AddChild(scroll);
        var column = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        column.AddThemeConstantOverride("separation", 8);
        scroll.AddChild(column);

        // Cuenta.
        _account = new Label { AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled, ThemeTypeVariation = WlmThemeFactory.TitleLabel };
        column.AddChild(_account);
        _tokenRow = new HBoxContainer();
        _tokenRow.AddThemeConstantOverride("separation", 6);
        _token = new LineEdit { Secret = true, PlaceholderText = "GITHUB_TOKEN_PLACEHOLDER", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, CustomMinimumSize = new Vector2(0, WlmThemeFactory.MinTouchSize) };
        _tokenRow.AddChild(_token);
        _tokenRow.AddChild(MakeButton("GITHUB_SAVE_TOKEN", () => Run(SaveTokenAsync())));
        _token.TextSubmitted += _ => Run(SaveTokenAsync());
        _tokenRow.AddChild(MakeButton("GITHUB_CREATE_TOKEN", () => OS.ShellOpen(TokenUrl)));
        column.AddChild(_tokenRow);
        _logout = MakeButton("GITHUB_LOGOUT", () =>
        {
            try
            {
                _secrets.Remove(SecretKeys.GitHubToken);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.Cryptography.CryptographicException)
            {
                _secrets.Clear(); // almacén ilegible: cerrar sesión lo elimina entero
            }

            _audit?.Info(AuditCategory.Security, "token-removed", "github", "ok");
            Run(RefreshAsync());
        });
        column.AddChild(_logout);

        // Repositorio.
        _repoLabel = new Label { AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled, AutowrapMode = TextServer.AutowrapMode.WordSmart };
        column.AddChild(_repoLabel);

        column.AddChild(new Label { Text = "GITHUB_CHANGES", ThemeTypeVariation = WlmThemeFactory.MutedLabel });
        _changes = new Tree { Columns = 2, HideRoot = true, CustomMinimumSize = new Vector2(0, 200) };
        _changes.SetColumnExpand(1, false);
        _changes.SetColumnCustomMinimumWidth(1, 56);
        column.AddChild(_changes);
        _hygiene = new Label { ThemeTypeVariation = WlmThemeFactory.MutedLabel, AutowrapMode = TextServer.AutowrapMode.WordSmart, AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled };
        column.AddChild(_hygiene);

        var grid = new GridContainer { Columns = 2 };
        grid.AddThemeConstantOverride("h_separation", 8);
        grid.AddThemeConstantOverride("v_separation", 6);
        column.AddChild(grid);
        grid.AddChild(new Label { Text = "GITHUB_BRANCH" });
        _branch = new LineEdit { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, CustomMinimumSize = new Vector2(0, WlmThemeFactory.MinTouchSize) };
        grid.AddChild(_branch);
        grid.AddChild(new Label { Text = "GITHUB_BASE" });
        _base = new OptionButton { CustomMinimumSize = new Vector2(0, WlmThemeFactory.MinTouchSize) };
        grid.AddChild(_base);
        grid.AddChild(new Label { Text = "GITHUB_MESSAGE" });
        _message = new LineEdit { PlaceholderText = "GITHUB_MESSAGE_PLACEHOLDER", CustomMinimumSize = new Vector2(0, WlmThemeFactory.MinTouchSize) };
        grid.AddChild(_message);

        _body = new TextEdit { PlaceholderText = "GITHUB_BODY_PLACEHOLDER", CustomMinimumSize = new Vector2(0, 90), WrapMode = TextEdit.LineWrappingMode.Boundary };
        column.AddChild(_body);
        _draft = new CheckBox { Text = "GITHUB_DRAFT", CustomMinimumSize = new Vector2(0, WlmThemeFactory.MinTouchSize) };
        column.AddChild(_draft);

        var actions = new HFlowContainer();
        actions.AddThemeConstantOverride("h_separation", 8);
        _commitOnly = MakeButton("GITHUB_COMMIT_ONLY", () => Run(RunAsync(pushAndPr: false)));
        _commitPushPr = MakeButton("GITHUB_COMMIT_PUSH_PR", () => Run(RunAsync(pushAndPr: true)));
        actions.AddChild(_commitOnly);
        actions.AddChild(_commitPushPr);
        column.AddChild(actions);

        _log = new RichTextLabel { FitContent = true, ScrollActive = false, SelectionEnabled = true, AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled };
        column.AddChild(_log);
    }

    public async Task OpenForAsync(string projectRoot)
    {
        _root = projectRoot;
        _log.Clear();
        PopupCentered();
        await RefreshAsync();
    }

    /// <summary>
    /// Operación lanzada desde un botón: cualquier error inesperado se escribe en el registro del diálogo en lugar de
    /// perderse (antes el botón simplemente "no hacía nada").
    /// </summary>
    private async void Run(Task task)
    {
        try
        {
            await task;
        }
        catch (OperationCanceledException)
        {
            // Cierre de la app o tiempo de espera.
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            GD.PushError(ex.ToString());
            _audit?.Error(AuditCategory.GitHub, "dialog", _root, "failed", ex.Message);
            if (IsInstanceValid(this) && IsInsideTree())
            {
                Log(ex.Message, error: true);
            }
        }
    }

    /// <summary>
    /// Refresca cuenta, repositorio y cambios. Las llamadas que llegan mientras hay un refresco en curso se funden en
    /// uno más al terminar: dos refrescos a la vez duplicaban las filas de ramas y de archivos.
    /// </summary>
    private async Task RefreshAsync()
    {
        if (_refreshing)
        {
            _refreshAgain = true;
            return;
        }

        _refreshing = true;
        try
        {
            do
            {
                _refreshAgain = false;
                await RefreshCoreAsync();
            }
            while (_refreshAgain);
        }
        finally
        {
            _refreshing = false;
        }
    }

    private async Task RefreshCoreAsync()
    {
        bool hasToken = _secrets.TryGetOrDefault(SecretKeys.GitHubToken, out _);
        _tokenRow.Visible = !hasToken;
        _logout.Visible = hasToken;
        _account.Text = TranslationServer.Translate(hasToken ? "GITHUB_CHECKING" : "GITHUB_NO_TOKEN");
        if (hasToken)
        {
            try
            {
                GitHubUser user = await _github.GetAuthenticatedUserAsync();
                _account.Text = LocalizationManager.Format("GITHUB_CONNECTED_AS", user.Login);
            }
            catch (Exception ex) when (ex is GitHubApiException or HttpRequestException or TaskCanceledException or InvalidOperationException or System.Text.Json.JsonException)
            {
                _account.Text = LocalizationManager.Format("GITHUB_TOKEN_ERROR", ex.Message);
            }
        }

        try
        {
            await LoadRepositoryAsync(hasToken);
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            // git status falló (repositorio dañado, carpeta desmontada…): se muestra y se desactivan las acciones.
            Log(ex.Message, error: true);
            SetActionsEnabled(false, false);
        }
    }

    private async Task LoadRepositoryAsync(bool hasToken)
    {
        _changes.Clear();
        _owner = _repo = null;
        bool isRepo;
        try
        {
            isRepo = await _git.IsRepositoryAsync(_root);
        }
        catch (System.ComponentModel.Win32Exception)
        {
            _repoLabel.Text = TranslationServer.Translate("GITHUB_GIT_MISSING");
            SetActionsEnabled(false, false);
            return;
        }

        if (!isRepo)
        {
            _repoLabel.Text = TranslationServer.Translate("GITHUB_NOT_A_REPO");
            SetActionsEnabled(false, false);
            return;
        }

        _currentBranch = await _git.GetCurrentBranchAsync(_root);
        string? remote = await _git.GetRemoteUrlAsync(_root);
        bool isGitHub = remote is not null && GitHubBridgeClient.TryParseRepositoryUrl(remote, out string owner, out string repo) && SetRepo(owner, repo);
        _repoLabel.Text = isGitHub
            ? LocalizationManager.Format("GITHUB_REPO", $"{_owner}/{_repo}", _currentBranch ?? "?")
            : LocalizationManager.Format("GITHUB_REMOTE_NOT_GITHUB", remote ?? "-");

        // Ramas base.
        _base.Clear();
        string defaultBase = _gitSettings.DefaultBaseBranch;
        if (isGitHub && hasToken)
        {
            try
            {
                GitHubRepository info = await _github.GetRepositoryAsync(_owner!, _repo!);
                defaultBase = info.DefaultBranch;
                foreach (GitHubBranch branch in await _github.ListBranchesAsync(_owner!, _repo!))
                {
                    _base.AddItem(branch.Name);
                }
            }
            catch (Exception ex) when (ex is GitHubApiException or HttpRequestException or TaskCanceledException or InvalidOperationException or System.Text.Json.JsonException)
            {
                Log(LocalizationManager.Format("GITHUB_API_ERROR", ex.Message), error: true);
            }
        }

        if (_base.ItemCount == 0)
        {
            _base.AddItem(defaultBase);
        }

        for (int i = 0; i < _base.ItemCount; i++)
        {
            if (_base.GetItemText(i) == defaultBase)
            {
                _base.Select(i);
            }
        }

        _branch.Text = _currentBranch is null || _currentBranch == defaultBase
            ? "clm/" + DateTime.Now.ToString("yyyyMMdd-HHmm", CultureInfo.InvariantCulture)
            : _currentBranch;

        // Cambios con higiene de .uid.
        IReadOnlyList<GitFileChange> status = await _git.GetStatusAsync(_root);
        GitChangeReview review = GitWorkflowService.Review(status, _root, _gitSettings.RelevantExtensions, _gitSettings.ExcludeOrphanUid);
        TreeItem root = _changes.CreateItem();
        AddChanges(root, review.Relevant, true, enabled: true);
        AddChanges(root, review.CompanionUids, true, enabled: true);
        AddChanges(root, review.Other, false, enabled: true);
        AddChanges(root, review.OrphanUids, false, enabled: false);
        _hygiene.Text = LocalizationManager.Format("GITHUB_HYGIENE", review.Relevant.Count, review.CompanionUids.Count, review.OrphanUids.Count, review.Other.Count);

        SetActionsEnabled(status.Count > 0, status.Count > 0 && isGitHub && hasToken);
    }

    private bool SetRepo(string owner, string repo)
    {
        _owner = owner;
        _repo = repo;
        return true;
    }

    private void AddChanges(TreeItem root, IReadOnlyList<GitFileChange> changes, bool selected, bool enabled)
    {
        foreach (GitFileChange change in changes)
        {
            TreeItem item = _changes.CreateItem(root);
            item.SetCellMode(0, TreeItem.TreeCellMode.Check);
            item.SetText(0, change.Path);
            item.SetChecked(0, selected);
            item.SetEditable(0, enabled);
            item.SetMetadata(0, change.Path);
            item.SetAutoTranslateMode(0, Node.AutoTranslateModeEnum.Disabled);
            item.SetText(1, change.StatusLabel);
            item.SetAutoTranslateMode(1, Node.AutoTranslateModeEnum.Disabled);
            if (!enabled)
            {
                item.SetTooltipText(0, TranslationServer.Translate("GITHUB_ORPHAN_UID"));
                item.SetCustomColor(0, GetThemeColor("text_muted", WlmThemeFactory.Colors));
            }
        }
    }

    private List<string> SelectedPaths()
    {
        var paths = new List<string>();
        TreeItem? root = _changes.GetRoot();
        if (root is null)
        {
            return paths;
        }

        foreach (TreeItem item in root.GetChildren())
        {
            if (item.IsChecked(0) && item.IsEditable(0))
            {
                paths.Add(item.GetMetadata(0).AsString());
            }
        }

        return paths;
    }

    private async Task SaveTokenAsync()
    {
        string token = _token.Text.Trim();
        if (token.Length == 0)
        {
            return;
        }

        try
        {
            _secrets.Set(SecretKeys.GitHubToken, token);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.Cryptography.CryptographicException)
        {
            Log(ex.Message, error: true);
            return;
        }

        _token.Text = string.Empty;
        _audit?.Info(AuditCategory.Security, "token-saved", "github", "ok");
        await RefreshAsync();
    }

    private async Task RunAsync(bool pushAndPr)
    {
        if (_running)
        {
            return; // doble clic: un solo commit
        }

        List<string> paths = SelectedPaths();
        string message = _message.Text.Trim();
        string branch = _branch.Text.Trim();
        if (paths.Count == 0 || message.Length == 0 || !GitHubBridgeClient.IsValidBranchName(branch))
        {
            Log(TranslationServer.Translate("GITHUB_FORM_INVALID"), error: true);
            return;
        }

        _running = true;
        SetActionsEnabled(false, false);
        try
        {
            if (branch != _currentBranch)
            {
                if (!await Step("GITHUB_STEP_BRANCH", _git.CreateBranchAsync(_root, branch)))
                {
                    return;
                }

                _currentBranch = branch;
            }

            if (!await Step("GITHUB_STEP_STAGE", _git.StageAsync(_root, paths))
                || !await Step("GITHUB_STEP_COMMIT", _git.CommitAsync(_root, message)))
            {
                return;
            }

            Committed?.Invoke(message);
            if (!pushAndPr || _owner is null || _repo is null)
            {
                return;
            }

            bool pushed = await Step("GITHUB_STEP_PUSH", _github.PushBranchAsync(_processes, _gitSettings, _root, "origin", branch));
            _audit?.Write(pushed ? AuditLevel.Info : AuditLevel.Warning, AuditCategory.Git, "push", $"{_owner}/{_repo}:{branch}", pushed ? "ok" : "failed");
            if (!pushed)
            {
                return;
            }

            Log(TranslationServer.Translate("GITHUB_STEP_PR"), error: false);
            string body = _body.Text.Trim();
            GitHubPullRequest pr = await _github.CreatePullRequestAsync(_owner, _repo, message, branch, _base.GetItemText(_base.Selected), body.Length > 0 ? body : null, _draft.ButtonPressed);
            Log(LocalizationManager.Format("GITHUB_PR_CREATED", pr.Number, pr.HtmlUrl), error: false);
            _audit?.Info(AuditCategory.GitHub, "pull-request", $"{_owner}/{_repo}#{pr.Number}", "ok", pr.HtmlUrl);
            if (Uri.TryCreate(pr.HtmlUrl, UriKind.Absolute, out Uri? uri) && uri.Scheme == Uri.UriSchemeHttps && uri.Host == "github.com")
            {
                OS.ShellOpen(uri.AbsoluteUri);
            }

            PullRequestCreated?.Invoke(pr.HtmlUrl);
        }
        catch (Exception ex) when (ex is GitHubApiException or HttpRequestException or InvalidOperationException or ArgumentException or TaskCanceledException or System.ComponentModel.Win32Exception or IOException or System.Text.Json.JsonException)
        {
            Log(ex.Message, error: true);
            _audit?.Error(AuditCategory.GitHub, "commit-push-pr", _root, "failed", ex.Message);
        }
        finally
        {
            _running = false;
        }

        // Fuera del finally: si recargar el repositorio falla, el error se muestra en vez de tapar el anterior.
        await RefreshAsync();
    }

    private async Task<bool> Step(string key, Task<ProcessResult> operation)
    {
        Log(TranslationServer.Translate(key), error: false);
        ProcessResult result = await operation;
        if (result.Succeeded)
        {
            return true;
        }

        string detail = (result.StandardError + "\n" + result.StandardOutput).Trim();
        Log(detail.Length > 0 ? detail : $"exit {result.ExitCode}", error: true);
        return false;
    }

    private void Log(string text, bool error)
    {
        _log.PushColor(GetThemeColor(error ? "light_red" : "text", WlmThemeFactory.Colors));
        _log.AddText(text);
        _log.Pop();
        _log.Newline();
    }

    private void SetActionsEnabled(bool commit, bool pushAndPr)
    {
        _commitOnly.Disabled = !commit;
        _commitPushPr.Disabled = !pushAndPr;
    }

    private static Button MakeButton(string key, Action onPressed)
    {
        var button = new Button { Text = key, CustomMinimumSize = new Vector2(0, WlmThemeFactory.MinTouchSize) };
        button.Pressed += onPressed;
        return button;
    }
}
