using Godot;

namespace Unrendered.Data;

/// <summary>
/// One screen. RoomView renders any of these, so adding a location means adding a <c>.tres</c> file and no
/// code.
/// </summary>
[GlobalClass]
public partial class RoomData : Resource
{
    [ExportGroup("Identity")]
    [Export] public string Id { get; set; } = "";
    [Export] public string DisplayName { get; set; } = "";

    /// <summary>Which chapter this screen belongs to: <c>ch1</c>, <c>ch2</c> or <c>ch3</c>.</summary>
    [Export] public string ChapterId { get; set; } = "";

    [ExportGroup("Backgrounds")]
    [Export] public Texture2D WakingBackground { get; set; }

    /// <summary>Shown instead once the screen is cleansed.</summary>
    [Export] public Texture2D WakingBackgroundPurified { get; set; }

    /// <summary>How heavy the fog is on this screen's placeholder backdrop, 0 to 1.</summary>
    [ExportGroup("Atmosphere")]
    [Export(PropertyHint.Range, "0,1,0.05")] public float BaseCorruption { get; set; } = 0.3f;

    /// <summary>Which procedural scene to draw while <see cref="WakingBackground"/> is unset.</summary>
    [Export] public Core.BackdropStyle PlaceholderStyle { get; set; } = Core.BackdropStyle.Wilderness;

    [ExportGroup("Contents")]
    [Export] public Godot.Collections.Array<HotspotData> Hotspots { get; set; } = new();
    [Export] public Godot.Collections.Array<EntityPlacement> Entities { get; set; } = new();

    /// <summary>
    /// Optional scene of hand-placed <c>Hotspot</c> nodes. Replaces the list above, for tight polygons over
    /// painted art.
    /// </summary>
    [ExportGroup("Advanced")]
    [Export] public PackedScene HotspotSceneOverride { get; set; }
}
