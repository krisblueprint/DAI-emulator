using Avalonia.Input;

namespace DAI.Emulator.Desktop;

/// <summary>PC key to DAI matrix position (row, column), as in MAME.</summary>
internal static class DaiKeys
{
    private static readonly Key[][] Rows = {
        new[] { Key.D0, Key.D8, Key.Enter, Key.H, Key.P, Key.X, Key.Up },
        new[] { Key.D1, Key.D9, Key.A, Key.I, Key.Q, Key.Y, Key.Down },
        new[] { Key.D2, Key.OemMinus, Key.B, Key.J, Key.R, Key.Z, Key.Left },
        new[] { Key.D3, Key.OemSemicolon, Key.C, Key.K, Key.S, Key.OemQuotes, Key.Right },
        new[] { Key.D4, Key.OemComma, Key.D, Key.L, Key.T, Key.OemOpenBrackets, Key.Tab },
        new[] { Key.D5, Key.OemPlus, Key.E, Key.M, Key.U, Key.Space, Key.LeftCtrl },
        new[] { Key.D6, Key.OemPeriod, Key.F, Key.N, Key.V, Key.Insert, Key.Escape },
        new[] { Key.D7, Key.OemQuestion, Key.G, Key.O, Key.W, Key.Delete, Key.LeftShift } };

    public static bool TryMap(Key key, out int row, out int column)
    {
        if (key == Key.RightShift) key = Key.LeftShift;
        if (key == Key.Back) key = Key.Delete;
        for (row = 0; row < Rows.Length; row++)
        {
            column = Array.IndexOf(Rows[row], key);
            if (column >= 0) return true;
        }
        column = -1;
        return false;
    }
}
