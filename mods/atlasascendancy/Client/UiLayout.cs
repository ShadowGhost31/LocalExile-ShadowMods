using System.Globalization;
using System.Text;
using LocalExile.Client.Sdk.Engine;

namespace LocalExile.Mods.AtlasAscendancy.Client;

/// <summary>The .ui <c>text_align</c> values used by the panel.</summary>
internal static class Align
{
    public const string Left = "MiddleLeft";
    public const string Centre = "MiddleCentre";
    public const string Right = "MiddleRight";
}

/// <summary>Text colours of the panel (the .ui <c>rgb( r, g, b )</c> values).</summary>
internal static class Colour
{
    public const string Title = "227, 194, 146";
    public const string Text = "232, 223, 208";
    public const string Muted = "183, 171, 152";
    public const string Dim = "130, 122, 110";
    public const string Good = "164, 221, 124";
    public const string Warn = "230, 160, 80";
    public const string Bad = "235, 105, 95";
    public const string Gold = "255, 213, 115";
}

/// <summary>
/// Builds one generated <c>.ui</c> window: a framed panel with absolutely placed labels, buttons and dividers, plus what
/// to put into them once the game has loaded it. Texts are set at runtime, so the layout never holds player-visible text
/// and needs no escaping.
/// </summary>
internal sealed class UiLayout(float width)
{
    public const string SmallFont = "Fonts.Small";
    public const string NormalFont = "Fonts.Normal";
    public const string NormalCapsFont = "Fonts.NormalSC";
    public const string LargeCapsFont = "Fonts.LargeSC";

    // Rough widths of one character in 1600-high UI units, used to wrap and shorten text so that no label wraps by
    // itself (a wrapped label overlaps the next row). Measured on screen: about 14.3 for the normal font and 9.9 for the
    // small one, so these leave a margin. Button captions are drawn in capitals, about 15.5–16 per character.
    const float SmallCharWidth = 10.5f;
    const float NormalCharWidth = 15f;
    const float CapsCharWidth = 16f;
    const float ButtonCharWidth = 16.5f;

    readonly StringBuilder _body = new();
    readonly List<(string Id, string Text)> _labels = [];
    readonly List<ButtonSpec> _buttons = [];
    int _next;

    public float Width { get; } = width;
    public float Height { get; private set; }

    internal sealed record ButtonSpec(string Id, string Text, Action OnClick, bool Enabled, Func<TooltipContent?>? Tooltip);

    public IReadOnlyList<(string Id, string Text)> Labels => _labels;
    public IReadOnlyList<ButtonSpec> Buttons => _buttons;

    /// <summary>A single-line label; the text is shortened with "…" when it would not fit.</summary>
    public void Label(float x, float y, float w, float h, string text, string font = NormalFont, string colour = Colour.Text,
        string align = Align.Left)
    {
        string id = $"l{_next++}";
        _body.Append(
            $"    begin Label\n        id = {id};\n        location = {N(x)}, {N(y)};\n        size = {N(w)}, {N(h)};\n" +
            $"        mouse_enabled = false;\n        auto_size = false;\n        text_align = {align};\n" +
            $"        font = {font};\n        foreground_colour = rgb( {colour} );\n        outline_colour = rgb( 0, 0, 0 );\n" +
            "        text = \"\";\n    end\n");
        _labels.Add((id, Fit(text, w, font)));
        Grow(y + h);
    }

    /// <summary>Wrapped text: one label per line. Returns the y below the last line.</summary>
    public float Text(float x, float y, float w, string text, string font = NormalFont, string colour = Colour.Text,
        float lineHeight = 26f, string align = Align.Left)
    {
        foreach (string line in Wrap(text, w, font))
        {
            Label(x, y, w, lineHeight, line, font, colour, align);
            y += lineHeight;
        }
        return y;
    }

    /// <summary>A stock button. Disabled buttons ignore clicks.</summary>
    public void Button(float x, float y, float w, float h, string text, Action onClick, bool enabled = true,
        Func<TooltipContent?>? tooltip = null)
    {
        string id = $"b{_next++}";
        _body.Append(
            $"    begin Button\n        id = {id};\n        location = {N(x)}, {N(y)};\n        size = {N(w)}, {N(h)};\n" +
            "        mouse_enabled = true;\n        text = \"\";\n    end\n");
        _buttons.Add(new ButtonSpec(id, Fit(text, w - 16f, ButtonCharWidth), onClick, enabled, tooltip));
        Grow(y + h);
    }

    /// <summary>A thin stock divider line.</summary>
    public void Divider(float x, float y, float w)
    {
        _body.Append(
            $"    begin Frame\n        id = d{_next++};\n        location = {N(x)}, {N(y)};\n        size = {N(w)}, 4;\n" +
            "        mouse_enabled = false;\n        background = \"Art/2DArt/UIImages/InGame/NPCDivider\", stretch;\n    end\n");
        Grow(y + 4f);
    }

    void Grow(float bottom) => Height = Math.Max(Height, bottom);

    /// <summary>The whole layout. <paramref name="rootId"/> must be unique among the parent's children.</summary>
    public string Build(string rootId, float height)
    {
        const string Art = "Art/2DArt/UIImages/Common/";
        var sb = new StringBuilder();
        sb.Append("// Atlas Ascendancy panel (generated by the atlasascendancy client mod)\n<DEFINITIONS>\nbegin Frame\n");
        sb.Append(CultureInfo.InvariantCulture, $"    id = {rootId};\n    size = {N(Width)}, {N(height)};\n");
        sb.Append("    auto_size = false, false;\n    mouse_enabled = true;\n    propagate_properties = false;\n");
        sb.Append($"    background = \"{Art}Background1\", tile;\n");
        sb.Append($"    border = normal,\n        \"{Art}LoadingScreenBorderTopLeft\", \"{Art}LoadingScreenBorderTop\", \"{Art}LoadingScreenBorderTopRight\",\n");
        sb.Append($"        \"{Art}LoadingScreenBorderLeft\", \"{Art}LoadingScreenBorderRight\",\n");
        sb.Append($"        \"{Art}LoadingScreenBorderBottomLeft\", \"{Art}LoadingScreenBorderBottom\", \"{Art}LoadingScreenBorderBottomRight\";\n");
        sb.Append("    border_position = inside;\n");
        sb.Append(_body);
        sb.Append("end\n");
        return sb.ToString();
    }

    static string N(float value) => MathF.Round(value).ToString(CultureInfo.InvariantCulture);

    static float CharWidth(string font) => font switch
    {
        SmallFont => SmallCharWidth,
        NormalFont => NormalCharWidth,
        _ => CapsCharWidth,
    };

    /// <summary>Shortens <paramref name="text"/> to what fits <paramref name="width"/> in <paramref name="font"/>.</summary>
    public static string Fit(string text, float width, string font) => Fit(text, width, CharWidth(font));

    static string Fit(string text, float width, float charWidth)
    {
        text = Clean(text);
        int max = Math.Max(4, (int)(width / charWidth));
        return text.Length <= max ? text : text[..(max - 1)].TrimEnd() + "…";
    }

    /// <summary>Splits <paramref name="text"/> into lines that fit <paramref name="width"/> (explicit line breaks kept).</summary>
    public static IEnumerable<string> Wrap(string text, float width, string font)
    {
        int max = Math.Max(8, (int)(width / CharWidth(font)));
        foreach (string paragraph in (text ?? "").Replace("\r", "", StringComparison.Ordinal).Split('\n'))
        {
            var line = new StringBuilder();
            foreach (string word in Clean(paragraph).Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                if (line.Length > 0 && line.Length + 1 + word.Length > max)
                {
                    yield return line.ToString();
                    line.Clear();
                }
                if (line.Length > 0) line.Append(' ');
                line.Append(word);
            }
            if (line.Length > 0) yield return line.ToString();
        }
    }

    /// <summary>Text for a label: no control characters or quotes (they are not needed, and keep layouts simple).</summary>
    static string Clean(string? text)
    {
        if (string.IsNullOrEmpty(text)) return "";
        var sb = new StringBuilder(text.Length);
        foreach (char c in text) sb.Append(char.IsControl(c) ? ' ' : c == '"' ? '\'' : c);
        return sb.ToString().Trim();
    }
}
