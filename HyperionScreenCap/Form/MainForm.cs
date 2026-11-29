using HyperionScreenCap.Config;
using HyperionScreenCap.Helper;
using HyperionScreenCap.Model;
using log4net;
using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace HyperionScreenCap
{
    public partial class MainForm : Form
    {
        #region Variables

        private static readonly int WM_QUERYENDSESSION = 0x11;
        private const int WM_POWERBROADCAST = 0x0218;
        private const int PBT_POWERSETTINGCHANGE = 0x8013;
        private const int DEVICE_NOTIFY_WINDOW_HANDLE = 0x0;
        private static Guid GUID_CONSOLE_DISPLAY_STATE = new Guid("6FE69556-704A-47A0-8F24-C28D936FDA47");
        private static readonly ILog LOG = LogManager.GetLogger(typeof(MainForm));

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool ShutdownBlockReasonCreate(IntPtr hWnd, [MarshalAs(UnmanagedType.LPWStr)] string reason);
        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool ShutdownBlockReasonDestroy(IntPtr hWnd);
        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr RegisterPowerSettingNotification(IntPtr hRecipient, ref Guid powerSettingGuid, int flags);
        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool UnregisterPowerSettingNotification(IntPtr handle);

        [StructLayout(LayoutKind.Sequential, Pack = 4)]
        private struct POWERBROADCAST_SETTING
        {
            public Guid PowerSetting;
            public uint DataLength;
            public uint Data;
        }

        private IntPtr _displayStateNotification = IntPtr.Zero;

        private ApiServer _apiServer;
        private NotifyIcon _trayIcon;
        private NotificationUtils _notificationUtils;

        private Thread _uiThread;
        private bool _initLock = false;
        private volatile bool _captureSuspended = false;
        private volatile bool _captureToggleInProgress = false;
        public bool CaptureEnabled { get; private set; } = false;

        private List<HyperionTask> _hyperionTasks = new List<HyperionTask>();

        #endregion Variables

        public enum CaptureCommand
        {
            ON,
            OFF
        }

        public MainForm()
        {
            LOG.Info("Instantiating MainForm");
            InitializeComponent();
            _uiThread = Thread.CurrentThread;
            SettingsManager.LoadSetttings();

            if ( SettingsManager.CheckUpdateOnStartup )
            {
                UpdateChecker.StartUpdateCheck(true);
            }

            _trayIcon = new NotifyIcon { Text = AppConstants.TrayIcon.TOOLTIP_CAPTURE_DISABLED };
            _trayIcon.DoubleClick += TrayIcon_DoubleClick;
            _trayIcon.Icon = Resources.Hyperion_disabled;
            _notificationUtils = new NotificationUtils(_trayIcon);
            // Add menu to tray icon and show it.
            ContextMenuStrip trayMenuIcons = new ContextMenuStrip();
            trayMenuIcons.ImageScalingSize = SystemInformation.SmallIconSize;
            trayMenuIcons.Items.Add(AppConstants.TrayIcon.MENU_TXT_START_CAPTURE, Resources.enable_capture.ToBitmap(), TrayIcon_OnCaptureToggleClick);
            trayMenuIcons.Items.Add(AppConstants.TrayIcon.MENU_TXT_SETUP, Resources.gear.ToBitmap(), TrayIcon_OnSetupClick);
            trayMenuIcons.Items.Add("-");
            trayMenuIcons.Items.Add(AppConstants.TrayIcon.MENU_TXT_DONATE, Resources.donate.ToBitmap(), TrayIcon_OnDonateClick);
            trayMenuIcons.Items.Add("-");
            trayMenuIcons.Items.Add(AppConstants.TrayIcon.MENU_TXT_EXIT, Resources.cross.ToBitmap(), TrayIcon_OnExitClick);
            _trayIcon.ContextMenuStrip = trayMenuIcons;
            _trayIcon.Visible = true;

            LOG.Info("MainForm Instantiated");
        }
        private void MainForm_Shown(object sender, EventArgs e)
        {
            LOG.Info("MainForm Shown");
            // TODO change the following condition
            if ( SettingsManager.HyperionTaskConfigurations.Count == 0
                || SettingsManager.HyperionTaskConfigurations.Count == 1 && SettingsManager.HyperionTaskConfigurations[0].HyperionServers[0].Host.Equals("0.0.0.0") )
            {
                LOG.Info("Saved settings not available. Prompting to configure app.");
                MessageBox.Show("No configuration found, please setup in the next window.");
                ShowSetupFrom();
            }
            else
            {
                Init();
            }

            // Register various event handlers
            SystemEvents.PowerModeChanged += PowerModeChanged;
            SystemEvents.SessionSwitch += SessionSwitched;
            SystemEvents.DisplaySettingsChanged += DisplaySettingsChanged;
        }

        public void Init(bool reInit = false, bool forceOn = false)
        {
            LOG.Info($"Initialization requested with parameters reInit={reInit}, forceOn={forceOn}");
            if ( _initLock )
            {
                LOG.Info("Initialization already in progress. Ignoring request.");
                return;
            }
            _initLock = true;
            LOG.Info("Initialization lock set");

            // Stop current capture first on reinit
            if ( reInit )
            {
                ToggleCapture(CaptureCommand.OFF, false, false);
            }

            if ( SettingsManager.CaptureOnStartup || forceOn )
            {
                ToggleCapture(CaptureCommand.ON);
            }

            _apiServer?.StopServer(); // Always stop current server before starting again
            if ( SettingsManager.ApiEnabled )
            {
                _apiServer = new ApiServer(this);
                _apiServer.StartServer("+", SettingsManager.ApiPort.ToString());
            }

            _initLock = false;
            LOG.Info("Initialization lock unset");
        }

        private void TrayIcon_DoubleClick(object sender, EventArgs e)
        {
            LOG.Info("Tray icon double clicked");
            ToggleCapture(CaptureEnabled ? CaptureCommand.OFF : CaptureCommand.ON);
        }

        private void TrayIcon_OnCaptureToggleClick(object sender, EventArgs e)
        {
            TrayIcon_DoubleClick(sender, e);
        }

        public void ToggleCapture(CaptureCommand command)
        {
            ToggleCapture(command, true, true);
        }

        private void ToggleCapture(CaptureCommand command, bool executeOnNewThread, bool useBackgroundThread)
        {
            LOG.Info($"Processing toggle capture command: {command}");
            // Don't accept toggle commands until previous one completes
            if ( _captureToggleInProgress )
            {
                LOG.Info($"Toggle capture in progress. Ignoring command: {command}");
                return;
            }

            if(OnUiThread())
            {
                GetCaptureToggleTrayMenuItem().Enabled = false;
            } else
            {
                Invoke(new Action(() =>
                {
                    GetCaptureToggleTrayMenuItem().Enabled = false;
                }));
            }

            _captureToggleInProgress = true;
            LOG.Info("Toggle capture lock set");

            // Don't execute toggle task on a separate thread if already running on a background thread
            if ( Thread.CurrentThread.IsBackground )
            {
                LOG.Info("Executing toggle capture command on the same thread");
                ExecuteToggleCaptureCommand(command);
            }
            else
            {
                if ( executeOnNewThread )
                {
                    LOG.Info($"Executing toggle capture command on a new Thread[IsBackground = {useBackgroundThread}]");
                    new Thread(() => ExecuteToggleCaptureCommand(command)) { IsBackground = useBackgroundThread }.Start();
                } else
                {
                    LOG.Info("Executing toggle capture command on the same Thread");
                    ExecuteToggleCaptureCommand(command);
                }
            }
        }

        private void ExecuteToggleCaptureCommand(CaptureCommand command)
        {
            try
            {
                switch ( command )
                {
                    case CaptureCommand.ON:
                        _trayIcon.Icon = Resources.Hyperion_enabled;
                        _trayIcon.Text = AppConstants.TrayIcon.TOOLTIP_CAPTURE_ENABLED;
                        Invoke(new Action(() =>
                        {
                            GetCaptureToggleTrayMenuItem().Text = AppConstants.TrayIcon.MENU_TXT_STOP_CAPTURE;
                            GetCaptureToggleTrayMenuItem().Image = Resources.disable_capture.ToBitmap();
                        }));
                        EnableCapture();
                        break;

                    case CaptureCommand.OFF:
                        _trayIcon.Icon = Resources.Hyperion_disabled;
                        _trayIcon.Text = AppConstants.TrayIcon.TOOLTIP_CAPTURE_DISABLED;
                        Invoke(new Action(() =>
                        {
                            GetCaptureToggleTrayMenuItem().Text = AppConstants.TrayIcon.MENU_TXT_START_CAPTURE;
                            GetCaptureToggleTrayMenuItem().Image = Resources.enable_capture.ToBitmap();
                        }));
                        DisableCapture();
                        break;

                    default:
                        throw new NotImplementedException($"The capture command {command} is not supported");
                }
                LOG.Info($"Toggle capture command {command} completed");
            }
            finally
            {
                Invoke(new Action(() =>
                {
                    GetCaptureToggleTrayMenuItem().Enabled = true;
                }));
                _captureToggleInProgress = false;
                LOG.Info("Toggle capture lock unset");
            }
        }

        private ToolStripItem GetCaptureToggleTrayMenuItem()
        {
            return _trayIcon.ContextMenuStrip.Items[0];
        }

        private bool OnUiThread()
        {
            return Thread.CurrentThread == _uiThread;
        }

        private void EnableCapture()
        {
            lock ( _hyperionTasks )
            {
                _hyperionTasks.Clear();
            }

            if (!SettingsManager.HyperionTaskConfigurations.Exists(config => config.Enabled))
            {
                LOG.Info("Cannot start capture: No hyperion task configuration is enabled");
                _notificationUtils.Error("Cannot start capture: No capture task enabled");
                ExecuteToggleCaptureCommand(CaptureCommand.OFF);
                return;
            }

            LOG.Info($"Enabling {SettingsManager.HyperionTaskConfigurations.Count} screen capture(s)");
            foreach ( HyperionTaskConfiguration configuration in SettingsManager.HyperionTaskConfigurations)
            {
                if (configuration.Enabled)
                {
                    HyperionTask hyperionTask = new HyperionTask(configuration, _notificationUtils);
                    hyperionTask.EnableCapture();
                    lock ( _hyperionTasks )
                    {
                        _hyperionTasks.Add(hyperionTask);
                    }
                } else
                {
                    LOG.Info($"Capture task with ID {configuration.Id} is disabled. Skipping.");
                }
            }
            CaptureEnabled = true;
            new Thread(DisableCaptureOnFailure) { IsBackground = true }.Start();
            LOG.Info($"Enabled {_hyperionTasks.Count} screen capture(s)");
        }

        private void DisableCapture()
        {
            LOG.Info($"Disabling {_hyperionTasks.Count} screen capture(s)");
            List<HyperionTask> tasks = GetHyperionTasksSnapshot();
            foreach ( HyperionTask task in tasks )
            {
                task.DisableCapture();
            }
            CaptureEnabled = false;
            // Wait for the threads to release the screens and clear their priority on the servers
            var stopWatch = System.Diagnostics.Stopwatch.StartNew();
            foreach ( HyperionTask task in tasks )
            {
                int remaining = AppConstants.CAPTURE_STOP_TIMEOUT_MILLIS - (int) stopWatch.ElapsedMilliseconds;
                if ( !task.WaitForStop(remaining) )
                    LOG.Warn($"{task} did not stop within {AppConstants.CAPTURE_STOP_TIMEOUT_MILLIS} ms");
            }
            LOG.Info($"Disabled {tasks.Count} screen capture(s)");
        }

        private List<HyperionTask> GetHyperionTasksSnapshot()
        {
            lock ( _hyperionTasks )
            {
                return new List<HyperionTask>(_hyperionTasks);
            }
        }

        private void RequestReinitAllTasks()
        {
            foreach ( HyperionTask task in GetHyperionTasksSnapshot() )
            {
                task.RequestReinit();
            }
        }

        private void DisableCaptureOnFailure()
        {
            while ( CaptureEnabled )
            {
                foreach ( HyperionTask task in GetHyperionTasksSnapshot() )
                {
                    if ( !task.CaptureEnabled )
                    {
                        // We have found a task for which capture has been disabled due to failure
                        // Turning off capture and exiting this thread
                        LOG.Error($"Found {task} with capture disabled due to failure. Issuing OFF command.");
                        ToggleCapture(CaptureCommand.OFF, false, false);
                        return;
                    }
                }
                Thread.Sleep(AppConstants.CAPTURE_FAILURE_DETECTION_INTERVAL);
            }
        }

        private void TrayIcon_OnDonateClick(object sender, EventArgs e)
        {
            MiscUtils.ShowDonatePage();
        }

        private void TrayIcon_OnSetupClick(object sender, EventArgs e)
        {
            ShowSetupFrom();
        }

        private void ShowSetupFrom()
        {
            LOG.Info("Loading SetupForm");
            SetupForm setupForm = new SetupForm(this);
            setupForm.Show();
        }

        private void MainForm_FormClosing(object sender, FormClosingEventArgs e)
        {
            LOG.Info("Initiating cleanup");
            // Unregister various event handlers
            SystemEvents.PowerModeChanged -= PowerModeChanged;
            SystemEvents.SessionSwitch -= SessionSwitched;
            SystemEvents.DisplaySettingsChanged -= DisplaySettingsChanged;
            if ( _displayStateNotification != IntPtr.Zero )
            {
                UnregisterPowerSettingNotification(_displayStateNotification);
                _displayStateNotification = IntPtr.Zero;
            }
            // Clear tray icon on close
            if ( _trayIcon != null )
            {
                _trayIcon.Visible = false;
            }
            if ( SettingsManager.ApiEnabled )
                _apiServer.StopServer();
            ToggleCapture(CaptureCommand.OFF, false, false);
            LOG.Info("**********************************************************");
            LOG.Info("Exit cleanup complete. Application normal shutdown.");
            LOG.Info("**********************************************************");
        }

        private void TrayIcon_OnExitClick(object sender, EventArgs e)
        {
            LOG.Info("Clicked exit taskbar menu option");
            Application.Exit();
        }

        protected override void OnLoad(EventArgs e)
        {
            Visible = false; // Hide form window.
            ShowInTaskbar = false; // Remove from taskbar.
            base.OnLoad(e);
        }

        #region PowerMode & SessionSwitch Events

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            // Notifies when the monitors are turned off / on without the system going to sleep
            _displayStateNotification = RegisterPowerSettingNotification(Handle, ref GUID_CONSOLE_DISPLAY_STATE, DEVICE_NOTIFY_WINDOW_HANDLE);
            if ( _displayStateNotification == IntPtr.Zero )
                LOG.Warn($"Unable to register for display state notifications, error {Marshal.GetLastWin32Error()}");
        }

        private void PowerModeChanged(object sender, PowerModeChangedEventArgs powerMode)
        {
            LOG.Info($"Power Mode changed: {powerMode.Mode}");
            switch ( powerMode.Mode )
            {
                case PowerModes.Resume:
                    if ( SettingsManager.PauseOnSystemSuspend )
                        ResumeCapture();
                    else
                        RequestReinitAllTasks(); // The capture objects don't survive a sleep
                    break;

                case PowerModes.Suspend:
                    if ( SettingsManager.PauseOnSystemSuspend )
                        SuspendCapture();
                    break;
            }
        }

        private void SessionSwitched(object sender, SessionSwitchEventArgs switchEvent)
        {
            LOG.Info($"Session Switch Event: {switchEvent.Reason}");
            switch ( switchEvent.Reason )
            {
                case SessionSwitchReason.SessionUnlock:
                case SessionSwitchReason.ConsoleConnect:
                    if ( SettingsManager.PauseOnUserSwitch )
                        ResumeCapture();
                    else
                        RequestReinitAllTasks();
                    break;

                case SessionSwitchReason.SessionLock:
                case SessionSwitchReason.ConsoleDisconnect:
                    if ( SettingsManager.PauseOnUserSwitch )
                        SuspendCapture();
                    break;
            }
        }

        private void DisplaySettingsChanged(object sender, EventArgs e)
        {
            // Resolution change, monitor plugged / unplugged, exclusive fullscreen switch...
            // Monitors may have been renumbered: re-resolve them.
            LOG.Info("Display settings changed");
            RequestReinitAllTasks();
        }

        private void DisplayStateChanged(uint state)
        {
            // 0 = off, 1 = on, 2 = dimmed
            LOG.Info($"Display state changed: {state}");
            if ( !SettingsManager.PauseOnSystemSuspend )
                return;
            if ( state == 0 )
                SuspendCapture();
            else if ( state == 1 )
                ResumeCapture();
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_QUERYENDSESSION && CaptureEnabled)
            {
                LOG.Info("System logoff, shutdown, or reboot (WM_QUERYENDSESSION) detected. Stopping capture.");
                ShutdownBlockReasonCreate(this.Handle, "Stopping capture");
                ToggleCapture(CaptureCommand.OFF, false, false);
                ShutdownBlockReasonDestroy(this.Handle);
            }
            else if ( m.Msg == WM_POWERBROADCAST && m.WParam.ToInt64() == PBT_POWERSETTINGCHANGE && m.LParam != IntPtr.Zero )
            {
                var setting = (POWERBROADCAST_SETTING) Marshal.PtrToStructure(m.LParam, typeof(POWERBROADCAST_SETTING));
                if ( setting.PowerSetting == GUID_CONSOLE_DISPLAY_STATE )
                    DisplayStateChanged(setting.Data);
            }
            base.WndProc(ref m);
        }

        /// <summary>
        /// Waits until no capture toggle is running. Never call it from the UI thread:
        /// the toggle itself needs the UI thread.
        /// </summary>
        private void WaitForToggleCompletion()
        {
            var stopWatch = System.Diagnostics.Stopwatch.StartNew();
            while ( _captureToggleInProgress && stopWatch.ElapsedMilliseconds < AppConstants.CAPTURE_STOP_TIMEOUT_MILLIS * 3 )
            {
                Thread.Sleep(100);
            }
        }

        private void ResumeCapture()
        {
            if ( !_captureSuspended )
            {
                // Capture was not paused by us, but whatever is running must re-acquire the screens
                if ( CaptureEnabled )
                    RequestReinitAllTasks();
                return;
            }

            LOG.Info("Capture was suspended. Resuming capture.");
            _captureSuspended = false;
            // Runs in the background: these events are raised on the UI thread
            new Thread(() =>
            {
                Thread.Sleep(AppConstants.CAPTURE_RESUME_GRACE_MILLIS);
                WaitForToggleCompletion();
                // Suspended again during the grace period, or already running
                if ( _captureSuspended || CaptureEnabled )
                    return;
                ToggleCapture(CaptureCommand.ON);
            }) { IsBackground = true, Name = "Resume capture" }.Start();
        }

        private void SuspendCapture()
        {
            if ( !CaptureEnabled || _captureSuspended )
                return;

            LOG.Info("Capture running. Suspending capture");
            _captureSuspended = true;
            new Thread(() =>
            {
                WaitForToggleCompletion();
                if ( _captureSuspended && CaptureEnabled )
                    ToggleCapture(CaptureCommand.OFF);
            }) { IsBackground = true, Name = "Suspend capture" }.Start();
        }

        #endregion

    }
}