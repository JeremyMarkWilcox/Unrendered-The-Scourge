using Godot;

namespace Unrendered.Core;

/// <summary>
/// Global signal hub. Managers publish here and views subscribe, so nothing holds a hard reference to
/// anything else. Godot signals cannot carry C# enums, so enum payloads travel as ints; use the typed Emit
/// helpers below.
/// </summary>
public partial class EventBus : Node
{
    public static EventBus Instance { get; private set; }

    public override void _EnterTree() => Instance = this;

    public override void _ExitTree()
    {
        if (Instance == this) Instance = null;
    }

    // ---- Realm -----------------------------------------------------------

    /// <summary>
    /// The player crossed into or out of the Dream. Payload is a <see cref="GameRealm"/>.
    /// </summary>
    [Signal] public delegate void RealmChangedEventHandler(int realm);

    // ---- World state -----------------------------------------------------

    [Signal] public delegate void WorldFlagChangedEventHandler(string flag, bool value);

    // ---- Entities --------------------------------------------------------

    /// <summary>Payload is an <see cref="EntityState"/>.</summary>
    [Signal] public delegate void EntityStateChangedEventHandler(string entityId, int newState);

    // ---- Navigation ------------------------------------------------------

    [Signal] public delegate void RoomExitingEventHandler(string roomId);
    [Signal] public delegate void RoomEnteredEventHandler(string roomId);

    // ---- Resolve ---------------------------------------------------------

    [Signal] public delegate void ResolveChangedEventHandler(float current, float max);

    // ---- Vitality --------------------------------------------------------

    [Signal] public delegate void VitalityChangedEventHandler(float current, float max);

    /// <summary>
    /// Vitality hit zero. Fires once per emptying. <c>CampManager</c> sends the player back to the last
    /// camp.
    /// </summary>
    [Signal] public delegate void VitalityDepletedEventHandler();

    /// <summary>Resolve hit zero. The mirror of <see cref="VitalityDepletedEventHandler"/>.</summary>
    [Signal] public delegate void ResolveDepletedEventHandler();

    // ---- Dream pockets ---------------------------------------------------

    /// <summary>The player crossed into a pocket. Emitted after the state is set.</summary>
    [Signal] public delegate void PocketEnteredEventHandler(string pocketId);

    /// <summary>
    /// The player came back out. <paramref name="completed"/> says whether the pocket was finished or
    /// abandoned.
    /// </summary>
    [Signal] public delegate void PocketLeftEventHandler(string pocketId, bool completed);

    // ---- Inventory -------------------------------------------------------

    [Signal] public delegate void ItemAcquiredEventHandler(string itemId, int amount);
    [Signal] public delegate void InventoryChangedEventHandler();

    /// <summary>Something was made at the bench. Payload is the output item, not the recipe.</summary>
    [Signal] public delegate void ItemCraftedEventHandler(string itemId, int amount);

    [Signal] public delegate void ItemUsedEventHandler(string itemId);

    /// <summary>A blueprint became known, which unlocks the recipes gated on it.</summary>
    [Signal] public delegate void BlueprintDiscoveredEventHandler(string blueprintId);

    // ---- Mending ---------------------------------------------------------

    /// <summary>
    /// A blight was clicked and wants its puzzle board. <c>Hud</c> opens <c>MendPanel</c>.
    /// </summary>
    [Signal] public delegate void MendRequestedEventHandler(Data.HotspotData blight);

    /// <summary>
    /// A station was clicked and wants the crafting panel, narrowed to its recipes. Blank means the camp
    /// bench, which shows everything.
    /// </summary>
    [Signal] public delegate void CraftingRequestedEventHandler(string stationId);

    /// <summary>A fight was started against the placement with this instance id.</summary>
    [Signal] public delegate void FightStartedEventHandler(string instanceId);

    /// <summary>
    /// The fight ended: won, fled or collapsed. The outcome lives in the body's state and flags, not in a
    /// payload.
    /// </summary>
    [Signal] public delegate void FightEndedEventHandler(string instanceId);

    // ---- Feedback --------------------------------------------------------

    /// <summary>A line of text for the player: examine flavour, refusals, pickups.</summary>
    [Signal] public delegate void NotifyEventHandler(string text);

    /// <summary>
    /// Cursor moved onto or off a hotspot. A blank label means there is nothing under the cursor.
    /// </summary>
    [Signal] public delegate void HoverTargetChangedEventHandler(string label, string verb);

    // ---- Typed emitters --------------------------------------------------

    public void EmitRealmChanged(GameRealm realm)
        => EmitSignal(SignalName.RealmChanged, (int)realm);

    public void EmitWorldFlagChanged(string flag, bool value)
        => EmitSignal(SignalName.WorldFlagChanged, flag, value);

    public void EmitEntityStateChanged(string entityId, EntityState state)
        => EmitSignal(SignalName.EntityStateChanged, entityId, (int)state);

    public void EmitRoomExiting(string roomId)
        => EmitSignal(SignalName.RoomExiting, roomId);

    public void EmitRoomEntered(string roomId)
        => EmitSignal(SignalName.RoomEntered, roomId);

    public void EmitResolveChanged(float current, float max)
        => EmitSignal(SignalName.ResolveChanged, current, max);

    public void EmitVitalityChanged(float current, float max)
        => EmitSignal(SignalName.VitalityChanged, current, max);

    public void EmitResolveDepleted()
        => EmitSignal(SignalName.ResolveDepleted);

    public void EmitVitalityDepleted()
        => EmitSignal(SignalName.VitalityDepleted);

    public void EmitPocketEntered(string pocketId)
        => EmitSignal(SignalName.PocketEntered, pocketId);

    public void EmitPocketLeft(string pocketId, bool completed)
        => EmitSignal(SignalName.PocketLeft, pocketId, completed);

    public void EmitItemAcquired(string itemId, int amount)
        => EmitSignal(SignalName.ItemAcquired, itemId, amount);

    public void EmitInventoryChanged()
        => EmitSignal(SignalName.InventoryChanged);

    public void EmitItemCrafted(string itemId, int amount)
        => EmitSignal(SignalName.ItemCrafted, itemId, amount);

    public void EmitItemUsed(string itemId)
        => EmitSignal(SignalName.ItemUsed, itemId);

    public void EmitBlueprintDiscovered(string blueprintId)
        => EmitSignal(SignalName.BlueprintDiscovered, blueprintId);

    public void EmitMendRequested(Data.HotspotData blight)
        => EmitSignal(SignalName.MendRequested, blight);

    public void EmitCraftingRequested(string stationId)
        => EmitSignal(SignalName.CraftingRequested, stationId);

    public void EmitFightStarted(string instanceId)
        => EmitSignal(SignalName.FightStarted, instanceId);

    public void EmitFightEnded(string instanceId)
        => EmitSignal(SignalName.FightEnded, instanceId);

    public void EmitNotify(string text)
        => EmitSignal(SignalName.Notify, text);

    public void EmitHoverTargetChanged(string label, string verb)
        => EmitSignal(SignalName.HoverTargetChanged, label, verb);
}
