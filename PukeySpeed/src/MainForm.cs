using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace PukeySpeed
{
    internal sealed class MainForm : Form
    {
        private const int WmHotkey = 0x0312;
        private const int HotkeyToggle = 1;
        private const int HotkeySlower = 2;
        private const int HotkeyFaster = 3;
        private const uint ModNoRepeat = 0x4000;

        private const string FontFamily = "Microsoft YaHei UI";

        private static readonly double[] SpeedChoices = { 1.0, 1.5, 2.0, 3.0, 4.0 };
        private static readonly double[] AdjustPresets = { 1.5, 2.0, 3.0, 4.0 };

        private static readonly Color BackgroundColor = Color.FromArgb(22, 17, 25);
        private static readonly Color SurfaceColor = Color.FromArgb(37, 29, 42);
        private static readonly Color SurfaceHoverColor = Color.FromArgb(51, 41, 57);
        private static readonly Color SurfacePressedColor = Color.FromArgb(31, 24, 35);
        private static readonly Color AccentColor = Color.FromArgb(235, 96, 139);
        private static readonly Color AccentHoverColor = Color.FromArgb(247, 112, 154);
        private static readonly Color AccentPressedColor = Color.FromArgb(213, 82, 124);
        private static readonly Color TextColor = Color.FromArgb(236, 228, 237);
        private static readonly Color TitleColor = Color.FromArgb(248, 220, 232);
        private static readonly Color MutedColor = Color.FromArgb(158, 146, 164);
        private static readonly Color NoteColor = Color.FromArgb(124, 113, 131);
        private static readonly Color DarkTextColor = Color.FromArgb(28, 18, 28);
        private static readonly Color GreenColor = Color.FromArgb(126, 214, 165);
        private static readonly Color AmberColor = Color.FromArgb(224, 180, 92);

        private TimingBoost _boost = new TimingBoost();
        private readonly System.Windows.Forms.Timer _timer = new System.Windows.Forms.Timer();
        private readonly List<GameProcessInfo> _targets = new List<GameProcessInfo>();
        private readonly Button[] _speedButtons = new Button[SpeedChoices.Length];
        private readonly bool[] _hotkeysRegistered = new bool[3];
        private float _scale = 1f;

        private Button _toggleButton;
        private Label _titleLabel;
        private Label _subtitleLabel;
        private Label _gameLabel;
        private Label _speedCaption;
        private Label _statusLabel;
        private Label _helpLabel;
        private Label _noteLabel;
        private Label _integrityWarning;

        private double _targetFactor = 2.0;
        private bool _enabled;
        private bool _cleaned;
        private GameProcessInfo _fallbackTarget;
        private bool _scanRunning;
        private DateTime _lastScan = DateTime.MinValue;
        private bool _elevated;
        private bool _elevatedKnown;
        private int _selfRid;

        public MainForm()
        {
            _scale = DetectScale();
            Font = new Font(FontFamily, 9.25f, FontStyle.Regular, GraphicsUnit.Point);
            AutoScaleMode = AutoScaleMode.None;
            ClientSize = new Size(Px(472), Px(374));
            BackColor = BackgroundColor;
            ForeColor = TextColor;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            MinimizeBox = true;
            StartPosition = FormStartPosition.CenterScreen;
            Text = "酒鬼女神的酒诡 · 过场加速";
            DoubleBuffered = true;
            try
            {
                System.Drawing.Icon associated = System.Drawing.Icon.ExtractAssociatedIcon(Application.ExecutablePath);
                if (associated != null)
                {
                    this.Icon = associated;
                }
            }
            catch
            {
            }

            BuildLayout();

            _timer.Interval = 500;
            _timer.Tick += OnTimerTick;

            RefreshTargets();
            UpdateHotkeyHelp();
            UpdateUi();
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            _timer.Start();
            RefreshTargets();
            UpdateUi();
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            ApplyDarkTitleBar();
            RegisterHotkeys();
            UpdateHotkeyHelp();
        }

        protected override void OnHandleDestroyed(EventArgs e)
        {
            UnregisterHotkeys();
            base.OnHandleDestroyed(e);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!_cleaned)
            {
                _cleaned = true;
                _timer.Stop();
                try
                {
                    _boost.Dispose();
                }
                catch
                {
                }
                UnregisterHotkeys();
                _enabled = false;
            }
            base.OnFormClosing(e);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WmHotkey)
            {
                int id = m.WParam.ToInt32();
                if (id == HotkeyToggle)
                {
                    ToggleAcceleration();
                }
                else if (id == HotkeySlower)
                {
                    ChangeSpeed(-1);
                }
                else if (id == HotkeyFaster)
                {
                    ChangeSpeed(1);
                }
                return;
            }
            base.WndProc(ref m);
        }

        private void BuildLayout()
        {
            TableLayoutPanel root = new TableLayoutPanel();
            root.Dock = DockStyle.Fill;
            root.BackColor = BackgroundColor;
            root.Padding = new Padding(Px(22), Px(16), Px(22), Px(14));
            root.ColumnCount = 1;
            root.RowCount = 10;
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            for (int i = 0; i < 10; i++)
            {
                if (i == 4)
                {
                    root.RowStyles.Add(new RowStyle(SizeType.Absolute, Px(36)));
                }
                else if (i == 5)
                {
                    root.RowStyles.Add(new RowStyle(SizeType.Absolute, Px(56)));
                }
                else if (i == 8)
                {
                    root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
                }
                else
                {
                    root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                }
            }

            _titleLabel = new Label();
            _titleLabel.AutoSize = true;
            _titleLabel.Text = "酒鬼女神的酒诡";
            _titleLabel.Font = new Font(FontFamily, 16F, FontStyle.Bold, GraphicsUnit.Point);
            _titleLabel.ForeColor = TitleColor;
            _titleLabel.Margin = new Padding(0);
            root.Controls.Add(_titleLabel, 0, 0);

            _subtitleLabel = new Label();
            _subtitleLabel.AutoSize = true;
            _subtitleLabel.Text = "过场动画加速 · 实时渲染演出";
            _subtitleLabel.Font = new Font(FontFamily, 9F, FontStyle.Regular, GraphicsUnit.Point);
            _subtitleLabel.ForeColor = MutedColor;
            _subtitleLabel.Margin = new Padding(0, 0, 0, Px(12));
            root.Controls.Add(_subtitleLabel, 0, 1);

            _gameLabel = new Label();
            _gameLabel.AutoSize = true;
            _gameLabel.Text = "● 游戏：未运行";
            _gameLabel.Font = new Font(FontFamily, 9.5F, FontStyle.Bold, GraphicsUnit.Point);
            _gameLabel.ForeColor = MutedColor;
            _gameLabel.Margin = new Padding(0);
            root.Controls.Add(_gameLabel, 0, 2);

            _speedCaption = new Label();
            _speedCaption.AutoSize = true;
            _speedCaption.Text = "目标速度";
            _speedCaption.Font = new Font(FontFamily, 8.5F, FontStyle.Regular, GraphicsUnit.Point);
            _speedCaption.ForeColor = MutedColor;
            _speedCaption.Margin = new Padding(0, Px(14), 0, Px(5));
            root.Controls.Add(_speedCaption, 0, 3);

            TableLayoutPanel speedGrid = new TableLayoutPanel();
            speedGrid.Dock = DockStyle.Fill;
            speedGrid.BackColor = BackgroundColor;
            speedGrid.ColumnCount = SpeedChoices.Length;
            speedGrid.RowCount = 1;
            speedGrid.Margin = new Padding(0);
            for (int i = 0; i < SpeedChoices.Length; i++)
            {
                speedGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F / SpeedChoices.Length));
            }
            speedGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

            for (int i = 0; i < SpeedChoices.Length; i++)
            {
                Button button = CreateFlatButton(SpeedText(SpeedChoices[i]), 9.5F, FontStyle.Bold);
                button.Tag = i;
                button.Dock = DockStyle.Fill;
                button.Margin = new Padding(i == 0 ? 0 : Px(3), 0, i == SpeedChoices.Length - 1 ? 0 : Px(3), 0);
                button.Click += OnSpeedClicked;
                _speedButtons[i] = button;
                speedGrid.Controls.Add(button, i, 0);
            }
            root.Controls.Add(speedGrid, 0, 4);

            _toggleButton = CreateFlatButton("开启加速  F6", 10.5F, FontStyle.Bold);
            _toggleButton.Dock = DockStyle.Fill;
            _toggleButton.Margin = new Padding(0, Px(12), 0, 0);
            _toggleButton.Click += OnToggleClicked;
            root.Controls.Add(_toggleButton, 0, 5);

            _statusLabel = new Label();
            _statusLabel.AutoSize = true;
            _statusLabel.Font = new Font(FontFamily, 9.25F, FontStyle.Bold, GraphicsUnit.Point);
            _statusLabel.ForeColor = MutedColor;
            _statusLabel.Margin = new Padding(0, Px(9), 0, 0);
            root.Controls.Add(_statusLabel, 0, 6);

            _helpLabel = new Label();
            _helpLabel.AutoSize = true;
            _helpLabel.Font = new Font(FontFamily, 8.25F, FontStyle.Regular, GraphicsUnit.Point);
            _helpLabel.ForeColor = MutedColor;
            _helpLabel.Margin = new Padding(0, Px(10), 0, 0);
            root.Controls.Add(_helpLabel, 0, 7);

            _integrityWarning = new Label();
            _integrityWarning.AutoSize = true;
            _integrityWarning.Font = new Font(FontFamily, 8.25F, FontStyle.Bold, GraphicsUnit.Point);
            _integrityWarning.ForeColor = Color.FromArgb(255, 120, 110);
            _integrityWarning.BackColor = Color.FromArgb(58, 30, 34);
            _integrityWarning.Padding = new Padding(Px(10), Px(6), Px(10), Px(6));
            _integrityWarning.Margin = new Padding(0, Px(8), 0, 0);
            _integrityWarning.Visible = false;
            _integrityWarning.Text =
                "权限不足：本工具是从其他程序内部启动的，权限低于游戏。\n" +
                "请关闭本窗口，在资源管理器里双击 PukeySpeed.exe 重新启动。";
            root.Controls.Add(_integrityWarning, 0, 8);

            _noteLabel = new Label();
            _noteLabel.AutoSize = true;
            _noteLabel.Font = new Font(FontFamily, 8F, FontStyle.Regular, GraphicsUnit.Point);
            _noteLabel.ForeColor = NoteColor;
            _noteLabel.Margin = new Padding(0, Px(10), 0, 0);
            _noteLabel.Text =
                "实时演出会加速；预渲染视频和语音保持原速。\n" +
                "关闭窗口立即恢复 1x，不会继续加速。";
            root.Controls.Add(_noteLabel, 0, 9);

            Controls.Add(root);
        }

        private static Button CreateFlatButton(string text, float fontSize, FontStyle fontStyle)
        {
            Button button = new Button();
            button.Text = text;
            button.Font = new Font(FontFamily, fontSize, fontStyle, GraphicsUnit.Point);
            button.FlatStyle = FlatStyle.Flat;
            button.FlatAppearance.BorderSize = 0;
            button.UseVisualStyleBackColor = false;
            button.Cursor = Cursors.Hand;
            button.BackColor = SurfaceColor;
            button.ForeColor = TextColor;
            button.FlatAppearance.MouseOverBackColor = SurfaceHoverColor;
            button.FlatAppearance.MouseDownBackColor = SurfacePressedColor;
            return button;
        }

        private static void ApplyButtonStyle(Button button, bool accent)
        {
            if (accent)
            {
                button.BackColor = AccentColor;
                button.ForeColor = DarkTextColor;
                button.FlatAppearance.MouseOverBackColor = AccentHoverColor;
                button.FlatAppearance.MouseDownBackColor = AccentPressedColor;
            }
            else
            {
                button.BackColor = SurfaceColor;
                button.ForeColor = TextColor;
                button.FlatAppearance.MouseOverBackColor = SurfaceHoverColor;
                button.FlatAppearance.MouseDownBackColor = SurfacePressedColor;
            }
        }

        private static string SpeedText(double value)
        {
            return value.ToString("0.##", CultureInfo.InvariantCulture) + "x";
        }

        private int Px(float value)
        {
            return (int)Math.Round(value * _scale);
        }

        private static float DetectScale()
        {
            try
            {
                uint dpi = NativeMethods.GetDpiForSystem();
                if (dpi >= 72 && dpi <= 480)
                {
                    return dpi / 96f;
                }
            }
            catch
            {
            }
            try
            {
                using (Graphics graphics = Graphics.FromHwnd(IntPtr.Zero))
                {
                    if (graphics.DpiX > 0)
                    {
                        return graphics.DpiX / 96f;
                    }
                }
            }
            catch
            {
            }
            return 1f;
        }

        private void OnToggleClicked(object sender, EventArgs e)
        {
            ToggleAcceleration();
        }

        private void OnSpeedClicked(object sender, EventArgs e)
        {
            Button button = sender as Button;
            if (button == null)
            {
                return;
            }
            int index = (int)button.Tag;
            double factor = SpeedChoices[index];

            if (factor <= 1.0000001)
            {
                if (_enabled)
                {
                    DisableAcceleration();
                }
                return;
            }

            if (_enabled)
            {
                ApplyTargetFactor(factor);
            }
            else
            {
                _targetFactor = factor;
                EnableAcceleration();
            }
        }

        private void ToggleAcceleration()
        {
            if (_enabled)
            {
                DisableAcceleration();
            }
            else
            {
                EnableAcceleration();
            }
        }

        private bool EnableAcceleration()
        {
            if (_cleaned)
            {
                return false;
            }

            if (_boost.IsAttached && !_boost.IsTargetAlive())
            {
                DropAttachedTarget();
            }

            if (!_boost.IsAttached)
            {
                RefreshTargets();
                if (_targets.Count == 0)
                {
                    UpdateUi();
                    return false;
                }
                try
                {
                    _boost.Attach(_targets[0].Pid);
                }
                catch (GameAccessDeniedException ex)
                {
                    ShowAccessDenied(ex);
                    UpdateUi();
                    return false;
                }
                catch (Exception ex)
                {
                    ShowActionError("无法连接到游戏", ex.Message);
                    UpdateUi();
                    return false;
                }
            }

            try
            {
                _boost.SetFactor(_targetFactor);
                _enabled = true;
                UpdateUi();
                return true;
            }
            catch (Exception ex)
            {
                _enabled = false;
                if (_boost.IsAttached && !_boost.IsTargetAlive())
                {
                    DropAttachedTarget();
                }
                ShowActionError("无法设置加速倍率", ex.Message);
                UpdateUi();
                return false;
            }
        }

        private void DisableAcceleration()
        {
            _enabled = false;
            if (_boost.IsAttached)
            {
                try
                {
                    if (_boost.IsTargetAlive())
                    {
                        _boost.SetFactor(1.0);
                    }
                }
                catch
                {
                    DropAttachedTarget();
                }
            }
            UpdateUi();
        }

        private void ApplyTargetFactor(double factor)
        {
            _targetFactor = factor;
            if (_enabled)
            {
                try
                {
                    _boost.SetFactor(factor);
                }
                catch
                {
                    DropAttachedTarget();
                }
            }
            UpdateUi();
        }

        private void ChangeSpeed(int delta)
        {
            int index = Array.IndexOf(AdjustPresets, _targetFactor);
            if (index < 0)
            {
                index = 1;
            }
            int next = index + delta;

            if (_enabled)
            {
                if (next < 0)
                {
                    DisableAcceleration();
                    return;
                }
                if (next >= AdjustPresets.Length)
                {
                    return;
                }
                _targetFactor = AdjustPresets[next];
                try
                {
                    _boost.SetFactor(_targetFactor);
                }
                catch
                {
                    DropAttachedTarget();
                }
                UpdateUi();
                return;
            }

            if (next < 0)
            {
                next = 0;
            }
            if (next >= AdjustPresets.Length)
            {
                next = AdjustPresets.Length - 1;
            }
            _targetFactor = AdjustPresets[next];
            UpdateUi();
        }

        private void DropAttachedTarget()
        {
            _enabled = false;
            try
            {
                _boost.Dispose();
            }
            catch
            {
            }
            // A disposed TimingBoost refuses to attach again. Replace it so the
            // tool keeps working after the game is closed and restarted.
            _boost = new TimingBoost();
        }

        private void OnTimerTick(object sender, EventArgs e)
        {
            if (_cleaned)
            {
                return;
            }
            try
            {
                if (_boost.IsAttached)
                {
                    if (!_boost.IsTargetAlive())
                    {
                        DropAttachedTarget();
                    }
                    else
                    {
                        _boost.UpdateHeartbeat();
                    }
                }
                RefreshTargets();
            }
            catch
            {
                DropAttachedTarget();
                RefreshTargets();
            }
            UpdateUi();
        }

        private void RefreshTargets()
        {
            List<GameProcessInfo> found = ProcessFinder.FindTargets(TimingBoost.GameExeName);
            _targets.Clear();
            _targets.AddRange(found);
            if (_targets.Count > 0)
            {
                _fallbackTarget = null;
                return;
            }

            // Toolhelp enumeration is filtered on some systems (anti-cheat
            // drivers). Keep using a target found by the PID scan while it
            // is alive, and rescan in the background otherwise.
            if (_fallbackTarget != null && ProcessFinder.IsTargetAlive(_fallbackTarget, TimingBoost.GameExeName))
            {
                _targets.Add(_fallbackTarget);
                return;
            }
            _fallbackTarget = null;
            if (!IsHandleCreated)
            {
                return;
            }
            if (!_scanRunning && (DateTime.UtcNow - _lastScan).TotalSeconds >= 2.0)
            {
                _scanRunning = true;
                _lastScan = DateTime.UtcNow;
                ThreadPool.QueueUserWorkItem(delegate(object state)
                {
                    List<GameProcessInfo> scanned = new List<GameProcessInfo>();
                    try
                    {
                        scanned = ProcessFinder.FindTargetsByPidScan(TimingBoost.GameExeName);
                    }
                    catch
                    {
                    }
                    try
                    {
                        BeginInvoke((MethodInvoker)delegate()
                        {
                            _scanRunning = false;
                            if (_cleaned || IsDisposed)
                            {
                                return;
                            }
                            if (scanned.Count > 0)
                            {
                                _fallbackTarget = scanned[0];
                                _targets.Clear();
                                _targets.AddRange(scanned);
                            }
                            UpdateUi();
                        });
                    }
                    catch
                    {
                        _scanRunning = false;
                    }
                });
            }
        }

        private void UpdateUi()
        {
            int attachedPid = 0;
            bool attached = false;
            try
            {
                attached = _boost.IsAttached;
                if (attached)
                {
                    attachedPid = _boost.Pid;
                }
            }
            catch
            {
            }

            if (attached)
            {
                _gameLabel.Text = "● 游戏：已连接 · PID " + attachedPid.ToString(CultureInfo.InvariantCulture);
                _gameLabel.ForeColor = GreenColor;
            }
            else if (_targets.Count > 0)
            {
                _gameLabel.Text = "● 游戏：运行中 · PID " + _targets[0].Pid.ToString(CultureInfo.InvariantCulture) +
                    (_fallbackTarget != null ? "（兼容模式，尚未连接）" : "（尚未连接）");
                _gameLabel.ForeColor = AmberColor;
            }
            else if (_scanRunning)
            {
                _gameLabel.Text = "● 游戏：正在查找（兼容模式）…";
                _gameLabel.ForeColor = MutedColor;
            }
            else
            {
                string visible = ProcessFinder.LastScannedCount > 0
                    ? "（可见进程 " + ProcessFinder.LastScannedCount.ToString(CultureInfo.InvariantCulture) + "）"
                    : "";
                _gameLabel.Text = "● 游戏：未运行 " + visible;
                _gameLabel.ForeColor = MutedColor;
            }

            if (_enabled)
            {
                _statusLabel.Text = "状态：加速中 · " + SpeedText(_targetFactor);
                _statusLabel.ForeColor = AccentColor;
                _toggleButton.Text = "停止加速  F6";
                ApplyButtonStyle(_toggleButton, true);
            }
            else
            {
                _statusLabel.Text = "状态：已停止 · 下次以 " + SpeedText(_targetFactor) + " 开启";
                _statusLabel.ForeColor = MutedColor;
                _toggleButton.Text = "开启加速  F6";
                ApplyButtonStyle(_toggleButton, false);
            }

            // Integrity check. A tool started from inside a Medium-integrity
            // program (chat app, IDE, link click) cannot open a High-integrity
            // game. Warn up front instead of failing on the first click.
            if (!_elevatedKnown)
            {
                try
                {
                    _elevated = NativeMethods.IsCurrentProcessHighIntegrity();
                    _selfRid = NativeMethods.GetCurrentIntegrityRid();
                }
                catch
                {
                    _elevated = false;
                    _selfRid = 0;
                }
                _elevatedKnown = true;
            }

            bool integrityBlocked = false;
            if (_targets.Count > 0 && !attached && !_elevated && _selfRid > 0)
            {
                int gameRid = NativeMethods.GetProcessIntegrityRid(_targets[0].Pid);
                if (gameRid > _selfRid)
                {
                    integrityBlocked = true;
                }
            }

            if (_integrityWarning != null)
            {
                _integrityWarning.Visible = integrityBlocked;
            }

            if (_elevated)
            {
                _gameLabel.Text += "  · 管理员权限";
            }
            else if (_targets.Count > 0 && !attached)
            {
                _gameLabel.Text += integrityBlocked ? "  · 权限低于游戏" : "  · 普通权限";
            }

            double actual = _enabled ? _targetFactor : 1.0;
            for (int i = 0; i < _speedButtons.Length; i++)
            {
                bool selected = Math.Abs(SpeedChoices[i] - actual) < 0.001;
                ApplyButtonStyle(_speedButtons[i], selected);
            }
        }

        private void UpdateHotkeyHelp()
        {
            if (_helpLabel == null)
            {
                return;
            }
            string missing = "";
            if (!_hotkeysRegistered[0])
            {
                missing += "F6 ";
            }
            if (!_hotkeysRegistered[1])
            {
                missing += "F7 ";
            }
            if (!_hotkeysRegistered[2])
            {
                missing += "F8 ";
            }

            string text = "F6 开启 / 停止    F7 减速    F8 加速\n";
            if (missing.Length > 0)
            {
                text += "快捷键注册失败：" + missing.Trim() + "（请使用窗口按钮）";
            }
            else
            {
                text += "游戏窗口在前台时快捷键同样有效。";
            }
            _helpLabel.Text = text;
        }

        private void RegisterHotkeys()
        {
            if (Handle == IntPtr.Zero)
            {
                return;
            }
            _hotkeysRegistered[0] = NativeMethods.RegisterHotKey(Handle, HotkeyToggle, ModNoRepeat, (uint)Keys.F6);
            _hotkeysRegistered[1] = NativeMethods.RegisterHotKey(Handle, HotkeySlower, ModNoRepeat, (uint)Keys.F7);
            _hotkeysRegistered[2] = NativeMethods.RegisterHotKey(Handle, HotkeyFaster, ModNoRepeat, (uint)Keys.F8);
        }

        private void UnregisterHotkeys()
        {
            if (Handle == IntPtr.Zero)
            {
                return;
            }
            int[] ids = { HotkeyToggle, HotkeySlower, HotkeyFaster };
            for (int i = 0; i < ids.Length; i++)
            {
                if (_hotkeysRegistered[i])
                {
                    NativeMethods.UnregisterHotKey(Handle, ids[i]);
                    _hotkeysRegistered[i] = false;
                }
            }
        }

        private void ApplyDarkTitleBar()
        {
            if (Handle == IntPtr.Zero)
            {
                return;
            }
            try
            {
                int enabled = 1;
                NativeMethods.DwmSetWindowAttribute(Handle, 20, ref enabled, sizeof(int));
                NativeMethods.DwmSetWindowAttribute(Handle, 19, ref enabled, sizeof(int));
            }
            catch
            {
            }
        }

        private void ShowActionError(string title, string message)
        {
            MessageBox.Show(
                this,
                message,
                "酒鬼女神的酒诡 · 过场加速 — " + title,
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
        }

        /// <summary>
        /// Shows an OpenProcess failure. TimingBoost has already identified
        /// whether this is an integrity-level mismatch (tool started from inside
        /// a lower-integrity program) or an active block by security software,
        /// and put the matching remedy in the message.
        /// </summary>
        private void ShowAccessDenied(GameAccessDeniedException ex)
        {
            // TimingBoost already built a message that names the exact integrity
            // levels and the right remedy for each case. Just show it.
            MessageBox.Show(this, ex.Message, "酒鬼女神的酒诡 · 过场加速 — 无法连接到游戏",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

    }
}
