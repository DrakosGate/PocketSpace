namespace PocketSpace.Game;

// Startup pre-warm (GDD 15 Phase 6b): the first hub entry and the first level-up used to hitch (40-75 ms on
// device) on first-use costs: the save serializer, card rolling, the hub / card / summary drawing paths and their
// type initialisers. A throwaway game runs every screen once at startup, so the real ones don't pay for it.
public sealed partial class PocketSpaceGame
{
    /// <summary>
    /// Runs a silent, unsaved game through the title, hub (Workshop, Settings, Stats), a countdown, a round with
    /// level-ups and every stage of their transition, hit-stop, the warp home and the summary, drawing each to a
    /// scratch canvas. Touches no shared state; returns the number of frames drawn.
    /// </summary>
    public static int Prewarm(GameConfig config, int width, int height)
    {
        var game = new PocketSpaceGame(config, seed: 4242) { Saves = new SaveSystem(new MemorySaveStorage()) };
        game.SetPlayfieldSize(width, height);
        game.LoadSave();
        var canvas = new Canvas(Math.Max(64, width), Math.Max(64, height));
        var frames = 0;
        const float dt = 1f / 60f;

        void Draw()
        {
            GameRenderer.Draw(game, canvas);
            GameRenderer.DrawFps(game, canvas);
            frames++;
        }

        void Run(int steps, InputState input, int drawEvery = 15)
        {
            for (var i = 0; i < steps; i++)
            {
                game.Step(input, dt);
                if (i % drawEvery == 0)
                    Draw();
            }
        }

        Draw(); // title
        game.EnterHome();
        game.Save();
        Draw();
        Run(30, new InputState { Thrust = 1f, Fire = true });
        game.DockAtHold();
        game.StepDocking(DockSeconds);
        Draw();
        game.EnterSection();
        Draw();
        game.ClosePanel();
        game.Pause();
        Draw();
        game.OpenPanel(HubPanel.Settings);
        Draw();
        game.OpenPanel(HubPanel.Stats);
        Draw();
        game.ClosePanel();
        game.Resume();

        // Into a wormhole: the departure warp, then the countdown and a round
        game.Interact(HubTarget.Wormhole, 0);
        Run((int)(config.Difficulty.Hub.DepartSeconds * 60f) + 2, default, 6);
        Run((int)(config.Difficulty.CountdownSeconds * 60f) + 2, default, 20);
        game.StartRound(seed: 4242, countdown: false);
        Run(90, new InputState { Thrust = 0.5f, Turn = 0.3f, Fire = true }, 10);

        // Level-ups: the intro, reveal, picks (chained hands), reroll and the outro, plus a spread of weapons
        for (var i = 0; i < 6; i++)
        {
            game.AddXp(game.XpToNext * (i % 3 == 0 ? 2 : 1));
            Run(50, default, 4);
            if (game.CanReroll)
                game.Reroll();
            Draw();
            while (game.LevelUpOpen)
                game.ChooseCard(i % 3);
            Run(20, new InputState { Fire = true }, 4);
        }
        game.HitStop(config.Juice.HitStop.Max);
        game.AddShake(1f);
        _ = game.ShakeOffset;
        Run(8, default, 2);
        if (game.Ship.Alive)
        {
            game.Ship.Invulnerable = 0f;
            game.KillShip();
            Run(10, default, 2);
        }

        // Warp home, summary and back to the hub (the arrival)
        game.EndRound(RoundOutcome.ReturnedEarly);
        Run((int)(config.Difficulty.WarpOutSeconds * 60f) + 2, default, 6);
        if (game.Phase != GamePhase.Summary)
            game.EnterSummary();
        Run(30, default, 6);
        game.EnterHome();
        Run(30, default, 6);
        game.EnterTitle();
        Draw();
        return frames;
    }
}

/// <summary>An in-memory save folder (pre-warm and tests): nothing touches the disk.</summary>
public sealed class MemorySaveStorage : ISaveStorage
{
    private readonly Dictionary<string, string> _files = new();

    public string Location => "(memory)";

    public string? Read(string name) => _files.GetValueOrDefault(name);

    public void WriteAtomic(string name, string text) => _files[name] = text;

    public void Copy(string from, string to)
    {
        if (_files.TryGetValue(from, out var text))
            _files[to] = text;
    }

    public bool Exists(string name) => _files.ContainsKey(name);

    public void Delete(string name) => _files.Remove(name);
}
