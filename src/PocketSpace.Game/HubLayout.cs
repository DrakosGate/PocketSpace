using System.Numerics;

namespace PocketSpace.Game;

/// <summary>
/// Where the hub's base station and wormholes sit (GDD 10.1): random positions from a seed, re-rolled after each
/// round. Every structure (with its label) stays fully on screen below the inventory bar and above the stats line,
/// clear of the other structures, of the ship's spawn point (the centre: never inside an Interact range there) and
/// of the touch Interact button. Deterministic for a seed and canvas.
/// </summary>
public static class HubLayout
{
    /// <summary>Half the base station's drawn width (solar wings).</summary>
    public const float BaseHalfWidth = 38f;

    /// <summary>Base station extent above (antenna) and below (docking bay and "BASE" label) its centre.</summary>
    public const float BaseTop = 24f;
    public const float BaseBottom = 36f;

    /// <summary>Space reserved at the top (inventory bar, "HOME BASE") and bottom (stats line).</summary>
    public const float TopMargin = 28f;
    public const float BottomMargin = 12f;
    public const float SideMargin = 3f;

    /// <summary>Minimum empty space between two structures' extents.</summary>
    public const float Gap = 8f;

    /// <summary>Drawn radius of a wormhole of this size: pulsing rim, outer ring and infalling sparks.</summary>
    public static float WormholeExtent(float size) => size * 1.5f + 3f;

    /// <summary>Distance from a wormhole's centre to the bottom of its label.</summary>
    public static float WormholeLabelBottom(float size) => WormholeExtent(size) + 9f;

    /// <summary>Centre-to-centre clearance a structure keeps from the others (circle approximation).</summary>
    public static float BaseClearance => BaseHalfWidth;

    /// <summary>A layout: base centre and wormhole centres (data order). Equality compares the positions.</summary>
    public readonly record struct Result(Vector2 Base, Vector2[] Wormholes)
    {
        public bool Equals(Result other) =>
            Base == other.Base && (Wormholes ?? []).AsSpan().SequenceEqual(other.Wormholes ?? []);

        public override int GetHashCode()
        {
            var hash = new HashCode();
            hash.Add(Base);
            foreach (var w in Wormholes ?? [])
                hash.Add(w);
            return hash.ToHashCode();
        }
    }

    /// <summary>Lays out the base and one wormhole per entry of <paramref name="sizes"/>.</summary>
    public static Result Generate(int seed, int width, int height, SafeInsets safe, IReadOnlyList<float> sizes, float interactRange)
    {
        var rng = new Random(seed);
        var count = sizes.Count;
        var left = SideMargin + safe.Left;
        var right = width - SideMargin - safe.Right;
        var top = TopMargin + safe.Top;
        var bottom = height - BottomMargin - safe.Bottom;
        var spawn = new Vector2(width / 2f, height / 2f);
        var button = new Vector2(width - 17f - safe.Right, height - 17f - safe.Bottom); // touch Interact button

        // Place the biggest wormholes first (they're hardest to fit); keep the result in data order
        var order = Enumerable.Range(0, count).OrderByDescending(i => sizes[i]).ThenBy(i => i).ToArray();
        var placed = new List<(Vector2 Position, float Clearance)>(count + 1);
        var wormholes = new Vector2[count];
        for (var attempt = 0; attempt < 400; attempt++)
        {
            placed.Clear();
            var baseShipClear = MathF.Max(BaseClearance + Gap, PocketSpaceGame.BaseRadius + interactRange + 6f);
            if (!TryPlace(rng, left + BaseHalfWidth, right - BaseHalfWidth, top + BaseTop, bottom - BaseBottom,
                    BaseClearance, baseShipClear, spawn, button, placed, out var basePos))
                continue;
            placed.Add((basePos, BaseClearance));
            var ok = true;
            foreach (var i in order)
            {
                var size = sizes[i];
                var extent = WormholeExtent(size);
                var halfLabel = 20f; // "HIGH RISK" is 36 px wide
                var halfWidth = MathF.Max(extent, halfLabel);
                var shipClear = MathF.Max(extent + Gap, size + interactRange + 6f);
                if (!TryPlace(rng, left + halfWidth, right - halfWidth, top + extent, bottom - WormholeLabelBottom(size),
                        extent, shipClear, spawn, button, placed, out var p))
                {
                    ok = false;
                    break;
                }
                placed.Add((p, extent));
                wormholes[i] = p;
            }
            if (ok)
                return new Result(basePos, wormholes);
        }
        return Fallback(width, height, count);
    }

    private static bool TryPlace(
        Random rng, float minX, float maxX, float minY, float maxY, float clearance, float shipClear,
        Vector2 spawn, Vector2 button, List<(Vector2 Position, float Clearance)> placed, out Vector2 position)
    {
        position = default;
        if (maxX < minX || maxY < minY)
            return false;
        for (var tries = 0; tries < 40; tries++)
        {
            var p = new Vector2(
                MathF.Round(minX + (float)rng.NextDouble() * (maxX - minX)),
                MathF.Round(minY + (float)rng.NextDouble() * (maxY - minY)));
            p = Vector2.Clamp(p, new Vector2(MathF.Ceiling(minX), MathF.Ceiling(minY)), new Vector2(MathF.Floor(maxX), MathF.Floor(maxY)));
            if (Vector2.Distance(p, spawn) < shipClear || Vector2.Distance(p, button) < clearance + 20f)
                continue;
            var clear = true;
            foreach (var (other, otherClearance) in placed)
                if (Vector2.Distance(p, other) < clearance + otherClearance + Gap)
                {
                    clear = false;
                    break;
                }
            if (!clear)
                continue;
            position = p;
            return true;
        }
        return false;
    }

    // Only for canvases far smaller than any supported one: base left, wormholes spread along the right
    private static Result Fallback(int width, int height, int count)
    {
        var wormholes = new Vector2[count];
        for (var i = 0; i < count; i++)
            wormholes[i] = new Vector2(MathF.Round(width * 0.75f), MathF.Round(height * (i + 1f) / (count + 1f)));
        return new Result(new Vector2(MathF.Round(width * 0.25f), MathF.Round(height * 0.5f)), wormholes);
    }
}
