using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using ScreenMap.Vision;

namespace ScreenMap.Logic;

/// <summary>Shows the detected minis on the map: their pictures, or circles.</summary>
public static class DetectionOverlay
{
    /// <summary>Expects a graphics that is scaled to map pixels.</summary>
    public static void Draw(Graphics g, DetectionStore store, Func<bool> showFigurines, float lineWidth)
    {
        if (store == null) return;
        var (dets, crops) = store.SnapshotFrame();
        if (dets.Length == 0) return;
        bool figs = showFigurines != null && showFigurines();
        var prev = g.CompositingMode;
        var prevInterp = g.InterpolationMode;
        g.CompositingMode = CompositingMode.SourceOver;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        using var fill = new SolidBrush(Color.FromArgb(80, Color.LimeGreen));
        using var pen = new Pen(Color.FromArgb(220, Color.LimeGreen), lineWidth);
        for (int i = 0; i < dets.Length; i++)
        {
            var d = dets[i];
            var crop = figs && i < crops.Length ? crops[i] : null;
            if (crop != null)
                g.DrawImage(crop, d.PictureArea);
            else
            {
                var circle = d.Center.RectByCenter(d.Radius * 2);
                g.FillEllipse(fill, circle);
                g.DrawEllipse(pen, circle);
            }
        }
        g.InterpolationMode = prevInterp;
        g.CompositingMode = prev;
    }
}
