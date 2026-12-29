using Godot;
using Unrendered.Core;

namespace Unrendered.Data;

/// <summary>What an item is for. Drives inventory filtering and where it can be used.</summary>
public enum ItemCategory
{
    /// <summary>A crafting input: timber, metal, stone, hide, herb, binder.</summary>
    Component = 0,

    /// <summary>Restores Vitality.</summary>
    Salve = 1,

    /// <summary>Made at the bench and spent in the Dream.</summary>
    Catalyst = 2,

    /// <summary>Story object.</summary>
    Relic = 3,

    /// <summary>Readable.</summary>
    Lore = 4,

    /// <summary>Rigged onto a creature before a fight. Permanent, not consumed.</summary>
    Trap = 5,

    /// <summary>Worn: one weapon, which carries a damage type, and one armour, which halves one.</summary>
    Equipment = 6,
}

[GlobalClass]
public partial class ItemData : Resource
{
    [Export] public string Id { get; set; } = "";
    [Export] public string DisplayName { get; set; } = "";
    [Export(PropertyHint.MultilineText)] public string Description { get; set; } = "";
    [Export] public ItemCategory Category { get; set; } = ItemCategory.Component;
    [Export] public Texture2D Icon { get; set; }
    /// <summary>How many of these belong in one pile.</summary>
    [Export] public int MaxStack { get; set; } = 20;

    /// <summary>Vitality given back on use. Salves only.</summary>
    [Export] public float VitalityRestore { get; set; }

    /// <summary>Placeholder swatch used by the inventory grid until icons exist.</summary>
    [Export] public Color PlaceholderColor { get; set; } = new("#6b7f5e");

    // ---- Combat --------------------------------------------------------------

    /// <summary>The damage type this deals. Weapons and traps only.</summary>
    [ExportGroup("Combat")]
    [Export] public DamageType Deals { get; set; } = DamageType.None;

    /// <summary>How hard it hits. Never displayed.</summary>
    [Export] public int Potency { get; set; }

    /// <summary>
    /// Where it is worn, or <see cref="EquipSlot.None"/> for everything that is not equipment.
    /// </summary>
    [Export] public EquipSlot Slot { get; set; } = EquipSlot.None;

    /// <summary>Armour only: the incoming type this halves.</summary>
    [Export] public DamageType WardsAgainst { get; set; } = DamageType.None;

    /// <summary>
    /// Traps only: whether it goes off by itself when the creature acts, or waits for the player to spend a
    /// turn on it.
    /// </summary>
    [Export] public bool TriggersItself { get; set; } = true;

    /// <summary>Which half of the journal teaches this.</summary>
    [Export] public KnowledgeTrack Track { get; set; } = KnowledgeTrack.Craft;
}
