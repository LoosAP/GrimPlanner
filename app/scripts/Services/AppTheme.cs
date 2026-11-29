using Godot;

namespace GrimPlanner.App.Services;

/// <summary>
/// A flat, square-cornered dark theme: structure and type carry meaning, no rounded cards,
/// accent bars or gradients. Built in code so there is no binary theme file to maintain.
/// </summary>
public static class AppTheme
{
    public static readonly Color Background = new(0.086f, 0.090f, 0.098f);
    public static readonly Color Panel = new(0.118f, 0.122f, 0.133f);
    public static readonly Color Line = new(0.20f, 0.205f, 0.22f);
    public static readonly Color Text = new(0.90f, 0.882f, 0.84f);
    public static readonly Color Muted = new(0.60f, 0.59f, 0.56f);
    public static readonly Color Accent = new(0.788f, 0.635f, 0.153f);

    public static Theme Build()
    {
        var theme = new Theme();
        var font = new SystemFont { FontNames = new[] { "Segoe UI", "Inter", "Noto Sans", "Helvetica Neue", "Arial" } };
        theme.DefaultFont = font;
        theme.DefaultFontSize = 14;

        var panel = Flat(Panel);
        theme.SetStylebox("panel", "PanelContainer", panel);
        theme.SetStylebox("panel", "Panel", panel);
        theme.SetStylebox("panel", "Tree", Flat(Panel, 4));
        theme.SetStylebox("panel", "ItemList", Flat(Panel, 6));
        theme.SetStylebox("normal", "LineEdit", Flat(Background, 6, Line));
        theme.SetStylebox("focus", "LineEdit", Flat(Background, 6, Accent));

        foreach (var type in new[] { "Button", "OptionButton", "MenuButton" })
        {
            theme.SetStylebox("normal", type, Flat(Panel, 6, Line));
            theme.SetStylebox("hover", type, Flat(new Color(0.16f, 0.165f, 0.18f), 6, Line));
            theme.SetStylebox("pressed", type, Flat(Background, 6, Accent));
            theme.SetStylebox("focus", type, Flat(Panel, 6, Accent));
            theme.SetStylebox("disabled", type, Flat(Background, 6, Line));
            theme.SetColor("font_color", type, Text);
        }

        var selected = Flat(new Color(Accent, 0.22f));
        theme.SetStylebox("selected", "Tree", selected);
        theme.SetStylebox("selected_focus", "Tree", selected);
        theme.SetStylebox("selected", "ItemList", selected);
        theme.SetStylebox("selected_focus", "ItemList", selected);
        theme.SetStylebox("hovered", "ItemList", Flat(new Color(1, 1, 1, 0.04f)));
        theme.SetStylebox("cursor", "ItemList", new StyleBoxEmpty());
        theme.SetStylebox("cursor_unfocused", "ItemList", new StyleBoxEmpty());

        theme.SetColor("font_color", "Label", Text);
        theme.SetColor("font_color", "Tree", Text);
        theme.SetColor("font_color", "ItemList", Text);
        theme.SetColor("font_color", "LineEdit", Text);
        theme.SetColor("font_placeholder_color", "LineEdit", Muted);
        theme.SetConstant("separation", "HSplitContainer", 1);
        theme.SetConstant("v_separation", "ItemList", 10);
        theme.SetConstant("h_separation", "ItemList", 10);
        return theme;
    }

    private static StyleBoxFlat Flat(Color color, int padding = 0, Color? border = null)
    {
        var box = new StyleBoxFlat { BgColor = color };
        box.SetCornerRadiusAll(0);
        box.SetContentMarginAll(padding);
        if (border is { } c)
        {
            box.BorderColor = c;
            box.SetBorderWidthAll(1);
        }
        return box;
    }
}
