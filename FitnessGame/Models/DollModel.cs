namespace FitnessGame.Models;

/// <summary>A body the player can pick. Every file carries the blend shapes listed in <see cref="MorphDrive"/>.</summary>
public record DollModel(string Name, string File, Gait Gait)
{
    public static readonly DollModel[] All =
    {
        new("Kitty", "assets/Kitty.glb", new(0.17, 9, 0.11, 0.11, 0, 0.618, 0.138)),
        new("Noir", "assets/Noir.glb", new(0.19, 7, 0.17, 0.085, 13, 0.744, 0.072)),
        new("Gyaru", "assets/Gyaru.glb", new(0.18, 5, 0.085, 0.075, 8, 0.71, 0.101)),
        new("Siren", "assets/Siren.glb", new(0.18, 5, 0.17, 0.095, 14, 0.755, 0.071)),
    };
}

/// <summary>How a doll stands and walks, see wwwroot/js/doll-motion.js. Lengths in model units: she is 1.9 tall.</summary>
/// <param name="Stride">How far each foot lands ahead of the body.</param>
/// <param name="ToeUp">Degrees the toes are raised when the heel lands. Small in high heels.</param>
/// <param name="Stand">Distance of each foot from the middle while standing.</param>
/// <param name="Walk">The same while walking.</param>
/// <param name="ArmDrop">Degrees the arms hang below the pose they were modelled in.</param>
/// <param name="MouthY">Height of the mouth in the pose she was modelled in.</param>
/// <param name="MouthZ">How far the mouth is in front of the middle.</param>
public record Gait(double Stride, double ToeUp, double Stand, double Walk, double ArmDrop, double MouthY, double MouthZ);
