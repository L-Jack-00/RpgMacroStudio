using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Threading;
using System.Windows.Forms;
using RpgMacroHarness.Data;

namespace RpgMacroHarness.UI;

/// <summary>
/// 이벤트 행동(커맨드) 설정 대화창입니다.
/// (키보드, 대기, 마우스 클릭, 변수 조작, 상태 전환)
/// </summary>
public class ActionEditDialog : Form
{
    public MacroAction ActionData { get; private set; }
    private readonly List<string> _availableStates;
    private readonly PlayerAnchorConfig? _profileAnchor;

    private CustomComboBox _cboActionType = null!;
    private Panel _pnlKey = null!;
    private Panel _pnlWait = null!;
    private Panel _pnlMouse = null!;
    private Panel _pnlVariable = null!;
    private Panel _pnlState = null!;
    private Panel _pnlTracking = null!;

    // KeyPress 컨트롤
    private CustomComboBox _cboKey = null!;
    private CustomComboBox _cboKeyMode = null!;
    private Label _lblHold = null!;
    private NumericUpDown _numHold = null!;
    private NumericUpDown _numPost = null!;
    private Label _lblKeyTip = null!;

    // Wait 컨트롤
    private NumericUpDown _numWait = null!;

    // Mouse 공통 컨트롤
    private CustomComboBox _cboMouseButton = null!;
    private CustomComboBox _cboMouseStrokeMode = null!;
    private Label _lblMouseHold = null!;
    private NumericUpDown _numMouseHold = null!;
    private Label _lblMousePost = null!;
    private NumericUpDown _numMousePost = null!;
    private CustomComboBox _cboMouseMode = null!;

    // Mouse: 좌표 모드 컨트롤
    private Panel _pnlCoordMode = null!;
    private NumericUpDown _numX = null!;
    private NumericUpDown _numY = null!;
    private Button _btnPickCoords = null!;

    // Mouse: 이미지 탐색 모드 컨트롤
    private Panel _pnlImgMode = null!;
    private TextBox _txtMouseImagePath = null!;
    private Button _btnBrowseMouseImg = null!;
    private PictureBox _picMousePreview = null!;
    private NumericUpDown _numMouseAccuracy = null!;
    private TrackBar _sliderMouseAccuracy = null!;
    private Button _btnMouseRoi = null!;
    private Label _lblMouseRoi = null!;

    // Mouse: 조건 감지 모드 컨트롤
    private Panel _pnlTriggerMode = null!;

    // Variable 컨트롤
    private TextBox _txtVarName = null!;
    private CustomComboBox _cboVarOp = null!;
    private NumericUpDown _numVarValue = null!;

    // State 전환 컨트롤
    private CustomComboBox _cboTargetState = null!;

    // MoveUntilReached (목표까지 이동) 컨트롤
    private ListBox _lstTrackingTargets = null!;
    private PictureBox _picTrackingPreview = null!;
    private CustomCheckBox _chkTrackFlip = null!;
    private CustomCheckBox _chkIgnoreBgEdges = null!;
    private CustomCheckBox _chkTargetLockOn = null!;
    private CustomCheckBox _chkVerticalBand = null!;
    private NumericUpDown _numVerticalTol = null!;
    private NumericUpDown _numTrackAcc = null!;
    private Label _lblTrackRoi = null!;
    private CustomComboBox _cboTrackPreset = null!;
    private CustomComboBox _cboTrackKeyLeft = null!;
    private CustomComboBox _cboTrackKeyRight = null!;
    private CustomComboBox _cboTrackKeyUp = null!;
    private CustomComboBox _cboTrackKeyDown = null!;
    private TrackBar _sliderStopDist = null!;
    private NumericUpDown _numStopDist = null!;
    private NumericUpDown _numTrackTimeout = null!;
    private CustomComboBox _cboUnstuckKey = null!;
    private CustomComboBox _cboReachedState = null!;
    private CustomComboBox _cboFailedState = null!;
    private CustomCheckBox _chkAbortOnFail = null!;
    private readonly List<TargetTemplateItem> _workingTemplates = new();
    private RoiConfig? _workingTrackRoi;
    private bool _syncingStopDist = false;

    public ActionEditDialog(MacroAction? existing = null, List<string>? availableStates = null, PlayerAnchorConfig? playerAnchor = null)
    {
        ActionData = existing ?? new MacroAction();
        _availableStates = availableStates ?? new List<string> { "전역 (Global)", "기본 상태", "전투 모드", "마을/정비" };
        _profileAnchor = playerAnchor;
        InitializeComponent();
        LoadActionData();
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

        Text = ko ? "이벤트 행동(커맨드) 설정" : "Action Command Settings";
        Size = new Size(560, 665);
        MinimumSize = new Size(560, 665);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MaximizeBox = false;
        MinimizeBox = false;
        Font = AppFontHelper.GetEmojiFont(9.5f);

        var lblType = new Label { Text = ko ? "행동 종류:" : "Action Type:", Left = 20, Top = 20, Width = 85 };
        _cboActionType = new CustomComboBox { Left = 110, Top = 17, Width = 415, DropDownStyle = ComboBoxStyle.DropDownList };
        _cboActionType.Items.AddRange(new object[]
        {
            ko ? "⌨️ 키보드 키 누름 (KeyPress)" : "⌨️ Keyboard Key Press (KeyPress)",
            ko ? "⏳ 시간 대기 (Wait)" : "⏳ Wait Duration (Wait)",
            ko ? "🖱️ 마우스 클릭 (MouseClick)" : "🖱️ Mouse Click (MouseClick)",
            ko ? "🔢 변수 조작 (VariableControl)" : "🔢 Variable Control (VariableControl)",
            ko ? "🔄 상태 전환 (ChangeState)" : "🔄 Change State (ChangeState)",
            ko ? "🎯 목표까지 이동 (MoveUntilReached)" : "🎯 Move Until Reached (Target Tracking)"
        });
        _cboActionType.SelectedIndexChanged += (s, e) => UpdatePanels();

        // 1. Key Panel
        _pnlKey = new Panel { Left = 20, Top = 60, Width = 485, Height = 340, Visible = false };
        var lblKey = new Label { Text = ko ? "입력할 키:" : "Key to send:", Left = 10, Top = 15, Width = 110 };
        _cboKey = new CustomComboBox { Left = 130, Top = 12, Width = 170, DropDownStyle = ComboBoxStyle.DropDownList };
        foreach (var k in Enum.GetNames(typeof(Keys))) _cboKey.Items.Add(k);

        var lblKeyMode = new Label { Text = ko ? "입력 동작 방식:" : "Key Action Mode:", Left = 10, Top = 55, Width = 110 };
        _cboKeyMode = new CustomComboBox { Left = 130, Top = 52, Width = 340, DropDownStyle = ComboBoxStyle.DropDownList };
        _cboKeyMode.Items.AddRange(new object[]
        {
            ko ? "⬇️⬆️ 키다운업 (KeyDownUp - 누르고 뗌, 기본값)" : "⬇️⬆️ Key Down-Up (Press & Release, Default)",
            ko ? "⬇️ 키다운 (KeyDown - 누름 유지, 동시 입력 시작)" : "⬇️ Key Down (Hold Pressed, Begin Simultaneous)",
            ko ? "⬆️ 키업 (KeyUp - 손 뗌, 동시 입력 해제)" : "⬆️ Key Up (Release Key, End Simultaneous)"
        });
        _cboKeyMode.SelectedIndex = 0;
        _cboKeyMode.SelectedIndexChanged += (s, e) => UpdateKeyModeUi();

        _lblHold = new Label { Text = ko ? "누름 시간(ms):" : "Hold duration (ms):", Left = 10, Top = 95, Width = 120 };
        _numHold = new NumericUpDown { Left = 130, Top = 93, Width = 90, Minimum = 10, Maximum = 5000, Value = 35 };

        var lblPost = new Label { Text = ko ? "입력 후 지연(ms):" : "Post delay (ms):", Left = 10, Top = 135, Width = 120 };
        _numPost = new NumericUpDown { Left = 130, Top = 133, Width = 90, Minimum = 0, Maximum = 10000, Value = 80 };

        _lblKeyTip = new Label
        {
            Text = ko
                ? "💡 동시 입력(조합키) 팁:\n1. 조합할 키(예: Shift)를 [키다운]으로 누른 상태로 유지하고\n2. 함께 입력할 키(예: 1번)를 [키다운업]으로 실행한 뒤\n3. 마지막에 조합할 키를 [키업]으로 떼면 완벽히 동시 입력됩니다."
                : "💡 Simultaneous / Combo Key Tip:\n1. Set combo key (e.g. Shift) to [Key Down] (hold pressed)\n2. Set target key (e.g. 1) to [Key Down-Up] (execute)\n3. Finally set combo key to [Key Up] to release.",
            Left = 10,
            Top = 180,
            Width = 460,
            Height = 80,
            ForeColor = Color.FromArgb(120, 140, 160)
        };

        _pnlKey.Controls.AddRange(new Control[] { lblKey, _cboKey, lblKeyMode, _cboKeyMode, _lblHold, _numHold, lblPost, _numPost, _lblKeyTip });

        // 2. Wait Panel
        _pnlWait = new Panel { Left = 20, Top = 60, Width = 485, Height = 340, Visible = false };
        var lblWait = new Label { Text = ko ? "대기 시간 (밀리초):" : "Wait duration (ms):", Left = 10, Top = 20, Width = 140 };
        _numWait = new NumericUpDown { Left = 160, Top = 18, Width = 120, Minimum = 10, Maximum = 3600000, Value = 500 };
        var lblWaitHint = new Label { Text = ko ? "※ 1000밀리초 = 1초" : "※ 1000ms = 1 second", Left = 160, Top = 55, Width = 250, ForeColor = Color.DarkGray };
        _pnlWait.Controls.AddRange(new Control[] { lblWait, _numWait, lblWaitHint });

        // 3. Mouse Panel
        _pnlMouse = new Panel { Left = 20, Top = 60, Width = 485, Height = 360, Visible = false };

        var lblMouseBtn = new Label { Text = ko ? "마우스 버튼:" : "Button:", Left = 10, Top = 11, Width = 75 };
        _cboMouseButton = new CustomComboBox { Left = 90, Top = 8, Width = 140, DropDownStyle = ComboBoxStyle.DropDownList };
        _cboMouseButton.Items.AddRange(new object[]
        {
            ko ? "Left (좌클릭)" : "Left Click",
            ko ? "Right (우클릭)" : "Right Click",
            ko ? "Middle (휠클릭)" : "Middle (Wheel Click)",
            ko ? "XButton1 (측면 1)" : "XButton 1 (Side 1)",
            ko ? "XButton2 (측면 2)" : "XButton 2 (Side 2)"
        });

        var lblMouseStroke = new Label { Text = ko ? "동작 방식:" : "Action:", Left = 240, Top = 11, Width = 65 };
        _cboMouseStrokeMode = new CustomComboBox { Left = 310, Top = 8, Width = 160, DropDownStyle = ComboBoxStyle.DropDownList };
        _cboMouseStrokeMode.Items.AddRange(new object[]
        {
            ko ? "⬇️⬆️ 다운업 (누르고 뗌)" : "⬇️⬆️ Down-Up (Click)",
            ko ? "⬇️ 마우스다운 (누름 유지)" : "⬇️ Mouse Down (Hold)",
            ko ? "⬆️ 마우스업 (손 뗌)" : "⬆️ Mouse Up (Release)"
        });
        _cboMouseStrokeMode.SelectedIndex = 0;
        _cboMouseStrokeMode.SelectedIndexChanged += (s, e) => UpdateMouseStrokeModeUi();

        _lblMouseHold = new Label { Text = ko ? "누름 시간(ms):" : "Hold (ms):", Left = 10, Top = 46, Width = 95 };
        _numMouseHold = new NumericUpDown { Left = 110, Top = 43, Width = 80, Minimum = 10, Maximum = 5000, Value = 35 };

        _lblMousePost = new Label { Text = ko ? "클릭 후 지연(ms):" : "Post delay (ms):", Left = 210, Top = 46, Width = 105 };
        _numMousePost = new NumericUpDown { Left = 320, Top = 43, Width = 80, Minimum = 0, Maximum = 10000, Value = 50 };

        var lblMode = new Label { Text = ko ? "클릭 위치 방식:" : "Target Mode:", Left = 10, Top = 80, Width = 95 };
        _cboMouseMode = new CustomComboBox { Left = 110, Top = 77, Width = 360, DropDownStyle = ComboBoxStyle.DropDownList };
        _cboMouseMode.Items.AddRange(new object[]
        {
            ko ? "🎯 특정 좌표 (X, Y) 클릭" : "🎯 Click Specific Coordinates (X, Y)",
            ko ? "🖼️ 화면에서 이미지 찾아 중심 클릭" : "🖼️ Search Image on Screen & Click Center",
            ko ? "⚡ 발동 조건에서 감지된 위치 클릭" : "⚡ Click Trigger-detected Position"
        });
        _cboMouseMode.SelectedIndexChanged += (s, e) => UpdateMouseSubPanels();

        // 3-A. 좌표 모드
        _pnlCoordMode = new Panel { Left = 10, Top = 115, Width = 465, Height = 220, Visible = false };
        var lblX = new Label { Text = ko ? "X 좌표:" : "X Coord:", Left = 10, Top = 15, Width = 60 };
        _numX = new NumericUpDown { Left = 75, Top = 12, Width = 90, Maximum = 10000 };
        var lblY = new Label { Text = ko ? "Y 좌표:" : "Y Coord:", Left = 180, Top = 15, Width = 60 };
        _numY = new NumericUpDown { Left = 245, Top = 12, Width = 90, Maximum = 10000 };

        _btnPickCoords = new Button
        {
            Text = ko ? "🎯 화면 클릭하여 좌표 지정 (스포이드)" : "🎯 Click on Screen to Pick Coordinates",
            Left = 10,
            Top = 55,
            Width = 325,
            Height = 35,
            BackColor = Color.FromArgb(46, 204, 113),
            ForeColor = Color.White,
            Font = new Font(Font, FontStyle.Bold)
        };
        _btnPickCoords.Click += (s, e) => PickCoordinates();

        var lblCoordHint = new Label
        {
            Text = ko ? "💡 '화면 클릭하여 좌표 지정'을 누르고 원하는 위치를 클릭하면 X, Y가 자동 입력됩니다." : "💡 Click button and left-click anywhere on screen to auto-fill (X, Y).",
            Left = 10,
            Top = 100,
            Width = 445,
            Height = 40,
            ForeColor = Color.DarkSlateGray
        };
        _pnlCoordMode.Controls.AddRange(new Control[] { lblX, _numX, lblY, _numY, _btnPickCoords, lblCoordHint });

        // 3-B. 이미지 탐색 모드
        _pnlImgMode = new Panel { Left = 10, Top = 115, Width = 465, Height = 220, Visible = false };
        _btnBrowseMouseImg = new Button { Text = ko ? "이미지 선택..." : "Browse...", Left = 0, Top = 5, Width = 105, Height = 30 };
        _btnBrowseMouseImg.Click += (s, e) => SelectImageForAction();

        _picMousePreview = new PictureBox
        {
            Left = _pnlImgMode.Width - 95,
            Top = 5,
            Width = 90,
            Height = 60,
            BorderStyle = BorderStyle.FixedSingle,
            SizeMode = PictureBoxSizeMode.Zoom
        };

        _txtMouseImagePath = new TextBox { Left = 115, Top = 9, Width = _picMousePreview.Left - 125, ReadOnly = true };

        var lblAccTitle = new Label { Text = ko ? "정확도:" : "Accuracy:", Left = 0, Top = 50, AutoSize = true };
        _numMouseAccuracy = new NumericUpDown { Left = 75, Top = 47, Width = 60, Minimum = 0, Maximum = 100, DecimalPlaces = 1, Value = 85 };
        var lblPct = new Label { Text = "%", Left = 140, Top = 50, Width = 20, Font = new Font(Font, FontStyle.Bold) };
        _sliderMouseAccuracy = new TrackBar { Left = 165, Top = 43, Width = 180, Minimum = 0, Maximum = 100, Value = 85, TickFrequency = 10 };
        _sliderMouseAccuracy.Scroll += (s, e) => { _numMouseAccuracy.Value = _sliderMouseAccuracy.Value; };
        _numMouseAccuracy.ValueChanged += (s, e) => { _sliderMouseAccuracy.Value = Math.Clamp((int)_numMouseAccuracy.Value, 0, 100); };

        _btnMouseRoi = new Button { Text = ko ? "🎯 탐색 영역(ROI) 지정" : "🎯 Select Region (ROI)", Left = 0, Top = 95, Width = 200, Height = 30 };
        _btnMouseRoi.Click += (s, e) => SelectRoiForAction();
        _lblMouseRoi = new Label { Text = ko ? "ROI: 전체 화면" : "ROI: Full Screen", Left = 210, Top = 102, Width = 240, AutoEllipsis = true, ForeColor = Color.DarkSlateGray };

        _pnlImgMode.Controls.AddRange(new Control[] { _btnBrowseMouseImg, _txtMouseImagePath, _picMousePreview, lblAccTitle, _numMouseAccuracy, lblPct, _sliderMouseAccuracy, _btnMouseRoi, _lblMouseRoi });

        // 3-C. 조건 감지 모드
        _pnlTriggerMode = new Panel { Left = 10, Top = 115, Width = 465, Height = 220, Visible = false };
        var lblTrigHint = new Label
        {
            Text = ko 
                ? "💡 이 이벤트의 '발동 조건'에서 이미지가 감지되었을 때 해당 감지된 이미지의 중심 좌표를 자동으로 클릭합니다." 
                : "💡 Clicks the center location of the image detected by this event's trigger condition.",
            Left = 10,
            Top = 20,
            Width = 445,
            Height = 50,
            ForeColor = Color.DarkSlateGray
        };
        _pnlTriggerMode.Controls.Add(lblTrigHint);
        _pnlMouse.Controls.AddRange(new Control[] { lblMouseBtn, _cboMouseButton, lblMouseStroke, _cboMouseStrokeMode, _lblMouseHold, _numMouseHold, _lblMousePost, _numMousePost, lblMode, _cboMouseMode, _pnlCoordMode, _pnlImgMode, _pnlTriggerMode });

        // 4. Variable Panel
        _pnlVariable = new Panel { Left = 20, Top = 60, Width = 485, Height = 340, Visible = false };
        var lblVarName = new Label { Text = ko ? "변수 이름:" : "Variable:", Left = 10, Top = 15, Width = 90 };
        _txtVarName = new TextBox { Text = "변수1", Left = 110, Top = 12, Width = 160 };

        var lblVarOp = new Label { Text = ko ? "조작 연산:" : "Operation:", Left = 10, Top = 55, Width = 90 };
        _cboVarOp = new CustomComboBox { Left = 110, Top = 52, Width = 160, DropDownStyle = ComboBoxStyle.DropDownList };
        _cboVarOp.Items.AddRange(new object[]
        {
            ko ? "대입 (=)" : "Set (=)",
            ko ? "더하기 (+=)" : "Add (+=)",
            ko ? "빼기 (-=)" : "Subtract (-=)"
        });
        _cboVarOp.SelectedIndex = 0;

        var lblVarVal = new Label { Text = ko ? "연산 값:" : "Value:", Left = 10, Top = 95, Width = 90 };
        _numVarValue = new NumericUpDown { Left = 110, Top = 92, Width = 120, Minimum = -999999, Maximum = 999999, DecimalPlaces = 2, Value = 1 };

        var lblVarHint = new Label
        {
            Text = ko 
                ? "💡 변수에 숫자를 대입하거나 가감할 수 있습니다. (ON/OFF 스위치 용도로 1 또는 0 대입 가능)"
                : "💡 Assign or calculate values on variables. (Use 1 or 0 for switch toggles)",
            Left = 10,
            Top = 135,
            Width = 450,
            Height = 45,
            ForeColor = Color.DarkSlateGray
        };
        _pnlVariable.Controls.AddRange(new Control[] { lblVarName, _txtVarName, lblVarOp, _cboVarOp, lblVarVal, _numVarValue, lblVarHint });

        // 5. State Panel
        _pnlState = new Panel { Left = 20, Top = 60, Width = 485, Height = 340, Visible = false };
        var lblTState = new Label { Text = ko ? "전환할 상태:" : "Target State:", Left = 10, Top = 20, Width = 100 };
        _cboTargetState = new CustomComboBox { Left = 120, Top = 17, Width = 200, DropDownStyle = ComboBoxStyle.DropDownList };
        foreach (var st in _availableStates)
        {
            if (!MacroEventProfile.IsGlobalState(st)) _cboTargetState.Items.Add(st);
        }
        if (_cboTargetState.Items.Count > 0) _cboTargetState.SelectedIndex = 0;

        var lblStateHint = new Label
        {
            Text = ko 
                ? "💡 이 행동이 실행되면 매크로의 현재 활성 상태(State)가 즉시 전환됩니다."
                : "💡 Transitions current active state immediately when executed.",
            Left = 10,
            Top = 60,
            Width = 450,
            Height = 45,
            ForeColor = Color.DarkSlateGray
        };
        _pnlState.Controls.AddRange(new Control[] { lblTState, _cboTargetState, lblStateHint });

        // 6. MoveUntilReached (목표까지 이동) Panel
        _pnlTracking = new Panel { Left = 20, Top = 56, Width = 510, Height = 515, Visible = false };

        var lblTrkTarget = new Label { Text = ko ? "1. 목표 이미지 (다중 등록 가능):" : "1. Target Images (Multi):", Left = 4, Top = 4, Width = 240 };
        var btnTrkCapture = new Button
        {
            Text = ko ? "✂️ 화면 캡처" : "✂️ Capture",
            Left = 4,
            Top = 26,
            Width = 115,
            Height = 28,
            BackColor = Color.FromArgb(46, 204, 113),
            ForeColor = Color.White,
            Font = new Font(Font, FontStyle.Bold)
        };
        btnTrkCapture.Click += (s, e) => CaptureTrackingTargetFromScreen();

        var btnTrkAddFile = new Button
        {
            Text = ko ? "📁 파일 추가" : "📁 Add File",
            Left = 124,
            Top = 26,
            Width = 110,
            Height = 28
        };
        btnTrkAddFile.Click += (s, e) => AddTrackingTargetFromFile();

        var btnTrkRemove = new Button
        {
            Text = ko ? "🗑️ 삭제" : "🗑️ Delete",
            Left = 240,
            Top = 26,
            Width = 82,
            Height = 28
        };
        btnTrkRemove.Click += (s, e) => RemoveSelectedTrackingTarget();

        _lstTrackingTargets = new ListBox
        {
            Left = 4,
            Top = 58,
            Width = 390,
            Height = 56,
            IntegralHeight = false
        };
        _lstTrackingTargets.SelectedIndexChanged += (s, e) => UpdateTrackingThumbnail();

        _picTrackingPreview = new PictureBox
        {
            Left = 402,
            Top = 26,
            Width = 100,
            Height = 88,
            BorderStyle = BorderStyle.FixedSingle,
            SizeMode = PictureBoxSizeMode.Zoom
        };

        _chkTrackFlip = new CustomCheckBox
        {
            Text = ko ? "좌우 반전 포함" : "Include Flipped",
            Left = 4,
            Top = 122,
            AutoSize = true,
            Checked = true
        };
        var lblTrkAcc = new Label { Text = ko ? "정확도(%):" : "Acc(%):", Left = 148, Top = 124, Width = 72 };
        _numTrackAcc = new NumericUpDown { Left = 222, Top = 121, Width = 62, Minimum = 40, Maximum = 100, DecimalPlaces = 1, Value = 82 };

        var btnTrkRoi = new Button { Text = ko ? "🎯 탐색 영역" : "🎯 Search ROI", Left = 294, Top = 119, Width = 115, Height = 27 };
        btnTrkRoi.Click += (s, e) => SelectTrackingRoi();

        _lblTrackRoi = new Label { Text = ko ? "전체 화면" : "Full Screen", Left = 414, Top = 124, Width = 92, AutoEllipsis = true, ForeColor = Color.Gray };

        // 1-B. 정밀 인식 및 오탐/떨림/층간 필터 옵션
        _chkIgnoreBgEdges = new CustomCheckBox
        {
            Text = ko ? "배경 노이즈 완화 (중심부 집중)" : "Reduce Background Noise (Inner-Core)",
            Left = 4,
            Top = 152,
            AutoSize = true,
            Checked = true
        };
        _chkTargetLockOn = new CustomCheckBox
        {
            Text = ko ? "타겟 고정 (복수 몬스터 떨림 방지)" : "Target Lock-On (No Oscillation)",
            Left = 235,
            Top = 152,
            AutoSize = true,
            Checked = true
        };

        _chkVerticalBand = new CustomCheckBox
        {
            Text = ko ? "같은 층(Y축)만 추적" : "Same-Platform (Y-Band) Only",
            Left = 4,
            Top = 180,
            AutoSize = true,
            Checked = true
        };
        _chkVerticalBand.CheckedChanged += (s, e) => UpdateTrackingPresetUi();

        var lblVertTol = new Label { Text = ko ? "허용 높이(px):" : "Y-Tolerance(px):", Left = 195, Top = 182, Width = 100 };
        _numVerticalTol = new NumericUpDown { Left = 298, Top = 179, Width = 68, Minimum = 10, Maximum = 600, Value = 100 };

        // 2. 이동 방식 및 키 매핑
        var lblPreset = new Label { Text = ko ? "2. 이동 방식:" : "2. Move Mode:", Left = 4, Top = 216, Width = 95 };
        _cboTrackPreset = new CustomComboBox { Left = 102, Top = 213, Width = 245, DropDownStyle = ComboBoxStyle.DropDownList };
        _cboTrackPreset.Items.AddRange(new object[]
        {
            ko ? "2D 횡스크롤 (좌/우 이동)" : "2D Side-Scroller (Left/Right)",
            ko ? "4방향 이동 (상/하/좌/우)" : "4-Way Directional (U/D/L/R)",
            ko ? "8방향 이동 (대각선 포함)" : "8-Way Diagonal Movement",
            ko ? "마우스 클릭 이동 (목표 방향)" : "Mouse Click Movement"
        });
        _cboTrackPreset.SelectedIndexChanged += (s, e) => UpdateTrackingPresetUi();

        var btnSetArrows = new Button { Text = ko ? "방향키" : "Arrows", Left = 355, Top = 212, Width = 70, Height = 26 };
        btnSetArrows.Click += (s, e) => ApplyMoveKeyQuickPreset(useWasd: false);
        var btnSetWasd = new Button { Text = "WASD", Left = 430, Top = 212, Width = 72, Height = 26 };
        btnSetWasd.Click += (s, e) => ApplyMoveKeyQuickPreset(useWasd: true);

        var lblKL = new Label { Text = "←", Left = 4, Top = 249, Width = 22 };
        _cboTrackKeyLeft = CreateMoveKeyCombo(28, 246, 96);
        var lblKR = new Label { Text = "→", Left = 132, Top = 249, Width = 22 };
        _cboTrackKeyRight = CreateMoveKeyCombo(156, 246, 96);
        var lblKU = new Label { Text = "↑", Left = 260, Top = 249, Width = 22 };
        _cboTrackKeyUp = CreateMoveKeyCombo(284, 246, 96);
        var lblKD = new Label { Text = "↓", Left = 388, Top = 249, Width = 22 };
        _cboTrackKeyDown = CreateMoveKeyCombo(412, 246, 90);

        // 3. 도달 사거리 + 미리보기 + 기준점 설정
        var lblDist = new Label { Text = ko ? "3. 도달 사거리(px):" : "3. Stop Range(px):", Left = 4, Top = 286, Width = 122 };
        _sliderStopDist = new TrackBar { Left = 128, Top = 280, Width = 190, Minimum = 10, Maximum = 600, Value = 80, TickFrequency = 60 };
        _numStopDist = new NumericUpDown { Left = 324, Top = 283, Width = 66, Minimum = 10, Maximum = 600, Value = 80 };
        _sliderStopDist.Scroll += (s, e) =>
        {
            if (_syncingStopDist) return;
            _syncingStopDist = true;
            _numStopDist.Value = _sliderStopDist.Value;
            _syncingStopDist = false;
        };
        _numStopDist.ValueChanged += (s, e) =>
        {
            if (_syncingStopDist) return;
            _syncingStopDist = true;
            _sliderStopDist.Value = Math.Clamp((int)_numStopDist.Value, 10, 600);
            _syncingStopDist = false;
        };

        var btnPreviewRange = new Button
        {
            Text = ko ? "👁️ 미리보기" : "👁️ Preview",
            Left = 396,
            Top = 280,
            Width = 106,
            Height = 30,
            BackColor = Color.FromArgb(41, 128, 185),
            ForeColor = Color.White,
            Font = new Font(Font, FontStyle.Bold)
        };
        btnPreviewRange.Click += (s, e) => OpenTrackingPreview();

        // 4. 안전망 (타임아웃, 끼임 점프 키, 기준점)
        var lblTimeout = new Label { Text = ko ? "최대 추적(ms):" : "Timeout(ms):", Left = 4, Top = 326, Width = 105 };
        _numTrackTimeout = new NumericUpDown { Left = 112, Top = 323, Width = 78, Minimum = 300, Maximum = 60000, Increment = 500, Value = 3000 };

        var lblUnstuck = new Label { Text = ko ? "끼임 점프키:" : "Unstuck Key:", Left = 200, Top = 326, Width = 88 };
        _cboUnstuckKey = new CustomComboBox { Left = 290, Top = 323, Width = 92, DropDownStyle = ComboBoxStyle.DropDownList };
        _cboUnstuckKey.Items.AddRange(new object[] { "None", "Space", "Menu", "C", "V", "Alt", "Up", "W", "ShiftKey" });
        _cboUnstuckKey.SelectedItem = "Space";

        var btnAnchorSetup = new Button
        {
            Text = ko ? "🧭 기준점" : "🧭 Anchor",
            Left = 396,
            Top = 321,
            Width = 106,
            Height = 28
        };
        btnAnchorSetup.Click += (s, e) => OpenPlayerAnchorSettings();

        // 5. 도달 / 실패 분기 설정
        var lblReached = new Label { Text = ko ? "도달 시 상태 전환:" : "On Reached State:", Left = 4, Top = 366, Width = 128 };
        _cboReachedState = new CustomComboBox { Left = 136, Top = 363, Width = 366, DropDownStyle = ComboBoxStyle.DropDownList };

        var lblFailed = new Label { Text = ko ? "실패 시 상태 전환:" : "On Failed State:", Left = 4, Top = 402, Width = 128 };
        _cboFailedState = new CustomComboBox { Left = 136, Top = 399, Width = 366, DropDownStyle = ComboBoxStyle.DropDownList };

        PopulateBranchStateCombo(_cboReachedState, ko ? "(전환 없음 · 다음 행동 계속 실행)" : "(None · Continue Next Action)");
        PopulateBranchStateCombo(_cboFailedState, ko ? "(전환 없음 · 현재 상태 유지)" : "(None · Stay in Current State)");

        _chkAbortOnFail = new CustomCheckBox
        {
            Text = ko ? "실패(유실/타임아웃) 시 이 이벤트의 남은 행동(공격 등) 중단" : "Abort remaining actions (e.g. attack) if target is lost or timed out",
            Left = 4,
            Top = 438,
            AutoSize = true,
            Checked = true
        };

        var lblTrackTip = new Label
        {
            Text = ko
                ? "💡 사거리 이내에 도달하면 이동 키를 즉시 해제하고 다음 행동(공격 등)을 실행합니다."
                : "💡 Automatically releases held keys upon arrival and proceeds to next actions.",
            Left = 4,
            Top = 470,
            Width = 498,
            Height = 32,
            ForeColor = Color.Gray
        };

        _pnlTracking.Controls.AddRange(new Control[]
        {
            lblTrkTarget, btnTrkCapture, btnTrkAddFile, btnTrkRemove, _lstTrackingTargets, _picTrackingPreview,
            _chkTrackFlip, lblTrkAcc, _numTrackAcc, btnTrkRoi, _lblTrackRoi,
            _chkIgnoreBgEdges, _chkTargetLockOn, _chkVerticalBand, lblVertTol, _numVerticalTol,
            lblPreset, _cboTrackPreset, btnSetArrows, btnSetWasd,
            lblKL, _cboTrackKeyLeft, lblKR, _cboTrackKeyRight, lblKU, _cboTrackKeyUp, lblKD, _cboTrackKeyDown,
            lblDist, _sliderStopDist, _numStopDist, btnPreviewRange,
            lblTimeout, _numTrackTimeout, lblUnstuck, _cboUnstuckKey, btnAnchorSetup,
            lblReached, _cboReachedState, lblFailed, _cboFailedState, _chkAbortOnFail, lblTrackTip
        });

        // 하단 확인 / 취소 버튼
        var btnOk = new Button
        {
            Text = ko ? "확인" : "OK",
            DialogResult = DialogResult.OK,
            Left = 330,
            Top = 580,
            Width = 95,
            Height = 35,
            BackColor = Color.FromArgb(52, 152, 219),
            ForeColor = Color.White,
            Font = new Font(Font, FontStyle.Bold)
        };
        btnOk.Click += (s, e) => SaveActionData();

        var btnCancel = new Button
        {
            Text = ko ? "취소" : "Cancel",
            DialogResult = DialogResult.Cancel,
            Left = 435,
            Top = 580,
            Width = 90,
            Height = 35
        };

        Controls.AddRange(new Control[]
        {
            lblType, _cboActionType,
            _pnlKey, _pnlWait, _pnlMouse, _pnlVariable, _pnlState, _pnlTracking,
            btnOk, btnCancel
        });

        AcceptButton = btnOk;
        CancelButton = btnCancel;

        AppThemeHelper.ApplyTheme(this, AppSettings.Current.IsDarkMode);
    }

    private CustomComboBox CreateMoveKeyCombo(int left, int top, int width)
    {
        var cbo = new CustomComboBox { Left = left, Top = top, Width = width, DropDownStyle = ComboBoxStyle.DropDownList };
        string[] commonKeys = { "Left", "Right", "Up", "Down", "A", "D", "W", "S", "J", "L", "I", "K", "NumPad4", "NumPad6", "NumPad8", "NumPad2" };
        foreach (var k in commonKeys) cbo.Items.Add(k);
        foreach (var k in Enum.GetNames(typeof(Keys)))
        {
            if (!cbo.Items.Contains(k)) cbo.Items.Add(k);
        }
        return cbo;
    }

    private void PopulateBranchStateCombo(CustomComboBox cbo, string noneLabel)
    {
        cbo.Items.Clear();
        cbo.Items.Add(noneLabel);
        foreach (var st in _availableStates)
        {
            if (!MacroEventProfile.IsGlobalState(st)) cbo.Items.Add(st);
        }
        cbo.SelectedIndex = 0;
    }

    private void UpdatePanels()
    {
        _pnlKey.Visible = _cboActionType.SelectedIndex == 0;
        _pnlWait.Visible = _cboActionType.SelectedIndex == 1;
        _pnlMouse.Visible = _cboActionType.SelectedIndex == 2;
        _pnlVariable.Visible = _cboActionType.SelectedIndex == 3;
        _pnlState.Visible = _cboActionType.SelectedIndex == 4;
        _pnlTracking.Visible = _cboActionType.SelectedIndex == 5;
    }

    private void UpdateTrackingPresetUi()
    {
        int idx = _cboTrackPreset.SelectedIndex;
        bool useKeyboard = idx != 3;
        bool useVertical = idx == 1 || idx == 2;
        bool isSideScroller = idx == 0;
        _cboTrackKeyLeft.Enabled = useKeyboard;
        _cboTrackKeyRight.Enabled = useKeyboard;
        _cboTrackKeyUp.Enabled = useKeyboard && useVertical;
        _cboTrackKeyDown.Enabled = useKeyboard && useVertical;
        _chkVerticalBand.Enabled = isSideScroller;
        _numVerticalTol.Enabled = isSideScroller && _chkVerticalBand.Checked;
    }

    private void ApplyMoveKeyQuickPreset(bool useWasd)
    {
        _cboTrackKeyLeft.SelectedItem = useWasd ? "A" : "Left";
        _cboTrackKeyRight.SelectedItem = useWasd ? "D" : "Right";
        _cboTrackKeyUp.SelectedItem = useWasd ? "W" : "Up";
        _cboTrackKeyDown.SelectedItem = useWasd ? "S" : "Down";
    }

    private void CaptureTrackingTargetFromScreen()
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
                string base64 = Convert.ToBase64String(ms.ToArray());
                int idx = _workingTemplates.Count + 1;
                string label = Localization.IsKorean
                    ? $"캡처 목표 #{idx} ({r.Width}x{r.Height})"
                    : $"Captured Target #{idx} ({r.Width}x{r.Height})";

                _workingTemplates.Add(new TargetTemplateItem { Name = label, ImageBase64 = base64 });
                RefreshTrackingTargetList(_workingTemplates.Count - 1);
            }
        }
        finally
        {
            Show();
            Activate();
        }
    }

    private void AddTrackingTargetFromFile()
    {
        using var dlg = new OpenFileDialog
        {
            Filter = "Image Files (*.png;*.jpg;*.bmp)|*.png;*.jpg;*.bmp|All Files (*.*)|*.*",
            Multiselect = true
        };
        if (dlg.ShowDialog(this) == DialogResult.OK)
        {
            foreach (var file in dlg.FileNames)
            {
                string? base64 = null;
                try { base64 = Convert.ToBase64String(File.ReadAllBytes(file)); } catch { }
                _workingTemplates.Add(new TargetTemplateItem
                {
                    Name = Path.GetFileName(file),
                    ImagePath = file,
                    ImageBase64 = base64
                });
            }
            RefreshTrackingTargetList(_workingTemplates.Count - 1);
        }
    }

    private void RemoveSelectedTrackingTarget()
    {
        int idx = _lstTrackingTargets.SelectedIndex;
        if (idx < 0 || idx >= _workingTemplates.Count) return;
        _workingTemplates.RemoveAt(idx);
        RefreshTrackingTargetList(Math.Min(idx, _workingTemplates.Count - 1));
    }

    private void RefreshTrackingTargetList(int selectIdx)
    {
        _lstTrackingTargets.Items.Clear();
        for (int i = 0; i < _workingTemplates.Count; i++)
        {
            _lstTrackingTargets.Items.Add($"{i + 1}. {_workingTemplates[i].Name}");
        }
        if (selectIdx >= 0 && selectIdx < _lstTrackingTargets.Items.Count)
        {
            _lstTrackingTargets.SelectedIndex = selectIdx;
        }
        UpdateTrackingThumbnail();
    }

    private void UpdateTrackingThumbnail()
    {
        int idx = _lstTrackingTargets.SelectedIndex;
        _picTrackingPreview.Image?.Dispose();
        _picTrackingPreview.Image = null;
        if (idx < 0 || idx >= _workingTemplates.Count) return;

        var item = _workingTemplates[idx];
        try
        {
            if (!string.IsNullOrEmpty(item.ImageBase64))
            {
                using var ms = new MemoryStream(Convert.FromBase64String(item.ImageBase64));
                using var img = Image.FromStream(ms);
                _picTrackingPreview.Image = new Bitmap(img);
            }
            else if (!string.IsNullOrEmpty(item.ImagePath) && File.Exists(item.ImagePath))
            {
                using var img = Image.FromFile(item.ImagePath);
                _picTrackingPreview.Image = new Bitmap(img);
            }
        }
        catch { }
    }

    private void SelectTrackingRoi()
    {
        Hide();
        Thread.Sleep(250);
        try
        {
            using var roiForm = new RoiSelectorForm();
            if (roiForm.ShowDialog() == DialogResult.OK)
            {
                var r = roiForm.SelectedRoi;
                _workingTrackRoi = new RoiConfig { X = r.X, Y = r.Y, Width = r.Width, Height = r.Height };
                _lblTrackRoi.Text = $"{r.Width}x{r.Height}";
            }
        }
        finally
        {
            Show();
            Activate();
        }
    }

    private TargetTrackingConfig BuildWorkingTrackingConfig()
    {
        return new TargetTrackingConfig
        {
            TargetTemplates = _workingTemplates.Select(t => new TargetTemplateItem
            {
                Name = t.Name,
                ImagePath = t.ImagePath,
                ImageBase64 = t.ImageBase64
            }).ToList(),
            AllowFlipHorizontal = _chkTrackFlip.Checked,
            IgnoreBackgroundEdges = _chkIgnoreBgEdges.Checked,
            EnableTargetLockOn = _chkTargetLockOn.Checked,
            RestrictVerticalBand = _chkVerticalBand.Checked,
            VerticalTolerancePx = (int)_numVerticalTol.Value,
            AccuracyPercent = (double)_numTrackAcc.Value,
            SearchRoi = _workingTrackRoi,
            MovementPreset = (TrackingMovementPreset)Math.Clamp(_cboTrackPreset.SelectedIndex, 0, 3),
            KeyLeft = _cboTrackKeyLeft.SelectedItem?.ToString() ?? "Left",
            KeyRight = _cboTrackKeyRight.SelectedItem?.ToString() ?? "Right",
            KeyUp = _cboTrackKeyUp.SelectedItem?.ToString() ?? "Up",
            KeyDown = _cboTrackKeyDown.SelectedItem?.ToString() ?? "Down",
            StopDistancePx = (int)_numStopDist.Value,
            MaxDurationMs = (int)_numTrackTimeout.Value,
            UnstuckKey = _cboUnstuckKey.SelectedItem?.ToString() ?? "Space",
            OnReachedState = _cboReachedState.SelectedIndex > 0 ? _cboReachedState.SelectedItem?.ToString() : null,
            OnFailedState = _cboFailedState.SelectedIndex > 0 ? _cboFailedState.SelectedItem?.ToString() : null,
            AbortEventOnFailed = _chkAbortOnFail.Checked
        };
    }

    private void OpenTrackingPreview()
    {
        var cfg = BuildWorkingTrackingConfig();
        var anchor = _profileAnchor ?? new PlayerAnchorConfig();
        Hide();
        Thread.Sleep(250);
        try
        {
            using var preview = new TrackingPreviewDialog(cfg, anchor);
            if (preview.ShowDialog() == DialogResult.OK)
            {
                _numStopDist.Value = Math.Clamp(preview.AdjustedStopDistancePx, 10, 600);
                _numVerticalTol.Value = Math.Clamp(preview.AdjustedVerticalTolerancePx, 10, 600);
            }
        }
        finally
        {
            Show();
            Activate();
        }
    }

    private void OpenPlayerAnchorSettings()
    {
        using var dlg = new PlayerAnchorDialog(_profileAnchor);
        if (dlg.ShowDialog(this) == DialogResult.OK && _profileAnchor != null)
        {
            _profileAnchor.Mode = dlg.AnchorConfig.Mode;
            _profileAnchor.OffsetX = dlg.AnchorConfig.OffsetX;
            _profileAnchor.OffsetY = dlg.AnchorConfig.OffsetY;
            _profileAnchor.FixedX = dlg.AnchorConfig.FixedX;
            _profileAnchor.FixedY = dlg.AnchorConfig.FixedY;
            _profileAnchor.MarkerImagePath = dlg.AnchorConfig.MarkerImagePath;
            _profileAnchor.MarkerImageBase64 = dlg.AnchorConfig.MarkerImageBase64;
            _profileAnchor.MarkerAccuracyPercent = dlg.AnchorConfig.MarkerAccuracyPercent;
            _profileAnchor.MarkerSearchRoi = dlg.AnchorConfig.MarkerSearchRoi;
        }
    }

    private void UpdateMouseSubPanels()
    {
        _pnlCoordMode.Visible = _cboMouseMode.SelectedIndex == 0;
        _pnlImgMode.Visible = _cboMouseMode.SelectedIndex == 1;
        _pnlTriggerMode.Visible = _cboMouseMode.SelectedIndex == 2;
    }

    private void PickCoordinates()
    {
        WindowState = FormWindowState.Minimized;
        Thread.Sleep(300);

        using var picker = new CoordinatePickerForm();
        if (picker.ShowDialog() == DialogResult.OK)
        {
            _numX.Value = picker.SelectedPoint.X;
            _numY.Value = picker.SelectedPoint.Y;
        }

        WindowState = FormWindowState.Normal;
    }

    private void SelectImageForAction()
    {
        using var dlg = new OpenFileDialog
        {
            Filter = Localization.IsKorean 
                ? "이미지 파일 (*.png;*.jpg;*.bmp)|*.png;*.jpg;*.bmp|모든 파일 (*.*)|*.*"
                : "Image Files (*.png;*.jpg;*.bmp)|*.png;*.jpg;*.bmp|All Files (*.*)|*.*",
            Title = Localization.IsKorean ? "클릭할 대상 이미지 선택" : "Select Target Image to Click"
        };

        if (dlg.ShowDialog() == DialogResult.OK)
        {
            _txtMouseImagePath.Text = dlg.FileName;
            ActionData.TargetImagePath = dlg.FileName;

            try
            {
                byte[] rawBytes = File.ReadAllBytes(dlg.FileName);
                ActionData.TargetImageBase64 = Convert.ToBase64String(rawBytes);

                using var ms = new MemoryStream(rawBytes);
                _picMousePreview.Image = Image.FromStream(ms);
            }
            catch { }
        }
    }

    private void SelectRoiForAction()
    {
        WindowState = FormWindowState.Minimized;
        Thread.Sleep(300);

        using var roiForm = new RoiSelectorForm();
        if (roiForm.ShowDialog() == DialogResult.OK)
        {
            var r = roiForm.SelectedRoi;
            ActionData.TargetImageRoi = new RoiConfig { X = r.X, Y = r.Y, Width = r.Width, Height = r.Height };
            _lblMouseRoi.Text = $"ROI: [{r.X}, {r.Y}, {r.Width}x{r.Height}]";
        }

        WindowState = FormWindowState.Normal;
    }

    private void UpdateKeyModeUi()
    {
        bool isDownUp = _cboKeyMode.SelectedIndex == 0;
        _numHold.Enabled = isDownUp;
        _lblHold.ForeColor = isDownUp ? (AppSettings.Current.IsDarkMode ? Color.White : Color.Black) : Color.Gray;
    }

    private void UpdateMouseStrokeModeUi()
    {
        bool isDownUp = _cboMouseStrokeMode.SelectedIndex == 0;
        _numMouseHold.Enabled = isDownUp;
        _lblMouseHold.ForeColor = isDownUp ? (AppSettings.Current.IsDarkMode ? Color.White : Color.Black) : Color.Gray;
    }

    private void LoadActionData()
    {
        _cboActionType.SelectedIndex = ActionData.Type switch
        {
            ActionType.Wait => 1,
            ActionType.MouseClick => 2,
            ActionType.VariableControl => 3,
            ActionType.ChangeState => 4,
            ActionType.MoveUntilReached => 5,
            _ => 0
        };

        // Key
        _cboKey.SelectedItem = ActionData.Key;
        if (_cboKey.SelectedIndex < 0) _cboKey.SelectedItem = "D1";
        _cboKeyMode.SelectedIndex = (int)ActionData.KeyMode;
        if (_cboKeyMode.SelectedIndex < 0) _cboKeyMode.SelectedIndex = 0;
        _numHold.Value = Math.Clamp(ActionData.HoldTimeMs, 10, 5000);
        _numPost.Value = Math.Clamp(ActionData.PostDelayMs, 0, 10000);
        UpdateKeyModeUi();

        // Wait
        _numWait.Value = Math.Clamp(ActionData.WaitDurationMs, 10, 3600000);

        // Mouse
        _cboMouseButton.SelectedIndex = ActionData.MouseButton switch
        {
            MouseButtonType.Right => 1,
            MouseButtonType.Middle => 2,
            MouseButtonType.XButton1 => 3,
            MouseButtonType.XButton2 => 4,
            _ => 0
        };
        _cboMouseStrokeMode.SelectedIndex = (int)ActionData.MouseMode;
        if (_cboMouseStrokeMode.SelectedIndex < 0) _cboMouseStrokeMode.SelectedIndex = 0;
        _numMouseHold.Value = Math.Clamp(ActionData.HoldTimeMs > 0 ? ActionData.HoldTimeMs : 35, 10, 5000);
        _numMousePost.Value = Math.Clamp(ActionData.PostDelayMs, 0, 10000);
        UpdateMouseStrokeModeUi();

        if (ActionData.TargetMode == MouseTargetMode.TargetImage || !string.IsNullOrEmpty(ActionData.TargetImagePath) || !string.IsNullOrEmpty(ActionData.TargetImageBase64))
            _cboMouseMode.SelectedIndex = 1;
        else if (ActionData.TargetMode == MouseTargetMode.TriggerDetected || ActionData.ClickDetectedLocation)
            _cboMouseMode.SelectedIndex = 2;
        else
            _cboMouseMode.SelectedIndex = 0;

        _numX.Value = Math.Clamp(ActionData.CustomX, 0, 10000);
        _numY.Value = Math.Clamp(ActionData.CustomY, 0, 10000);
        _txtMouseImagePath.Text = ActionData.TargetImagePath ?? "";
        decimal acc = (decimal)Math.Clamp(ActionData.TargetImageAccuracyPercent, 0.0, 100.0);
        _numMouseAccuracy.Value = acc;
        _sliderMouseAccuracy.Value = (int)acc;

        // Variable
        _txtVarName.Text = ActionData.VariableName ?? "변수1";
        _cboVarOp.SelectedIndex = (int)ActionData.VariableOp;
        _numVarValue.Value = (decimal)ActionData.VariableValue;

        // State
        if (_cboTargetState.Items.Contains(ActionData.TargetState))
            _cboTargetState.SelectedItem = ActionData.TargetState;

        // MoveUntilReached
        var trk = ActionData.TrackingConfig ?? new TargetTrackingConfig();
        _workingTemplates.Clear();
        if (trk.TargetTemplates != null)
        {
            foreach (var t in trk.TargetTemplates)
            {
                _workingTemplates.Add(new TargetTemplateItem { Name = t.Name, ImagePath = t.ImagePath, ImageBase64 = t.ImageBase64 });
            }
        }
        RefreshTrackingTargetList(_workingTemplates.Count > 0 ? 0 : -1);
        _chkTrackFlip.Checked = trk.AllowFlipHorizontal;
        _chkIgnoreBgEdges.Checked = trk.IgnoreBackgroundEdges;
        _chkTargetLockOn.Checked = trk.EnableTargetLockOn;
        _chkVerticalBand.Checked = trk.RestrictVerticalBand;
        _numVerticalTol.Value = Math.Clamp(trk.VerticalTolerancePx, 10, 600);
        _numTrackAcc.Value = (decimal)Math.Clamp(trk.AccuracyPercent, 40.0, 100.0);
        _workingTrackRoi = trk.SearchRoi;
        _lblTrackRoi.Text = trk.SearchRoi != null
            ? $"{trk.SearchRoi.Width}x{trk.SearchRoi.Height}"
            : (Localization.IsKorean ? "전체 화면" : "Full Screen");

        _cboTrackPreset.SelectedIndex = Math.Clamp((int)trk.MovementPreset, 0, 3);
        _cboTrackKeyLeft.SelectedItem = trk.KeyLeft ?? "Left";
        _cboTrackKeyRight.SelectedItem = trk.KeyRight ?? "Right";
        _cboTrackKeyUp.SelectedItem = trk.KeyUp ?? "Up";
        _cboTrackKeyDown.SelectedItem = trk.KeyDown ?? "Down";
        if (_cboTrackKeyLeft.SelectedIndex < 0) _cboTrackKeyLeft.SelectedItem = "Left";
        if (_cboTrackKeyRight.SelectedIndex < 0) _cboTrackKeyRight.SelectedItem = "Right";
        if (_cboTrackKeyUp.SelectedIndex < 0) _cboTrackKeyUp.SelectedItem = "Up";
        if (_cboTrackKeyDown.SelectedIndex < 0) _cboTrackKeyDown.SelectedItem = "Down";

        _numStopDist.Value = Math.Clamp(trk.StopDistancePx, 10, 600);
        _sliderStopDist.Value = (int)_numStopDist.Value;
        _numTrackTimeout.Value = Math.Clamp(trk.MaxDurationMs, 300, 60000);
        _cboUnstuckKey.SelectedItem = string.IsNullOrWhiteSpace(trk.UnstuckKey) ? "None" : trk.UnstuckKey;
        if (_cboUnstuckKey.SelectedIndex < 0) _cboUnstuckKey.SelectedItem = "Space";

        if (!string.IsNullOrWhiteSpace(trk.OnReachedState) && _cboReachedState.Items.Contains(trk.OnReachedState))
            _cboReachedState.SelectedItem = trk.OnReachedState;
        else
            _cboReachedState.SelectedIndex = 0;

        if (!string.IsNullOrWhiteSpace(trk.OnFailedState) && _cboFailedState.Items.Contains(trk.OnFailedState))
            _cboFailedState.SelectedItem = trk.OnFailedState;
        else
            _cboFailedState.SelectedIndex = 0;

        _chkAbortOnFail.Checked = trk.AbortEventOnFailed;
        UpdateTrackingPresetUi();

        UpdatePanels();
        UpdateMouseSubPanels();
    }

    private void SaveActionData()
    {
        bool ko = Localization.IsKorean;

        ActionData.Type = _cboActionType.SelectedIndex switch
        {
            1 => ActionType.Wait,
            2 => ActionType.MouseClick,
            3 => ActionType.VariableControl,
            4 => ActionType.ChangeState,
            5 => ActionType.MoveUntilReached,
            _ => ActionType.KeyPress
        };

        switch (ActionData.Type)
        {
            case ActionType.KeyPress:
                ActionData.Key = _cboKey.SelectedItem?.ToString() ?? "D1";
                ActionData.KeyMode = _cboKeyMode.SelectedIndex switch
                {
                    1 => KeyStrokeMode.KeyDown,
                    2 => KeyStrokeMode.KeyUp,
                    _ => KeyStrokeMode.KeyDownUp
                };
                ActionData.HoldTimeMs = (int)_numHold.Value;
                ActionData.PostDelayMs = (int)_numPost.Value;
                ActionData.Description = ActionData.KeyMode switch
                {
                    KeyStrokeMode.KeyDown => ko
                        ? $"⬇️ 키다운: [{ActionData.Key}] (누름 유지, 딜레이 {ActionData.PostDelayMs}ms)"
                        : $"⬇️ Key Down: [{ActionData.Key}] (Hold Pressed, Delay {ActionData.PostDelayMs}ms)",
                    KeyStrokeMode.KeyUp => ko
                        ? $"⬆️ 키업: [{ActionData.Key}] (손 뗌, 딜레이 {ActionData.PostDelayMs}ms)"
                        : $"⬆️ Key Up: [{ActionData.Key}] (Release, Delay {ActionData.PostDelayMs}ms)",
                    _ => ko
                        ? $"⌨️ 키 입력: [{ActionData.Key}] (누름 {ActionData.HoldTimeMs}ms, 딜레이 {ActionData.PostDelayMs}ms)"
                        : $"⌨️ Key Press: [{ActionData.Key}] (Hold {ActionData.HoldTimeMs}ms, Delay {ActionData.PostDelayMs}ms)"
                };
                break;

            case ActionType.Wait:
                ActionData.WaitDurationMs = (int)_numWait.Value;
                ActionData.Description = ko
                    ? $"⏳ 대기: {ActionData.WaitDurationMs}ms ({(double)ActionData.WaitDurationMs / 1000:0.##}초)"
                    : $"⏳ Wait: {ActionData.WaitDurationMs}ms ({(double)ActionData.WaitDurationMs / 1000:0.##}s)";
                break;
            case ActionType.MouseClick:
                ActionData.MouseButton = _cboMouseButton.SelectedIndex switch
                {
                    1 => MouseButtonType.Right,
                    2 => MouseButtonType.Middle,
                    3 => MouseButtonType.XButton1,
                    4 => MouseButtonType.XButton2,
                    _ => MouseButtonType.Left
                };
                ActionData.MouseMode = _cboMouseStrokeMode.SelectedIndex switch
                {
                    1 => MouseStrokeMode.MouseDown,
                    2 => MouseStrokeMode.MouseUp,
                    _ => MouseStrokeMode.MouseDownUp
                };
                ActionData.HoldTimeMs = (int)_numMouseHold.Value;
                ActionData.PostDelayMs = (int)_numMousePost.Value;

                string mouseStrokeLabelKo = ActionData.MouseMode switch
                {
                    MouseStrokeMode.MouseDown => "⬇️ 마우스다운",
                    MouseStrokeMode.MouseUp => "⬆️ 마우스업",
                    _ => "🖱️ 마우스 클릭"
                };
                string mouseStrokeLabelEn = ActionData.MouseMode switch
                {
                    MouseStrokeMode.MouseDown => "⬇️ Mouse Down",
                    MouseStrokeMode.MouseUp => "⬆️ Mouse Up",
                    _ => "🖱️ Mouse Click"
                };
                string strokeDetails = ActionData.MouseMode == MouseStrokeMode.MouseDownUp
                    ? $"(누름 {ActionData.HoldTimeMs}ms, 딜레이 {ActionData.PostDelayMs}ms)"
                    : $"(딜레이 {ActionData.PostDelayMs}ms)";
                string strokeDetailsEn = ActionData.MouseMode == MouseStrokeMode.MouseDownUp
                    ? $"(Hold {ActionData.HoldTimeMs}ms, Delay {ActionData.PostDelayMs}ms)"
                    : $"(Delay {ActionData.PostDelayMs}ms)";

                if (_cboMouseMode.SelectedIndex == 0)
                {
                    ActionData.TargetMode = MouseTargetMode.Coordinates;
                    ActionData.ClickDetectedLocation = false;
                    ActionData.CustomX = (int)_numX.Value;
                    ActionData.CustomY = (int)_numY.Value;
                    ActionData.Description = ko
                        ? $"{mouseStrokeLabelKo} (좌표): [{ActionData.CustomX}, {ActionData.CustomY}] ({ActionData.MouseButton}) {strokeDetails}"
                        : $"{mouseStrokeLabelEn} (Coords): [{ActionData.CustomX}, {ActionData.CustomY}] ({ActionData.MouseButton}) {strokeDetailsEn}";
                }
                else if (_cboMouseMode.SelectedIndex == 1)
                {
                    ActionData.TargetMode = MouseTargetMode.TargetImage;
                    ActionData.ClickDetectedLocation = false;
                    ActionData.TargetImagePath = _txtMouseImagePath.Text;
                    ActionData.TargetImageAccuracyPercent = (double)_numMouseAccuracy.Value;
                    string imgName = Path.GetFileName(ActionData.TargetImagePath);
                    if (string.IsNullOrEmpty(imgName)) imgName = ko ? "내장 이미지" : "Embedded Image";

                    ActionData.Description = ko
                        ? $"{mouseStrokeLabelKo} (이미지 탐색): [{imgName}] ({ActionData.MouseButton}, 정확도 {ActionData.TargetImageAccuracyPercent}%) {strokeDetails}"
                        : $"{mouseStrokeLabelEn} (Image Match): [{imgName}] ({ActionData.MouseButton}, Acc {ActionData.TargetImageAccuracyPercent}%) {strokeDetailsEn}";
                }
                else
                {
                    ActionData.TargetMode = MouseTargetMode.TriggerDetected;
                    ActionData.ClickDetectedLocation = true;
                    ActionData.Description = ko
                        ? $"{mouseStrokeLabelKo} (조건 감지 위치): [감지 위치 중심] ({ActionData.MouseButton}) {strokeDetails}"
                        : $"{mouseStrokeLabelEn} (Detected): [Trigger Location] ({ActionData.MouseButton}) {strokeDetailsEn}";
                }
                break;

            case ActionType.VariableControl:
                ActionData.VariableName = string.IsNullOrWhiteSpace(_txtVarName.Text) ? "변수1" : _txtVarName.Text.Trim();
                ActionData.VariableOp = (VariableOperator)_cboVarOp.SelectedIndex;
                ActionData.VariableValue = (double)_numVarValue.Value;
                string opSymbol = ActionData.VariableOp switch
                {
                    VariableOperator.Add => "+=",
                    VariableOperator.Subtract => "-=",
                    _ => "="
                };
                ActionData.Description = $"🔢 변수 조작: [{ActionData.VariableName}] {opSymbol} {ActionData.VariableValue}";
                break;

            case ActionType.ChangeState:
                ActionData.TargetState = _cboTargetState.SelectedItem?.ToString() ?? "기본 상태";
                ActionData.Description = $"🔄 상태 전환 ➔ [{ActionData.TargetState}]";
                break;

            case ActionType.MoveUntilReached:
                ActionData.TrackingConfig = BuildWorkingTrackingConfig();
                string presetTag = ActionData.TrackingConfig.MovementPreset switch
                {
                    TrackingMovementPreset.TopDown4Way => ko ? "4방향" : "4-Way",
                    TrackingMovementPreset.TopDown8Way => ko ? "8방향" : "8-Way",
                    TrackingMovementPreset.MouseMove => ko ? "마우스" : "Mouse",
                    _ => ko ? "2D좌우" : "2D-LR"
                };
                int tplCount = ActionData.TrackingConfig.TargetTemplates.Count;
                ActionData.Description = ko
                    ? $"🎯 목표까지 이동 ({presetTag}, 사거리 {ActionData.TrackingConfig.StopDistancePx}px, 이미지 {tplCount}개)"
                    : $"🎯 Move To Target ({presetTag}, Range {ActionData.TrackingConfig.StopDistancePx}px, {tplCount} img)";
                break;
        }
    }
}
