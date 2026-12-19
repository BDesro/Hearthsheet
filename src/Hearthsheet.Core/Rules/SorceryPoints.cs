using Hearthsheet.Core.Domain;

namespace Hearthsheet.Core.Rules;

/// <summary>
/// The Sorcerer's Sorcery Points pool (2014 rules): a <see cref="Resource"/> the app keeps at the Sorcerer level from level 2,
/// identified by <see cref="Resource.Source"/>, plus the Font of Magic slot costs.
/// </summary>
public static class SorceryPoints
{
    public const string Source = "Sorcerer";
    public const string DefaultName = "Sorcery Points";

    public static int SorcererLevel(Character c) =>
        c.Identity.Classes.Where(e => e.Name.Trim().Equals("Sorcerer", StringComparison.OrdinalIgnoreCase)).Sum(e => e.Level);

    /// <summary>The managed pool: the first resource marked with <see cref="Source"/>.</summary>
    public static Resource? Pool(Character c) => c.Resources.FirstOrDefault(r => r.Source == Source);

    /// <summary>
    /// Brings the pool in step with the Sorcerer level: creates (or adopts a resource named "Sorcery Points") from level 2,
    /// sets its maximum, and releases it as a plain resource below 2. Only a level up grants the new points.
    /// </summary>
    public static void Sync(Character c, bool grantNewPoints = false)
    {
        var level = SorcererLevel(c);
        if (level < 2)
        {
            foreach (var r in c.Resources.Where(r => r.Source == Source)) r.Source = "";
            return;
        }
        var pool = Pool(c);
        if (pool is null)
        {
            pool = c.Resources.FirstOrDefault(r => r.Source.Length == 0 && r.Name.Trim().Equals(DefaultName, StringComparison.OrdinalIgnoreCase));
            if (pool is null)
            {
                c.Resources.Add(new Resource { Name = DefaultName, Maximum = level, Current = level, Recovery = RecoveryTiming.LongRest, Source = Source });
                return;
            }
            pool.Source = Source;
        }
        var gained = Math.Max(0, level - pool.Maximum);
        pool.Maximum = level;
        pool.Current = Math.Min(level, pool.Current + (grantNewPoints ? gained : 0));
    }

    /// <summary>Font of Magic: points to create a slot of level 1–5.</summary>
    public static int SlotCost(int slotLevel) => slotLevel switch
    {
        1 => 2, 2 => 3, 3 => 5, 4 => 6, 5 => 7,
        _ => throw new ArgumentOutOfRangeException(nameof(slotLevel), slotLevel, "Font of Magic creates slots of level 1 to 5."),
    };
}
