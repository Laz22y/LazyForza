using LazyForza.Seasonal;
using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using LazyForza.SeasonalPreview;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace LazyForza.SeasonalPreview.Tests;

[TestClass]
public sealed class RefreshTransitionTests
{
    [TestMethod]
    public void ReplacesDataOnlyWhileHiddenThenRevealsIt() => InWindow((_, host) =>
    {
        var old = new TextBlock { Text = "old" }; host.Children.Add(old);
        var refresh = new RefreshTransition(host, () => true);
        double? opacityAtCommit = null;
        refresh.Replace(() =>
        {
            opacityAtCommit = host.Opacity;
            host.Children.Clear(); host.Children.Add(new TextBlock { Text = "new" });
        });
        Assert.AreSame(old, host.Children[0]);
        Assert.IsNull(opacityAtCommit);
        PumpUntil(() => !refresh.IsBusy);
        Assert.AreEqual(0d, opacityAtCommit);
        Assert.AreEqual("new", ((TextBlock)host.Children[0]).Text);
        Assert.AreEqual(1d, host.Opacity);
    });

    [TestMethod]
    public void RapidRequestsKeepOnlyLatestAndCanInterruptEntry() => InWindow((_, host) =>
    {
        var refresh = new RefreshTransition(host, () => true);
        var shown = new List<string>();
        refresh.Replace(() => shown.Add("skipped"));
        refresh.Replace(() => shown.Add("first"));
        PumpUntil(() => shown.Count == 1);
        Assert.IsTrue(refresh.IsBusy);
        refresh.Replace(() => shown.Add("also skipped"));
        refresh.Replace(() => shown.Add("last"));
        PumpUntil(() => !refresh.IsBusy);
        CollectionAssert.AreEqual(new[] { "first", "last" }, shown);
        Assert.AreEqual(1d, host.Opacity);
    });

    [TestMethod]
    public void UnloadCancelsClockAndReloadAppliesPendingContent() => InWindow((window, host) =>
    {
        var refresh = new RefreshTransition(host, () => true);
        var commits = 0;
        refresh.Replace(() => { Assert.AreEqual(0d, host.Opacity); commits++; });
        window.Content = null;
        PumpUntil(() => !host.IsLoaded);
        Assert.IsFalse(refresh.IsBusy);
        Assert.AreEqual(0, commits);
        window.Content = host;
        PumpUntil(() => host.IsLoaded);
        Assert.AreEqual(1, commits);
        Assert.AreEqual(1d, host.Opacity);
        Assert.IsFalse(refresh.IsBusy);
    });

    [TestMethod]
    public void ReducedMotionCommitsOnceWithoutLeavingContentHidden() => InWindow((_, host) =>
    {
        var refresh = new RefreshTransition(host, () => false);
        var commits = 0;
        refresh.Replace(() => { Assert.AreEqual(0d, host.Opacity); commits++; });
        Assert.AreEqual(1, commits);
        Assert.AreEqual(1d, host.Opacity);
        Assert.IsFalse(refresh.IsBusy);
    });

    internal static void InWindow(Action<Window, Grid> check)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            var host = new Grid();
            var window = new Window { Content = host, Width = 400, Height = 100, Left = -20000, Top = -20000, ShowActivated = false, ShowInTaskbar = false };
            try { window.Show(); PumpUntil(() => host.IsLoaded); check(window, host); }
            catch (Exception ex) { failure = ex; }
            finally { window.Close(); Dispatcher.CurrentDispatcher.InvokeShutdown(); }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA); thread.Start();
        Assert.IsTrue(thread.Join(TimeSpan.FromSeconds(8)), "WPF transition did not settle.");
        if (failure != null) ExceptionDispatchInfo.Capture(failure).Throw();
    }

    internal static void PumpUntil(Func<bool> done)
    {
        if (done()) return;
        var frame = new DispatcherFrame();
        var deadline = DateTime.UtcNow.AddSeconds(3);
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(10) };
        timer.Tick += (_, _) => { if (done() || DateTime.UtcNow >= deadline) frame.Continue = false; };
        timer.Start();
        try { Dispatcher.PushFrame(frame); }
        finally { timer.Stop(); }
        Assert.IsTrue(done(), "WPF transition timed out.");
    }
}
