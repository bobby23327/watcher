public partial class Survey : IslandVisit
{
    public override void _Ready()
    {
        base._Ready();
        Tour.SetActive(true);
    }
}
