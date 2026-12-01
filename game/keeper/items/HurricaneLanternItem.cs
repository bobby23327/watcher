using Godot;

public partial class HurricaneLanternItem : HandheldItem
{
    private static readonly StringName WickLit = "wick_lit";
    private OmniLight3D _wick;
    private MeshInstance3D _glass;
    public bool Lit { get; private set; } = true;
    internal uint UseSerial { get; private set; }
    private bool _underwater;

    public override void _Ready()
    {
        _wick = GetNode<OmniLight3D>("Wick");
        _glass = GetNode<MeshInstance3D>("Model/Housing");
        PresentFlame();
    }

    protected override void OnUseChanged(bool pressed)
    {
        if (!pressed) return;
        UseSerial++;
        RestoreLit(!Lit);
    }

    protected override void OnImmersionChanged(bool immersed)
    {
        _underwater = immersed;
        if (_wick != null) PresentFlame();
    }

    internal void RestoreLit(bool lit)
    {
        Lit = lit;
        if (_wick != null) PresentFlame();
    }

    private void PresentFlame()
    {
        _wick.Visible = Lit && !_underwater;
        _glass.SetInstanceShaderParameter(WickLit, _wick.Visible);
    }
}
