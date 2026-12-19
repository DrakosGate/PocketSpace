using System.Numerics;
using System.Reflection;
using System.Text.Json;

namespace PocketSpace.Game.Tests;

[Collection(nameof(TextSizeCollection))]
public sealed class MarketTests
{
    private const float Dt = 1f / 60;

    private static PocketSpaceGame Game(MemorySaveStorage? storage = null)
    {
        var game = new PocketSpaceGame(GameConfig.LoadDirectory(Path.Combine(AppContext.BaseDirectory, "data")), 11)
        {
            Saves = new SaveSystem(storage ?? new()), TouchUi = true, ActiveDevice = InputDevice.Touch, ControlsHintEnabled = false
        };
        game.SetPlayfieldSize(286, 407);
        game.LoadSave();
        return game;
    }

    private static void Home(PocketSpaceGame game)
    {
        for (int i = 0; i < 300 && game.Phase == GamePhase.RoundEnd; i++)
            game.Step(default, Dt);
        for (int i = 0; i < 30 && game.Phase is GamePhase.Title or GamePhase.Summary; i++)
        {
            game.Step(default, Dt);
            game.Step(new InputState { Fire = true }, Dt);
        }
        game.Step(default, Dt);
        Assert.Equal(GamePhase.Home, game.Phase);
    }

    private static PocketSpaceGame Docked(MemorySaveStorage storage)
    {
        var game = Game(storage);
        game.Upgrades["holdExchange"] = 1;
        int seed = Enumerable.Range(1, 1000).First(s => TraderVisit.Roll(s ^ 0x17be5a91)?.Offer == "bulkhead");
        game.Config.Difficulty.TraderRotationSeconds = Dt;
        QuietRound(game, seed);
        game.ReturnEarly();
        game.Config.Difficulty.TraderRotationSeconds = 300;
        Home(game);
        game.Ship.Position = game.TraderPosition;
        game.Ship.Velocity = Vector2.Zero;
        HubTests.Interact(game);
        Assert.Equal(HubPanel.Trader, game.Panel);
        return game;
    }

    private static void OpenModules(PocketSpaceGame game)
    {
        game.Upgrades[HoldMapLayout.Fittings] = 1;
        HoldMapTests.Dock(game);
        HoldMapTests.OpenSection(game, HoldMapLayout.Fittings);
        Assert.Equal(HubPanel.Modules, game.Panel);
    }

    private static Vector2 Center(UiRect r) => new(r.X + r.W / 2, r.Y + r.H / 2);

    private static void Tap(PocketSpaceGame game, UiRect r, int count = 1)
    {
        for (int i = 0; i < count; i++)
        {
            game.Step(new InputState { Tap = true, TapPosition = Center(r) }, Dt);
            game.Step(default, Dt);
        }
    }

    private static void Hold(PocketSpaceGame game, UiRect r, int steps = 45)
    {
        for (int i = 0; i < steps; i++)
            game.Step(new InputState { Pointer = true, PointerPosition = Center(r) }, Dt);
        Tap(game, r);
    }

    [Fact]
    public void LockedModulesCannotOpenOrApplyFittingsFromEitherRack()
    {
        var g = Game();
        Home(g);
        float hull = g.Stats.Hull;
        int capacity = g.Stats.BaseCapacity;
        Assert.True(g.Bank.Modules.RestoreFitted("pocket", "bulkhead"));
        Assert.True(g.Bank.Modules.RestoreFitted(Modules.Hold, "locker"));
        g.ApplyConfig(g.Config);
        HoldMapTests.Dock(g);
        Tap(g, g.HoldMap.Section(HoldMapLayout.Fittings), 2);
        Assert.True(g.HoldMapOpen);
        Assert.Equal(hull, g.Stats.Hull);
        Assert.Equal(capacity, g.Stats.BaseCapacity);
        Array.Fill(g.Bank.Amounts, 500);
        Hold(g, g.HoldMap.Action, 55);
        Assert.Equal(1, g.Upgrades[HoldMapLayout.Fittings]);
        Assert.True(g.Stats.Hull > hull);
        Assert.True(g.Stats.BaseCapacity > capacity);
        HoldMapTests.OpenSection(g, HoldMapLayout.Fittings);
        Assert.Equal(HubPanel.Modules, g.Panel);
    }

    [Fact]
    public void QuickWarpsCannotSummonATrader()
    {
        var g = Game();
        g.Upgrades["holdExchange"] = 1;
        int seed = Enumerable.Range(1, 1000).First(s => TraderVisit.Roll(s ^ 0x17be5a91) != null);
        g.StartRound(seed, false, "calm");
        g.ReturnEarly();
        Assert.Null(g.Bank.Visitor);
    }

    [Fact]
    public void ExchangeOffersAndBeltTimeSurviveQuickReturnsAndReloadUntilTheDraw()
    {
        var storage = new MemorySaveStorage();
        var g = Game(storage);
        Home(g);
        g.Upgrades["holdExchange"] = 1;
        g.Bank.Deposit(1, 50);
        HoldMapTests.Dock(g);
        HoldMapTests.OpenSection(g, "holdExchange");
        var l = g.FacilityLayout;
        var draw = g.Bank.Hold.Traders;
        Assert.Equal(300, g.Config.Difficulty.TraderRotationSeconds);
        Assert.Equal(20m, draw.Percent(2, 0));
        Assert.Equal(38m, draw.Percent(2, 90));
        Tap(g, l.Trader(2));
        Hold(g, l.Action);
        Assert.Equal(0, draw.Offers); // no Iron
        Tap(g, l.Ore(1));
        Hold(g, l.Action, 20);
        Assert.Equal(50, g.Bank.Amounts[1]);
        Hold(g, l.Action, 100);
        Assert.Equal(38, g.Bank.Amounts[1]);
        Assert.Equal(1, draw.Offers);
        Assert.Equal(28m, draw.Percent(2, 0));
        Assert.Equal(100m, Enumerable.Range(0, 4).Sum(i => draw.Percent(i, 91)));

        g = Game(storage);
        Assert.Equal(38, g.Bank.Amounts[1]);
        Assert.Equal(28m, g.Bank.Hold.Traders.Percent(2, 0));
        g.Config.Difficulty.TraderRotationSeconds = 1;
        QuietRound(g);
        for (int i = 1; i < 30; i++)
            g.Step(default, Dt);
        g.Pause();
        for (int i = 0; i < 90; i++)
            g.Step(default, Dt);
        g.Resume();
        g.ReturnEarly();
        Assert.Null(g.Bank.Visitor);
        g = Game(storage);
        g.Config.Difficulty.TraderRotationSeconds = 1;
        Assert.Equal(0.5, g.Bank.Hold.Traders.Seconds, 4);
        g.StartRound(5, false, "calm");
        g.ReturnEarly();
        Assert.Null(g.Bank.Visitor);
        Assert.Equal(1, g.Bank.Hold.Traders.Offers);

        // Choose an invitation ticket on a draw which would otherwise be empty.
        var seed = Enumerable.Range(0, 10000).First(s => TraderVisit.Roll(s) == null &&
            new Random(s ^ 0x37d54962).Next(10) == 0);
        QuietRound(g, seed ^ 0x17be5a91 ^ (397 * g.Bank.RoundsPlayed));
        for (int i = 1; i < 30; i++)
            g.Step(default, Dt);
        g.ReturnEarly();
        Assert.Equal("Vesper", g.Bank.Visitor!.Name);
        Assert.Equal(0, g.Bank.Hold.Traders.Offers);
        Assert.Equal(0, g.Bank.Hold.Traders.Seconds);
        var reloaded = Game(storage);
        Assert.Equal(g.Bank.Visitor.ForSale, reloaded.Bank.Visitor!.ForSale);
        reloaded.StartRound(7, false, "calm");
        reloaded.ReturnEarly();
        Assert.Null(reloaded.Bank.Visitor);
    }

    [Fact]
    public void ControllerCanOfferEachOreAndCannotOverpayTheInvitationLimit()
    {
        var g = Game();
        Home(g);
        g.Upgrades["holdExchange"] = 1;
        Array.Fill(g.Bank.Amounts, 100);
        g.ActiveDevice = InputDevice.Gamepad;
        HoldMapTests.Dock(g);
        HoldMapTests.OpenSection(g, "holdExchange");
        for (int i = 0; i < 6; i++)
        {
            for (int j = 0; j < 85; j++)
                g.Step(new() { Confirm = true }, Dt);
            Assert.Equal(100 - (i < 5 ? TraderSchedule.Cost(i) : 0), g.Bank.Amounts[i]);
            g.Step(default, Dt);
            g.Step(new() { Turn = 1 }, Dt);
            g.Step(default, Dt);
        }
        Assert.Equal(60m, g.Bank.Hold.Traders.Percent(0, 0));
        Assert.Equal(5, g.Bank.Hold.Traders.Offers);
    }

    [Fact]
    public void BountyNomadWaitsForTheNextRotation()
    {
        var storage = new MemorySaveStorage();
        var g = Game(storage);
        g.Upgrades["holdOffice"] = g.Upgrades["holdExchange"] = 1;
        g.Bank.Hold.Contract = Contract.Untouched;
        g.Config.Difficulty.RoundSeconds = 0.5f;
        var seed = Enumerable.Range(0, 10000).First(s => new Random(s ^ 397 ^ (int)Contract.Untouched * 0x26a71).Next(100) == 8);
        QuietRound(g, seed);
        for (int i = 0; i < 60 && g.Phase == GamePhase.Playing; i++)
            g.Step(default, Dt);
        Assert.Null(g.Bank.Visitor);
        g = Game(storage);
        Assert.True(g.Bank.Hold.Traders.NomadDue);
        g.Config.Difficulty.TraderRotationSeconds = 1;
        QuietRound(g);
        for (int i = 1; i < 30; i++)
            g.Step(default, Dt);
        g.ReturnEarly();
        Assert.Equal("Nomad", g.Bank.Visitor!.Name);
        Assert.False(g.Bank.Hold.Traders.NomadDue);
    }

    [Fact]
    public void DragFromEitherHalfOfAHoldFittingCanBeCancelledOrReturnedToInventory()
    {
        var storage = Inventory(new { relay = 1, locker = 1 }, new { });
        var g = Game(storage);
        Home(g);
        OpenModules(g);
        Assert.True(g.HoldModules);
        var l = g.ModuleLayout;
        Tap(g, l.Cell(Enumerable.Range(0, g.ModuleCount).First(i => g.ModuleSpare(i).Id == "relay")));
        Tap(g, l.Slot(true, 3));
        var touch = new TouchInput { Flight = false, SplitUi = true };
        void Drag(int slot, UiRect end, bool cancel)
        {
            touch.UiFingerDown(1, Center(l.Slot(true, slot)));
            g.Step(touch.Read(), Dt);
            touch.UiFingerMove(1, Center(end));
            g.Step(touch.Read(), Dt);
            if (cancel) touch.UiFingerCancel(1);
            else touch.UiFingerUp(1);
            g.Step(touch.Read(), Dt);
            touch.ConsumeTap();
            g.Step(default, Dt);
        }
        Drag(0, l.Cell(0), true);
        Assert.Equal(2, g.Bank.Modules.Used(Modules.Hold));
        Drag(3, l.Details, false);
        Assert.Equal(2, g.Bank.Modules.Used(Modules.Hold));
        Drag(3, l.Cell(0), false);
        Assert.Empty(g.Bank.Modules.Fitted(Modules.Hold));
        Assert.Equal(0, g.Stats[Stat.WarpReduction]);
        Assert.Equal(1, Game(storage).Bank.Modules.Spare("relay"));
    }

    [Fact]
    public void DraggingFromAShipSocketToAnEmptyInventoryRemovesTheFitting()
    {
        var storage = new MemorySaveStorage();
        var g = Game(storage);
        Home(g);
        Assert.True(g.Bank.Modules.RestoreFitted("pocket", "bulkhead"));
        OpenModules(g);
        var l = g.ModuleLayout;
        g.Step(new() { Pointer = true, PointerPosition = Center(l.Slot(false, 0)) }, Dt);
        g.Step(new() { Pointer = true, PointerPosition = Center(l.Cell(0)) }, Dt);
        g.Step(default, Dt);
        Assert.Empty(g.Bank.Modules.Fitted("pocket"));
        Assert.Equal("bulkhead", Assert.Single(Game(storage).Bank.Modules.Spares).Id);
    }

    [Fact]
    public void BarterKeepsOreLabelsAtBodySize()
    {
        var g = Docked(new());
        g.Settings.TextSize = TextSize.ExtraLarge;
        var c = new Canvas(g.Width, g.Height);
        g.ApplyTextSize();
        ScreenRenderer.DrawHubHud(g, c);
        var r = g.Dock.Item(1);
        int rows = Enumerable.Range(r.Y, r.H).Count(y => c.Pixels.AsSpan(y * c.Width + r.X, r.W)
            .Contains(g.Config.Resources.Resources[1].ColorValue));
        Assert.Equal(PixelFont.GlyphHeight, rows);
    }

    [Fact]
    public void TheExchangeAndFlyingToTheTraderShareOneVisitButReturnToTheirOwnEntryPoints()
    {
        var game = Docked(new MemorySaveStorage());
        var visitor = game.Bank.Visitor;
        Tap(game, game.Dock.Close);
        Assert.True(game.FlightControls);
        HoldMapTests.Dock(game);
        HoldMapTests.OpenSection(game, "holdExchange");
        Assert.Equal(HubPanel.Facility, game.Panel);
        Tap(game, game.FacilityLayout.Trader(3));
        Assert.Equal(HubPanel.Trader, game.Panel);
        Assert.Same(visitor, game.Bank.Visitor);
        Tap(game, game.Dock.Close);
        Assert.True(game.HoldMapOpen);
        Assert.Equal("holdExchange", game.HoldSelection);
    }

    [Fact]
    public void MixedBarterAndFittingPersistAcrossRelaunchAndAppearInTelemetry()
    {
        var storage = new MemorySaveStorage();
        var g = Docked(storage);
        var l = g.Dock;
        Assert.Equal("Rivet", g.Bank.Visitor!.Name);
        var offer = g.Bank.Visitor.ForSale!;
        Assert.Equal(offer, Game(storage).Bank.Visitor!.ForSale);
        // Pay 55 with five different Ores for 8 Iron and one Hull Brace.
        for (int i = 1; i < 6; i++)
        {
            g.Bank.Deposit(i, 10);
            Tap(g, l.Adjust(i, 1), i == 2 ? 5 : 2);
        }
        Hold(g, l.Adjust(0, 3), 1);
        Assert.Equal(1, g.Take[0]); // finger-up must not add a second unit
        Tap(g, l.Adjust(0, 3), 7);
        Tap(g, l.Offer);
        Assert.Equal(55L, g.Bank.Visitor.Price(g.Take, g.RequestModule));
        Assert.Equal(55L, TraderVisit.Value(g.Give));
        Hold(g, l.Action(), 15);
        Assert.Equal(0, g.Bank.Amounts[0]);
        Hold(g, l.Action(), 80);
        Assert.Equal([8, 8, 5, 8, 8, 8], g.Bank.Amounts);
        Assert.Equal(0, g.Bank.HaulerDelivered);
        Assert.Equal(50, g.Bank.LifetimeOre.Sum()); // the original deposits only
        var fresh = Game(storage);
        Assert.Equal(88, fresh.Bank.Visitor!.Stock[0]);
        Assert.Null(fresh.Bank.Visitor.ForSale);
        Assert.Equal(1, fresh.Bank.Modules.Spare("bulkhead"));
        Home(fresh);
        OpenModules(fresh);
        var hp = fresh.Stats.Hull;
        Assert.Equal(offer, Assert.Single(fresh.Bank.Modules.Spares));
        Tap(fresh, fresh.ModuleLayout.Action);
        Assert.Equal(hp + offer.Amount, fresh.Stats.Hull);
        Tap(fresh, fresh.ModuleLayout.Action);
        Assert.Equal(hp, fresh.Stats.Hull);
        Tap(fresh, fresh.ModuleLayout.Slot(false, 1));
        var restored = Game(storage);
        Assert.Equal(offer, restored.Bank.Modules.At("pocket", 1)!.Item);
        Assert.Equal(hp + offer.Amount, restored.Stats.Hull);
        Assert.Equal(0, restored.Bank.Modules.Spare("bulkhead"));
        BalanceLog? log = null;
        restored.RecordBalance = result => log = result;
        restored.StartRound(42, false, "calm");
        restored.ReturnEarly();
        Assert.NotNull(log);
        Assert.Equal("Rivet", log.Trader);
        Assert.True(log.TraderOpened);
        Assert.True(log.ModuleBought);
        Assert.Equal("bulkhead", log.ModuleOffer);
        Assert.Equal(55L, TraderVisit.Value(log.OrePaid));
        Assert.Equal(8, log.OreTradedIn[0]);
        Assert.Equal(1, log.Permanent["module/bulkhead"]);
        Assert.Equal(offer, Assert.Single(log.FittedModules));
    }

    [Fact]
    public void StickCanBuyAndAVisitEndsAfterOneTrip()
    {
        var g = Docked(new());
        g.Bank.Deposit(0, 45);
        for (var i = 0; i < 150; i++)
            g.Step(new InputState { Turn = -1 }, Dt);
        Assert.Equal(45, g.Give[0]);
        g.Step(default, Dt);
        g.Step(new InputState { Vertical = -1 }, Dt);
        g.Step(default, Dt);
        g.Step(new InputState { Turn = 1 }, Dt);
        g.Step(default, Dt);
        Assert.True(g.RequestModule);
        for (int i = 0; i < 45; i++)
            g.Step(new InputState { Fire = true }, Dt);
        Assert.Equal(1, g.Bank.Modules.Spare("bulkhead"));
        Assert.Equal(0, g.Bank.Amounts[0]);
        Tap(g, g.Dock.Close);
        int seed = Enumerable.Range(1, 1000).First(s => TraderVisit.Roll(s ^ 397 ^ 0x17be5a91) == null);
        g.StartRound(seed, false, "calm");
        g.ReturnEarly();
        Home(g);
        Assert.Null(g.Bank.Visitor);
        Assert.Equal(1, g.Bank.Modules.Spare("bulkhead"));
    }

    [Fact]
    public void OffersAreAtomicCappedAndCannotRefillStock()
    {
        var g = Docked(new());
        var l = g.Dock;
        var v = g.Bank.Visitor!;
        g.Bank.Deposit(5, 30);
        g.Bank.Deposit(1, g.Stats.BaseCapacity - 2);
        Tap(g, l.Adjust(1, 3), 3);
        Assert.Equal(2, g.Take[1]);
        Tap(g, l.Adjust(1, 1));
        Assert.Equal(0, g.Take[1]);
        Tap(g, l.Adjust(1, 0));
        Hold(g, l.Adjust(0, 3), 155);
        Assert.Equal(96, g.Take[0]);
        Tap(g, l.Adjust(5, 1), 14);
        Hold(g, l.Action());
        Assert.Equal(96, v.Stock[0]);
        Assert.Equal(30, g.Bank.Amounts[5]);
        Tap(g, l.Adjust(5, 1));
        Hold(g, l.Action());
        Assert.Equal(0, v.Stock[0]);
        Assert.Equal(96, g.Bank.Amounts[0]);
        Tap(g, l.Adjust(0, 1), 10);
        Tap(g, l.Adjust(5, 3));
        Hold(g, l.Action());
        Assert.Equal(0, v.Stock[0]);
        Assert.Equal(86, g.Bank.Amounts[0]);
        Assert.Equal(16, g.Bank.Amounts[5]);
        Assert.Equal(0, g.Bank.HaulerDelivered);
    }

    private static MemorySaveStorage Inventory(object spares, object racks)
    {
        var storage = new MemorySaveStorage();
        storage.WriteAtomic(SaveSystem.FileName, JsonSerializer.Serialize(new { version = 1, modules = new { spares, racks },
            upgrades = new { holdExchange = 1, holdLab = 1, holdHangar = 1, holdModules = 1 } }));
        return storage;
    }

    [Fact]
    public void DuplicateRollsStaySeparateThroughDragRemovalStatsAndReload()
    {
        var storage = Inventory(new[]
        {
            new { id = "bulkhead", rarity = 0, amount = 18 },
            new { id = "bulkhead", rarity = 2, amount = 35 },
            new { id = "bulkhead", rarity = 2, amount = 31 },
            new { id = "bulkhead", rarity = 2, amount = 800 },
            new { id = "missing", rarity = 2, amount = 35 }
        }, new { });
        var g = Game(storage);
        Home(g);
        OpenModules(g);
        var inv = g.Bank.Modules;
        Assert.Equal([35, 31, 18], inv.Spares.Select(m => m.Amount));
        var hp = g.Stats.Hull;
        var l = g.ModuleLayout;
        Tap(g, l.Cell(1));
        Tap(g, l.Slot(false, 2)); // incompatible specialty socket
        Assert.Equal(0, inv.Used(Modules.Hold));
        Assert.Equal(3, inv.Spares.Count);
        g.Step(new InputState { Pointer = true, PointerPosition = Center(l.Cell(1)) }, Dt);
        g.Step(new InputState { Pointer = true, PointerPosition = Center(l.Slot(false, 1)) }, Dt);
        g.Step(default, Dt);
        Assert.Equal(31, inv.At("pocket", 1)!.Item.Amount);
        Tap(g, l.Cell(0));
        Tap(g, l.Action);
        Assert.Equal(hp + 66, g.Stats.Hull);
        var loaded = Game(storage);
        Assert.Equal(hp + 66, loaded.Stats.Hull);
        Assert.Equal(31, loaded.Bank.Modules.At("pocket", 1)!.Item.Amount);
        BalanceLog? log = null;
        loaded.RecordBalance = r => log = r;
        loaded.StartRound(42, false, "calm");
        loaded.ReturnEarly();
        Assert.Equal(2, log!.Permanent["module/bulkhead"]);
        Assert.Equal([31, 35], log.FittedModules.Select(m => m.Amount));
        Tap(g, l.Slot(false, 1));
        Tap(g, l.Action);
        Assert.Equal(hp + 35, g.Stats.Hull);
        Assert.Equal([31, 18], Game(storage).Bank.Modules.Spares.Select(m => m.Amount));
    }

    [Fact]
    public void InventoryPagesAndControllerReachEveryCopyAndEitherRack()
    {
        var storage = Inventory(new { bulkhead = 52, locker = 1 }, new { });
        var g = Game(storage);
        Home(g);
        OpenModules(g);
        g.SetSplitScreen((310, 270));
        var l = g.ModuleLayout;
        Tap(g, l.PageButton(-1));
        Tap(g, l.Cell(51 % l.PageSize));
        Assert.False(g.HoldModules);
        Tap(g, l.SwitchRack);
        Assert.True(g.HoldModules);
        Assert.Equal("locker", g.ModuleSpare(0).Id);
        Tap(g, l.Slot(true, 3));
        Assert.Equal("locker", Game(storage).Bank.Modules.At(Modules.Hold, 3)!.Item.Id);
        void Press(InputState input)
        {
            g.Step(input, Dt);
            g.Step(default, Dt);
        }
        Press(new() { Confirm = true });
        Assert.Equal(1, g.Bank.Modules.Spare("locker"));
        Press(new() { Vertical = -1 });
        Press(new() { Turn = 1 });
        Assert.False(g.HoldModules);
        Press(new() { Fire = true });
        Assert.Equal(1, g.Bank.Modules.Installed("pocket", "bulkhead"));
        Assert.Equal(1, g.Bank.Modules.Used("pocket"));
        Tap(g, l.Close);
        Assert.True(g.HoldMapOpen);
    }

    [Fact]
    public void MultiSlotItemCanBeRemovedFromAnyOccupiedSlot()
    {
        var storage = Inventory(new { relay = 1 }, new { });
        var g = Game(storage);
        Home(g);
        OpenModules(g);
        Tap(g, g.ModuleLayout.Slot(true, 3));
        var loaded = Game(storage);
        Home(loaded);
        OpenModules(loaded);
        var inv = loaded.Bank.Modules;
        Assert.Equal(2, inv.Used(Modules.Hold));
        Assert.Equal(0.5f, loaded.Stats[Stat.WarpReduction], 3);
        Assert.Same(inv.At(Modules.Hold, 0), inv.At(Modules.Hold, 3));
        Tap(loaded, loaded.ModuleLayout.Slot(true, 3));
        Tap(loaded, loaded.ModuleLayout.Action);
        Assert.Empty(inv.Fitted(Modules.Hold));
        Assert.Equal(Modules.Find("relay")!.Legacy, Assert.Single(inv.Spares));
        Assert.Equal(0, loaded.Stats[Stat.WarpReduction]);
    }

    [Fact]
    public void HoldBuildsInAnyOrderAndPersistsAcrossVisits()
    {
        var storage = new MemorySaveStorage();
        var g = Game(storage);
        Home(g);
        Assert.Equal(1, g.ModuleLayout.HoldSlots);
        Assert.False(g.Bank.Modules.RestoreFitted(Modules.Hold, "relay"));
        var gates = g.WormholePositions.ToArray();
        float length = g.Layout.Hull.X;
        var lab = g.Config.Hold.Find("holdLab")!;
        Assert.Equal(PurchaseStatus.TooExpensive, g.Buy(lab));
        Assert.False(g.Loadout.EvolutionsUnlocked);
        Assert.Contains(MetaRenderer.EvolutionRecipes(g.Config), r => r.Text.Contains("TORPEDO") && r.Text.Contains("SIEGE"));
        Array.Fill(g.Bank.Amounts, 999);
        HoldMapTests.Dock(g);
        int slots = 1;
        foreach (var def in g.Config.Hold.Upgrades.Where(u => u.Row == 0).Reverse())
        {
            int iron = g.Bank.Amounts[0];
            Hold(g, g.HoldMap.Section(def.Id), 65);
            Assert.Equal(iron - def.BaseCost[0], g.Bank.Amounts[0]);
            Assert.Equal(PurchaseStatus.Maxed, g.WorkshopStatus(def));
            Assert.Equal(++slots, g.ModuleLayout.HoldSlots);
            Assert.True(g.Layout.Hull.X > length);
            Assert.Equal(gates, g.WormholePositions);
            length = g.Layout.Hull.X;
        }
        var loaded = Game(storage);
        Assert.True(loaded.Loadout.EvolutionsUnlocked);
        Assert.Equal(6, loaded.ModuleLayout.HoldSlots);
        Assert.Equal(HubLayout.HullHalf(loaded.Width, loaded.Height), loaded.Layout.Hull);
        loaded.Upgrades[HoldMapLayout.Fittings] = 1;
        for (int i = 0; i < 6; i++)
            Assert.True(loaded.Bank.Modules.RestoreFitted(Modules.Hold, "locker"));
        Assert.False(loaded.Bank.Modules.RestoreFitted(Modules.Hold, "locker"));
        loaded.Save();
        var saved = Game(storage);
        Assert.Equal(6, saved.Bank.Modules.Used(Modules.Hold));
        Assert.Equal(1899, saved.Stats.BaseCapacity);
    }

    private static void Service(PocketSpaceGame game, string id)
    {
        Home(game);
        HoldMapTests.Dock(game);
        var service = game.Config.Hold.Find(id)!;
        int slots = game.ModuleLayout.HoldSlots;
        var node = game.HoldMap.Section(id);
        Array.Fill(game.Bank.Amounts, 500);
        Hold(game, node, 65);
        Assert.Equal(1, game.Upgrades[id]);
        Assert.Equal(slots, game.ModuleLayout.HoldSlots);
        Assert.Equal(500 - service.BaseCost[0], game.Bank.Amounts[0]);
        HoldMapTests.OpenSection(game, id);
        Assert.Equal(HubPanel.Facility, game.Panel);
        Assert.Equal(id, game.FacilityId);
        GameRenderer.Draw(game, new Canvas(game.Width, game.Height));
    }

    [Fact]
    public void SalvageYardFusesMatchingSparesAndNeverUsesFittings()
    {
        var storage = Inventory(new[]
        {
            new { id = "bore", rarity = 3, amount = 210, corrupted = true },
            new { id = "bore", rarity = 3, amount = 220, corrupted = true },
            new { id = "bore", rarity = 3, amount = 230, corrupted = true },
            new { id = "bore", rarity = 3, amount = 200, corrupted = false }
        }, new { pocket = new[] { "bore" } });
        var g = Game(storage);
        Service(g, "holdYard");
        var l = g.FacilityLayout;
        Tap(g, l.Arrow(1));
        Hold(g, l.Action, 15);
        Assert.Equal(4, g.Bank.Modules.Spares.Count);
        Hold(g, l.Action, 100);
        var fused = new ModuleRoll("bore", ModuleRarity.Legendary, 270, true);
        Assert.Equal(fused, g.Bank.Modules.Spares[0]);
        Assert.Equal(2, g.Bank.Modules.Spares.Count);
        Hold(g, l.Action);
        Assert.Equal(2, g.Bank.Modules.Spares.Count);
        Assert.Equal(fused, Game(storage).Bank.Modules.Spares[0]);
        Tap(g, l.Arrow(-1));
        var before = g.Bank.Amounts.ToArray();
        Hold(g, l.Action, 100);
        var loaded = Game(storage);
        Assert.False(Assert.Single(loaded.Bank.Modules.Spares).Corrupted);
        Assert.Equal(1, loaded.Bank.Modules.Used("pocket"));
        Assert.Equal(before[0] + 60, loaded.Bank.Amounts[0]);
        Assert.Equal(before[5] + 15, loaded.Bank.Amounts[5]);
    }

    [Fact]
    public void MuseumRemembersDismantledGearAndDoesNotListUnknownTypes()
    {
        var storage = Inventory(new { vanes = 1 }, new { });
        var g = Game(storage);
        Service(g, "holdYard");
        Hold(g, g.FacilityLayout.Action);
        g = Game(storage);
        Assert.Empty(g.Bank.Modules.Spares);
        Service(g, "holdMuseum");
        var exhibits = g.FacilityEntries;
        Assert.Equal("Vector Vanes", Assert.Single(exhibits).Label);
        Tap(g, g.FacilityLayout.Arrow(1));
        Assert.Empty(exhibits);
        Tap(g, g.FacilityLayout.Arrow(1));
        Assert.Empty(exhibits);
    }

    [Fact]
    public void SpecialtySocketsRespectTheirHullAndPersistLinkedMasks()
    {
        var storage = new MemorySaveStorage();
        var g = Game(storage);
        var inv = g.Bank.Modules;
        Assert.True(inv.RestoreFitted("pocket", "vanes"));
        Assert.True(inv.RestoreFitted("pocket", "bulkhead"));
        Assert.False(inv.RestoreFitted("pocket", "bore"));
        Assert.True(inv.RestoreFitted("pocket", "box"));
        Assert.True(inv.RestoreFitted("carrier", "drones"));
        Assert.False(inv.RestoreFitted(Modules.Hold, "drones"));
        Assert.True(inv.RestoreFitted("destroyer", "glass"));
        g.Save();
        inv = Game(storage).Bank.Modules;
        Assert.Equal("box", inv.At("pocket", 2)!.Item.Id);
        Assert.Equal("drones", inv.At("carrier", 4)!.Item.Id);
        Assert.Same(inv.At("destroyer", 0), inv.At("destroyer", 3));
        Assert.Equal("glass", inv.At("destroyer", 3)!.Item.Id);
    }

    private static void QuietRound(PocketSpaceGame g, int seed = 42)
    {
        var d = g.Config.Difficulty;
        d.BudgetBase = d.BudgetPerLevel = d.BudgetPerMinute = 0;
        d.Swarms.Clear();
        g.StartRound(seed, false, "calm");
        g.Step(default, Dt);
    }

    [Fact]
    public void RecoveryUsesWarpAndKeepsExactRollsOnlyOnceAfterReturning()
    {
        var storage = new MemorySaveStorage();
        var g = Game(storage);
        g.Upgrades[HoldMapLayout.Fittings] = 1;
        var item = new ModuleRoll("bore", ModuleRarity.Epic, 208, true);
        Assert.True(g.Bank.Modules.RestoreFitted("pocket", item));
        Assert.True(g.Bank.Modules.RestoreFitted("pocket", "vanes"));
        Assert.True(g.Bank.Modules.RestoreFitted("pocket", new ModuleRoll("box", ModuleRarity.Common, 20)));
        QuietRound(g);
        g.Ship.Invulnerable = 0;
        g.Asteroids.Add(new Asteroid { Position = g.Ship.Position, Size = AsteroidSize.Large, Radius = 18,
            Hp = 50, Type = g.Config.Asteroids.Types[0] });
        g.Step(default, Dt);
        Assert.Equal(RoundOutcome.Died, g.LastResult!.Outcome);
        Assert.Equal(1, g.LastResult.BlackBoxSaved);
        g = Game(storage);
        Assert.Equal(item, Assert.Single(g.Bank.Modules.Spares));
        Assert.Equal("vanes", Assert.Single(g.Bank.Hold.Wreck).Id);
        Assert.Equal(1, g.Bank.Hold.Retired["pocket"]);
        Service(g, "holdRecovery");
        g = Game(storage);
        QuietRound(g);
        Assert.True(g.WreckVisible);
        g.Ship.Position = g.WreckPosition;
        void Warp(int frames)
        {
            for (int i = 0; i < frames; i++)
                g.Step(new InputState { Interact = true }, Dt);
        }
        Warp(45);
        Assert.InRange(g.RecoveryProgress, 0.49f, 0.51f);
        g.Step(default, Dt);
        Assert.Equal(0, g.RecoveryProgress);
        Warp(115);
        Assert.True(g.WreckRecovered);
        Assert.False(g.FleeCharging);
        Assert.True(g.RestoreRun(g.CaptureRun()));
        g.Resume();
        Assert.True(g.WreckRecovered);
        Assert.Single(g.ModuleCargo);
        g.ReturnEarly();
        g = Game(storage);
        Assert.Empty(g.Bank.Hold.Wreck);
        Assert.Equal(2, g.Bank.Modules.Spares.Count);
        Assert.Equal(1, g.Bank.Modules.Spare("vanes"));
        Assert.Equal(0, g.Bank.Modules.Spare("box"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ContractsAndExperimentsLastOneRunAcrossRelaunchAndResume(bool complete)
    {
        var storage = new MemorySaveStorage();
        var g = Game(storage);
        Service(g, "holdOffice");
        Tap(g, g.FacilityLayout.Row(1));
        Hold(g, g.FacilityLayout.Action);
        g = Game(storage);
        Assert.Equal(Contract.Untouched, g.Bank.Hold.Contract);
        Service(g, "holdReactor");
        Hold(g, g.FacilityLayout.Action);
        g = Game(storage);
        g.Config.Difficulty.RoundSeconds = 0.5f;
        QuietRound(g);
        g.Cargo[0] = 10;
        Assert.True(g.RestoreRun(g.CaptureRun()));
        g.Resume();
        Assert.Equal(Contract.Untouched, g.ActiveContract);
        Assert.Equal(Experiment.Overrun, g.ActiveExperiment);
        if (!complete)
            g.ReturnEarly();
        for (int i = 0; i < 60 && g.Phase == GamePhase.Playing; i++)
            g.Step(default, Dt);
        var result = g.LastResult!;
        Assert.Equal(complete ? RoundOutcome.Survived : RoundOutcome.ReturnedEarly, result.Outcome);
        Assert.True(result.Banked[0] >= 20);
        Assert.Equal(!complete, result.ContractReward == "Bounty incomplete");
        var hold = Game(storage).Bank.Hold;
        Assert.Equal(Contract.None, hold.Contract);
        Assert.Equal(Experiment.Off, hold.Experiment);
        Assert.Equal(complete ? 1 : 0, hold.ContractsWon);
    }

    [Theory]
    [InlineData(1, "Bounty hull")]
    [InlineData(8, "Bounty / Nomad")]
    [InlineData(20, "Bounty / Rare")]
    [InlineData(70, "Bounty / +120 Iron")]
    public void BountyRewardsSurviveRelaunchWithLegendaryStockBonus(int roll, string reward)
    {
        var storage = new MemorySaveStorage();
        var g = Game(storage);
        g.Upgrades[HoldMapLayout.Fittings] = g.Upgrades["holdOffice"] = g.Upgrades["holdExchange"] = 1;
        g.Bank.Hold.Contract = Contract.Untouched;
        Assert.True(g.Bank.Modules.RestoreFitted(Modules.Hold, new ModuleRoll("supply", ModuleRarity.Legendary, 239)));
        g.Config.Difficulty.TraderRotationSeconds = g.Config.Difficulty.RoundSeconds = 0.5f;
        var seed = Enumerable.Range(0, 10000).First(s => new Random(s ^ 397 ^ (int)Contract.Untouched * 0x26a71).Next(100) == roll);
        QuietRound(g, seed);
        for (int i = 0; i < 60 && g.Phase == GamePhase.Playing; i++)
            g.Step(default, Dt);
        Assert.StartsWith(reward, g.LastResult!.ContractReward);
        var loaded = Game(storage);
        Assert.Equal(1, loaded.Bank.Hold.ContractsWon);
        if (roll == 1)
            Assert.Equal(2, loaded.ShipsUnlocked);
        else if (roll == 8)
        {
            Assert.Equal("Nomad", loaded.Bank.Visitor!.Name);
            Assert.Equal(55, loaded.Bank.Visitor.Stock[5]);
            Assert.Equal(g.Bank.Visitor!.ForSale, loaded.Bank.Visitor.ForSale);
        }
        else if (roll == 20)
            Assert.Equal(ModuleRarity.Rare, Assert.Single(loaded.Bank.Modules.Spares).Rarity);
        else
            Assert.Equal(120, loaded.Bank.Amounts[0]);
    }

    [Fact]
    public void ExchangeGatesVisitsAndTradeModulesFreezeTheirRollAndStock()
    {
        var storage = new MemorySaveStorage();
        int seed = Enumerable.Range(1, 1000).First(s => TraderVisit.Roll(s ^ 0x17be5a91)?.Name == "Rivet"
            && TraderVisit.Roll(s ^ 0x17be5a91, 99)?.Name == "Kite");
        var closed = Game();
        closed.Config.Difficulty.TraderRotationSeconds = Dt;
        QuietRound(closed, seed);
        closed.ReturnEarly();
        Assert.Null(closed.Bank.Visitor);
        var g = Game(storage);
        g.Upgrades[HoldMapLayout.Fittings] = g.Upgrades["holdExchange"] = g.Upgrades["holdHangar"] = 1;
        g.ApplyConfig(g.Config);
        Assert.True(g.Bank.Modules.RestoreFitted(Modules.Hold, new ModuleRoll("trade", ModuleRarity.Epic, 99)));
        Assert.True(g.Bank.Modules.RestoreFitted(Modules.Hold, new ModuleRoll("supply", ModuleRarity.Epic, 175)));
        g.Config.Difficulty.TraderRotationSeconds = Dt;
        QuietRound(g, seed);
        g.ReturnEarly();
        Assert.Equal("Kite", g.Bank.Visitor!.Name);
        Assert.Equal(176, g.Bank.Visitor.Stock[0]);
        Assert.Equal(6, g.Bank.Visitor.Stock[5]);
        g.Bank.Visitor.Stock[0] -= 3;
        g.Save();
        var restored = Game(storage);
        Assert.Equal(g.Bank.Visitor.ForSale, restored.Bank.Visitor!.ForSale);
        Assert.Equal(173, restored.Bank.Visitor.Stock[0]);
        BalanceLog? log = null;
        restored.RecordBalance = l => log = l;
        restored.StartRound(10, false, "calm");
        restored.ReturnEarly();
        Assert.Equal(3, log!.OreTradedIn[0]);
        Assert.Contains(Enumerable.Range(1, 1000), s => TraderVisit.Roll(s) == null && TraderVisit.Roll(s, 99)?.Name == "Rivet");
    }

    [Fact]
    public void ProspectorBringsNonIronToTheHoldAndDronesDepositIronDirectly()
    {
        var game = Game();
        game.Upgrades[HoldMapLayout.Fittings] = game.Upgrades["holdHangar"] = 1;
        game.ApplyConfig(game.Config);
        Assert.True(game.Bank.Modules.RestoreFitted(Modules.Hold, new ModuleRoll("prospector", ModuleRarity.Epic, 69)));
        Assert.True(game.Bank.Modules.RestoreFitted(Modules.Hold, "drones"));
        Home(game);
        Assert.Contains(game.Asteroids, a => a.Type.ResourceIndex > 0);
        Assert.DoesNotContain(game.Asteroids, a => a.Type.Comet);
        game.Ship.Velocity = Vector2.Zero;
        game.Pickups.Add(new Pickup { Kind = PickupKind.Ore, Resource = 0, Position = game.Wrap(game.Ship.Position + new Vector2(70, 0)),
            Value = 3, Life = 4 });
        for (int i = 0; i < 60; i++)
            game.Step(default, Dt);
        Assert.Equal(3, game.Bank.Amounts[0]);
    }

    [Fact]
    public void EachSourceRollsValuesAndHigherTiersAlwaysBeatLowerOnes()
    {
        var rolls = new HashSet<ModuleRoll>();
        for (int seed = 1; seed <= 20000; seed++)
        {
            if (TraderVisit.Roll(seed)?.ForSale is { } offer)
                rolls.Add(offer);
            for (int stage = 0; stage < 3; stage++)
                if (Modules.Drop(seed, stage) is { } item)
                    rolls.Add(item);
        }
        foreach (var def in Modules.All)
        {
            var tiers = rolls.Where(m => m.Id == def.Id).GroupBy(m => m.Rarity).OrderBy(t => t.Key).ToArray();
            Assert.Equal(def.Rarity == ModuleRarity.Legendary ? 1 : 4, tiers.Length);
            int prev = 0;
            foreach (var tier in tiers)
            {
                var (min, max) = def.Range(tier.Key);
                Assert.True(min > prev);
                Assert.True(tier.Count() >= 2);
                Assert.All(tier, m => Assert.InRange(m.Amount, min, max));
                prev = max;
            }
        }
    }

    [Fact]
    public void StacksConsumeSlotsAndUniqueModulesCannotBeDuplicated()
    {
        var storage = Inventory(new { bulkhead = 3, relay = 2, locker = 2 }, new { });
        var g = Game(storage);
        Home(g);
        OpenModules(g);
        var hp = g.Stats.Hull;
        void Fit(string id)
        {
            if (g.HoldModules != Modules.Find(id)!.ForHold)
                Tap(g, g.ModuleLayout.SwitchRack);
            int index = Enumerable.Range(0, g.ModuleCount).First(i => g.ModuleSpare(i).Id == id);
            Tap(g, g.ModuleLayout.Cell(index));
            Tap(g, g.ModuleLayout.Action);
        }
        Fit("bulkhead");
        Fit("bulkhead");
        Fit("bulkhead"); // no free ship slot
        Assert.Equal(hp + 40, g.Stats.Hull);
        Assert.Equal(2, g.Bank.Modules.Used("pocket"));
        Assert.Equal(1, g.Bank.Modules.Spare("bulkhead"));
        Fit("relay");
        Fit("relay"); // unique even with two free slots
        Assert.Equal(1, g.Bank.Modules.Installed(Modules.Hold, "relay"));
        Fit("locker");
        Fit("locker");
        Assert.Equal(1299, g.Stats.BaseCapacity);
        Assert.Equal(4, g.Bank.Modules.Used(Modules.Hold));
        var fresh = Game(storage);
        Assert.Equal(1, fresh.Bank.Modules.Spare("relay"));
        Assert.Equal(2, fresh.Bank.Modules.Installed(Modules.Hold, "locker"));
        Assert.Equal(4, Modules.ShipSlots("hauler"));
        Assert.Equal(3, Modules.ShipSlots("turret"));
        fresh.Bank.Clear();
        Assert.Null(fresh.Bank.Visitor);
        Assert.Equal(0, fresh.Bank.Modules.Used(Modules.Hold));
        Assert.Equal(0, fresh.Bank.Modules.Spare("relay"));
    }

    [Theory]
    [InlineData(RoundOutcome.Died)]
    [InlineData(RoundOutcome.ReturnedEarly)]
    [InlineData(RoundOutcome.Survived)]
    public void BossSalvageIsCargoUntilSafeReturnEvenAfterResume(RoundOutcome outcome)
    {
        var storage = Inventory(new { bulkhead = 1 }, new { pocket = new[] { "bulkhead" }, hold = new[] { "locker" },
            hauler = new[] { "vanes" } });
        var g = Game(storage);
        g.RoundStartTime = g.Config.Boss.SpawnTime - 0.001f;
        int seed = Enumerable.Range(1, 1000).First(s => Modules.Drop(s, 0)?.Id == "shell");
        g.StartRound(seed, false, "calm");
        g.Step(default, Dt);
        Assert.NotNull(g.Boss);
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        typeof(PocketSpaceGame).GetMethod("BreakCore", flags)!.Invoke(g, [g.Boss]);
        var drop = Assert.Single(g.ModuleCargo);
        Assert.Equal("shell", drop.Id);
        Assert.Equal(Modules.Drop(seed, 0), drop);
        Assert.Equal(0, g.Bank.Modules.Spare("shell"));
        var fresh = Game(storage);
        Assert.True(fresh.RestoreRun(g.CaptureRun()));
        Assert.Equal(drop, Assert.Single(fresh.ModuleCargo));
        fresh.Resume();
        typeof(PocketSpaceGame).GetMethod("EndRound", flags)!.Invoke(fresh, [outcome]);
        var loaded = Game(storage);
        int kept = outcome == RoundOutcome.Died ? 0 : 1;
        Assert.Equal(kept, loaded.Bank.Modules.Spare("shell"));
        Assert.Equal(kept == 1, loaded.Bank.Modules.Spares.Contains(drop));
        Assert.Equal(kept, loaded.Bank.Modules.Installed("pocket", "bulkhead"));
        Assert.Equal(1, loaded.Bank.Modules.Spare("bulkhead"));
        Assert.Equal(1, loaded.Bank.Modules.Installed("hauler", "vanes"));
        Assert.Equal(1, loaded.Bank.Modules.Installed(Modules.Hold, "locker"));
        Assert.Empty(fresh.ModuleCargo);
    }

    [Fact]
    public void BeaconSummonsOneExtraArmedEliteAndCanResume()
    {
        var storage = Inventory(new { }, new { pocket = new[] { Modules.Beacon } });
        var g = Game(storage);
        g.RoundStartTime = 209.999f;
        g.StartRound(11, false, "calm");
        Assert.Equal(1.4f, g.Stats.RareWeight, 3);
        g.Step(default, Dt);
        Assert.True(Assert.Single(g.Asteroids, a => a.Elite != null).Elite!.Armed);
        var fresh = Game(storage);
        Assert.True(fresh.RestoreRun(g.CaptureRun()));
        fresh.Resume();
        fresh.Step(default, Dt);
        Assert.Single(fresh.Asteroids, a => a.Elite != null);
        var normal = Game();
        normal.RoundStartTime = 209.999f;
        normal.StartRound(11, false, "calm");
        normal.Step(default, Dt);
        Assert.DoesNotContain(normal.Asteroids, a => a.Elite != null);
    }

    [Fact]
    public void BeaconKillRerollsAnEmptyDropAfterResume()
    {
        var storage = Inventory(new { }, new { pocket = new[] { Modules.Beacon } });
        var g = Game(storage);
        g.RoundStartTime = g.Config.Boss.SpawnTime - 0.001f;
        int seed = Enumerable.Range(1, 1000).First(s => Modules.Drop(s, 0) == null && Modules.Drop(s, 0, true) != null);
        g.StartRound(seed, false, "calm");
        g.Step(default, Dt);
        var resumed = Game(storage);
        Assert.True(resumed.RestoreRun(g.CaptureRun()));
        resumed.Resume();
        var elite = Assert.Single(resumed.Asteroids, a => a.Elite?.BeaconStage == 0);
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        typeof(PocketSpaceGame).GetMethod("DamageAsteroid", flags, [typeof(Asteroid), typeof(float), typeof(Vector2),
            typeof(Vector2), typeof(string)])!.Invoke(resumed, [elite, 1000f, Vector2.Zero, elite.Position, "test"]);
        Assert.Equal(1, resumed.ElitesDefeated);
        var second = Game(storage);
        Assert.True(second.RestoreRun(resumed.CaptureRun()));
        second.Resume();
        Assert.NotNull(second.Boss);
        typeof(PocketSpaceGame).GetMethod("BreakCore", flags)!.Invoke(second, [second.Boss]);
        Assert.Equal(Modules.Drop(seed, 0, true), Assert.Single(second.ModuleCargo));
    }

    [Fact]
    public void ExclusiveBossPoolsAndScarceLegendaryStock()
    {
        var names = new HashSet<string?>();
        var drops = new HashSet<string>();
        int forge = 0, crown = 0;
        for (int seed = 1; seed <= 20000; seed++)
        {
            var visit = TraderVisit.Roll(seed);
            names.Add(visit?.Name);
            if (visit?.ForSale is { } m)
            {
                Assert.Equal(visit.Name, m.Source);
                if (m.Rarity == ModuleRarity.Legendary)
                {
                    forge++;
                    Assert.Equal(10000, visit.Price(new int[6], true));
                }
            }
            for (int stage = 0; stage < 3; stage++)
            {
                var direct = Modules.Drop(seed, stage);
                var boosted = Modules.Drop(seed, stage, true);
                if (direct != null || boosted?.Rarity == ModuleRarity.Legendary)
                    Assert.Equal(direct, boosted);
                if (direct is not { } reward)
                    continue;
                drops.Add(reward.Id);
                Assert.Equal(stage switch { 0 => "Motherlode", 1 => "Splitjaw", _ => "The Crown" }, reward.Source);
                if (reward.Rarity == ModuleRarity.Legendary)
                    crown++;
            }
        }
        Assert.True(names.SetEquals([null, "Rivet", "Kite", "Vesper"]));
        Assert.True(drops.SetEquals(["shell", "vein", "focus", "plating", "drones",
            "jaw", "relay", "rapid", "bore", "supply", "escape", "diadem", "court", "evasion", "trade", "prospector",
            "box", "glass", "broadside", "kinetic", "gravity", "stand", "salvage", "horizon"]));
        Assert.InRange(forge, 1, 20);
        Assert.InRange(crown, 50, 150);
    }
}
