using System.Collections.Generic;
using System.Drawing;
using System.Linq;

namespace ScreenMap.Logic;

public static class PlayerScreen
{
    /// <summary>
    /// The screen to give to the players: the one the GM window is not on. Null unless there are
    /// exactly two screens, because otherwise the choice is missing or ambiguous.
    /// </summary>
    public static Rectangle? Find(IReadOnlyCollection<Rectangle> screens, Rectangle gmScreen) =>
        screens.Count == 2 ? screens.First(x => x != gmScreen) : null;
}
