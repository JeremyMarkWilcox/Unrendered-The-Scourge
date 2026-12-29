using System.Collections.Generic;
using System.Linq;
using Godot;
using Unrendered.Core;
using Unrendered.Data;

namespace Unrendered.Managers;

/// <summary>
/// Camps: the safe ground of the Waking world, and where crafting happens. A room is a camp when it holds a
/// <see cref="HotspotKind.Workbench"/> hotspot. Arriving refills both pools and sets the return point, with
/// nothing to click.
/// </summary>
public partial class CampManager : Node
{
    public static CampManager Instance { get; private set; }

    /// <summary>
    /// Where <see cref="RespawnAtCamp"/> sends the player: the last camp they stood in. Blank until they
    /// have reached one.
    /// </summary>
    public string ReturnCampRoomId { get; private set; } = "";

    public override void _EnterTree() => Instance = this;

    public override void _Ready()
    {
        var bus = EventBus.Instance;
        if (bus == null) return;

        bus.RoomEntered += OnRoomEntered;
        bus.VitalityDepleted += OnVitalityDepleted;
        bus.ResolveDepleted += OnResolveDepleted;
    }

    public override void _ExitTree()
    {
        var bus = EventBus.Instance;
        if (bus != null)
        {
            bus.RoomEntered -= OnRoomEntered;
            bus.VitalityDepleted -= OnVitalityDepleted;
            bus.ResolveDepleted -= OnResolveDepleted;
        }

        if (Instance == this) Instance = null;
    }

    // ---- What a camp is --------------------------------------------------

    /// <summary>Whether this room holds a workbench, which is what makes it a camp.</summary>
    public static bool IsCamp(RoomData room) =>
        room?.Hotspots is not null &&
        room.Hotspots.Any(h => h != null && h.Kind == HotspotKind.Workbench);

    public static bool IsCamp(string roomId) =>
        IsCamp(NavigationManager.Instance?.GetRoom(roomId));

    /// <summary>
    /// Whether the player may craft and open the cache right now. Always false inside the Dream.
    /// </summary>
    public bool AtCamp
    {
        get
        {
            var nav = NavigationManager.Instance;
            if (nav?.CurrentRoom == null || !IsCamp(nav.CurrentRoom)) return false;

            if (PocketManager.InsideTheDream) return false;

            return true;
        }
    }

    // ---- Arriving --------------------------------------------------------

    private void OnRoomEntered(string roomId)
    {
        // An earlier subscriber may have navigated again, so trust the current room and not the payload.
        var nav = NavigationManager.Instance;
        if (nav == null || nav.CurrentRoomId != roomId) return;

        if (!IsCamp(nav.CurrentRoom)) return;
        if (PocketManager.InsideTheDream) return;

        var firstVisit = ReturnCampRoomId != roomId;
        ReturnCampRoomId = roomId;

        // Arriving also makes this camp a travel destination.
        MarkFound(roomId);

        // Only speak when something changed.
        var restored = RestorePools();

        if (restored)
            EventBus.Instance?.EmitNotify("You set your things down. The shaking stops.");
        else if (firstVisit)
            EventBus.Instance?.EmitNotify("A bench, and room to work. You will come back here.");
    }

    /// <summary>Fill both bars. Returns whether either one moved.</summary>
    private static bool RestorePools()
    {
        var resolve = ResolveManager.Instance;
        var vitality = VitalityManager.Instance;

        var moved = false;

        if (resolve != null && resolve.Current < resolve.Max)
        {
            resolve.SetTo(resolve.Max);
            moved = true;
        }

        if (vitality != null && vitality.Current < vitality.Max)
        {
            vitality.SetTo(vitality.Max);
            moved = true;
        }

        return moved;
    }

    // ---- Getting there ---------------------------------------------------

    /// <summary>Remember a camp as a travel destination.</summary>
    private static void MarkFound(string roomId)
    {
        if (string.IsNullOrEmpty(roomId)) return;
        WorldStateManager.Instance?.SetFlag(Flags.CampFound(roomId));
    }

    /// <summary>Whether that camp has been visited, and so may be travelled to.</summary>
    public static bool IsFound(string roomId) =>
        !string.IsNullOrEmpty(roomId) &&
        WorldStateManager.Instance?.GetFlag(Flags.CampFound(roomId)) == true;

    /// <summary>
    /// Every camp the player may travel to, in chapter order. Derived on each call so that it always
    /// matches the flags.
    /// </summary>
    public static IReadOnlyList<string> KnownCamps
    {
        get
        {
            var rooms = NavigationManager.Instance?.Rooms;
            if (rooms == null) return System.Array.Empty<string>();

            return rooms
                .Where(kv => IsCamp(kv.Value) && IsFound(kv.Key))
                .OrderBy(kv => kv.Value?.ChapterId ?? "")
                .ThenBy(kv => kv.Key)
                .Select(kv => kv.Key)
                .ToList();
        }
    }

    /// <summary>
    /// Whether the player may leave from where they are, before any destination is chosen.
    /// </summary>
    public TravelBlock InspectDeparture()
    {
        if (EncounterManager.Instance?.InFight == true) return TravelBlock.InFight;
        if (PocketManager.InsideTheDream) return TravelBlock.InPocket;

        return TravelBlock.None;
    }

    /// <summary>
    /// Why <see cref="TravelToCamp"/> would refuse, without moving anyone. Refused during a fight and
    /// inside a pocket.
    /// </summary>
    public TravelBlock InspectTravel(string roomId)
    {
        // Where the player is matters before where they want to go.
        var departure = InspectDeparture();
        if (departure != TravelBlock.None) return departure;

        if (!IsCamp(roomId)) return TravelBlock.NotACamp;
        if (!IsFound(roomId)) return TravelBlock.NotFound;
        if (NavigationManager.Instance?.CurrentRoomId == roomId) return TravelBlock.AlreadyHere;

        return TravelBlock.None;
    }

    /// <summary>Whether the verb would carry you there.</summary>
    public bool CanTravelTo(string roomId) => InspectTravel(roomId) == TravelBlock.None;

    /// <summary>
    /// Go to that camp from wherever the player is. Returns whether they moved. <see cref="OnRoomEntered"/>
    /// does the refill and the message.
    /// </summary>
    public bool TravelToCamp(string roomId)
    {
        var verdict = InspectTravel(roomId);
        if (verdict != TravelBlock.None)
        {
            // NotACamp and NotFound say nothing, because the menu never offers those rooms.
            var line = Words(verdict);
            if (!string.IsNullOrEmpty(line)) EventBus.Instance?.EmitNotify(line);
            return false;
        }

        return NavigationManager.Instance?.GoToRoom(roomId) == true;
    }

    /// <summary>
    /// Player-facing text for a refusal, or "" for the two that the player cannot trigger.
    /// </summary>
    public static string Words(TravelBlock block) => block switch
    {
        TravelBlock.InFight => "Not with this in front of you. Break off first.",
        TravelBlock.InPocket => "There is no road out of here. Only the way you came.",
        TravelBlock.AlreadyHere => "You are already here.",
        _ => "",
    };

    // ---- Collapsing ------------------------------------------------------

    private void OnVitalityDepleted() => RespawnAtCamp();

    /// <summary>
    /// Resolve hit zero, which ends the same way as a Vitality collapse. Leave the pocket first, because a
    /// respawn navigates.
    /// </summary>
    private void OnResolveDepleted()
    {
        PocketManager.Instance?.Eject();
        RespawnAtCamp();
    }

    /// <summary>
    /// Wake the player at the last camp with both pools refilled. A collapse costs the walk back and
    /// nothing else.
    /// </summary>
    public void RespawnAtCamp()
    {
        // Nothing in the Dream may cost Vitality, so if this fires the bug is upstream.
        if (PocketManager.InsideTheDream)
        {
            GD.PushError(
                "[CampManager] Vitality emptied inside the Dream, which nothing there should be able to do.");
            return;
        }

        // Refill here as well: the fallback destination is not a camp, so arriving there would not do it.
        RestorePools();

        var destination = string.IsNullOrEmpty(ReturnCampRoomId)
            ? GameConfig.StartingRoomId
            : ReturnCampRoomId;

        EventBus.Instance?.EmitNotify(
            "You come to somewhere else, hours later, with less than you set out with.");

        NavigationManager.Instance?.GoToRoom(destination);
    }

    // ---- Persistence -----------------------------------------------------

    /// <summary>
    /// Restore the return point without announcing it or refilling anything. Also marks that camp as found,
    /// for saves that predate travel.
    /// </summary>
    public void ImportReturnCamp(string roomId)
    {
        ReturnCampRoomId = roomId ?? "";
        MarkFound(ReturnCampRoomId);
    }

    public void ResetAll() => ReturnCampRoomId = "";
}
