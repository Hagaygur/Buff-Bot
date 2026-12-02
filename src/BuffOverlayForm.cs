using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace VoK.BuffBot;

public readonly record struct OverlayLayoutMetrics(
    int WidthPx,
    int HeightPx,
    RectangleF AccentBarRect,
    RectangleF TitleRect,
    RectangleF CountdownSlotRect,
    RectangleF SecondaryRect,
    RectangleF PrepButtonRect,
    RectangleF RingRect = default);

public sealed class BuffOverlayForm : Form
{
    private const int WsExToolWindow = 0x00000080;
    private const int WsExTopMost = 0x00000008;
    private const int WsExNoActivate = 0x08000000;
    private const int WmMouseActivate = 0x0021;
    private const int MaNoActivate = 3;
    private const uint WdaNone = 0x00000000u;
    private const uint WdaExcludeFromCapture = 0x00000011u;

    private const int DragThresholdPx = 5;
    private const float AccentBarWidthPx = 3f;

    private readonly Action _onCastPrimary;
    private readonly Action _onSnoozePrimary;
    private readonly Action _onTogglePreFight;
    private readonly Action<double, double> _onPositionCommitted;
    private readonly Action? _onCancelCastAll;
    private readonly int _ownerThreadId = Environment.CurrentManagedThreadId;
    private readonly DynamicTextFitter _textFitter = new();

    private HudRenderFrame _frame;
    private HudDisplayStyle _lastFittedStyle;
    private int _lastFittedFontPx;
    private bool _preFightArmed;
    private bool _castSequenceActive;
    private bool _demoMode;
    private bool _editingPosition;
    private bool _excludeFromCapture = true;
    private bool _affinityApplied;
    private double _normalizedX = Settings.DefaultHudX;
    private double _normalizedY = Settings.DefaultHudY;

    private OverlayLayoutMetrics _layout;
    private bool _mouseDown;
    private bool _dragging;
    private Point _dragStartScreen;
    private Point _formStartLocation;
    private bool _prepHovered;

    public BuffOverlayForm(
        Action onCastPrimary,
        Action onSnoozePrimary,
        Action onTogglePreFight,
        Action<double, double> onPositionCommitted,
        Action? onCancelCastAll = null)
    {
        _onCastPrimary = onCastPrimary ?? throw new ArgumentNullException(nameof(onCastPrimary));
        _onSnoozePrimary = onSnoozePrimary ?? throw new ArgumentNullException(nameof(onSnoozePrimary));
        _onTogglePreFight = onTogglePreFight ?? throw new ArgumentNullException(nameof(onTogglePreFight));
        _onPositionCommitted = onPositionCommitted ?? throw new ArgumentNullException(nameof(onPositionCommitted));
        _onCancelCastAll = onCancelCastAll;

        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        TopMost = true;
        DoubleBuffered = true;
        AutoScaleMode = AutoScaleMode.None;
        BackColor = Color.FromArgb(0x14, 0x17, 0x1E);

        SetStyle(
            ControlStyles.AllPaintingInWmPaint
            | ControlStyles.OptimizedDoubleBuffer
            | ControlStyles.UserPaint
            | ControlStyles.ResizeRedraw,
            true);

        var initialSettings = new Settings();
        var initialSnap = HudPresentation.CreateDemoSnapshot(initialSettings);
        _frame = HudPresentation.Compute(initialSnap, initialSettings, demo: false, editing: false);
        _layout = ComputeLayout(_frame);
        Size = new Size(_layout.WidthPx, _layout.HeightPx);
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            CreateParams cp = base.CreateParams;
            cp.ExStyle |= WsExToolWindow | WsExTopMost | WsExNoActivate;
            return cp;
        }
    }

    public HudRenderFrame CurrentFrame => _frame;
    public OverlayLayoutMetrics CurrentLayout => _layout;

    public bool DemoMode
    {
        get => _demoMode;
        set => _demoMode = value;
    }

    public bool EditingPosition
    {
        get => _editingPosition;
        set => _editingPosition = value;
    }

    public static OverlayLayoutMetrics ComputeLayout(HudRenderFrame frame)
    {
        ArgumentNullException.ThrowIfNull(frame);

        int fontPx = Math.Clamp(frame.FontSizePixels, HudPresentation.MinFontSizePixels, HudPresentation.MaxFontSizePixels);
        double digitWidth = fontPx * 0.60;
        double punctWidth = fontPx * 0.33;
        float slotWidth = (float)Math.Ceiling(TabularMetrics.FixedCountdownSlotWidthPx(digitWidth, punctWidth) + 8.0);

        float padX = 12f;
        float padY = 8f;
        float prepWidth = Math.Max(46f, fontPx * 3.3f);
        float prepHeight = Math.Max(22f, fontPx * 1.55f);

        if (frame.Style == HudDisplayStyle.RadialRing)
        {
            // RadialRing: deterministic fixed width independent of countdown string length -> 0.000 px jitter.
            float ringDiameter = Math.Clamp(fontPx * 3.85f, 52f, 64f);
            float infoWidth = Math.Max(136f, fontPx * 10.2f);
            float line1Height = Math.Max(18f, fontPx * 1.35f);
            float line2Height = Math.Max(14f, fontPx * 1.05f);

            int width = (int)Math.Ceiling(AccentBarWidthPx + padX + ringDiameter + 10f + infoWidth + 10f + prepWidth + padX);
            int height = (int)Math.Ceiling(padY * 2f + ringDiameter);

            var accentRect = new RectangleF(0f, 0f, AccentBarWidthPx, height);
            var ringRect = new RectangleF(AccentBarWidthPx + padX, (height - ringDiameter) * 0.5f, ringDiameter, ringDiameter);
            float textBlockY = (height - (line1Height + 3f + line2Height)) * 0.5f;
            var titleRect = new RectangleF(ringRect.Right + 10f, textBlockY, infoWidth, line1Height);
            var secondaryRect = new RectangleF(ringRect.Right + 10f, titleRect.Bottom + 3f, infoWidth, line2Height);
            var prepRect = new RectangleF(titleRect.Right + 10f, (height - prepHeight) * 0.5f, prepWidth, prepHeight);

            return new OverlayLayoutMetrics(width, height, accentRect, titleRect, ringRect, secondaryRect, prepRect, ringRect);
        }
        else if (frame.Style == HudDisplayStyle.ChipStrip && frame.Chips.Length > 0)
        {
            int chipCount = Math.Min(frame.Chips.Length, HudPresentation.MaxVisibleChips);
            float chipWidth = Math.Max(110f, fontPx * 6.0f + slotWidth);
            float chipHeight = Math.Max(30f, fontPx * 2.15f);
            float gap = 6f;

            int width = (int)Math.Ceiling(AccentBarWidthPx + padX * 2f + chipCount * chipWidth + Math.Max(0, chipCount - 1) * gap + prepWidth + 10f);
            int height = (int)Math.Ceiling(padY * 2f + chipHeight);

            var accentRect = new RectangleF(0f, 0f, AccentBarWidthPx, height);
            var prepRect = new RectangleF(width - padX - prepWidth, (height - prepHeight) * 0.5f, prepWidth, prepHeight);
            var firstChipTimerRect = new RectangleF(
                AccentBarWidthPx + padX + chipWidth - slotWidth - 6f,
                padY + 4f,
                slotWidth,
                chipHeight - 8f);
            var titleRect = new RectangleF(AccentBarWidthPx + padX + 6f, padY + 4f, chipWidth - slotWidth - 14f, chipHeight - 8f);
            var secondaryRect = new RectangleF(AccentBarWidthPx + padX, height - padY, 0f, 0f);

            return new OverlayLayoutMetrics(width, height, accentRect, titleRect, firstChipTimerRect, secondaryRect, prepRect);
        }
        else
        {
            // CompactPill: deterministic fixed width with reserved 16px micro-radial slot -> 0.000 px jitter.
            float titleWidth = Math.Max(148f, fontPx * 11.2f);
            float line1Height = Math.Max(18f, fontPx * 1.35f);
            float line2Height = Math.Max(14f, fontPx * 1.05f);
            float microRingSlot = 16f;
            float microRingGap = 5f;

            int width = (int)Math.Ceiling(AccentBarWidthPx + padX + titleWidth + 8f + microRingSlot + microRingGap + slotWidth + 10f + prepWidth + padX);
            int height = (int)Math.Ceiling(padY + line1Height + 3f + line2Height + padY);

            var accentRect = new RectangleF(0f, 0f, AccentBarWidthPx, height);
            var titleRect = new RectangleF(AccentBarWidthPx + padX, padY, titleWidth, line1Height);
            var ringRect = new RectangleF(titleRect.Right + 8f + 2f, padY + (line1Height - 12f) * 0.5f, 12f, 12f);
            var slotRect = new RectangleF(titleRect.Right + 8f + microRingSlot + microRingGap, padY, slotWidth, line1Height);
            var prepRect = new RectangleF(slotRect.Right + 10f, (height - prepHeight) * 0.5f, prepWidth, prepHeight);
            var secondaryRect = new RectangleF(AccentBarWidthPx + padX, titleRect.Bottom + 3f, titleWidth + 8f + microRingSlot + microRingGap + slotWidth, line2Height);

            return new OverlayLayoutMetrics(width, height, accentRect, titleRect, slotRect, secondaryRect, prepRect, ringRect);
        }
    }

    public void ApplySnapshot(BuffHudSnapshot snapshot, Settings settings)
    {
        if (IsDisposed)
            return;

        if (IsHandleCreated && InvokeRequired)
        {
            try
            {
                BeginInvoke(new Action(() => ApplySnapshot(snapshot, settings)));
            }
            catch (ObjectDisposedException)
            {
            }
            catch (InvalidOperationException)
            {
            }
            return;
        }

        if (!IsHandleCreated && Environment.CurrentManagedThreadId != _ownerThreadId)
            return;

        int fontPx = Math.Clamp(settings.FontSizePixels, HudPresentation.MinFontSizePixels, HudPresentation.MaxFontSizePixels);
        double digitWidth = fontPx * 0.60;
        double punctWidth = fontPx * 0.33;

        _preFightArmed = snapshot.PreFightArmed;
        _castSequenceActive = snapshot.CastSequence is { Active: true };
        _normalizedX = settings.HudX;
        _normalizedY = settings.HudY;

        HudRenderFrame nextFrame = HudPresentation.Compute(
            snapshot,
            settings,
            demo: _demoMode,
            editing: _editingPosition,
            digitWidthPx: digitWidth,
            punctuationWidthPx: punctWidth);

        _frame = nextFrame;
        if (_lastFittedStyle != nextFrame.Style || _lastFittedFontPx != nextFrame.FontSizePixels)
        {
            _lastFittedStyle = nextFrame.Style;
            _lastFittedFontPx = nextFrame.FontSizePixels;
            _textFitter.Reset();
        }
        OverlayLayoutMetrics nextLayout = ComputeLayout(nextFrame);
        _layout = nextLayout;

        if (Width != nextLayout.WidthPx || Height != nextLayout.HeightPx)
            Size = new Size(nextLayout.WidthPx, nextLayout.HeightPx);

        double targetOpacity = Math.Clamp(nextFrame.OpacityByte / 255.0, 0.20, 0.98);
        if (Math.Abs(Opacity - targetOpacity) > 0.005)
            Opacity = targetOpacity;

        if (!_dragging)
        {
            ApplyPositionFromNormalized(_normalizedX, _normalizedY);
        }

        if (_excludeFromCapture != settings.ExcludeFromCapture || !_affinityApplied)
        {
            _excludeFromCapture = settings.ExcludeFromCapture;
            ApplyDisplayAffinity(_excludeFromCapture);
        }

        if (nextFrame.Visible)
        {
            if (!Visible)
                Show();
            Invalidate();
        }
        else if (Visible)
        {
            Hide();
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        ApplyDisplayAffinity(_excludeFromCapture);
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WmMouseActivate)
        {
            m.Result = (IntPtr)MaNoActivate;
            return;
        }

        base.WndProc(ref m);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);

        if (e.Button == MouseButtons.Right)
        {
            _onSnoozePrimary();
            return;
        }

        if (e.Button == MouseButtons.Left)
        {
            if (_layout.PrepButtonRect.Contains(e.Location))
            {
                if (_castSequenceActive && _onCancelCastAll is not null)
                    _onCancelCastAll();
                else
                    _onTogglePreFight();
                return;
            }

            _mouseDown = true;
            _dragging = false;
            _dragStartScreen = PointToScreen(e.Location);
            _formStartLocation = Location;
            Capture = true;
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);

        bool nowHoverPrep = _layout.PrepButtonRect.Contains(e.Location);
        if (nowHoverPrep != _prepHovered)
        {
            _prepHovered = nowHoverPrep;
            Invalidate();
        }

        if (!_mouseDown)
            return;

        Point currentScreen = PointToScreen(e.Location);
        int dx = currentScreen.X - _dragStartScreen.X;
        int dy = currentScreen.Y - _dragStartScreen.Y;

        if (!_dragging && (Math.Abs(dx) >= DragThresholdPx || Math.Abs(dy) >= DragThresholdPx))
            _dragging = true;

        if (_dragging)
        {
            Location = new Point(_formStartLocation.X + dx, _formStartLocation.Y + dy);
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (!_mouseDown)
            return;

        bool wasDragging = _dragging;
        _mouseDown = false;
        _dragging = false;
        Capture = false;

        if (wasDragging)
        {
            // Persist normalized HUD coordinates ONLY on MouseUp, never during MouseMove.
            Rectangle bounds = GetTargetScreenBounds();
            int availW = Math.Max(1, bounds.Width - Width);
            int availH = Math.Max(1, bounds.Height - Height);
            double nx = Math.Clamp((Location.X - bounds.Left) / (double)availW, 0.0, 1.0);
            double ny = Math.Clamp((Location.Y - bounds.Top) / (double)availH, 0.0, 1.0);
            _normalizedX = nx;
            _normalizedY = ny;
            _onPositionCommitted(nx, ny);
        }
        else if (e.Button == MouseButtons.Left && !_layout.PrepButtonRect.Contains(e.Location))
        {
            _onCastPrimary();
        }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (_prepHovered)
        {
            _prepHovered = false;
            Invalidate();
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

        RectangleF bounds = new(0.5f, 0.5f, Width - 1f, Height - 1f);
        Color bgColor = Color.FromArgb(255, Color.FromArgb(_frame.BackgroundColorArgb));
        Color borderColor = Color.FromArgb(_frame.BorderColorArgb);
        Color accentColor = Color.FromArgb(255, Color.FromArgb(_frame.AccentColorArgb));
        Color primaryText = Color.FromArgb(255, Color.FromArgb(_frame.PrimaryTextColorArgb));
        Color mutedText = Color.FromArgb(255, Color.FromArgb(_frame.MutedTextColorArgb));

        using (var bgPath = CreateRoundedRect(bounds, 7f))
        using (var bgBrush = new SolidBrush(bgColor))
        {
            g.FillPath(bgBrush, bgPath);

            // Subtle 3px left accent bar.
            g.SetClip(bgPath);
            using (var accentBrush = new SolidBrush(accentColor))
            {
                g.FillRectangle(accentBrush, _layout.AccentBarRect);
            }
            g.ResetClip();

            float borderWidth = _frame.ShouldPulseBorder ? 1.6f : 1.0f;
            using var borderPen = new Pen(borderColor, borderWidth);
            g.DrawPath(borderPen, bgPath);
        }

        if (_frame.Style == HudDisplayStyle.RadialRing)
        {
            PaintRadialRing(g, primaryText, mutedText, accentColor);
        }
        else if (_frame.Style == HudDisplayStyle.ChipStrip && _frame.Chips.Length > 0)
        {
            PaintChipStrip(g, primaryText, mutedText);
        }
        else
        {
            PaintCompactPill(g, primaryText, mutedText, accentColor);
        }

        PaintPrepButton(g, primaryText, mutedText, accentColor);
    }

    private void PaintCompactPill(Graphics g, Color primaryText, Color mutedText, Color accentColor)
    {
        int fontPx = Math.Clamp(_frame.FontSizePixels, HudPresentation.MinFontSizePixels, HudPresentation.MaxFontSizePixels);
        float subFontPx = Math.Max(9f, fontPx * 0.78f);

        using var primaryBrush = new SolidBrush(primaryText);
        using var accentBrush = new SolidBrush(accentColor);
        using var mutedBrush = new SolidBrush(mutedText);

        using var titleFormat = new StringFormat(StringFormatFlags.NoWrap)
        {
            Trimming = StringTrimming.EllipsisCharacter,
            LineAlignment = StringAlignment.Center,
            Alignment = StringAlignment.Near
        };

        using var timerFormat = new StringFormat(StringFormatFlags.NoWrap)
        {
            LineAlignment = StringAlignment.Center,
            Alignment = StringAlignment.Far
        };

        DrawFittedString(g, "pill.title", _frame.PrimaryTitle, "Segoe UI Semibold", fontPx, FontStyle.Bold, primaryBrush, _layout.TitleRect, titleFormat, minScale: 0.65f);

        // Micro-radial track + clockwise progress arc inside fixed 16px slot (0.000 px jitter).
        if (_layout.RingRect.Width > 0f && _layout.RingRect.Height > 0f)
        {
            using var trackPen = new Pen(Color.FromArgb(90, mutedText), 1.8f);
            g.DrawEllipse(trackPen, _layout.RingRect);

            if (_frame.ProgressFraction is double frac && double.IsFinite(frac) && frac > 0.001)
            {
                float sweep = (float)(360.0 * Math.Clamp(frac, 0.0, 1.0));
                using var arcPen = new Pen(accentColor, 1.8f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
                g.DrawArc(arcPen, _layout.RingRect, -90f, sweep);
            }
        }

        DrawFittedString(g, "pill.timer", _frame.PrimaryTimerText, "Consolas", fontPx, FontStyle.Bold, accentBrush, _layout.CountdownSlotRect, timerFormat, minScale: 0.65f);
        DrawFittedString(g, "pill.sub", _frame.SecondaryLine, "Segoe UI", subFontPx, FontStyle.Regular, mutedBrush, _layout.SecondaryRect, titleFormat, minScale: 0.65f);
    }

    private void PaintRadialRing(Graphics g, Color primaryText, Color mutedText, Color accentColor)
    {
        int fontPx = Math.Clamp(_frame.FontSizePixels, HudPresentation.MinFontSizePixels, HudPresentation.MaxFontSizePixels);
        float timerFontPx = Math.Clamp(fontPx * 0.84f, 10f, 20f);
        float subFontPx = Math.Max(9f, fontPx * 0.78f);

        RectangleF arcRect = RectangleF.Inflate(_layout.RingRect, -2.5f, -2.5f);
        using (var discBrush = new SolidBrush(Color.FromArgb(140, 0x10, 0x13, 0x19)))
            g.FillEllipse(discBrush, arcRect);

        using (var trackPen = new Pen(Color.FromArgb(95, mutedText), 3.0f))
            g.DrawEllipse(trackPen, arcRect);

        if (_frame.ProgressFraction is double frac && double.IsFinite(frac) && frac > 0.001)
        {
            float sweep = (float)(360.0 * Math.Clamp(frac, 0.0, 1.0));
            using var arcPen = new Pen(accentColor, 3.0f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            g.DrawArc(arcPen, arcRect, -90f, sweep);
        }
        else if (!_frame.IsAmbientHealthy)
        {
            using var warnPen = new Pen(accentColor, 2.8f);
            g.DrawEllipse(warnPen, arcRect);
        }

        using var primaryBrush = new SolidBrush(primaryText);
        using var accentBrush = new SolidBrush(accentColor);
        using var mutedBrush = new SolidBrush(mutedText);

        using var centerFmt = new StringFormat(StringFormatFlags.NoWrap)
        {
            Alignment = StringAlignment.Center,
            LineAlignment = StringAlignment.Center,
            Trimming = StringTrimming.None
        };
        using var leftFmt = new StringFormat(StringFormatFlags.NoWrap)
        {
            Trimming = StringTrimming.EllipsisCharacter,
            LineAlignment = StringAlignment.Center,
            Alignment = StringAlignment.Near
        };

        string subtitle = _castSequenceActive
            ? _frame.SecondaryLine
            : (!string.IsNullOrEmpty(_frame.NextRefreshHint)
                ? _frame.NextRefreshHint
                : (_frame.ExtraQueueCount > 0
                    ? string.Create(CultureInfo.InvariantCulture, $"+{_frame.ExtraQueueCount} more")
                    : (_frame.IsAmbientHealthy ? "Next refresh" : _frame.SecondaryLine)));

        // Fit inside-ring timer text to inscribed chord width so it never touches the circle stroke.
        float innerRadius = Math.Max(8f, (arcRect.Width * 0.5f) - 3f);
        float chordW = innerRadius * 1.68f;
        float centerX = _layout.RingRect.X + (_layout.RingRect.Width * 0.5f);
        RectangleF timerChordRect = new(centerX - (chordW * 0.5f), arcRect.Y + 2f, chordW, Math.Max(10f, arcRect.Height - 4f));

        DrawFittedString(g, "radial.timer", _frame.PrimaryTimerText, "Consolas", timerFontPx, FontStyle.Bold, accentBrush, timerChordRect, centerFmt, minScale: 0.50f);
        DrawFittedString(g, "radial.title", _frame.PrimaryTitle, "Segoe UI Semibold", fontPx, FontStyle.Bold, primaryBrush, _layout.TitleRect, leftFmt, minScale: 0.65f);
        DrawFittedString(g, "radial.sub", subtitle, "Segoe UI", subFontPx, FontStyle.Regular, mutedBrush, _layout.SecondaryRect, leftFmt, minScale: 0.65f);
    }

    private void PaintChipStrip(Graphics g, Color primaryText, Color mutedText)
    {
        int fontPx = Math.Clamp(_frame.FontSizePixels, HudPresentation.MinFontSizePixels, HudPresentation.MaxFontSizePixels);
        double digitWidth = fontPx * 0.60;
        double punctWidth = fontPx * 0.33;
        float slotWidth = (float)Math.Ceiling(TabularMetrics.FixedCountdownSlotWidthPx(digitWidth, punctWidth) + 8.0);
        float chipWidth = Math.Max(110f, fontPx * 6.0f + slotWidth);
        float chipHeight = Math.Max(30f, fontPx * 2.15f);
        float padX = 12f;
        float padY = 8f;
        float gap = 6f;
        float chipFontPx = Math.Max(10f, fontPx * 0.88f);

        using var primaryBrush = new SolidBrush(primaryText);
        using var chipBgBrush = new SolidBrush(Color.FromArgb(40, 255, 255, 255));
        using var leftFmt = new StringFormat(StringFormatFlags.NoWrap)
        {
            Trimming = StringTrimming.EllipsisCharacter,
            LineAlignment = StringAlignment.Center,
            Alignment = StringAlignment.Near
        };
        using var rightFmt = new StringFormat(StringFormatFlags.NoWrap)
        {
            LineAlignment = StringAlignment.Center,
            Alignment = StringAlignment.Far
        };

        int count = Math.Min(_frame.Chips.Length, HudPresentation.MaxVisibleChips);
        for (int i = 0; i < count; i++)
        {
            HudChipView chip = _frame.Chips[i];
            float x = AccentBarWidthPx + padX + i * (chipWidth + gap);
            var chipRect = new RectangleF(x, padY, chipWidth, chipHeight);
            Color chipAccent = Color.FromArgb(255, Color.FromArgb(chip.AccentColorArgb));

            using (var chipPath = CreateRoundedRect(chipRect, 5f))
            using (var borderPen = new Pen(chip.IsPrimary ? chipAccent : Color.FromArgb(90, chipAccent), chip.IsPrimary ? 1.4f : 1.0f))
            {
                g.FillPath(chipBgBrush, chipPath);
                g.DrawPath(borderPen, chipPath);
            }

            var textRect = new RectangleF(x + 6f, padY, Math.Max(16f, chipWidth - slotWidth - 10f), chipHeight);
            var timerRect = new RectangleF(x + chipWidth - slotWidth - 4f, padY, slotWidth, chipHeight);
            using var accentBrush = new SolidBrush(chipAccent);
            DrawFittedString(g, string.Create(CultureInfo.InvariantCulture, $"strip.chip.{i}"), chip.Label, "Segoe UI Semibold", chipFontPx, FontStyle.Bold, primaryBrush, textRect, leftFmt, minScale: 0.65f);
            DrawFittedString(g, string.Create(CultureInfo.InvariantCulture, $"strip.timer.{i}"), chip.TimerText, "Consolas", chipFontPx, FontStyle.Bold, accentBrush, timerRect, rightFmt, minScale: 0.65f);
        }
    }

    private void PaintPrepButton(Graphics g, Color primaryText, Color mutedText, Color accentColor)
    {
        RectangleF r = _layout.PrepButtonRect;
        bool highlighted = _castSequenceActive || _preFightArmed;
        Color fill = highlighted
            ? Color.FromArgb(_castSequenceActive ? 220 : 190, accentColor)
            : _prepHovered
                ? Color.FromArgb(75, 255, 255, 255)
                : Color.FromArgb(35, 255, 255, 255);
        Color border = highlighted ? accentColor : Color.FromArgb(110, mutedText);
        Color text = highlighted ? Color.FromArgb(0x11, 0x13, 0x18) : primaryText;
        string label = _castSequenceActive ? "Stop" : "Prep";

        using var path = CreateRoundedRect(r, 4f);
        using var fillBrush = new SolidBrush(fill);
        using var pen = new Pen(border, 1f);
        using var textBrush = new SolidBrush(text);
        using var fmt = new StringFormat(StringFormatFlags.NoWrap)
        {
            Alignment = StringAlignment.Center,
            LineAlignment = StringAlignment.Center
        };

        g.FillPath(fillBrush, path);
        g.DrawPath(pen, path);
        RectangleF inner = RectangleF.Inflate(r, -2f, -1f);
        DrawFittedString(g, "prep.btn", label, "Segoe UI Semibold", Math.Max(9f, _frame.FontSizePixels * 0.78f), FontStyle.Bold, textBrush, inner, fmt, minScale: 0.65f);
    }

    private void DrawFittedString(
        Graphics g,
        string slotKey,
        string? text,
        string fontFamily,
        float baseFontPx,
        FontStyle fontStyle,
        Brush brush,
        RectangleF rect,
        StringFormat format,
        float minScale = 0.65f)
    {
        if (string.IsNullOrEmpty(text) || rect.Width <= 1f || rect.Height <= 1f)
            return;

        float fittedPx = _textFitter.FitFontSize(
            slotKey,
            text,
            baseFontPx,
            Math.Max(4f, rect.Width - 2f),
            (canon, px) =>
            {
                using var probeFont = new Font(fontFamily, Math.Max(6f, px), fontStyle, GraphicsUnit.Pixel);
                return g.MeasureString(canon, probeFont, int.MaxValue, StringFormat.GenericTypographic).Width + 2f;
            },
            minScale: minScale);

        using var fittedFont = new Font(fontFamily, Math.Max(6f, fittedPx), fontStyle, GraphicsUnit.Pixel);
        GraphicsState saved = g.Save();
        try
        {
            g.SetClip(rect, CombineMode.Intersect);
            g.DrawString(text, fittedFont, brush, rect, format);
        }
        finally
        {
            g.Restore(saved);
        }
    }

    private void ApplyPositionFromNormalized(double nx, double ny)
    {
        Rectangle bounds = GetTargetScreenBounds();
        var (x, y) = HudPresentation.ComputeWindowPosition(
            bounds.Left,
            bounds.Top,
            bounds.Width,
            bounds.Height,
            Width,
            Height,
            nx,
            ny);

        if (Location.X != x || Location.Y != y)
            Location = new Point(x, y);
    }

    private Rectangle GetTargetScreenBounds()
    {
        Screen? screen = Screen.PrimaryScreen;
        return screen?.WorkingArea ?? new Rectangle(0, 0, 1920, 1080);
    }

    private void ApplyDisplayAffinity(bool exclude)
    {
        if (!IsHandleCreated)
            return;

        try
        {
            SetWindowDisplayAffinity(Handle, exclude ? WdaExcludeFromCapture : WdaNone);
            _affinityApplied = true;
        }
        catch (EntryPointNotFoundException)
        {
            _affinityApplied = true;
        }
        catch (DllNotFoundException)
        {
            _affinityApplied = true;
        }
    }

    private static GraphicsPath CreateRoundedRect(RectangleF bounds, float radius)
    {
        float d = Math.Max(1f, radius * 2f);
        var path = new GraphicsPath();
        path.AddArc(bounds.X, bounds.Y, d, d, 180, 90);
        path.AddArc(bounds.Right - d, bounds.Y, d, d, 270, 90);
        path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90);
        path.AddArc(bounds.X, bounds.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowDisplayAffinity(IntPtr hWnd, uint dwAffinity);
}
