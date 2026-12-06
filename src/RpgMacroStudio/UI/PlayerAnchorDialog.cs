using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Threading;
using System.Windows.Forms;
using RpgMacroHarness.Data;

namespace RpgMacroHarness.UI;

/// <summary>
/// 프로필 공통 '내 캐릭터 기준점(Anchor)' 설정 대화창입니다.
/// 화면 중앙 고정, 이미지/마커 추적(화면 직접 캡처 지원), 고정 좌표 3가지 방식을 지원합니다.
/// </summary>
public class PlayerAnchorDialog : Form
{
    public PlayerAnchorConfig AnchorConfig { get; private set; }

    private CustomComboBox _cboMode = null!;
    private Panel _pnlCenter = null!;
    private NumericUpDown _numOffsetX = null!;
    private NumericUpDown _numOffsetY = null!;

    private Panel _pnlMarker = null!;
    private TextBox _txtMarkerPath = null!;
    private PictureBox _picMarker = null!;
    private NumericUpDown _numMarkerAcc = null!;
    private Label _lblMarkerRoi = null!;
    private NumericUpDown _numMarkerOffsetX = null!;
    private NumericUpDown _numMarkerOffsetY = null!;

    private Panel _pnlFixed = null!;
    private NumericUpDown _numFixedX = null!;
    private NumericUpDown _numFixedY = null!;

    private string? _workingImagePath;
    private string? _workingImageBase64;
    private RoiConfig? _workingMarkerRoi;

    public PlayerAnchorDialog(PlayerAnchorConfig? existing = null)
    {
        var src = existing ?? new PlayerAnchorConfig();
        AnchorConfig = new PlayerAnchorConfig
        {
            Mode = src.Mode,
            OffsetX = src.OffsetX,
            OffsetY = src.OffsetY,
            FixedX = src.FixedX,
            FixedY = src.FixedY,
            MarkerImagePath = src.MarkerImagePath,
            MarkerImageBase64 = src.MarkerImageBase64,
            MarkerAccuracyPercent = src.MarkerAccuracyPercent,
            MarkerSearchRoi = src.MarkerSearchRoi != null
                ? new RoiConfig { X = src.MarkerSearchRoi.X, Y = src.MarkerSearchRoi.Y, Width = src.MarkerSearchRoi.Width, Height = src.MarkerSearchRoi.Height }
                : null
        };
        _workingImagePath = AnchorConfig.MarkerImagePath;
        _workingImageBase64 = AnchorConfig.MarkerImageBase64;
        _workingMarkerRoi = AnchorConfig.MarkerSearchRoi;

        InitializeComponent();
        LoadData();
        AppThemeHelper.ApplyTheme(this, AppSettings.Current.IsDarkMode);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        AppThemeHelper.UpdateFormTitleBarTheme(this, AppSettings.Current.IsDarkMode);
    }

    private void InitializeComponent()
    {
        bool ko = Localization.IsKorean;

        Text = ko ? "내 캐릭터 기준점(Anchor) 설정" : "Player Character Anchor Settings";
        Size = new Size(540, 420);
        MinimumSize = new Size(540, 420);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MaximizeBox = false;
        MinimizeBox = false;
        Font = AppFontHelper.GetEmojiFont(9.5f);

        var lblHeader = new Label
        {
            Text = ko ? "목표까지 이동할 때 내 캐릭터의 위치를 판별하는 기준을 1회만 설정합니다." : "Configure how your character position is resolved for target tracking.",
            Left = 20,
            Top = 14,
            Width = 490,
            Height = 22,
            ForeColor = Color.Gray
        };

        var lblMode = new Label { Text = ko ? "기준점 방식:" : "Anchor Mode:", Left = 20, Top = 48, Width = 95 };
        _cboMode = new CustomComboBox { Left = 120, Top = 45, Width = 385, DropDownStyle = ComboBoxStyle.DropDownList };
        _cboMode.Items.AddRange(new object[]
        {
            ko ? "🧭 화면 중앙 고정 (기본값 · 0초 설정)" : "🧭 Screen Center Fixed (Default)",
            ko ? "🖼️ 캐릭터 마커/닉네임 이미지 추적" : "🖼️ Character Marker / Nametag Image",
            ko ? "📍 고정 화면 좌표 (X, Y) 직접 지정" : "📍 Fixed Screen Coordinates (X, Y)"
        });
        _cboMode.SelectedIndexChanged += (s, e) => UpdateSubPanels();

        // 1. 화면 중앙 고정 패널
        _pnlCenter = new Panel { Left = 20, Top = 88, Width = 485, Height = 220, Visible = false };
        var lblCenterDesc = new Label
        {
            Text = ko ? "카메라가 캐릭터를 따라다니는 게임에 적합합니다. 미세한 오차가 있으면 오프셋으로 보정하세요." : "Best for games where the camera follows your character. Adjust offset if needed.",
            Left = 6,
            Top = 10,
            Width = 470,
            Height = 40,
            ForeColor = Color.Gray
        };
        var lblOffX = new Label { Text = ko ? "가로 오프셋(X):" : "Offset X (px):", Left = 6, Top = 62, Width = 115 };
        _numOffsetX = new NumericUpDown { Left = 125, Top = 59, Width = 90, Minimum = -2000, Maximum = 2000, Value = 0 };
        var lblOffY = new Label { Text = ko ? "세로 오프셋(Y):" : "Offset Y (px):", Left = 240, Top = 62, Width = 115 };
        _numOffsetY = new NumericUpDown { Left = 360, Top = 59, Width = 90, Minimum = -2000, Maximum = 2000, Value = 0 };
        _pnlCenter.Controls.AddRange(new Control[] { lblCenterDesc, lblOffX, _numOffsetX, lblOffY, _numOffsetY });

        // 2. 이미지 마커 추적 패널
        _pnlMarker = new Panel { Left = 20, Top = 88, Width = 485, Height = 220, Visible = false };
        var btnCaptureMarker = new Button
        {
            Text = ko ? "✂️ 화면에서 캡처" : "✂️ Screen Capture",
            Left = 6,
            Top = 8,
            Width = 145,
            Height = 32,
            BackColor = Color.FromArgb(46, 204, 113),
            ForeColor = Color.White,
            Font = new Font(Font, FontStyle.Bold)
        };
        btnCaptureMarker.Click += (s, e) => CaptureMarkerFromScreen();

        var btnBrowseMarker = new Button { Text = ko ? "📁 파일 열기" : "📁 Browse File", Left = 158, Top = 8, Width = 120, Height = 32 };
        btnBrowseMarker.Click += (s, e) => BrowseMarkerFile();

        _picMarker = new PictureBox
        {
            Left = 385,
            Top = 6,
            Width = 92,
            Height = 64,
            BorderStyle = BorderStyle.FixedSingle,
            SizeMode = PictureBoxSizeMode.Zoom
        };

        _txtMarkerPath = new TextBox { Left = 6, Top = 48, Width = 368, ReadOnly = true };

        var lblAcc = new Label { Text = ko ? "일치 정확도(%):" : "Accuracy (%):", Left = 6, Top = 86, Width = 110 };
        _numMarkerAcc = new NumericUpDown { Left = 120, Top = 83, Width = 70, Minimum = 40, Maximum = 100, DecimalPlaces = 1, Value = 85 };

        var btnMarkerRoi = new Button { Text = ko ? "🎯 마커 탐색 영역" : "🎯 Marker Search ROI", Left = 205, Top = 81, Width = 150, Height = 28 };
        btnMarkerRoi.Click += (s, e) => SelectMarkerRoi();

        _lblMarkerRoi = new Label { Text = ko ? "영역: 전체 화면" : "ROI: Full Screen", Left = 6, Top = 118, Width = 465, Height = 22, ForeColor = Color.Gray };

        var lblMOffX = new Label { Text = ko ? "마커→몸통 X:" : "Body Offset X:", Left = 6, Top = 152, Width = 105 };
        _numMarkerOffsetX = new NumericUpDown { Left = 115, Top = 149, Width = 80, Minimum = -1000, Maximum = 1000, Value = 0 };
        var lblMOffY = new Label { Text = ko ? "마커→몸통 Y:" : "Body Offset Y:", Left = 215, Top = 152, Width = 105 };
        _numMarkerOffsetY = new NumericUpDown { Left = 325, Top = 149, Width = 80, Minimum = -1000, Maximum = 1000, Value = 0 };

        _pnlMarker.Controls.AddRange(new Control[]
        {
            btnCaptureMarker, btnBrowseMarker, _picMarker, _txtMarkerPath,
            lblAcc, _numMarkerAcc, btnMarkerRoi, _lblMarkerRoi,
            lblMOffX, _numMarkerOffsetX, lblMOffY, _numMarkerOffsetY
        });

        // 3. 고정 좌표 패널
        _pnlFixed = new Panel { Left = 20, Top = 88, Width = 485, Height = 220, Visible = false };
        var lblFX = new Label { Text = ko ? "X 좌표:" : "X Coord:", Left = 6, Top = 16, Width = 70 };
        _numFixedX = new NumericUpDown { Left = 80, Top = 13, Width = 95, Minimum = -10000, Maximum = 10000, Value = 960 };
        var lblFY = new Label { Text = ko ? "Y 좌표:" : "Y Coord:", Left = 195, Top = 16, Width = 70 };
        _numFixedY = new NumericUpDown { Left = 270, Top = 13, Width = 95, Minimum = -10000, Maximum = 10000, Value = 540 };
        var btnPickFixed = new Button
        {
            Text = ko ? "🎯 화면 클릭하여 캐릭터 위치 지정" : "🎯 Click Screen to Pick Position",
            Left = 6,
            Top = 58,
            Width = 310,
            Height = 34,
            BackColor = Color.FromArgb(46, 204, 113),
            ForeColor = Color.White,
            Font = new Font(Font, FontStyle.Bold)
        };
        btnPickFixed.Click += (s, e) => PickFixedCoord();
        _pnlFixed.Controls.AddRange(new Control[] { lblFX, _numFixedX, lblFY, _numFixedY, btnPickFixed });

        var btnOk = new Button
        {
            Text = ko ? "저장" : "Save",
            DialogResult = DialogResult.OK,
            Left = 310,
            Top = 325,
            Width = 95,
            Height = 34,
            BackColor = Color.FromArgb(52, 152, 219),
            ForeColor = Color.White,
            Font = new Font(Font, FontStyle.Bold)
        };
        btnOk.Click += (s, e) => SaveData();

        var btnCancel = new Button
        {
            Text = ko ? "취소" : "Cancel",
            DialogResult = DialogResult.Cancel,
            Left = 412,
            Top = 325,
            Width = 90,
            Height = 34
        };

        Controls.AddRange(new Control[] { lblHeader, lblMode, _cboMode, _pnlCenter, _pnlMarker, _pnlFixed, btnOk, btnCancel });
        AcceptButton = btnOk;
        CancelButton = btnCancel;
    }

    private void LoadData()
    {
        _cboMode.SelectedIndex = AnchorConfig.Mode switch
        {
            PlayerAnchorMode.ImageMarker => 1,
            PlayerAnchorMode.FixedCoordinate => 2,
            _ => 0
        };
        _numOffsetX.Value = Math.Clamp(AnchorConfig.OffsetX, -2000, 2000);
        _numOffsetY.Value = Math.Clamp(AnchorConfig.OffsetY, -2000, 2000);
        _numMarkerOffsetX.Value = Math.Clamp(AnchorConfig.OffsetX, -1000, 1000);
        _numMarkerOffsetY.Value = Math.Clamp(AnchorConfig.OffsetY, -1000, 1000);
        _numFixedX.Value = Math.Clamp(AnchorConfig.FixedX, -10000, 10000);
        _numFixedY.Value = Math.Clamp(AnchorConfig.FixedY, -10000, 10000);
        _numMarkerAcc.Value = (decimal)Math.Clamp(AnchorConfig.MarkerAccuracyPercent, 40.0, 100.0);
        _txtMarkerPath.Text = string.IsNullOrEmpty(_workingImagePath)
            ? (!string.IsNullOrEmpty(_workingImageBase64) ? (Localization.IsKorean ? "(화면 캡처 내장 이미지)" : "(Embedded Screen Capture)") : "")
            : _workingImagePath;

        if (_workingMarkerRoi != null)
        {
            _lblMarkerRoi.Text = $"ROI: [{_workingMarkerRoi.X}, {_workingMarkerRoi.Y}, {_workingMarkerRoi.Width}x{_workingMarkerRoi.Height}]";
        }
        LoadPreviewImage();
        UpdateSubPanels();
    }

    private void LoadPreviewImage()
    {
        try
        {
            if (!string.IsNullOrEmpty(_workingImageBase64))
            {
                byte[] bytes = Convert.FromBase64String(_workingImageBase64);
                using var ms = new MemoryStream(bytes);
                using var img = Image.FromStream(ms);
                _picMarker.Image?.Dispose();
                _picMarker.Image = new Bitmap(img);
            }
            else if (!string.IsNullOrEmpty(_workingImagePath) && File.Exists(_workingImagePath))
            {
                using var img = Image.FromFile(_workingImagePath);
                _picMarker.Image?.Dispose();
                _picMarker.Image = new Bitmap(img);
            }
        }
        catch { }
    }

    private void UpdateSubPanels()
    {
        _pnlCenter.Visible = _cboMode.SelectedIndex == 0;
        _pnlMarker.Visible = _cboMode.SelectedIndex == 1;
        _pnlFixed.Visible = _cboMode.SelectedIndex == 2;
    }

    private void CaptureMarkerFromScreen()
    {
        Hide();
        Thread.Sleep(250);
        try
        {
            using var roiForm = new RoiSelectorForm();
            if (roiForm.ShowDialog() == DialogResult.OK && roiForm.SelectedRoi.Width >= 4 && roiForm.SelectedRoi.Height >= 4)
            {
                var r = roiForm.SelectedRoi;
                using var bmp = new Bitmap(r.Width, r.Height);
                using (var g = Graphics.FromImage(bmp))
                {
                    g.CopyFromScreen(r.Location, Point.Empty, r.Size);
                }
                using var ms = new MemoryStream();
                bmp.Save(ms, ImageFormat.Png);
                _workingImageBase64 = Convert.ToBase64String(ms.ToArray());
                _workingImagePath = null;
                _txtMarkerPath.Text = Localization.IsKorean
                    ? $"화면 캡처 마커 ({r.Width}x{r.Height})"
                    : $"Captured Marker ({r.Width}x{r.Height})";
                LoadPreviewImage();
            }
        }
        finally
        {
            Show();
            Activate();
        }
    }

    private void BrowseMarkerFile()
    {
        using var dlg = new OpenFileDialog
        {
            Filter = "Image Files (*.png;*.jpg;*.bmp)|*.png;*.jpg;*.bmp|All Files (*.*)|*.*"
        };
        if (dlg.ShowDialog(this) == DialogResult.OK)
        {
            _workingImagePath = dlg.FileName;
            try
            {
                _workingImageBase64 = Convert.ToBase64String(File.ReadAllBytes(dlg.FileName));
            }
            catch { }
            _txtMarkerPath.Text = dlg.FileName;
            LoadPreviewImage();
        }
    }

    private void SelectMarkerRoi()
    {
        Hide();
        Thread.Sleep(250);
        try
        {
            using var roiForm = new RoiSelectorForm();
            if (roiForm.ShowDialog() == DialogResult.OK)
            {
                var r = roiForm.SelectedRoi;
                _workingMarkerRoi = new RoiConfig { X = r.X, Y = r.Y, Width = r.Width, Height = r.Height };
                _lblMarkerRoi.Text = $"ROI: [{r.X}, {r.Y}, {r.Width}x{r.Height}]";
            }
        }
        finally
        {
            Show();
            Activate();
        }
    }

    private void PickFixedCoord()
    {
        Hide();
        Thread.Sleep(250);
        try
        {
            using var picker = new CoordinatePickerForm();
            if (picker.ShowDialog() == DialogResult.OK)
            {
                _numFixedX.Value = Math.Clamp(picker.SelectedPoint.X, -10000, 10000);
                _numFixedY.Value = Math.Clamp(picker.SelectedPoint.Y, -10000, 10000);
            }
        }
        finally
        {
            Show();
            Activate();
        }
    }

    private void SaveData()
    {
        AnchorConfig.Mode = _cboMode.SelectedIndex switch
        {
            1 => PlayerAnchorMode.ImageMarker,
            2 => PlayerAnchorMode.FixedCoordinate,
            _ => PlayerAnchorMode.ScreenCenter
        };

        if (AnchorConfig.Mode == PlayerAnchorMode.ImageMarker)
        {
            AnchorConfig.OffsetX = (int)_numMarkerOffsetX.Value;
            AnchorConfig.OffsetY = (int)_numMarkerOffsetY.Value;
        }
        else
        {
            AnchorConfig.OffsetX = (int)_numOffsetX.Value;
            AnchorConfig.OffsetY = (int)_numOffsetY.Value;
        }

        AnchorConfig.FixedX = (int)_numFixedX.Value;
        AnchorConfig.FixedY = (int)_numFixedY.Value;
        AnchorConfig.MarkerImagePath = _workingImagePath;
        AnchorConfig.MarkerImageBase64 = _workingImageBase64;
        AnchorConfig.MarkerAccuracyPercent = (double)_numMarkerAcc.Value;
        AnchorConfig.MarkerSearchRoi = _workingMarkerRoi;
    }
}
