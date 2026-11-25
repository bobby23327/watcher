public partial class Survey : IslandVisit
{
    public override void _Ready()
    {
        base._Ready();
        AttachSurvey(GetNode<SurveyControls>("SurveyModule"));
        Tour.SetActive(true);
    }
}
