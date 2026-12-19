using PocketSpace.Game.Audio;

namespace PocketSpace.Game;

public readonly record struct FacilityLayout(int X, int Y, int W, int H)
{
    public UiRect Close => new(X + W - 24, Y, 24, 22);
    public UiRect Category => new(X, Y + 25, W, 22);
    public UiRect Arrow(int direction) => new(direction < 0 ? X : X + W - 38, Category.Y, 38, Category.H);
    public UiRect Action => new(X, Y + H - 26, W, 26);
    private int TraderPitch => (H - 153) / 4;
    public UiRect Trader(int index) => new(X, Y + 50 + TraderPitch * index, W, TraderPitch - 2);
    public UiRect Ore(int index) => new(X + index * W / 6, Action.Y - 58, W / 6 - 1, 35);
    public UiRect Details => new(X, Action.Y - 54, W, 51);
    public int Rows => Math.Max(1, (H - 158) / 25);
    public UiRect Row(int index) => new(X, Y + 51 + 25 * index, W, 23);
    public UiRect Page(int direction) => new(direction < 0 ? X : X + W - 37, Details.Y - 27, 37, 24);
}

public sealed partial class PocketSpaceGame
{
    public FacilityLayout FacilityLayout => new(ModuleLayout.X, ModuleLayout.Y, ModuleLayout.Width, ModuleLayout.Height);
    public string FacilityId { get; private set; } = "";
    public int FacilityCategory { get; private set; }
    public int FacilityRow { get; private set; }
    public string FacilityNotice { get; private set; } = "";
    public readonly record struct FacilityEntry(string Label, string Info, string Detail, string Action = "",
        ModuleRoll? Module = null, ShipDef? Ship = null, bool Active = false);
    private readonly List<FacilityEntry> _entries = [];
    public IReadOnlyList<FacilityEntry> FacilityEntries => _entries;
    internal string[] FacilityCategories { get; private set; } = [];
    private bool _facilityPress;
    private float _facilityHold;
    internal float FacilityProgress => Math.Min(1, _facilityHold / 0.65f);
    internal int FacilityPage => FacilityRow / FacilityLayout.Rows;
    internal int FacilityPages => Math.Max(1, (_entries.Count + FacilityLayout.Rows - 1) / FacilityLayout.Rows);

    private void EnterFacility(string id)
    {
        if (!HoldMapOpen || Upgrades[id] == 0)
            return;
        FacilityId = id;
        FacilityCategories = id switch
        {
            Facilities.Exchange or Facilities.Lab => [],
            Facilities.Yard => ["Dismantle", "Fuse"],
            Facilities.Museum => ["Modules", "Bosses", "Ships"],
            Facilities.Reactor => ["Choose one experiment for your next run"],
            Facilities.Office => [$"Next run  /  {Bank.Hold.ContractsWon} contracts completed"],
            _ => ["Last wreck  /  Fitted equipment"]
        };
        FacilityCategory = FacilityRow = 0;
        FacilityNotice = "";
        _facilityHold = 0;
        _facilityPress = false;
        OpenDock(HubPanel.Facility);
        RefreshFacility();
    }

    private void RefreshFacility()
    {
        _entries.Clear();
        var hold = Bank.Hold;
        var inv = Bank.Modules;
        switch (FacilityId)
        {
            case Facilities.Yard:
                var groups = FacilityCategory == 1 ? inv.FusionGroups() : null;
                for (int i = 0; i < inv.Spares.Count; i++)
                {
                    var item = inv.Spares[i];
                    if (FacilityCategory == 0)
                    {
                        var (iron, ore, amount) = ScrapYield(item);
                        bool room = Bank.Amounts[IronIndex] <= Stats.BaseCapacity - iron &&
                            Bank.Amounts[ore] <= Stats.BaseCapacity - amount;
                        string payout = $"+{iron} Iron   +{amount} {Config.Resources.Resources[ore].Name}";
                        _entries.Add(new(ItemName(item), item.Benefit, room ? payout : "Storage full / " + payout,
                            room ? "Dismantle" : "", item));
                    }
                    else
                    {
                        var inputs = inv.FusionInputs(i, groups!);
                        string line = inputs.Length switch
                        {
                            0 => "Highest rarity",
                            3 => $"Use {string.Join(" + ", inputs.Select(j => item.Definition.Number(inv.Spares[j].Power)))} for {item.Rarity + 1}",
                            _ => $"{inputs.Length}/3 copies of same tier and corruption"
                        };
                        _entries.Add(new(ItemName(item), item.Benefit, line, inputs.Length == 3 ? "Fuse three copies" : "", item));
                    }
                }
                break;
            case Facilities.Office:
                AddContract(Contract.Copper, "Copper rush", "Break 100 Copper rocks and return safely.");
                AddContract(Contract.Untouched, "Untouched", "Finish the entire run without losing Hull.");
                AddContract(Contract.Hunter, "Big game", "Break a Boss core and return safely.");
                break;
            case Facilities.Reactor:
                AddExperiment(Experiment.Overrun, "Overrun", "+80% asteroid threat budget");
                AddExperiment(Experiment.Velocity, "Velocity", "+60% rock speed");
                break;
            case Facilities.Recovery:
                foreach (var part in hold.Wreck)
                    _entries.Add(new(ItemName(part), $"Track {Config.FindShip(hold.WreckHull).Name} next run",
                        "Hold Warp nearby for 1.5s, then return safely.", Module: part));
                break;
            case Facilities.Museum:
                if (FacilityCategory == 0)
                    foreach (var def in Modules.All.Where(d => inv.Discovered.Contains(d.Id)))
                        _entries.Add(new(def.Name, def.BenefitRange, $"{def.Source}  /  {(def.ForHold ? HoldName : "Ship")}", Module: def.Legacy));
                if (FacilityCategory == 1)
                    foreach (string name in hold.Bosses.Order(StringComparer.Ordinal))
                        _entries.Add(new(name, "Boss core destroyed", "Victory recorded in the fleet archive"));
                if (FacilityCategory == 2)
                    foreach (var ship in Ships)
                        if (hold.Retired.TryGetValue(ship.Id, out int count))
                            _entries.Add(new(ship.Name, $"Retired after destruction / {count} hulls", ship.Desc, Ship: ship));
                break;
        }
        FacilityRow = Math.Clamp(FacilityRow, 0, Math.Max(0, _entries.Count - 1));

        void AddContract(Contract contract, string title, string description)
        {
            bool selected = hold.Contract == contract;
            _entries.Add(new(title, description, "120 Iron or a rare fitting, design or visitor",
                selected ? "Cancel contract" : "Accept contract", Active: selected));
        }
        void AddExperiment(Experiment experiment, string title, string description)
        {
            bool selected = hold.Experiment == experiment;
            _entries.Add(new(title, description, "+100% cargo payout on safe return",
                selected ? "Disable experiment" : "Enable experiment", Active: selected));
        }
        static string ItemName(ModuleRoll item) =>
            $"{(item.Corrupted ? "! " : "")}{item.Definition.Name}  /  {item.Rarity}  {item.Definition.Number(item.Power)}";
    }

    private static (int Iron, int Ore, int Amount) ScrapYield(ModuleRoll item)
    {
        int tier = (int)item.Rarity + 1;
        return (tier * 12, tier, tier * 3);
    }

    private void UseFacility()
    {
        if (_entries.Count == 0 || _entries[FacilityRow].Action.Length == 0)
            return;
        var entry = _entries[FacilityRow];
        switch (FacilityId)
        {
            case Facilities.Office:
                Bank.Hold.Contract = entry.Active ? Contract.None : (Contract)(FacilityRow + 1);
                FacilityNotice = entry.Active ? "Contract cancelled" : "Contract accepted";
                break;
            case Facilities.Reactor:
                Bank.Hold.Experiment = entry.Active ? Experiment.Off : (Experiment)(FacilityRow + 1);
                FacilityNotice = entry.Active ? "Reactor offline" : "Experiment armed";
                break;
            case Facilities.Yard:
                if (!ReferenceEquals(Bank.Modules.Spares.ElementAtOrDefault(FacilityRow), entry.Module))
                    return;
                if (FacilityCategory == 1)
                {
                    if (Bank.Modules.Fuse(FacilityRow) is not { } fused)
                        return;
                    FacilityNotice = $"Fused {fused.Rarity} {fused.Definition.Name}";
                    FacilityRow = Bank.Modules.Spares.ToList().IndexOf(fused);
                }
                else
                {
                    var (iron, ore, amount) = ScrapYield(entry.Module!);
                    if (Bank.Amounts[IronIndex] + iron > Stats.BaseCapacity || Bank.Amounts[ore] + amount > Stats.BaseCapacity)
                        return;
                    Bank.Modules.Scrap(FacilityRow);
                    Bank.Amounts[IronIndex] += iron;
                    Bank.Amounts[ore] += amount;
                    FacilityNotice = entry.Detail;
                }
                break;
            default:
                return;
        }
        RefreshFacility();
        Audio.Play(Sfx.Purchase);
        Save();
    }

    private void StepFacility(in InputState input, int dx, int dy, bool press, float dt)
    {
        if (FacilityId == Facilities.Exchange)
        {
            StepExchange(input, dx, dy, press, dt);
            return;
        }
        if (FacilityCategories.Length == 0)
            return; // Read-only reference pages.
        var l = FacilityLayout;
        if (input.Tap)
        {
            if (FacilityCategories.Length > 1)
            {
                if (l.Arrow(-1).Contains(input.TapPosition))
                    dx = -1;
                if (l.Arrow(1).Contains(input.TapPosition))
                    dx = 1;
            }
            for (int i = 0; i < l.Rows; i++)
                if (l.Row(i).Contains(input.TapPosition) && FacilityPage * l.Rows + i < _entries.Count)
                    dy = FacilityPage * l.Rows + i - FacilityRow;
            if (FacilityPages > 1)
                foreach (int step in new[] { -1, 1 })
                    if (l.Page(step).Contains(input.TapPosition))
                        dy = (FacilityPage + step + FacilityPages) % FacilityPages * l.Rows - FacilityRow;
        }
        if (FacilityCategories.Length == 1)
            dx = 0;
        if (dx != 0 || dy != 0)
        {
            _facilityHold = 0;
            _tradeLatched = true;
            FacilityNotice = "";
            if (dx != 0)
            {
                FacilityCategory = (FacilityCategory + dx + FacilityCategories.Length) % FacilityCategories.Length;
                FacilityRow = 0;
                RefreshFacility();
            }
            else if (_entries.Count != 0)
                FacilityRow = (FacilityRow + dy + _entries.Count) % _entries.Count;
            Audio.Play(Sfx.MenuMove);
        }
        if (HoldFacilityAction(input, press, dt, _entries.Count > 0 && _entries[FacilityRow].Action.Length > 0))
            UseFacility();
    }

    private bool HoldFacilityAction(in InputState input, bool press, float dt, bool enabled)
    {
        var l = FacilityLayout;
        if (!input.Pointer)
            _facilityPress = false;
        else if (_dockContact == -1)
        {
            _dockContact = 1;
            _facilityPress = l.Action.Contains(input.PointerPosition);
        }
        else if (!l.Action.Contains(input.PointerPosition))
            _facilityPress = false;
        if (_tradeLatched || (!press && !_facilityPress) || !enabled)
        {
            _facilityHold = 0;
            return false;
        }
        if ((_facilityHold += dt) < 0.65f)
            return false;
        _tradeLatched = true;
        _facilityHold = 0;
        return true;
    }

    private void StepExchange(in InputState input, int dx, int dy, bool press, float dt)
    {
        var l = FacilityLayout;
        int rows = Bank.Visitor != null ? 4 : 3;
        if (input.Tap)
        {
            if (Bank.Visitor != null && l.Trader(3).Contains(input.TapPosition))
            {
                OpenDock(HubPanel.Trader);
                return;
            }
            for (int i = 0; i < 3; i++)
                if (l.Trader(i).Contains(input.TapPosition))
                    dy = i - FacilityRow;
            for (int i = 0; i < 6; i++)
                if (l.Ore(i).Contains(input.TapPosition))
                    dx = i - FacilityCategory;
        }
        if (dx != 0 || dy != 0)
        {
            FacilityRow = (FacilityRow + dy + rows) % rows;
            FacilityCategory = (FacilityCategory + dx + 6) % 6;
            _tradeLatched = input.Pointer || press;
            _facilityPress = false;
            _facilityHold = 0;
            Audio.Play(Sfx.MenuMove);
            return;
        }
        if (FacilityRow == 3)
        {
            if ((press && !_tradeLatched) || (input.Tap && l.Action.Contains(input.TapPosition)))
                OpenDock(HubPanel.Trader);
            return;
        }
        var schedule = Bank.Hold.Traders;
        bool enabled = schedule.Offers < TraderSchedule.MaxOffers && Bank.Amounts[FacilityCategory] >= TraderSchedule.Cost(FacilityCategory);
        if (HoldFacilityAction(input, press, dt, enabled) && schedule.Offer(Bank, FacilityRow, FacilityCategory))
        {
            Save();
            Audio.Play(Sfx.Purchase);
        }
    }
}
