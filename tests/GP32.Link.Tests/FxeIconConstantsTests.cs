using GP32.Link.Core.Fxe;
using Xunit;

namespace GP32.Link.Tests;

public sealed class FxeIconConstantsTests
{
    [Fact]
    public void PaletteLength_MatchesTheExposedPalette()
    {
        Assert.Equal(FxeIcon.PaletteColors * 3, FxeIcon.PaletteLength);
        Assert.Equal(FxeIcon.PaletteLength, FxeIcon.Palette.Length);
    }
}
