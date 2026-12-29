using Godot;

namespace Unrendered.Dream;

/// <summary>
/// Makes a light flicker. Add it as a child of any <see cref="Light3D"/>. It only changes energy, because
/// the light's range belongs to the Dream verbs.
/// </summary>
public partial class DreamLightFlicker : Node
{
    /// <summary>How deep this light dips, as a fraction of its authored energy.</summary>
    [Export(PropertyHint.Range, "0,1")] public float Amount { get; set; } = 0.3f;

    /// <summary>Re-rolls per second for this light.</summary>
    [Export(PropertyHint.Range, "0,30")] public float Speed { get; set; } = 9.0f;

    /// <summary>Leave at 0 to derive a stable one from the node name.</summary>
    [Export] public int Seed { get; set; }

    /// <summary>Global multiplier on <see cref="Amount"/>.</summary>
    public float Scale { get; set; } = 1.0f;

    /// <summary>Global multiplier on <see cref="Speed"/>.</summary>
    public float SpeedScale { get; set; } = 1.0f;

    private Light3D _light;
    private float _baseEnergy;
    private float _time;

    public override void _Ready()
    {
        _light = GetParent<Light3D>();
        if (_light == null)
        {
            GD.PushError($"[flicker] {Name} is not a child of a Light3D; nothing to gutter.");
            SetProcess(false);
            return;
        }

        // Captured once, as the value every dip is measured from.
        _baseEnergy = _light.LightEnergy;

        if (Seed == 0)
        {
            Seed = StableSeed(Name);
        }
    }

    public override void _Process(double delta)
    {
        _time += (float)delta * Speed * SpeedScale;

        // Only ever dimmer than authored, never brighter.
        var amount = Mathf.Clamp(Amount * Scale, 0.0f, 1.0f);
        _light.LightEnergy = _baseEnergy * Mathf.Lerp(1.0f - amount, 1.0f, Noise(_time));
    }

    private float Noise(float t)
    {
        var whole = Mathf.FloorToInt(t);
        var fraction = t - whole;
        return Mathf.Lerp(Hash(whole), Hash(whole + 1), fraction * fraction * (3.0f - (2.0f * fraction)));
    }

    private float Hash(int step)
    {
        unchecked
        {
            var x = (uint)(step + Seed) * 2654435761u;
            x ^= x >> 15;
            x *= 2246822519u;
            x ^= x >> 13;
            return (x & 0xFFFFFFu) / (float)0xFFFFFF;
        }
    }

    /// <summary>
    /// A deterministic hash of the node name. <c>string.GetHashCode</c> is randomised per process, so
    /// captures would not be reproducible.
    /// </summary>
    private static int StableSeed(string name)
    {
        unchecked
        {
            var hash = 2166136261u;
            foreach (var c in name)
            {
                hash = (hash ^ c) * 16777619u;
            }

            return (int)(hash & 0x7FFFFFFFu);
        }
    }
}
