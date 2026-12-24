namespace DAI.Emulator.Core;
/// <summary>Physical 8 by 7 DAI keyboard matrix. Logical key positions only.
/// Hardware scan polarity and row-selection wiring must be verified separately.</summary>
public sealed class DaiKeyboardMatrix {
    private readonly bool[,] pressed=new bool[8,7];
    public void SetKey(int row,int column,bool down) {
        Check(row,column);pressed[row,column]=down;
    }
    public bool IsPressed(int row,int column) {Check(row,column);return pressed[row,column];}
    public void ReleaseAll() => Array.Clear(pressed);
    /// <summary>Normalized active-low sample: bits 0..6 represent columns; bit 7 remains high.
    /// This is a diagnostic representation, not yet a confirmed electrical DAI port value.</summary>
    public byte SampleRow(int row) {
        if(row is <0 or >7)throw new ArgumentOutOfRangeException(nameof(row));
        byte value=0xff;
        for(int column=0;column<7;column++)if(pressed[row,column])value=(byte)(value&~(1<<column));
        return value;
    }
    public IReadOnlyList<(int Row,int Column)> PressedKeys() {
        var result=new List<(int,int)>();
        for(int r=0;r<8;r++)for(int c=0;c<7;c++)if(pressed[r,c])result.Add((r,c));
        return result;
    }
    private static void Check(int row,int column) {
        if(row is <0 or >7)throw new ArgumentOutOfRangeException(nameof(row));
        if(column is <0 or >6)throw new ArgumentOutOfRangeException(nameof(column));
    }
}
