namespace DAI.Emulator.Core;

/// <summary>
/// Connects the logical 8x7 matrix to a parallel input sample.
/// Row-selection and column polarity are configurable because the exact
/// DAI wiring is not yet implemented. This is a diagnostic adapter.
/// </summary>
public sealed class DaiKeyboardScanAdapter
{
    private readonly DaiKeyboardMatrix matrix;
    private readonly Tms5501 controller;
    private int selectedRow;
    public int SelectedRow => selectedRow;
    public bool ActiveLow { get; set; } = true;

    public DaiKeyboardScanAdapter(DaiKeyboardMatrix matrix, Tms5501 controller)
    {
        this.matrix = matrix ?? throw new ArgumentNullException(nameof(matrix));
        this.controller = controller ?? throw new ArgumentNullException(nameof(controller));
        Refresh();
    }

    public void SelectRow(int row)
    {
        if (row is < 0 or > 7) throw new ArgumentOutOfRangeException(nameof(row));
        selectedRow = row;
        Refresh();
    }

    public void SetKey(int row, int column, bool down)
    {
        matrix.SetKey(row, column, down);
        Refresh();
    }

    public void Refresh()
    {
        byte sample = matrix.SampleRow(selectedRow);
        controller.ParallelInput = ActiveLow ? sample : (byte)((~sample & 0x7f) | 0x80);
    }

    public void Reset()
    {
        selectedRow = 0;
        ActiveLow = true;
        matrix.ReleaseAll();
        Refresh();
    }
}
