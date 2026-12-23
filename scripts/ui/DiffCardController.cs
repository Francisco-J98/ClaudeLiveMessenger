using System.Globalization;
using ClaudeLiveMessenger.Core;
using ClaudeLiveMessenger.Utilities;
using Godot;

namespace ClaudeLiveMessenger.UI;

/// <summary>
/// Tarjeta desplegable de "Parches Multi-Archivo" con vista previa rojo/verde y botones
/// <c>Aplicar Todo</c> / <c>Deshacer</c> / <c>Descartar</c>.
/// </summary>
public partial class DiffCardController : PanelContainer
{
    public enum CardState
    {
        Preview,
        Applying,
        Applied,
        Failed,
        Undone,
        Discarded,
    }

    private Label _title = null!;
    private Label _status = null!;
    private Button _toggle = null!;
    private VBoxContainer _files = null!;
    private Button _apply = null!;
    private Button _undo = null!;
    private Button _discard = null!;
    private CheckBox _build = null!;
    private PatchPlan? _plan;
    private IReadOnlyList<string> _warnings = [];
    private CardState _state = CardState.Preview;
    private string? _message;
    private bool _filesVisible = true;

    public event Action<DiffCardController>? ApplyRequested;

    public event Action<DiffCardController>? UndoRequested;

    public event Action<DiffCardController>? DiscardRequested;

    public PatchPlan? Plan => _plan;

    public PatchTransaction? Transaction { get; set; }

    /// <summary>
    /// El último intento falló pero dejó el disco como estaba (p. ej. compilación fallida con rollback): se puede
    /// volver a pulsar "Aplicar todo", por ejemplo desmarcando la compilación.
    /// </summary>
    public bool CanRetry { get; set; }

    public bool BuildAfterApply => _build.ButtonPressed;

    public override void _Ready()
    {
        ThemeTypeVariation = WlmThemeFactory.Card;
        SizeFlagsHorizontal = SizeFlags.ExpandFill;

        var column = new VBoxContainer();
        column.AddThemeConstantOverride("separation", 8);
        AddChild(column);

        var header = new HBoxContainer();
        column.AddChild(header);

        _toggle = new Button { Text = "▼", Flat = true, CustomMinimumSize = new Vector2(WlmThemeFactory.MinTouchSize, WlmThemeFactory.MinTouchSize), AutoTranslateMode = AutoTranslateModeEnum.Disabled };
        _toggle.Pressed += () =>
        {
            _files.Visible = !_files.Visible;
            _filesVisible = _files.Visible;
            _toggle.Text = _files.Visible ? "▼" : "▶";
        };
        header.AddChild(_toggle);

        _title = new Label { SizeFlagsHorizontal = SizeFlags.ExpandFill, ThemeTypeVariation = WlmThemeFactory.TitleLabel, AutoTranslateMode = AutoTranslateModeEnum.Disabled };
        header.AddChild(_title);

        _status = new Label { ThemeTypeVariation = WlmThemeFactory.MutedLabel, AutowrapMode = TextServer.AutowrapMode.WordSmart, AutoTranslateMode = AutoTranslateModeEnum.Disabled, Visible = false };
        column.AddChild(_status);

        _files = new VBoxContainer();
        _files.AddThemeConstantOverride("separation", 10);
        column.AddChild(_files);

        var actions = new HFlowContainer();
        actions.AddThemeConstantOverride("h_separation", 8);
        column.AddChild(actions);

        _apply = MakeButton("PATCH_APPLY_ALL", () => ApplyRequested?.Invoke(this));
        _undo = MakeButton("PATCH_UNDO", () => UndoRequested?.Invoke(this));
        _discard = MakeButton("PATCH_DISCARD", () => DiscardRequested?.Invoke(this));
        _build = new CheckBox { Text = "PATCH_BUILD_AFTER", ButtonPressed = true, CustomMinimumSize = new Vector2(0, WlmThemeFactory.MinTouchSize) };
        actions.AddChild(_apply);
        actions.AddChild(_undo);
        actions.AddChild(_discard);
        actions.AddChild(_build);
    }

    public override void _Notification(int what)
    {
        if (what == NotificationPredelete)
        {
            // La tarjeta sale del hilo (cambio de contacto o de proyecto, reinicio del chat, cierre): se sueltan el
            // contenido de los archivos y las copias .bak, que de otro modo quedaban huérfanas en el disco.
            ReleaseResources();
            return;
        }

        // Tema o idioma nuevos: se repinta la vista previa conservando el estado de la tarjeta.
        if ((what == NotificationThemeChanged || what == NotificationTranslationChanged) && _plan is not null && _files is not null)
        {
            CardState state = _state;
            string? message = _message;
            bool visible = _filesVisible;
            Render();
            SetState(state, message);
            _files.Visible = visible;
            _toggle.Text = visible ? "▼" : "▶";
        }
    }

    public void ShowPlan(PatchPlan plan, IReadOnlyList<string> warnings, bool buildAfterApply)
    {
        ArgumentNullException.ThrowIfNull(plan);
        _plan = plan;
        _warnings = warnings;
        _build.ButtonPressed = buildAfterApply;
        Render();
        SetState(plan.IsValid ? CardState.Preview : CardState.Failed, plan.IsValid ? null : TranslationServer.Translate("PATCH_INVALID"));
    }

    /// <summary>Libera el contenido del plan y borra las copias de seguridad. La vista previa sigue visible.</summary>
    public void ReleaseResources()
    {
        Transaction?.Dispose();
        Transaction = null;
        _plan?.Release();
    }

    private void Render()
    {
        PatchPlan plan = _plan!;
        IReadOnlyList<string> warnings = _warnings;

        Span<char> stat = stackalloc char[FormatHelperZeroAlloc.MaxFormattedLength];
        FormatHelperZeroAlloc.TryFormatDiffStat(plan.TotalAdded, plan.TotalRemoved, stat, out int written);
        _title.Text = string.Format(CultureInfo.InvariantCulture, TranslationServer.Translate("PATCH_TITLE"), plan.Previews.Count, stat[..written].ToString());

        foreach (Node child in _files.GetChildren())
        {
            child.QueueFree();
        }

        foreach (FilePatchPreview preview in plan.Previews)
        {
            _files.AddChild(BuildFileBlock(preview));
        }

        foreach (string warning in warnings)
        {
            _files.AddChild(new Label { Text = "⚠ " + warning, AutowrapMode = TextServer.AutowrapMode.WordSmart, AutoTranslateMode = AutoTranslateModeEnum.Disabled });
        }
    }

    public void SetState(CardState state, string? message)
    {
        _state = state;
        _message = message;
        bool canApply = (state == CardState.Preview || (state == CardState.Failed && CanRetry)) && _plan is not null && _plan.IsValid;
        _apply.Disabled = !canApply;
        _undo.Disabled = state != CardState.Applied || Transaction is null;
        _discard.Disabled = state is CardState.Applying or CardState.Discarded or CardState.Applied or CardState.Undone;
        _build.Disabled = !canApply;

        _status.Visible = !string.IsNullOrEmpty(message);
        _status.Text = message ?? string.Empty;
        Color color = state switch
        {
            CardState.Applied => GetThemeColor("light_green", WlmThemeFactory.Colors),
            CardState.Failed => GetThemeColor("light_red", WlmThemeFactory.Colors),
            _ => GetThemeColor("text_muted", WlmThemeFactory.Colors),
        };
        _status.AddThemeColorOverride("font_color", color);

        if (state is CardState.Applied or CardState.Undone or CardState.Discarded)
        {
            _files.Visible = false;
            _toggle.Text = "▶";
        }

        _filesVisible = _files.Visible;
    }

    private Control BuildFileBlock(FilePatchPreview preview)
    {
        var block = new VBoxContainer();
        block.AddThemeConstantOverride("separation", 2);

        string operation = preview.Operation switch
        {
            PatchOperation.Create => TranslationServer.Translate("PATCH_OP_CREATE"),
            PatchOperation.Delete => TranslationServer.Translate("PATCH_OP_DELETE"),
            _ => TranslationServer.Translate("PATCH_OP_MODIFY"),
        };

        Span<char> stat = stackalloc char[FormatHelperZeroAlloc.MaxFormattedLength];
        FormatHelperZeroAlloc.TryFormatDiffStat(preview.Added, preview.Removed, stat, out int written);
        block.AddChild(new Label
        {
            Text = $"{preview.RelativePath}  ·  {operation}  ·  {stat[..written].ToString()}",
            AutoTranslateMode = AutoTranslateModeEnum.Disabled,
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
        });

        if (preview.Error is not null)
        {
            var error = new Label { Text = "✖ " + preview.Error, AutowrapMode = TextServer.AutowrapMode.WordSmart, AutoTranslateMode = AutoTranslateModeEnum.Disabled };
            error.AddThemeColorOverride("font_color", GetThemeColor("light_red", WlmThemeFactory.Colors));
            block.AddChild(error);
            return block;
        }

        var code = new PanelContainer { ThemeTypeVariation = WlmThemeFactory.CodeBlock };
        var text = new RichTextLabel
        {
            FitContent = true,
            ScrollActive = false,
            SelectionEnabled = true,
            AutowrapMode = TextServer.AutowrapMode.Arbitrary,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            AutoTranslateMode = AutoTranslateModeEnum.Disabled,
        };

        Color addedBg = GetThemeColor("diff_added_bg", WlmThemeFactory.Colors);
        Color addedFg = GetThemeColor("diff_added_text", WlmThemeFactory.Colors);
        Color removedBg = GetThemeColor("diff_removed_bg", WlmThemeFactory.Colors);
        Color removedFg = GetThemeColor("diff_removed_text", WlmThemeFactory.Colors);
        Color muted = GetThemeColor("text_muted", WlmThemeFactory.Colors);

        text.PushMono();
        foreach (DiffLine line in preview.Lines)
        {
            switch (line.Kind)
            {
                case DiffLineKind.Added:
                    text.PushBgcolor(addedBg);
                    text.PushColor(addedFg);
                    text.AddText("+ " + line.Text);
                    text.Pop();
                    text.Pop();
                    break;
                case DiffLineKind.Removed:
                    text.PushBgcolor(removedBg);
                    text.PushColor(removedFg);
                    text.AddText("- " + line.Text);
                    text.Pop();
                    text.Pop();
                    break;
                case DiffLineKind.Separator:
                    text.PushColor(muted);
                    text.AddText("  ⋯");
                    text.Pop();
                    break;
                default:
                    text.PushColor(muted);
                    text.AddText("  " + line.Text);
                    text.Pop();
                    break;
            }

            text.Newline();
        }

        text.Pop();
        code.AddChild(text);
        block.AddChild(code);
        return block;
    }

    private static Button MakeButton(string key, Action onPressed)
    {
        var button = new Button { Text = key, CustomMinimumSize = new Vector2(120, WlmThemeFactory.MinTouchSize) };
        button.Pressed += onPressed;
        return button;
    }
}
