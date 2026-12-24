using DAI.Emulator.Core;
using Xunit;
namespace DAI.Emulator.Tests;
public class DaiRomChipsTests {
    private static byte[] Blank()=>Enumerable.Repeat((byte)0xFF,8192).ToArray();
    // Synthetic chips: the fixed chip jumps to a loop that fills the screen memory; IC72 starts with the bank-2 jump table.
    private static (byte[] Fixed,byte[] Low,byte[] High) Chips(){
        var fixedChip=Blank();var low=Blank();var high=Blank();
        new byte[]{0xC3,0x10,0xC0}.CopyTo(fixedChip,0);
        new byte[]{0x21,0xFF,0xBF,0x06,0xC8,0x36,0x55,0x2B,0x05,0xC2,0x15,0xC0,0xC3,0x1C,0xC0}.CopyTo(fixedChip,0x10);
        new byte[]{0xC3,0x00,0xE1}.CopyTo(high,0);
        return (fixedChip,low,high);
    }
    [Fact] public void FindsTheSocketsWhateverTheOrderOfTheFiles(){
        var (fixedChip,low,high)=Chips();var all=new[]{fixedChip,low,high};
        foreach(var order in new[]{new[]{0,1,2},new[]{0,2,1},new[]{1,0,2},new[]{1,2,0},new[]{2,0,1},new[]{2,1,0}}){
            var match=DaiRomChips.Identify(order.Select(i=>all[i]).ToArray());
            Assert.True(match.Verified);
            Assert.Same(fixedChip,match.Ic73);Assert.Same(low,match.Ic71);Assert.Same(high,match.Ic72);
            Assert.Equal(Array.IndexOf(order,0),match.Ic73Source);
            Assert.Equal(Array.IndexOf(order,1),match.Ic71Source);
            Assert.Equal(Array.IndexOf(order,2),match.Ic72Source);
        }
    }
    [Fact] public void KeepsTheGivenOrderWhenNothingBoots(){
        var a=Blank();var b=Blank();var c=Blank();
        var match=DaiRomChips.Identify(new[]{a,b,c});
        Assert.False(match.Verified);
        Assert.Same(a,match.Ic73);Assert.Same(b,match.Ic71);Assert.Same(c,match.Ic72);
    }
    [Fact] public void RejectsWrongChipCount(){
        Assert.Throws<ArgumentException>(()=>DaiRomChips.Identify(new[]{Blank(),Blank()}));
    }
}
