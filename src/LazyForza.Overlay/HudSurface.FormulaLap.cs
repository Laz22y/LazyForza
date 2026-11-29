using System.Globalization;
using System.Windows;
using System.Windows.Media;
using LazyForza.Domain;
using LazyForza.Modules.EstateRace;
using LazyForza.Modules.LapAnalysis;

namespace LazyForza.Overlay;

internal sealed partial class HudSurface
{
    private static readonly Geometry FormulaLapOutline = FrozenRoundedRect(new(1, 1, 748, 268), 16);
    private static readonly Geometry FormulaLiveInset = FrozenRoundedRect(new(486, 86, 240, 105), 10);
    private static readonly Geometry FormulaSplitInset = FrozenRoundedRect(new(24, 86, 702, 105), 10);
    private readonly FormulaLapPresentation formulaLapPresentation = new();
    private bool formulaLapAnimation;
    private int formulaSectorIndex = -1;
    private int formulaSectorCount;
    private int formulaPreviousSector;
    private double formulaSectorTransitionAt = double.NegativeInfinity;
    private Guid formulaSectorSession;

    private void DrawLapSkin(DrawingContext dc, LapHudState state, EstateRaceHudState? race, OverlayLayout layout)
    {
        if (kind == HudSurfaceKind.FormulaLap) DrawFormulaLap(dc, state, race, layout);
        else
        {
            formulaLapAnimation = false;
            DrawCumulativeLapDelta(dc, state);
            DrawLapArc(dc, state);
        }
    }

    private void DrawFormulaLap(DrawingContext dc, LapHudState state, EstateRaceHudState? race, OverlayLayout layout)
    {
        if (ActualWidth <= 0 || ActualHeight <= 0) return;
        var now = monotonicSeconds?.Invoke() ?? clock.Elapsed.TotalSeconds;
        var reduceMotion = layout.ReduceMotion || layoutPreview;
        var visual = formulaLapPresentation.Update(state, now, reduceMotion);
        formulaLapAnimation = visual.IsAnimating;
        dc.PushTransform(new ScaleTransform(ActualWidth / 750, ActualHeight / 270));
        dc.DrawGeometry(FormulaPanel, FrozenPen(FormulaEdge, 1), FormulaLapOutline);
        dc.DrawRoundedRectangle(FormulaRed, null, new(22, 18, 5, 38), 2.5, 2.5);
        FormulaLine(dc, 24, 72, 726, 72);
        FormulaLine(dc, 24, 204, 726, 204);
        var header = FormulaLapPresentation.Header(state, race);
        FormulaText(dc, header, new(44, 18, state.IsCurrentLapInvalidated ? 163 : 183, 43), 39,
            FormulaWhite, true, false, TextAlignment.Left);
        var sectorsKnown = state.MatchState == TrackMatchState.Confirmed && state.Phase == TrackLearningPhase.ComparingLaps && state.Sectors.Count > 0;
        if (state.IsCurrentLapInvalidated)
        {
            dc.DrawRoundedRectangle(BrushOf(0x4B, 0x35, 0x04, .6), FrozenPen(FormulaAmber, .85), new(218, 18, 75, 37), 4, 4);
            FormulaText(dc, OverlayTextLocalization.Text("无效"), new(222, 21, 67, 29), 25, FormulaAmber, false);
        }
        var sectorX = state.IsCurrentLapInvalidated ? 307 : 248;
        var sectorText = sectorsKnown
            ? string.Create(CultureInfo.InvariantCulture, $"SECT {Math.Clamp(state.CurrentSector + 1, 1, state.Sectors.Count):00}/{state.Sectors.Count:00}")
            : "SECT —";
        FormulaText(dc, sectorText, new(sectorX, 21, 183, 37), 28, FormulaMuted, false, true, TextAlignment.Left);
        DrawFormulaSectorWindow(dc, state, sectorsKnown, now, reduceMotion);

        var live = SmoothStep(visual.LiveAmount);
        var split = SmoothStep(visual.SplitAmount);
        var time = state.HasLapTime ? (state.IsPointToPoint ? "≈ " : string.Empty) + FormatRaceTime(state.CurrentLapSeconds) : "—:—.———";
        dc.PushOpacity(1 - split);
        FormulaText(dc, time, new(32, 91, 686 - 246 * live, 99), 112, FormulaWhite, true, false);
        dc.Pop();
        if (live > .001 && visual.LiveDelta is { } liveDelta)
        {
            var color = FormulaDeltaBrush(liveDelta);
            dc.PushClip(new RectangleGeometry(new(482 + (1 - live) * 250, 80, 260 * live, 115)));
            dc.PushOpacity(live);
            dc.DrawGeometry(BrushWithOpacity(color, .10), FrozenPen(BrushWithOpacity(color, .8), 1.1), FormulaLiveInset);
            FormulaText(dc, FormulaDeltaText(liveDelta), new(503, 101, 206, 72), 68, color, true, false);
            if (visual.DetailDelta is { } detailDelta)
                FormulaText(dc, $"{(visual.DetailIsCompletedLap ? "LAP" : "SPLIT")} {FormulaDeltaText(detailDelta)}",
                    new(503, 166, 206, 19), 18, FormulaDeltaBrush(detailDelta), false, false);
            dc.Pop();
            dc.Pop();
        }
        if (split > .001 && visual.SplitDelta is { } splitDelta)
        {
            var color = FormulaDeltaBrush(splitDelta);
            dc.PushClip(new RectangleGeometry(new(23, 80, 704 * split, 117)));
            dc.PushOpacity(split);
            dc.DrawGeometry(BrushWithOpacity(color, .11), FrozenPen(BrushWithOpacity(color, .85), 1.1), FormulaSplitInset);
            FormulaText(dc, FormulaDeltaText(splitDelta), new(49, 102, 447, 74), 96, color, true, false);
            var label = visual.SplitIsCompletedLap ? "LAP" : $"SPLIT S{Math.Max(1, visual.SplitSector):00}";
            FormulaText(dc, label, new(518, 125, 174, 35), 27, FormulaWhite, false, false);
            dc.Pop();
            dc.Pop();
        }
        var scope = state.ActiveDeltaComparison switch
        {
            LapDeltaComparison.TrackBest => "同赛道",
            LapDeltaComparison.PerformanceIndexBest => "同性能分",
            LapDeltaComparison.CarBest => "同车辆",
            _ => "同等级"
        };
        var referenceLabel = state.ReferenceLapSeconds is > 0 ? "REF·" + OverlayTextLocalization.Text(scope) : "REF";
        Footer(32, 343, referenceLabel, FormatRaceTime(state.ReferenceLapSeconds), false);
        FormulaLine(dc, 385, 217, 385, 252, FormulaRule, .9);
        Footer(409, 309, "LAST", FormatRaceTime(state.PreviousLapSeconds), state.PreviousLapSeconds is > 0 && !state.PreviousLapValid);
        dc.Pop();

        void Footer(double x, double width, string label, string value, bool invalid)
        {
            var labelWidth = label == "LAST" ? 67 : label == "REF" ? 57 : Math.Min(170, width * .50);
            FormulaText(dc, label, new(x, 218, labelWidth, 32), 23, FormulaMuted, false, false, TextAlignment.Left);
            FormulaText(dc, value + (invalid ? " ×" : string.Empty), new(x + labelWidth + 8, 216, width - labelWidth - 8, 36), 29,
                invalid ? FormulaAmber : FormulaWhite, false, false, TextAlignment.Left);
        }
    }

    private void DrawFormulaSectorWindow(DrawingContext dc, LapHudState state, bool known, double now, bool reduceMotion)
    {
        var current = known ? Math.Clamp(state.CurrentSector, 0, state.Sectors.Count - 1) : -1;
        if (current != formulaSectorIndex || formulaSectorSession != state.CompetitionSessionId || formulaSectorCount != state.Sectors.Count)
        {
            if (formulaSectorSession == state.CompetitionSessionId && formulaSectorCount == state.Sectors.Count &&
                Math.Abs(current - formulaSectorIndex) == 1 && current >= 0 && formulaSectorIndex >= 0 && !reduceMotion)
            {
                formulaPreviousSector = formulaSectorIndex;
                formulaSectorTransitionAt = now;
            }
            else
            {
                formulaPreviousSector = current;
                formulaSectorTransitionAt = double.NegativeInfinity;
            }
        }
        if (reduceMotion) formulaSectorTransitionAt = double.NegativeInfinity;
        formulaSectorSession = state.CompetitionSessionId;
        formulaSectorCount = state.Sectors.Count;
        formulaSectorIndex = current;
        var progress = SmoothStep(Math.Clamp((now - formulaSectorTransitionAt) / .18, 0, 1));
        var from = progress < 1 ? formulaPreviousSector : current;
        var offset = progress < 1 ? (current - from) * progress : 0;
        if (progress < 1) formulaLapAnimation = true;
        dc.PushClip(new RectangleGeometry(new(452, 7, 261, 61)));
        for (var column = -1; column <= 3; column++)
        {
            var index = from + column - 1;
            var exists = known && index >= 0 && index < state.Sectors.Count;
            var x = 457 + (column - offset) * 87;
            var label = exists ? $"S{state.Sectors[index].Index + 1:00}" : "—";
            var isCurrent = exists && index == current;
            var color = !exists ? FormulaDim : isCurrent ? FormulaMuted : state.Sectors[index].State switch
            {
                SectorColorState.Green => FormulaGreen,
                SectorColorState.Purple => FormulaPurple,
                SectorColorState.Yellow => FormulaAmber,
                _ => FormulaDim
            };
            if (known) FormulaText(dc, label, new(x + 2, 12, 79, 28), 24, exists ? FormulaWhite : FormulaMuted, false);
            dc.DrawRoundedRectangle(color, null, new(x, 50, 79, 7), 3, 3);
            if (isCurrent && state.CurrentSectorProgress is { } sectorProgress && double.IsFinite(sectorProgress))
            {
                var position = Math.Clamp(sectorProgress, 0, 1);
                var pointer = x + 6.5 + position * 66;
                dc.DrawGeometry(FormulaWhite, null, FormulaPolygon(new(pointer - 6.5, 42), new(pointer + 6.5, 42), new(pointer, 53)));
            }
        }
        dc.Pop();
    }

}
