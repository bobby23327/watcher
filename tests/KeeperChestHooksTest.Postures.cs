using Godot;
using System;
using System.Threading.Tasks;

public partial class KeeperChestHooksTest
{
    private bool CapturePostures => Array.IndexOf(OS.GetCmdlineUserArgs(), "--capture") >= 0;

    private Vector3 JointAngles(string bone)
    {
        var rig = Player.GetNode<Skeleton3D>("Keeper/Model/Skeleton3D");
        return rig.GetBonePoseRotation(rig.FindBone(bone)).GetEuler();
    }

    private async Task CheckCarryAndWalk()
    {
        var start = Player.GlobalPosition;
        float yaw = Player.VoyageYaw, pitch = Player.VoyagePitch;
        var left = Player.ToLocal(Hands.PalmTransform(Left).Origin);
        var right = Player.ToLocal(Hands.PalmTransform(Right).Origin);
        Require(left.Y > 1.30f && right.Y > 1.34f && Mathf.Abs(left.X) < .30f && right.X < .38f,
            $"Patrol carry missed its comfortable position: radio {left}, lantern {right}.");
        if (CapturePostures) await CaptureBody("carry", new(.83f,1.38f,-2.05f), new(0,1.0f,0));
        var inland = new Vector3(-42, 1.54f, 51.65f);
        Player.PlaceVoyager(inland, 0, 0, Vector3.Zero);
        await Frames(30);
        Input.ActionPress("survey_forward");
        try { await CheckStride(); }
        finally { Input.ActionRelease("survey_forward"); }
        Player.PlaceVoyager(start, yaw, pitch, Vector3.Zero);
        await Frames(24);
    }

    private async Task CheckStride()
    {
        float maxLamp = float.MinValue, minLamp = float.MaxValue;
        float maxRadio = float.MinValue, minRadio = float.MaxValue;
        await Frames(14);
        for (int i = 0; i < 42; i++)
        {
            float lamp = Player.ToLocal(Hands.PalmTransform(Right).Origin).Z;
            float radio = Player.ToLocal(Hands.PalmTransform(Left).Origin).Z;
            minLamp = Mathf.Min(lamp, minLamp); maxLamp = Mathf.Max(lamp, maxLamp);
            minRadio = Mathf.Min(radio, minRadio); maxRadio = Mathf.Max(radio, maxRadio);
            if (i == 20)
            {
                Require(Player.IsOnFloor() && Player.CurrentMovement == PatrolPlayer.Movement.Walking, "Walking study must be grounded.");
                if (CapturePostures) await CaptureBody("walk", new(1.80f,1.10f,-1.0f), new(0,.90f,0));
            }
            await Frames(1);
        }
        GD.Print($"Walking fore-aft travel: radio {(maxRadio-minRadio)*100:F1} cm, lantern {(maxLamp-minLamp)*100:F1} cm.");
        Require(maxLamp-minLamp > .075f && maxRadio-minRadio < (maxLamp-minLamp)*.7f, "Both tools swing as if weightless.");
    }

    private async Task CheckHelmGaze()
    {
        if (CapturePostures) await Capture("helm");
        foreach (int sign in new[] { -1, 1 })
        {
            string action = sign > 0 ? "patrol_look_right" : "patrol_look_left";
            Input.ActionPress(action);
            try { await Frames(78); }
            finally { Input.ActionRelease(action); }
            float yaw = Mathf.AngleDifference(Player.GlobalRotation.Y, Player.VoyageYaw);
            Require(Mathf.Abs(Mathf.Abs(yaw)-PatrolPlayer.HelmLookLimit) < .015f, $"Helm yaw escaped its stop: {yaw}.");
            var neck = JointAngles("Head").Y;
            Require(Mathf.Sign(neck) == Mathf.Sign(yaw) && Mathf.Abs(neck) < 1.24f && Mathf.Abs(neck) > .75f,
                $"Neck and torso do not share a seated look: {neck} for camera yaw {yaw}.");
        }
    }

    private async Task CaptureBody(string name, Vector3 from, Vector3 lookAt)
    {
        var portrait = new Camera3D { Fov = 48 };
        Game.AddChild(portrait);
        try
        {
            portrait.LookAtFromPosition(Player.ToGlobal(from), Player.ToGlobal(lookAt));
            portrait.MakeCurrent();
            await Capture(name);
        }
        finally { Player.Lens.MakeCurrent(); portrait.QueueFree(); }
    }
}
