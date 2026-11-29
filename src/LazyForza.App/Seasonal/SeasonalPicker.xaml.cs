using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace LazyForza.Seasonal;

internal sealed partial class SeasonalPicker : ComboBox
{
    internal sealed record Option(object Value, string PrimaryText, string SecondaryText, string ButtonText, string SearchText)
    {
        public string AccessibleName => $"{PrimaryText} {SecondaryText}";
    }

    public double PopupWidth { get; }
    public Visibility SeriesIconVisibility { get; }

    internal SeasonalPicker(IEnumerable<Option> options, string accessibleName, double popupWidth, bool showSeriesIcon = false)
    {
        PopupWidth = popupWidth;
        SeriesIconVisibility = showSeriesIcon ? Visibility.Visible : Visibility.Collapsed;
        InitializeComponent();
        AutomationProperties.SetName(this, accessibleName);
        ItemsSource = options.ToArray();
    }

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        if (GetTemplateChild("PART_Popup") is Popup popup)
            popup.CustomPopupPlacementCallback = (menu, button, _) =>
            [
                new(new Point(button.Width - menu.Width, button.Height + 5), PopupPrimaryAxis.Horizontal),
                new(new Point(button.Width - menu.Width, -menu.Height - 5), PopupPrimaryAxis.Horizontal)
            ];
    }
}
