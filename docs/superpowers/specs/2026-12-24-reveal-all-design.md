# Reveal all button: design

## Intent
The GM sometimes wants players to see the whole map. Today that means painting
the entire map with large reveal circles. One button should do it, and the
result should come back when the saved map is reopened.

## Goals
- A "Reveal all" toolbar button removes all fog from the GM and player views.
- The state is stored in the map's JSON and restored on load.
- Shift-paint still hides areas afterwards, and those hides are saved too.

## Non-goals
- Changing player zoom or position.
- Restoring the earlier partly fogged state (no toggle or undo).
- Autosave. The GM still clicks Save, as with brush strokes.

## Constraints
- Existing JSON files must load unchanged.
- The map must be fully clear, with no fog tint left over.

## Approaches
- **A. One-shot history operation (chosen).** Stored and replayed like a brush
  stroke. Hiding afterwards works as it does now. There is no way back to the
  earlier fog except reopening without saving.
- **B. On/off flag.** Reversible, but needs rules for painting while it is on
  and more code in both views.
- Rejected: one giant brush circle. Brush reveals are slightly transparent, so
  a tan tint would remain.

The user chose A because they can still hide portions when needed.

## Design
- `OperationType` gains `RevealAll`, appended last because the enum is stored
  as a number.
- `GmMap.RevealAll()` clears the GM fog overlay, replaces `History` with a
  single `RevealAll` entry (earlier strokes no longer matter), sends a new
  `RevealAllMessage` and repaints. It does nothing when no map is loaded.
- `ReplayHistory` handles `RevealAll`. Later hides replay after it, in order.
- `PlayerController` passes the message to `PlayersMap.RevealAll()`, which
  draws the original map over the player image at full opacity and repaints.
  The web snapshot uses the same image, so it updates too.
- Marks, grid, zoom and center are unchanged.

## Builder's calls
- The button sits next to the brush size list.
- It asks for confirmation first: a misclick would show players the whole map
  and drop the painted reveals.

## Verification
- Reveal all, hide an area, save and reopen: the map is clear except that area.
- An existing JSON file loads with the same fog as before.
- Clicking with no map loaded does nothing.
