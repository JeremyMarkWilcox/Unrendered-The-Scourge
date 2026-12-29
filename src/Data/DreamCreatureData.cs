using Godot;
using Unrendered.Core;

namespace Unrendered.Data;

/// <summary>
/// What a Dream creature does to the player on contact: how much Resolve it takes, how often, and whether
/// it ends the visit.
/// </summary>
[GlobalClass]
public partial class DreamCreatureData : Resource
{
    [ExportGroup("Identity")]
    [Export] public string Id { get; set; } = "";

    /// <summary>Display name for the log and debug readouts.</summary>
    [Export] public string DisplayName { get; set; } = "";

    /// <summary>Resolve taken per touch. Ignored when <see cref="Banishes"/> is set.</summary>
    [ExportGroup("What contact costs")]
    [Export(PropertyHint.Range, "0,100,1")]
    public int ResolveCost { get; set; } = 10;

    /// <summary>
    /// Seconds before this creature can drain Resolve again. Zero uses
    /// <see cref="GameConfig.CreatureTouchCooldownSeconds"/>.
    /// </summary>
    [Export(PropertyHint.Range, "0,10,0.25")]
    public float TouchCooldownSeconds { get; set; }

    /// <summary>Whether contact throws the player out of the pocket instead of costing Resolve.</summary>
    [Export] public bool Banishes { get; set; }

    /// <summary>
    /// Whether it only pursues while the player's light is on. True for minor creatures, which is what
    /// gives <see cref="DreamVerb.Suppress"/> a use.
    /// </summary>
    [ExportGroup("How it behaves")]
    [Export] public bool PursuesOnlyWhenLit { get; set; } = true;
}
