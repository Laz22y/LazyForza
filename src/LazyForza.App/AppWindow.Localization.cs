namespace LazyForza.App;

internal partial class AppWindow
{
    partial void LocalizeTitleOnLoad() => Loaded += (_, _) => Title = AppLocalization.Literal(Title);
}
