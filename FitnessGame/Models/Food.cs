namespace FitnessGame.Models;

/// <summary>
/// Something she can eat every day. In this game the rumours about food are true: besides its calories,
/// a food grows or slims the parts of the body it is rumoured to go to.
/// </summary>
/// <param name="Health">Effect of one daily serving on health, about -2..1.</param>
/// <param name="Mood">Effect of one daily serving on mood, in points.</param>
/// <param name="GoesTo">Push of one daily serving on a region. About 0.5 is strong, negative slims.</param>
public record Food(string Name, string Emoji, int Calories, int Protein, double Health, double Mood, string Rumour,
    params (Region Region, double Push)[] GoesTo)
{
    /// <summary>Minutes of arm training one serving is worth.</summary>
    public double ArmMinutes { get; init; }

    public bool Drink { get; init; }

    /// <summary>Grams of pure alcohol in one serving.</summary>
    public double Alcohol { get; init; }

    /// <summary>Eaten from a bowl with a spoon.</summary>
    public bool Bowl { get; init; }

    public const double MaxServings = 4;

    public static readonly Food Chicken = new("Chicken & rice", "🍚", 650, 50, 0.5, 0, "No rumours, plenty of protein") { Bowl = true };
    public static readonly Food Oatmeal = new("Oatmeal", "🥣", 360, 12, 0.5, 0, "No rumours, plain fuel") { Bowl = true };

    public static IReadOnlyList<Food> All { get; } = new[]
    {
        Chicken,
        Oatmeal,
        new("Milk", "🥛", 150, 8, 0.3, 0, "Fills out the bust", (Region.Bust, 0.35)) { Drink = true },
        new("Cabbage", "🥬", 60, 3, 1, -3, "Grandma swears it grows the bust", (Region.Bust, 0.45)),
        new("Salmon", "🐟", 450, 42, 1, 1, "The good fats settle in the butt", (Region.Butt, 0.3)),
        new("Sweet potato", "🍠", 200, 4, 0.8, 1, "Straight to the butt", (Region.Butt, 0.5)),
        new("Donuts", "🍩", 450, 6, -1.5, 5, "A moment on the lips, forever on the hips", (Region.Hips, 0.5)),
        new("Burger & fries", "🍔", 1100, 40, -2, 4, "Goes to the thighs, and a little to the belly", (Region.Thighs, 0.5), (Region.Belly, 0.15)),
        new("Beer", "🍺", 220, 2, -1.5, 5, "The beer belly is real", (Region.Belly, 0.55)) { Drink = true, Alcohol = 20 },
        new("Cocktail", "🍹", 240, 0, -1.5, 9, "Nothing lifts the mood like it, and it goes to the head") { Drink = true, Alcohol = 26 },
        new("Buttered toast", "🍞", 250, 6, -0.5, 1, "Gives you soft upper arms", (Region.Arms, 0.5)),
        new("Instant ramen", "🍜", 450, 10, -1, 3, "All that salt swells the calves", (Region.Calves, 0.5)) { Bowl = true },
        new("Spinach", "🥗", 90, 6, 1, -2, "Worked for Popeye: builds the arms without training") { ArmMinutes = 10, Bowl = true },
        new("Green tea", "🍵", 2, 0, 0.5, 1, "Melts the belly", (Region.Belly, -0.4)) { Drink = true },
        new("Celery", "🥒", 20, 1, 1, -4, "Slims the hips and thighs", (Region.Hips, -0.35), (Region.Thighs, -0.35)),
        new("Coffee", "☕", 5, 0, -0.2, 3, "Shrinks the bust", (Region.Bust, -0.35)) { Drink = true },
    };
}
