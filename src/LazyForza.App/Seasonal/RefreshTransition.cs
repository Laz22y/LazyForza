using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace LazyForza.Seasonal;

internal sealed class RefreshTransition
{
    private readonly FrameworkElement target;
    private readonly TranslateTransform offset = new();
    private readonly Func<bool> motionEnabled;
    private Action? pending;
    private bool exiting;
    private int revision;

    public bool IsBusy { get; private set; }
    public event Action<bool>? BusyChanged;

    public RefreshTransition(FrameworkElement target, Func<bool>? motionEnabled = null)
    {
        this.target = target;
        this.motionEnabled = motionEnabled ?? (() => SystemParameters.ClientAreaAnimation);
        target.RenderTransform = offset;
        target.Unloaded += (_, _) => Reset();
        target.Loaded += (_, _) => { if (pending != null) ApplyImmediately(); };
    }

    public void Replace(Action update, bool animate = true)
    {
        pending = update;
        if (!animate || !target.IsLoaded || !motionEnabled()) { ApplyImmediately(); return; }
        // Repeated requests during exit replace the pending update, without restarting the exit.
        if (exiting) return;
        exiting = true;
        SetBusy(true);
        var current = ++revision;
        var duration = TimeSpan.FromMilliseconds(110);
        var ease = new CubicEase { EasingMode = EasingMode.EaseInOut };
        var fade = new DoubleAnimation(0, duration) { EasingFunction = ease };
        fade.Completed += (_, _) => { if (current == revision) Swap(current); };
        target.BeginAnimation(UIElement.OpacityProperty, fade);
        offset.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(-4, duration) { EasingFunction = ease });
    }

    private void Swap(int current)
    {
        // The new tree is never visible at its default opacity, even before the first animation tick.
        target.BeginAnimation(UIElement.OpacityProperty, null); target.Opacity = 0;
        offset.BeginAnimation(TranslateTransform.YProperty, null); offset.Y = 6;
        exiting = false;
        var update = pending; pending = null;
        update?.Invoke();
        if (current != revision) return;
        var duration = TimeSpan.FromMilliseconds(220);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var fade = new DoubleAnimation(1, duration) { EasingFunction = ease };
        fade.Completed += (_, _) => { if (current == revision) Reset(); };
        target.BeginAnimation(UIElement.OpacityProperty, fade);
        offset.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, duration) { EasingFunction = ease });
    }

    private void ApplyImmediately()
    {
        Reset();
        var update = pending; pending = null;
        target.Opacity = 0;
        try { update?.Invoke(); }
        finally { target.Opacity = 1; }
    }

    private void Reset()
    {
        ++revision; exiting = false;
        target.BeginAnimation(UIElement.OpacityProperty, null); target.Opacity = 1;
        offset.BeginAnimation(TranslateTransform.YProperty, null); offset.Y = 0;
        SetBusy(false);
    }

    private void SetBusy(bool value)
    {
        if (IsBusy == value) return;
        IsBusy = value; BusyChanged?.Invoke(value);
    }
}
