using System.Globalization;
using ClaudeLiveMessenger.Core;
using ClaudeLiveMessenger.Utilities;
using Godot;

namespace ClaudeLiveMessenger.UI;

/// <summary>
/// Ventana de Conversación: cabecera del contacto, historial con burbujas y bloques de código copiables,
/// avatares laterales, tarjetas de parche y caja de petición con los botones de envío y Zumbido.
/// </summary>
public partial class ChatWindowView : VBoxContainer
{
    private const int MaxRenderedEntries = 120;

    private AvatarView _contactAvatar = null!;
    private Label _contactName = null!;
    private Label _contactStatus = null!;
    private ScrollContainer _scroll = null!;
    private VBoxContainer _messages = null!;
    private AvatarView _sideContactAvatar = null!;
    private AvatarView _sideUserAvatar = null!;
    private TextEdit _request = null!;
    private AiContactDefinition? _contact;
    private string _userDisplayName = string.Empty;
    private readonly List<(Label Label, ChatEntry Entry)> _headers = [];
    private Label? _emptyHint;
    private bool _scrollPending;

    /// <summary>"Copiar paquete" con el texto de la petición.</summary>
    public event Action<string>? CopyPackageRequested;

    public event Action? NudgeRequested;

    /// <summary>"Enviar por API" (solo visible con el modo API activado).</summary>
    public event Action<string>? ApiSendRequested;

    /// <summary>Cancelar el envío por API en curso.</summary>
    public event Action? ApiCancelRequested;

    /// <summary>El texto de la petición cambió (para actualizar el estimador de tokens mientras se escribe).</summary>
    public event Action? RequestTextChanged;

    private Button _apiSend = null!;
    private bool _apiBusy;

    public string RequestText => _request.Text;

    /// <summary>Nodos pintados en el hilo (burbujas y tarjetas). Acotado por <see cref="MaxRenderedEntries"/>.</summary>
    internal int RenderedCount => _messages.GetChildCount();

    internal const int MaxRendered = MaxRenderedEntries;

    public override void _Ready()
    {
        AddThemeConstantOverride("separation", 8);

        // Cabecera.
        var header = new PanelContainer { ThemeTypeVariation = WlmThemeFactory.Header };
        AddChild(header);
        var headerRow = new HBoxContainer();
        headerRow.AddThemeConstantOverride("separation", 10);
        header.AddChild(headerRow);

        _contactAvatar = new AvatarView { CustomMinimumSize = new Vector2(48, 48) };
        headerRow.AddChild(_contactAvatar);
        var titles = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ShrinkCenter };
        titles.AddThemeConstantOverride("separation", 0);
        _contactName = new Label { ThemeTypeVariation = WlmThemeFactory.TitleLabel, AutoTranslateMode = AutoTranslateModeEnum.Always };
        _contactStatus = new Label { ThemeTypeVariation = WlmThemeFactory.MutedLabel, AutoTranslateMode = AutoTranslateModeEnum.Always, TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis };
        titles.AddChild(_contactName);
        titles.AddChild(_contactStatus);
        headerRow.AddChild(titles);

        // Cuerpo: historial + columna de avatares.
        var body = new HBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        body.AddThemeConstantOverride("separation", 8);
        AddChild(body);

        var historyCard = new PanelContainer { ThemeTypeVariation = WlmThemeFactory.Card, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        body.AddChild(historyCard);
        _scroll = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        historyCard.AddChild(_scroll);
        _messages = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _messages.AddThemeConstantOverride("separation", 10);
        _scroll.AddChild(_messages);

        var side = new VBoxContainer { CustomMinimumSize = new Vector2(96, 0) };
        _sideContactAvatar = new AvatarView { CustomMinimumSize = new Vector2(96, 96) };
        _sideUserAvatar = new AvatarView { CustomMinimumSize = new Vector2(96, 96), Fill = Color.FromHtml("#5B8DEF") };
        side.AddChild(_sideContactAvatar);
        side.AddChild(new Control { SizeFlagsVertical = SizeFlags.ExpandFill });
        side.AddChild(_sideUserAvatar);
        body.AddChild(side);

        // Petición.
        var composer = new PanelContainer { ThemeTypeVariation = WlmThemeFactory.Card };
        AddChild(composer);
        var composerRow = new HBoxContainer();
        composerRow.AddThemeConstantOverride("separation", 8);
        composer.AddChild(composerRow);

        _request = new TextEdit
        {
            PlaceholderText = "CHAT_REQUEST_PLACEHOLDER",
            CustomMinimumSize = new Vector2(0, 88),
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            WrapMode = TextEdit.LineWrappingMode.Boundary,
        };
        _request.TextChanged += () => RequestTextChanged?.Invoke();
        _request.GuiInput += OnRequestGuiInput;
        composerRow.AddChild(_request);

        var buttons = new VBoxContainer();
        buttons.AddThemeConstantOverride("separation", 6);
        composerRow.AddChild(buttons);

        var send = new Button { Text = "CHAT_SEND_PACKAGE", CustomMinimumSize = new Vector2(150, WlmThemeFactory.MinTouchSize), TooltipText = "CHAT_SEND_PACKAGE_TOOLTIP" };
        send.Pressed += () => CopyPackageRequested?.Invoke(_request.Text);
        buttons.AddChild(send);

        _apiSend = new Button { Text = "CHAT_SEND_API", CustomMinimumSize = new Vector2(150, WlmThemeFactory.MinTouchSize), TooltipText = "CHAT_SEND_API_TOOLTIP", Visible = false };
        _apiSend.Pressed += () =>
        {
            if (_apiBusy)
            {
                ApiCancelRequested?.Invoke();
            }
            else
            {
                ApiSendRequested?.Invoke(_request.Text);
            }
        };
        buttons.AddChild(_apiSend);

        var nudge = new Button { Text = "CHAT_NUDGE", CustomMinimumSize = new Vector2(150, WlmThemeFactory.MinTouchSize), TooltipText = "CHAT_NUDGE_TOOLTIP" };
        nudge.Pressed += () => NudgeRequested?.Invoke();
        buttons.AddChild(nudge);
    }

    /// <summary>
    /// Ctrl+Intro (Cmd+Intro en macOS) envía la petición: por API si el modo API está activado, o copiando el paquete.
    /// </summary>
    private void OnRequestGuiInput(InputEvent @event)
    {
        if (@event is not InputEventKey { Pressed: true, Echo: false } key
            || key.Keycode is not (Key.Enter or Key.KpEnter)
            || !key.IsCommandOrControlPressed())
        {
            return;
        }

        _request.AcceptEvent();
        if (_apiSend.Visible)
        {
            if (!_apiBusy)
            {
                ApiSendRequested?.Invoke(_request.Text);
            }
        }
        else
        {
            CopyPackageRequested?.Invoke(_request.Text);
        }
    }

    /// <summary>Lleva el foco a la caja de petición.</summary>
    public void FocusRequest() => _request.GrabFocus();

    public override void _Notification(int what)
    {
        if (what == NotificationTranslationChanged)
        {
            _headers.RemoveAll(h => !IsLive(h.Label));
            foreach ((Label label, ChatEntry entry) in _headers)
            {
                label.Text = HeaderText(entry);
            }
        }
        else if (what == NotificationThemeChanged && _contactAvatar is not null)
        {
            Color online = GetThemeColor("status_online", WlmThemeFactory.Colors);
            _contactAvatar.Ring = online;
            _sideContactAvatar.Ring = online;
        }
    }

    public void SetContact(AiContactDefinition contact)
    {
        ArgumentNullException.ThrowIfNull(contact);
        _contact = contact;
        _contactName.Text = ContactText.NameSource(contact);
        _contactStatus.Text = ContactText.StatusSource(contact);
        Color fill = Color.FromString(contact.AvatarColor, Color.FromHtml("#2B7BD6"));
        string initials = AvatarView.InitialsFrom(contact.ModelHint + " " + contact.Id);
        foreach (AvatarView avatar in new[] { _contactAvatar, _sideContactAvatar })
        {
            avatar.Fill = fill;
            avatar.Initials = initials;
            avatar.Ring = GetThemeColor("status_online", WlmThemeFactory.Colors);
        }
    }

    public void SetUser(string displayName, Color ring)
    {
        _userDisplayName = displayName;
        _sideUserAvatar.Initials = AvatarView.InitialsFrom(displayName);
        _sideUserAvatar.Ring = ring;
    }

    public void ClearRequest() => _request.Text = string.Empty;

    /// <summary>Muestra u oculta "Enviar por API". Con el modo API desactivado solo queda el flujo Claude Pro.</summary>
    public void SetApiMode(bool enabled) => _apiSend.Visible = enabled;

    /// <summary>Mientras espera la respuesta, el botón pasa a "Cancelar".</summary>
    public void SetApiBusy(bool busy)
    {
        _apiBusy = busy;
        _apiSend.Text = busy ? "CHAT_API_CANCEL" : "CHAT_SEND_API";
    }

    public void ShowHistory(IReadOnlyList<ChatEntry> entries)
    {
        foreach (Node child in _messages.GetChildren())
        {
            _messages.RemoveChild(child);
            child.QueueFree();
        }

        _headers.Clear();
        _emptyHint = null;
        int start = Math.Max(0, entries.Count - MaxRenderedEntries);
        for (int i = start; i < entries.Count; i++)
        {
            _messages.AddChild(BuildEntry(entries[i]));
        }

        if (entries.Count == 0)
        {
            // Conversación vacía: guía de tres pasos en lugar de un panel en blanco.
            _emptyHint = new Label
            {
                Text = "CHAT_EMPTY_HINT",
                ThemeTypeVariation = WlmThemeFactory.MutedLabel,
                AutowrapMode = TextServer.AutowrapMode.WordSmart,
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
            };
            _messages.AddChild(_emptyHint);
        }

        ScrollToBottom();
    }

    public void AddEntry(ChatEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        Append(BuildEntry(entry));
    }

    /// <summary>Inserta una tarjeta (p. ej. de parche) en el hilo.</summary>
    public void AddCard(Control card) => Append(card);

    private void Append(Control node)
    {
        if (_emptyHint is not null)
        {
            _messages.RemoveChild(_emptyHint);
            _emptyHint.QueueFree();
            _emptyHint = null;
        }

        _messages.AddChild(node);
        TrimOldest();
        ScrollToBottom();
    }

    /// <summary>
    /// Mantiene acotado el número de nodos del hilo. Antes solo se limitaba al recargar el historial, así que una
    /// sesión larga acumulaba burbujas (y sus RichTextLabel) sin fin.
    /// </summary>
    private void TrimOldest()
    {
        int excess = _messages.GetChildCount() - MaxRenderedEntries;
        for (int i = 0; i < excess; i++)
        {
            Node oldest = _messages.GetChild(0);
            _messages.RemoveChild(oldest);
            oldest.QueueFree();
        }

        if (excess > 0 || _headers.Count > MaxRenderedEntries * 2)
        {
            _headers.RemoveAll(h => !IsLive(h.Label));
        }
    }

    private static bool IsLive(Label label) => IsInstanceValid(label) && !label.IsQueuedForDeletion();

    private Control BuildEntry(ChatEntry entry)
    {
        string variation = entry.Author switch
        {
            ChatAuthor.User => WlmThemeFactory.BubbleUser,
            ChatAuthor.Contact => WlmThemeFactory.BubbleContact,
            _ => WlmThemeFactory.BubbleSystem,
        };

        var bubble = new PanelContainer { ThemeTypeVariation = variation, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        var column = new VBoxContainer();
        column.AddThemeConstantOverride("separation", 6);
        bubble.AddChild(column);

        var header = new Label
        {
            Text = HeaderText(entry),
            ThemeTypeVariation = WlmThemeFactory.MutedLabel,
            AutoTranslateMode = AutoTranslateModeEnum.Disabled,
        };
        column.AddChild(header);
        _headers.Add((header, entry));

        foreach (MessageSegment segment in MessageSegmenter.Split(entry.Text))
        {
            column.AddChild(segment.IsCode ? BuildCodeBlock(segment) : BuildText(segment.Text, entry.Kind));
        }

        return bubble;
    }

    private string HeaderText(ChatEntry entry)
    {
        string who = entry.Author switch
        {
            ChatAuthor.User => string.IsNullOrEmpty(_userDisplayName) ? TranslationServer.Translate("CONTACTS_ME") : _userDisplayName,
            ChatAuthor.Contact => _contact is null ? "Claude" : ContactText.TranslatedName(_contact),
            _ => "Claude Live Messenger",
        };
        string time = entry.Timestamp.ToLocalTime().ToString("HH:mm", CultureInfo.InvariantCulture);
        return string.Format(CultureInfo.InvariantCulture, TranslationServer.Translate("CHAT_SAYS"), who) + "   " + time;
    }

    private Control BuildText(string text, ChatEntryKind kind)
    {
        var label = new RichTextLabel
        {
            FitContent = true,
            ScrollActive = false,
            SelectionEnabled = true,
            ContextMenuEnabled = true,
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            AutoTranslateMode = AutoTranslateModeEnum.Disabled,
        };

        if (kind is ChatEntryKind.Nudge)
        {
            label.PushColor(GetThemeColor("accent", WlmThemeFactory.Colors));
            label.AddText(text);
            label.Pop();
        }
        else
        {
            label.AddText(text);
        }

        return label;
    }

    private static Control BuildCodeBlock(MessageSegment segment)
    {
        var panel = new PanelContainer { ThemeTypeVariation = WlmThemeFactory.CodeBlock, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        var column = new VBoxContainer();
        panel.AddChild(column);

        var bar = new HBoxContainer();
        bar.AddChild(new Label
        {
            Text = segment.Language.Length > 0 ? segment.Language : "code",
            ThemeTypeVariation = WlmThemeFactory.MutedLabel,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            AutoTranslateMode = AutoTranslateModeEnum.Disabled,
        });
        var copy = new Button { Text = "CHAT_COPY_CODE", CustomMinimumSize = new Vector2(96, WlmThemeFactory.MinTouchSize) };
        string code = segment.Text;
        copy.Pressed += () => DisplayServer.ClipboardSet(code);
        bar.AddChild(copy);
        column.AddChild(bar);

        var text = new RichTextLabel
        {
            FitContent = true,
            ScrollActive = false,
            SelectionEnabled = true,
            AutowrapMode = TextServer.AutowrapMode.Arbitrary,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            AutoTranslateMode = AutoTranslateModeEnum.Disabled,
        };
        text.PushMono();
        text.AddText(code);
        text.Pop();
        column.AddChild(text);
        return panel;
    }

    /// <summary>
    /// Baja al final cuando el contenido ya está maquetado. Los RichTextLabel con FitContent tardan un fotograma
    /// más en conocer su altura, por eso se esperan dos; varias llamadas seguidas se funden en una.
    /// </summary>
    private async void ScrollToBottom()
    {
        if (_scrollPending || !IsInsideTree())
        {
            return;
        }

        _scrollPending = true;
        try
        {
            SceneTree tree = GetTree();
            await ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            await ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            if (IsInstanceValid(this) && IsInstanceValid(_scroll) && _scroll.IsInsideTree())
            {
                _scroll.ScrollVertical = (int)_scroll.GetVScrollBar().MaxValue;
            }
        }
        finally
        {
            _scrollPending = false;
        }
    }
}
