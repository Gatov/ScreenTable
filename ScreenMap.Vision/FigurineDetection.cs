using System.Drawing;

namespace ScreenMap.Vision;

/// <param name="Center">Where the mini stands: the middle of its base, not of its picture.</param>
/// <param name="Score">Detection confidence: mean color distance (BGR difference-vector magnitude)
/// inside the blob. Higher = more strongly differs from the map. Used to rank which blobs
/// to keep against the expected count.</param>
/// <param name="PictureArea">The area the mini's picture shows. It is not centered on <paramref name="Center"/>:
/// the body leans away from the camera, so the base is at one side. Draw the picture here and its base
/// ends up where the mini stands.</param>
public readonly record struct FigurineDetection(PointF Center, float Radius, float Score = 0f,
    RectangleF PictureArea = default);
