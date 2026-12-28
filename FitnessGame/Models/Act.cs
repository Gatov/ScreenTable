namespace FitnessGame.Models;

/// <summary>Something the doll is seen doing. The moves are in wwwroot/js/doll-moves.js.</summary>
public record Act(string Move, string Caption, string Emoji = "", bool Drink = false, bool Bowl = false)
{
    /// <summary>Caption for when she is drunk, if it differs.</summary>
    public string? DrunkCaption { get; init; }

    public static readonly Act Rest = new("rest", "Resting");

    public static Act Of(Exercise e) => new(e.Move, e.Doing) { DrunkCaption = e.DoingDrunk };
    public static Act Of(Food f) => new("eat", $"{(f.Drink ? "Drinking" : "Eating")} {f.Name.ToLowerInvariant()}", f.Emoji, f.Drink, f.Bowl);
}
