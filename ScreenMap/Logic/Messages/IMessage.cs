using System.Collections.Generic;
using System.Drawing;

namespace ScreenMap.Logic.Messages;

public abstract record MapMessage;

/// <summary>The picture stays the GM's, who disposes it after sending the next one.</summary>
public sealed record NewImageMessage(string Name, Image Image) : MapMessage;

public sealed record RevealAtMessage(PointF Location, float BrushSize, bool Reveal) : MapMessage;

public sealed record RevealAllMessage : MapMessage;

/// <summary>Redraw the fog inside the area from scratch, using these strokes in order.</summary>
public sealed record RestoreFogMessage(Rectangle Area, IReadOnlyList<Operation> Strokes) : MapMessage;

public sealed record AddMarkMessage(Mark Mark) : MapMessage;

public sealed record RemoveMarkMessage(Mark Mark) : MapMessage;

public sealed record CenterAtMessage(PointF Location) : MapMessage;

public sealed record ZoomMessage(float Zoom) : MapMessage;

public sealed record GridDataMessage(int OffsetX, int OffsetY, float CellSize) : MapMessage;

public sealed record GridVisibilityMessage(bool ShowGrid) : MapMessage;

public sealed record GridStyleMessage(GridStyle Style) : MapMessage;

/// <summary>From the player view to the GM: the part of the map that the players see.</summary>
public sealed record ClientRectangleMessage(RectangleF Rectangle) : MapMessage;
