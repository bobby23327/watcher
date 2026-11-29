using Godot;
using System;
using System.Threading.Tasks;
using Watcher.Domain.Investigation;

public partial class StationRadioTest : AsyncSceneTest
{
    private const string CheckCue = "RADIO_STATION_07_RADIO_CHECK";
    private const int TestStoryMinute = 511;

    protected override async Task RunTest()
    {
        var (station, mix, receiver) = BuildStation();
        try
        {
            var journal = new InvestigationJournal();
            using var radio = new StationRadio(mix, journal, () => TestStoryMinute, () => "zh-CN");
            await CheckPauseAndCancel(radio, mix, receiver);
            await CheckRecord(radio, journal, receiver);
            GD.Print("The 04 receiver passed real playback, captions, power sag, replay and explicit discovery.");
            Quit();
        }
        finally
        {
            station.QueueFree();
        }
    }

    private async Task CheckPauseAndCancel(StationRadio radio, ImmersionAudio mix, Node3D receiver)
    {
        Require(!radio.TryListen(receiver.GetParent<Node3D>()), "A different object began the transmission.");
        Require(radio.TryListen(receiver), "The 04 receiver did not start.");
        Require(!radio.TryRecord(receiver), "The fact was available before the audio completed.");
        await WaitFor(radio, () => radio.Caption?.TranslationKey == CheckCue);
        var speech = mix.GetNode<AudioStreamPlayer3D>("StationRadioOutput/Speech");
        var carrier = mix.GetNode<AudioStreamPlayer3D>("StationRadioOutput/Carrier");
        Require(speech.Bus == mix.RadioBus && carrier.Bus == mix.RadioBus && mix.StationReceptionActive,
            "The fixed receiver missed the station dialogue mix.");
        radio.SetPaused(true);
        var position = speech.GetPlaybackPosition();
        await ToSignal(CreateTimer(0.36), SceneTreeTimer.SignalName.Timeout);
        radio.Update();
        Require(!mix.StationReceptionActive && speech.StreamPaused && carrier.StreamPaused &&
            Math.Abs(position - speech.GetPlaybackPosition()) < 0.10f && radio.Caption?.TranslationKey == CheckCue,
            "The receiver speech, static, caption or ambience ducking ignored a pause.");
        radio.SetPaused(false);
        radio.CancelListening();
        Require(!mix.StationReceptionActive && !radio.IsListening && radio.Caption == null &&
            !radio.ReadyToRecord && !radio.TryRecord(receiver), "A cancelled call remained active or could be recorded.");
    }

    private async Task CheckRecord(StationRadio radio, InvestigationJournal journal, Node3D receiver)
    {
        int discoveries = 0;
        journal.FactDiscovered += _ => discoveries++;
        Require(radio.TryListen(receiver), "The receiver could not replay a cancelled call.");
        float cleanSignal = radio.SignalStrength;
        radio.SetPowerSag(1f);
        Require(radio.SignalStrength < cleanSignal, "Power sag did not move the signal needle.");
        await WaitFor(radio, () => radio.Caption?.TranslationKey == CheckCue);
        Require(!radio.ReadyToRecord && !radio.TryRecord(receiver), "A translated cue granted discovery before playback completed.");
        await WaitFor(radio, () => radio.ReadyToRecord);
        Require(journal.Facts.IsEmpty && discoveries == 0, "Completing a call silently recorded the fact.");
        Require(!radio.TryRecord(receiver.GetParent<Node3D>()), "A different object recorded the call sign.");
        Require(radio.TryRecord(receiver) && !radio.TryRecord(receiver) && discoveries == 1,
            "The explicit recording action did not publish exactly one discovery.");
        var fact = journal.Facts[0];
        Require(fact.Id == InvestigationJournal.StationSevenCallSignId &&
            fact.Source == InvestigationJournal.WatchReceiverSource && fact.StoryMinuteOfDay == TestStoryMinute,
            "The journal fact did not preserve the call, receiver or story minute.");
        Require(radio.TryListen(receiver), "The recorded call could not be replayed.");
        radio.CancelListening();
    }

    private async Task WaitFor(StationRadio radio, Func<bool> condition)
    {
        ulong deadline = Time.GetTicksMsec() + 9000;
        while (!condition())
        {
            Require(Time.GetTicksMsec() < deadline, "The receiver did not reach the expected playback cue.");
            await ToSignal(CreateTimer(0.02), SceneTreeTimer.SignalName.Timeout);
            radio.Update();
        }
    }

    private (Node3D Station, ImmersionAudio Mix, Node3D Receiver) BuildStation()
    {
        var station = new Node3D { Name = "TestStation" };
        var receiver = station;
        foreach (var component in StationRadio.ReceiverPath.Split('/'))
        {
            var profile = new Node3D { Name = component };
            receiver.AddChild(profile);
            receiver = profile;
        }
        var soundscape = new Node3D { Name = "Soundscape" };
        var mix = new ImmersionAudio { Name = "Immersion" };
        foreach (var name in new[] { "WaterBed", "Plunge", "Surface" })
            mix.AddChild(new AudioStreamPlayer { Name = name });
        soundscape.AddChild(mix);
        station.AddChild(soundscape);
        station.AddChild(new Camera3D { Current = true, Position = new(0f, 0f, 1f) });
        Root.AddChild(station);
        return (station, mix, receiver);
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
