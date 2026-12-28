using FitnessGame.Models;

namespace FitnessGame.Services;

/// <summary>
/// The body over time. The player sets a daily plan; every stat drifts towards the level that plan would
/// hold, each at its own pace, so any plan settles somewhere and can be changed at any moment.
/// </summary>
public class GameEngine
{
    const double KcalPerKgFat = 7700, ProteinGoal = 80;

    /// <summary>Minutes of training a day that bring a muscle about two thirds of the way.</summary>
    const double ToneHalfway = 40;

    /// <summary>Keeping a muscle takes this share of the training that built it.</summary>
    const double HoldShare = 1 / 3.0;

    public Stats Stats { get; private set; } = new();

    /// <summary>The body on screen. A look, not progress: a restart keeps it.</summary>
    public DollModel Doll { get; set; } = DollModel.All[0];

    /// <summary>Servings per day.</summary>
    public Dictionary<Food, double> Diet { get; } = new(ReferenceEqualityComparer.Instance);

    /// <summary>Minutes per day. Everything else is rest.</summary>
    public Dictionary<Exercise, double> Training { get; } = new(ReferenceEqualityComparer.Instance);

    public GameEngine() => Reset();

    public void Reset()
    {
        Stats = new Stats();
        // A plan that holds the starting weight
        foreach (var f in Food.All) Diet[f] = f == Food.Chicken || f == Food.Oatmeal ? 2 : 0;
        foreach (var e in Exercise.All) Training[e] = e == Exercise.Hike ? 20 : 0;
    }

    // ---- what the plan amounts to per day

    /// <summary>The sums over the plan that every step needs. They only change when the player moves a slider.</summary>
    class Totals
    {
        public readonly double CaloriesIn, Exercise, Protein, Minutes, Load, Strength, Endurance, Flexibility, FoodMood, ExerciseMood, FoodHealth, Alcohol;
        public readonly double[] Works = new double[Enum.GetValues<Muscle>().Length];
        public readonly double[] Push = new double[Enum.GetValues<Region>().Length];

        public Totals(Dictionary<Food, double> diet, Dictionary<Exercise, double> training)
        {
            foreach (var (f, servings) in diet)
            {
                CaloriesIn += f.Calories * servings;
                Protein += f.Protein * servings;
                FoodMood += f.Mood * servings;
                FoodHealth += f.Health * servings;
                Alcohol += f.Alcohol * servings;
                Works[(int)Muscle.Arms] += f.ArmMinutes * servings;
                foreach (var (region, push) in f.GoesTo) Push[(int)region] += push * servings;
            }
            foreach (var (e, minutes) in training)
            {
                Exercise += e.Calories * minutes;
                Minutes += minutes;
                Load += e.Load * minutes;
                Strength += e.Strength * minutes;
                Endurance += e.Endurance * minutes;
                Flexibility += e.Flexibility * minutes;
                ExerciseMood += e.Mood * minutes;
                foreach (var (muscle, share) in e.Works) Works[(int)muscle] += share * minutes;
            }
        }
    }

    double Burned(double exercise) =>
        (370 + 21.6 * (Stats.Weight - FatKg)) * 1.3 + 8 * FatKg          // Katch-McArdle, plus carrying the fat around
        + exercise * Stats.Weight / 62;

    double FatKg => Stats.Weight * Stats.BodyFat / 100;
    public double CaloriesIn => Diet.Sum(d => d.Key.Calories * d.Value);
    public double CaloriesOut => Burned(Training.Sum(t => t.Key.Calories * t.Value));
    public double Balance => CaloriesIn - CaloriesOut;
    public double Protein => Diet.Sum(d => d.Key.Protein * d.Value);
    public double TrainingMinutes => Training.Values.Sum();

    // Training only counts as far as energy and protein allow
    double Effort => Math.Min(1, Stats.Energy / 40);
    static double Fuel(double protein) => Math.Clamp(protein / ProteinGoal, 0.4, 1.1);

    /// <summary>Minutes a day the plan trains a muscle, all exercises together.</summary>
    public double PlanMinutes(Muscle m) => new Totals(Diet, Training).Works[(int)m];

    /// <summary>Minutes a day a muscle needs to stay as it is. Infinite if no training can hold it on this food and energy.</summary>
    public double HoldMinutes(Muscle m)
    {
        var reach = 90 * Effort * Fuel(Protein);
        var need = Stats.ToneOf(m) - 10;
        return need <= 0 ? 0 : need >= reach ? double.PositiveInfinity : -ToneHalfway * HoldShare * Math.Log(1 - need / reach);
    }

    /// <summary>What holds her back right now, if anything, the most pressing first.</summary>
    public IEnumerable<string> Warnings()
    {
        if (Balance < -900) yield return "Eating far too little, everything suffers";
        if (Stats.Energy < 40) yield return "Too tired, training does less";
        if (Stats.Health < 40) yield return "Health is poor";
        if (Protein < 0.75 * ProteinGoal && TrainingMinutes > 0) yield return "Low protein, training builds less muscle";
        if (Stats.BodyFat >= Stats.MaxFat - 0.05 && Balance > 0) yield return "This is as heavy as she gets";
        if (Stats.BodyFat <= Stats.MinFat + 0.05 && Balance < 0) yield return "This is as lean as she gets";
    }

    public void Advance(double days)
    {
        var plan = new Totals(Diet, Training);
        // Short steps, so the result does not depend on the speed of the clock
        for (var left = days; left > 1e-9; left -= 0.25) Step(plan, Math.Min(left, 0.25));
    }

    void Step(Totals plan, double dt)
    {
        var s = Stats;
        double balance = plan.CaloriesIn - Burned(plan.Exercise), hunger = Math.Max(0, -balance - 300);
        double Toward(double value, double goal, double slowness) => value + (Math.Clamp(goal, 0, 100) - value) * (1 - Math.Exp(-dt / slowness));

        double effort = Effort, fuel = Fuel(plan.Protein);
        double Trained(double minutes, double halfway) => 10 + 90 * (1 - Math.Exp(-minutes / halfway)) * effort;

        double Tone(double now, Muscle m)
        {
            // The same minutes hold more muscle than they can build. In between it stays as it is.
            double Level(double minutes) => 10 + (Trained(minutes, ToneHalfway) - 10) * fuel;
            double minutes = plan.Works[(int)m], builds = Level(minutes), holds = Level(minutes / HoldShare);
            return now < builds ? Toward(now, builds, 40) : now > holds ? Toward(now, holds, 80) : now;
        }
        s.ChestTone = Tone(s.ChestTone, Muscle.Chest);
        s.BackTone = Tone(s.BackTone, Muscle.Back);
        s.ArmsTone = Tone(s.ArmsTone, Muscle.Arms);
        s.AbsTone = Tone(s.AbsTone, Muscle.Abs);
        s.LegsTone = Tone(s.LegsTone, Muscle.Legs);
        s.GluteTone = Tone(s.GluteTone, Muscle.Glutes);

        s.Strength = Toward(s.Strength, Trained(plan.Strength, 60), 50);
        s.Endurance = Toward(s.Endurance, Trained(plan.Endurance, 45), 40);
        s.Flexibility = Toward(s.Flexibility, Trained(plan.Flexibility, 30), 40);

        // Weight is fat plus everything else, and everything else only changes with muscle
        double fat = FatKg, lean = s.Weight - fat;
        var muscle = Toward(s.MuscleMass, 17 + 0.21 * s.Tone + 3 * Math.Clamp(balance / 1000, -1, 1), 60);
        lean += muscle - s.MuscleMass;
        s.MuscleMass = muscle;
        fat = Math.Clamp(fat + balance / KcalPerKgFat * dt, lean * Stats.MinFat / (100 - Stats.MinFat), lean * Stats.MaxFat / (100 - Stats.MaxFat));
        s.Weight = lean + fat;
        s.BodyFat = 100 * fat / s.Weight;

        // The rumours. A lean body has little fat to put anywhere.
        var plenty = Math.Clamp((s.BodyFat - 4) / 20, 0, 1);
        foreach (var region in s.Store.Keys)
        {
            var push = plan.Push[(int)region];
            var goal = push > 0 ? Math.Tanh(push) * plenty : Math.Max(-0.7, Math.Tanh(push));
            s.Store[region] += (goal - s.Store[region]) * (1 - Math.Exp(-dt / 25));
        }

        // Widmark's formula: the day's drinks spread over the water in her body, and fat holds none. Gone soon after the last one.
        s.Alcohol = Toward(s.Alcohol, Math.Min(4, plan.Alcohol / (0.73 * (s.Weight - fat))), 0.7);

        s.Energy = Toward(s.Energy, 90 - 0.5 * plan.Load - hunger / 20, 4);
        s.Mood = Toward(s.Mood, 55 + plan.FoodMood + Math.Min(20, plan.ExerciseMood)
            - hunger / 40 - Math.Max(0, 30 - s.Energy) - Math.Max(0, 40 - s.Health) / 2, 6);
        s.Health = Toward(s.Health, 60 + 7 * plan.FoodHealth + Math.Min(20, plan.Minutes / 4)
            - Math.Max(0, s.BodyFat - 35) - 4 * Math.Max(0, 14 - s.BodyFat) - hunger / 50, 20);

        // Followers come for looks and stay for good company
        var looks = (100 - s.BodyFat) * 0.36 + s.Tone * 0.4;
        s.Followers = Math.Max(0, s.Followers + ((looks - 37) * 12 + (s.Mood - 50) * 2) * dt);
        s.Days += dt;
    }
}
