using System.Security.Cryptography;
namespace DAI.Emulator.Core;
/// <summary>Logical 24 KiB image: C000-DFFF fixed, then E000-EFFF bank 0,1,2,3.
/// Physical 2364 chip dumps require separate verified conversion.</summary>
public sealed class RomImage {
    public const int Length = 24 * 1024;
    public byte[] Data { get; }
    public string Sha256 { get; }
    private RomImage(byte[] data) { Data=data;Sha256=Convert.ToHexString(SHA256.HashData(data)); }
    public static RomImage Parse(ReadOnlySpan<byte> bytes) {
        if(bytes.Length!=Length)throw new ArgumentException($"Expected {Length} bytes (logical 24 KiB ROM image); received {bytes.Length}.");
        return new RomImage(bytes.ToArray());
    }
}
