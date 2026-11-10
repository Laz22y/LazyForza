using LazyForza.MapCapture;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace LazyForza.MapCapture.Tests;

[TestClass]
public sealed class NativeGameWindowTests
{
    private static NativeGame.WindowCandidate GameWindow(nint handle = 462648) => new(handle, true, 0, "App", 3840, 2160);

    [DataTestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void SelectsMainWindowAlongsideSameSizeFullscreenShade(bool shadeFirst)
    {
        var main = GameWindow();
        var shade = new NativeGame.WindowCandidate(331492, true, 0, "ForzaFullscreenShadeWindow", 3840, 2160);
        var candidates = shadeFirst ? new[] { shade, main } : new[] { main, shade };
        Assert.AreEqual(main.Handle, NativeGame.SelectWindow(candidates));
    }

    [TestMethod]
    public void IgnoresHiddenOwnedAndEmptyHelperWindows()
    {
        var main = GameWindow();
        Assert.AreEqual(main.Handle, NativeGame.SelectWindow([
            main with { Handle = 1, Visible = false }, main with { Handle = 2, Owner = main.Handle },
            main with { Handle = 3, Width = 0 }, main with { Handle = 4, Height = 0 }, main]));
    }

    [TestMethod]
    public void RejectsShadeWithoutGameMainWindow()
    {
        var shade = GameWindow() with { ClassName = "ForzaFullscreenShadeWindow" };
        var error = Assert.ThrowsExactly<InvalidOperationException>(() => NativeGame.SelectWindow([shade]));
        StringAssert.Contains(error.Message, "未找到");
        Assert.ThrowsExactly<InvalidOperationException>(() => NativeGame.SelectWindow([]));
    }

    [TestMethod]
    public void MultipleGameWindowsRemainAmbiguous()
    {
        var error = Assert.ThrowsExactly<InvalidOperationException>(() => NativeGame.SelectWindow([GameWindow(1), GameWindow(2)]));
        StringAssert.Contains(error.Message, "多个");
    }

    [TestMethod]
    public void SelectsSingleWindowWithoutAssumingTitleResolutionOrMainClassName()
    {
        var main = GameWindow() with { ClassName = "GameWindow", Width = 1600, Height = 900 };
        Assert.AreEqual(main.Handle, NativeGame.SelectWindow([main]));
    }
}
