using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using LazyForza.Analysis;
using LazyForza.App;
using LazyForza.Domain;
using LazyForza.Storage;

namespace LazyForza.IntegrationTests;

[TestClass]
public sealed class MapCalendarInteractionTests
{
    [TestMethod]
    public void CalendarDimsEmptyDaysMonthsAndYearsWithoutBlockingRangeEndpoints() => WpfTestHost.Run(() =>
    {
        AppLocalization.UseLanguage("zh-Hans");
        var selected = new List<DateOnly>();
        var picker = new MapSummaryCalendar(new(2026, 11, 1), 0, selected.Add, (date, mode) => mode switch { 2 => date.Year == 2026, 1 => date.Year == 2026 && date.Month == 11, _ => date == new DateOnly(2026, 11, 1) });
        void Layout() { picker.Measure(new(300, 440)); picker.Arrange(new(0, 0, 300, 440)); picker.UpdateLayout(); }
        Button Find(string name) { Layout(); return Children(picker).OfType<Button>().Single(b => AutomationProperties.GetName(b) == name); }
        void Dim(string name, bool expected) { var button = Find(name); Assert.AreEqual(expected, ReferenceEquals(((TextBlock)button.Content).Foreground, MapSummaryVisuals.Empty)); Assert.IsTrue(button.IsEnabled); }
        Dim("2026-11-01", false); Dim("2026-11-02", true);
        Find("2026-11-02").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Assert.AreEqual(new DateOnly(2026, 11, 2), selected.Single());
        Find("2026年11月").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Dim("2026-10-01", true); Dim("2026-11-01", false);
        Find("2026").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Dim("2025-01-01", true); Dim("2026-01-01", false);
    });
    [TestMethod]
    [DataRow(FootprintPeriod.Day)]
    [DataRow(FootprintPeriod.Week)]
    [DataRow(FootprintPeriod.Month)]
    [DataRow(FootprintPeriod.Year)]
    public void SummaryFlyoutsAndCalendarRemainUsableAtActualWindowSize(FootprintPeriod period)
    {
        var path = Path.Combine(Path.GetTempPath(), "lfz-anchor-" + Guid.NewGuid());
        try
        {
            WpfTestHost.Run(() =>
            {
                AppLocalization.UseLanguage("zh-Hans");
                var directories = new DataDirectoryService(path); directories.EnsureCreated(); using var store = new LazyForzaStore(directories.DatabasePath);
                using var workspace = new MapWorkspace(store, directories, null); Call("BuildSummary");
                var date = new DateTimeOffset(2026, 11, 1, 10, 0, 0, TimeSpan.Zero);
                var records = Enumerable.Range(1, 6).Select(i => new FootprintSummary(Guid.NewGuid(), "fh6-japan", date.AddDays(period == FootprintPeriod.Year ? i - 1 : 0).AddMinutes(i * 10), date.AddDays(period == FootprintPeriod.Year ? i - 1 : 0).AddMinutes(i * 10 + 5), 0, i, 4, 800, 2, 2, 1000, 300, 240, 40, "test.lfzfoot"));
                Call("RenderSummary", FootprintReport.Create(records, FootprintRange.Create(period, new(2026, 11, 1)), new(2026, 11, 10)));
                Layout();
                if (period == FootprintPeriod.Year)
                {
                    // A stretched calendar cell with no text must still paint and remain clickable.
                    var cell = Children(workspace).OfType<Button>().Single(b => AutomationProperties.GetName(b) == "2026-11-01");
                    Assert.IsTrue(cell.IsEnabled); Assert.IsTrue(((Border)cell.Content).ActualHeight >= 10);
                    return;
                }
                var other = Children(workspace).OfType<Button>().Single(b => AutomationProperties.GetName(b) == "其他 3 辆");
                var anchor = other.TranslatePoint(new(0, 0), workspace);
                other.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Layout();
                var host = (Grid)typeof(MapWorkspace).GetField("flyoutHost", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(workspace)!;
                var frame = (Border)host.Children[0]; var popup = frame.TranslatePoint(new(0, 0), workspace);
                var gap = Math.Min(Math.Abs(popup.Y - anchor.Y - other.ActualHeight), Math.Abs(anchor.Y - popup.Y - frame.ActualHeight));
                Assert.IsTrue(gap <= 9, $"Popup must follow the clicked row, gap={gap}."); Assert.IsTrue(popup.Y >= 0 && popup.Y + frame.ActualHeight <= workspace.ActualHeight);
                Assert.IsTrue(popup.X <= anchor.X + other.ActualWidth && popup.X + frame.ActualWidth >= anchor.X);
                void Layout() { workspace.Measure(new(1184, 800)); workspace.Arrange(new(0, 0, 1184, 800)); workspace.UpdateLayout(); }
                void Call(string name, params object[] args) => typeof(MapWorkspace).GetMethods(BindingFlags.Instance | BindingFlags.NonPublic).Single(m => m.Name == name && m.GetParameters().Length == args.Length).Invoke(workspace, args);
            });
        }
        finally { if (Directory.Exists(path)) Directory.Delete(path, true); }
    }
    private static IEnumerable<DependencyObject> Children(DependencyObject parent)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        { var child = VisualTreeHelper.GetChild(parent, i); yield return child; foreach (var nested in Children(child)) yield return nested; }
    }
}
