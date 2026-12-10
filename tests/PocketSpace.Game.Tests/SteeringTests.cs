using System.Numerics;

namespace PocketSpace.Game.Tests;

/// <summary>Classic (default) vs Directional steering (ShipSteering) and the saved "CONTROLS" setting.</summary>
public class SteeringTests : IDisposable
{
    private const float Dt = 1 / 60f;
    private const float TurnSpeed = 4.71f; // ~270 deg/s
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "pocketspace-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dir))
            Directory.Delete(_dir, recursive: true);
    }

    private static GameConfig Config() => GameConfig.LoadDirectory(Path.Combine(AppContext.BaseDirectory, "data"));

    [Theory]
    [InlineData(1f, 0f)] // right
    [InlineData(0f, 1f)] // down (behind the ship)
    [InlineData(-0.7071f, -0.7071f)] // up-left diagonal
    [InlineData(-1f, 0.2f)]
    public void HeadingConvergesToTheInputDirection(float x, float y)
    {
        var input = new InputState { Move = new Vector2(x, y) };
        var angle = 0f; // facing up
        var target = MathF.Atan2(x, -y);
        for (var i = 0; i < 60; i++) // 1 s is more than any half turn takes
            angle += ShipSteering.Steer(ControlScheme.Directional, input, angle, TurnSpeed, Dt).Turn;
        Assert.Equal(0f, MathF.IEEERemainder(angle - target, MathF.Tau), 3);
        // Lined up: full thrust along the input
        Assert.Equal(1f, ShipSteering.Steer(ControlScheme.Directional, input, angle, TurnSpeed, Dt).Thrust, 2);
    }

    [Fact]
    public void TurnsTheShortWayAtTheClassicRate()
    {
        var classic = ShipSteering.Steer(ControlScheme.Classic, new InputState { Turn = -1f }, 0f, TurnSpeed, Dt).Turn;
        var directional = ShipSteering.Steer(ControlScheme.Directional, new InputState { Move = new Vector2(-1f, 0.1f) }, 0f, TurnSpeed, Dt).Turn;
        Assert.Equal(classic, directional, 5); // left-and-slightly-down from facing up: counter-clockwise, full rate
    }

    [Fact]
    public void NoThrustWhenFacingAwayFromTheInput()
    {
        // Facing up, asked to go down: turn, but no thrust until within 90 degrees
        var (turn, thrust) = ShipSteering.Steer(ControlScheme.Directional, new InputState { Move = new Vector2(0f, 1f) }, 0f, TurnSpeed, Dt);
        Assert.NotEqual(0f, turn);
        Assert.Equal(0f, thrust);
        // Facing right, asked to go up-right (45 degrees off): partial thrust
        var partial = ShipSteering.Steer(ControlScheme.Directional, new InputState { Move = new Vector2(0.7071f, -0.7071f) }, MathF.PI / 2f, 0f, Dt).Thrust;
        Assert.Equal(MathF.Cos(MathF.PI / 4f), partial, 3);
    }

    [Fact]
    public void NoInputMeansNoTurnAndNoThrust()
    {
        Assert.Equal((0f, 0f), ShipSteering.Steer(ControlScheme.Directional, default, 1f, TurnSpeed, Dt));
        Assert.Equal((0f, 0f), ShipSteering.Steer(ControlScheme.Directional, new InputState { Move = new Vector2(0.1f, 0f) }, 1f, TurnSpeed, Dt));
        // Directional ignores the classic axes
        Assert.Equal((0f, 0f), ShipSteering.Steer(ControlScheme.Directional, new InputState { Turn = 1f, Thrust = 1f }, 1f, TurnSpeed, Dt));
    }

    [Fact]
    public void TiltScalesThrust()
    {
        var half = ShipSteering.Steer(ControlScheme.Directional, new InputState { Move = new Vector2(0f, -0.575f) }, 0f, TurnSpeed, Dt).Thrust;
        Assert.Equal(0.5f, half, 2);
    }

    [Fact]
    public void ClassicPathIsUnchanged()
    {
        var input = new InputState { Turn = 0.5f, Thrust = 0.8f, Move = new Vector2(1f, 0f) };
        var (turn, thrust) = ShipSteering.Steer(ControlScheme.Classic, input, 2f, TurnSpeed, Dt);
        Assert.Equal(0.5f * TurnSpeed * Dt, turn, 6);
        Assert.Equal(0.8f, thrust);

        // And in the game: same angle and velocity as the original rotate + thrust code
        var game = new PocketSpaceGame(Config(), 1);
        game.Settings.Controls = ControlScheme.Classic;
        ToHub(game);
        var ship = game.Ship;
        var angle = ship.Angle;
        var velocity = ship.Velocity;
        game.Step(new InputState { Turn = 1f, Thrust = 1f }, Dt);
        angle += game.Stats.TurnSpeed * Dt;
        Assert.Equal(angle, ship.Angle, 5);
        var expected = (velocity + new Vector2(MathF.Sin(angle), -MathF.Cos(angle)) * game.Stats.Thrust * Dt) * MathF.Exp(-game.Config.Ship.Drag * Dt);
        Assert.Equal(expected.X, ship.Velocity.X, 3);
        Assert.Equal(expected.Y, ship.Velocity.Y, 3);
    }

    [Fact]
    public void DirectionalFliesTheShipInTheGame()
    {
        var game = new PocketSpaceGame(Config(), 1);
        game.Settings.Controls = ControlScheme.Directional;
        ToHub(game);
        var start = game.Ship.Position;
        for (var i = 0; i < 90; i++)
            game.Step(new InputState { Move = new Vector2(1f, 0f) }, Dt);
        Assert.Equal(MathF.PI / 2f, MathF.IEEERemainder(game.Ship.Angle, MathF.Tau), 2);
        Assert.True(game.Ship.Velocity.X > 20f, $"v {game.Ship.Velocity} a {game.Ship.Angle}");
        Assert.True(MathF.Abs(game.Ship.Velocity.Y) < 0.1f * game.Ship.Velocity.X, $"v {game.Ship.Velocity}"); // a little lift from thrusting as it came round
        Assert.NotEqual(start, game.Ship.Position);
    }

    [Fact]
    public void ControlsSettingPersistsAndDefaultsToClassic()
    {
        var game = new PocketSpaceGame(Config(), 1) { Saves = new SaveSystem(new FileSaveStorage(_dir)) };
        game.LoadSave();
        Assert.Equal(ControlScheme.Classic, game.Controls);
        Assert.True(game.Save());
        Assert.DoesNotContain("controls", File.ReadAllText(Path.Combine(_dir, SaveSystem.FileName))); // unset until changed
        game.Settings.Controls = ControlScheme.Directional;
        Assert.True(game.Save());
        Assert.Contains("\"controls\": \"directional\"", File.ReadAllText(Path.Combine(_dir, SaveSystem.FileName)));

        var relaunched = new PocketSpaceGame(Config(), 1) { Saves = new SaveSystem(new FileSaveStorage(_dir)) };
        relaunched.LoadSave();
        Assert.Equal(ControlScheme.Directional, relaunched.Controls);
    }

    private static void ToHub(PocketSpaceGame game)
    {
        for (var i = 0; i < 30 && game.Phase == GamePhase.Title; i++)
        {
            game.Step(default, Dt);
            game.Step(new InputState { Fire = true }, Dt);
        }
        Assert.Equal(GamePhase.Home, game.Phase);
        for (var i = 0; i < 30; i++)
            game.Step(default, Dt); // past the arrival
        game.Ship.Velocity = Vector2.Zero;
    }

    [Fact]
    public void ThrustCurveSoftensSmallTiltsAndKeepsFullThrust()
    {
        Assert.Equal(0.25f, ShipSteering.ThrustResponse(0.5f, 2f), 3);
        Assert.Equal(1f, ShipSteering.ThrustResponse(1f, 2f), 3);
        Assert.Equal(0f, ShipSteering.ThrustResponse(0f, 2f), 3);
        Assert.Equal(0.5f, ShipSteering.ThrustResponse(0.5f, 1f), 3);
    }
}
