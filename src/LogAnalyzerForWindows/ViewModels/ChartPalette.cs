using SkiaSharp;

namespace LogAnalyzerForWindows.ViewModels;

/// <summary>
/// Colors of the dashboard charts, by role. The application uses the dark theme
/// (<c>RequestedThemeVariant="Dark"</c> in App.axaml), so text is light.
/// </summary>
internal static class ChartPalette
{
    // Axes and labels
    public static SKColor AxisName { get; } = SKColors.White;
    public static SKColor AxisLabels { get; } = SKColors.LightGray;
    public static SKColor DataLabel { get; } = SKColors.White;

    // Event levels (pie chart)
    public static SKColor Error { get; } = SKColors.Red;
    public static SKColor Warning { get; } = SKColors.Orange;
    public static SKColor Information { get; } = SKColors.DodgerBlue;
    public static SKColor AuditSuccess { get; } = SKColors.LimeGreen;
    public static SKColor AuditFailure { get; } = SKColors.DarkOrange;
    public static SKColor Other { get; } = SKColors.Gray;

    // Series
    public static SKColor Timeline { get; } = SKColors.DodgerBlue;
    public static SKColor TimelineArea { get; } = SKColors.DodgerBlue.WithAlpha(50);
    public static SKColor TimelinePointOutline { get; } = SKColors.White;
    public static SKColor Sources { get; } = SKColors.MediumPurple;
    public static SKColor EventIds { get; } = SKColors.Coral;
    public static SKColor FailedLogons { get; } = SKColors.IndianRed;
}
