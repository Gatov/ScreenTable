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
    /// <param name="tipTitle">Tooltip title; leave null to keep the item's own tooltip.</param>
    public static void Apply(BarItem item, string icon, string tipTitle = null, string tipText = null)
    {
        item.ImageOptions.SvgImage = SvgImage.FromResources(
            $"ScreenMap.Resources.Icons.{icon}.svg", typeof(ToolbarIcons).Assembly);
        item.ImageOptions.SvgImageSize = IconSize;
        item.PaintStyle = BarItemPaintStyle.CaptionGlyph;

        if (tipTitle == null) return;
        var tip = new SuperToolTip();
        tip.Items.AddTitle(tipTitle);
        tip.Items.Add(tipText);
        item.SuperTip = tip;
    }
}
