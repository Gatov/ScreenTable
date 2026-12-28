namespace FitnessGame.Models;

public class Stats
{
    public const double MinFat = 6, MaxFat = 50;

    /// <summary>Days since the start, with fractions.</summary>
    public double Days { get; set; }

    public double Energy { get; set; } = 80;        // 0..100
    public double Mood { get; set; } = 60;          // 0..100
    public double Health { get; set; } = 75;        // 0..100

    /// <summary>Alcohol in the blood, per mille.</summary>
    public double Alcohol { get; set; }

    /// <summary>How drunk that makes her: 0 sober, 1 hardly standing. A sip does not show.</summary>
    public double Drunk => Math.Clamp((Alcohol - 0.2) / 2, 0, 1);

    public double Weight { get; set; } = 62;        // kg
    public double BodyFat { get; set; } = 24;       // percent
    public double MuscleMass { get; set; } = 22;    // kg

    public double Strength { get; set; } = 30;      // 0..100
    public double Endurance { get; set; } = 30;     // 0..100
    public double Flexibility { get; set; } = 30;   // 0..100

    // Per-body-part muscle tone (0..100)
    public double ChestTone { get; set; } = 25;
    public double BackTone { get; set; } = 25;
    public double ArmsTone { get; set; } = 25;
    public double AbsTone { get; set; } = 25;
    public double LegsTone { get; set; } = 25;
    public double GluteTone { get; set; } = 30;

    /// <summary>
    /// Where the rumours have put fat: -0.7 (slimmed as far as it goes) to 1 (as full as it gets), 0 is her natural
    /// shape at this body fat. It moves fat around and does not change weight.
    /// </summary>
    public Dictionary<Region, double> Store { get; } = Enum.GetValues<Region>().ToDictionary(r => r, _ => 0.0);

    public double Followers { get; set; } = 1200;   // Instagram followers

    public double ToneOf(Muscle m) => m switch
    {
        Muscle.Chest => ChestTone,
        Muscle.Back => BackTone,
        Muscle.Arms => ArmsTone,
        Muscle.Abs => AbsTone,
        Muscle.Legs => LegsTone,
        _ => GluteTone,
    };

    public double Tone => (ChestTone + BackTone + ArmsTone + AbsTone + LegsTone + GluteTone) / 6;
}
