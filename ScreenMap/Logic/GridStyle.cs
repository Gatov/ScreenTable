using System;
using System.Drawing;

namespace ScreenMap.Logic;

/// <summary>
/// How strongly the grid is drawn. Each step up makes it more opaque and,
/// once it is fully opaque, thicker.
/// </summary>
public readonly record struct GridStyle
{
    private const int OpaqueLevel = 8;

    public const int MinLevel = 1;
    public const int DefaultLevel = 4; // half transparent
    public const int MaxLevel = 14; // 4 times the normal thickness

    public int Level { get; }

    public GridStyle(int level) => Level = Math.Clamp(level, MinLevel, MaxLevel);

    public Color Color =>
        Color.FromArgb(Math.Min(255, 256 * Level / OpaqueLevel), Color.Yellow);

    /// <summary>Multiplies the normal line width.</summary>
    public float Thickness => 1 + Math.Max(0, Level - OpaqueLevel) * 0.5f;
}
