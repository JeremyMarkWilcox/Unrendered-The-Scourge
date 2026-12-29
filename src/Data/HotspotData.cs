using Godot;
using Unrendered.Core;

namespace Unrendered.Data;

/// <summary>One clickable region on a screen, authored in 1920x1080 space.</summary>
[GlobalClass]
public partial class HotspotData : Resource
{
    [ExportGroup("Identity")]
    [Export] public string Id { get; set; } = "";

    /// <summary>Shown on hover.</summary>
    [Export] public string Label { get; set; } = "";

    [Export] public HotspotKind Kind { get; set; } = HotspotKind.Examine;

    /// <summary>Click region in 1920x1080 space.</summary>
    [ExportGroup("Placement")]
    [Export] public Rect2 Region { get; set; } = new(760, 440, 400, 200);

    /// <summary>
    /// Optional polygon for a tighter hit shape. Overrides <see cref="Region"/> when non-empty.
    /// </summary>
    [Export] public Vector2[] Polygon { get; set; } = System.Array.Empty<Vector2>();

    [ExportGroup("Navigate")]
    [Export] public string TargetRoomId { get; set; } = "";

    /// <summary>Which placed entity this hotspot targets.</summary>
    [ExportGroup("Entity")]
    [Export] public string EntityId { get; set; } = "";

    /// <summary>
    /// Which <see cref="PocketData"/> a <see cref="HotspotKind.CrossToDream"/> entrance opens.
    /// </summary>
    [ExportGroup("Dream pocket")]
    [Export] public string PocketId { get; set; } = "";

    /// <summary>
    /// What a <see cref="HotspotKind.Harvest"/> node yields, or what a <see cref="HotspotKind.Mend"/> pays
    /// out when solved.
    /// </summary>
    [ExportGroup("Harvest / Mend yield")]
    [Export] public string ItemId { get; set; } = "";
    [Export] public int ItemAmount { get; set; } = 1;

    /// <summary>Set once taken, so a node cannot be farmed twice.</summary>
    [Export] public string HarvestedFlag { get; set; } = "";

    /// <summary>Whether this node comes back at the material-refill milestone.</summary>
    [Export] public bool RefillsAtMilestone { get; set; }

    /// <summary>The jigsaw behind a <see cref="HotspotKind.Mend"/>. Ignored by every other kind.</summary>
    [ExportGroup("Mend")]
    [Export] public MendPuzzleData MendPuzzle { get; set; }

    /// <summary>
    /// Which station this is, such as <c>mortar</c> or <c>anvil</c>. Matched against
    /// <see cref="RecipeData.RequiresStation"/>.
    /// </summary>
    [ExportGroup("Station")]
    [Export] public string StationId { get; set; } = "";

    [ExportGroup("Text")]
    [Export(PropertyHint.MultilineText)] public string ExamineText { get; set; } = "";

    /// <summary>Shown instead of acting when the gate below refuses.</summary>
    [Export(PropertyHint.MultilineText)] public string BlockedText { get; set; } = "";

    /// <summary>
    /// Hotspot only appears when this world flag matches <see cref="RequiredFlagValue"/>.
    /// </summary>
    [ExportGroup("Gating")]
    [Export] public string RequiredFlag { get; set; } = "";
    [Export] public bool RequiredFlagValue { get; set; } = true;

    /// <summary>Every one of these flags must be true as well.</summary>
    [Export] public string[] RequiredFlags { get; set; } = System.Array.Empty<string>();

    /// <summary>Hotspot is visible but refuses to act while this entity is still Corrupted.</summary>
    [Export] public string BlockedByEntityId { get; set; } = "";

    /// <summary>Sets this world flag to true when successfully activated.</summary>
    [Export] public string SetsFlag { get; set; } = "";

    /// <summary>Flag name used to remember a consumed harvest node.</summary>
    public string ResolvedHarvestedFlag =>
        string.IsNullOrEmpty(HarvestedFlag) ? $"harvested.{Id}" : HarvestedFlag;

    /// <summary>Flag remembering that this blight has been mended.</summary>
    public string ResolvedMendedFlag => Flags.Mended(Id);
}
