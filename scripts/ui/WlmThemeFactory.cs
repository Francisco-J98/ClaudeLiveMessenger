using Godot;

namespace ClaudeLiveMessenger.UI;

/// <summary>
/// Construye un <see cref="Theme"/> de Godot a partir de una <see cref="WlmPalette"/>.
/// Los controles usan variaciones de tipo (<see cref="Control.ThemeTypeVariation"/>), así que cambiar de tema
/// es solo asignar otro <see cref="Theme"/> a la raíz: no hay colores fijos repartidos por el código.
/// </summary>
public static class WlmThemeFactory
{
    // Variaciones de tipo usadas por las vistas.
    public const string ToolbarButton = "WlmToolbarButton";
    public const string Card = "WlmCard";
    public const string Background = "WlmBackground";
    public const string Header = "WlmHeader";
    public const string StatusBar = "WlmStatusBar";
    public const string BubbleUser = "WlmBubbleUser";
    public const string BubbleContact = "WlmBubbleContact";
    public const string BubbleSystem = "WlmBubbleSystem";
    public const string CodeBlock = "WlmCodeBlock";
    public const string MutedLabel = "WlmMutedLabel";
    public const string TitleLabel = "WlmTitleLabel";
    public const string ContactButton = "WlmContactButton";

    /// <summary>Tipo "virtual" con colores sueltos que leen los controles dibujados a mano.</summary>
    public const string Colors = "WlmColors";

    public const int MinTouchSize = 44;

    public static Theme Build(WlmPalette p)
    {
        s_maxRadius = p.MaxCornerRadius;
        var theme = new Theme { DefaultFontSize = 15 };

        // Colores sueltos.
        SetColors(theme, p);

        // Texto base.
        foreach (string type in new[] { "Label", "Button", "CheckBox", "CheckButton", "OptionButton", "LineEdit", "TextEdit", "Tree", "RichTextLabel", "TabBar", "PopupMenu", "ItemList" })
        {
            theme.SetColor("font_color", type, p.Text);
        }

        theme.SetColor("default_color", "RichTextLabel", p.Text);
        theme.SetFont("mono_font", "RichTextLabel", BuildMonoFont());
        theme.SetFontSize("mono_font_size", "RichTextLabel", 14);
        theme.SetColor("font_placeholder_color", "TextEdit", p.TextMuted);
        theme.SetColor("font_placeholder_color", "LineEdit", p.TextMuted);
        theme.SetColor("font_hover_color", "Button", p.Text);
        theme.SetColor("font_pressed_color", "Button", p.Accent);
        theme.SetColor("font_focus_color", "Button", p.Text);
        theme.SetColor("font_disabled_color", "Button", p.TextMuted);
        theme.SetColor("font_selected_color", "Tree", p.Text);
        theme.SetColor("font_hovered_color", "TabBar", p.Text);
        theme.SetColor("font_selected_color", "TabBar", p.Accent);
        theme.SetColor("font_unselected_color", "TabBar", p.TextMuted);
        theme.SetColor("font_hover_color", "PopupMenu", p.Text);
        theme.SetColor("font_color", "AcceptDialog", p.Text);
        theme.SetColor("font_color", "TooltipLabel", p.Text);
        theme.SetColor("title_color", "Window", p.Text);
        theme.SetColor("title_outline_modulate", "Window", p.Background);
        theme.SetConstant("title_height", "Window", WindowTitleHeight);
        theme.SetStylebox("embedded_border", "Window", WindowFrame(p.CardAlt, p.Accent));
        theme.SetStylebox("embedded_unfocused_border", "Window", WindowFrame(p.CardAlt, p.Border));
        theme.SetStylebox("panel", "TooltipPanel", Box(p.Card, p.Border, 1, 4, 6));

        // Paneles.
        theme.SetStylebox("panel", "PanelContainer", Box(p.Card, p.Border, 1, 6, 8));
        theme.SetStylebox("panel", "Panel", Box(p.Background, p.Background, 0, 0, 0));
        theme.SetStylebox("panel", "PopupMenu", Box(p.Card, p.Border, 1, 4, 6));
        theme.SetStylebox("hover", "PopupMenu", Box(p.AccentSoft, p.AccentSoft, 0, 3, 4));
        theme.SetStylebox("panel", "AcceptDialog", Box(p.Background, p.Border, 1, 6, 10));

        AddVariation(theme, Card, "PanelContainer", Box(p.Card, p.Border, 1, 8, 10));
        AddVariation(theme, Background, "Panel", Box(p.Background, p.Background, 0, 0, 0));
        AddVariation(theme, Header, "PanelContainer", Gradient(p.HeaderTop, p.HeaderBottom));
        AddVariation(theme, StatusBar, "PanelContainer", Box(p.CardAlt, p.Border, 1, 0, 6));
        AddVariation(theme, BubbleUser, "PanelContainer", Box(p.AccentSoft, p.AccentSoft, 0, 10, 10));
        AddVariation(theme, BubbleContact, "PanelContainer", Box(p.Card, p.Border, 1, 10, 10));
        AddVariation(theme, BubbleSystem, "PanelContainer", Box(p.CardAlt, p.CardAlt, 0, 8, 6));
        AddVariation(theme, CodeBlock, "PanelContainer", Box(p.CodeBg, p.Border, 1, 6, 8));

        // Botones (estilo cristal: degradado suave + borde).
        StyleBoxFlat normal = Box(p.ButtonBottom, p.Border, 1, 6, 8);
        StyleBoxFlat hover = Box(p.ButtonHover, p.Accent, 1, 6, 8);
        StyleBoxFlat pressed = Box(p.AccentSoft, p.Accent, 2, 6, 8);
        StyleBoxFlat disabled = Box(p.CardAlt, p.Border, 1, 6, 8);
        StyleBoxFlat focus = Box(new Color(0, 0, 0, 0), p.Accent, 2, 6, 8);
        foreach (string type in new[] { "Button", "OptionButton" })
        {
            theme.SetStylebox("normal", type, normal);
            theme.SetStylebox("hover", type, hover);
            theme.SetStylebox("pressed", type, pressed);
            theme.SetStylebox("disabled", type, disabled);
            theme.SetStylebox("focus", type, focus);
        }

        theme.SetTypeVariation(ToolbarButton, "Button");
        theme.SetStylebox("normal", ToolbarButton, Gradient(p.ButtonTop, p.ButtonBottom));
        theme.SetStylebox("hover", ToolbarButton, Gradient(p.ButtonTop, p.ButtonHover));

        theme.SetTypeVariation(ContactButton, "Button");
        theme.SetStylebox("normal", ContactButton, Box(new Color(0, 0, 0, 0), new Color(0, 0, 0, 0), 0, 6, 6));
        theme.SetStylebox("hover", ContactButton, Box(p.AccentSoft, p.AccentSoft, 0, 6, 6));
        theme.SetStylebox("pressed", ContactButton, Box(p.AccentSoft, p.Accent, 1, 6, 6));
        theme.SetStylebox("focus", ContactButton, Box(new Color(0, 0, 0, 0), new Color(0, 0, 0, 0), 0, 6, 6));

        // Entradas.
        StyleBoxFlat input = Box(p.Card, p.Border, 1, 6, 8);
        StyleBoxFlat inputFocus = Box(p.Card, p.Accent, 2, 6, 8);
        foreach (string type in new[] { "LineEdit", "TextEdit" })
        {
            theme.SetStylebox("normal", type, input);
            theme.SetStylebox("focus", type, inputFocus);
            theme.SetStylebox("read_only", type, Box(p.CardAlt, p.Border, 1, 6, 8));
        }

        theme.SetColor("caret_color", "TextEdit", p.Text);
        theme.SetColor("caret_color", "LineEdit", p.Text);
        theme.SetColor("selection_color", "TextEdit", p.AccentSoft);
        theme.SetColor("selection_color", "RichTextLabel", p.AccentSoft);

        // Árbol y pestañas.
        theme.SetStylebox("panel", "Tree", Box(p.Card, p.Border, 1, 6, 6));
        theme.SetStylebox("focus", "Tree", Box(new Color(0, 0, 0, 0), p.Accent, 1, 6, 6));
        theme.SetStylebox("selected", "Tree", Box(p.AccentSoft, p.AccentSoft, 0, 3, 2));
        theme.SetStylebox("selected_focus", "Tree", Box(p.AccentSoft, p.Accent, 1, 3, 2));
        theme.SetStylebox("hovered", "Tree", Box(p.CardAlt, p.CardAlt, 0, 3, 2));
        theme.SetColor("guide_color", "Tree", p.Border);
        theme.SetColor("title_button_color", "Tree", p.TextMuted);
        theme.SetStylebox("title_button_normal", "Tree", Box(p.CardAlt, p.Border, 0, 4, 4));
        theme.SetStylebox("title_button_hover", "Tree", Box(p.ButtonHover, p.Border, 0, 4, 4));
        theme.SetStylebox("title_button_pressed", "Tree", Box(p.AccentSoft, p.Border, 0, 4, 4));
        theme.SetConstant("v_separation", "Tree", 6);
        theme.SetStylebox("panel", "TabContainer", Box(p.Card, p.Border, 1, 6, 8));
        theme.SetStylebox("tab_selected", "TabContainer", TabBox(p.Card, p.Accent));
        theme.SetStylebox("tab_unselected", "TabContainer", TabBox(p.CardAlt, p.Border));
        theme.SetStylebox("tab_hovered", "TabContainer", TabBox(p.ButtonHover, p.Border));
        theme.SetColor("font_selected_color", "TabContainer", p.Accent);
        theme.SetColor("font_unselected_color", "TabContainer", p.TextMuted);
        theme.SetColor("font_hovered_color", "TabContainer", p.Text);

        // Etiquetas.
        theme.SetTypeVariation(MutedLabel, "Label");
        theme.SetColor("font_color", MutedLabel, p.TextMuted);
        theme.SetFontSize("font_size", MutedLabel, 13);
        theme.SetTypeVariation(TitleLabel, "Label");
        theme.SetColor("font_color", TitleLabel, p.Text);
        theme.SetFontSize("font_size", TitleLabel, 18);

        // Barras de desplazamiento finas.
        theme.SetStylebox("grabber", "VScrollBar", Box(p.Border, p.Border, 0, 4, 0));
        theme.SetStylebox("grabber_highlight", "VScrollBar", Box(p.Accent, p.Accent, 0, 4, 0));
        theme.SetStylebox("scroll", "VScrollBar", Box(new Color(0, 0, 0, 0), new Color(0, 0, 0, 0), 0, 4, 0));

        return theme;
    }

    /// <summary>
    /// Fuente monoespaciada del sistema con ligaduras desactivadas: en un diff "=&gt;" debe verse tal cual, no como "⇒".
    /// </summary>
    private static FontVariation BuildMonoFont()
    {
        TextServer server = TextServerManager.GetPrimaryInterface();
        var features = new Godot.Collections.Dictionary
        {
            [server.NameToTag("liga")] = 0,
            [server.NameToTag("calt")] = 0,
            [server.NameToTag("dlig")] = 0,
        };

        var system = new SystemFont
        {
            FontNames = ["Cascadia Mono", "Consolas", "JetBrains Mono", "DejaVu Sans Mono", "Liberation Mono", "monospace"],
        };
        return new FontVariation { BaseFont = system, OpentypeFeatures = features };
    }

    private static void SetColors(Theme theme, WlmPalette p)
    {
        theme.SetColor("background", Colors, p.Background);
        theme.SetColor("text", Colors, p.Text);
        theme.SetColor("text_muted", Colors, p.TextMuted);
        theme.SetColor("accent", Colors, p.Accent);
        theme.SetColor("accent_soft", Colors, p.AccentSoft);
        theme.SetColor("border", Colors, p.Border);
        theme.SetColor("card", Colors, p.Card);
        theme.SetColor("status_online", Colors, p.StatusOnline);
        theme.SetColor("status_coding", Colors, p.StatusCoding);
        theme.SetColor("status_away", Colors, p.StatusAway);
        theme.SetColor("diff_added_bg", Colors, p.DiffAddedBg);
        theme.SetColor("diff_added_text", Colors, p.DiffAddedText);
        theme.SetColor("diff_removed_bg", Colors, p.DiffRemovedBg);
        theme.SetColor("diff_removed_text", Colors, p.DiffRemovedText);
        theme.SetColor("light_green", Colors, p.LightGreen);
        theme.SetColor("light_amber", Colors, p.LightAmber);
        theme.SetColor("light_red", Colors, p.LightRed);
    }

    private static void AddVariation(Theme theme, string name, string baseType, StyleBox panel)
    {
        theme.SetTypeVariation(name, baseType);
        theme.SetStylebox("panel", name, panel);
    }

    private const int WindowTitleHeight = 32;

    /// <summary>Tope de radio del tema que se está construyendo (los temas se construyen en el hilo principal).</summary>
    private static int s_maxRadius = int.MaxValue;

    private static StyleBoxFlat Box(Color background, Color border, int borderWidth, int radius, int margin)
    {
        var box = new StyleBoxFlat
        {
            BgColor = background,
            BorderColor = border,
            AntiAliasing = true,
        };
        box.SetBorderWidthAll(borderWidth);
        box.SetCornerRadiusAll(Math.Min(radius, s_maxRadius));
        box.SetContentMarginAll(margin);
        return box;
    }

    /// <summary>
    /// Marco de las ventanas embebidas (diálogos). El margen expandido superior es la barra de título:
    /// sin él, el título se pintaría sobre la interfaz que queda detrás del diálogo.
    /// </summary>
    private static StyleBoxFlat WindowFrame(Color background, Color border)
    {
        StyleBoxFlat box = Box(background, border, 1, 6, 0);
        box.ExpandMarginTop = WindowTitleHeight;
        box.ExpandMarginLeft = 6;
        box.ExpandMarginRight = 6;
        box.ExpandMarginBottom = 6;
        return box;
    }

    private static StyleBoxFlat TabBox(Color background, Color border)
    {
        StyleBoxFlat box = Box(background, border, 0, 6, 8);
        box.BorderWidthBottom = 2;
        box.CornerRadiusBottomLeft = 0;
        box.CornerRadiusBottomRight = 0;
        return box;
    }

    /// <summary>Degradado vertical tipo "cristal Aero" con <see cref="StyleBoxTexture"/> + <see cref="GradientTexture2D"/>.</summary>
    private static StyleBox Gradient(Color top, Color bottom)
    {
        var gradient = new Gradient();
        gradient.SetColor(0, top);
        gradient.SetColor(1, bottom);
        var texture = new GradientTexture2D
        {
            Gradient = gradient,
            FillFrom = new Vector2(0, 0),
            FillTo = new Vector2(0, 1),
            Width = 4,
            Height = 64,
        };

        var box = new StyleBoxTexture { Texture = texture };
        box.SetContentMarginAll(8);
        box.SetTextureMarginAll(1);
        return box;
    }
}
