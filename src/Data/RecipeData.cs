using Godot;

namespace Unrendered.Data;

/// <summary>One recipe, authored as a <c>.tres</c> under <c>data/recipes/</c>.</summary>
[GlobalClass]
public partial class RecipeData : Resource
{
    [ExportGroup("Identity")]
    [Export] public string Id { get; set; } = "";

    /// <summary>Shown in the crafting panel. Falls back to the output item's name when blank.</summary>
    [Export] public string DisplayName { get; set; } = "";

    [ExportGroup("Cost")]
    [Export] public Godot.Collections.Array<RecipeIngredient> Inputs { get; set; } = new();

    /// <summary>
    /// Where it is made: the <see cref="HotspotData.StationId"/> of a mortar or an anvil. Blank means a
    /// camp bench.
    /// </summary>
    [ExportGroup("Venue")]
    [Export] public string RequiresStation { get; set; } = "";

    /// <summary>Needs both halves of the journal: his Craft and her Physick.</summary>
    [Export] public bool RequiresBothTracks { get; set; }

    [ExportGroup("Result")]
    [Export] public string OutputItemId { get; set; } = "";
    [Export] public int OutputAmount { get; set; } = 1;

    /// <summary>A world flag set on a successful craft. This is how a crafted tool opens a door.</summary>
    [Export] public string SetsFlag { get; set; } = "";

    /// <summary>
    /// A recipe that changes the world instead of filling the satchel: it has a flag and no item.
    /// </summary>
    public bool RepairsWorld => string.IsNullOrEmpty(OutputItemId) && !string.IsNullOrEmpty(SetsFlag);

    /// <summary>
    /// Id of the <see cref="ItemCategory.Lore"/> blueprint that teaches this. Blank means known from the
    /// start.
    /// </summary>
    [ExportGroup("Discovery")]
    [Export] public string RequiredBlueprintId { get; set; } = "";

    public bool NeedsBlueprint => !string.IsNullOrEmpty(RequiredBlueprintId);
}
