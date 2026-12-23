using Godot;

namespace ClaudeLiveMessenger.UI;

/// <summary>
/// Avatar clásico de WLM dibujado con nodos y colores (sin imágenes): marco redondeado con el color del estado,
/// fondo con el color del contacto y su inicial.
/// </summary>
public partial class AvatarView : Control
{
    private string _initials = "?";
    private Color _fill = Color.FromHtml("#2B7BD6");
    private Color _ring = Color.FromHtml("#3CB043");

    // Los StyleBox se crean una vez y se reutilizan: antes cada redibujado (cambio de tema, de tamaño, de estado…)
    // creaba tres recursos nativos nuevos por avatar.
    private StyleBoxFlat? _ringBox;
    private StyleBoxFlat? _fillBox;
    private StyleBoxFlat? _glossBox;

    public AvatarView()
    {
        CustomMinimumSize = new Vector2(48, 48);
        MouseFilter = MouseFilterEnum.Ignore;
    }

    public string Initials
    {
        get => _initials;
        set
        {
            if (_initials == value)
            {
                return;
            }

            _initials = value;
            QueueRedraw();
        }
    }

    public Color Fill
    {
        get => _fill;
        set
        {
            if (_fill == value)
            {
                return;
            }

            _fill = value;
            QueueRedraw();
        }
    }

    public Color Ring
    {
        get => _ring;
        set
        {
            if (_ring == value)
            {
                return;
            }

            _ring = value;
            QueueRedraw();
        }
    }

    public static string InitialsFrom(string displayName)
    {
        string[] words = displayName.Split([' ', '-'], StringSplitOptions.RemoveEmptyEntries);
        return words.Length switch
        {
            0 => "?",
            1 => words[0][..1].ToUpperInvariant(),
            _ => string.Concat(words[0][..1], words[^1][..1]).ToUpperInvariant(),
        };
    }

    public override void _Draw()
    {
        float side = Mathf.Min(Size.X, Size.Y);
        var outer = new Rect2(Vector2.Zero, new Vector2(side, side));
        int radius = (int)(side * 0.22f);

        _ringBox ??= new StyleBoxFlat { AntiAliasing = true };
        _ringBox.BgColor = _ring;
        _ringBox.SetCornerRadiusAll(radius);
        DrawStyleBox(_ringBox, outer);

        float inset = Mathf.Max(3f, side * 0.08f);
        var inner = outer.Grow(-inset);
        int innerRadius = Mathf.Max(2, radius - (int)inset);
        _fillBox ??= new StyleBoxFlat { AntiAliasing = true };
        _fillBox.BgColor = _fill;
        _fillBox.SetCornerRadiusAll(innerRadius);
        DrawStyleBox(_fillBox, inner);

        // Brillo superior (efecto cristal).
        _glossBox ??= new StyleBoxFlat { BgColor = new Color(1, 1, 1, 0.18f), AntiAliasing = true };
        _glossBox.SetCornerRadiusAll(innerRadius);
        DrawStyleBox(_glossBox, new Rect2(inner.Position, new Vector2(inner.Size.X, inner.Size.Y * 0.45f)));

        Font font = GetThemeDefaultFont();
        int fontSize = (int)(side * 0.36f);
        Vector2 textSize = font.GetStringSize(_initials, HorizontalAlignment.Left, -1, fontSize);
        var position = new Vector2(
            inner.Position.X + ((inner.Size.X - textSize.X) / 2f),
            inner.Position.Y + ((inner.Size.Y + font.GetAscent(fontSize) - font.GetDescent(fontSize)) / 2f));
        DrawString(font, position, _initials, HorizontalAlignment.Left, -1, fontSize, Colors.White);
    }
}
