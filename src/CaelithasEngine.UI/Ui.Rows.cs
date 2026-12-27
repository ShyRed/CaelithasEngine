using Brutal.ImGuiApi;
using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;

namespace CaelithasEngine.UI;

// An area of fixed height that scrolls: ImGui's child window with its border taken out of nav, so focus walks in and out of it
// as if its controls were the Screen's own.
public sealed unsafe partial class Ui
{
    private bool _inRows;

    // Whether this Frame's Screen has an area.
    private bool _hasRows;

    /// <summary>An area <paramref name="rows"/> rows tall for any controls: those that don't fit scroll. So a Screen can take more of
    /// them and nothing below moves.</summary>
    /// <remarks>Focus walks in and out as over any controls, and scrolls to what it lands on; the mouse has the wheel. The
    /// controls drawn until the result is disposed of are in the area. One area can't hold another, nor a
    /// <see cref="List"/> or a <see cref="LongText"/>, which scroll by themselves.</remarks>
    /// <param name="label">Names the area and isn't drawn. Give each page its own, or one opens scrolled as far as the last.</param>
    /// <param name="rows">How many rows show at once.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="rows"/> isn't above 0.</exception>
    /// <exception cref="InvalidOperationException">An area is open already.</exception>
    /// <example>
    /// <code>
    /// using (ui.Rows("sound", 4))
    /// {
    ///     ui.Slider("Music", ref _music, 0, 1);
    ///     ui.Slider("Voices", ref _voices, 0, 1);
    /// }
    /// </code>
    /// </example>
    [HotPath]
    public RowsArea Rows(ReadOnlySpan<char> label, int rows)
    {
        UseWhileDrawing();
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(rows);
        if (_inRows)
        {
            throw new InvalidOperationException("Rows can't lie in Rows: dispose of the first area before the next.");
        }

        (_inRows, _hasRows) = (true, true);
        var row = Px(_skin.Metrics.RowHeight);
        var spacing = Px(_skin.Metrics.Spacing);
        // Room for the focus ring; less below, or a line of the next row shows there.
        var padding = Px(_skin.Metrics.FocusWidth) * 2f;
        ImGui.SetCursorPosX(_columnX);
        var size = (float2?)new float2(_columnWidth, (rows * row) + ((rows - 1) * spacing) + (1.6f * padding));
        var area = new RowsArea(this, _columnX, _columnWidth);
        var windowPadding = new float2(padding, padding);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, in windowPadding);
        var isInView = ImGui.BeginChild(label, in size, ImGuiChildFlags.NavFlattened | ImGuiChildFlags.AlwaysUseWindowPadding, ImGuiWindowFlags.None);
        ImGui.PopStyleVar(1);
        if (!isInView)
        {
            // Out of view. Its controls are drawn all the same, clipped, as they would answer for the control before them.
            ImGui.Internal.GetCurrentWindow().SkipItems = false;
        }

        _columnX = padding;
        _columnWidth = ImGui.GetContentRegionAvail().X;
        return area;
    }

    private void EndRows(float columnX, float columnWidth)
    {
        if (!_inRows)
        {
            return;
        }

        ImGui.EndChild();
        (_columnX, _columnWidth, _inRows) = (columnX, columnWidth, false);
    }

    /// <summary>An open area of <see cref="Rows"/>; disposing of it ends the area.</summary>
    public readonly ref struct RowsArea
    {
        private readonly Ui _ui;
        private readonly float _columnX;
        private readonly float _columnWidth;

        internal RowsArea(Ui ui, float columnX, float columnWidth) => (_ui, _columnX, _columnWidth) = (ui, columnX, columnWidth);

        /// <summary>Ends the area.</summary>
        public void Dispose() => _ui?.EndRows(_columnX, _columnWidth);
    }
}
