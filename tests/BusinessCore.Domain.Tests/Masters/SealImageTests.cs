using BusinessCore.Domain.Common;
using BusinessCore.Domain.Masters;

namespace BusinessCore.Domain.Tests.Masters;

public class SealImageTests
{
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0];
    private static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 0, 0];

    [Fact]
    public void 中身でPNGとJPEGを判定する()
    {
        Assert.Equal("image/png", SealImage.Create(Png).ContentType);
        Assert.Equal("image/jpeg", SealImage.Create(Jpeg).ContentType);
    }

    [Fact]
    public void 画像でない内容は登録できない()
        => Assert.Throws<DomainException>(() => SealImage.Create("<svg onload=alert(1)>"u8.ToArray()));

    [Fact]
    public void 空と大きすぎるファイルは登録できない()
    {
        Assert.Throws<DomainException>(() => SealImage.Create([]));
        var large = new byte[SealImage.MaxBytes + 1];
        Png.CopyTo(large, 0);
        Assert.Throws<DomainException>(() => SealImage.Create(large));
    }
}
