using System.Numerics;

namespace PocketSpace.Game.Tests;

[Collection(nameof(TextSizeCollection))]
public sealed class HoldMapTests
{
    private const float Dt = 1f / 60;

    private static PocketSpaceGame Home()
    {
        var config = GameConfig.LoadDirectory(Path.Combine(AppContext.BaseDirectory, "data"));
        var game = new PocketSpaceGame(config, 6) { ControlsHintEnabled = false };
        for (int i = 0; i < 60 && game.Phase == GamePhase.Title; i++)
            Press(game, new() { Fire = true });
        Assert.Equal(GamePhase.Home, game.Phase);
        return game;
    }

    private static void Press(PocketSpaceGame game, InputState input)
    {
        game.Step(input, Dt);
        game.Step(default, Dt);
    }

    internal static void Dock(PocketSpaceGame game)
    {
        game.Ship.Position = game.BasePosition;
        game.Ship.Velocity = Vector2.Zero;
        HubTests.Interact(game);
        Assert.False(game.Docking);
        Assert.True(game.HoldMapOpen);
    }

    private static Vector2 Center(UiRect r) => new(r.X + r.W / 2, r.Y + r.H / 2);
    private static void Tap(PocketSpaceGame game, UiRect r) => Press(game, new() { Tap = true, TapPosition = Center(r) });
    private static void TapSection(PocketSpaceGame game, string id) => Tap(game, game.HoldMap.Section(id));

    internal static void OpenSection(PocketSpaceGame game, string id)
    {
        TapSection(game, id);
        Assert.True(game.HoldMapOpen);
        Assert.Equal(id, game.HoldSelection);
        TapSection(game, id);
        Assert.False(game.HoldMapOpen);
    }

    [Fact]
    public void DockPromptLeavesTheApproachVisible()
    {
        var g = Home();
        g.Ship.Position = g.BasePosition + new Vector2(0, 16);
        g.Step(new() { Interact = true }, Dt);
        Assert.True(g.Docking);
        var r = g.WarpPrompt;
        Assert.True(r.W > 0);
        var centre = g.MothershipPosition.Y;
        float extent = HubLayout.HullExtent(g.Layout.Hull).Y;
        Assert.True(r.Y + r.H <= centre - extent || r.Y >= centre + extent);
    }

    [Fact]
    public void ReleasingWarpMidApproachCancelsDocking()
    {
        var g = Home();
        g.Ship.Position = g.BasePosition + new Vector2(0, 22);
        g.Ship.Velocity = Vector2.Zero;
        var start = g.Ship.Position;
        for (int i = 0; i < 15; i++)
            g.Step(new() { Interact = true }, Dt);
        Assert.True(g.Docking);
        Assert.NotEqual(start, g.Ship.Position);
        g.Step(default, Dt);
        Assert.False(g.Docking);
        Assert.False(g.WorkshopOpen);
        Assert.True(g.FlightControls);
    }

    [Fact]
    public void TappingUndockCannotLeaveTheMap()
    {
        var g = Home();
        Dock(g);
        Tap(g, g.HoldMap.Exit);
        Assert.True(g.HoldMapOpen);
        Assert.False(g.Launching);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void WarpButtonAndBothDockPromptsKeepTheSameFingerThroughTheApproach(bool prompt, bool split)
    {
        var g = Home();
        g.ActiveDevice = InputDevice.Touch;
        if (split)
            g.SetSplitScreen((310, 270));
        g.Step(new() { Brake = true }, Dt);
        g.Ship.Position = g.BasePosition + new Vector2(0, 16);
        g.Ship.Velocity = Vector2.Zero;
        var touch = new TouchInput { SplitUi = split, WarpPrompt = g.WarpPrompt, SecondWarpPrompt = g.SecondWarpPrompt };
        Assert.True(touch.WarpPrompt.W > 0);
        if (split)
            touch.UiFingerDown(1, Center(touch.SecondWarpPrompt));
        else
            touch.FingerDown(1, Center(prompt ? touch.WarpPrompt : g.InteractButton), g.Width, g.InteractButton);
        for (int i = 0; i < 80; i++)
        {
            touch.Flight = g.FlightControls;
            g.Step(touch.Read(), Dt);
            touch.ConsumeTap();
            if (i == 15)
                Assert.True(g.Docking);
        }
        Assert.True(g.HoldMapOpen);
        Assert.False(g.Launching);
    }

    [Fact]
    public void LaunchPromptChargesWarpButTheSeedButtonStaysSeparate()
    {
        var g = Home();
        g.ActiveDevice = InputDevice.Touch;
        g.Ship.Position = g.WormholePositions[0];
        g.Ship.Velocity = Vector2.Zero;
        var touch = new TouchInput { WarpPrompt = g.WarpPrompt };
        Assert.False(g.WarpPrompt.Contains(Center(g.SeedButton(0))));
        touch.FingerDown(1, Center(g.WarpPrompt), g.Width, g.InteractButton);
        for (int i = 0; i < 31; i++)
        {
            g.Step(touch.Read(), Dt);
            touch.ConsumeTap();
        }
        Assert.True(g.Departing);
    }

    [Fact]
    public void PauseWarpPromptResumesAndChargesOnlyInLivePlay()
    {
        var g = Home();
        g.ActiveDevice = InputDevice.Touch;
        g.StartRound(15, false, "calm");
        g.Pause();
        var touch = new TouchInput { Flight = false, WarpPrompt = g.WarpPrompt };
        touch.FingerDown(1, Center(g.WarpPrompt), g.Width, null);
        for (int i = 0; i < 20; i++)
        {
            touch.Flight = g.FlightControls;
            g.Step(touch.Read(), Dt);
            touch.ConsumeTap();
        }
        Assert.False(g.Paused);
        Assert.True(g.FleeCharging);
        touch.FingerUp(1);
        g.Step(touch.Read(), Dt);
        Assert.False(g.FleeCharging);
    }

    [Fact]
    public void LockedCalloutsAreIndependentOfAvailableOre()
    {
        var g = Home();
        Dock(g);
        var before = new Canvas(g.Width, g.Height);
        var after = new Canvas(g.Width, g.Height);
        GameRenderer.Draw(g, before);
        Array.Fill(g.Bank.Amounts, 999);
        GameRenderer.Draw(g, after);
        foreach (var def in g.Config.Hold.Upgrades)
        {
            var box = g.HoldMap.Section(def.Id);
            for (int y = box.Y; y < box.Y + box.H; y++)
            {
                var offset = y * g.Width + box.X;
                Assert.True(before.Pixels.AsSpan(offset, box.W).SequenceEqual(after.Pixels.AsSpan(offset, box.W)), def.Id);
            }
        }
    }

    [Fact]
    public void TouchNeedsTwoTapsEvenOnTheDefaultOrReturningSection()
    {
        var g = Home();
        g.ActiveDevice = InputDevice.Touch;
        Dock(g);
        var touch = new TouchInput { SplitUi = true };
        void Touch(Vector2 point)
        {
            touch.UiFingerDown(1, point);
            g.Step(touch.Read(), Dt);
            touch.UiFingerUp(1);
            g.Step(touch.Read(), Dt);
            touch.ConsumeTap();
            g.Step(default, Dt);
        }

        var ships = Center(g.HoldMap.Section(HoldMapLayout.Ships));
        var modules = Center(g.HoldMap.Section(HoldMapLayout.Fittings));
        Touch(ships);
        Assert.True(g.HoldMapOpen);
        Assert.Equal(HoldMapLayout.Ships, g.HoldSelection);
        Touch(modules);
        Assert.True(g.HoldMapOpen);
        Assert.Equal(HoldMapLayout.Fittings, g.HoldSelection);
        Touch(ships);
        Assert.True(g.HoldMapOpen);
        Touch(ships);
        Assert.Equal(WorkshopPage.Upgrades, g.WorkshopPageShown);
        Touch(Center(g.WorkshopLayout.Close));
        Assert.True(g.HoldMapOpen);
        Touch(ships);
        Assert.True(g.HoldMapOpen);
        Touch(Center(g.HoldMap.Action));
        Assert.Equal(WorkshopPage.Upgrades, g.WorkshopPageShown);
    }

    [Fact]
    public void HullMarkerAndLabelShareASelectionButSwitchingDevicesClearsIt()
    {
        var g = Home();
        g.Upgrades["holdHangar"] = 1;
        g.ActiveDevice = InputDevice.Touch;
        Dock(g);
        Press(g, new() { Tap = true, TapPosition = g.MapHull.Hangar });
        Assert.True(g.HoldMapOpen);
        Assert.Equal("holdHangar", g.HoldSelection);
        g.ActiveDevice = InputDevice.Gamepad;
        g.ActiveDevice = InputDevice.Touch;
        TapSection(g, "holdHangar");
        Assert.True(g.HoldMapOpen);
        Press(g, new() { Tap = true, TapPosition = g.MapHull.Hangar });
        Assert.Equal(WorkshopPage.Fleet, g.WorkshopPageShown);
    }

    [Theory]
    [InlineData(286, 407)]
    [InlineData(310, 270)]
    public void BuildButtonShowsAllThreeOresAndFlagsShortages(int width, int height)
    {
        var g = Home();
        g.SetPlayfieldSize(width, height);
        Dock(g);
        TapSection(g, "holdHangar");
        var button = g.HoldMap.Action;
        var c = new Canvas(width, height);
        IEnumerable<uint> Pixels() => Enumerable.Range(button.Y, button.H)
            .SelectMany(y => c.Pixels.Skip(y * width + button.X).Take(button.W));
        GameRenderer.Draw(g, c);
        foreach (var ore in g.Config.Resources.Resources.Take(3))
            Assert.Contains(ore.ColorValue, Pixels());
        Assert.Contains(GameRenderer.WarningColor, Pixels());
        Array.Fill(g.Bank.Amounts, 999);
        GameRenderer.Draw(g, c);
        Assert.DoesNotContain(GameRenderer.WarningColor, Pixels());
        Assert.Equal(g.HoldMap.Y + g.HoldMap.H, g.HoldMap.Details.Y + g.HoldMap.Details.H);
    }

    [Fact]
    public void DockingAnimatesToBayAndBackUndocksFromTheExpandedHull()
    {
        var g = Home();
        var start = g.BasePosition + new Vector2(14, 20);
        g.Ship.Position = start;
        g.Ship.Velocity = Vector2.Zero;
        g.Step(new() { Interact = true }, Dt);
        Assert.True(g.Docking);
        Assert.False(g.HoldMapOpen);
        Assert.False(g.Launching);
        for (int i = 0; i < 15; i++)
            g.Step(new() { Interact = true }, Dt);
        Assert.NotEqual(start, g.Ship.Position);
        Assert.NotEqual(g.BasePosition, g.Ship.Position);
        for (int i = 0; i < 60; i++)
            g.Step(new() { Interact = true }, Dt);
        Assert.Equal(g.BasePosition, g.Ship.Position);
        Assert.True(g.HoldMapOpen);
        Assert.False(g.Docking);
        Array.Fill(g.Bank.Amounts, 999);
        Assert.Equal(PurchaseStatus.Ok, g.Buy(g.Config.Hold.Find("holdLab")!));
        var bay = g.BasePosition;
        g.Step(default, Dt);
        for (int i = 0; i < 34; i++)
            g.Step(new() { Pointer = true, PointerPosition = Center(g.HoldMap.Exit) }, Dt);
        Assert.True(g.Launching);
        Assert.True(g.FlightControls);
        Assert.InRange(Vector2.Distance(g.Ship.Position, bay), 0, 4);
        for (int i = 0; i < 18; i++)
            g.Step(default, Dt);
        Assert.True((g.Ship.Position.Y - bay.Y) * g.Layout.BayDir > 10);
        g.Step(new() { Turn = 1 }, Dt);
        Assert.False(g.Launching);
    }

    [Fact]
    public void EveryUnbuiltSectionStaysOnMapThenOpensOnlyAfterPurchaseAndRelease()
    {
        var g = Home();
        Dock(g);
        g.ActiveDevice = InputDevice.Touch;
        Assert.Equal("holdExchange", g.NextFacility!.Id);
        Assert.Null(g.WorkshopSelected);
        foreach (var def in g.Config.Hold.Upgrades)
        {
            Array.Fill(g.Bank.Amounts, 999);
            TapSection(g, def.Id);
            Assert.True(g.HoldMapOpen);
            Assert.Equal(def.Id, g.HoldSelection);
            Tap(g, g.HoldMap.Action);
            Assert.True(g.HoldMapOpen);
            Assert.Equal(0, g.Upgrades[def.Id]);

            var button = g.HoldMap.Action;
            var touch = new InputState { Pointer = true, PointerPosition = Center(button) };
            for (int i = 0; i < 100; i++)
                g.Step(touch, Dt);
            Tap(g, button);
            Assert.Equal(1, g.Upgrades[def.Id]);
            Assert.True(g.HoldMapOpen);
            Assert.NotEqual(def, g.NextFacility);
            for (int i = 0; i < def.BaseCost.Length; i++)
                Assert.Equal(999 - def.BaseCost[i], g.Bank.Amounts[i]);
            OpenSection(g, def.Id);
            switch (def.Id)
            {
                case HoldMapLayout.Fittings: Assert.Equal(HubPanel.Modules, g.Panel); break;
                case "holdHangar": Assert.Same(g.Config.Fleet, g.WorkshopTree); break;
                case "holdAcademy": Assert.Same(g.Config.Upgrades.Mastery, g.WorkshopTree); break;
                case "holdLivery": Assert.Same(g.CurrentShip.PaintTree, g.WorkshopTree); break;
                default:
                    Assert.Equal(HubPanel.Facility, g.Panel);
                    Assert.Equal(def.Id, g.FacilityId);
                    break;
            }
            GameRenderer.Draw(g, new Canvas(g.Width, g.Height));
            Tap(g, g.WorkshopOpen ? g.WorkshopLayout.Close : g.FacilityLayout.Close);
            Assert.True(g.HoldMapOpen);
            Assert.Equal(def.Id, g.HoldSelection);
            Assert.False(g.Docking);
        }
        Assert.Null(g.NextFacility);
    }

    [Fact]
    public void SuggestedBuildStaysStableAndCancelledHoldsDoNotTransfer()
    {
        var g = Home();
        Dock(g);
        var paint = g.Config.Hold.Find("holdLivery")!;
        paint.BaseCost.CopyTo(g.Bank.Amounts, 0);
        Assert.Equal("holdExchange", g.NextFacility!.Id);
        TapSection(g, paint.Id);
        Assert.Equal(paint.Id, g.HoldSelection);
        var press = new InputState { Pointer = true, PointerPosition = Center(g.HoldMap.Section(paint.Id)) };
        for (int i = 0; i < 30; i++)
            g.Step(press, Dt);
        Assert.True(g.BuyProgress > 0);
        g.Step(new() { Pointer = true, PointerPosition = Center(g.HoldMap.Section("holdHangar")) }, Dt);
        for (int i = 0; i < 60; i++)
            g.Step(press, Dt);
        Assert.Equal(0, g.BuyProgress);
        g.Step(default, Dt);
        for (int i = 0; i < 30; i++)
            g.Step(press, Dt);
        g.ActiveDevice = InputDevice.Touch;
        Assert.Equal(0, g.BuyProgress);
        Assert.Equal(0, g.Upgrades[paint.Id]);
    }

    [Fact]
    public void ADesktopClickCannotChargeTheControlUnderneathTheMap()
    {
        var g = Home();
        Dock(g);
        Array.Fill(g.Bank.Amounts, 999);
        var at = Center(g.HoldMap.Section(HoldMapLayout.Ships));
        g.Step(new() { Pointer = true, PointerPosition = at, Tap = true, TapPosition = at }, Dt);
        Assert.True(g.HoldMapOpen);
        g.Step(default, Dt);
        g.Step(new() { Pointer = true, PointerPosition = at, Tap = true, TapPosition = at }, Dt);
        Assert.Equal(WorkshopPage.Upgrades, g.WorkshopPageShown);
        var node = Center(g.WorkshopLayout.Node(0, 0));
        for (int i = 0; i < 90; i++)
            g.Step(new() { Pointer = true, PointerPosition = node }, Dt);
        Assert.Equal(0, g.BuyProgress);
        Assert.Empty(g.Upgrades.All);
    }

    [Fact]
    public void ControllerOpensFromMapOnlyAndHeldBackCannotSkipMap()
    {
        var g = Home();
        g.ActiveDevice = InputDevice.Gamepad;
        Dock(g);
        Press(g, new() { Turn = -1 });
        Assert.Equal("holdHangar", g.HoldSelection);
        for (int i = 0; i < 70; i++)
            g.Step(new() { Confirm = true }, Dt);
        Assert.True(g.HoldMapOpen);
        Assert.Equal(0, g.Upgrades["holdHangar"]);
        g.Step(default, Dt);
        Array.Fill(g.Bank.Amounts, 999);
        for (int i = 0; i < 85; i++)
            g.Step(new() { Confirm = true }, Dt);
        Assert.True(g.HoldMapOpen);
        Assert.Equal(1, g.Upgrades["holdHangar"]);
        g.Step(default, Dt);
        Press(g, new() { Confirm = true });
        Assert.Equal(WorkshopPage.Fleet, g.WorkshopPageShown);
        Press(g, new() { Vertical = -1 });
        Assert.False(g.WorkshopShipRow);
        Press(g, new() { Turn = 1 });
        Assert.Same(g.Config.Fleet, g.WorkshopTree);
        for (int i = 0; i < 20; i++)
            g.Step(new() { Back = true }, Dt);
        Assert.True(g.HoldMapOpen);
        g.Step(default, Dt);
        Press(g, new() { Vertical = -1 });
        Assert.Equal("holdAcademy", g.HoldSelection);
        for (int i = 0; i < 34; i++)
            g.Step(new() { Back = true }, Dt);
        Assert.True(g.Launching);
    }

    [Theory]
    [InlineData(270, 480)]
    [InlineData(286, 407)]
    [InlineData(360, 360)]
    [InlineData(480, 270)]
    [InlineData(600, 270)]
    public void LabelsStayInsideTheSafeAreaAndStillWhileTheHullGrows(int w, int h)
    {
        var g = Home();
        g.SetPlayfieldSize(w, h);
        g.Safe = new SafeInsets(8, 7, 8, 5);
        Dock(g);
        var map = g.HoldMap;
        var sections = g.Config.Hold.Upgrades.Select(d => d.Id).Append(HoldMapLayout.Ships);
        var controls = sections.Select(map.Section).Append(map.Action).Append(map.Exit).ToArray();
        for (int i = 0; i < controls.Length; i++)
        {
            var r = controls[i];
            Assert.InRange(r.X, g.UiSafe.Left, w - g.UiSafe.Right - r.W);
            Assert.InRange(r.Y, g.UiSafe.Top, h - g.UiSafe.Bottom - r.H);
            Assert.True(r.H >= 20 && r.W >= 36);
            foreach (var other in controls.Skip(i + 1))
                Assert.False(other.X < r.X + r.W && r.X < other.X + other.W && other.Y < r.Y + r.H && r.Y < other.Y + other.H);
        }
        Array.Fill(g.Bank.Amounts, 999);
        var canvas = new Canvas(w, h);
        foreach (var def in g.Config.Hold.Upgrades.Where(d => d.Row == 0))
        {
            var before = g.MapHull.Hull.X;
            Assert.Equal(PurchaseStatus.Ok, g.Buy(def));
            Assert.Equal(before, g.MapHull.Hull.X);
            for (int i = 0; i < 26; i++)
                g.Step(default, Dt);
            var expanded = g.MapHull.Hull.X;
            for (int i = 0; i < 160; i++)
                g.Step(default, Dt);
            Assert.True(g.MapHull.Hull.X > before);
            Assert.True(g.MapHull.Hull.X < expanded);
            Assert.Equal(map, g.HoldMap);
            GameRenderer.Draw(g, canvas);
        }
        g.SetSplitScreen((310, 270));
        Assert.True(g.HoldMapOpen);
        SecondScreenRenderer.Draw(g, new Canvas(310, 270));
        g.Upgrades[HoldMapLayout.Fittings] = 1;
        OpenSection(g, HoldMapLayout.Fittings);
        Assert.Equal(HubPanel.Modules, g.Panel);
        Tap(g, g.ModuleLayout.Close);
        Assert.True(g.HoldMapOpen);
    }
}
