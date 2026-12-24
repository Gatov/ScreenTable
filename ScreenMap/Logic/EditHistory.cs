using System.Collections.Generic;

namespace ScreenMap.Logic;

/// <summary>One step that the GM can undo.</summary>
public abstract record MapEdit;

/// <param name="Replaced">Strokes that Reveal all threw away; null for painting.</param>
/// <param name="Added">Strokes this step put at the end of the map's history.</param>
public sealed record FogEdit(List<Operation> Replaced, List<Operation> Added) : MapEdit;

public sealed record MarkEdit(Mark Mark, bool Added) : MapEdit;

public sealed record GridEdit(GridPosition Before, GridPosition After) : MapEdit;

public readonly record struct GridPosition(int OffsetX, int OffsetY, float CellSize);

/// <summary>The undo and redo steps of the open map. They are not saved with it.</summary>
public sealed class EditHistory
{
    private readonly Stack<MapEdit> _done = new();
    private readonly Stack<MapEdit> _undone = new();

    public bool CanUndo => _done.Count > 0;
    public bool CanRedo => _undone.Count > 0;

    public void Add(MapEdit edit)
    {
        _done.Push(edit);
        _undone.Clear();
    }

    /// <summary>Returns the edit to take back, or null when there is none.</summary>
    public MapEdit Undo() => Move(_done, _undone);

    /// <summary>Returns the edit to apply again, or null when there is none.</summary>
    public MapEdit Redo() => Move(_undone, _done);

    public void Clear()
    {
        _done.Clear();
        _undone.Clear();
    }

    private static MapEdit Move(Stack<MapEdit> from, Stack<MapEdit> to)
    {
        if (!from.TryPop(out var edit)) return null;
        to.Push(edit);
        return edit;
    }
}
