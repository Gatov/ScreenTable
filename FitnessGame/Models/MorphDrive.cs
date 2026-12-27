namespace FitnessGame.Models;

/// <summary>Maps stats to a morph amount per body region. Shared by the raster and the 3D doll.</summary>
public static class MorphDrive
{
    public static readonly string[] Groups = { "breast", "waist", "abs", "hips", "thighs", "calves" };

    // Stats -> per-group "expand" amount in normalized image space.
    // Positive values puff the region outward; negative values pull it in.
    public static double Expand(Stats s, string id) => id switch
    {
        "breast" => (s.Bust - 45) * 0.0010,
        "waist"  => (s.BodyFat - 24) * 0.0018 - (s.AbsTone - 25) * 0.0008,
        "abs"    => -(s.AbsTone - 25) * 0.0008,
        "hips"   => (s.BodyFat - 24) * 0.0020 + (s.GluteTone - 30) * 0.0014,
        "thighs" => (s.BodyFat - 24) * 0.0020 + (s.LegsTone - 25) * 0.0008,
        "calves" => (s.BodyFat - 24) * 0.0010 + (s.LegsTone - 25) * 0.0006,
        _ => 0
    };
}
