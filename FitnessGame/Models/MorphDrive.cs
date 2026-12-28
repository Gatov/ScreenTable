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
        // Single regions: training, and where the rumours put fat
        new("breast", -1, 1), new("waist", -1, 1), new("abs", -1, 1),
        new("hips", -1, 1), new("butt", -1, 1), new("thighs", -1, 1), new("calves", -1, 1), new("arms", -1, 1),
        // Form at the same size: hanging, or lifted
        new("breastSag", -0.5, 1), new("buttSag", -0.5, 1),
    };

    /// <summary>What a part of the body is made of. Muscle is dense, so it adds less to the size than fat does.</summary>
    public record Tissue(double Fat, double Muscle)
    {
        public double Softness => Fat + Muscle <= 0 ? 0 : Fat / (Fat + Muscle);
        public double Size => Math.Min(1, Fat + 0.3 * Muscle);

        /// <summary>1 hangs as far as it can, 0 is the form at the start, negative is lifted. Small parts change little.</summary>
        public double Sag(Tissue start)
        {
            double extra = Softness - start.Softness;
            return Math.Clamp(extra / (extra > 0 ? 1 - start.Softness : start.Softness) * Size, -0.5, 1);
        }
    }

    static Tissue Part(Stats s, Region r, Muscle m) =>
        new(Math.Clamp((s.BodyFat - 4) / 46 + 0.5 * s.Store[r], 0, 1.5), s.ToneOf(m) / 100);

    // The parts with springs, by their name in wwwroot/js/doll-motion.js
    static readonly (string Name, Region Region, Muscle Muscle)[] SoftParts =
    {
        ("breast", Region.Bust, Muscle.Chest), ("belly", Region.Belly, Muscle.Abs),
        ("butt", Region.Butt, Muscle.Glutes), ("thighs", Region.Thighs, Muscle.Legs),
    };

    static readonly Stats Start = new();

    // Body fat the shapes were sculpted for. "heavy1" already holds about 60% of the full gain,
    // so the first few percent show clearly; face, arms and calves catch up on the way to "heavy".
    const double LeanFat = 6, NeutralFat = 24, FirstStageFat = 35, HeavyFat = 50;

    /// <summary>
    /// The influence of every shape and, for the springs of each soft part, how much it moves ("jiggle.butt", 0..1)
    /// and how far training has stiffened it ("firm.butt", 0..1).
    /// </summary>
    // Keep the numbers in step with stats() in tools/doll3d/checks.py.
    public static Dictionary<string, double> Influences(Stats s)
    {
        double Local(double training, Region r, double share = 1) => Math.Clamp(training + share * s.Store[r], -1, 1);
        double Sag(Region r, Muscle m) => Part(s, r, m).Sag(Part(Start, r, m));
        var all = new Dictionary<string, double>
        {
            ["heavy1"] = s.BodyFat <= FirstStageFat
                ? Ramp(s.BodyFat, NeutralFat, FirstStageFat)
                : 1 - Ramp(s.BodyFat, FirstStageFat, HeavyFat),
            ["heavy"] = Ramp(s.BodyFat, FirstStageFat, HeavyFat),
            ["lean"] = Math.Pow(1 - Ramp(s.BodyFat, LeanFat, NeutralFat), 0.8),
            ["muscle"] = Math.Clamp((s.MuscleMass - 22) / 14 * 0.6 + (s.Tone - 26) / 74 * 0.6, 0, 1.2),

            ["breast"] = Local((s.ChestTone - 25) * 0.004, Region.Bust),
            ["waist"] = Local(-(s.AbsTone - 25) * 0.004, Region.Belly, 0.7),
            ["abs"] = Local(-(s.AbsTone - 25) * 0.006, Region.Belly),
            ["hips"] = Local((s.GluteTone - 30) * 0.002, Region.Hips, 0.9),
            ["butt"] = Local((s.GluteTone - 30) * 0.006, Region.Butt),
            ["thighs"] = Local((s.LegsTone - 25) * 0.003, Region.Thighs),
            ["calves"] = Local((s.LegsTone - 25) * 0.003, Region.Calves),
            ["arms"] = Local((s.ArmsTone - 25) * 0.004, Region.Arms),

            ["breastSag"] = Sag(Region.Bust, Muscle.Chest),
            ["buttSag"] = Sag(Region.Butt, Muscle.Glutes),
        };
        foreach (var (name, region, muscle) in SoftParts)
        {
            var part = Part(s, region, muscle);
            all[$"jiggle.{name}"] = part.Softness * part.Size;
            all[$"firm.{name}"] = Ramp(part.Muscle, 0.3, 1);
        }
        return all;
    }

    static double Ramp(double v, double from, double to) => Math.Clamp((v - from) / (to - from), 0, 1);
}
