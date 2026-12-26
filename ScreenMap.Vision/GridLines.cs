namespace ScreenMap.Vision;

/// <summary>The grid drawn on a picture of the map, in pixels of that picture. The first lines are at X and Y,
/// which can be outside the picture, and the others follow to the right and below.</summary>
public readonly record struct GridLines(float X, float Y, float StepX, float StepY, float Width);
