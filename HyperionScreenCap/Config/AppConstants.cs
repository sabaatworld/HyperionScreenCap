using System;
using System.IO;

namespace HyperionScreenCap.Config
{
    class AppConstants
    {
        /// <summary>
        /// Initial delay before retrying a failed screen capture. Doubled on each failure.
        /// </summary>
        public const int CAPTURE_RETRY_BASE_DELAY_MILLIS = 250;

        /// <summary>
        /// Maximum delay between two screen capture attempts after failures.
        /// </summary>
        public const int CAPTURE_RETRY_MAX_DELAY_MILLIS = 5000;

        /// <summary>
        /// Number of consecutive failures after which the user is notified (once).
        /// </summary>
        public const int NOTIFY_AFTER_FAILURES = 5;

        /// <summary>
        /// Interval between checks when no Hyperion server is reachable.
        /// </summary>
        public const int NO_SERVER_POLL_INTERVAL_MILLIS = 250;

        /// <summary>
        /// Maximum time to wait for the capture threads to stop.
        /// </summary>
        public const int CAPTURE_STOP_TIMEOUT_MILLIS = 5000;

        /// <summary>
        /// Maximum time allowed to open a connection to a Hyperion server.
        /// </summary>
        public const int HYPERION_CONNECT_TIMEOUT_MILLIS = 2500;

        /// <summary>
        /// Initial delay before reconnecting to a Hyperion server. Doubled on each failure.
        /// </summary>
        public const int HYPERION_RECONNECT_BASE_DELAY_MILLIS = 500;

        /// <summary>
        /// Maximum delay between two reconnection attempts to a Hyperion server.
        /// </summary>
        public const int HYPERION_RECONNECT_MAX_DELAY_MILLIS = 10000;

        /// <summary>
        /// Amount of time to wait before resuming screen capture.
        /// </summary>
        public const int CAPTURE_RESUME_GRACE_MILLIS = 5000;

        /// <summary>
        /// The send and receive timeout for the socket used by the Proto client.
        /// </summary>
        public const int PROTO_CLIENT_SOCKET_TIMEOUT = 2500;

        /// <summary>
        /// Interval after which each capture thread is polled for failure.
        /// </summary>
        public const int CAPTURE_FAILURE_DETECTION_INTERVAL = 2000;

        /// <summary>
        /// File name for debugging screen captured by this application.
        /// </summary>
        public static string DEBUG_IMAGE_FILE_NAME = Environment.GetFolderPath(Environment.SpecialFolder.Desktop)
            + Path.DirectorySeparatorChar + "hyperion-capture-debug.png";

        /// <summary>
        /// Name of the application's log file.
        /// </summary>
        public static string LOG_FILE_NAME = "hyperion-screen-capture.log";

        /// <summary>
        /// Defines the constants related to the taskbar icon.
        /// </summary>
        public static class TrayIcon
        {
            /// <summary>
            /// Tooltip message displayed when screen capture is disabled.
            /// </summary>
            public const string TOOLTIP_CAPTURE_DISABLED = "Hyperion Screen Capture (Disabled)";

            /// <summary>
            /// Tooltip message displayed when screen capture is enabled.
            /// </summary>
            public const string TOOLTIP_CAPTURE_ENABLED = "Hyperion Screen Capture (Enabled)";

            /// <summary>
            /// Start capture menu option text.
            /// </summary>
            public const string MENU_TXT_START_CAPTURE = "Start Capture";

            /// <summary>
            /// Stop capture menu option text.
            /// </summary>
            public const string MENU_TXT_STOP_CAPTURE = "Stop Capture";

            /// <summary>
            /// Setup menu option text.
            /// </summary>
            public const string MENU_TXT_SETUP = "Setup";

            /// <summary>
            /// Setup menu option text.
            /// </summary>
            public const string MENU_TXT_DONATE = "Buy Me a Coffee";

            /// <summary>
            /// Exit menu option text.
            /// </summary>
            public const string MENU_TXT_EXIT = "Exit";
        }
    }
}
