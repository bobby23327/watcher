using Godot;
using System;
using System.Linq;
using System.Threading.Tasks;

public partial class OffshoreFoamReplay
{
    private readonly record struct Decay(float environment_rate, int dispatches, float integrated_seconds,
        float start_concentration, float final_concentration, double decay_per_second);

    private async Task CheckDecayRates()
    {
        var field = ReadField();
        float peak = field.Film.Max();
        Require(peak > MeasurableFilm, "The decay control requires a measured wave-crest concentration.");
        using var image = Image.CreateEmpty(field.Side, field.Side, false, Image.Format.Rgbah);
        image.Fill(new Color(peak, 0f, 0f, 0f));
        using var pulse = ImageTexture.CreateFromImage(image);
        var slow = await DecayAt(1, field.Domain, pulse, peak);
        var fast = await DecayAt(4, field.Domain, pulse, peak);
        _sea.EnvironmentRate = 1;
        Require(slow.decay_per_second is > 0.65 and < 1.2 && Math.Abs(slow.decay_per_second - fast.decay_per_second) < 0.04,
            $"The pulse did not decay consistently at 1× and 4×: {slow}, {fast}.");
        WriteJson("decay", new { normal = slow, accelerated = fast });
        GD.Print($"Foam decay over two environment seconds at 1x / 4x: {slow} / {fast}.");
    }

    private async Task<Decay> DecayAt(int speed, Vector4 domain, Texture2D pulse, float peak)
    {
        _sea.RestoreVoyageWaveTime(ReferenceTime);
        _sea.EnvironmentRate = speed;
        var passes = _sea.GetNode("OffshoreFoam").GetChildren().OfType<SubViewport>()
            .ToDictionary(v => v.GetTexture().GetRid(), v => (ShaderMaterial)v.GetChild<ColorRect>(0).Material);
        int dispatches = 0;
        float seconds = 0;
        Rid last = default;
        for (int i = 0; i < 120 / speed; i++)
        {
            _sea._Process(Step);
            var published = _water.GetShaderParameter(HistoryUniform).As<Texture2D>();
            if (published != null && published.GetRid() != last)
            {
                last = published.GetRid();
                seconds += StopBirths(passes[last], dispatches++ == 0, pulse, domain);
            }
            await Draw();
        }
        var end = ReadField();
        float amount = end.Film[(end.Side / 2) * (end.Side + 1)];
        float maxSource = end.Source.Max();
        Require(dispatches > 0 && seconds > 1.8f && amount > 0f && maxSource == 0f,
            $"Invalid source-free decay: speed={speed}, dispatches={dispatches}, seconds={seconds:F5}, amount={amount:F6}, max source={maxSource:F6}.");
        return new(speed, dispatches, seconds, peak, amount, -Math.Log(amount / peak) / seconds);
    }

    private static float StopBirths(ShaderMaterial pass, bool first, Texture2D pulse, Vector4 domain)
    {
        pass.SetShaderParameter("anomaly", 1f); // Stop only new births inside the published transport pass.
        if (first)
        {
            pass.SetShaderParameter("previous_foam", pulse);
            pass.SetShaderParameter("previous_domain", domain);
        }
        return pass.GetShaderParameter("step_seconds").AsSingle();
    }
}
