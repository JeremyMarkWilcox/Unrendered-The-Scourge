using System.Collections.Generic;
using Godot;
using Unrendered.Core;
using Unrendered.Data;
using Unrendered.Managers;

namespace Unrendered.UI;

/// <summary>
/// The jigsaw for a blight. Opened by <c>Hud</c>; calls <see cref="MendManager.Mend"/> once the board is
/// solved. A wrong click resets the sequence and costs nothing else. The layout lives in
/// <c>scenes/ui/MendPanel.tscn</c>.
/// </summary>
public partial class MendPanel : Control
{
    private Label _title;
    private Label _prompt;
    private Container _partContainer;
    private Button _partTemplate;
    private Label _status;
    private Button _closeButton;

    private HotspotData _blight;
    private readonly List<Button> _parts = new();

    /// <summary>How many steps of <see cref="MendPuzzleData.Solution"/> are done so far.</summary>
    private int _step;

    /// <summary>Brightness of a part that is not seated yet.</summary>
    private const float LooseAlpha = 0.72f;

    // ---- Readouts --------------------------------------------------------

    /// <summary>Whether the board is up.</summary>
    public bool IsOpen => Visible;

    /// <summary>Which blight is on the board, or "" when none.</summary>
    public string BlightId => _blight?.Id ?? "";

    /// <summary>How many part buttons are drawn, not counting the template.</summary>
    public int PartCount => _parts.Count;

    /// <summary>Correct clicks so far.</summary>
    public int Step => _step;

    /// <summary>The line under the board, as drawn.</summary>
    public string StatusText => _status?.Text ?? "";

    public override void _Ready()
    {
        _title = GetNode<Label>("%Title");
        _prompt = GetNode<Label>("%Prompt");
        _partContainer = GetNode<Container>("%PartContainer");
        _partTemplate = GetNode<Button>("%PartTemplate");
        _status = GetNode<Label>("%Status");
        _closeButton = GetNode<Button>("%CloseButton");

        _partTemplate.Visible = false;
        _closeButton.Pressed += Close;
    }

    public override void _ExitTree()
    {
        if (_closeButton != null) _closeButton.Pressed -= Close;
    }

    // ---- Opening and closing ---------------------------------------------

    /// <summary>
    /// Open a blight's board. Refuses when there is nothing to click. Returns whether it opened.
    /// </summary>
    public bool Open(HotspotData blight)
    {
        // Not only Mend hotspots: a major repair is a Station with a board on it.
        if (!MendManager.CarriesABoard(blight)) return false;

        var puzzle = blight.MendPuzzle;
        if (puzzle == null || !puzzle.IsSolvable())
        {
            GD.PushError($"[MendPanel] '{blight.Id}' has no solvable puzzle authored; refusing to open.");
            EventBus.Instance?.EmitNotify("You can see what is wrong with it and no way to put it right. [unauthored puzzle]");
            return false;
        }

        _blight = blight;
        _step = 0;

        _title.Text = string.IsNullOrEmpty(blight.Label) ? "MENDING" : blight.Label.ToUpperInvariant();
        _prompt.Text = puzzle.Prompt;

        Rebuild();
        Visible = true;
        return true;
    }

    public void Close()
    {
        Visible = false;
        _blight = null;
        _step = 0;
    }

    // ---- The board -------------------------------------------------------

    private void Rebuild()
    {
        // Removed before freeing, so that the grid re-flows this frame.
        foreach (var part in _parts)
        {
            _partContainer.RemoveChild(part);
            part.QueueFree();
        }
        _parts.Clear();

        var puzzle = _blight?.MendPuzzle;
        if (puzzle?.Parts == null) return;

        for (var i = 0; i < puzzle.Parts.Length; i++)
        {
            var button = (Button)_partTemplate.Duplicate();
            button.Name = $"Part_{i}";
            button.Visible = true;
            button.Text = puzzle.Parts[i];

            var index = i;
            button.Pressed += () => OnPartPressed(index);

            _partContainer.AddChild(button);
            _parts.Add(button);
        }

        RefreshStatus();
    }

    private void RefreshStatus()
    {
        var puzzle = _blight?.MendPuzzle;
        if (puzzle?.Solution == null) return;

        _status.Text = puzzle.IsOrdered
            ? $"{_step} of {puzzle.Solution.Length} set."
            : "";

        // Seated parts stay lit, which shows the progress on an ordered board.
        for (var i = 0; i < _parts.Count; i++)
        {
            var seated = false;
            for (var s = 0; s < _step; s++)
                if (puzzle.Solution[s] == i) seated = true;

            _parts[i].Modulate = new Color(1f, 1f, 1f, seated ? 1f : LooseAlpha);
        }
    }

    // ---- Clicking --------------------------------------------------------

    private void OnPartPressed(int index)
    {
        var puzzle = _blight?.MendPuzzle;
        if (puzzle?.Solution == null || _step >= puzzle.Solution.Length) return;

        if (puzzle.Solution[_step] != index)
        {
            // A wrong click resets the sequence.
            var wasStarted = _step > 0;
            _step = 0;
            RefreshStatus();

            _status.Text = wasStarted
                ? "That is not what comes next. Begin again."
                : "That one is sound.";
            return;
        }

        _step++;

        if (_step < puzzle.Solution.Length)
        {
            RefreshStatus();
            return;
        }

        // Solved. The manager sets the flag, pays the yield and re-checks the screen.
        var blight = _blight;
        Close();
        MendManager.Mend(blight);
    }

    /// <summary>Click a part by index, for the verifier.</summary>
    public void DebugClickPart(int index)
    {
        if (index >= 0 && index < _parts.Count) OnPartPressed(index);
    }

    /// <summary>
    /// Solve the board by clicking the authored solution in order. Returns whether it closed.
    /// </summary>
    public bool DebugSolve()
    {
        var puzzle = _blight?.MendPuzzle;
        if (puzzle?.Solution == null) return false;

        // Copied first, because the last click closes the panel and clears _blight.
        var solution = (int[])puzzle.Solution.Clone();
        foreach (var step in solution) DebugClickPart(step);

        return !Visible;
    }
}
