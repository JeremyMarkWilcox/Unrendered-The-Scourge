using Godot;
using Unrendered.Core;
using Unrendered.Data;
using Unrendered.Managers;

namespace Unrendered.World;

/// <summary>
/// What clicking something does. Kept out of <see cref="RoomView"/>, so that the rules can run without a
/// scene tree.
/// </summary>
public static class InteractionService
{
    /// <summary>
    /// Whether an authored hotspot should exist right now. A gated hotspot is removed, not disabled.
    /// </summary>
    public static bool IsAvailable(HotspotData data)
    {
        if (data == null) return false;

        var world = WorldStateManager.Instance;

        if (!string.IsNullOrEmpty(data.RequiredFlag) &&
            world?.GetFlag(data.RequiredFlag) != data.RequiredFlagValue)
            return false;

        // Every entry must be true. A blank entry counts as unmet, so a half-authored gate stays shut.
        if (data.RequiredFlags != null)
        {
            foreach (var flag in data.RequiredFlags)
                if (string.IsNullOrEmpty(flag) || world?.GetFlag(flag) != true)
                    return false;
        }

        if (data.Kind == HotspotKind.Harvest && world?.GetFlag(data.ResolvedHarvestedFlag) == true)
            return false;

        return true;
    }

    // ---- Hotspots --------------------------------------------------------

    /// <summary>Returns false when the action was refused rather than performed.</summary>
    public static bool ActivateHotspot(HotspotData data)
    {
        if (data == null) return false;

        // Anything still Corrupted in the way refuses passage, whatever the hotspot is.
        if (!string.IsNullOrEmpty(data.BlockedByEntityId) &&
            EntityStateManager.Instance?.GetState(data.BlockedByEntityId) == EntityState.Corrupted)
        {
            EventBus.Instance?.EmitNotify(string.IsNullOrEmpty(data.BlockedText)
                ? "Something is in the way."
                : data.BlockedText);
            return false;
        }

        return Perform(data);
    }

    /// <summary>The action itself.</summary>
    private static bool Perform(HotspotData data)
    {
        switch (data.Kind)
        {
            // Leaving through a door mid-fight counts as fleeing, so it costs the same parting blow.
            case HotspotKind.Navigate:
                var nav = NavigationManager.Instance;
                var fight = EncounterManager.Instance;
                if (fight?.InFight == true)
                {
                    var stoodIn = nav?.CurrentRoomId;
                    fight.Flee();

                    // If the parting blow sent the player to a camp, do not also walk them through the
                    // door.
                    if (nav?.CurrentRoomId != stoodIn) return true;
                }
                SetFlagIfAny(data.SetsFlag);
                return nav?.GoToRoom(data.TargetRoomId) ?? false;

            case HotspotKind.Harvest:
                return Harvest(data.ItemId, data.ItemAmount, data.ResolvedHarvestedFlag);

            case HotspotKind.Interact:
                SetFlagIfAny(data.SetsFlag);
                if (!string.IsNullOrEmpty(data.ExamineText))
                    EventBus.Instance?.EmitNotify(data.ExamineText);
                return true;

            // The way into the Dream. A pocket with a 3D scene is entered; one without hands its reward
            // over directly. SetsFlag is the author's optional flag, not the pocket's cleared flag.
            case HotspotKind.CrossToDream:
                SetFlagIfAny(data.SetsFlag);
                var pockets = PocketManager.Instance;
                if (pockets == null) return false;
                return pockets.GetPocket(data.PocketId)?.HasScene == true
                    ? pockets.Enter(data.PocketId)
                    : pockets.TakeFromWaking(data.PocketId);

            // A field station. Opens the crafting panel, which decides what can be made here. A station
            // with a puzzle left to solve opens its board instead.
            case HotspotKind.Station:
                if (data.MendPuzzle != null)
                {
                    if (MendManager.CanMend(data))
                    {
                        EventBus.Instance?.EmitMendRequested(data);
                        return true;
                    }

                    if (MendManager.IsMended(data))
                    {
                        EventBus.Instance?.EmitNotify(MendManager.AlreadyMended);
                        return false;
                    }
                }
                else
                {
                    SetFlagIfAny(data.SetsFlag);
                }

                EventBus.Instance?.EmitCraftingRequested(data.StationId);
                AnnounceCraftingVenue(data);
                return true;

            // The bench. Arriving in the room is what makes it a camp; clicking it only opens the crafting
            // panel.
            case HotspotKind.Workbench:
                SetFlagIfAny(data.SetsFlag);
                EventBus.Instance?.EmitCraftingRequested(data.StationId);
                AnnounceCraftingVenue(data);
                return true;

            // A blight. Clicking opens the board, and solving it pays out through MendManager.Mend. A
            // mended blight stays on screen, so say that it is done instead of opening an empty board.
            case HotspotKind.Mend:
                if (!MendManager.CanMend(data))
                {
                    EventBus.Instance?.EmitNotify(MendManager.AlreadyMended);
                    return false;
                }

                EventBus.Instance?.EmitMendRequested(data);
                return true;

            default:
                SetFlagIfAny(data.SetsFlag);
                EventBus.Instance?.EmitNotify(string.IsNullOrEmpty(data.ExamineText)
                    ? "Nothing worth the time."
                    : data.ExamineText);
                return true;
        }
    }

    // ---- Entities --------------------------------------------------------

    /// <summary>
    /// Clicking a body: harvest it if it is purified, otherwise start or finish the fight.
    /// </summary>
    public static bool ActivateEntity(string instanceId)
    {
        var placement = NavigationManager.Instance?.FindPlacement(instanceId);
        if (placement?.Entity == null) return false;

        var entities = EntityStateManager.Instance;
        if (entities == null) return false;

        var state = entities.GetState(instanceId);

        if (state == EntityState.Purified && !string.IsNullOrEmpty(placement.Entity.HarvestItemId))
            return Harvest(placement.Entity.HarvestItemId, 1, $"harvested.{instanceId}");

        // Both hostile states go through Engage. A severed body does not regenerate, so even bare hands can
        // finish it.
        if (state is EntityState.Severed or EntityState.Corrupted)
        {
            var encounters = EncounterManager.Instance;
            if (encounters == null) return false;

            // Spent goes to Engage too, which finishes the body.
            var block = encounters.InspectEngage(instanceId);
            if (block is EngageBlock.None or EngageBlock.Spent) return encounters.Engage(instanceId);
            if (block == EngageBlock.AlreadyFighting) return false;  // Engage already said so.
        }

        var presentation = entities.Resolve(placement.Entity, instanceId);
        EventBus.Instance?.EmitNotify(string.IsNullOrEmpty(presentation.InteractText)
            ? "Nothing happens."
            : presentation.InteractText);
        return false;
    }

    // ---- Shared ----------------------------------------------------------

    public static bool Harvest(string itemId, int amount, string harvestedFlag)
    {
        var world = WorldStateManager.Instance;

        if (world?.GetFlag(harvestedFlag) == true)
        {
            EventBus.Instance?.EmitNotify("Already stripped bare.");
            return false;
        }

        if (string.IsNullOrEmpty(itemId))
        {
            EventBus.Instance?.EmitNotify("Nothing here to take.");
            return false;
        }

        InventoryCraftingManager.Instance?.AddItem(itemId, amount);
        world?.SetFlag(harvestedFlag);

        var name = InventoryCraftingManager.Instance?.DisplayNameOf(itemId) ?? itemId;
        EventBus.Instance?.EmitNotify($"Taken: {name} x{amount}");
        return true;
    }

    private static void SetFlagIfAny(string flag)
    {
        if (!string.IsNullOrEmpty(flag)) WorldStateManager.Instance?.SetFlag(flag);
    }

    /// <summary>Prints a bench's or a station's flavour text, if it has any.</summary>
    private static void AnnounceCraftingVenue(HotspotData data)
    {
        var bus = EventBus.Instance;
        if (bus == null) return;

        if (!string.IsNullOrEmpty(data.ExamineText) && data.ExamineText != "[unwritten]")
            bus.EmitNotify(data.ExamineText);
    }
}
