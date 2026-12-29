using Godot;
using Unrendered.Core;

namespace Unrendered.Data;

/// <summary>
/// A creature or spirit archetype. Textures are optional; anything left null uses the procedural
/// placeholder.
/// </summary>
[GlobalClass]
public partial class EntityData : Resource
{
    [ExportGroup("Identity")]
    [Export] public string Id { get; set; } = "";

    /// <summary>Name while Corrupted: the mutated host.</summary>
    [Export] public string CorruptedName { get; set; } = "";

    /// <summary>Name of the noble it appears as in the Dream.</summary>
    [Export] public string SpiritName { get; set; } = "";

    /// <summary>Name once Purified: what it was all along. Blank for creatures that free nobody.</summary>
    [Export] public string PurifiedName { get; set; } = "";

    [ExportGroup("Textures")]
    [Export] public Texture2D CorruptedTexture { get; set; }
    [Export] public Texture2D SeveredTexture { get; set; }
    [Export] public Texture2D PurifiedTexture { get; set; }

    [ExportGroup("Behaviour")]
    [Export] public EntityState InitialState { get; set; } = EntityState.Corrupted;

    /// <summary>Whether this thing bars passage while Corrupted.</summary>
    [Export] public bool BlocksPath { get; set; } = true;

    /// <summary>Strength of the aura an anchored body projects. Zero for ordinary creatures.</summary>
    [Export] public float CorruptionAura { get; set; } = 0f;

    // ---- Combat --------------------------------------------------------------

    /// <summary>How much damage the body absorbs before it collapses.</summary>
    [ExportGroup("Combat")]
    [Export] public int Durability { get; set; } = 30;

    /// <summary>The damage type that does double against it. Set this on every creature.</summary>
    [Export] public DamageType VulnerableTo { get; set; } = DamageType.None;

    /// <summary>The damage type that does half against it.</summary>
    [Export] public DamageType ResistantTo { get; set; } = DamageType.None;

    /// <summary>The damage type it deals.</summary>
    [Export] public DamageType Deals { get; set; } = DamageType.None;

    /// <summary>How hard it hits, per turn. Never displayed.</summary>
    [Export] public int Damage { get; set; } = 8;

    /// <summary>
    /// Optional replacement words for the condition ladder. The thresholds stay the same.
    /// </summary>
    [Export] public Godot.Collections.Array<string> ConditionWords { get; set; } = new();

    /// <summary>What it can be harvested for once purified. Blank means nothing.</summary>
    [ExportGroup("Purified yield")]
    [Export] public string HarvestItemId { get; set; } = "";

    /// <summary>Display name for the given state.</summary>
    public string NameFor(EntityState state) => state switch
    {
        EntityState.Purified => string.IsNullOrEmpty(PurifiedName) ? CorruptedName : PurifiedName,
        _ => CorruptedName,
    };
}
