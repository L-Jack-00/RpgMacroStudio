using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Threading;
using System.Windows.Forms;
using OpenCvSharp;
using OpenCvSharp.Extensions;
using RpgMacroHarness.Core;
using RpgMacroHarness.Data;
using RpgMacroHarness.Vision;

namespace RpgMacroHarness.UI;

/// <summary>
/// 현재 게임 화면 위에 '내 캐릭터 기준점', '도달 사거리 원(실시간 슬라이더 조절)',
/// '감지된 목표 박스 및 이동 방향 화살표'를 직관적으로 겹쳐 보여주는 사거리 미리보기 창입니다.
/// </summary>
public class TrackingPreviewDialog : Form
{
    private readonly TargetTrackingConfig _config;
    private readonly PlayerAnchorConfig _anchor;
    private readonly Dictionary<string, Mat> _cache = new();

    private Bitmap? _capturedBitmap;
    private OpenCvSharp.Point? _playerPos;
    private TargetScanResult? _scanResult;
    private int _originX;
    private int _originY;

    private Panel _canvasPanel = null!;
    private TrackBar _sliderRange = null!;
    private NumericUpDown _numRange = null!;
    private NumericUpDown _numVertTol = null!;
    private Label _lblSummary = null!;
    private bool _syncingRange = false;

    public int AdjustedStopDistancePx { get; private set; }
    public int AdjustedVerticalTolerancePx { get; private set; }

    public TrackingPreviewDialog(TargetTrackingConfig config, PlayerAnchorConfig anchor)
    {
        _config = config;
        _anchor = anchor;
        AdjustedStopDistancePx = Math.Clamp(config.StopDistancePx, 10, 600);
        AdjustedVerticalTolerancePx = Math.Clamp(config.VerticalTolerancePx, 10, 600);

        InitializeComponent();
        AppThemeHelper.ApplyTheme(this, AppSettings.Current.IsDarkMode);
        CaptureAndAnalyze(hideWindow: false);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        AppThemeHelper.UpdateFormTitleBarTheme(this, AppSettings.Current.IsDarkMode);
    }

    private void InitializeComponent()
    {
        bool ko = Localization.IsKorean;

        Text = ko ? "👁️ 목표 감지 및 도달 사거리 미리보기" : "👁️ Target Detection & Stop Range Preview";
        Size = new System.Drawing.Size(920, 640);
        MinimumSize = new System.Drawing.Size(920, 640);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MaximizeBox = false;
        MinimizeBox = false;
        Font = AppFontHelper.GetEmojiFont(9.5f);

        var pnlTop = new Panel { Dock = DockStyle.Top, Height = 44, Padding = new Padding(12, 8, 12, 6) };
        _lblSummary = new Label
        {
            Text = ko ? "화면을 분석 중..." : "Analyzing screen...",
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft,
            Font = AppFontHelper.GetEmojiFont(9.5f, FontStyle.Bold)
        };
        var btnRecapture = new Button
        {
            Text = ko ? "🔄 화면 다시 캡처" : "🔄 Re-Capture Screen",
            Dock = DockStyle.Right,
            Width = 155,
            Height = 28,
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.FromArgb(41, 128, 185),
            ForeColor = Color.White,
            Font = AppFontHelper.GetEmojiFont(9f, FontStyle.Bold)
        };
        btnRecapture.Click += (s, e) => CaptureAndAnalyze(hideWindow: true);
        pnlTop.Controls.Add(_lblSummary);
        pnlTop.Controls.Add(btnRecapture);

        var pnlBottom = new Panel { Dock = DockStyle.Bottom, Height = 64, Padding = new Padding(14, 10, 14, 10) };

        var lblRange = new Label { Text = ko ? "도달 사거리:" : "Stop Range:", Left = 14, Top = 20, Width = 88 };
        _sliderRange = new TrackBar
        {
            Left = 104,
            Top = 14,
            Width = 225,
            Minimum = 10,
            Maximum = 600,
            TickFrequency = 50,
            Value = AdjustedStopDistancePx
        };
        _numRange = new NumericUpDown
        {
            Left = 335,
            Top = 18,
            Width = 65,
            Minimum = 10,
            Maximum = 600,
            Value = AdjustedStopDistancePx
        };

        var lblVTol = new Label
        {
            Text = ko ? "층 높이(Y):" : "Y-Band:",
            Left = 415,
            Top = 20,
            Width = 78,
            Visible = _config.MovementPreset == TrackingMovementPreset.SideScroller2D && _config.RestrictVerticalBand
        };
        _numVertTol = new NumericUpDown
        {
            Left = 496,
            Top = 18,
            Width = 65,
            Minimum = 10,
            Maximum = 600,
            Value = AdjustedVerticalTolerancePx,
            Visible = _config.MovementPreset == TrackingMovementPreset.SideScroller2D && _config.RestrictVerticalBand
        };
        _numVertTol.ValueChanged += (s, e) =>
        {
            AdjustedVerticalTolerancePx = (int)_numVertTol.Value;
            ReEvaluateCandidatesFromCurrentCapture();
        };

        _sliderRange.Scroll += (s, e) =>
        {
            if (_syncingRange) return;
            _syncingRange = true;
            AdjustedStopDistancePx = _sliderRange.Value;
            _numRange.Value = AdjustedStopDistancePx;
            _syncingRange = false;
            UpdateSummaryText();
            _canvasPanel.Invalidate();
        };
        _numRange.ValueChanged += (s, e) =>
        {
            if (_syncingRange) return;
            _syncingRange = true;
            AdjustedStopDistancePx = (int)_numRange.Value;
            _sliderRange.Value = Math.Clamp(AdjustedStopDistancePx, 10, 600);
            _syncingRange = false;
            UpdateSummaryText();
            _canvasPanel.Invalidate();
        };

        var btnApply = new Button
        {
            Text = ko ? "✔ 사거리 적용" : "✔ Apply Range",
            DialogResult = DialogResult.OK,
            Left = 670,
            Top = 14,
            Width = 125,
            Height = 34,
            BackColor = Color.FromArgb(46, 204, 113),
            ForeColor = Color.White,
            Font = new Font(Font, FontStyle.Bold)
        };
        var btnClose = new Button
        {
            Text = ko ? "닫기" : "Close",
            DialogResult = DialogResult.Cancel,
            Left = 802,
            Top = 14,
            Width = 90,
            Height = 34
        };

        pnlBottom.Controls.AddRange(new Control[] { lblRange, _sliderRange, _numRange, lblVTol, _numVertTol, btnApply, btnClose });

        _canvasPanel = new DoubleBufferedPreviewPanel
        {
            Dock = DockStyle.Fill,
            BackColor = Color.FromArgb(14, 18, 28)
        };
        _canvasPanel.Paint += OnCanvasPaint;

        Controls.Add(_canvasPanel);
        Controls.Add(pnlBottom);
        Controls.Add(pnlTop);

        AcceptButton = btnApply;
        CancelButton = btnClose;
    }

    private void CaptureAndAnalyze(bool hideWindow)
    {
        if (hideWindow)
        {
            Hide();
            Thread.Sleep(250);
        }

        try
        {
            var vsBounds = ScreenCapture.VirtualScreenBounds;
            _originX = vsBounds.Left;
            _originY = vsBounds.Top;

            using var screenMat = ScreenCapture.CaptureScreen();
            _capturedBitmap?.Dispose();
            _capturedBitmap = BitmapConverter.ToBitmap(screenMat);

            _playerPos = TargetTrackerEngine.ResolvePlayerAnchor(screenMat, _anchor, _cache, _originX, _originY);
            _scanResult = TargetTrackerEngine.ScanTargets(screenMat, BuildPreviewConfig(), _playerPos, _cache, _originX, _originY);
        }
        catch (Exception ex)
        {
            _lblSummary.Text = Localization.IsKorean ? $"캡처 오류: {ex.Message}" : $"Capture Error: {ex.Message}";
        }
        finally
        {
            if (hideWindow)
            {
                Show();
                Activate();
            }
        }

        UpdateSummaryText();
        _canvasPanel.Invalidate();
    }

    private TargetTrackingConfig BuildPreviewConfig() => new()
    {
        TargetTemplates = _config.TargetTemplates,
        AllowFlipHorizontal = _config.AllowFlipHorizontal,
        IgnoreBackgroundEdges = _config.IgnoreBackgroundEdges,
        EnableTargetLockOn = _config.EnableTargetLockOn,
        LockOnRadiusPx = _config.LockOnRadiusPx,
        RestrictVerticalBand = _config.RestrictVerticalBand,
        VerticalTolerancePx = AdjustedVerticalTolerancePx,
        AccuracyPercent = _config.AccuracyPercent,
        SearchRoi = _config.SearchRoi,
        MovementPreset = _config.MovementPreset,
        StopDistancePx = AdjustedStopDistancePx,
        KeyLeft = _config.KeyLeft,
        KeyRight = _config.KeyRight,
        KeyUp = _config.KeyUp,
        KeyDown = _config.KeyDown
    };

    private void ReEvaluateCandidatesFromCurrentCapture()
    {
        if (_capturedBitmap != null)
        {
            try
            {
                using var mat = BitmapConverter.ToMat(_capturedBitmap);
                _scanResult = TargetTrackerEngine.ScanTargets(mat, BuildPreviewConfig(), _playerPos, _cache, _originX, _originY);
            }
            catch { }
        }
        UpdateSummaryText();
        _canvasPanel.Invalidate();
    }

    private void UpdateSummaryText()
    {
        bool ko = Localization.IsKorean;
        if (!_playerPos.HasValue)
        {
            _lblSummary.Text = ko
                ? "⚠️ 캐릭터 기준점 마커를 찾지 못했습니다. (기준점 설정을 확인하세요)"
                : "⚠️ Player anchor marker not found. Check anchor settings.";
            return;
        }

        var primary = _scanResult?.Primary;
        int totalDetected = _scanResult?.AllCandidates.Count ?? 0;
        int filteredCount = _scanResult?.AllCandidates.Count(c => c.IsFilteredByVerticalBand) ?? 0;

        if (primary == null || !primary.Found)
        {
            string filtMsg = filteredCount > 0
                ? (ko ? $" (다른 층 {filteredCount}마리 제외됨)" : $" ({filteredCount} filtered by Y-band)")
                : "";
            _lblSummary.Text = ko
                ? $"🔵 기준점: ({_playerPos.Value.X}, {_playerPos.Value.Y})  |  🔴 추적 대상 미감지{filtMsg}"
                : $"🔵 Anchor: ({_playerPos.Value.X}, {_playerPos.Value.Y})  |  🔴 No valid target{filtMsg}";
            return;
        }

        var step = TargetTrackerEngine.EvaluateNavigationStep(_playerPos.Value, primary.Center, BuildPreviewConfig());

        string statusText = step.IsReached
            ? (ko ? "✅ 사거리 내 도달!" : "✅ Inside Stop Range!")
            : (ko ? $"이동: {step.DirectionLabel} ({step.DistancePx:F0}px)" : $"Move: {step.DirectionLabel} ({step.DistancePx:F0}px)");

        string multiTag = totalDetected > 1
            ? (ko ? $" · 후보 {totalDetected}개 중 최단 선택" : $" · Nearest of {totalDetected}")
            : "";

        _lblSummary.Text = ko
            ? $"🔵 기준점 ({_playerPos.Value.X},{_playerPos.Value.Y})  |  🎯 감지 ({primary.Score * 100:F0}%{multiTag})  |  {statusText}"
            : $"🔵 Anchor ({_playerPos.Value.X},{_playerPos.Value.Y})  |  🎯 Found ({primary.Score * 100:F0}%{multiTag})  |  {statusText}";
    }

    private void OnCanvasPaint(object? sender, PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;

        if (_capturedBitmap == null) return;

        // 비율 유지 Fit 계산
        float scaleX = (float)_canvasPanel.ClientSize.Width / _capturedBitmap.Width;
        float scaleY = (float)_canvasPanel.ClientSize.Height / _capturedBitmap.Height;
        float scale = Math.Min(scaleX, scaleY);

        float drawW = _capturedBitmap.Width * scale;
        float drawH = _capturedBitmap.Height * scale;
        float offsetX = (_canvasPanel.ClientSize.Width - drawW) / 2f;
        float offsetY = (_canvasPanel.ClientSize.Height - drawH) / 2f;

        g.DrawImage(_capturedBitmap, offsetX, offsetY, drawW, drawH);

        PointF ToView(int screenX, int screenY) =>
            new(offsetX + (screenX - _originX) * scale, offsetY + (screenY - _originY) * scale);

        // 1. 탐색 ROI 표시
        if (_config.SearchRoi != null)
        {
            var topLeft = ToView(_config.SearchRoi.X, _config.SearchRoi.Y);
            float rw = _config.SearchRoi.Width * scale;
            float rh = _config.SearchRoi.Height * scale;
            using var roiPen = new Pen(Color.FromArgb(220, 241, 196, 15), 2f) { DashStyle = DashStyle.Dash };
            g.DrawRectangle(roiPen, topLeft.X, topLeft.Y, rw, rh);
        }

        // 2. 캐릭터 기준점 + 도달 사거리 원 표시
        if (_playerPos.HasValue)
        {
            var pView = ToView(_playerPos.Value.X, _playerPos.Value.Y);
            float rView = AdjustedStopDistancePx * scale;
            float rHyst = rView * 1.15f;

            // 반투명 초록 사거리 원
            using (var fillBrush = new SolidBrush(Color.FromArgb(42, 46, 204, 113)))
            {
                g.FillEllipse(fillBrush, pView.X - rView, pView.Y - rView, rView * 2, rView * 2);
            }
            using (var rangePen = new Pen(Color.FromArgb(230, 46, 204, 113), 2.2f))
            {
                g.DrawEllipse(rangePen, pView.X - rView, pView.Y - rView, rView * 2, rView * 2);
            }
            using (var hystPen = new Pen(Color.FromArgb(130, 46, 204, 113), 1.2f) { DashStyle = DashStyle.Dot })
            {
                g.DrawEllipse(hystPen, pView.X - rHyst, pView.Y - rHyst, rHyst * 2, rHyst * 2);
            }

            // 2D 횡스크롤 모드일 때는 좌/우 수직 사거리 가이드선 및 같은 층(Y축) 허용 밴드 표시
            if (_config.MovementPreset == TrackingMovementPreset.SideScroller2D)
            {
                using var sidePen = new Pen(Color.FromArgb(140, 46, 204, 113), 1.5f) { DashStyle = DashStyle.Dash };
                g.DrawLine(sidePen, pView.X - rView, offsetY, pView.X - rView, offsetY + drawH);
                g.DrawLine(sidePen, pView.X + rView, offsetY, pView.X + rView, offsetY + drawH);

                if (_config.RestrictVerticalBand)
                {
                    float vBand = AdjustedVerticalTolerancePx * scale;
                    float bandTop = Math.Max(offsetY, pView.Y - vBand);
                    float bandBottom = Math.Min(offsetY + drawH, pView.Y + vBand);
                    using var bandBrush = new SolidBrush(Color.FromArgb(24, 0, 206, 201));
                    g.FillRectangle(bandBrush, offsetX, bandTop, drawW, Math.Max(0, bandBottom - bandTop));
                    using var bandPen = new Pen(Color.FromArgb(170, 0, 206, 201), 1.5f) { DashStyle = DashStyle.Dash };
                    g.DrawLine(bandPen, offsetX, bandTop, offsetX + drawW, bandTop);
                    g.DrawLine(bandPen, offsetX, bandBottom, offsetX + drawW, bandBottom);
                }
            }

            // 파란 기준점 십자선
            using var anchorPen = new Pen(Color.FromArgb(240, 52, 152, 219), 2.5f);
            g.DrawLine(anchorPen, pView.X - 14, pView.Y, pView.X + 14, pView.Y);
            g.DrawLine(anchorPen, pView.X, pView.Y - 14, pView.X, pView.Y + 14);
            using var anchorDot = new SolidBrush(Color.FromArgb(52, 152, 219));
            g.FillEllipse(anchorDot, pView.X - 4, pView.Y - 4, 8, 8);
        }

        // 3. 감지된 모든 목표 후보 렌더링 (다른 층 제외 = 회색, 차순위 후보 = 주황, 최종 선택 목표 = 빨강 + 화살표)
        var primaryTarget = _scanResult?.Primary;
        if (_scanResult != null && _scanResult.AllCandidates.Count > 0)
        {
            using var badgeFont = AppFontHelper.GetDefaultFont(8.2f, FontStyle.Bold);
            foreach (var cand in _scanResult.AllCandidates)
            {
                bool isPrimary = primaryTarget != null && primaryTarget.Found && cand.Center == primaryTarget.Center;
                if (isPrimary) continue; // 최종 선택 목표는 맨 위에 덮어 그림

                var bTL = ToView(cand.Bounds.X, cand.Bounds.Y);
                float bw = Math.Max(8f, cand.Bounds.Width * scale);
                float bh = Math.Max(8f, cand.Bounds.Height * scale);

                if (cand.IsFilteredByVerticalBand)
                {
                    using var grayPen = new Pen(Color.FromArgb(170, 150, 160, 175), 1.6f) { DashStyle = DashStyle.Dash };
                    g.DrawRectangle(grayPen, bTL.X, bTL.Y, bw, bh);
                    string fTag = Localization.IsKorean ? "다른 층 제외" : "Y-Filtered";
                    g.DrawString(fTag, badgeFont, Brushes.LightGray, bTL.X, Math.Max(offsetY + 2, bTL.Y - 15));
                }
                else
                {
                    using var secPen = new Pen(Color.FromArgb(200, 243, 156, 18), 1.8f) { DashStyle = DashStyle.Dash };
                    g.DrawRectangle(secPen, bTL.X, bTL.Y, bw, bh);
                    g.DrawString($"{cand.Score * 100:F0}%", badgeFont, Brushes.Orange, bTL.X, Math.Max(offsetY + 2, bTL.Y - 15));
                }
            }
        }

        if (primaryTarget != null && primaryTarget.Found)
        {
            var bTopLeft = ToView(primaryTarget.Bounds.X, primaryTarget.Bounds.Y);
            float bw = Math.Max(8f, primaryTarget.Bounds.Width * scale);
            float bh = Math.Max(8f, primaryTarget.Bounds.Height * scale);

            using (var targetPen = new Pen(Color.FromArgb(245, 231, 76, 60), 2.5f))
            {
                g.DrawRectangle(targetPen, bTopLeft.X, bTopLeft.Y, bw, bh);
            }

            var tView = ToView(primaryTarget.Center.X, primaryTarget.Center.Y);
            if (_playerPos.HasValue)
            {
                var pView = ToView(_playerPos.Value.X, _playerPos.Value.Y);
                using var arrowPen = new Pen(Color.FromArgb(235, 255, 195, 18), 3f)
                {
                    CustomEndCap = new AdjustableArrowCap(5f, 6f)
                };
                g.DrawLine(arrowPen, pView, tView);
            }

            string badge = $"★ {primaryTarget.MatchedTemplateName} ({primaryTarget.Score * 100:F0}%)";
            using var badgeFont = AppFontHelper.GetDefaultFont(8.5f, FontStyle.Bold);
            var txtSize = g.MeasureString(badge, badgeFont);
            var badgeRect = new RectangleF(bTopLeft.X, Math.Max(offsetY + 2, bTopLeft.Y - txtSize.Height - 4), txtSize.Width + 10, txtSize.Height + 2);
            using var bgBrush = new SolidBrush(Color.FromArgb(215, 192, 57, 43));
            g.FillRectangle(bgBrush, badgeRect);
            g.DrawString(badge, badgeFont, Brushes.White, badgeRect.X + 5, badgeRect.Y + 1);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _capturedBitmap?.Dispose();
            foreach (var m in _cache.Values) m.Dispose();
            _cache.Clear();
        }
        base.Dispose(disposing);
    }

    private sealed class DoubleBufferedPreviewPanel : Panel
    {
        public DoubleBufferedPreviewPanel()
        {
            DoubleBuffered = true;
            ResizeRedraw = true;
        }
    }
}
