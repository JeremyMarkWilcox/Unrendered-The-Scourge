using Godot;

namespace Unrendered.Core;

/// <summary>Tuning constants. Anything a designer would want to change lives here.</summary>
public static class GameConfig
{
    // ---- Presentation ----------------------------------------------------

    /// <summary>Design resolution of the Waking world.</summary>
    public static readonly Vector2I WakingResolution = new(1920, 1080);

    /// <summary>Seconds for the fade-to-black when walking between rooms.</summary>
    public const float RoomTransitionSeconds = 0.25f;

    // ---- Resolve ---------------------------------------------------------

    public const float ResolveMax = 100f;

    // Starting ceiling only. ResolveManager.Max rises with each Dream knowledge pocket.

    /// <summary>
    /// Resolve cost per second while each Dream verb is held. Costs add up when verbs are held together.
    /// </summary>
    public const float SuppressDrainPerSecond = 2.0f;

    public const float FloatDrainPerSecond = 4.0f;

    public const float FlareDrainPerSecond = 6.0f;

    /// <summary>
    /// Seconds before a Dream creature can drain Resolve again. Contact is reported every frame, so without
    /// a cooldown one touch would empty the meter. A <c>DreamCreatureData</c> can override it.
    /// </summary>
    public const float CreatureTouchCooldownSeconds = 1.5f;

    // ---- Vitality --------------------------------------------------------

    /// <summary>
    /// The starting Vitality ceiling. Vitality never ticks; it only moves when the player is wounded or
    /// healed.
    /// </summary>
    public const float VitalityMax = 100f;

    // ---- Combat ----------------------------------------------------------

    /// <summary>How many traps can be rigged before a fight.</summary>
    public const int RigSlotsPerFight = 2;

    /// <summary>
    /// How many salves can be used in one fight. This is a per-fight cap, not a carry limit.
    /// </summary>
    public const int SalveSlotsPerFight = 2;

    /// <summary>Damage multiplier for hitting a creature with the type it is vulnerable to.</summary>
    public const float VulnerableMultiplier = 2f;

    /// <summary>Damage multiplier for the type it resists. Never zero, so no weapon is useless.</summary>
    public const float ResistantMultiplier = 0.5f;

    /// <summary>Multiplier on an incoming blow when the worn armour wards its type.</summary>
    public const float WardMultiplier = 0.5f;

    /// <summary>
    /// Fraction of its own durability an anchored body regenerates on each of its turns. Keep it below what
    /// a resisted weapon deals per turn, or that weapon can never win.
    /// </summary>
    public const float AnchoredRegenFraction = 0.05f;

    /// <summary>Damage of a strike with nothing equipped. A last resort, so it is low.</summary>
    public const int BareHandedPotency = 3;

    /// <summary>The damage type of a bare-handed strike.</summary>
    public const DamageType BareHandedType = DamageType.Blunt;

    /// <summary>Where the condition ladder changes word, as a fraction of durability remaining.</summary>
    public const float BleedingBelow = 0.75f;

    public const float FalteringBelow = 0.4f;
    public const float CollapsingBelow = 0.15f;

    // ---- Content paths ---------------------------------------------------

    public const string RoomDataDir = "res://data/rooms";
    public const string EntityDataDir = "res://data/entities";
    public const string ItemDataDir = "res://data/items";
    public const string RecipeDataDir = "res://data/recipes";

    /// <summary>Dream pockets.</summary>
    public const string PocketDataDir = "res://data/pockets";

    /// <summary>
    /// Dream creature types. Creatures reference their data directly, so only the verifier reads this path.
    /// </summary>
    public const string DreamCreatureDataDir = "res://data/creatures";

    public const string SaveFilePath = "user://savegame.json";

    /// <summary>Where a new game begins.</summary>
    public const string StartingRoomId = "ch1_cottage";

    /// <summary>Items granted once when a new game begins.</summary>
    public static readonly string[] StartingItems = { "weapon_splitting_axe" };

    // ---- Placeholder palette --------------------------------------------

    public static readonly Color WakingSky = new("#2b3138");
    public static readonly Color WakingMid = new("#3a4149");
    public static readonly Color WakingGround = new("#22262b");
    public static readonly Color WakingFog = new("#8d98a3");

    public static readonly Color PurifiedSky = new("#7fa8c9");
    public static readonly Color PurifiedMid = new("#6f8f5e");
    public static readonly Color PurifiedGround = new("#4a5c3b");
}
