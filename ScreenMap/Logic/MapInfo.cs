using System.Collections.Generic;
using System.Drawing;
using System.Runtime.Serialization;

namespace ScreenMap.Logic;

[DataContract]
public class MapInfo
{
    /// <summary>The center stored for maps that were never centered by the GM.</summary>
    public static readonly Point UnsetCenter = new(100, 100);

    [DataMember]
    public int OffsetX = 5;
    [DataMember]
    public int OffsetY = 5;
    [DataMember]
    public float CellSize = 48;
    [DataMember]
    public string FileName = null;

    [DataMember]
    public Point Center { get; set; } = UnsetCenter;
    [DataMember]
    public float PlayerZoom { get; set; } = 1;
    [DataMember]
    public int GridLevel { get; set; } = GridStyle.DefaultLevel;
    [DataMember]
    public List<Operation> History { get; set; } = new();

    [DataMember]
    public List<Mark> Marks { get; set; } = new();
}

[DataContract]
public class Operation
{
    [DataMember]
    public float X;
    [DataMember]
    public float Y;
    [DataMember]
    public OperationType Type;
    [DataMember]
    public int Value;

    /// <summary>The square a brush stroke is drawn in. Meaningless for RevealAll.</summary>
    public RectangleF Bounds => new PointF(X, Y).RectByCenter(Value);
}

public enum OperationType
{
    RevealAt,
    Hide,
    // Stored in the JSON as a number, so new values go last.
    RevealAll
}

[DataContract]
public class Mark
{
    [DataMember] public float X;
    [DataMember] public float Y;
    [DataMember] public int ArgbColor;
    [DataMember] public int Radius;
    [DataMember] public int Id;

    public PointF AsPoint => new(X, Y);
    public RectangleF Bounds => AsPoint.RectByCenter(Radius);
}