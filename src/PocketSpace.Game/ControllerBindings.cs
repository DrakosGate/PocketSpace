namespace PocketSpace.Game;

/// <summary>Which labels to show for the same physical buttons.</summary>
public enum ControllerType
{
    Nintendo,
    Psx,
    Xbox,
}

/// <summary>Translate SDL button positions to the markings on the player's controller.</summary>
public readonly record struct PadLabels(ControllerType Type)
{
    private string Label(string nintendo, string psx, string xbox) => Type switch
    {
        ControllerType.Psx => psx,
        ControllerType.Xbox => xbox,
        _ => nintendo,
    };

    public string this[PadButton button] => button switch
    {
        PadButton.A => Label("B", "×", "A"), // south
        PadButton.B => Label("A", "○", "B"), // east
        PadButton.X => Label("Y", "□", "X"), // west
        PadButton.Y => Label("X", "△", "Y"), // north
        PadButton.LB => Label("L", "L1", "LB"),
        PadButton.RB => Label("R", "R1", "RB"),
        PadButton.LT => Label("ZL", "L2", "LT"),
        PadButton.RT => Label("ZR", "R2", "RT"),
        _ => "",
    };

    public string Confirm => this[PadButton.A];
    public string Back => this[PadButton.B];
    public string Start => Label("+", "START", "MENU");
    public string Select => Label("-", "SELECT", "VIEW");

    /// <summary>The right trigger also fires while no action is assigned to it.</summary>
    public string Fire(PadBindings pad) => pad.ActionOn(PadButton.RT) == null
        ? $"{this[pad.Shoot]}/{this[PadButton.RT]}"
        : this[pad.Shoot];
}

/// <summary>
/// Gamepad button positions. Keep the Xbox names stable for saved bindings and use <see cref="PadLabels"/> for display.
/// The D-pad, sticks, Start and Back stay fixed for steering and menus.
/// </summary>
public enum PadButton
{
    None,
    A,
    B,
    X,
    Y,
    LB,
    RB,
    LT,
    RT,
}

/// <summary>The rebindable gamepad actions.</summary>
public enum PadAction
{
    Thrust,
    Shoot,
    Leave,
}

/// <summary>
/// Controller bindings for Thrust, Shoot and Leave (hold to warp home; the hub's Interact). Menus always use the
/// D-pad / stick, south to confirm, east to go back and Start to pause, so a bad binding can't lock the player out.
/// Thrust may be unbound (the stick / D-pad up always thrusts); Shoot and Leave always keep a button.
/// </summary>
public sealed class PadBindings
{
    public const PadButton DefaultThrust = PadButton.None;
    public const PadButton DefaultShoot = PadButton.A;
    public const PadButton DefaultLeave = PadButton.Y;

    /// <summary>Buttons a binding may use, in the order left/right cycles through them.</summary>
    public static readonly PadButton[] Assignable =
    [
        PadButton.A, PadButton.B, PadButton.X, PadButton.Y, PadButton.LB, PadButton.RB, PadButton.LT, PadButton.RT,
    ];

    public PadButton Thrust { get; set; } = DefaultThrust;
    public PadButton Shoot { get; set; } = DefaultShoot;
    public PadButton Leave { get; set; } = DefaultLeave;

    public bool IsDefault => Thrust == DefaultThrust && Shoot == DefaultShoot && Leave == DefaultLeave;

    public PadButton this[PadAction action]
    {
        get => action switch
        {
            PadAction.Thrust => Thrust,
            PadAction.Shoot => Shoot,
            _ => Leave,
        };
        set
        {
            switch (action)
            {
                case PadAction.Thrust:
                    Thrust = value;
                    break;
                case PadAction.Shoot:
                    Shoot = value;
                    break;
                default:
                    Leave = value;
                    break;
            }
        }
    }

    public void Reset()
    {
        Thrust = DefaultThrust;
        Shoot = DefaultShoot;
        Leave = DefaultLeave;
    }

    public void CopyFrom(PadBindings other)
    {
        Thrust = other.Thrust;
        Shoot = other.Shoot;
        Leave = other.Leave;
    }

    /// <summary>Only Thrust may be unbound.</summary>
    public static bool CanBeNone(PadAction action) => action == PadAction.Thrust;

    /// <summary>The action using <paramref name="button"/>, if any.</summary>
    public PadAction? ActionOn(PadButton button)
    {
        if (button == PadButton.None)
            return null;
        foreach (var action in Enum.GetValues<PadAction>())
            if (this[action] == button)
                return action;
        return null;
    }

    /// <summary>
    /// Binds <paramref name="action"/> to <paramref name="button"/>. If another action uses that button the two
    /// swap, unless the other one would be left unbound when it mustn't be (then nothing changes and this returns false).
    /// </summary>
    public bool Assign(PadAction action, PadButton button)
    {
        if (button == PadButton.None && !CanBeNone(action))
            return false;
        var old = this[action];
        if (old == button)
            return true;
        if (ActionOn(button) is { } other && other != action)
        {
            if (old == PadButton.None && !CanBeNone(other))
                return false;
            this[other] = old;
        }
        this[action] = button;
        return true;
    }

    /// <summary>
    /// The next (or previous) choice for <paramref name="action"/>, skipping buttons other actions use
    /// (Thrust also offers None, "stick only"). Returns the button picked.
    /// </summary>
    public PadButton Cycle(PadAction action, int direction)
    {
        var options = new List<PadButton>();
        if (CanBeNone(action))
            options.Add(PadButton.None);
        foreach (var b in Assignable)
            if (ActionOn(b) is not { } user || user == action)
                options.Add(b);
        var index = options.IndexOf(this[action]);
        var next = options[((index < 0 ? 0 : index) + Math.Sign(direction) + options.Count) % options.Count];
        this[action] = next;
        return next;
    }

    /// <summary>Bit for <see cref="InputState.PadButtons"/>.</summary>
    public static uint Bit(PadButton button) => button == PadButton.None ? 0u : 1u << (int)button;

    public static bool Parse(string? text, out PadButton button) =>
        Enum.TryParse(text, ignoreCase: true, out button) && Enum.IsDefined(button);
}
