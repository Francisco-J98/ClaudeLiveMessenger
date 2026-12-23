using ClaudeLiveMessenger.Utilities;
using Godot;

namespace ClaudeLiveMessenger.UI;

/// <summary>
/// Ventana "Lista de Contactos": cabecera Aero con avatar, selector de estado y mensaje personal
/// (ruta del proyecto activo) y la lista de Contactos IA.
/// </summary>
public partial class ContactListView : VBoxContainer
{
    public static readonly string[] UserStatuses = ["online", "coding", "away"];

    private readonly List<(string Id, Button Button, AvatarView Avatar)> _contacts = [];
    private AvatarView _userAvatar = null!;
    private Label _userName = null!;
    private OptionButton _status = null!;
    private Label _personalMessage = null!;
    private Button _groupTitle = null!;
    private bool _groupCollapsed;
    private VBoxContainer _list = null!;
    private string? _activeId;
    private string _userStatus = "online";
    private int _contactCount;

    /// <summary>
    /// Cabecera con tu avatar, estado y mensaje personal. La ventana principal la coloca encima de las pestañas
    /// para que siga a la vista en todas ellas.
    /// </summary>
    public Control Header { get; private set; } = null!;

    public event Action<string>? ContactSelected;

    public event Action<string>? UserStatusChanged;

    public override void _Ready()
    {
        AddThemeConstantOverride("separation", 8);

        var header = new PanelContainer { ThemeTypeVariation = WlmThemeFactory.Header };
        AddChild(header);
        Header = header;

        var headerRow = new HBoxContainer();
        headerRow.AddThemeConstantOverride("separation", 10);
        header.AddChild(headerRow);

        _userAvatar = new AvatarView { CustomMinimumSize = new Vector2(64, 64), Initials = "TÚ", Fill = Color.FromHtml("#5B8DEF") };
        headerRow.AddChild(_userAvatar);

        var identity = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        identity.AddThemeConstantOverride("separation", 2);
        headerRow.AddChild(identity);

        _userName = new Label { Text = "CONTACTS_ME", ThemeTypeVariation = WlmThemeFactory.TitleLabel };
        identity.AddChild(_userName);

        _status = new OptionButton { CustomMinimumSize = new Vector2(0, WlmThemeFactory.MinTouchSize), FitToLongestItem = false };
        _status.AddItem("STATUS_ONLINE", 0);
        _status.AddItem("STATUS_CODING", 1);
        _status.AddItem("STATUS_AWAY", 2);
        _status.ItemSelected += index =>
        {
            _userStatus = UserStatuses[(int)index];
            RefreshUserRing();
            UserStatusChanged?.Invoke(_userStatus);
        };
        identity.AddChild(_status);

        _personalMessage = new Label
        {
            Text = "CONTACTS_NO_PROJECT",
            ThemeTypeVariation = WlmThemeFactory.MutedLabel,
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
        };
        identity.AddChild(_personalMessage);

        // Grupo plegable, como los grupos de contactos de Messenger.
        _groupTitle = new Button
        {
            Text = "CONTACTS_GROUP_AI",
            Flat = true,
            Alignment = HorizontalAlignment.Left,
            CustomMinimumSize = new Vector2(0, WlmThemeFactory.MinTouchSize),
            FocusMode = FocusModeEnum.None,
        };
        _groupTitle.Pressed += () =>
        {
            _groupCollapsed = !_groupCollapsed;
            _list.Visible = !_groupCollapsed;
            UpdateGroupTitle();
        };
        AddChild(_groupTitle);

        var scroll = new ScrollContainer
        {
            SizeFlagsVertical = SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
        };
        AddChild(scroll);

        _list = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _list.AddThemeConstantOverride("separation", 4);
        scroll.AddChild(_list);
    }

    public override void _Notification(int what)
    {
        if (what == NotificationTranslationChanged && _groupTitle is not null)
        {
            UpdateGroupTitle();
        }

        if (what == NotificationThemeChanged && _userAvatar is not null)
        {
            RefreshUserRing();
            foreach ((string _, Button _, AvatarView avatar) in _contacts)
            {
                avatar.Ring = GetThemeColor("status_online", WlmThemeFactory.Colors);
            }
        }
    }

    public void SetContacts(IReadOnlyList<AiContactDefinition> contacts)
    {
        foreach ((string _, Button button, AvatarView _) in _contacts)
        {
            button.QueueFree();
        }

        _contacts.Clear();
        foreach (AiContactDefinition contact in contacts)
        {
            var button = new Button
            {
                ThemeTypeVariation = WlmThemeFactory.ContactButton,
                CustomMinimumSize = new Vector2(0, 56),
                ToggleMode = true,
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                TooltipText = contact.SystemPrompt.Length > 160 ? contact.SystemPrompt[..160] + "…" : contact.SystemPrompt,
                AutoTranslateMode = AutoTranslateModeEnum.Disabled,
            };

            var row = new HBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
            row.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
            row.OffsetLeft = 6;
            row.AddThemeConstantOverride("separation", 10);
            button.AddChild(row);

            var avatar = new AvatarView
            {
                CustomMinimumSize = new Vector2(44, 44),
                SizeFlagsVertical = SizeFlags.ShrinkCenter,
                Initials = AvatarView.InitialsFrom(contact.ModelHint.Length > 0 ? contact.ModelHint + " " + contact.Id : contact.DisplayName),
                Fill = Color.FromString(contact.AvatarColor, Color.FromHtml("#2B7BD6")),
                Ring = GetThemeColor("status_online", WlmThemeFactory.Colors),
            };
            row.AddChild(avatar);

            var texts = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ShrinkCenter, MouseFilter = MouseFilterEnum.Ignore };
            texts.AddThemeConstantOverride("separation", 0);
            texts.AddChild(new Label { Text = ContactText.NameSource(contact), AutoTranslateMode = AutoTranslateModeEnum.Always, MouseFilter = MouseFilterEnum.Ignore });
            texts.AddChild(new Label
            {
                Text = ContactText.StatusSource(contact),
                AutoTranslateMode = AutoTranslateModeEnum.Always,
                ThemeTypeVariation = WlmThemeFactory.MutedLabel,
                TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
                MouseFilter = MouseFilterEnum.Ignore,
            });
            row.AddChild(texts);

            string id = contact.Id;
            button.Pressed += () => Activate(id, notify: true);
            _list.AddChild(button);
            _contacts.Add((id, button, avatar));
        }

        _contactCount = contacts.Count;
        UpdateGroupTitle();
        if (_activeId is not null)
        {
            Activate(_activeId, notify: false);
        }
    }

    public void SetActive(string contactId) => Activate(contactId, notify: false);

    private void UpdateGroupTitle()
    {
        _groupTitle.AutoTranslateMode = AutoTranslateModeEnum.Disabled;
        _groupTitle.Text = (_groupCollapsed ? "▸ " : "▾ ") + TranslationServer.Translate("CONTACTS_GROUP_AI") + $" ({_contactCount})";
    }

    public void SetUserName(string name)
    {
        _userName.Text = name;
        _userName.AutoTranslateMode = AutoTranslateModeEnum.Disabled;
        _userAvatar.Initials = AvatarView.InitialsFrom(name);
    }

    public void SetUserStatus(string status)
    {
        int index = Array.IndexOf(UserStatuses, status);
        _userStatus = index >= 0 ? status : "online";
        _status.Select(Math.Max(0, index));
        RefreshUserRing();
    }

    /// <summary>El "mensaje personal" muestra la ruta del proyecto activo.</summary>
    public void SetProjectPath(string? path)
    {
        if (string.IsNullOrEmpty(path))
        {
            _personalMessage.Text = "CONTACTS_NO_PROJECT";
            _personalMessage.AutoTranslateMode = AutoTranslateModeEnum.Always;
            _personalMessage.TooltipText = string.Empty;
        }
        else
        {
            _personalMessage.Text = path;
            _personalMessage.AutoTranslateMode = AutoTranslateModeEnum.Disabled;
            _personalMessage.TooltipText = path;
        }
    }

    private void Activate(string id, bool notify)
    {
        _activeId = id;
        foreach ((string contactId, Button button, AvatarView _) in _contacts)
        {
            button.SetPressedNoSignal(contactId == id);
        }

        if (notify)
        {
            ContactSelected?.Invoke(id);
        }
    }

    private void RefreshUserRing()
    {
        string key = _userStatus switch
        {
            "coding" => "status_coding",
            "away" => "status_away",
            _ => "status_online",
        };
        _userAvatar.Ring = GetThemeColor(key, WlmThemeFactory.Colors);
    }
}
