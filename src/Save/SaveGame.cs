using System.Collections.Generic;

namespace Unrendered.Save;

/// <summary>The whole game on disk, as dictionaries of primitives.</summary>
public sealed class SaveGame
{
    public int Version { get; set; } = 1;

    public string CurrentRoomId { get; set; } = "";
    public int CurrentRealm { get; set; }
    public float Resolve { get; set; } = 100f;

    /// <summary>The Resolve ceiling, which rises once per Dream knowledge pocket.</summary>
    public float ResolveMax { get; set; } = 100f;

    /// <summary>Saves from before this field existed load as a full bar.</summary>
    public float Vitality { get; set; } = 100f;

    /// <summary>The camp the player would wake at. Blank before they have reached one.</summary>
    public string ReturnCampRoomId { get; set; } = "";

    public Dictionary<string, bool> Flags { get; set; } = new();

    public Dictionary<string, int> EntityStates { get; set; } = new();
    public Dictionary<string, int> Inventory { get; set; } = new();

    /// <summary>The shared cache. There is one for the whole game, not one per camp.</summary>
    public Dictionary<string, int> Stash { get; set; } = new();

    /// <summary>Blueprints learned. Knowledge, so it is stored apart from the satchel.</summary>
    public List<string> DiscoveredBlueprints { get; set; } = new();

    /// <summary>Damage standing against severed bodies, per entity instance id.</summary>
    public Dictionary<string, int> Wounds { get; set; } = new();

    /// <summary>What is worn, keyed by item id, with the value <c>(int)EquipSlot</c>.</summary>
    public Dictionary<string, int> Equipped { get; set; } = new();

    /// <summary>
    /// Traps sitting on creatures' rig sites, stored as <c>"instanceId|itemId"</c> in the order they fire.
    /// </summary>
    public List<string> Rigs { get; set; } = new();
}
