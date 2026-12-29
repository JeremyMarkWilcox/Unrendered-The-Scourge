using Godot;

namespace Unrendered.Data;

/// <summary>An instance of an <see cref="EntityData"/> standing in a specific room.</summary>
[GlobalClass]
public partial class EntityPlacement : Resource
{
    /// <summary>Unique across the whole game, e.g. "ch1.hunter_01".</summary>
    [Export] public string InstanceId { get; set; } = "";

    [Export] public EntityData Entity { get; set; }

    /// <summary>Anchor point in 1920x1080 Waking space.</summary>
    [Export] public Vector2 WakingPosition { get; set; } = new(960, 720);

    [Export] public float WakingScale { get; set; } = 1.0f;
}
