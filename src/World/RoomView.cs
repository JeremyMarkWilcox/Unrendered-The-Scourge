using System.Collections.Generic;
using Godot;
using Unrendered.Core;
using Unrendered.Data;
using Unrendered.Managers;

namespace Unrendered.World;

/// <summary>
/// The one scene that renders every screen. Given a <see cref="RoomData"/>, it builds the backdrop, entity
/// overlays and hotspots, and rebuilds them when world state changes.
/// </summary>
public partial class RoomView : Control
{
    // Static structure, authored in RoomView.tscn.
    private PlaceholderBackdrop _backdrop;
    private TextureRect _photo;
    private Node2D _entityLayer;

    private Control _hotspotLayer;
    private RoomCard _card;
    private ColorRect _fade;

    /// <summary>
    /// Whether this screen has no painted art. Placeholder cues only draw while this is true.
    /// </summary>
    private bool _unpainted = true;

    // Dynamic content, rebuilt per room / per state change.
    private readonly Dictionary<string, EntityOverlay> _overlays = new();
    private readonly List<Hotspot> _hotspots = new();

    private RoomData _room;
    private Tween _fadeTween;

    /// <summary>The room currently on screen.</summary>
    public string DisplayedRoomId => _room?.Id ?? "";

    /// <summary>The hotspot nodes on screen, including shut ones drawn as placeholder cues.</summary>
    public IReadOnlyList<Hotspot> LiveHotspots => _hotspots;

    /// <summary>Whether this screen is drawing placeholder cues.</summary>
    public bool CuesVisible => _unpainted || _showOutlines;

    /// <summary>
    /// Forces the placeholder cues on, for screens that do have art. Rebuilds, because shut hotspots only
    /// exist while cues are on.
    /// </summary>
    public bool ShowHotspotOutlines
    {
        get => _showOutlines;
        set
        {
            if (_showOutlines == value) return;
            _showOutlines = value;
            RebuildHotspots();
        }
    }
    private bool _showOutlines;

    public override void _Ready()
    {
        MouseFilter = MouseFilterEnum.Ignore;

        _backdrop = GetNode<PlaceholderBackdrop>("WorldLayer/Backdrop");
        _photo = GetNode<TextureRect>("WorldLayer/Photo");
        _entityLayer = GetNode<Node2D>("WorldLayer/Entities");

        _hotspotLayer = GetNode<Control>("Hotspots");
        _fade = GetNode<ColorRect>("Fade");

        // Created in code, because it is debug furniture with no layout to tune.
        _card = new RoomCard { Name = "RoomCard" };
        AddChild(_card);
        MoveChild(_card, _fade.GetIndex());

        var bus = EventBus.Instance;
        if (bus == null)
        {
            GD.PushError("[RoomView] EventBus autoload missing.");
            return;
        }

        bus.RoomEntered += OnRoomEntered;
        bus.EntityStateChanged += OnEntityStateChanged;
        bus.WorldFlagChanged += OnWorldFlagChanged;
    }

    public override void _ExitTree()
    {
        var bus = EventBus.Instance;
        if (bus == null) return;

        bus.RoomEntered -= OnRoomEntered;
        bus.EntityStateChanged -= OnEntityStateChanged;
        bus.WorldFlagChanged -= OnWorldFlagChanged;
    }

    // ---- Signal handlers -------------------------------------------------

    private void OnRoomEntered(string roomId)
    {
        // An earlier subscriber may have navigated again, so never paint a room the player has already
        // left.
        if (NavigationManager.Instance?.CurrentRoomId != roomId) return;

        _room = NavigationManager.Instance?.GetRoom(roomId);
        if (_room == null) return;

        BuildEntities();
        RefreshBackdrops();
        RebuildHotspots();
        PlayRoomFade();
    }

    private void OnEntityStateChanged(string entityId, int newState)
    {
        // Overlays refresh themselves from the same signal; only the hit boxes need rebuilding here,
        // because a creature's size changes with its form.
        RefreshBackdrops();
        RebuildHotspots();
    }

    /// <summary>A flag changed, so both the hit boxes and the backdrop may be stale.</summary>
    private void OnWorldFlagChanged(string flag, bool value)
    {
        RefreshBackdrops();
        RebuildHotspots();
    }

    // ---- Backdrop --------------------------------------------------------

    private void RefreshBackdrops()
    {
        if (_room == null) return;

        // Read from the flag and not from MendManager, because content gates on the same flag.
        var cleansed = WorldStateManager.Instance?.GetFlag(Flags.Cleansed(_room.Id)) ?? false;

        var photo = cleansed && _room.WakingBackgroundPurified != null
            ? _room.WakingBackgroundPurified
            : _room.WakingBackground;

        _photo.Texture = photo;
        _photo.Visible = photo != null;
        _backdrop.Visible = photo == null;
        _unpainted = photo == null;

        if (photo == null)
        {
            var style = _room.PlaceholderStyle;

            if (cleansed)
            {
                _backdrop.Configure(style,
                    GameConfig.PurifiedSky, GameConfig.PurifiedMid, GameConfig.PurifiedGround,
                    new Color("#fff3d6"), fog: 0.05f, seedSource: _room.Id);
            }
            else
            {
                _backdrop.Configure(style,
                    GameConfig.WakingSky, GameConfig.WakingMid, GameConfig.WakingGround,
                    GameConfig.WakingFog, fog: 0.35f + _room.BaseCorruption * 0.65f,
                    seedSource: _room.Id);
            }
        }
    }

    // ---- Entities --------------------------------------------------------

    private void BuildEntities()
    {
        foreach (var o in _overlays.Values) o.QueueFree();
        _overlays.Clear();

        if (_room == null) return;

        foreach (var placement in _room.Entities)
        {
            if (placement?.Entity == null || string.IsNullOrEmpty(placement.InstanceId))
            {
                GD.PushWarning($"[RoomView] Room '{_room.Id}' has an incomplete entity placement.");
                continue;
            }

            var overlay = new EntityOverlay { Name = $"E_{placement.InstanceId}" };
            _entityLayer.AddChild(overlay);
            overlay.Setup(placement);
            _overlays[placement.InstanceId] = overlay;
        }
    }

    // ---- Hotspots --------------------------------------------------------

    private void RebuildHotspots()
    {
        foreach (var h in _hotspots)
        {
            h.Activated -= OnHotspotActivated;
            h.QueueFree();
        }
        _hotspots.Clear();

        if (_room == null) return;

        AddAuthoredHotspots();
        AddEntityHotspots();

        // Rebuilt with the hotspots, because its exit list comes from them.
        _card?.Show(_room, _unpainted || _showOutlines);
    }

    /// <summary>
    /// Shut hotspots are only created while placeholder cues are on, drawn dimmed with the flag that holds
    /// them.
    /// </summary>
    private void AddAuthoredHotspots()
    {
        var cueing = _unpainted || _showOutlines;

        foreach (var data in _room.Hotspots)
        {
            if (data == null) continue;

            var available = InteractionService.IsAvailable(data);
            var locked = false;

            if (!available)
            {
                if (!cueing || !IsFlagShut(data)) continue;
                locked = true;
            }

            // Set before AddChild, because _Ready reads Locked.
            var hotspot = new Hotspot
            {
                Name = $"HS_{data.Id}",
                Locked = locked,
                LockedBy = locked ? ShutBy(data) : "",
                ShowCue = _unpainted,
            };
            _hotspotLayer.AddChild(hotspot);
            hotspot.Setup(data);
            hotspot.DebugOutline = _showOutlines;
            if (!locked) hotspot.Activated += OnHotspotActivated;
            _hotspots.Add(hotspot);
        }
    }

    /// <summary>Whether a hotspot is unavailable because a flag gate is shut, rather than spent.</summary>
    private static bool IsFlagShut(HotspotData data)
    {
        var world = WorldStateManager.Instance;

        if (!string.IsNullOrEmpty(data.RequiredFlag) &&
            world?.GetFlag(data.RequiredFlag) != data.RequiredFlagValue)
            return true;

        if (data.RequiredFlags != null)
            foreach (var flag in data.RequiredFlags)
                if (string.IsNullOrEmpty(flag) || world?.GetFlag(flag) != true)
                    return true;

        return false;
    }

    /// <summary>The name of the first unmet flag.</summary>
    private static string ShutBy(HotspotData data)
    {
        var world = WorldStateManager.Instance;

        if (!string.IsNullOrEmpty(data.RequiredFlag) &&
            world?.GetFlag(data.RequiredFlag) != data.RequiredFlagValue)
            return data.RequiredFlagValue ? data.RequiredFlag : $"not {data.RequiredFlag}";

        if (data.RequiredFlags != null)
            foreach (var flag in data.RequiredFlags)
            {
                if (string.IsNullOrEmpty(flag)) return "(blank flag)";
                if (world?.GetFlag(flag) != true) return flag;
            }

        return "";
    }

    /// <summary>
    /// Entity hotspots are generated from the overlay's bounds, so they always match the figure.
    /// </summary>
    private void AddEntityHotspots()
    {
        foreach (var (instanceId, overlay) in _overlays)
        {
            var presentation = overlay.Presentation;
            if (presentation is not { Visible: true, Interactable: true }) continue;

            var bounds = overlay.Bounds();

            // Small figures are hard to click; give everything a usable minimum.
            const float minSide = 90f;
            if (bounds.Size.X < minSide || bounds.Size.Y < minSide)
            {
                var centre = bounds.GetCenter();
                var size = new Vector2(Mathf.Max(bounds.Size.X, minSide), Mathf.Max(bounds.Size.Y, minSide));
                bounds = new Rect2(centre - size * 0.5f, size);
            }

            var hotspot = new Hotspot
            {
                Name = $"HS_ENT_{instanceId}",
                EntityInstanceId = instanceId,
                ShowCue = _unpainted,
            };
            _hotspotLayer.AddChild(hotspot);
            hotspot.SetupRect(bounds, presentation.Label, presentation.Verb);
            hotspot.DebugOutline = _showOutlines;
            hotspot.Activated += OnHotspotActivated;
            _hotspots.Add(hotspot);
        }
    }

    // ---- Interaction -----------------------------------------------------

    /// <summary>
    /// Clicks go straight to <see cref="InteractionService"/>. The view holds no game rules.
    /// </summary>
    private void OnHotspotActivated(Hotspot hotspot)
    {
        if (!string.IsNullOrEmpty(hotspot.EntityInstanceId))
            InteractionService.ActivateEntity(hotspot.EntityInstanceId);
        else
            InteractionService.ActivateHotspot(hotspot.Data);
    }

    // ---- Transitions -----------------------------------------------------

    private void PlayRoomFade()
    {
        _fadeTween?.Kill();
        _fade.Color = new Color(0, 0, 0, 1);

        _fadeTween = CreateTween();
        _fadeTween.TweenProperty(_fade, "color:a", 0f, GameConfig.RoomTransitionSeconds);
    }
}
