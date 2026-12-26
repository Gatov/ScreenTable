using System.Drawing;

namespace ScreenMap.Vision;

public readonly struct FigurineDetection
{
    /// <summary>Where the mini stands: the middle of its base, not of its picture.</summary>
    public PointF Center { get; }
    public float Radius { get; }
    /// <summary>Detection confidence: mean color distance (BGR difference-vector magnitude)
    /// inside the blob. Higher = more strongly differs from the map. Used to rank which blobs
    /// to keep against the expected count.</summary>
    public float Score { get; }
    /// <summary>The area the mini's picture shows. It is not centered on <see cref="Center"/>: the body
    /// leans away from the camera, so the base is at one side. Draw the picture here and its base
    /// ends up where the mini stands.</summary>
    public RectangleF PictureArea { get; }

    public FigurineDetection(PointF center, float radius, float score = 0f, RectangleF pictureArea = default)
    {
        Center = center;
        Radius = radius;
        Score = score;
        PictureArea = pictureArea;
    }
}
