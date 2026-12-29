using Godot;
using Unrendered.Core;
using Unrendered.Dream;
using Unrendered.Managers;

namespace Unrendered.World;

/// <summary>Shows a pocket's 3D scene over the 2D Waking world, and frees it afterwards.</summary>
public partial class PocketHost : Control
{
    private Node _live;
    private string _liveScenePath = "";
    private DreamVerbHold _verbs;
    private DreamAuthorLight _authorLight;

    /// <summary>The room view to hide while a pocket is up.</summary>
    private RoomView _roomView;

    /// <summary>Whether a pocket scene is instantiated right now.</summary>
    public bool SceneLoaded => _live != null;

    /// <summary>Which scene is up, or "".</summary>
    public string LoadedScenePath => _liveScenePath;

    /// <summary>Whether the verb poller is attached right now.</summary>
    public bool VerbInputLive => _verbs != null;

    /// <summary>The pocket's debug flood light, or null when no pocket is up.</summary>
    public DreamAuthorLight AuthorLight => _authorLight;

    public void Bind(RoomView roomView) => _roomView = roomView;

    public override void _Ready()
    {
        Name = "PocketHost";
        MouseFilter = MouseFilterEnum.Ignore;
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        Visible = false;

        var bus = EventBus.Instance;
        if (bus == null) return;

        bus.PocketEntered += OnPocketEntered;
        bus.PocketLeft += OnPocketLeft;
    }

    public override void _ExitTree()
    {
        var bus = EventBus.Instance;
        if (bus == null) return;

        bus.PocketEntered -= OnPocketEntered;
        bus.PocketLeft -= OnPocketLeft;
    }

    // ---- Loading and freeing ---------------------------------------------

    private void OnPocketEntered(string pocketId)
    {
        // An earlier subscriber may have left the pocket already, so ask the manager.
        var manager = PocketManager.Instance;
        if (manager == null || manager.CurrentPocketId != pocketId) return;

        var pocket = manager.GetPocket(pocketId);
        if (pocket == null) return;

        // Before the scene check, so that a pocket with no geometry still has verbs.
        AttachVerbInput();
        AttachAuthorLight();

        if (string.IsNullOrEmpty(pocket.ScenePath))
        {
            // A pocket with no scene is still a pocket as far as every rule is concerned.
            ShowPocket();
            return;
        }

        if (!ResourceLoader.Exists(pocket.ScenePath))
        {
            // A typo in authored data, which would otherwise show up as a black screen.
            GD.PushError($"[PocketHost] Pocket '{pocketId}' names a scene that is not there: {pocket.ScenePath}");
            ShowPocket();
            return;
        }

        var scene = ResourceLoader.Load<PackedScene>(pocket.ScenePath);
        if (scene == null)
        {
            GD.PushError($"[PocketHost] Pocket '{pocketId}' scene failed to load: {pocket.ScenePath}");
            ShowPocket();
            return;
        }

        _live = scene.Instantiate();
        _liveScenePath = pocket.ScenePath;
        AddChild(_live);

        SetViewportsRendering(true);
        ShowPocket();
    }

    private void OnPocketLeft(string pocketId, bool completed)
    {
        // Stop rendering before freeing, so that the last frame of a freed viewport is never drawn.
        SetViewportsRendering(false);

        // The light before the verbs, and both before the geometry, because the light restores the nodes it
        // changed.
        DetachAuthorLight();
        DetachVerbInput();

        if (_live != null)
        {
            // Removed before freeing, so that re-entering in the same frame does not find the old scene
            // still attached.
            RemoveChild(_live);
            _live.QueueFree();
            _live = null;
        }

        _liveScenePath = "";

        Visible = false;
        if (_roomView != null) _roomView.Visible = true;
    }

    // ---- The verb poller -------------------------------------------------

    /// <summary>Add a <see cref="DreamVerbHold"/>, so that the verb keys work in every pocket.</summary>
    private void AttachVerbInput()
    {
        if (_verbs != null) return;

        _verbs = new DreamVerbHold();
        AddChild(_verbs);
    }

    /// <summary>Remove the verb poller.</summary>
    private void DetachVerbInput()
    {
        if (_verbs == null) return;

        // Removed before freeing, for the same reason as the scene.
        RemoveChild(_verbs);
        _verbs.QueueFree();
        _verbs = null;
    }

    // ---- The debug flood light -------------------------------------------

    /// <summary>
    /// Add a <see cref="DreamAuthorLight"/>, so that every pocket can be lit while it is being built.
    /// </summary>
    private void AttachAuthorLight()
    {
        if (_authorLight != null) return;

        _authorLight = new DreamAuthorLight();
        AddChild(_authorLight);
    }

    /// <summary>Remove the flood light.</summary>
    private void DetachAuthorLight()
    {
        if (_authorLight == null) return;

        // Removed before freeing, for the same reason as the scene.
        RemoveChild(_authorLight);
        _authorLight.QueueFree();
        _authorLight = null;
    }

    private void ShowPocket()
    {
        Visible = true;

        // Hidden, so that the Waking screen takes no input. Hotspots are Controls and follow their parent.
        if (_roomView != null) _roomView.Visible = false;
    }

    /// <summary>
    /// Turn the pocket's <c>SubViewport</c>s on and off. A hidden <c>SubViewport</c> keeps rendering, so
    /// hiding is not enough.
    /// </summary>
    private void SetViewportsRendering(bool on)
    {
        if (_live == null) return;

        foreach (var viewport in FindViewports(_live))
            viewport.RenderTargetUpdateMode = on
                ? SubViewport.UpdateMode.WhenVisible
                : SubViewport.UpdateMode.Disabled;
    }

    /// <summary>Every <c>SubViewport</c> in a pocket, at any depth.</summary>
    private static System.Collections.Generic.List<SubViewport> FindViewports(Node root)
    {
        var found = new System.Collections.Generic.List<SubViewport>();
        if (root is SubViewport viewport) found.Add(viewport);

        foreach (var child in root.GetChildren())
            found.AddRange(FindViewports(child));

        return found;
    }
}
