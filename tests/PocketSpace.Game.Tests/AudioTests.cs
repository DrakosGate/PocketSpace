using PocketSpace.Game.Audio;

namespace PocketSpace.Game.Tests;

public class AudioTests
{
    private static string DataDir => Path.Combine(AppContext.BaseDirectory, "data");

    [Fact]
    public void MusicJsonLoadsAndLoopsWithinNinetySeconds()
    {
        var config = GameConfig.LoadDirectory(DataDir);
        var music = new MusicPlayer(config.Music);
        Assert.InRange(music.LoopSeconds, 60, 90);
        Assert.Equal(440f, MusicPlayer.NoteFrequency("A4")!.Value, 2);
        Assert.Equal(MusicPlayer.NoteFrequency("C#4"), MusicPlayer.NoteFrequency("Db4"));
    }

    [Fact]
    public void MixerNeverClipsWithEveryVoiceAndMusic()
    {
        var config = GameConfig.LoadDirectory(DataDir);
        var engine = new AudioEngine(new AudioSettings { Master = 1f, Music = 1f, Sfx = 1f }, config.Music);
        engine.SetMusic(MusicMode.Round, 1f);
        engine.SetThrust(1f);
        var buffer = new float[9600];
        var peak = 0f;
        for (var block = 0; block < 20; block++)
        {
            foreach (var sfx in Enum.GetValues<Sfx>())
                engine.Play(sfx);
            engine.Render(buffer);
            peak = MathF.Max(peak, Wav.Peak(buffer));
        }
        Assert.InRange(peak, 0.1f, 0.999f);
        Assert.True(engine.Mixer.ActiveVoices <= Mixer.VoiceCount);
    }

    [Fact]
    public void InstanceCapReplacesTheOldestCopy()
    {
        var mixer = new Mixer();
        var data = new float[48000];
        for (var i = 0; i < 10; i++)
            mixer.Play(1, data, 1f, 0f, 1f, maxInstances: 3);
        Assert.Equal(3, mixer.ActiveVoices);
    }

    [Fact]
    public void AudioDoesNotChangeTheSimulation()
    {
        var config = GameConfig.LoadDirectory(DataDir);
        var silent = new PocketSpaceGame(config, 5);
        var loud = new PocketSpaceGame(config, 5) { Audio = new AudioEngine(config.Audio, config.Music) };
        foreach (var game in new[] { silent, loud })
        {
            game.StartRound(seed: 5, countdown: false);
            var input = new InputState { Fire = true, Thrust = 0.5f, Turn = 0.3f };
            for (var i = 0; i < 600; i++)
                game.Step(input, 1f / 60f);
        }
        Assert.Equal(silent.AsteroidsBroken, loud.AsteroidsBroken);
        Assert.Equal(silent.Ship.Position, loud.Ship.Position);
        Assert.Equal(silent.Asteroids.Count, loud.Asteroids.Count);
    }
}
