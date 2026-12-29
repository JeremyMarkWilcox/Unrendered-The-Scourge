using Godot;
using Unrendered.Core;
using Unrendered.Managers;

namespace Unrendered.Dream;

/// <summary>
/// First-person walk and look for the Dream. Walking is slow, so that getting past a creature does not
/// depend on reflexes.
/// </summary>
public partial class DreamProbeWalker : CharacterBody3D
{
    [Export] public float WalkSpeed { get; set; } = 2.2f;

    /// <summary>Speed while Shift is held.</summary>
    [Export] public float SprintSpeed { get; set; } = 4.2f;

    [Export] public float Gravity { get; set; } = 14.0f;
    [Export] public float LookSensitivity { get; set; } = 0.0022f;

    /// <summary>Metres per second of rise while <see cref="DreamVerb.Float"/> is held.</summary>
    [Export] public float FloatRiseSpeed { get; set; } = 1.6f;

    /// <summary>How much walking speed is kept in the air while floating, 0 to 1.</summary>
    [Export(PropertyHint.Range, "0,1,0.05")]
    public float FloatDrift { get; set; } = 0.5f;

    /// <summary>Whether the rise is happening this frame.</summary>
    public bool Floating { get; private set; }

    private Camera3D _camera;
    private float _pitch;

    public override void _Ready() => _camera = GetNode<Camera3D>("%Camera");

    /// <summary>
    /// Applies a mouse delta. Yaw turns the body so that movement follows the view; pitch only moves the
    /// camera.
    /// </summary>
    public void Look(Vector2 relative)
    {
        RotateY(-relative.X * LookSensitivity);
        _pitch = Mathf.Clamp(_pitch - (relative.Y * LookSensitivity), -1.55f, 1.55f);
        _camera.Rotation = new Vector3(_pitch, 0.0f, 0.0f);
    }

    public override void _PhysicsProcess(double delta)
    {
        var wish = Transform.Basis * new Vector3(Axis(Key.D, Key.A), 0.0f, Axis(Key.S, Key.W));
        wish.Y = 0.0f;
        if (wish.LengthSquared() > 0.0f)
        {
            wish = wish.Normalized();
        }

        // IsHolding, not Holds: the key has to be down right now. Running out of Resolve ends the hold and
        // drops the player.
        Floating = DreamVerbs.IsHolding(DreamVerb.Float);

        var speed = Input.IsPhysicalKeyPressed(Key.Shift) ? SprintSpeed : WalkSpeed;
        if (Floating) speed *= Mathf.Clamp(FloatDrift, 0.0f, 1.0f);

        var velocity = Velocity;
        velocity.X = wish.X * speed;
        velocity.Z = wish.Z * speed;

        // Rise replaces gravity instead of fighting it, so the two values can be tuned separately.
        if (Floating) velocity.Y = FloatRiseSpeed;
        else velocity.Y = IsOnFloor() ? 0.0f : velocity.Y - (Gravity * (float)delta);

        Velocity = velocity;
        MoveAndSlide();
    }

    private static float Axis(Key positive, Key negative) =>
        (Input.IsPhysicalKeyPressed(positive) ? 1.0f : 0.0f)
        - (Input.IsPhysicalKeyPressed(negative) ? 1.0f : 0.0f);
}
