using Godot;
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

public partial class KeeperEquipmentTest : WatchStartupTest
{
    protected override async Task RunTest()
    {
        await OpenFromStartup();
        try
        {
            var hands = Player.Hands;
            var radio = hands.GetEquipped(KeeperHand.Left);
            var lamp = hands.GetEquipped(KeeperHand.Right);
            Require(radio != null && lamp != null && radio != lamp, "Both default tools must be equipped.");
            CheckReplacement(hands, radio, lamp);
            var berth = Game.Voyage.Chart.HomeBerth;
            var feet = berth.Land + Vector3.Up * .07f;
            Player.PlaceVoyager(feet, berth.Yaw, 0, Vector3.Zero);
            if (OS.GetCmdlineUserArgs().Contains("--capture")) await Capture(feet);
            var seat = Game.Voyage.Boat.GetNode<Marker3D>("Deck/Seat");
            Player.TakeHelm(seat, seat.GlobalRotation.Y, 0);
            await Settle();
            Require(!radio.IsVisibleInTree() && !lamp.IsVisibleInTree(), "Piloting must free both hands.");
            Player.PlaceVoyager(feet, berth.Yaw, 0, Vector3.Zero);
            await Settle();
            Require(radio.IsVisibleInTree() && lamp.IsVisibleInTree(), "Dismount must restore the same tools.");
            CheckGrip(radio, "LeftGrip");
            CheckGrip(lamp, "RightGrip");
            GD.Print("Keeper hand slots, grip validation, replacement and helm handoff passed.");
        }
        finally { await ClosePatrol(); }
        Quit();
    }

    private static void CheckGrip(HandheldItem item, string marker)
    {
        var grip = item.GetNode<Marker3D>(marker).GlobalPosition;
        Require(grip.DistanceTo(item.GetParent<Node3D>().GlobalPosition) < .0001f, $"{item.Name} slid out of its grip.");
    }

    private static void CheckReplacement(KeeperHands hands, HandheldItem radio, HandheldItem lamp)
    {
        var spare = GD.Load<PackedScene>(radio.SceneFilePath).Instantiate<HandheldItem>();
        try
        {
            try
            {
                hands.Equip(KeeperHand.Right, spare);
                throw new InvalidOperationException("An incompatible grip was accepted.");
            }
            catch (ArgumentException) { }
            Require(hands.GetEquipped(KeeperHand.Right) == lamp, "Failed fit displaced the lantern.");
            Require(hands.Equip(KeeperHand.Left, spare) == radio && radio.GetParent() == null, "Replacement lost the item.");
            Require(hands.Unequip(KeeperHand.Left) == spare && hands.GetEquipped(KeeperHand.Left) == null, "Slot did not empty.");
            Require(hands.Equip(KeeperHand.Left, radio) == null, "An empty slot returned a displaced item.");
        }
        finally { spare.Free(); }
    }

    private async Task Settle()
    {
        for (int i = 0; i < 25; i++) await ToSignal(this, SignalName.PhysicsFrame);
    }

    private async Task Capture(Vector3 feet)
    {
        Root.HdrOutputRequested = false;
        Root.ContentScaleMode = Window.ContentScaleModeEnum.Viewport;
        Root.ContentScaleSize = new(1280,720);
        Root.Size = Root.ContentScaleSize;
        Root.Scaling3DScale = 1;
        Require(Station.SetWeatherPreset(WeatherPreset.SeaBreeze) == Error.Ok, "Cannot stage the harbour.");
        Require(Station.Clock.SetRateMultiplier(0) == Error.Ok && Station.Clock.SetHour(15.5f) == Error.Ok, "Cannot set harbour light.");
        float yaw = Player.GlobalRotation.Y + Mathf.Pi;
        Player.PlaceVoyager(feet,yaw,0,Vector3.Zero);
        await SaveFrame("carry");
        Require(Station.Clock.SetHour(17.25f) == Error.Ok, "Cannot set dusk light.");
        await SaveFrame("dusk");
        Require(Station.Clock.SetHour(15.5f) == Error.Ok, "Cannot restore afternoon light.");
        Player.PlaceVoyager(feet,yaw,Mathf.DegToRad(-74),Vector3.Zero);
        await SaveFrame("boots");
        Player.PlaceVoyager(feet,yaw,0,Vector3.Zero);
        var portrait = new Camera3D { Fov = 48 };
        Game.AddChild(portrait);
        portrait.LookAtFromPosition(Player.ToGlobal(new(.81f,1.29f,-2.52f)),Player.ToGlobal(new(0,.91f,0)));
        portrait.MakeCurrent();
        await SaveFrame("keeper");
        Player.Lens.MakeCurrent();
        portrait.QueueFree();
        if (OS.GetCmdlineUserArgs().Contains("--motion")) await CaptureWalk(feet);
    }

    private async Task CaptureWalk(Vector3 feet)
    {
        var inland = new Vector3(-42, feet.Y, 45);
        var start = feet.Lerp(inland, .78f);
        var direction = start.DirectionTo(feet);
        Player.PlaceVoyager(start, Mathf.Atan2(-direction.X, -direction.Z), -.04f, Vector3.Zero);
        await Settle();
        Input.ActionPress("survey_forward");
        try
        {
            for (int frame = 0; frame < 40; frame++)
            {
                for (int tick = 0; tick < 3; tick++) await ToSignal(this, SignalName.PhysicsFrame);
                await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                WriteImage($"walk-{frame:D2}");
            }
        }
        finally { Input.ActionRelease("survey_forward"); }
    }

    private async Task SaveFrame(string name)
    {
        await Settle();
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        WriteImage(name);
    }

    private void WriteImage(string name)
    {
        var folder = ProjectSettings.GlobalizePath("res://.godot/keeper-review");
        Directory.CreateDirectory(folder);
        using var image = SdrReferenceCapture.Read(Root);
        Require(image.SavePng(Path.Combine(folder, name + ".png")) == Error.Ok, $"Could not capture {name}.");
    }
}
