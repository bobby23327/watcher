using Godot;
using System;
using System.IO;
using System.Threading.Tasks;

public partial class KeeperDeviceControlsTest
{
    private void PanelKey(bool down)
    {
        using var key = new InputEventKey { PhysicalKeycode = Key.Space, Pressed = down };
        Root.PushInput(key, true);
    }

    private Vector2 HoverButton(HelmButton key)
    {
        var cap = Boat.Panel.GetNode<MeshInstance3D>($"{key}/Cap");
        var screen = Player.Lens.UnprojectPosition(cap.GetGlobalTransformInterpolated() * new Vector3(0,0,.010f));
        using var motion = new InputEventMouseMotion { Position = screen };
        Root.PushInput(motion, true);
        return screen;
    }

    private void ClickPanel(Vector2 screen)
    {
        foreach (bool down in new[] { true, false })
        {
            using var click = new InputEventMouseButton { ButtonIndex = MouseButton.Left, Position = screen, Pressed = down };
            Root.PushInput(click, true);
        }
    }

    private async Task CheckHelmPanel()
    {
        PanelKey(true);
        Require(Player.UsingHelmPanel && !Boat.Panel.Powered, "Space must open an unpowered dashboard.");
        Input.ActionPress("survey_forward");
        try { Require(Player.HelmDrive().Y == 0, "The panel must cut propulsion while W is held."); }
        finally { Input.ActionRelease("survey_forward"); }
        Input.ActionPress("survey_back");
        try { Require(Player.HelmDrive().Y == 0, "The panel must also cut reverse propulsion."); }
        finally { Input.ActionRelease("survey_back"); }
        await Ticks(24);
        await CheckPhysicalPress();
        ClickPanel(await InspectRow(HelmButton.Sounding, "测深"));
        await Ticks(72);
        var prompt = Game.Voyage.GetNode<CanvasLayer>("VoyagePrompts").GetChild<Label>(0);
        Require(prompt.Text.Contains("水深"), "The echo sounder must report depth on the helm display.");
        var callsign = Boat.BearingReceiver.GetNode<Label3D>("Callsign");
        string before = callsign.Text;
        ClickPanel(await InspectRow(HelmButton.Bearing, "切换测向"));
        await Ticks(72);
        Require(callsign.Text != before, "The bearing key must retune the actual receiver.");
        ClickPanel(HoverButton(HelmButton.Bearing));
        await Ticks(72);
        ClickPanel(HoverButton(HelmButton.Searchlight));
        PanelKey(false);
        await Ticks(54);
        Require(!Player.UsingHelmPanel && Boat.Panel.Powered, "Releasing Space must cancel a pending press.");
        CheckAnchor(KeeperHand.Right, Boat.GetNode<Node3D>("Deck/Throttle/Travel/Grip"));
    }

    private async Task<Vector2> InspectRow(HelmButton key, string action)
    {
        var screen = HoverButton(key);
        await Ticks(54);
        Require(Player.HelmPanelPrompt.Contains(action), $"Row {key} at {screen} yielded {Player.HelmPanelPrompt}.");
        if (Array.IndexOf(OS.GetCmdlineUserArgs(), "--capture-panel") >= 0)
        {
            Require(Input.MouseMode == Input.MouseModeEnum.Visible, "The panel must release the OS pointer.");
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            using var image = Root.GetTexture().GetImage();
            if (image.SavePng($"res://.godot/helm-panel-{key}.png") != Error.Ok)
                throw new IOException("Could not save the helm panel frame.");
            await ToSignal(this, SignalName.ProcessFrame);
        }
        return screen;
    }

    private async Task CheckPhysicalPress()
    {
        var screen = await InspectRow(HelmButton.Searchlight, "打开远光灯");
        var cap = Boat.Panel.GetNode<MeshInstance3D>("Searchlight/Cap");
        var rig = Player.GetNode<Skeleton3D>("Keeper/Model/Skeleton3D");
        int indexPad = rig.FindBone("Pad0R");
        float nearest = float.PositiveInfinity;
        void Measure()
        {
            var pad = rig.GetGlobalTransformInterpolated() * rig.GetBoneGlobalPose(indexPad).Origin;
            var face = cap.GetGlobalTransformInterpolated() * new Vector3(.022f,0,.010f);
            nearest = Mathf.Min(nearest, pad.DistanceTo(face));
        }
        rig.SkeletonUpdated += Measure;
        try { ClickPanel(screen); await Ticks(34); }
        finally { rig.SkeletonUpdated -= Measure; }
        GD.Print($"Helm panel index-to-key distance {1000*nearest:F1} mm.");
        Require(Boat.Panel.Powered && nearest < .016f && Player.HelmPanelPrompt.Contains("关闭远光灯"),
            "The physical fingertip must depress the key once and update its action.");
    }
}
