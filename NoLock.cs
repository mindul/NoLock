using System;
using System.Diagnostics;
using System.Drawing;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("NoLock")]
[assembly: AssemblyProduct("NoLock")]
[assembly: AssemblyVersion("1.0.0.0")]

namespace NoLock
{
    internal static class Program
    {
        internal const string AutoStartArg = "--autostart";

        // 두 번째로 실행하면 이 메시지로 기존 창을 불러낸다.
        internal static readonly int ShowMessage = (int)Native.RegisterWindowMessage("NoLock.ShowWindow");

        [STAThread]
        private static void Main(string[] args)
        {
            bool isFirst;
            using (var mutex = new Mutex(true, @"Local\NoLock.SingleInstance", out isFirst))
            {
                bool autoStarted = Array.IndexOf(args, AutoStartArg) >= 0;
                if (!isFirst)
                {
                    if (!autoStarted)
                        Native.PostMessage(Native.HWND_BROADCAST, (uint)ShowMessage, IntPtr.Zero, IntPtr.Zero);
                    return;
                }

                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new MainForm(autoStarted));
                GC.KeepAlive(mutex);
            }
        }
    }

    internal sealed class MainForm : Form
    {
        private readonly Label statusLabel = new Label();
        private readonly Label countdownLabel = new Label();
        private readonly Label lastSignalLabel = new Label();
        private readonly NumericUpDown intervalInput = new NumericUpDown();
        private readonly CheckBox autoStartCheck = new CheckBox();
        private readonly Button toggleButton = new Button();
        private readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();

        // 마지막 신호 이후 경과 시간. 신호가 실패해도 매초 다시 보내지 않게 한다.
        private readonly Stopwatch sinceSignal = new Stopwatch();
        private bool running;

        public MainForm(bool startMinimized)
        {
            BuildLayout();

            // 간격은 저장하지 않는다. 실행할 때마다 기본값(9분)으로 시작한다.
            intervalInput.Value = Settings.DefaultInterval;
            intervalInput.ValueChanged += delegate { UpdateState(); };

            TrySave(Settings.RefreshAutoStartPath);
            autoStartCheck.Checked = Settings.IsAutoStartEnabled();
            // Click은 사용자가 바꿀 때만 발생하므로, 실패 후 값을 되돌려도 다시 호출되지 않는다.
            autoStartCheck.Click += delegate
            {
                TrySave(delegate { Settings.SetAutoStart(autoStartCheck.Checked); });
                autoStartCheck.Checked = Settings.IsAutoStartEnabled();
            };

            toggleButton.Click += delegate { SetRunning(!running); };

            timer.Interval = 1000;
            timer.Tick += delegate { UpdateState(); };

            if (startMinimized)
                WindowState = FormWindowState.Minimized;

            SetRunning(true);
        }

        private void BuildLayout()
        {
            SuspendLayout();

            Text = "NoLock - 화면 잠금 방지";
            Font = new Font("맑은 고딕", 10F);
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(320, 290);
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("NoLock.ico"))
                Icon = new Icon(stream);

            statusLabel.SetBounds(20, 16, 280, 26);
            statusLabel.TextAlign = ContentAlignment.MiddleCenter;
            statusLabel.Font = new Font("맑은 고딕", 11F, FontStyle.Bold);

            countdownLabel.SetBounds(20, 44, 280, 56);
            countdownLabel.TextAlign = ContentAlignment.MiddleCenter;
            countdownLabel.Font = new Font("맑은 고딕", 26F, FontStyle.Bold);

            lastSignalLabel.SetBounds(20, 102, 280, 24);
            lastSignalLabel.TextAlign = ContentAlignment.MiddleCenter;
            lastSignalLabel.ForeColor = SystemColors.GrayText;
            lastSignalLabel.Text = "마지막 신호: 없음";

            var intervalLabel = new Label();
            intervalLabel.SetBounds(20, 142, 160, 26);
            intervalLabel.Text = "신호 간격(분)";
            intervalLabel.TextAlign = ContentAlignment.MiddleLeft;

            intervalInput.SetBounds(220, 142, 80, 26);
            intervalInput.Minimum = Settings.MinInterval;
            intervalInput.Maximum = Settings.MaxInterval;
            intervalInput.TextAlign = HorizontalAlignment.Right;

            autoStartCheck.SetBounds(20, 178, 280, 28);
            autoStartCheck.Text = "Windows 로그인 시 자동 시작";

            toggleButton.SetBounds(20, 224, 280, 46);

            Controls.AddRange(new Control[]
            {
                statusLabel, countdownLabel, lastSignalLabel,
                intervalLabel, intervalInput, autoStartCheck, toggleButton
            });

            ResumeLayout(false);
            PerformLayout();
        }

        private void SetRunning(bool value)
        {
            running = value;
            timer.Enabled = value;
            sinceSignal.Reset();

            statusLabel.Text = value ? "작동 중" : "중지됨";
            statusLabel.ForeColor = value ? Color.SeaGreen : Color.Firebrick;
            toggleButton.Text = value ? "중지" : "시작";
            UpdateState();
        }

        private void UpdateState()
        {
            if (!running)
            {
                countdownLabel.Text = "--:--";
                return;
            }

            TimeSpan interval = TimeSpan.FromMinutes((double)intervalInput.Value);
            TimeSpan remaining = GetRemaining(interval);

            if (remaining <= TimeSpan.Zero)
            {
                bool ok = KeepAwake.SendSignal();
                sinceSignal.Restart();
                lastSignalLabel.Text = string.Format("마지막 신호: {0:HH:mm:ss} ({1})",
                    DateTime.Now, ok ? "성공" : "실패");
                remaining = GetRemaining(interval);
            }

            int seconds = Math.Max(0, (int)Math.Ceiling(remaining.TotalSeconds));
            countdownLabel.Text = string.Format("{0:00}:{1:00}", seconds / 60, seconds % 60);
        }

        // 고정 주기가 아니라 마지막 입력을 기준으로 센다. 그래서 PC를 쓰는 동안에는 신호를 보내지 않고,
        // 손을 뗀 뒤에는 항상 설정한 간격 안에 신호를 보낸다.
        private TimeSpan GetRemaining(TimeSpan interval)
        {
            TimeSpan elapsed = KeepAwake.GetIdleTime();
            if (sinceSignal.IsRunning && sinceSignal.Elapsed < elapsed)
                elapsed = sinceSignal.Elapsed;
            return interval - elapsed;
        }

        private void TrySave(Action action)
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "설정을 저장하지 못했습니다.\n\n" + ex.Message, "NoLock",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == Program.ShowMessage)
            {
                if (WindowState == FormWindowState.Minimized)
                    WindowState = FormWindowState.Normal;
                Activate();
                return;
            }
            base.WndProc(ref m);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                timer.Dispose();
            base.Dispose(disposing);
        }
    }

    public static class KeepAwake
    {
        public static TimeSpan GetIdleTime()
        {
            var info = new Native.LASTINPUTINFO();
            info.cbSize = (uint)Marshal.SizeOf(typeof(Native.LASTINPUTINFO));
            if (!Native.GetLastInputInfo(ref info))
                return TimeSpan.MaxValue;

            // TickCount는 약 49.7일마다 0으로 돌아가므로 unchecked로 차이를 구한다.
            int idle = unchecked(Environment.TickCount - (int)info.dwTime);
            return TimeSpan.FromMilliseconds(Math.Max(0, idle));
        }

        // 전원 타이머와 입력 유휴 타이머를 모두 초기화한다.
        // 입력 유휴 타이머가 실제로 초기화됐으면 true를 반환한다.
        public static bool SendSignal()
        {
            // ES_CONTINUOUS 없이 호출하므로 타이머를 한 번만 초기화하고, 설정은 남기지 않는다.
            Native.SetThreadExecutionState(Native.ES_SYSTEM_REQUIRED | Native.ES_DISPLAY_REQUIRED);

            // 화면 보호기는 위 API로 막을 수 없어서 입력도 보낸다. 이동량이 0이라 커서는 움직이지 않는다.
            var move = new Native.INPUT();
            move.type = Native.INPUT_MOUSE;
            move.u.mi.dwFlags = Native.MOUSEEVENTF_MOVE;
            if (SendAndVerify(move))
                return true;

            // 이동량 0인 입력이 반영되지 않으면 거의 쓰이지 않는 F15 키를 대신 보낸다.
            var down = new Native.INPUT();
            down.type = Native.INPUT_KEYBOARD;
            down.u.ki.wVk = Native.VK_F15;
            var up = down;
            up.u.ki.dwFlags = Native.KEYEVENTF_KEYUP;
            return SendAndVerify(down, up);
        }

        private static bool SendAndVerify(params Native.INPUT[] inputs)
        {
            uint sent = Native.SendInput((uint)inputs.Length, inputs, Marshal.SizeOf(typeof(Native.INPUT)));
            if (sent != inputs.Length)
                return false;
            Thread.Sleep(50);
            return GetIdleTime() < TimeSpan.FromSeconds(1);
        }
    }

    internal static class Settings
    {
        internal const int MinInterval = 1;
        internal const int MaxInterval = 60;
        internal const int DefaultInterval = 9;

        private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string RunValue = "NoLock";

        private static string AutoStartCommand
        {
            get { return "\"" + Application.ExecutablePath + "\" " + Program.AutoStartArg; }
        }

        internal static bool IsAutoStartEnabled()
        {
            using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunKey))
                return key != null && key.GetValue(RunValue) != null;
        }

        internal static void SetAutoStart(bool enabled)
        {
            using (RegistryKey key = Registry.CurrentUser.CreateSubKey(RunKey))
            {
                if (enabled)
                    key.SetValue(RunValue, AutoStartCommand);
                else
                    key.DeleteValue(RunValue, false);
            }
        }

        // 자동 시작을 켠 뒤 exe를 옮겼다면, 새 위치에서 실행할 때 등록된 경로를 고친다.
        internal static void RefreshAutoStartPath()
        {
            if (IsAutoStartEnabled())
                SetAutoStart(true);
        }
    }

    internal static class Native
    {
        internal const uint ES_SYSTEM_REQUIRED = 0x00000001;
        internal const uint ES_DISPLAY_REQUIRED = 0x00000002;
        internal const uint INPUT_MOUSE = 0;
        internal const uint INPUT_KEYBOARD = 1;
        internal const uint MOUSEEVENTF_MOVE = 0x0001;
        internal const uint KEYEVENTF_KEYUP = 0x0002;
        internal const ushort VK_F15 = 0x7E;
        internal static readonly IntPtr HWND_BROADCAST = new IntPtr(0xFFFF);

        [StructLayout(LayoutKind.Sequential)]
        internal struct LASTINPUTINFO
        {
            public uint cbSize;
            public uint dwTime;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct MOUSEINPUT
        {
            public int dx;
            public int dy;
            public uint mouseData;
            public uint dwFlags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct KEYBDINPUT
        {
            public ushort wVk;
            public ushort wScan;
            public uint dwFlags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Explicit)]
        internal struct InputUnion
        {
            [FieldOffset(0)] public MOUSEINPUT mi;
            [FieldOffset(0)] public KEYBDINPUT ki;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct INPUT
        {
            public uint type;
            public InputUnion u;
        }

        [DllImport("kernel32.dll")]
        internal static extern uint SetThreadExecutionState(uint esFlags);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool GetLastInputInfo(ref LASTINPUTINFO info);

        [DllImport("user32.dll", SetLastError = true)]
        internal static extern uint SendInput(uint count, INPUT[] inputs, int size);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        internal static extern uint RegisterWindowMessage(string name);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
    }
}
