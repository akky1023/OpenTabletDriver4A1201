using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace OpenTabletDriver.A1201.UI.Controls;

/// <summary>
/// Interactive Artisul A1201 hardware diagram with Eva-HUD style callout leader lines:
/// - Indices 0..7:   Left 8 physical keys (K1..K8)
/// - Indices 8..23:  Top 16 touch bar keys (T1..T16) in a symmetric wide isosceles triangle
/// - Indices 24..25: Stylus pen side buttons (P1 = closer to pen tip, P2 = farther from pen tip)
/// Selecting a key smoothly extends its horizontal shelf line and dims unselected callouts.
/// </summary>
public class TabletKeysCanvas : FrameworkElement
{
    public const int PenButton1Index = 24;
    public const int PenButton2Index = 25;

    private readonly record struct HitTarget(int Index, Rect LabelRect, Rect HardwareRect);
    private readonly List<HitTarget> _hitTargets = [];
    private int _hoveredIndex = -1;
    private int _selectedIndex = -1;
    private int _visualSelectedIndex = -1;
    private int _retractingIndex = -1;
    private double _retractingWidth = 180;
    private bool _isRecording;

    // Smooth 60fps shelf extension, retraction, and width-morphing animation
    private double _selectAnim;
    private double _selectAnimFrom;
    private double _selectAnimTarget;
    private long _selectAnimStartTicks;

    private double _retractAnim;
    private double _retractAnimFrom;
    private long _retractAnimStartTicks;

    private double _animatedContentWidth = 180;
    private double _contentWidthFrom = 180;
    private double _targetContentWidth = 180;
    private long _widthAnimStartTicks;

    private bool _isAnimating;
    private const double BaseAnimDurationSec = 0.26;
    private const double BaseWidthAnimDurationSec = 0.18;

    // 26 labels: 0..7 K1..K8, 8..23 T1..T16, 24..25 P1..P2
    public string[] Labels { get; set; } = Enumerable.Repeat("—", 26).ToArray();
    public bool[]? LiveAuxButtons { get; set; }
    public bool[]? LivePenButtons { get; set; }

    /// <summary>Target horizontal shelf width needed for the selected frameless inline controls.</summary>
    public double SelectedContentWidth
    {
        get => _targetContentWidth;
        set
        {
            if (Math.Abs(_targetContentWidth - value) < 0.5) return;
            _targetContentWidth = value;

            if (!Services.UiSettings.Current.EnableAnimations || _selectAnim < 0.05)
            {
                _animatedContentWidth = value;
                _contentWidthFrom = value;
                InvalidateVisual();
                return;
            }

            _contentWidthFrom = _animatedContentWidth;
            _widthAnimStartTicks = Stopwatch.GetTimestamp();
            EnsureAnimationLoop();
        }
    }

    public int SelectedIndex
    {
        get => _selectedIndex;
        set
        {
            if (_selectedIndex == value) return;
            int old = _selectedIndex;
            _selectedIndex = value;

            if (!Services.UiSettings.Current.EnableAnimations)
            {
                _retractingIndex = -1;
                _retractAnim = 0;
                _visualSelectedIndex = value;
                _selectAnim = value >= 0 ? 1.0 : 0.0;
                _selectAnimTarget = _selectAnim;
                _animatedContentWidth = _targetContentWidth;
                StopAnimation();
                InvalidateVisual();
                return;
            }

            long now = Stopwatch.GetTimestamp();
            if (value >= 0)
            {
                // If switching from another key, retract the old one smoothly in parallel
                if (old >= 0 && _visualSelectedIndex == old && _selectAnim > 0.01)
                {
                    _retractingIndex = old;
                    _retractAnimFrom = _selectAnim;
                    _retractAnim = _selectAnim;
                    _retractingWidth = _animatedContentWidth;
                    _retractAnimStartTicks = now;
                }

                _visualSelectedIndex = value;
                _selectAnimFrom = 0.0;
                _selectAnim = 0.0;
                _selectAnimTarget = 1.0;
                _selectAnimStartTicks = now;
                _animatedContentWidth = _targetContentWidth;
                _contentWidthFrom = _targetContentWidth;
                EnsureAnimationLoop();
            }
            else
            {
                // Smoothly retract the currently expanded key back to resting state
                if (_visualSelectedIndex >= 0 && _selectAnim > 0.01)
                {
                    _selectAnimFrom = _selectAnim;
                    _selectAnimTarget = 0.0;
                    _selectAnimStartTicks = now;
                    EnsureAnimationLoop();
                }
                else
                {
                    _visualSelectedIndex = -1;
                    _selectAnim = 0.0;
                    _selectAnimTarget = 0.0;
                    InvalidateVisual();
                }
            }
        }
    }

    public bool IsRecording
    {
        get => _isRecording;
        set
        {
            if (_isRecording == value) return;
            _isRecording = value;
            InvalidateVisual();
        }
    }

    public event Action<int>? KeySelected;

    /// <summary>
    /// Fired on render with the selected key's animated shelf position (leftX, shelfY, shelfWidth, animProgress, extendsLeft).
    /// </summary>
    public event Action<double, double, double, double, bool>? SelectedShelfUpdated;

    public TabletKeysCanvas()
    {
        ClipToBounds = true;
        Unloaded += (_, _) => StopAnimation();
    }

    public void Refresh() => InvalidateVisual();

    private void EnsureAnimationLoop()
    {
        if (!_isAnimating)
        {
            _isAnimating = true;
            CompositionTarget.Rendering += OnAnimationFrame;
        }
        InvalidateVisual();
    }

    private void StopAnimation()
    {
        if (_isAnimating)
        {
            _isAnimating = false;
            CompositionTarget.Rendering -= OnAnimationFrame;
        }
    }

    private void OnAnimationFrame(object? sender, EventArgs e)
    {
        double speed = Math.Clamp(Services.UiSettings.Current.AnimationSpeed, 0.25, 4.0);
        double selDur = BaseAnimDurationSec / speed;
        double widthDur = BaseWidthAnimDurationSec / speed;
        long now = Stopwatch.GetTimestamp();
        bool stillRunning = false;

        // 1. Primary selection / retraction animation
        if (Math.Abs(_selectAnim - _selectAnimTarget) > 0.0005)
        {
            double rawT = Math.Clamp((now - _selectAnimStartTicks) / (double)Stopwatch.Frequency / selDur, 0.0, 1.0);
            double eased = 1.0 - Math.Pow(1.0 - rawT, 3.0);
            _selectAnim = _selectAnimFrom + (_selectAnimTarget - _selectAnimFrom) * eased;

            if (rawT >= 1.0)
            {
                _selectAnim = _selectAnimTarget;
                if (_selectAnimTarget <= 0.001 && _selectedIndex < 0)
                    _visualSelectedIndex = -1;
            }
            else
            {
                stillRunning = true;
            }
        }
        else if (_selectAnimTarget <= 0.001 && _selectedIndex < 0)
        {
            _visualSelectedIndex = -1;
        }

        // 2. Previous key retraction animation (when switching directly from key A to key B)
        if (_retractingIndex >= 0)
        {
            double rawT = Math.Clamp((now - _retractAnimStartTicks) / (double)Stopwatch.Frequency / selDur, 0.0, 1.0);
            double eased = 1.0 - Math.Pow(1.0 - rawT, 3.0);
            _retractAnim = _retractAnimFrom * (1.0 - eased);

            if (rawT >= 1.0)
            {
                _retractAnim = 0.0;
                _retractingIndex = -1;
            }
            else
            {
                stillRunning = true;
            }
        }

        // 3. Smooth horizontal shelf width morphing
        if (Math.Abs(_animatedContentWidth - _targetContentWidth) > 0.3)
        {
            double rawT = Math.Clamp((now - _widthAnimStartTicks) / (double)Stopwatch.Frequency / widthDur, 0.0, 1.0);
            double eased = 1.0 - Math.Pow(1.0 - rawT, 3.0);
            _animatedContentWidth = _contentWidthFrom + (_targetContentWidth - _contentWidthFrom) * eased;

            if (rawT >= 1.0)
                _animatedContentWidth = _targetContentWidth;
            else
                stillRunning = true;
        }

        InvalidateVisual();

        if (!stillRunning)
        {
            StopAnimation();
            InvalidateVisual();
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        int hit = HitTest(e.GetPosition(this));
        if (hit != _hoveredIndex)
        {
            _hoveredIndex = hit;
            Cursor = hit >= 0 ? Cursors.Hand : Cursors.Arrow;
            InvalidateVisual();
        }
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        if (_hoveredIndex != -1)
        {
            _hoveredIndex = -1;
            Cursor = Cursors.Arrow;
            InvalidateVisual();
        }
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        int hit = HitTest(e.GetPosition(this));
        SelectedIndex = hit;
        KeySelected?.Invoke(hit);
    }

    private int HitTest(Point p)
    {
        foreach (var t in _hitTargets)
        {
            if (t.LabelRect.Contains(p) || t.HardwareRect.Contains(p))
                return t.Index;
        }
        return -1;
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        _hitTargets.Clear();

        double w = ActualWidth;
        double h = ActualHeight;
        if (w < 200 || h < 240) return;

        bool light = Services.UiSettings.Current.IsLightTheme;
        dc.DrawRoundedRectangle(
            new SolidColorBrush(light ? Color.FromRgb(234, 239, 246) : Color.FromRgb(17, 19, 24)),
            null,
            new Rect(0, 0, w, h), 10, 10);

        // Top symmetric isosceles triangle space for T1..T16 (compact & locked to tablet group)
        double topPad = 14;
        double tierStepY = Math.Clamp(Math.Min(h * 0.25, w * 0.22) / 8.0, 15, 20);
        double topCalloutH = topPad + 8 * tierStepY + 8;

        // Bottom strip for stylus pen diagram + P1/P2 callouts
        double penAreaH = 74;
        double sideMargin = Math.Clamp(w * 0.23, 110, 240);

        double availW = Math.Max(140, w - sideMargin * 2);
        double availH = Math.Max(110, h - (topCalloutH + penAreaH + 16));

        double bodyW = TabletAreaCanvas.LeftBezelMm + TabletAreaCanvas.ActiveWidthMm + TabletAreaCanvas.RightBezelMm;
        double bodyH = TabletAreaCanvas.TopBezelMm + TabletAreaCanvas.TouchBarHeightMm + TabletAreaCanvas.ActiveHeightMm + TabletAreaCanvas.BottomBezelMm;

        double scale = Math.Min(availW / bodyW, availH / bodyH);
        double drawW = bodyW * scale;
        double drawH = bodyH * scale;

        double activeOffsetInBody = TabletAreaCanvas.LeftBezelMm * scale;
        double activeW = TabletAreaCanvas.ActiveWidthMm * scale;
        double touchBarCenterOffsetInBody = activeOffsetInBody + activeW / 2.0;

        double canvasCenterX = w / 2.0;
        double bx = canvasCenterX - touchBarCenterOffsetInBody;
        bx = Math.Clamp(bx, sideMargin * 0.85, w - drawW - 24);

        // Center the entire schematic (top triangle + tablet + stylus pen) together so narrowing never creates dead vertical space
        double totalGroupH = topCalloutH + drawH + penAreaH;
        double groupTop = Math.Max(4, (h - totalGroupH) / 2.0);
        double topMargin = groupTop + topPad;
        double by = groupTop + topCalloutH;

        double dimProgress = _visualSelectedIndex >= 0 ? _selectAnim : 0.0;
        double dimFactor = 1.0 - 0.70 * dimProgress;

        static double EaseExtend(double anim)
        {
            double t = Math.Clamp(anim / 0.65, 0.0, 1.0);
            return 1.0 - Math.Pow(1.0 - t, 3.0);
        }

        // ===== 1. Draw A1201 Tablet Chassis =====
        Rect bodyRect = new(bx, by, drawW, drawH);
        dc.DrawRoundedRectangle(
            new SolidColorBrush(light ? Color.FromRgb(255, 255, 255) : Color.FromRgb(30, 35, 48)),
            new Pen(new SolidColorBrush(light ? Color.FromRgb(148, 163, 184) : Color.FromRgb(71, 82, 106)), 1.5),
            bodyRect, 12, 12);

        double activeX = bx + activeOffsetInBody;
        double barY = by + TabletAreaCanvas.TopBezelMm * scale;
        double barH = Math.Max(13, TabletAreaCanvas.TouchBarHeightMm * scale * 1.35);
        double activeY = barY + barH + 2;
        double activeH = (by + drawH - TabletAreaCanvas.BottomBezelMm * scale) - activeY;
        double keysCenterY = activeY + activeH / 2.0;

        double usbH = 18 * scale;
        double usbW = 6 * scale;
        dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(100, 116, 139)), null,
            new Rect(bx - usbW * 0.6, keysCenterY - usbH / 2.0, usbW, usbH), 2, 2);

        dc.DrawRectangle(
            new SolidColorBrush(light ? Color.FromRgb(241, 245, 249) : Color.FromRgb(22, 26, 36)),
            new Pen(new SolidColorBrush(light ? Color.FromRgb(180, 194, 214) : Color.FromRgb(64, 75, 98)), 1),
            new Rect(activeX, activeY, activeW, Math.Max(20, activeH)));

        double cm = 7 * scale;
        var markPen = new Pen(new SolidColorBrush(Color.FromRgb(100, 116, 139)), 1.2);
        dc.DrawLine(markPen, new Point(activeX, activeY + cm), new Point(activeX, activeY));
        dc.DrawLine(markPen, new Point(activeX, activeY), new Point(activeX + cm, activeY));
        dc.DrawLine(markPen, new Point(activeX + activeW - cm, activeY), new Point(activeX + activeW, activeY));
        dc.DrawLine(markPen, new Point(activeX + activeW, activeY), new Point(activeX + activeW, activeY + cm));

        DrawSimpleText(dc, "Artisul A1201", 13, Color.FromRgb(64, 76, 96),
            new Point(activeX + activeW / 2.0, activeY + activeH / 2.0 - 8), centerX: true, bold: true);

        // Track selected callout so we draw it LAST (on top of all dimmed lines)
        Action? drawSelectedOverlay = null;
        bool notifiedSelected = false;

        // ===== 2. Physical Buttons (K1..K8) — Perfectly symmetric around keysCenterY =====
        double keyW = Math.Max(13, 15 * scale);
        double keyStep = Math.Max(13, (activeH - 12 * scale) / 8.0);
        double keyH = Math.Min(Math.Max(10, 13 * scale), Math.Max(9, keyStep - 3));
        double keyX = bx + (TabletAreaCanvas.LeftBezelMm * 0.52) * scale - keyW / 2.0;
        double halfCenterGap = 2.0 * scale;
        double shelfStep = Math.Max(keyStep + 4, (drawH - 16) / 7.5);

        for (int i = 0; i < 8; i++)
        {
            int idx = i;
            double sym = idx - 3.5; // -3.5, -2.5, -1.5, -0.5, +0.5, +1.5, +2.5, +3.5
            double btnCenterY = keysCenterY + sym * keyStep + (sym < 0 ? -halfCenterGap : halfCenterGap);
            Rect hwRect = new(keyX, btnCenterY - keyH / 2.0, keyW, keyH);

            bool pressed = LiveAuxButtons != null && idx < LiveAuxButtons.Length && LiveAuxButtons[idx];
            bool isPrimary = _visualSelectedIndex == idx;
            bool isRetracting = _retractingIndex == idx && !isPrimary;
            bool activeAnim = isPrimary || isRetracting;
            double itemAnim = isPrimary ? _selectAnim : (isRetracting ? _retractAnim : 0.0);
            double itemExtend = activeAnim ? EaseExtend(itemAnim) : 0.0;
            bool selected = isPrimary && _selectedIndex == idx;
            bool hovered = _hoveredIndex == idx;

            var valFt = MakeText(GetLabel(idx), 10.5, Colors.White, bold: selected || pressed);
            double baseLabelW = valFt.Width + 8;
            double animW = isPrimary ? _animatedContentWidth : _retractingWidth;
            double finalW = Math.Max(baseLabelW, animW);

            double baseShelfY = keysCenterY + sym * shelfStep;
            double baseKneeX = bx - 18;
            double baseEndX = Math.Max(10, baseKneeX - baseLabelW);

            double expShelfY = Math.Clamp(baseShelfY, 44, h - 14);
            double expKneeX = Math.Clamp(baseKneeX - 14, 14 + finalW, w - 14);
            double expEndX = expKneeX - finalW;

            double curShelfY = activeAnim ? Lerp(baseShelfY, expShelfY, itemExtend) : baseShelfY;
            double curKneeX = activeAnim ? Lerp(baseKneeX, expKneeX, itemExtend) : baseKneeX;
            double curEndX = activeAnim ? Lerp(baseEndX, expEndX, itemExtend) : baseEndX;

            void DrawK()
            {
                var (fill, stroke, lineColor, idColor, textColor) = GetStateColors(pressed, isPrimary && itemAnim > 0.05, hovered);
                if (!activeAnim && !hovered)
                {
                    lineColor = WithAlphaScale(lineColor, dimFactor);
                    idColor = WithAlphaScale(idColor, dimFactor);
                    textColor = WithAlphaScale(textColor, dimFactor);
                }

                Point hwLeft = new(hwRect.Left, hwRect.Top + hwRect.Height / 2.0);
                Point elbow = new(curKneeX, curShelfY);
                Point shelfStart = new(curEndX, curShelfY);

                var linePen = new Pen(new SolidColorBrush(lineColor), isPrimary ? Lerp(1.0, 2.2, itemExtend) : (pressed ? 2.0 : (hovered ? 1.5 : 1.0)));
                dc.DrawLine(linePen, hwLeft, elbow);
                dc.DrawLine(linePen, elbow, shelfStart);
                dc.DrawEllipse(new SolidColorBrush(lineColor), null, hwLeft, isPrimary ? Lerp(2.4, 3.0, itemExtend) : 2.4, isPrimary ? Lerp(2.4, 3.0, itemExtend) : 2.4);
                if (activeAnim && itemExtend > 0.2)
                    dc.DrawEllipse(new SolidColorBrush(lineColor), null, shelfStart, 2.2 * itemExtend, 2.2 * itemExtend);

                double textTopY = curShelfY - valFt.Height - 2;
                if (!isPrimary || itemAnim < 0.25)
                {
                    double textFade = isPrimary ? (1.0 - itemAnim / 0.25) : 1.0;
                    dc.DrawText(MakeText(GetLabel(idx), 10.5, WithAlphaScale(textColor, textFade), bold: pressed), new Point(curEndX + 4, textTopY));
                }

                dc.DrawRoundedRectangle(new SolidColorBrush(fill), new Pen(new SolidColorBrush(stroke), selected || pressed ? 1.6 : 1.0), hwRect, 3, 3);

                Rect hitLabel = new(Math.Min(curKneeX, curEndX) - 2, textTopY - 2, Math.Abs(curKneeX - curEndX) + 8, valFt.Height + 7);
                _hitTargets.Add(new HitTarget(idx, hitLabel, hwRect));

                if (isPrimary)
                {
                    notifiedSelected = true;
                    SelectedShelfUpdated?.Invoke(expEndX, expShelfY, finalW, itemAnim, true);
                }
            }

            if (isPrimary) drawSelectedOverlay = DrawK;
            else DrawK();
        }

        // ===== 3. Top 16 Touch Bar Keys (T1..T16) =====
        Rect barOuter = new(activeX, barY, activeW, barH);
        dc.DrawRoundedRectangle(
            new SolidColorBrush(Color.FromArgb(65, 79, 140, 255)),
            new Pen(new SolidColorBrush(Color.FromArgb(140, 79, 140, 255)), 1),
            barOuter, 3, 3);

        double segW = activeW / 16.0;
        double barCenterX = activeX + activeW / 2.0;
        double maxHalfSpread = Math.Min(barCenterX - 12, (w - barCenterX) - 12);
        double apexOffset = Math.Max(segW * 0.65, Math.Min(activeW * 0.08, 22));
        // Cap spread cleanly near the tablet chassis edge so T1 never intrudes into K1's left sidebar zone
        double chassisHalfCap = (barCenterX - bx) + 8;
        double baseOffset = Math.Max(apexOffset + 40, Math.Min(Math.Min(activeW * 0.62, chassisHalfCap), maxHalfSpread * 0.58));

        for (int i = 0; i < 16; i++)
        {
            int localI = i;
            int auxIdx = 8 + localI;
            Rect hwRect = new(activeX + localI * segW, barY, segW, barH);
            double segCenterX = hwRect.Left + hwRect.Width / 2.0;

            bool isLeftHalf = localI < 8;
            int tier = isLeftHalf ? (7 - localI) : (localI - 8);
            double t = tier / 7.0;
            double shelfY = topMargin + (tier + 1) * tierStepY - 2;

            bool pressed = LiveAuxButtons != null && auxIdx < LiveAuxButtons.Length && LiveAuxButtons[auxIdx];
            bool isPrimary = _visualSelectedIndex == auxIdx;
            bool isRetracting = _retractingIndex == auxIdx && !isPrimary;
            bool activeAnim = isPrimary || isRetracting;
            double itemAnim = isPrimary ? _selectAnim : (isRetracting ? _retractAnim : 0.0);
            double itemExtend = activeAnim ? EaseExtend(itemAnim) : 0.0;
            bool selected = isPrimary && _selectedIndex == auxIdx;
            bool hovered = _hoveredIndex == auxIdx;

            var valFt = MakeText(GetLabel(auxIdx), 10.0, Colors.White, bold: selected || pressed);
            double baseLabelW = valFt.Width + 8;
            double textH = valFt.Height;

            double kneeDist = apexOffset + (baseOffset - apexOffset) * t;
            double baseKneeX = isLeftHalf
                ? Math.Min(segCenterX, barCenterX - kneeDist)
                : Math.Max(segCenterX, barCenterX + kneeDist);
            double baseEndX = isLeftHalf
                ? Math.Max(10, baseKneeX - baseLabelW)
                : Math.Min(w - 10, baseKneeX + baseLabelW);

            double animW = isPrimary ? _animatedContentWidth : _retractingWidth;
            double finalW = Math.Max(baseLabelW, animW);
            double expShelfY = Math.Max(46, shelfY - 6);
            double expKneeX;
            double expEndX;
            if (isLeftHalf)
            {
                expKneeX = Math.Clamp(baseKneeX - 26, 14 + finalW, w - 14);
                expEndX = expKneeX - finalW;
            }
            else
            {
                expKneeX = Math.Clamp(baseKneeX + 26, 14, w - 14 - finalW);
                expEndX = expKneeX + finalW;
            }

            double curKneeX = activeAnim ? Lerp(baseKneeX, expKneeX, itemExtend) : baseKneeX;
            double curEndX = activeAnim ? Lerp(baseEndX, expEndX, itemExtend) : baseEndX;
            double curShelfY = activeAnim ? Lerp(shelfY, expShelfY, itemExtend) : shelfY;

            void DrawT()
            {
                var (_, stroke, lineColor, idColor, textColor) = GetStateColors(pressed, isPrimary && itemAnim > 0.05, hovered);
                if (!activeAnim && !hovered)
                {
                    lineColor = WithAlphaScale(lineColor, dimFactor);
                    idColor = WithAlphaScale(idColor, dimFactor);
                    textColor = WithAlphaScale(textColor, dimFactor);
                }

                double textX = isLeftHalf ? curEndX + 2 : curKneeX + 4;
                Point segTop = new(segCenterX, hwRect.Top);
                Point knee = new(curKneeX, curShelfY);
                Point shelfEnd = new(curEndX, curShelfY);

                var linePen = new Pen(new SolidColorBrush(lineColor), isPrimary ? Lerp(1.0, 2.2, itemExtend) : (pressed ? 2.0 : (hovered ? 1.5 : 1.0)));
                dc.DrawLine(linePen, segTop, knee);
                dc.DrawLine(linePen, knee, shelfEnd);
                dc.DrawEllipse(new SolidColorBrush(lineColor), null, segTop, isPrimary ? Lerp(2.2, 2.8, itemExtend) : 2.2, isPrimary ? Lerp(2.2, 2.8, itemExtend) : 2.2);
                if (activeAnim && itemExtend > 0.2)
                    dc.DrawEllipse(new SolidColorBrush(lineColor), null, shelfEnd, 2.2 * itemExtend, 2.2 * itemExtend);

                double textTopY = curShelfY - textH - 1.5;
                if (!isPrimary || itemAnim < 0.25)
                {
                    double textFade = isPrimary ? (1.0 - itemAnim / 0.25) : 1.0;
                    dc.DrawText(MakeText(GetLabel(auxIdx), 10.0, WithAlphaScale(textColor, textFade), bold: pressed), new Point(textX + 2, textTopY));
                }

                Color segFill = pressed ? Color.FromArgb(215, 52, 211, 153)
                    : selected ? (_isRecording ? Color.FromArgb(200, 239, 68, 68) : Color.FromArgb(190, 79, 140, 255))
                    : hovered ? Color.FromArgb(130, 79, 140, 255)
                    : Color.FromArgb(40, 79, 140, 255);
                dc.DrawRectangle(new SolidColorBrush(segFill), new Pen(new SolidColorBrush(stroke), selected || pressed ? 1.4 : 0.7), hwRect);

                double hitLeft = Math.Min(curKneeX, curEndX) - 2;
                double hitW = Math.Abs(curEndX - curKneeX) + 6;
                _hitTargets.Add(new HitTarget(auxIdx, new Rect(hitLeft, textTopY - 2, hitW, textH + 7), hwRect));

                if (isPrimary)
                {
                    notifiedSelected = true;
                    SelectedShelfUpdated?.Invoke(Math.Min(expKneeX, expEndX), expShelfY, finalW, itemAnim, isLeftHalf);
                }
            }

            if (isPrimary) drawSelectedOverlay = DrawT;
            else DrawT();
        }

        // ===== 4. Stylus Pen Diagram at Bottom =====
        double penTop = by + drawH + 12;
        double penBottom = Math.Min(h - 8, penTop + penAreaH - 12);
        DrawStylusPen(dc, w, penTop, penBottom, dimFactor, ref drawSelectedOverlay, ref notifiedSelected);

        // Draw selected callout LAST so it always renders cleanly above dimmed callouts
        drawSelectedOverlay?.Invoke();

        if (!notifiedSelected && _visualSelectedIndex < 0)
            SelectedShelfUpdated?.Invoke(0, 0, 0, 0, false);
    }

    private void DrawStylusPen(DrawingContext dc, double canvasW, double areaTop, double areaBottom, double dimFactor, ref Action? drawSelectedOverlay, ref bool notifiedSelected)
    {
        double penCy = areaTop + (areaBottom - areaTop) * 0.42;
        double penLen = Math.Clamp(canvasW * 0.34, 175, 250);
        double penH = 15;
        double penLeft = (canvasW - penLen) / 2.0;

        var nibGeo = new StreamGeometry();
        using (var g = nibGeo.Open())
        {
            g.BeginFigure(new Point(penLeft - 14, penCy), true, true);
            g.LineTo(new Point(penLeft, penCy - 3.5), false, false);
            g.LineTo(new Point(penLeft, penCy + 3.5), false, false);
        }
        nibGeo.Freeze();
        dc.DrawGeometry(new SolidColorBrush(Color.FromRgb(148, 163, 184)), null, nibGeo);

        var coneGeo = new StreamGeometry();
        using (var g = coneGeo.Open())
        {
            g.BeginFigure(new Point(penLeft, penCy - 3.5), true, true);
            g.LineTo(new Point(penLeft + 26, penCy - penH / 2.0), false, false);
            g.LineTo(new Point(penLeft + 26, penCy + penH / 2.0), false, false);
            g.LineTo(new Point(penLeft, penCy + 3.5), false, false);
        }
        coneGeo.Freeze();
        bool light = Services.UiSettings.Current.IsLightTheme;
        dc.DrawGeometry(
            new SolidColorBrush(light ? Color.FromRgb(226, 232, 240) : Color.FromRgb(38, 44, 60)),
            new Pen(new SolidColorBrush(light ? Color.FromRgb(148, 163, 184) : Color.FromRgb(71, 82, 106)), 1.2),
            coneGeo);

        Rect barrelRect = new(penLeft + 24, penCy - penH / 2.0, penLen - 24, penH);
        dc.DrawRoundedRectangle(
            new SolidColorBrush(light ? Color.FromRgb(255, 255, 255) : Color.FromRgb(30, 35, 48)),
            new Pen(new SolidColorBrush(light ? Color.FromRgb(148, 163, 184) : Color.FromRgb(71, 82, 106)), 1.4),
            barrelRect, 7, 7);

        double btnW = 24;
        double btnH = 7;
        double btnY = penCy + penH / 2.0 - 4.5;
        Rect p1Hw = new(penLeft + 46, btnY, btnW, btnH);
        Rect p2Hw = new(penLeft + 74, btnY, btnW, btnH);

        DrawPenButtonCallout(dc, PenButton1Index, "P1", p1Hw, isLeft: true, canvasW, areaBottom - 4, dimFactor, ref drawSelectedOverlay, ref notifiedSelected);
        DrawPenButtonCallout(dc, PenButton2Index, "P2", p2Hw, isLeft: false, canvasW, areaBottom - 4, dimFactor, ref drawSelectedOverlay, ref notifiedSelected);
    }

    private void DrawPenButtonCallout(DrawingContext dc, int idx, string id, Rect hwRect, bool isLeft, double canvasW, double shelfY, double dimFactor, ref Action? drawSelectedOverlay, ref bool notifiedSelected)
    {
        int penLocal = idx - PenButton1Index;
        bool pressed = LivePenButtons != null && penLocal >= 0 && penLocal < LivePenButtons.Length && LivePenButtons[penLocal];
        bool isPrimary = _visualSelectedIndex == idx;
        bool isRetracting = _retractingIndex == idx && !isPrimary;
        bool activeAnim = isPrimary || isRetracting;
        double itemAnim = isPrimary ? _selectAnim : (isRetracting ? _retractAnim : 0.0);
        double itemExtend = activeAnim ? (1.0 - Math.Pow(1.0 - Math.Clamp(itemAnim / 0.65, 0.0, 1.0), 3.0)) : 0.0;
        bool selected = isPrimary && _selectedIndex == idx;
        bool hovered = _hoveredIndex == idx;

        var valFt = MakeText(GetLabel(idx), 10.5, Colors.White, bold: selected || pressed);
        double baseLabelW = valFt.Width + 8;
        double textH = valFt.Height;

        Point anchor = new(hwRect.Left + hwRect.Width / 2.0, hwRect.Bottom + 5);
        double baseKneeX = isLeft ? anchor.X - 28 : anchor.X + 28;
        double baseEndX = isLeft ? Math.Max(12, baseKneeX - baseLabelW) : Math.Min(canvasW - 12, baseKneeX + baseLabelW);

        double animW = isPrimary ? _animatedContentWidth : _retractingWidth;
        double finalW = Math.Max(baseLabelW, animW);

        double expKneeX;
        double expEndX;
        if (isLeft)
        {
            expKneeX = Math.Clamp(baseKneeX - 22, 14 + finalW, canvasW - 14);
            expEndX = expKneeX - finalW;
        }
        else
        {
            expKneeX = Math.Clamp(baseKneeX + 22, 14, canvasW - 14 - finalW);
            expEndX = expKneeX + finalW;
        }

        double curKneeX = activeAnim ? Lerp(baseKneeX, expKneeX, itemExtend) : baseKneeX;
        double curEndX = activeAnim ? Lerp(baseEndX, expEndX, itemExtend) : baseEndX;

        bool capturedNotified = false;

        void DrawP()
        {
            var (fill, stroke, lineColor, idColor, textColor) = GetStateColors(pressed, isPrimary && itemAnim > 0.05, hovered);
            if (!activeAnim && !hovered)
            {
                lineColor = WithAlphaScale(lineColor, dimFactor);
                idColor = WithAlphaScale(idColor, dimFactor);
                textColor = WithAlphaScale(textColor, dimFactor);
            }

            dc.DrawRoundedRectangle(
                new SolidColorBrush(fill),
                new Pen(new SolidColorBrush(stroke), selected || pressed ? 1.6 : 1.0),
                hwRect, 3, 3);

            double textX = isLeft ? curEndX + 2 : curKneeX + 4;
            var linePen = new Pen(new SolidColorBrush(lineColor), isPrimary ? Lerp(1.0, 2.2, itemExtend) : (pressed ? 2.0 : (hovered ? 1.5 : 1.0)));
            dc.DrawLine(linePen, new Point(hwRect.Left + hwRect.Width / 2.0, hwRect.Bottom), new Point(curKneeX, shelfY));
            dc.DrawLine(linePen, new Point(curKneeX, shelfY), new Point(curEndX, shelfY));
            dc.DrawEllipse(new SolidColorBrush(lineColor), null, new Point(hwRect.Left + hwRect.Width / 2.0, hwRect.Bottom), isPrimary ? Lerp(2.3, 2.8, itemExtend) : 2.3, isPrimary ? Lerp(2.3, 2.8, itemExtend) : 2.3);
            if (activeAnim && itemExtend > 0.2)
                dc.DrawEllipse(new SolidColorBrush(lineColor), null, new Point(curEndX, shelfY), 2.2 * itemExtend, 2.2 * itemExtend);

            double textTopY = shelfY - textH - 2;
            if (!isPrimary || itemAnim < 0.25)
            {
                double textFade = isPrimary ? (1.0 - itemAnim / 0.25) : 1.0;
                dc.DrawText(MakeText(GetLabel(idx), 10.5, WithAlphaScale(textColor, textFade), bold: pressed), new Point(textX + 2, textTopY));
            }

            double hitLeft = Math.Min(curKneeX, curEndX) - 2;
            double hitW = Math.Abs(curEndX - curKneeX) + 6;
            _hitTargets.Add(new HitTarget(idx, new Rect(hitLeft, textTopY - 2, hitW, textH + 7), new Rect(hwRect.X - 3, hwRect.Y - 3, hwRect.Width + 6, hwRect.Height + 6)));

            if (isPrimary)
            {
                capturedNotified = true;
                SelectedShelfUpdated?.Invoke(Math.Min(expKneeX, expEndX), shelfY, finalW, itemAnim, isLeft);
            }
        }

        if (isPrimary)
        {
            drawSelectedOverlay = DrawP;
            notifiedSelected = true;
        }
        else
        {
            DrawP();
            if (capturedNotified) notifiedSelected = true;
        }
    }

    private string GetLabel(int idx) => idx >= 0 && idx < Labels.Length ? Labels[idx] : "—";

    private static double Lerp(double a, double b, double t) => a + (b - a) * t;

    private static Color WithAlphaScale(Color c, double factor) =>
        Color.FromArgb((byte)Math.Clamp(c.A * factor, 0, 255), c.R, c.G, c.B);

    private (Color fill, Color stroke, Color line, Color id, Color text) GetStateColors(bool pressed, bool selected, bool hovered)
    {
        bool light = Services.UiSettings.Current.IsLightTheme;
        if (pressed)
            return (
                Color.FromArgb(215, 52, 211, 153),
                Color.FromRgb(5, 150, 105),
                Color.FromRgb(16, 185, 129),
                light ? Color.FromRgb(4, 120, 87) : Color.FromRgb(110, 231, 183),
                light ? Color.FromRgb(6, 95, 70) : Color.FromRgb(209, 250, 229)
            );
        if (selected && _isRecording)
            return (
                Color.FromArgb(205, 239, 68, 68),
                Color.FromRgb(220, 38, 38),
                Color.FromRgb(239, 68, 68),
                Color.FromRgb(248, 113, 113),
                light ? Color.FromRgb(127, 29, 29) : Color.FromRgb(254, 226, 226)
            );
        if (selected)
            return (
                Color.FromArgb(185, 79, 140, 255),
                Color.FromRgb(37, 99, 235),
                light ? Color.FromRgb(37, 99, 235) : Color.FromRgb(79, 140, 255),
                light ? Color.FromRgb(29, 78, 216) : Color.FromRgb(130, 177, 255),
                light ? Color.FromRgb(15, 23, 42) : Color.FromRgb(255, 255, 255)
            );
        if (hovered)
            return (
                Color.FromRgb(58, 69, 94),
                Color.FromRgb(130, 155, 205),
                light ? Color.FromRgb(59, 130, 246) : Color.FromRgb(148, 175, 225),
                light ? Color.FromRgb(37, 99, 235) : Color.FromRgb(147, 197, 253),
                light ? Color.FromRgb(15, 23, 42) : Color.FromRgb(241, 245, 249)
            );
        return (
            light ? Color.FromRgb(226, 232, 240) : Color.FromRgb(45, 53, 72),
            light ? Color.FromRgb(148, 163, 184) : Color.FromRgb(82, 96, 124),
            light ? Color.FromArgb(180, 100, 116, 139) : Color.FromArgb(140, 100, 116, 139),
            light ? Color.FromRgb(37, 99, 235) : Color.FromRgb(110, 165, 255),
            light ? Color.FromRgb(30, 41, 59) : Color.FromRgb(203, 213, 225)
        );
    }

    private FormattedText MakeText(string text, double fontSize, Color color, bool bold = false)
    {
        return new FormattedText(
            text,
            CultureInfo.CurrentUICulture,
            FlowDirection.LeftToRight,
            new Typeface(new FontFamily("Bizin Gothic Discord"), FontStyles.Normal, bold ? FontWeights.Bold : FontWeights.Normal, FontStretches.Normal),
            fontSize,
            new SolidColorBrush(color),
            VisualTreeHelper.GetDpi(this).PixelsPerDip);
    }

    private void DrawSimpleText(DrawingContext dc, string text, double fontSize, Color color, Point pos, bool centerX = false, bool bold = false)
    {
        var ft = MakeText(text, fontSize, color, bold);
        double x = centerX ? pos.X - ft.Width / 2.0 : pos.X;
        dc.DrawText(ft, new Point(x, pos.Y));
    }
}
