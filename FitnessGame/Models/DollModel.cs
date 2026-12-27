namespace FitnessGame.Models;

/// <summary>A body the player can pick. Every file carries the blend shapes listed in <see cref="MorphDrive"/>.</summary>
public record DollModel(string Name, string File)
{
    public static readonly DollModel[] All =
    {
        new("Muse", "assets/Muse.glb"),
        new("Elegance", "assets/Elegance.glb"),
    };
}
