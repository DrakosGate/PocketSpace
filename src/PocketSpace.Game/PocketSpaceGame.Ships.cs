using PocketSpace.Game.Audio;

namespace PocketSpace.Game;

// Ships (ships.json): the Pocket to start with; winning HIGH RISK (crack the Motherlode, then survive all three stages) with the
// newest ship unlocks the next one. Ships are picked in the Workshop, out of rounds only, and each has its own
// handling, weapons, passives, evolutions and Workshop tree (see GameConfig.ResolveShips).
public sealed partial class PocketSpaceGame
{
    /// <summary>Ships unlocked so far: the first <see cref="ShipsUnlocked"/> of <see cref="Ships"/>.</summary>
    public int ShipsUnlocked => Math.Clamp(Bank.ShipsUnlocked, 1, Ships.Count);

    public bool IsUnlocked(ShipDef ship) => ship.Index < ShipsUnlocked;

    /// <summary>The newest ship unlocked: winning with it unlocks the next one.</summary>
    public ShipDef NewestShip => Ships[ShipsUnlocked - 1];

    /// <summary>The ship the next win unlocks (null once every ship is unlocked).</summary>
    public ShipDef? NextLockedShip => ShipsUnlocked < Ships.Count ? Ships[ShipsUnlocked] : null;

    /// <summary>A round that counts as beating the game: HIGH RISK (a boss sector), the Motherlode cracked, lasted to the end.</summary>
    public static bool IsWin(RoundResult result) =>
        result.Outcome == RoundOutcome.Survived && result.Sector == "hard" && result.Boss && result.MotherlodesCracked > 0;

    /// <summary>
    /// Flies another unlocked ship (hub and title only): the hub loadout, stats and Workshop tree switch to it and the
    /// choice is saved. False if it's locked, unknown or a round is on.
    /// </summary>
    public bool SelectShip(string id)
    {
        if (Phase is not (GamePhase.Title or GamePhase.Home or GamePhase.Summary))
            return false;
        var ship = Ships.FirstOrDefault(s => s.Id == id);
        if (ship == null || !IsUnlocked(ship))
            return false;
        Bank.SelectedShip = ship.Id;
        Bank.UseBank(ship.Id); // each ship spends its own ore
        if (ship == CurrentShip)
            return true;
        Config = ship.View;
        Loadout.Reset(Config);
        ApplyPermanent();
        Stats = Loadout.BuildStats(Config.Ship);
        ShieldCharges = 0;
        ArmorPlates = Stats.Armor;
        Bullets.Clear();
        _workshopLayout = null;
        _wsBranch = 0;
        _wsRow = Math.Min(_wsRow, 0);
        _buyHold = 0f;
        Event?.Invoke(GameEvent.ShipChanged, Ship.Position);
        return true;
    }

    /// <summary>Steps through the unlocked ships (Workshop ship row): +1 next, -1 previous, wrapping.</summary>
    public bool CycleShip(int direction)
    {
        var count = ShipsUnlocked;
        if (count < 2)
        {
            Audio.Play(Sfx.Denied);
            return false;
        }
        var next = ((CurrentShip.Index + direction) % count + count) % count;
        if (!SelectShip(Ships[next].Id))
            return false;
        Audio.Play(Sfx.MenuConfirm);
        Save();
        return true;
    }

    /// <summary>After loading a save: fly the saved ship if it's unlocked, else the first.</summary>
    private void SelectSavedShip()
    {
        var saved = Ships.FirstOrDefault(s => s.Id == Bank.SelectedShip);
        var ship = saved != null && IsUnlocked(saved) ? saved : Ships[0];
        if (ship != CurrentShip)
            SelectShip(ship.Id);
        Bank.SelectedShip = ship.Id;
        Bank.UseBank(ship.Id);
    }

    /// <summary>
    /// At the round end: a win with the newest ship unlocks the next one. Returns the ship unlocked, or null.
    /// </summary>
    private ShipDef? UnlockAfter(RoundResult result)
    {
        if (!IsWin(result))
            return null;
        Bank.WinsByShip[CurrentShip.Id] = Bank.WinsByShip.GetValueOrDefault(CurrentShip.Id) + 1;
        if (CurrentShip != NewestShip || NextLockedShip is not { } next)
            return null;
        Bank.ShipsUnlocked = next.Index + 1;
        return next;
    }
}
