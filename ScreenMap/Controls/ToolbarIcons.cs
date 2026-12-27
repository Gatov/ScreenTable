using System.Drawing;
using DevExpress.Utils;
using DevExpress.Utils.Svg;
using DevExpress.XtraBars;

namespace ScreenMap.Controls;

/// <summary>Puts the SVG icons from Resources/Icons on toolbar items.</summary>
internal static class ToolbarIcons
{
    private static readonly Size IconSize = new(20, 20);

    /// <param name="icon">File name in Resources/Icons, without the extension.</param>
    /// <param name="caption">Shows the caption too, for icons that do not say enough. With all the captions
    /// the toolbar would not fit the window.</param>
    public static void Apply(BarItem item, string icon, string tipTitle, string tipText, bool caption = false)
    {
        item.ImageOptions.SvgImage = SvgImage.FromResources(
            $"ScreenMap.Resources.Icons.{icon}.svg", typeof(ToolbarIcons).Assembly);
        item.ImageOptions.SvgImageSize = IconSize;
        item.PaintStyle = caption ? BarItemPaintStyle.CaptionGlyph : BarItemPaintStyle.CaptionInMenu;
        SetTip(item, tipTitle, tipText);
    }

    public static void SetTip(BarItem item, string title, string text)
    {
        var tip = new SuperToolTip();
        tip.Items.AddTitle(title);
        tip.Items.Add(text);
        item.SuperTip = tip;
    }
}
