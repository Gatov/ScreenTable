namespace FitnessGame.Models;

/// <summary>Something she can do every day. All amounts are per minute.</summary>
/// <param name="Calories">Burned at 62 kg; scales with body weight.</param>
/// <param name="Load">How tiring it is, 0..1.</param>
/// <param name="Works">Minutes of training each muscle gets out of one minute.</param>
/// <param name="Move">How the doll does it, a key in wwwroot/js/doll-moves.js.</param>
/// <param name="Doing">What it says below her meanwhile.</param>
public record Exercise(string Name, string Emoji, string Move, string Doing, string Description, double Calories, double Load,
    double Strength, double Endurance, double Flexibility, double Mood, params (Muscle Muscle, double Share)[] Works)
{
    public const double MaxMinutes = 120;

    /// <summary>What it says below her when she is drunk, if that looks like something else.</summary>
    public string? DoingDrunk { get; init; }

    public static readonly Exercise Hike = new("Hike", "🥾", "hike", "Hiking", "Endurance, mood, some legs", 5, 0.4, 0, 0.6, 0, 0.15, (Muscle.Legs, 0.35), (Muscle.Glutes, 0.3));

    public static IReadOnlyList<Exercise> All { get; } = new[]
    {
        Hike,
        new("Cardio", "🏃‍♀️", "cardio", "Jogging", "Burns the most, tires the most", 9, 0.9, 0, 1, 0, 0, (Muscle.Legs, 0.25), (Muscle.Abs, 0.2)),
        new("Dance", "💃", "dance", "Dancing", "The most fun, some endurance and legs", 6, 0.45, 0, 0.5, 0.2, 0.3, (Muscle.Legs, 0.25), (Muscle.Glutes, 0.25), (Muscle.Abs, 0.15)) { DoingDrunk = "Dancing like nobody is watching" },
        new("Yoga", "🧘‍♀️", "yoga", "Balancing in the airplane pose", "Flexibility and mood", 3, 0.15, 0, 0, 1, 0.2, (Muscle.Abs, 0.2), (Muscle.Back, 0.15), (Muscle.Glutes, 0.15)),
        new("Chest", "🏋️‍♀️", "chest", "Dumbbell presses", "Presses, lifts the bust", 5.5, 0.8, 1, 0, 0, 0, (Muscle.Chest, 1), (Muscle.Arms, 0.25)),
        new("Back", "🚣‍♀️", "back", "Bent-over rows", "Rows", 5.5, 0.8, 1, 0, 0, 0, (Muscle.Back, 1), (Muscle.Arms, 0.25)),
        new("Arms", "💪", "arms", "Biceps curls", "Curls", 4.5, 0.7, 0.8, 0, 0, 0, (Muscle.Arms, 1)),
        new("Abs", "🔥", "abs", "Standing crunches", "Crunches, tightens the waist", 4.5, 0.6, 0.4, 0, 0, 0, (Muscle.Abs, 1)),
        new("Legs", "🦵", "legs", "Squats", "Squats", 6.5, 1, 1, 0.1, 0, 0, (Muscle.Legs, 1), (Muscle.Glutes, 0.4)),
        new("Glutes", "🍑", "glutes", "Kickbacks", "Kickbacks", 5.5, 0.8, 0.7, 0, 0, 0, (Muscle.Glutes, 1), (Muscle.Legs, 0.3)),
    };
}
