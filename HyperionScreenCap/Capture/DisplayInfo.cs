using log4net;
using SharpDX.DXGI;
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace HyperionScreenCap.Capture
{
    /// <summary>
    /// Describes a monitor as seen by DXGI, together with a stable identity coming from the
    /// Windows display configuration API. Adapter/monitor indices can change after a sleep,
    /// a resolution change or a fullscreen switch; the device path does not.
    /// </summary>
    public class MonitorInfo
    {
        public int AdapterIndex { get; set; }
        public int MonitorIndex { get; set; }
        public string AdapterName { get; set; }
        public string GdiDeviceName { get; set; }
        public string FriendlyName { get; set; }
        public string DevicePath { get; set; }
        public int Width { get; set; }
        public int Height { get; set; }

        public string DisplayName
        {
            get
            {
                string name = string.IsNullOrEmpty(FriendlyName) ? GdiDeviceName : FriendlyName;
                return $"{name} ({Width}×{Height}) - {AdapterName}";
            }
        }

        public override string ToString()
        {
            return DisplayName;
        }
    }

    internal static class DisplayInfo
    {
        private static readonly ILog LOG = LogManager.GetLogger(typeof(DisplayInfo));

        /// <summary>
        /// Lists every monitor attached to every adapter, with its stable identity when available.
        /// </summary>
        public static List<MonitorInfo> EnumerateMonitors()
        {
            var monitors = new List<MonitorInfo>();
            Dictionary<string, TargetName> targetNames = GetTargetNamesByGdiName();

            using ( var factory = new Factory1() )
            {
                int adapterCount = factory.GetAdapterCount1();
                for ( int adapterIndex = 0; adapterIndex < adapterCount; adapterIndex++ )
                {
                    using ( Adapter1 adapter = factory.GetAdapter1(adapterIndex) )
                    {
                        string adapterName = adapter.Description1.Description.Trim();
                        int outputCount = adapter.GetOutputCount();
                        for ( int monitorIndex = 0; monitorIndex < outputCount; monitorIndex++ )
                        {
                            using ( Output output = adapter.GetOutput(monitorIndex) )
                            {
                                var description = output.Description;
                                var bounds = description.DesktopBounds;
                                var monitor = new MonitorInfo
                                {
                                    AdapterIndex = adapterIndex,
                                    MonitorIndex = monitorIndex,
                                    AdapterName = adapterName,
                                    GdiDeviceName = description.DeviceName,
                                    Width = bounds.Right - bounds.Left,
                                    Height = bounds.Bottom - bounds.Top
                                };
                                TargetName target;
                                if ( description.DeviceName != null && targetNames.TryGetValue(description.DeviceName, out target) )
                                {
                                    monitor.FriendlyName = target.FriendlyName;
                                    monitor.DevicePath = target.DevicePath;
                                }
                                monitors.Add(monitor);
                            }
                        }
                    }
                }
            }
            return monitors;
        }

        /// <summary>
        /// Finds the monitor having the given device path. Returns null if it is not connected.
        /// </summary>
        public static MonitorInfo FindByDevicePath(string devicePath)
        {
            foreach ( MonitorInfo monitor in EnumerateMonitors() )
            {
                if ( string.Equals(monitor.DevicePath, devicePath, StringComparison.OrdinalIgnoreCase) )
                    return monitor;
            }
            return null;
        }

        #region Windows display configuration API

        private class TargetName
        {
            public string FriendlyName;
            public string DevicePath;
        }

        private const uint QDC_ONLY_ACTIVE_PATHS = 0x00000002;
        private const uint DISPLAYCONFIG_DEVICE_INFO_GET_SOURCE_NAME = 1;
        private const uint DISPLAYCONFIG_DEVICE_INFO_GET_TARGET_NAME = 2;
        private const int ERROR_SUCCESS = 0;
        private const int ERROR_INSUFFICIENT_BUFFER = 122;

        [StructLayout(LayoutKind.Sequential)]
        private struct LUID
        {
            public uint LowPart;
            public int HighPart;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct DISPLAYCONFIG_RATIONAL
        {
            public uint Numerator;
            public uint Denominator;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct DISPLAYCONFIG_PATH_SOURCE_INFO
        {
            public LUID adapterId;
            public uint id;
            public uint modeInfoIdx;
            public uint statusFlags;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct DISPLAYCONFIG_PATH_TARGET_INFO
        {
            public LUID adapterId;
            public uint id;
            public uint modeInfoIdx;
            public uint outputTechnology;
            public uint rotation;
            public uint scaling;
            public DISPLAYCONFIG_RATIONAL refreshRate;
            public uint scanLineOrdering;
            public int targetAvailable;
            public uint statusFlags;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct DISPLAYCONFIG_PATH_INFO
        {
            public DISPLAYCONFIG_PATH_SOURCE_INFO sourceInfo;
            public DISPLAYCONFIG_PATH_TARGET_INFO targetInfo;
            public uint flags;
        }

        /// <summary>
        /// Only used as a buffer: the content of the mode array is not needed.
        /// </summary>
        [StructLayout(LayoutKind.Explicit, Size = 64)]
        private struct DISPLAYCONFIG_MODE_INFO
        {
            [FieldOffset(0)]
            public uint infoType;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct DISPLAYCONFIG_DEVICE_INFO_HEADER
        {
            public uint type;
            public uint size;
            public LUID adapterId;
            public uint id;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct DISPLAYCONFIG_SOURCE_DEVICE_NAME
        {
            public DISPLAYCONFIG_DEVICE_INFO_HEADER header;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
            public string viewGdiDeviceName;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct DISPLAYCONFIG_TARGET_DEVICE_NAME
        {
            public DISPLAYCONFIG_DEVICE_INFO_HEADER header;
            public uint flags;
            public uint outputTechnology;
            public ushort edidManufactureId;
            public ushort edidProductCodeId;
            public uint connectorInstance;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
            public string monitorFriendlyDeviceName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
            public string monitorDevicePath;
        }

        [DllImport("user32.dll")]
        private static extern int GetDisplayConfigBufferSizes(uint flags, out uint numPathArrayElements, out uint numModeInfoArrayElements);

        [DllImport("user32.dll")]
        private static extern int QueryDisplayConfig(uint flags, ref uint numPathArrayElements, [Out] DISPLAYCONFIG_PATH_INFO[] pathArray,
            ref uint numModeInfoArrayElements, [Out] DISPLAYCONFIG_MODE_INFO[] modeInfoArray, IntPtr currentTopologyId);

        [DllImport("user32.dll")]
        private static extern int DisplayConfigGetDeviceInfo(ref DISPLAYCONFIG_SOURCE_DEVICE_NAME requestPacket);

        [DllImport("user32.dll")]
        private static extern int DisplayConfigGetDeviceInfo(ref DISPLAYCONFIG_TARGET_DEVICE_NAME requestPacket);

        /// <summary>
        /// Maps each GDI device name (\\.\DISPLAYn) to the name and stable device path of the monitor it drives.
        /// Never throws: returns an empty map if the API is not available.
        /// </summary>
        private static Dictionary<string, TargetName> GetTargetNamesByGdiName()
        {
            var result = new Dictionary<string, TargetName>(StringComparer.OrdinalIgnoreCase);
            try
            {
                DISPLAYCONFIG_PATH_INFO[] paths = null;
                DISPLAYCONFIG_MODE_INFO[] modes = null;
                uint pathCount = 0, modeCount = 0;
                int status = ERROR_INSUFFICIENT_BUFFER;

                // The topology can change between the two calls, hence the retry.
                for ( int attempt = 0; attempt < 3 && status == ERROR_INSUFFICIENT_BUFFER; attempt++ )
                {
                    status = GetDisplayConfigBufferSizes(QDC_ONLY_ACTIVE_PATHS, out pathCount, out modeCount);
                    if ( status != ERROR_SUCCESS )
                        break;
                    paths = new DISPLAYCONFIG_PATH_INFO[pathCount];
                    modes = new DISPLAYCONFIG_MODE_INFO[modeCount];
                    status = QueryDisplayConfig(QDC_ONLY_ACTIVE_PATHS, ref pathCount, paths, ref modeCount, modes, IntPtr.Zero);
                }

                if ( status != ERROR_SUCCESS )
                {
                    LOG.Warn($"QueryDisplayConfig failed with error {status}");
                    return result;
                }

                for ( int i = 0; i < pathCount; i++ )
                {
                    var path = paths[i];

                    var sourceName = new DISPLAYCONFIG_SOURCE_DEVICE_NAME();
                    sourceName.header.type = DISPLAYCONFIG_DEVICE_INFO_GET_SOURCE_NAME;
                    sourceName.header.size = (uint) Marshal.SizeOf(typeof(DISPLAYCONFIG_SOURCE_DEVICE_NAME));
                    sourceName.header.adapterId = path.sourceInfo.adapterId;
                    sourceName.header.id = path.sourceInfo.id;
                    if ( DisplayConfigGetDeviceInfo(ref sourceName) != ERROR_SUCCESS )
                        continue;

                    var targetName = new DISPLAYCONFIG_TARGET_DEVICE_NAME();
                    targetName.header.type = DISPLAYCONFIG_DEVICE_INFO_GET_TARGET_NAME;
                    targetName.header.size = (uint) Marshal.SizeOf(typeof(DISPLAYCONFIG_TARGET_DEVICE_NAME));
                    targetName.header.adapterId = path.targetInfo.adapterId;
                    targetName.header.id = path.targetInfo.id;
                    if ( DisplayConfigGetDeviceInfo(ref targetName) != ERROR_SUCCESS )
                        continue;

                    if ( string.IsNullOrEmpty(sourceName.viewGdiDeviceName) || string.IsNullOrEmpty(targetName.monitorDevicePath) )
                        continue;

                    // With cloned displays, one source drives several targets: keep the first one.
                    if ( !result.ContainsKey(sourceName.viewGdiDeviceName) )
                    {
                        result[sourceName.viewGdiDeviceName] = new TargetName
                        {
                            FriendlyName = targetName.monitorFriendlyDeviceName,
                            DevicePath = targetName.monitorDevicePath
                        };
                    }
                }
            }
            catch ( Exception ex )
            {
                LOG.Warn("Unable to query the display configuration", ex);
            }
            return result;
        }

        #endregion
    }
}
