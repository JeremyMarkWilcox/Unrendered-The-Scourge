using Godot;
using Unrendered.Core;

namespace Unrendered.Data;

/// <summary>What a Dream pocket grants. All of them are entered the same way.</summary>
public enum PocketKind
{
    /// <summary>Teaches a craft family and grants a permanent point of Resolve.</summary>
    Knowledge = 0,

    /// <summary>One of the three behind the Snarl. Sets <c>Flags.KnotCut</c>.</summary>
    Knot = 1,

    /// <summary>
    /// Holds a boss's tether. Severs <see cref="PocketData.TargetEntityId"/>, which cannot be done from the
    /// Waking world.
    /// </summary>
    Boss = 2,
}

/// <summary>One Dream pocket: an id, what it grants, and the scene to walk around in.</summary>
[GlobalClass]
public partial class PocketData : Resource
{
    [ExportGroup("Identity")]
    [Export] public string Id { get; set; } = "";

    /// <summary>Shown where the room name goes while you are inside.</summary>
    [Export] public string DisplayName { get; set; } = "";

    [Export] public PocketKind Kind { get; set; } = PocketKind.Knowledge;

    /// <summary>
    /// Path to the pocket's scene: a <c>Control</c> whose child is a full-rect <c>SubViewportContainer</c>,
    /// like <c>scenes/dream/DreamProbe.tscn</c>.
    /// </summary>
    [ExportGroup("The scene")]
    [Export] public string ScenePath { get; set; } = "";

    /// <summary>Whether this pocket's 3D scene has been built yet.</summary>
    public bool HasScene => !string.IsNullOrEmpty(ScenePath);

    /// <summary>The blueprint taught here. <see cref="PocketKind.Knowledge"/> only.</summary>
    [ExportGroup("What it grants")]
    [Export] public string GrantsBlueprintId { get; set; } = "";

    /// <summary>Points of permanent Resolve. Only knowledge pockets grant any.</summary>
    [Export(PropertyHint.Range, "0,10,1")]
    public int GrantsMaxResolve { get; set; }

    /// <summary>Instance id of the body whose tether is cut here.</summary>
    [Export] public string TargetEntityId { get; set; } = "";

    /// <summary>The Dream verb pulling this anchor teaches. <see cref="PocketKind.Boss"/> only.</summary>
    [Export] public DreamVerb GrantsAbility { get; set; } = DreamVerb.None;
}
