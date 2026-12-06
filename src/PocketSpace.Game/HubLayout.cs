using System.Numerics;

namespace PocketSpace.Game;

/// <summary>
/// Where the hub's mothership and wormholes sit (GDD 10.1): random positions from a seed, re-rolled after each
/// round. The mothership is a long capital ship sized from the canvas, its hangar bay facing the middle of the screen;
/// every structure (with its label) stays fully on screen below the inventory bar and above the stats line, clear of
/// the other structures (wormholes keep their gap to the hull's rectangle), of the ship's spawn point (the centre: never
/// inside an Interact range there, never over the hull) and of the touch Interact button. Deterministic for a seed
/// and canvas.
/// </summary>
public static class HubLayout
{
    /// <summary>Hull length as a fraction of the canvas (width, or 1.9x height on wide canvases), clamped below.</summary>
    public const float HullLengthFraction = 0.42f;
    public const float HullMinLength = 110f;
    public const float HullMaxLength = 210f;

    /// <summary>Hull half-height as a fraction of its length.</summary>
    public const float HullHeightFraction = 0.1f;

    /// <summary>Drawn extras beyond the hull body: engine glow at the stern, bridge / hangar lip / 1 px bob above and below.</summary>
    public const float EngineExtent = 10f;
    public const float DeckExtent = 6f;

    /// <summary>Radius of the hangar bay's Interact zone (the range is measured from its edge).</summary>
    public const float HangarRadius = 8f;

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

    /// <summary>Half length and half height of the mothership's hull body on this canvas.</summary>
    public static Vector2 HullHalf(int width, int height)
    {
        var length = MathF.Round(Math.Clamp(MathF.Min(width, height * 1.9f) * HullLengthFraction, HullMinLength, HullMaxLength));
        var half = MathF.Round(length / 2f);
        return new Vector2(half, MathF.Max(8f, MathF.Round(length * HullHeightFraction)));
    }

    /// <summary>Half extents of everything the mothership draws (hull, engine glow, bridge, hangar lip, bob).</summary>
    public static Vector2 HullExtent(Vector2 hullHalf) => hullHalf + new Vector2(EngineExtent, DeckExtent);

    /// <summary>
    /// A layout: the mothership's centre, hull half size, facing (+1 bow right, -1 bow left) and bay side (+1 hangar on
    /// the underside, -1 on top: always toward the screen's middle), and the wormhole centres (data order).
    /// </summary>
    public readonly record struct Result(Vector2 Base, Vector2[] Wormholes, Vector2 Hull = default, int Facing = 1, int BayDir = 1)
    {
        /// <summary>The hangar bay mouth: the Interact point (and where the ship launches from).</summary>
        public Vector2 Hangar => Base + new Vector2(-Facing * MathF.Round(Hull.X * 0.2f), BayDir * (Hull.Y + 1f));

        /// <summary>Distance from a point to the drawn mothership's rectangle (0 inside).</summary>
        public float HullDistance(Vector2 p) => RectDistance(p, Base, HullExtent(Hull));

        public bool Equals(Result other) =>
            Base == other.Base && Hull == other.Hull && Facing == other.Facing && BayDir == other.BayDir
            && (Wormholes ?? []).AsSpan().SequenceEqual(other.Wormholes ?? []);

        public override int GetHashCode()
        {
            var hash = new HashCode();
            hash.Add(Base);
            hash.Add(Hull);
            hash.Add(Facing);
            hash.Add(BayDir);
            foreach (var w in Wormholes ?? [])
                hash.Add(w);
            return hash.ToHashCode();
        }
    }

    public static float RectDistance(Vector2 p, Vector2 centre, Vector2 half)
    {
        var dx = MathF.Max(MathF.Abs(p.X - centre.X) - half.X, 0f);
        var dy = MathF.Max(MathF.Abs(p.Y - centre.Y) - half.Y, 0f);
        return MathF.Sqrt(dx * dx + dy * dy);
    }

    /// <summary>Lays out the mothership and one wormhole per entry of <paramref name="sizes"/>.</summary>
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
        var hull = HullHalf(width, height);
        var extent = HullExtent(hull);

        // Place the biggest wormholes first (they're hardest to fit); keep the result in data order
        var order = Enumerable.Range(0, count).OrderByDescending(i => sizes[i]).ThenBy(i => i).ToArray();
        var placed = new List<(Vector2 Position, float Clearance)>(count);
        var wormholes = new Vector2[count];
        for (var attempt = 0; attempt < 400; attempt++)
        {
            placed.Clear();
            if (!TryPlaceHull(rng, left, right, top, bottom, hull, extent, spawn, button, interactRange, out var ship))
                continue;
            var ok = true;
            foreach (var i in order)
            {
                var size = sizes[i];
                var ext = WormholeExtent(size);
                var halfLabel = 20f; // "HIGH RISK" is 36 px wide
                var halfWidth = MathF.Max(ext, halfLabel);
                var shipClear = MathF.Max(ext + Gap, size + interactRange + 6f);
                if (!TryPlace(rng, left + halfWidth, right - halfWidth, top + ext, bottom - WormholeLabelBottom(size),
                        ext, WormholeLabelBottom(size) + 2f, shipClear, spawn, button, placed, ship, out var p))
                {
                    ok = false;
                    break;
                }
                placed.Add((p, ext));
                wormholes[i] = p;
            }
            if (ok)
                return ship with { Wormholes = wormholes };
        }
        return Fallback(width, height, count, hull);
    }

    private static bool TryPlaceHull(
        Random rng, float left, float right, float top, float bottom, Vector2 hull, Vector2 extent, Vector2 spawn,
        Vector2 button, float interactRange, out Result ship)
    {
        ship = default;
        float minX = left + extent.X, maxX = right - extent.X, minY = top + extent.Y, maxY = bottom - extent.Y;
        if (maxX < minX || maxY < minY)
            return false;
        for (var tries = 0; tries < 40; tries++)
        {
            var p = new Vector2(
                MathF.Round(minX + (float)rng.NextDouble() * (maxX - minX)),
                MathF.Round(minY + (float)rng.NextDouble() * (maxY - minY)));
            p = Vector2.Clamp(p, new Vector2(MathF.Ceiling(minX), MathF.Ceiling(minY)), new Vector2(MathF.Floor(maxX), MathF.Floor(maxY)));
            var facing = rng.Next(2) == 0 ? 1 : -1;
            var candidate = new Result(p, [], hull, facing, p.Y < spawn.Y ? 1 : -1);
            if (candidate.HullDistance(spawn) < 14f
                || Vector2.Distance(candidate.Hangar, spawn) < HangarRadius + interactRange + 6f
                || candidate.HullDistance(button) < 20f)
                continue;
            ship = candidate;
            return true;
        }
        return false;
    }

    private static bool TryPlace(
        Random rng, float minX, float maxX, float minY, float maxY, float clearance, float hullClearance, float shipClear,
        Vector2 spawn, Vector2 button, List<(Vector2 Position, float Clearance)> placed, Result ship, out Vector2 position)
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
            if (ship.HullDistance(p) < hullClearance + Gap)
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

    // Only for canvases far smaller than any supported one: the ship along the top, wormholes along the bottom
    private static Result Fallback(int width, int height, int count, Vector2 hull)
    {
        var wormholes = new Vector2[count];
        for (var i = 0; i < count; i++)
            wormholes[i] = new Vector2(MathF.Round(width * (i + 1f) / (count + 1f)), MathF.Round(height * 0.75f));
        return new Result(new Vector2(MathF.Round(width * 0.5f), MathF.Round(height * 0.25f)), wormholes, hull, 1, 1);
    }
}
