using System.Linq;
using Unrendered.Core;
using Unrendered.Data;

namespace Unrendered.Managers;

/// <summary>
/// Mending blights, and the rule that decides when a screen is finished. Static because it holds no state:
/// a mend is a flag, and so is a cleansed screen.
/// </summary>
public static class MendManager
{
    /// <summary>
    /// Shared by <see cref="Mend"/> and <c>InteractionService</c>, because a mended blight must not open an
    /// empty board.
    /// </summary>
    public const string AlreadyMended = "Already put right. Your own work, and it is holding.";

    // ---- Mending ---------------------------------------------------------

    /// <summary>Has this blight already been put right?</summary>
    public static bool IsMended(HotspotData blight) =>
        blight != null && WorldStateManager.Instance?.GetFlag(blight.ResolvedMendedFlag) == true;

    /// <summary>
    /// Whether clicking this would open a board. Does not check that the puzzle is solvable; the verifier
    /// reports that.
    /// </summary>
    public static bool CanMend(HotspotData blight) =>
        blight != null && !IsMended(blight) && CarriesABoard(blight);

    /// <summary>
    /// Whether clicking this hotspot opens a puzzle board. True for blights, and for a major repair once
    /// its parts are assembled.
    /// </summary>
    public static bool CarriesABoard(HotspotData blight) => blight?.Kind switch
    {
        HotspotKind.Mend => true,
        HotspotKind.Station => blight.MendPuzzle != null && IsAssembled(blight),
        _ => false,
    };

    /// <summary>
    /// Whether the repair this station is for has been crafted yet. False when no repair recipe names it.
    /// </summary>
    public static bool IsAssembled(HotspotData station)
    {
        var flag = RepairAt(station?.StationId)?.SetsFlag;
        return !string.IsNullOrEmpty(flag) && WorldStateManager.Instance?.GetFlag(flag) == true;
    }

    /// <summary>The world-repairing recipe made at this station, if there is one.</summary>
    public static RecipeData RepairAt(string stationId) =>
        string.IsNullOrEmpty(stationId)
            ? null
            : InventoryCraftingManager.Instance?.Recipes.Values.FirstOrDefault(
                r => r != null && r.RepairsWorld && r.RequiresStation == stationId);

    /// <summary>
    /// Mark the blight mended, pay its yield and re-check the screen. Returns false when refused.
    /// </summary>
    public static bool Mend(HotspotData blight)
    {
        if (!CarriesABoard(blight)) return false;

        var world = WorldStateManager.Instance;

        if (IsMended(blight))
        {
            // Refuse out loud instead of paying twice.
            EventBus.Instance?.EmitNotify(AlreadyMended);
            return false;
        }

        world?.SetFlag(blight.ResolvedMendedFlag);
        if (!string.IsNullOrEmpty(blight.SetsFlag)) world?.SetFlag(blight.SetsFlag);

        var paid = 0;
        if (!string.IsNullOrEmpty(blight.ItemId) && blight.ItemAmount > 0)
        {
            InventoryCraftingManager.Instance?.AddItem(blight.ItemId, blight.ItemAmount);
            paid = blight.ItemAmount;
        }

        if (paid > 0)
        {
            var name = InventoryCraftingManager.Instance?.DisplayNameOf(blight.ItemId) ?? blight.ItemId;
            EventBus.Instance?.EmitNotify(
                $"The last piece seats. Something green pushes up through the seam — {name} x{paid}.");
        }
        else
        {
            EventBus.Instance?.EmitNotify("The last piece seats. It holds.");
        }

        Reevaluate(RoomHolding(blight), announce: true);
        return true;
    }

    /// <summary>Which screen a blight sits on.</summary>
    public static RoomData RoomHolding(HotspotData blight)
    {
        var nav = NavigationManager.Instance;
        if (nav == null || blight == null) return null;

        // The usual case: the player is standing in it.
        if (nav.CurrentRoom?.Hotspots?.Contains(blight) == true) return nav.CurrentRoom;

        foreach (var room in nav.Rooms.Values)
            if (room?.Hotspots?.Contains(blight) == true) return room;

        return null;
    }

    // ---- The cleansed rule -----------------------------------------------

    /// <summary>
    /// Whether something is still standing on this screen. Anything not <see cref="EntityState.Purified"/>
    /// counts, including a severed body.
    /// </summary>
    public static bool IsHeld(RoomData room)
    {
        if (room?.Entities == null) return false;

        return room.Entities.Any(e =>
            e != null &&
            !string.IsNullOrEmpty(e.InstanceId) &&
            (EntityStateManager.Instance?.GetState(e.InstanceId) ?? EntityState.Corrupted)
                != EntityState.Purified);
    }

    /// <summary>Whether this screen has an unmended blight, visible or not.</summary>
    public static bool IsFouled(RoomData room)
    {
        if (room?.Hotspots == null) return false;

        return room.Hotspots.Any(h => h != null && h.Kind == HotspotKind.Mend && !IsMended(h));
    }

    /// <summary>
    /// Whether nothing is left to do on this screen. Tool-gated doors do not count, because they are not
    /// part of its state.
    /// </summary>
    public static bool IsCleansed(RoomData room) =>
        room != null && !IsHeld(room) && !IsFouled(room);

    /// <summary>
    /// Bring <c>screen.&lt;id&gt;.cleansed</c> into line with <see cref="IsCleansed"/> and return the
    /// result. It is stored as a flag because content gates on flag names.
    /// </summary>
    public static bool Reevaluate(RoomData room, bool announce = false)
    {
        if (room == null || string.IsNullOrEmpty(room.Id)) return false;

        var world = WorldStateManager.Instance;
        var flag = Flags.Cleansed(room.Id);
        var verdict = IsCleansed(room);

        var flipped = verdict && world?.GetFlag(flag) != true;
        world?.SetFlag(flag, verdict);

        if (flipped && announce)
            EventBus.Instance?.EmitNotify("Nothing left here that shouldn't be. Air moves. Somewhere, birds.");

        return verdict;
    }
}
