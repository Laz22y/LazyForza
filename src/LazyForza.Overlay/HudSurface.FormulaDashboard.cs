using System.Globalization;
using System.Windows;
using System.Windows.Media;
using LazyForza.Domain;
using LazyForza.Modules.Dashboard;

namespace LazyForza.Overlay;

internal sealed partial class HudSurface
{
    private static readonly Geometry FormulaDashboardOutline = FormulaGeometry(
        "M 74,181 L 112,95 Q 120,78 140,78 L 1360,78 Q 1380,78 1388,95 L 1426,181 Q 1432,192 1427,204 L 1398,357 Q 1394,376 1374,376 L 126,376 Q 106,376 102,357 L 73,204 Q 68,192 74,181 Z");
    private static readonly Brush FormulaDashboardGlass = FrozenLinearGradient(
        [new(Color.FromArgb(0x9E, 0x0B, 0x12, 0x19), 0), new(Color.FromArgb(0x80, 0x0A, 0x11, 0x18), .45),
         new(Color.FromArgb(0xA6, 0x08, 0x10, 0x17), .90), new(Color.FromArgb(0x7A, 0x08, 0x10, 0x17), 1)], new(0, 0), new(0, 1));
    private static readonly Brush FormulaDashboardGlassEdge = BrushOf(0xA0, 0xB2, 0xC4, .18);
    private static readonly Brush FormulaDashboardSecondary = BrushOf(0xB6, 0xC0, 0xCB);
    private static readonly Geometry[] FormulaRpmLeds = Enumerable.Range(0, 12).Select(index =>
    {
        var x = 458 + index * 49;
        return FormulaGeometry(FormattableString.Invariant($"M {x + 9},25 L {x + 41},25 Q {x + 45},25 {x + 43},29 L {x + 37},41 Q {x + 36},44 {x + 32},44 L {x + 1},44 Q {x - 2},44 {x},40 L {x + 6},28 Q {x + 7},25 {x + 9},25 Z"));
    }).ToArray();
    private static readonly Brush FormulaLedOff = BrushOf(0x3E, 0x4A, 0x58, .65);
    private static readonly Brush FormulaSteeringTrack = BrushOf(0x7B, 0x89, 0x98, .7);

    private void DrawFormulaDashboard(DrawingContext dc, DashboardHudState state, OverlayLayout layout)
    {
        if (ActualWidth <= 0 || ActualHeight <= 0) return;
        dc.PushTransform(new ScaleTransform(ActualWidth / 1500, ActualHeight / 380));
        var widgets = layout.DashboardWidgets ?? DashboardWidgetLayoutSettings.Default;
        dc.DrawGeometry(FormulaDashboardGlass, FrozenPen(FormulaDashboardGlassEdge, .8), FormulaDashboardOutline);

        DrawWidget(DashboardWidgetKind.RpmArc, () =>
        {
            var ratio = double.IsFinite(state.Rpm) && state.MaxRpm > 0 ? Math.Clamp(state.Rpm / state.MaxRpm, 0, 1) : 0;
            var lit = (int)Math.Ceiling(ratio * 12);
            for (var index = 0; index < 12; index++)
            {
                var color = index >= lit ? FormulaLedOff
                    : index < 4 ? FormulaGreen : index < 7 ? FormulaRed : FormulaPurple;
                dc.DrawGeometry(color, null, FormulaRpmLeds[index]);
            }
        });
        DrawWidget(DashboardWidgetKind.SpeedGear, () =>
        {
            FormulaText(dc, state.GearDisplay, new(650, 120, 200, 194), 280, FormulaWhite, protect: true);
            FormulaText(dc, state.SpeedKph.ToString(CultureInfo.InvariantCulture), new(1055, 101, 233, 86), 116, FormulaWhite,
                alignment: TextAlignment.Right, alignBottom: true, protect: true);
            FormulaText(dc, "km/h", new(1307, 150, 95, 37), 34, FormulaDashboardSecondary, false, true, TextAlignment.Left, true, true);
            DrawFormulaShiftIndex(dc, 95, true, layout.ShowShiftIndicators && state.UpshiftCueActive);
            DrawFormulaShiftIndex(dc, 334, false, layout.ShowShiftIndicators && state.DownshiftCueActive);
        });
        DrawWidget(DashboardWidgetKind.EngineOutput, () =>
        {
            FormulaText(dc, Math.Max(0, state.Rpm).ToString("0", CultureInfo.InvariantCulture), new(112, 101, 246, 86), 116, FormulaWhite,
                alignment: TextAlignment.Right, alignBottom: true, protect: true);
            FormulaText(dc, "RPM", new(377, 150, 102, 37), 34, FormulaDashboardSecondary, false, true, TextAlignment.Left, true, true);
            GroupRule(1020, 1388, DashboardWidgetKind.ClassBadge, 112);
            DrawOutput(1020, "POWER", DashboardDisplayValues.NonNegativeOutput(state.PowerKw), "kW");
            DrawOutput(1222, "TORQUE", DashboardDisplayValues.NonNegativeOutput(state.TorqueNm), "N·m");
            FormulaLine(dc, 1202, 252, 1202, 338, FormulaRule, .9);
        });
        DrawWidget(DashboardWidgetKind.Tires, () =>
        {
            GroupRule(112, 480, DashboardWidgetKind.Tires, 74, DashboardWidgetKind.Tires);
            FormulaText(dc, "TYRES", new(259, 212, 74, 20), 21, FormulaDashboardSecondary, false, false, protect: true);
            Wheel(112, 246, state.TireTemperatureCelsius.FrontLeft, state.GripUi.FrontLeft);
            Wheel(302, 246, state.TireTemperatureCelsius.FrontRight, state.GripUi.FrontRight);
            Wheel(112, 307, state.TireTemperatureCelsius.RearLeft, state.GripUi.RearLeft);
            Wheel(302, 307, state.TireTemperatureCelsius.RearRight, state.GripUi.RearRight);
        });
        DrawWidget(DashboardWidgetKind.Pedals, () =>
        {
            Pedal(535, state.Brake, "BRAKE", FormulaRed);
            Pedal(900, state.Throttle, "THROTTLE", FormulaGreen);
        });
        DrawWidget(DashboardWidgetKind.ClassBadge, () =>
        {
            var label = PerformanceClassCatalog.Resolve(state.CarClass, state.PerformanceIndex);
            var className = PerformanceClassCatalog.Name(label);
            var color = ClassBrush(className);
            dc.DrawRoundedRectangle(BrushOf(0x05, 0x0B, 0x13, .94), null, new(1148, 208, 112, 30), 5, 5);
            dc.DrawRoundedRectangle(BrushWithOpacity(color, .16), null, new(1152, 211, 36, 24), 3, 3);
            FormulaText(dc, className, new(1156, 212, 28, 22), 27, color, true, false);
            FormulaText(dc, state.PerformanceIndex.ToString(CultureInfo.InvariantCulture), new(1198, 211, 54, 24), 28,
                FormulaWhite, true, false);
        });
        DrawWidget(DashboardWidgetKind.Steering, () =>
        {
            var steering = double.IsFinite(state.Steering) ? Math.Clamp(state.Steering, -1, 1) : 0;
            var x = 750 + steering * 120;
            dc.DrawRoundedRectangle(BrushOf(0x04, 0x09, 0x0F, .70), null, new(624, 350, 252, 23), 5, 5);
            dc.DrawRoundedRectangle(FormulaSteeringTrack, null, new(630, 360, 240, 4), 2, 2);
            for (var tick = 0; tick <= 4; tick++)
                if (tick != 2) FormulaLine(dc, 630 + tick * 60, 357, 630 + tick * 60, 367, FormulaSteeringTrack, 1.2);
            FormulaLine(dc, 750, 354, 750, 370, FormulaMuted, 1.5);
            if (Math.Abs(steering) > .001)
                dc.DrawRoundedRectangle(FormulaTeal, null, new(Math.Min(750, x), 360, Math.Abs(x - 750), 4), 2, 2);
            dc.DrawRoundedRectangle(FormulaWhite, null, new(x - 3, 355, 6, 14), 2, 2);
        });
        dc.Pop();

        void DrawWidget(DashboardWidgetKind widget, Action draw)
        {
            if (!BeginDashboardWidget(dc, 1500, 380, widgets, widget, out var translated)) return;
            draw();
            EndDashboardWidget(dc, translated);
        }
        void GroupRule(double left, double right, DashboardWidgetKind caption, double captionWidth,
            DashboardWidgetKind ownerKind = DashboardWidgetKind.EngineOutput)
        {
            var header = widgets.Get(caption);
            var owner = widgets.Get(ownerKind);
            if (header.IsVisible && Math.Abs(header.OffsetX - owner.OffsetX) < 1e-9 && Math.Abs(header.OffsetY - owner.OffsetY) < 1e-9)
            {
                var middle = (left + right) / 2;
                FormulaLine(dc, left, 222, middle - captionWidth / 2 - 14, 222);
                FormulaLine(dc, middle + captionWidth / 2 + 14, 222, right, 222);
            }
            else FormulaLine(dc, left, 222, right, 222);
        }
        void DrawOutput(double x, string name, double number, string unit)
        {
            FormulaText(dc, number.ToString("0", CultureInfo.InvariantCulture), new(x, 248, 110, 51), 71, FormulaWhite,
                alignment: TextAlignment.Right, alignBottom: true, protect: true);
            FormulaText(dc, unit, new(x + 121, 275, 58, 24), 26, FormulaDashboardSecondary, false, false, TextAlignment.Left, true, true);
            FormulaText(dc, name, new(x, 317, 166, 24), 25, FormulaDashboardSecondary, false, false, alignBottom: true, protect: true);
        }
        void Wheel(double x, double y, double temperature, double grip)
        {
            dc.DrawRoundedRectangle(null, FrozenPen(FormulaMuted, 1.3), new(x, y, 25, 38), 8, 8);
            FormulaText(dc, double.IsFinite(temperature) ? temperature.ToString("0.0°", CultureInfo.InvariantCulture) : "—",
                new(x + 40, y + 6, 80, 27), 30, FormulaWhite, false, false, TextAlignment.Left, true, true);
            FormulaText(dc, double.IsFinite(grip) ? grip.ToString("0.00", CultureInfo.InvariantCulture) : "—",
                new(x + 124, y + 6, 54, 27), 30, FormulaWhite, false, false, TextAlignment.Left, true, true);
        }
        void Pedal(double x, double input, string name, Brush color)
        {
            input = double.IsFinite(input) ? Math.Clamp(input, 0, 1) : 0;
            FormulaText(dc, input.ToString("0%", CultureInfo.InvariantCulture), new(x - 6, 103, 77, 30), 34, FormulaWhite, false, false, alignBottom: true, protect: true);
            var bounds = new Rect(x, 155, 65, 151);
            var clip = new RectangleGeometry(bounds, 9, 9);
            dc.DrawRoundedRectangle(BrushOf(0x07, 0x0D, 0x14, .8), FrozenPen(BrushWithOpacity(color, .65), 1), bounds, 9, 9);
            dc.PushClip(clip);
            dc.DrawRectangle(color, null, new(x + 1, bounds.Bottom - input * (bounds.Height - 2) - 1, 63, input * (bounds.Height - 2)));
            dc.Pop();
            for (var index = 1; index < 4; index++) FormulaLine(dc, x + 15, bounds.Top + index * bounds.Height / 4, x + 50, bounds.Top + index * bounds.Height / 4, FormulaRule, .75);
            FormulaText(dc, name, new(x - 20, 323, 105, 21), 23, FormulaDashboardSecondary, false, false, alignBottom: true, protect: true);
        }
    }

    private void DrawFormulaShiftIndex(DrawingContext dc, double y, bool up, bool active)
    {
        var color = active ? up ? FormulaTeal : FormulaAmber : FormulaDim;
        var middle = 750d;
        var gap = active ? 24 : 0;
        var direction = up ? -1 : 1;
        FormulaLine(dc, 658, y + direction * -5, 665, y, color, active ? 2 : 1.3);
        FormulaLine(dc, 665, y, middle - gap, y, color, active ? 2 : 1.3);
        FormulaLine(dc, middle + gap, y, 835, y, color, active ? 2 : 1.3);
        FormulaLine(dc, 835, y, 842, y + direction * -5, color, active ? 2 : 1.3);
        if (active) FormulaText(dc, up ? "UP" : "DN", new(middle - 22, y - 11, 44, 22), 23, color, protect: true);
    }

}
