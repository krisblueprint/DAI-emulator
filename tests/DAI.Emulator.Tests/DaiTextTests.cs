using DAI.Emulator.Core;
using Xunit;

namespace DAI.Emulator.Tests;

public class DaiTextTests
{
    [Fact]
    public void Translates_fixed_and_variable_texts()
    {
        Assert.Equal("Rewind", DaiText.Tr("Terugspoelen", DaiLanguage.English));
        Assert.Equal("Rembobiner", DaiText.Tr("Terugspoelen", DaiLanguage.French));
        Assert.Equal("Terugspoelen", DaiText.Tr("Terugspoelen", DaiLanguage.Dutch));
        Assert.Equal("Load disk 1 (HFE)...", DaiText.Tr("Disk 1 laden (HFE)...", DaiLanguage.English));
        Assert.Equal("Cassette non chargée : Ce n'est pas un fichier WAV.", DaiText.Tr("Cassette niet geladen: Dit is geen WAV-bestand.", DaiLanguage.French));
        Assert.Equal("Onbekende tekst", DaiText.Tr("Onbekende tekst", DaiLanguage.English));
    }

    [Fact]
    public void Every_text_has_three_languages_and_equal_placeholders()
    {
        foreach (var nl in DaiText.Keys())
        {
            string en = DaiText.Tr(nl, DaiLanguage.English), fr = DaiText.Tr(nl, DaiLanguage.French);
            Assert.False(string.IsNullOrEmpty(en)); Assert.False(string.IsNullOrEmpty(fr));
            for (int i = 0; i < 6; i++) { string ph = "{" + i + "}"; Assert.Equal(nl.Contains(ph), en.Contains(ph)); Assert.Equal(nl.Contains(ph), fr.Contains(ph)); }
        }
    }

    [Fact]
    public void Language_codes_round_trip()
    {
        foreach (var l in new[] { DaiLanguage.English, DaiLanguage.Dutch, DaiLanguage.French }) Assert.Equal(l, DaiText.FromCode(DaiText.Code(l)));
        Assert.Equal(DaiLanguage.English, DaiText.FromCode(null));
    }
}

public class DaiKeyLookupTests
{
    [Fact]
    public void Characters_are_found_on_the_dai_keyboard()
    {
        Assert.True(DaiKeyboardTyper.TryLookup('A', out _, out _, out bool s1)); Assert.False(s1);
        Assert.True(DaiKeyboardTyper.TryLookup('(', out int r, out int c, out bool s2)); Assert.True(s2);
        Assert.True(DaiKeyboardTyper.TryLookup('8', out int r8, out int c8, out _)); Assert.Equal((r8, c8), (r, c));
        Assert.False(DaiKeyboardTyper.TryLookup('@', out _, out _, out _));
    }
}
