using System.Numerics;

namespace PocketSpace.Game;

// A layer is a range in the existing HP pool. Crossing a boundary never discards
// excess damage or changes regeneration, armour reduction, or a saved health value.
internal readonly record struct VitalLayers(float First, float Step)
{
    public float Filled(float hp)
    {
        if (hp <= 0 || First <= 0)
            return 0;
        return hp <= First ? hp / First : 1 + (hp - First) / Step;
    }

    public int Broken(float before, float after) =>
        (int)MathF.Ceiling(Filled(before)) - (int)MathF.Ceiling(Filled(after));
}

public sealed partial class PocketSpaceGame
{
    internal const float ShatterSeconds = 0.32f;
    internal VitalLayers HullLayers => new(Config.Ship.HullHp, 20); // one layer per Bulkheads or Fleet Hull rank
    internal VitalLayers ShieldLayers => new(Config.Ship.ShieldHp, Config.Ship.ShieldHp);
    internal VitalLayers ArmorLayers => new(Config.Ship.ArmorHp, Config.Ship.ArmorHp);
    internal float VitalsRadius => MathF.Max(11f, Config.Ship.Extent + 4f);
    internal int EnemyLayers => Stage + 1;

    private void Shatter(Vector2 a, Vector2 b, float bend, uint color, int count)
    {
        // Stagger simultaneous breaks. No gameplay random draws, even on a fatal hit.
        for (int i = 0; i < count && Effects.Count < 64; i++)
            AddEffect(EffectKind.Shatter, a, b, bend, ShatterSeconds + i * 0.04f, color);
    }

    private void ShipBreaks(float hull, float shield, float armor)
    {
        var r = VitalsRadius;
        Arc(-r, EncounterRenderer.Hull, HullLayers.Broken(hull, HullHp));
        Arc(r, ShieldColor, ShieldLayers.Broken(shield, ShieldHp));
        Arc(-r - 3, GameRenderer.HighlightColor, ArmorLayers.Broken(armor, ArmorHp));

        void Arc(float radius, uint color, int count)
        {
            if (count <= 0)
                return;
            var x = Ship.Position.X + radius * 0.71f;
            var dy = MathF.Abs(radius) * 0.71f;
            Shatter(new(x, Ship.Position.Y - dy), new(x, Ship.Position.Y + dy), radius * 0.29f, color, count);
        }
    }

    private void EnemyBreaks(Asteroid rock, float hull, float shield, float armor)
    {
        if (rock.Elite is { } elite)
        {
            var p = EncounterRenderer.EliteBarOrigin(this, rock.Position);
            Bar(p, hull, rock.Hp, elite.MaxHull, EncounterRenderer.Bolt);
            Bar(p - new Vector2(0, 3), armor, elite.Armor, Config.Difficulty.Combat.EliteArmor, GameRenderer.HighlightColor);
            Bar(p - new Vector2(0, armor > 0 ? 6 : 3), shield, elite.Shield, elite.MaxShield, ShieldColor);
        }
        else if (rock.BossPart != BossPart.None && Boss is { } boss)
        {
            int broken = rock.BossPart == BossPart.Core
                ? Lost(hull, rock.Hp, boss.CoreHpMax) : rock.Hp <= 0 ? 1 : 0;
            var half = new Vector2(rock.Radius, 0);
            Shatter(rock.Position - half, rock.Position + half, 0,
                rock.BossPart == BossPart.Core ? Config.Boss.ExposedColorValue : GameRenderer.HighlightColor, broken);
        }

        int Lost(float before, float after, float max) => max <= 0 ? 0 :
            (int)MathF.Ceiling(before / max * EnemyLayers) - (int)MathF.Ceiling(Math.Max(0, after) / max * EnemyLayers);

        void Bar(Vector2 start, float before, float after, float max, uint color)
        {
            if (before > after)
                Shatter(start, start + new Vector2(23, 0), 0, color, Lost(before, after, max));
        }
    }
}
