namespace Unrendered.Core;

/// <summary>The Dream's verbs. All of them drain the one Resolve meter while held.</summary>
public enum DreamVerb
{
    /// <summary>Not a verb.</summary>
    None = 0,

    /// <summary>Hide: the near field goes dark. Available from the start.</summary>
    Suppress = 1,

    /// <summary>Slow rise with slight sideways drift, for climbing without ladders.</summary>
    Float = 2,

    /// <summary>
    /// Push the light out. Shows hidden geometry, the anchor and the tether lines, and makes the player
    /// visible to everything in the pocket.
    /// </summary>
    Flare = 3,
}

/// <summary>Which of the two worlds the player is in.</summary>
public enum GameRealm
{
    /// <summary>Cold, desaturated, high-res reality.</summary>
    Waking = 0,

    /// <summary>The pixelated nightmare realm where spirit anchors live.</summary>
    Dream = 1,
}

/// <summary>
/// An entity's persistent condition. <see cref="Unrendered.Managers.EntityStateManager"/> decides what each
/// one looks like.
/// </summary>
public enum EntityState
{
    /// <summary>Possessed and hostile.</summary>
    Corrupted = 0,

    /// <summary>Anchor cut. Deformed and weakened in the Waking world.</summary>
    Severed = 1,

    /// <summary>Exorcised.</summary>
    Purified = 2,
}

/// <summary>What a hotspot does when the player clicks it.</summary>
public enum HotspotKind
{
    /// <summary>A doorway or path.</summary>
    Navigate = 0,

    /// <summary>Flavour text or lore, printed to the notification line.</summary>
    Examine = 1,

    /// <summary>Targets a placed entity: sever it, or pet it once purified.</summary>
    Entity = 2,

    /// <summary>A resource node. Yields its item once.</summary>
    Harvest = 3,

    /// <summary>Generic world interaction that sets a flag.</summary>
    Interact = 4,

    /// <summary>A relic in the Waking world that opens a Dream pocket.</summary>
    CrossToDream = 5,

    /// <summary>The bench. A room that holds one is a camp; there is no separate camp flag.</summary>
    Workbench = 7,

    /// <summary>
    /// A broken object the player repairs by solving a jigsaw. Pays the authored yield and can cleanse the
    /// screen.
    /// </summary>
    Mend = 8,

    /// <summary>
    /// A place to craft, such as a mortar or an anvil. Opens the crafting panel narrowed to that station's
    /// recipes. A station does not make its room a camp.
    /// </summary>
    Station = 9,
}

/// <summary>The four damage types. Every creature is vulnerable to one and resists another.</summary>
public enum DamageType
{
    /// <summary>
    /// Not a weapon. This is the zero value, so an item deals nothing unless it says otherwise.
    /// </summary>
    None = 0,

    /// <summary>Blades, spikes, snares.</summary>
    Edge = 1,

    /// <summary>Weights, falls, hammers.</summary>
    Blunt = 2,

    /// <summary>Oil, pitch, brands.</summary>
    Fire = 3,

    /// <summary>Chemistry from his wife's notes.</summary>
    Caustic = 4,
}

/// <summary>Where a piece of equipment is worn.</summary>
public enum EquipSlot
{
    /// <summary>Not equipment.</summary>
    None = 0,

    /// <summary>Carries the damage type you deal.</summary>
    Weapon = 1,

    /// <summary>Halves one incoming damage type.</summary>
    Armour = 2,
}

/// <summary>Which half of the journal a piece of knowledge belongs to.</summary>
public enum KnowledgeTrack
{
    /// <summary>The craftsman's own trade, stolen by the demon and reclaimed in the Dream.</summary>
    Craft = 0,

    /// <summary>His wife's notes, found in the Waking world. Teaches Caustic damage.</summary>
    Physick = 1,
}

/// <summary>
/// How wounded a body reads. This is the only health readout a fight gives, ordered from healthy to nearly
/// dead so that values can be compared.
/// </summary>
public enum Condition
{
    /// <summary>Untouched. Also reported before any fight has happened.</summary>
    Unmarked = 0,

    Bleeding = 1,
    Faltering = 2,

    /// <summary>About to come apart, but not dead yet.</summary>
    Collapsing = 3,
}

/// <summary>Which procedural scene a room draws while it has no painted background.</summary>
public enum BackdropStyle
{
    /// <summary>Treeline, mist, a track receding into it.</summary>
    Wilderness = 0,

    /// <summary>Walls, a doorway, a floor.</summary>
    Interior = 1,
}

/// <summary>Why a recipe cannot be made. Lets the crafting panel say which kind of "no" it is.</summary>
public enum CraftBlock
{
    /// <summary>Nothing in the way; it can be made.</summary>
    None = 0,

    /// <summary>No such recipe, or it has no output.</summary>
    NoSuchRecipe = 1,

    /// <summary>The blueprint has not been found, so the inputs stay hidden.</summary>
    Unknown = 2,

    /// <summary>Known, but you are short of something.</summary>
    MissingMaterials = 3,

    /// <summary>Known and affordable, but the recipe needs its station or a camp bench.</summary>
    NotAtStation = 4,

    /// <summary>The one that exists has already been made. The panel words this as good news.</summary>
    AlreadyMade = 5,

    /// <summary>
    /// The recipe needs both halves of the journal and one of them is empty. See
    /// <see cref="Data.RecipeData.RequiresBothTracks"/>.
    /// </summary>
    HalfKnown = 6,
}

/// <summary>Why the shared cache refused a transfer, or <see cref="None"/>.</summary>
public enum StashBlock
{
    /// <summary>Nothing in the way; the transfer would happen.</summary>
    None = 0,

    /// <summary>No such item in the catalogue.</summary>
    NoSuchItem = 1,

    /// <summary>The cache only opens at a camp.</summary>
    NotAtCamp = 2,

    /// <summary>Fewer than that many on the side they are moving from.</summary>
    NotEnough = 3,
}

/// <summary>Why the return-to-camp verb refused, or <see cref="None"/>.</summary>
public enum TravelBlock
{
    /// <summary>Nothing in the way; the verb would carry you there.</summary>
    None = 0,

    /// <summary>
    /// A fight is running. Refused outright: arriving at a camp heals, so travelling would make fleeing
    /// free.
    /// </summary>
    InFight = 1,

    /// <summary>Inside a Dream pocket.</summary>
    InPocket = 2,

    /// <summary>
    /// No room by that id, or one with no <see cref="HotspotKind.Workbench"/>. This is a content error,
    /// since the panel only lists camps.
    /// </summary>
    NotACamp = 3,

    /// <summary>A real camp the player has not reached yet, so <c>Flags.CampFound</c> is unset.</summary>
    NotFound = 4,

    /// <summary>Already standing in it. The panel says so instead of greying the row out.</summary>
    AlreadyHere = 5,
}

/// <summary>Why <c>PocketManager.Enter</c> would refuse.</summary>
public enum PocketBlock
{
    /// <summary>Nothing in the way; the way in is open.</summary>
    None = 0,

    /// <summary>No pocket registered under that id.</summary>
    NoSuchPocket = 1,

    /// <summary>Already inside a pocket.</summary>
    AlreadyInside = 2,

    /// <summary>
    /// A fight is running. Entering a pocket does not navigate, so the fight would otherwise carry on
    /// behind it.
    /// </summary>
    InFight = 3,

    /// <summary>
    /// Already finished. Authored entrances hide themselves, so this catches a second entrance or a debug
    /// key.
    /// </summary>
    AlreadyTaken = 4,

    /// <summary>This pocket has a 3D scene, so its reward cannot be taken from outside.</summary>
    MustBeWalked = 5,
}

/// <summary>Why an item cannot be used from the satchel.</summary>
public enum UseBlock
{
    /// <summary>Nothing in the way; using it will do something.</summary>
    None = 0,

    /// <summary>No such item id.</summary>
    NoSuchItem = 1,

    /// <summary>Not in the satchel.</summary>
    NotHeld = 2,

    /// <summary>Held, but not used from the satchel. Traps and equipment have their own verbs.</summary>
    NotUsable = 3,

    /// <summary>
    /// Usable, but there is no wound to treat. Refused so that a finite salve is not wasted.
    /// </summary>
    NothingToTreat = 4,

    /// <summary>
    /// A fight is running. Salves go through <c>EncounterManager.Treat</c> there, which costs a turn and
    /// counts against <c>GameConfig.SalveSlotsPerFight</c>.
    /// </summary>
    InFight = 5,
}

/// <summary>Why <c>InventoryCraftingManager.Equip</c> would refuse.</summary>
public enum EquipBlock
{
    /// <summary>Nothing in the way; equipping it would change what you are wearing.</summary>
    None = 0,

    /// <summary>No such item id.</summary>
    NoSuchItem = 1,

    /// <summary>Not in the satchel.</summary>
    NotHeld = 2,

    /// <summary>Held, but not equipment, or its <see cref="EquipSlot"/> was left at <c>None</c>.</summary>
    NotEquipment = 3,

    /// <summary>Already worn in its own slot.</summary>
    AlreadyWorn = 4,
}

/// <summary>Why <c>EncounterManager.Rig</c> would refuse.</summary>
public enum RigBlock
{
    /// <summary>Nothing in the way; the trap would go on the site.</summary>
    None = 0,

    /// <summary>No such item id, or no such creature to rig against.</summary>
    NoSuchItem = 1,

    /// <summary>Not in the satchel.</summary>
    NotHeld = 2,

    /// <summary>Held, but not a trap.</summary>
    NotATrap = 3,

    /// <summary>Every site is taken. See <c>GameConfig.RigSlotsPerFight</c>.</summary>
    SlotsFull = 4,

    /// <summary>
    /// That trap is already on one of this creature's sites. Traps are owned, not stacked.
    /// </summary>
    AlreadyRigged = 5,

    /// <summary>A fight is running. Traps are rigged before a fight, not during one.</summary>
    InFight = 6,
}

/// <summary>Why <c>EncounterManager.Engage</c> would refuse.</summary>
public enum EngageBlock
{
    /// <summary>Nothing in the way; clicking through would start the fight.</summary>
    None = 0,

    /// <summary>No placement by that instance id in the current room.</summary>
    NoSuchCreature = 1,

    /// <summary>A fight is already running.</summary>
    AlreadyFighting = 2,

    /// <summary>Already <see cref="EntityState.Purified"/>, so there is nothing left to fight.</summary>
    NotHostile = 3,

    /// <summary>Hostile, but its durability is already gone.</summary>
    Spent = 4,
}
