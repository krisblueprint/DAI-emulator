using DAI.Emulator.Core;
using Xunit;
namespace DAI.Emulator.Tests;
public class DaiRomFolderTests {
    private static string Hex(int length,int fill){
        // Intel HEX records of 16 bytes
        var text=new System.Text.StringBuilder();
        for(int a=0;a<length;a+=16){
            var rec=new byte[]{16,(byte)(a>>8),(byte)a,0}.Concat(Enumerable.Repeat((byte)fill,16)).ToArray();
            text.Append(':').Append(Convert.ToHexString(rec)).Append(Convert.ToHexString(new[]{(byte)-rec.Sum(b=>b)})).Append("\r\n");
        }
        return text.Append(":00000001FF\r\n").ToString();
    }
    private static DaiRomFile F(string name,byte[] data)=>new(name,data);
    [Fact] public void SortsByContentWhateverTheNames(){
        var found=DaiRomFolderContents.Classify(new[]{
            F("a.bin",new byte[8192]),
            F("b.hex",System.Text.Encoding.ASCII.GetBytes(Hex(8192,0x12))),
            F("c.dat",Enumerable.Repeat((byte)7,8192).ToArray()),
            F("font.hex",System.Text.Encoding.ASCII.GetBytes(Hex(2048,0x0F))),
            F("leesmij.txt",System.Text.Encoding.ASCII.GetBytes("Zet de ROM's in deze map.")),
            F("leeg.bin",Array.Empty<byte>())});
        Assert.Equal(new[]{"a.bin","b.hex","c.dat"},found.Chips.Select(c=>c.Name).ToArray());
        Assert.Equal(0x12,found.Chips[1].Data[0]);
        Assert.Equal(new[]{"font.hex"},found.CharacterRoms.Select(c=>c.Name).ToArray());
        Assert.Equal(4096,found.CharacterRoms[0].Data.Length);
        Assert.Equal(0x0F,found.CharacterRoms[0].Data[0]);
    }
    [Fact] public void AFourKilobyteBinaryIsACharacterRom(){
        var found=DaiRomFolderContents.Classify(new[]{F("nch.bin",Enumerable.Repeat((byte)1,4096).ToArray())});
        Assert.Empty(found.Chips);Assert.Equal(1,found.CharacterRoms.Count);
    }
    [Fact] public void AnEmptyFolderHasNothing(){
        var found=DaiRomFolderContents.Classify(Array.Empty<DaiRomFile>());
        Assert.Empty(found.Chips);Assert.Empty(found.CharacterRoms);
    }
}
