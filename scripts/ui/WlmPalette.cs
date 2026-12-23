using Godot;

namespace ClaudeLiveMessenger.UI;

/// <summary>
/// Colores de un tema inspirado en Windows Live Messenger (recursos propios, sin arte original).
/// Cuatro variantes: Claro (Aero, WLM Classic Daylight), Oscuro (WLM Dark Slate), Noche (OLED / Night Shift) y
/// Windows XP (MSN Messenger 7, estilo Luna).
/// </summary>
public sealed record WlmPalette(
    string Id,
    Color Background,
    Color Card,
    Color CardAlt,
    Color Text,
    Color TextMuted,
    Color Accent,
    Color AccentSoft,
    Color Border,
    Color HeaderTop,
    Color HeaderBottom,
    Color ButtonTop,
    Color ButtonBottom,
    Color ButtonHover,
    Color StatusOnline,
    Color StatusCoding,
    Color StatusAway,
    Color DiffAddedBg,
    Color DiffAddedText,
    Color DiffRemovedBg,
    Color DiffRemovedText,
    Color CodeBg,
    Color LightGreen,
    Color LightAmber,
    Color LightRed)
{
    /// <summary>Claro (WLM Classic Daylight): fondo #F4F7FA, tarjetas #FFFFFF, texto #1E293B.</summary>
    public static readonly WlmPalette Light = new(
        Id: "light",
        Background: Color.FromHtml("#F4F7FA"),
        Card: Color.FromHtml("#FFFFFF"),
        CardAlt: Color.FromHtml("#EEF4FB"),
        Text: Color.FromHtml("#1E293B"),
        TextMuted: Color.FromHtml("#64748B"),
        Accent: Color.FromHtml("#2B7BD6"),
        AccentSoft: Color.FromHtml("#DCEBFA"),
        Border: Color.FromHtml("#C9D8E8"),
        HeaderTop: Color.FromHtml("#F3F9FF"),
        HeaderBottom: Color.FromHtml("#BCD8F3"),
        ButtonTop: Color.FromHtml("#FFFFFF"),
        ButtonBottom: Color.FromHtml("#E3EEF9"),
        ButtonHover: Color.FromHtml("#D3E6FA"),
        StatusOnline: Color.FromHtml("#3CB043"),
        StatusCoding: Color.FromHtml("#D9480F"),
        StatusAway: Color.FromHtml("#F2B705"),
        DiffAddedBg: Color.FromHtml("#E6F4EA"),
        DiffAddedText: Color.FromHtml("#1E5631"),
        DiffRemovedBg: Color.FromHtml("#FDECEA"),
        DiffRemovedText: Color.FromHtml("#8A1C1C"),
        CodeBg: Color.FromHtml("#F1F5F9"),
        LightGreen: Color.FromHtml("#3CB043"),
        LightAmber: Color.FromHtml("#E0A21E"),
        LightRed: Color.FromHtml("#D64545"));

    /// <summary>Oscuro (WLM Dark Slate): fondo #16181D, tarjetas #1E222A, acentos cian WLM.</summary>
    public static readonly WlmPalette Dark = new(
        Id: "dark",
        Background: Color.FromHtml("#16181D"),
        Card: Color.FromHtml("#1E222A"),
        CardAlt: Color.FromHtml("#232833"),
        Text: Color.FromHtml("#E2E8F0"),
        TextMuted: Color.FromHtml("#94A3B8"),
        Accent: Color.FromHtml("#3AB7F0"),
        AccentSoft: Color.FromHtml("#1C3A4D"),
        Border: Color.FromHtml("#2E3542"),
        HeaderTop: Color.FromHtml("#26303F"),
        HeaderBottom: Color.FromHtml("#1A212C"),
        ButtonTop: Color.FromHtml("#2A313D"),
        ButtonBottom: Color.FromHtml("#20262F"),
        ButtonHover: Color.FromHtml("#2B3A4C"),
        StatusOnline: Color.FromHtml("#4CC35A"),
        StatusCoding: Color.FromHtml("#F0643A"),
        StatusAway: Color.FromHtml("#F2C230"),
        DiffAddedBg: Color.FromHtml("#12331F"),
        DiffAddedText: Color.FromHtml("#8BE3AE"),
        DiffRemovedBg: Color.FromHtml("#3A1518"),
        DiffRemovedText: Color.FromHtml("#FFA3AA"),
        CodeBg: Color.FromHtml("#171B22"),
        LightGreen: Color.FromHtml("#4CC35A"),
        LightAmber: Color.FromHtml("#F2B33D"),
        LightRed: Color.FromHtml("#F06060"));

    /// <summary>Noche (OLED / Night Shift): negro puro #000000, bordes #1A1A1A, acentos ámbar tenues.</summary>
    public static readonly WlmPalette Night = new(
        Id: "night",
        Background: Color.FromHtml("#000000"),
        Card: Color.FromHtml("#000000"),
        CardAlt: Color.FromHtml("#0A0A0A"),
        Text: Color.FromHtml("#C8CCD2"),
        TextMuted: Color.FromHtml("#6B7078"),
        Accent: Color.FromHtml("#C9973B"),
        AccentSoft: Color.FromHtml("#21180A"),
        Border: Color.FromHtml("#1A1A1A"),
        HeaderTop: Color.FromHtml("#0B0B0B"),
        HeaderBottom: Color.FromHtml("#000000"),
        ButtonTop: Color.FromHtml("#0E0E0E"),
        ButtonBottom: Color.FromHtml("#070707"),
        ButtonHover: Color.FromHtml("#16130D"),
        StatusOnline: Color.FromHtml("#3E8F4B"),
        StatusCoding: Color.FromHtml("#A9532F"),
        StatusAway: Color.FromHtml("#A88A2C"),
        DiffAddedBg: Color.FromHtml("#08180D"),
        DiffAddedText: Color.FromHtml("#6FB585"),
        DiffRemovedBg: Color.FromHtml("#1C080A"),
        DiffRemovedText: Color.FromHtml("#C98585"),
        CodeBg: Color.FromHtml("#050505"),
        LightGreen: Color.FromHtml("#3E8F4B"),
        LightAmber: Color.FromHtml("#B98A2E"),
        LightRed: Color.FromHtml("#A84848"));

    /// <summary>
    /// Windows XP (MSN Messenger 7 con el estilo Luna): azul lavanda, botones casi cuadrados con borde gris azulado
    /// y resaltado naranja al pasar el ratón.
    /// </summary>
    public static readonly WlmPalette Xp = new(
        Id: "xp",
        Background: Color.FromHtml("#D6DFF7"),
        Card: Color.FromHtml("#FFFFFF"),
        CardAlt: Color.FromHtml("#ECF1FB"),
        Text: Color.FromHtml("#000000"),
        TextMuted: Color.FromHtml("#4A5A7A"),
        Accent: Color.FromHtml("#0A46C8"),
        AccentSoft: Color.FromHtml("#C1D2EE"),
        Border: Color.FromHtml("#7F9DB9"),
        HeaderTop: Color.FromHtml("#F4F8FE"),
        HeaderBottom: Color.FromHtml("#9DB9EB"),
        ButtonTop: Color.FromHtml("#FFFFFF"),
        ButtonBottom: Color.FromHtml("#E3E8F4"),
        ButtonHover: Color.FromHtml("#FFE7A2"),
        StatusOnline: Color.FromHtml("#2FA32F"),
        StatusCoding: Color.FromHtml("#D23B1E"),
        StatusAway: Color.FromHtml("#F0A30A"),
        DiffAddedBg: Color.FromHtml("#DFF3DF"),
        DiffAddedText: Color.FromHtml("#0F5A1E"),
        DiffRemovedBg: Color.FromHtml("#FBE3E0"),
        DiffRemovedText: Color.FromHtml("#8A1C1C"),
        CodeBg: Color.FromHtml("#F3F6FC"),
        LightGreen: Color.FromHtml("#2FA32F"),
        LightAmber: Color.FromHtml("#E39A0C"),
        LightRed: Color.FromHtml("#D23B1E"))
    {
        MaxCornerRadius = 3,
    };

    /// <summary>Tope del radio de las esquinas. Aero las redondea; Luna (XP) las deja casi rectas.</summary>
    public int MaxCornerRadius { get; init; } = int.MaxValue;

    public static IReadOnlyList<WlmPalette> All { get; } = [Light, Dark, Night, Xp];

    public static WlmPalette ById(string id) => All.FirstOrDefault(p => p.Id == id) ?? Light;
}
