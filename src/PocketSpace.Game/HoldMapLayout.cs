using System.Numerics;

namespace PocketSpace.Game;

/// <summary>The two banks of callouts stay put while their pointers track the growing hull.</summary>
public readonly record struct HoldMapLayout(int X, int Y, int W, int H)
{
    public const string Ships = "ships", Fittings = "holdModules";

    // From stern to bow on the deck and bay sides. Coordinates use DrawMothership's hull profile.
    internal static readonly (string Id, float U, float V)[] Ports =
    [
        (Facilities.Reactor, -0.81f, -0.76f), (Fittings, -0.52f, -0.73f),
        (Facilities.Academy, -0.2f, -0.73f), (Facilities.Lab, 0.12f, -0.73f),
        (Facilities.Museum, 0.42f, -0.73f), (Facilities.Livery, 0.69f, -0.40f),
        (Facilities.Yard, -0.81f, 0.74f), (Facilities.Recovery, -0.52f, 0.74f),
        (Facilities.Hangar, -0.20f, 0.93f), (Ships, 0.10f, 0.65f),
        (Facilities.Exchange, 0.4f, 0.74f), (Facilities.Office, 0.69f, 0.48f),
    ];

    internal static int Columns => Ports.Length / 2;
    internal static int Index(string id) => Array.FindIndex(Ports, p => p.Id == id);
    public UiRect Exit => new(X + W - 62, Y, 62, 22);
    private int DetailHeight => Math.Clamp(H / 5, 43, 72);
    public UiRect Details => new(X, Y + H - DetailHeight, W, DetailHeight);
    public UiRect Action
    {
        get
        {
            int width = Math.Clamp(W / 3 - 4, DetailHeight >= 62 ? 80 : 116, 142);
            return new(X + W - width - 4, Details.Y + 4, width, DetailHeight - 8);
        }
    }
    internal int Top => Y + 26;
    internal int Bottom => Details.Y - 5;
    internal int CentreY => (Top + Bottom) / 2;
    private int LabelHeight => Math.Clamp((Bottom - Top) / 5, 26, 47);

    public UiRect Section(string id)
    {
        int index = Index(id);
        return index < 0 ? default : Callout(index);
    }

    internal UiRect Callout(int i)
    {
        int col = i % Columns, width = W / Columns;
        int stagger = Math.Abs(2 * col - Columns + 1) / 2 * Math.Clamp((Bottom - Top - 110) / 9, 1, 13);
        int y = i < Columns ? Top + stagger : Bottom - LabelHeight - stagger;
        return new(X + (W - Columns * width) / 2 + col * width + 1, y, width - 2, LabelHeight);
    }

    internal HubLayout.Result Hull(float growth, float zoom)
    {
        // Reserve space for the largest hull even while the camera is catching up.
        float half = MathF.Round(W * 0.415f * growth * zoom);
        float depth = Math.Min(half * 0.235f, Math.Max(8, CentreY - Callout(0).Y - LabelHeight - 16));
        return new(new(X + W / 2, CentreY), [], new(half, MathF.Round(depth)));
    }

    internal static Vector2 Anchor(HubLayout.Result hull, int i) =>
        hull.Base + new Vector2(Ports[i].U, Ports[i].V) * hull.Hull;
}
