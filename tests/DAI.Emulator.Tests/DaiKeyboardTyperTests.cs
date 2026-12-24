using DAI.Emulator.Core;
using Xunit;

namespace DAI.Emulator.Tests;

public class DaiKeyboardTyperTests
{
    private static List<string> Run(string text, DaiKeyboardMatrix kb, int frames = 400)
    {
        var typer = new DaiKeyboardTyper();
        typer.Enqueue(text);
        var seen = new List<string>();
        string last = "";
        for (int f = 0; f < frames; f++)
        {
            typer.Step(kb);
            string now = string.Join(",", kb.PressedKeys().Select(k => $"{k.Row}{k.Column}"));
            if (now != last) { seen.Add(now); last = now; }
        }
        return seen;
    }

    [Fact]
    public void CapitalIsTypedWithoutShiftAndLowercaseWithShift()
    {
        Assert.Equal(new[] { "12", "" }, Run("A", new DaiKeyboardMatrix()).ToArray());          // A is row 1 column 2
        var seen = Run("a", new DaiKeyboardMatrix());
        Assert.Equal(4, seen.Count); Assert.Equal("76", seen[0]);
    }

    [Fact]
    public void ShiftedSymbolPressesShiftFirstAndReleasesItLast()
    {
        var seen = Run("\"", new DaiKeyboardMatrix());            // shift + 2
        Assert.Equal(4, seen.Count);
        Assert.Equal("76", seen[0]);                              // shift first
        Assert.Contains("76", seen[1]); Assert.Contains(",", seen[1]);   // then the key together with shift
        Assert.Equal("", seen[^1]);
    }

    [Fact]
    public void SameLetterTwiceNeedsAReleaseBetween()
    {
        var seen = Run("AA", new DaiKeyboardMatrix());
        Assert.Equal(new[] { "12", "", "12", "" }, seen.ToArray());
    }

    [Fact]
    public void CrLfIsOneEnterAndUnknownCharactersAreSkipped()
    {
        var typer = new DaiKeyboardTyper();
        typer.Enqueue("\u00e9\r\n");
        Assert.Equal(1, typer.Remaining);
        typer.Clear(new DaiKeyboardMatrix());
        Assert.False(typer.Busy);
    }
}
