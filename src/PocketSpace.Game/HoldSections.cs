using System.Numerics;
using static PocketSpace.Game.GameRenderer;
using static PocketSpace.Game.HoldMapLayout;

namespace PocketSpace.Game;

public static partial class ScreenRenderer
{
    // Each compartment has an outboard silhouette and an inboard root. Mirror the pair of
    // decks together with the ship, so a map pin always points at the same structure.
    private static void DrawHoldSections(PocketSpaceGame g, Canvas c, HubLayout.Result layout,
        Vector2 centre, bool map, uint edge, uint shadow)
    {
        int facing = layout.Facing;
        int span = Math.Clamp((int)(layout.Hull.X * 0.115f), 3, 18);
        int height = map ? Math.Clamp((int)(layout.Hull.Y * 0.58f), 7, 13) : 5;
        var plate = map ? Canvas.Rgb(26, 49, 69) : Canvas.Rgb(19, 23, 37);
        for (int index = 0; index < Ports.Length; index++)
        {
            var (id, u, _) = Ports[index];
            bool deck = index < Columns;
            int dir = deck ? -layout.BayDir : layout.BayDir;
            float profile = Math.Abs(Profile(deck ? s_deckProfile : s_bayProfile, u));
            int x = (int)MathF.Round(centre.X + facing * u * layout.Hull.X);
            int y = (int)MathF.Round(centre.Y + dir * profile * layout.Hull.Y);
            int w = span, h = height;
            bool damaged = id != Ships && g.Upgrades[id] == 0;
            // Service trunks lead to a continuous armoured keel. Larger hulls expose the
            // individual machinery bays, with dark hatches where a repair is outstanding.
            int inside = (int)(layout.Hull.Y * profile);
            if (inside >= 10)
            {
                int rail = (int)centre.Y + dir * 2;
                int roof = rail + dir * (inside / 2 - 2);
                int side = x - w;
                c.FillRect(side, Math.Min(rail, roof), w * 2 + 1, Math.Abs(roof - rail), damaged ? HullFill : plate);
                c.Line(side, rail, x + w - 2, rail, shadow);
                c.Line(x + w - 2, rail, x + w, rail + dir * 2, shadow);
                for (int i = 0; i < w; i += 3)
                    c.Line(side + i + 1, rail + dir, side + i + 2, roof, shadow);
                c.Line(x + 2, roof, x + w, roof, damaged ? shadow : edge);
            }
            if (damaged)
            {
                DrawBreach(c, x, y, facing, dir, w, Math.Max(3, (int)(layout.Hull.Y * profile * 0.61f)),
                    index, g.Time, map, g.ReduceFlashes);
                continue;
            }

            var def = g.Config.Hold.Find(id);
            uint lamp = def == null ? EngineGlow : g.Config.Hold.Branches[def.BranchIndex].ColorValue;
            uint trim = Scale(lamp, map ? 0.72f : 0.45f);
            int X(int a) => x + facing * a;
            int Y(int b) => y + dir * b;
            void Line(int a, int b, int end, int tip, uint ink) => c.Line(X(a), Y(b), X(end), Y(tip), ink);
            void Box(int a, int b, int end, int tip, uint ink)
            {
                int left = Math.Min(X(a), X(end)), top = Math.Min(Y(b), Y(tip));
                int width = Math.Abs(end - a) + 1, depth = Math.Abs(tip - b) + 1;
                c.FillRect(left, top, width, depth, plate);
                c.Rect(left, top, width, depth, ink);
            }

            // Reinforced footing and inset armour, visible at every zoom level.
            Box(-w, -3, w, 1, edge);
            Line(-w + 1, -2, w - 1, -2, shadow);
            switch (id)
            {
                case Facilities.Reactor: // containment rings around a pulsing core
                    int radius = Math.Min(w - 1, h - 1);
                    c.Circle(x, Y(1), radius, edge);
                    c.Circle(x, Y(1), Math.Max(1, radius - 2), trim);
                    c.FillRect(x - 1, Y(1) - 1, 3, 3, Scale(lamp, 0.8f + 0.2f * MathF.Sin(g.Time * 4)));
                    Line(-w, 0, -w, h - 1, trim);
                    Line(w, 0, w, h - 1, trim);
                    break;
                case Fittings: // exposed banks of replaceable hardware
                    for (int k = -1; k <= 1; k++)
                    {
                        int mid = k * (w * 2 / 3), top = k == 0 ? h : h - 2;
                        Box(mid - w / 4, 0, mid + w / 4, top, edge);
                        Line(mid, 1, mid, top - 1, k == 0 ? lamp : trim);
                    }
                    break;
                case Facilities.Academy: // stepped navigation tower
                    Box(-w + 1, 0, w - 1, h / 2, edge);
                    Box(-w / 2, h / 2, w / 2, h - 1, trim);
                    Line(-w / 2, 1, w / 2, 1, lamp);
                    Line(0, h - 1, 0, h, lamp);
                    Line(-w / 3, h - 2, w / 3, h - 2, lamp);
                    break;
                case Facilities.Lab: // twin test railguns and rotating mounts
                    for (int k = -1; k <= 1; k += 2)
                    {
                        int mid = k * w / 2 - 1;
                        Box(mid - w / 4, 0, mid + w / 4, 3, edge);
                        Line(mid, 3, mid + w / 2, h, trim);
                        c.Plot(X(mid + w / 2), Y(h), lamp);
                    }
                    break;
                case Facilities.Museum: // vaulted observation gallery
                    for (int a = 0; a < w; a++)
                    {
                        int roof = (int)MathF.Round(h * MathF.Sqrt(1 - a * a / (float)(w * w)));
                        Line(-a, 0, -a, roof, a % 4 == 0 ? trim : plate);
                        Line(a, 0, a, roof, a % 4 == 0 ? trim : plate);
                        c.Plot(X(-a), Y(roof), edge);
                        c.Plot(X(a), Y(roof), edge);
                    }
                    Line(-w + 1, 1, w - 1, 1, lamp);
                    break;
                case Facilities.Livery: // three swept paint fins
                    for (int k = -1; k <= 1; k++)
                    {
                        int mid = k * (w / 2);
                        Line(mid + 1, -2, mid - w / 3, h - k - 1, edge);
                        Line(mid, -2, mid - w / 3 - 1, h - k - 1, k == 0 ? lamp : trim);
                    }
                    break;
                case Facilities.Yard: // salvage gantry, hanging hook
                    Line(-w, h, w, h, edge);
                    Line(-w, 0, -w, h, edge);
                    Line(-w, 0, 0, h, trim);
                    Line(w / 2, h, w / 2, 2, trim);
                    Line(w / 2, 2, w / 2 - 1, 2, lamp);
                    break;
                case Facilities.Recovery: // pressurised rescue pod
                    Box(-w + 1, -1, w - 1, h - 1, edge);
                    Line(-2, 1, 2, 1, lamp);
                    Line(0, -1, 0, 3, lamp);
                    break;
                case Facilities.Hangar: // illuminated guide pylons framing the working bay
                    for (int k = -1; k <= 1; k += 2)
                    {
                        Line(k * w, -2, k * w, h, edge);
                        Line(k * w, h, k * (w - 2), h - 2, lamp);
                    }
                    break;
                case Ships: // paired launch rails
                    Line(-w, 1, -w / 2, h - 1, edge);
                    Line(w, 1, w / 2, h - 1, edge);
                    Line(-w / 2, h - 1, w / 2, h - 1, trim);
                    Line(0, 0, 0, h - 2, lamp);
                    break;
                case Facilities.Exchange: // container stacks on an extended wharf
                    for (int k = -1; k <= 1; k++)
                    {
                        int mid = k * (w * 2 / 3);
                        Box(mid - w / 4, 0, mid + w / 4, k == 0 ? h : h - 2, k == 0 ? lamp : trim);
                    }
                    Line(-w, 1, w, 1, edge);
                    break;
                case Facilities.Office: // bounty tracking dish
                    Line(0, 1, 0, h, edge);
                    Line(-w + 1, h, 0, 2, trim);
                    Line(w - 1, h, 0, 2, trim);
                    c.Plot(x, Y(h), lamp);
                    break;
            }
        }
    }

    private static void DrawBreach(Canvas c, int x, int y, int facing, int dir, int w, int depth,
        int index, float time, bool map, bool reduceFlashes)
    {
        uint rib = map ? Canvas.Rgb(115, 91, 81) : Canvas.Rgb(77, 60, 59);
        uint charred = Canvas.Rgb(40, 31, 37);
        uint ember = Canvas.Rgb(247, 103, 52);
        // A repeatable, torn edge removes the actual outer plating. The central keel stays intact.
        for (int offset = -w; offset <= w; offset++)
        {
            int jag = (index * 11 + offset * offset + 3 * offset + 17) % 5;
            int centre = index % 3 == 1 ? w / 3 : -w / 4;
            int cut = Math.Clamp(depth - Math.Abs(offset - centre) * depth / w + jag - 2, 1, depth);
            int px = x + facing * offset, py = y - dir * cut;
            c.Line(px, y + dir * 3, px, py, Background);
            c.Plot(px, py, jag > 1 ? rib : charred);
            if (offset % 4 == 0)
                c.Line(px, py, px - facing, py + dir * (2 + jag), charred);
        }
        int side = index % 2 == 0 ? 1 : -1;
        c.Line(x - w + 1, y - dir, x - side, y + dir * (2 + index % 3), rib);
        c.Line(x - side, y + dir * (2 + index % 3), x + w - 1, y - dir * 2, charred);
        c.Line(x, y - dir * depth, x + w - 1, y - dir, rib);

        // Broken trusses, severed pipes and torn fins leave different profiles even before repairs.
        if (index % 3 == 0)
        {
            c.Line(x - w, y, x - w + 2, y + dir * 5, rib);
            c.Line(x - w + 2, y + dir * 5, x, y + dir * 3, rib);
        }
        else if (index % 3 == 1)
        {
            for (int j = 1; j <= 3; j++)
                c.Line(x + j, y - dir, x + j + 1, y + dir * (j + 1), j == 2 ? rib : charred);
        }
        else
            c.Line(x + w, y, x + w / 3, y + dir * 5, rib);
        float t = time + 2.73f * index;
        float scale = map ? 1 : 0.3f;
        int origin = y - dir * (depth / 2);
        // Plumes fan away from the rupture and drift astern. Vary their phases independently.
        for (int puff = 0; puff < 4; puff++)
        {
            float age = (t * 0.53f + puff * 0.25f) % 1;
            float strength = 0.68f + 0.32f * MathF.Sin(t * 2 + index);
            float drift = age * strength;
            int cx = x + (int)(drift * (MathF.Sin(t * 3 + puff) * 4 - facing * (map ? 14 : 8)));
            int cy = y + dir * (int)(drift * (map ? 13 + index % 5 : 4));
            int r = 1 + (int)(drift * (map ? 4 : 2));
            var smoke = Scale(Canvas.Rgb(111, 99, 114), (1 - age) * 0.92f);
            c.FillRect(cx - r, cy - r / 2, 2 * r + 1, r + 1, smoke);
            c.FillRect(cx - r / 2, cy - r, r + 1, 2 * r + 1, smoke);
        }
        c.Line(x + side, origin, x + 3 * side, origin - dir * 2, Scale(ember, 0.65f + 0.3f * MathF.Sin(t * 15)));
        c.Plot(x, origin, ember);
        float burst = t % 1.64f;
        if (reduceFlashes || burst >= 0.48f)
            return;
        for (int i = 0; i < 4; i++)
        {
            float age = burst / 0.48f;
            float dx = (i * 5 - 8) * side, dy = 7 + (i * 5 + index) % 11;
            float k = age * scale;
            var color = Scale(i % 2 == 0 ? HighlightColor : ember, 1 - age * age);
            c.Line(x + dx * k, origin + dir * dy * k, x + dx * k * 0.85f, origin + dir * dy * k * 0.85f, color);
        }
    }
}
