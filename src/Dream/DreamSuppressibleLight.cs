using Godot;
using Unrendered.Core;
using Unrendered.Managers;

namespace Unrendered.Dream;

/// <summary>
/// The player's carried lamp. It goes dark while <see cref="DreamVerb.Suppress"/> is held and reaches
/// further while <see cref="DreamVerb.Flare"/> is held. Attach it to the player's <c>OmniLight3D</c>.
/// </summary>
[GlobalClass]
public partial class DreamSuppressibleLight : OmniLight3D
{
    /// <summary>How much light is left while hiding. 0 puts it out completely.</summary>
    [Export(PropertyHint.Range, "0,1,0.05")]
    public float SuppressedFraction { get; set; }

    /// <summary>Seconds for the lamp to go out or come back.</summary>
    [Export(PropertyHint.Range, "0.01,2,0.01")]
    public float FadeSeconds { get; set; } = 0.2f;

    /// <summary>
    /// How far the lamp reaches while <see cref="DreamVerb.Flare"/> is held, as a multiple of its radius.
    /// </summary>
    [Export(PropertyHint.Range, "1,8,0.25")]
    public float FlaredMultiple { get; set; } = 3.0f;

    private float _baseRange;
    private float _factor = 1.0f;

    /// <summary>How far through the fade it is: 1 fully lit, 0 fully out.</summary>
    public float Factor => _factor;

    /// <summary>The radius it returns to.</summary>
    public float BaseRange => _baseRange;

    public override void _Ready() => _baseRange = OmniRange;

    public override void _Process(double delta) => Tick(delta);

    /// <summary>One frame of fade.</summary>
    public void Tick(double delta)
    {
        // Suppress wins when both are held, because going dark is the safer result.
        var target = DreamVerbs.IsHolding(DreamVerb.Flare) ? Mathf.Max(FlaredMultiple, 1.0f) : 1.0f;
        if (DreamVerbs.IsHolding(DreamVerb.Suppress)) target = Mathf.Clamp(SuppressedFraction, 0.0f, 1.0f);

        // Fully lit and staying lit: leave the radius alone so that the tuner can change it, and remember
        // its current value.
        if (Mathf.IsEqualApprox(_factor, 1.0f) && Mathf.IsEqualApprox(target, 1.0f))
        {
            _baseRange = OmniRange;
            return;
        }

        var step = FadeSeconds <= 0.0f ? 1.0f : (float)delta / FadeSeconds;
        _factor = Mathf.MoveToward(_factor, target, step);
        OmniRange = _baseRange * _factor;
    }
}
