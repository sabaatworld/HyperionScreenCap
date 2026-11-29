using System;

namespace HyperionScreenCap.Capture
{
    /// <summary>
    /// Thrown when the capture objects are no longer usable and must be fully recreated:
    /// resolution change, exclusive fullscreen switch, secure desktop, sleep, monitor
    /// disconnected, driver reset...
    /// </summary>
    public class CaptureReinitRequiredException : Exception
    {
        public CaptureReinitRequiredException(string message) : base(message)
        {
        }

        public CaptureReinitRequiredException(string message, Exception innerException) : base(message, innerException)
        {
        }
    }
}
