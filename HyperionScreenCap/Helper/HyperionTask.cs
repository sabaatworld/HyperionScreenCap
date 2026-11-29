using HyperionScreenCap.Capture;
using HyperionScreenCap.Config;
using HyperionScreenCap.Model;
using HyperionScreenCap.Networking;
using log4net;
using System;
using System.Collections.Generic;
using System.Threading;

namespace HyperionScreenCap.Helper
{
    /// <summary>
    /// Captures one monitor and sends it to one or more Hyperion servers.
    /// The capture loop never gives up on its own: capture and connection failures are retried
    /// with an increasing delay until capture is disabled.
    /// </summary>
    class HyperionTask
    {
        private static readonly ILog LOG = LogManager.GetLogger(typeof(HyperionTask));

        private readonly HyperionTaskConfiguration _configuration;
        private readonly NotificationUtils _notificationUtils;

        private IScreenCapture _screenCapture;
        private readonly List<HyperionClient> _hyperionClients;
        private volatile bool _captureEnabled;
        private volatile bool _reinitRequested;
        private Thread _captureThread;

        public bool CaptureEnabled { get { return _captureEnabled; } }

        public HyperionTask(HyperionTaskConfiguration configuration, NotificationUtils notificationUtils)
        {
            _configuration = configuration;
            _notificationUtils = notificationUtils;
            _hyperionClients = new List<HyperionClient>();
        }

        /// <summary>
        /// Asks the capture thread to recreate the screen capture, e.g. after a display configuration change.
        /// </summary>
        public void RequestReinit()
        {
            LOG.Info($"{this}: Screen capture re-initialization requested");
            _reinitRequested = true;
        }

        private void EnsureScreenCapture()
        {
            if ( _screenCapture == null )
                _screenCapture = InstantiateScreenCapture();

            if ( !_screenCapture.IsDisposed() )
                return;

            try
            {
                LOG.Info($"{this}: Initializing screen capture");
                _screenCapture.Initialize();
                LOG.Info($"{this}: Screen capture initialized");
            }
            catch ( Exception )
            {
                _screenCapture.Dispose();
                throw;
            }
        }

        private void DisposeScreenCapture()
        {
            try
            {
                _screenCapture?.Dispose();
            }
            catch ( Exception ex )
            {
                LOG.Warn($"{this}: Error while disposing screen capture", ex);
            }
        }

        private void InstantiateHyperionClients()
        {
            foreach ( HyperionServer server in _configuration.HyperionServers )
            {
                switch ( server.Protocol )
                {
                    case HyperionServerProtocol.PROTOCOL_BUFFERS:
                        _hyperionClients.Add(new ProtoClient(server.Host, server.Port, server.Priority, server.MessageDuration));
                        break;

                    case HyperionServerProtocol.FLAT_BUFFERS:
                        _hyperionClients.Add(new FbsClinet(server.Host, server.Port, server.Priority, server.MessageDuration));
                        break;

                    default:
                        throw new NotImplementedException($"Hyperion server protocol {server.Protocol} is not supported yet");
                }
            }
        }

        private IScreenCapture InstantiateScreenCapture()
        {
            switch ( _configuration.CaptureMethod )
            {
                case CaptureMethod.DX9:
                    return new DX9ScreenCapture(_configuration.Dx9MonitorIndex, _configuration.Dx9CaptureWidth, _configuration.Dx9CaptureHeight,
                        _configuration.Dx9CaptureInterval);

                case CaptureMethod.DX11:
                    return new DX11ScreenCapture(_configuration.Dx11AdapterIndex, _configuration.Dx11MonitorIndex, _configuration.Dx11MonitorDevicePath,
                        _configuration.Dx11ImageScalingFactor, _configuration.Dx11MaxFps, _configuration.Dx11FrameCaptureTimeout);

                default:
                    throw new NotImplementedException($"The capture method {_configuration.CaptureMethod} is not supported yet");
            }
        }

        private void DisconnectHyperionClients()
        {
            foreach ( HyperionClient hyperionClient in _hyperionClients )
            {
                try
                {
                    hyperionClient.Dispose();
                }
                catch ( Exception ex )
                {
                    LOG.Warn($"{this}: Error while disconnecting {hyperionClient}", ex);
                }
            }
        }

        /// <summary>
        /// Connects the clients that are not connected yet. Each server is handled independently:
        /// one server being down does not stop the others.
        /// </summary>
        /// <returns>true if at least one server is connected</returns>
        private bool ConnectHyperionClients()
        {
            bool anyConnected = false;
            foreach ( HyperionClient hyperionClient in _hyperionClients )
            {
                if ( !hyperionClient.IsConnected() && hyperionClient.CanAttemptConnect() )
                {
                    try
                    {
                        LOG.Info($"{this}: Connecting {hyperionClient}");
                        hyperionClient.Connect();
                        LOG.Info($"{this}: {hyperionClient} connected");
                        _notificationUtils.Info($"Connected to Hyperion server using {hyperionClient}!");
                    }
                    catch ( Exception ex )
                    {
                        LOG.Warn($"{this}: Failed to connect {hyperionClient} (attempt {hyperionClient.ConsecutiveFailures}): {ex.Message}");
                        if ( hyperionClient.ConsecutiveFailures == AppConstants.NOTIFY_AFTER_FAILURES )
                            _notificationUtils.Error($"Failed to connect to Hyperion server using {hyperionClient}. Retrying in the background.");
                    }
                }
                if ( hyperionClient.IsConnected() )
                    anyConnected = true;
            }
            return anyConnected;
        }

        private void TransmitFrame(byte[] imageData)
        {
            int width = _screenCapture.CaptureWidth;
            int height = _screenCapture.CaptureHeight;
            foreach ( HyperionClient hyperionClient in _hyperionClients )
            {
                if ( !hyperionClient.IsConnected() )
                    continue;
                try
                {
                    hyperionClient.SendImageData(imageData, width, height);
                }
                catch ( Exception ex )
                {
                    LOG.Warn($"{this}: Error while sending image to {hyperionClient}, will reconnect: {ex.Message}");
                }
            }

            // Uncomment the following to enable debugging
            // MiscUtils.SaveRGBArrayToImageFile(imageData, width, height, AppConstants.DEBUG_IMAGE_FILE_NAME);
        }

        private void CaptureLoop()
        {
            InstantiateHyperionClients();
            int captureFailures = 0;
            bool failureNotified = false;

            while ( _captureEnabled )
            {
                try
                {
                    if ( _reinitRequested )
                    {
                        _reinitRequested = false;
                        DisposeScreenCapture();
                    }

                    if ( !ConnectHyperionClients() )
                    {
                        // No server reachable: don't capture for nothing
                        InterruptibleSleep(AppConstants.NO_SERVER_POLL_INTERVAL_MILLIS);
                        continue;
                    }

                    EnsureScreenCapture();
                    byte[] imageData = _screenCapture.Capture();
                    if ( imageData != null )
                        TransmitFrame(imageData);
                    _screenCapture.DelayNextCapture();

                    if ( captureFailures > 0 )
                    {
                        LOG.Info($"{this}: Screen capture recovered after {captureFailures} failure(s)");
                        if ( failureNotified )
                            _notificationUtils.Info("Screen capture resumed");
                        captureFailures = 0;
                        failureNotified = false;
                    }
                }
                catch ( Exception ex )
                {
                    captureFailures++;
                    if ( ex is CaptureReinitRequiredException )
                        LOG.Info($"{this}: Screen capture must be re-initialized (failure {captureFailures}): {ex.Message}");
                    else
                        LOG.Error($"{this}: Exception in screen capture (failure {captureFailures})", ex);

                    // Unknown errors may come from a broken capture object as well: recreate it
                    DisposeScreenCapture();

                    if ( captureFailures == AppConstants.NOTIFY_AFTER_FAILURES )
                    {
                        _notificationUtils.Error($"Screen capture interrupted: {ex.Message}. Retrying in the background.");
                        failureNotified = true;
                    }

                    int exponent = Math.Min(captureFailures - 1, 5);
                    int delay = Math.Min(AppConstants.CAPTURE_RETRY_MAX_DELAY_MILLIS, AppConstants.CAPTURE_RETRY_BASE_DELAY_MILLIS << exponent);
                    InterruptibleSleep(delay);
                }
            }
        }

        /// <summary>
        /// Sleeps while staying responsive to stop and re-initialization requests.
        /// </summary>
        private void InterruptibleSleep(int millis)
        {
            const int step = 50;
            int remaining = millis;
            while ( remaining > 0 && _captureEnabled && !_reinitRequested )
            {
                Thread.Sleep(Math.Min(step, remaining));
                remaining -= step;
            }
        }

        private void RunCapture()
        {
            try
            {
                CaptureLoop();
            }
            catch ( Exception ex )
            {
                LOG.Error($"{this}: Unexpected error, capture stopped", ex);
                _notificationUtils.Error($"Screen capture stopped: {ex.Message}");
                _captureEnabled = false;
            }
            finally
            {
                DisposeScreenCapture();
                DisconnectHyperionClients();
            }
            LOG.Info($"{this}: Screen Capture finished");
        }

        public void EnableCapture()
        {
            LOG.Info($"{this}: Enabling screen capture");
            _captureEnabled = true;
            _captureThread = new Thread(RunCapture) { IsBackground = true, Name = $"Capture {_configuration.Id}" };
            _captureThread.Start();
        }

        public void DisableCapture()
        {
            LOG.Info($"{this}: Disabling screen capture");
            _captureEnabled = false;
        }

        /// <summary>
        /// Waits for the capture thread to release the screen and the connections.
        /// </summary>
        public bool WaitForStop(int timeoutMillis)
        {
            Thread thread = _captureThread;
            return thread == null || thread.Join(Math.Max(0, timeoutMillis));
        }

        public override String ToString()
        {
            return $"HyperionTask[ConfigurationId: {_configuration.Id}]";
        }
    }
}
