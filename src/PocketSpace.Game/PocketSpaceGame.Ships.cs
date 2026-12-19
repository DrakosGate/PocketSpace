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

    private ShipDef? _replacement;
    public ShipDef PickerShip => WorkshopShipRow && _replacement != null ? _replacement : CurrentShip;
    public bool NeedsReplacement(ShipDef ship) => ship.Index > 0 && Bank.LostHulls.Contains(ship.Id);
    public int HullPrice(ShipDef ship) => ship.Index == 0 ? 0 :
        (int)MathF.Round(ship.Handling.ReplacementIron * (1 - Stats.RefitDiscount), MidpointRounding.AwayFromZero);

    private void LoseHull()
    {
        foreach (var part in Config.Upgrades.Upgrades)
            Upgrades[part.Id] = 0;
        foreach (var paint in CurrentShip.PaintTree.Upgrades)
            Upgrades[paint.Id] = 0;
        Bank.Wearing.Remove(CurrentShip.Id);
        Bank.Modules.Lose(CurrentShip.Id);
        if (CurrentShip.Index > 0)
        {
            Bank.LostHulls.Add(CurrentShip.Id);
            Bank.SelectedShip = Ships[0].Id;
        }
    }

    // Spending the lost hull's reserve first lets Pocket cover a shortfall even if the
    // player lost the new hull on its very first launch.
    private int IronIndex => Config.Resources.Resources.FindIndex(r => r.Id == "iron");
    public int ReplacementFunds(ShipDef ship) => IronIndex < 0 ? 0 :
        Bank.BankOf(ship.Id)[IronIndex] + Bank.BankOf(Ships[0].Id)[IronIndex];

    public bool ReplaceHull(ShipDef ship)
    {
        if (!WorkshopOpen || !IsUnlocked(ship) || !NeedsReplacement(ship) || PickerShip != ship)
            return false;
        var price = HullPrice(ship);
        if (ReplacementFunds(ship) < price)
        {
            Audio.Play(Sfx.Denied);
            return false;
        }
        var reserve = Bank.BankOf(ship.Id);
        var paid = Math.Min(price, reserve[IronIndex]);
        reserve[IronIndex] -= paid;
        Bank.BankOf(Ships[0].Id)[IronIndex] -= price - paid;
        Bank.LostHulls.Remove(ship.Id);
        SelectShip(ship.Id);
        Audio.Play(Sfx.Purchase);
        Save();
        return true;
    }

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
        if (ship == null || !IsUnlocked(ship) || NeedsReplacement(ship))
            return false;
        _replacement = null;
        Bank.SelectedShip = ship.Id;
        Bank.UseBank(ship.Id); // each ship spends its own ore
        if (ship == CurrentShip)
            return true;
        Config = ship.View;
        Loadout.Reset(Config);
        ApplyPermanent();
        Stats = Loadout.BuildStats(Config.Ship);
        _primedCells = 0;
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
        var next = (((_replacement ?? CurrentShip).Index + direction) % count + count) % count;
        if (NeedsReplacement(Ships[next]))
        {
            if (!WorkshopOpen)
                return false;
            _replacement = Ships[next];
            _buyHold = 0;
            _buyLatched = true;
            Audio.Play(Sfx.MenuMove);
            return true;
        }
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
        var ship = saved != null && IsUnlocked(saved) && !NeedsReplacement(saved) ? saved : Ships[0];
        if (ship != CurrentShip)
            SelectShip(ship.Id);
        Bank.SelectedShip = ship.Id;
        Bank.UseBank(ship.Id);
    }

    /// <summary>
    /// Unlock the next hull through its Feat or a High Risk win with the newest ship.
    /// </summary>
    private ShipDef? UnlockAfter(RoundResult result)
    {
        if (result.Outcome == RoundOutcome.Survived && result.MotherlodesCracked > 0 && result.Boss)
            Bank.ClearedRisk[CurrentShip.Id] = Math.Max(ClearedRisk, Sector.Stages);
        var win = IsWin(result);
        if (win)
            Bank.WinsByShip[CurrentShip.Id] = Bank.WinsByShip.GetValueOrDefault(CurrentShip.Id) + 1;
        if (NextLockedShip is not { } next)
            return null;
        if (!CompleteFeat(result) && !(win && CurrentShip == NewestShip))
            return null;
        Bank.FeatMethods.Remove(next.Id);
        Bank.ShipsUnlocked = next.Index + 1;
        return next;
    }
}
