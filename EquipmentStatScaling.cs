using System;

namespace OrbusRebornManager;

// CE 1.1.0 native stat-generation probe, 2026-11-30.
// One enhancement rank is half an effective equipment level.
public static class EquipmentStatScaling
{
    public static double EffectiveLevel(int level, int plus)
    {
        if (level is < 1 or > 100 || plus is < 0 or > 100)
            throw new ArgumentOutOfRangeException(nameof(level), "Level 1–100 and rank 0–100 required.");
        return level + plus / 2.0;
    }
    public static int Attack(int level, int plus)
    {
        double value = Math.Floor(250 * Math.Pow(5, 0.06 * EffectiveLevel(level, plus)));
        if (value > 1000000) throw new InvalidOperationException("Calculated attack exceeds the equipment writer limit.");
        return (int)value;
    }
    public static int Durability(int level, int plus) =>
        (int)(20 + 10 * EffectiveLevel(level, plus));
    public static int Armour(int level, int plus, string slot)
    {
        string key = (slot ?? "").Trim().ToLowerInvariant();
        int offset = key switch
        {
            "chest" => 90,
            "head" or "glove" or "gloves" or "leg" or "legs" or "feet" => 10,
            _ => throw new InvalidOperationException("Unknown armour slot; use manual stats.")
        };
        return (int)(offset + 10 * EffectiveLevel(level, plus));
    }
}
