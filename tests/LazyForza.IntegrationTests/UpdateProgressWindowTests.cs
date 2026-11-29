using System.Windows;
using LazyForza.App;

namespace LazyForza.IntegrationTests;

[TestClass]
[DoNotParallelize]
public sealed class UpdateProgressWindowTests
{
    [TestMethod]
    public void UpdateProgressCanOpenBeforeItsOwnerHasBeenShown() => WpfTestHost.Run(() =>
    {
        var owner = new Window { ShowInTaskbar = false, ShowActivated = false };
        UpdateProgressWindow? progress = null;
        try
        {
            Assert.IsFalse(owner.IsVisible);
            progress = new(owner, "1.6.1-preview", canCancel: false)
            {
                ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual, Left = -10000, Top = -10000
            };
            progress.Show();
            Assert.IsTrue(progress.IsVisible);
            Assert.IsFalse(owner.IsVisible, "Preparing the update dialog must not open the main window.");
            progress.Finish();
            Assert.IsFalse(progress.IsVisible);
        }
        finally { progress?.Finish(); owner.Close(); }
    });
}
