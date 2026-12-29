using Godot;
using Unrendered.Core;

namespace Unrendered.Managers;

/// <summary>
/// Vitality: the player's body. Lost in fights, restored by salves and by resting at a camp. It never
/// changes over time.
/// </summary>
public partial class VitalityManager : Node
{
    public static VitalityManager Instance { get; private set; }

    public float Current { get; private set; } = GameConfig.VitalityMax;
    public float Max => GameConfig.VitalityMax;

    public bool IsEmpty => Current <= 0f;

    public override void _EnterTree() => Instance = this;

    public override void _ExitTree()
    {
        if (Instance == this) Instance = null;
    }

    /// <summary>Take a wound.</summary>
    public void Damage(float amount) => SetTo(Current - Mathf.Abs(amount));

    /// <summary>Treat a wound.</summary>
    public void Restore(float amount) => SetTo(Current + Mathf.Abs(amount));

    /// <summary>Signed change, for callers that already know which way it goes.</summary>
    public void Modify(float amount) => SetTo(Current + amount);

    public void SetTo(float value)
    {
        var next = Mathf.Clamp(value, 0f, Max);

        // No change, no event. This also stops a downed player's collapse from being announced twice.
        if (Mathf.IsEqualApprox(next, Current)) return;

        Current = next;
        EventBus.Instance?.EmitVitalityChanged(Current, Max);

        if (Current <= 0f) Deplete();
    }

    /// <summary>
    /// Called once, on the change to zero. The message goes out before the signal, because the respawn runs
    /// inside the signal.
    /// </summary>
    private void Deplete()
    {
        EventBus.Instance?.EmitNotify(
            "Your legs go out from under you, and the cold starts getting in.");
        EventBus.Instance?.EmitVitalityDepleted();
    }

    /// <summary>Restore a saved value without replaying the events behind it.</summary>
    public void Import(float value)
    {
        Current = Mathf.Clamp(value, 0f, Max);
        EventBus.Instance?.EmitVitalityChanged(Current, Max);
    }

    public void ResetAll() => SetTo(Max);
}
