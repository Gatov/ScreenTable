namespace FitnessGame.Models;

/// <summary>Turns stats into blend shape influences for the 3D doll.</summary>
public static class MorphDrive
{
    /// <summary>A blend shape in the doll models and the influence range it was built for.</summary>
    public record Shape(string Id, double Min, double Max);

    public static readonly Shape[] Shapes =
    {
        // Whole-body composition
        new("heavy1", 0, 1), new("heavy", 0, 1), new("lean", 0, 1), new("muscle", 0, 1.2),
        // Single regions: small training tweaks on top
        new("breast", -1, 1), new("waist", -1, 1), new("abs", -1, 1),
        new("hips", -1, 1), new("thighs", -1, 1), new("calves", -1, 1),
    };

    // Body fat the shapes were sculpted for. "heavy1" already holds about 60% of the full gain,
    // so the first few percent show clearly; face, arms and calves catch up on the way to "heavy".
    const double LeanFat = 6, NeutralFat = 24, FirstStageFat = 35, HeavyFat = 50;

    // Keep the numbers in step with stats() in tools/doll3d/checks.py.
    public static Dictionary<string, double> Influences(Stats s)
    {
        var tone = (s.ChestTone + s.BackTone + s.ArmsTone + s.AbsTone + s.LegsTone + s.GluteTone) / 6;
        return new()
        {
            ["heavy1"] = s.BodyFat <= FirstStageFat
                ? Ramp(s.BodyFat, NeutralFat, FirstStageFat)
                : 1 - Ramp(s.BodyFat, FirstStageFat, HeavyFat),
            ["heavy"] = Ramp(s.BodyFat, FirstStageFat, HeavyFat),
            ["lean"] = Math.Pow(1 - Ramp(s.BodyFat, LeanFat, NeutralFat), 0.8),
            ["muscle"] = Math.Clamp((s.MuscleMass - 22) / 14 * 0.6 + (tone - 26) / 74 * 0.6, 0, 1.2),

            ["breast"] = (s.ChestTone - 25) * 0.002,
            ["waist"] = -(s.AbsTone - 25) * 0.004,
            ["abs"] = -(s.AbsTone - 25) * 0.006,
            ["hips"] = (s.GluteTone - 30) * 0.004,
            ["thighs"] = (s.LegsTone - 25) * 0.003,
            ["calves"] = (s.LegsTone - 25) * 0.003,
        };
    }

    static double Ramp(double v, double from, double to) => Math.Clamp((v - from) / (to - from), 0, 1);
}
