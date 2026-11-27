using Godot;

public partial class PatrolMenu : CanvasLayer
{
    private Main _patrol;

    public override void _Ready()
    {
        ProcessMode = ProcessModeEnum.Always;
        _patrol = GetParent<Main>();
    }

    public override void _Input(InputEvent input) => _patrol.RoutePatrolInput(input);
}
