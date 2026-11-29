using HyperionScreenCap.Capture;
using log4net;
using SharpDX;
using SharpDX.D3DCompiler;
using SharpDX.Direct3D11;
using SharpDX.DXGI;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace HyperionScreenCap
{
    class DX11ScreenCapture : IScreenCapture
    {
        private static readonly ILog LOG = LogManager.GetLogger(typeof(DX11ScreenCapture));

        /// <summary>
        /// Box filter computed directly from the desktop image: avoids keeping a full resolution
        /// copy of the screen (with its mip chain) in video memory.
        /// </summary>
        private const string DOWNSCALE_SHADER = @"
Texture2D<float4> Src : register(t0);
RWTexture2D<float4> Dst : register(u0);

[numthreads(8, 8, 1)]
void main(uint3 id : SV_DispatchThreadID)
{
    uint w, h;
    Dst.GetDimensions(w, h);
    if (id.x >= w || id.y >= h)
        return;

    int2 origin = int2(id.xy) * FACTOR;
    float4 sum = float4(0, 0, 0, 0);
    [loop] for (int y = 0; y < FACTOR; y++)
    {
        [loop] for (int x = 0; x < FACTOR; x++)
        {
            sum += Src.Load(int3(origin.x + x, origin.y + y, 0));
        }
    }
    Dst[id.xy] = sum / (FACTOR * FACTOR);
}";

        private static readonly object SHADER_CACHE_LOCK = new object();
        private static readonly Dictionary<int, byte[]> SHADER_CACHE = new Dictionary<int, byte[]>();

        private readonly int _adapterIndex;
        private readonly int _monitorIndex;
        private readonly string _monitorDevicePath;
        private readonly int _scalingFactor;
        private readonly int _maxFps;
        private readonly int _frameCaptureTimeout;

        private Factory1 _factory;
        private Adapter1 _adapter;
        private Output _output;
        private Output1 _output1;
        private SharpDX.Direct3D11.Device _device;
        private OutputDuplication _duplicatedOutput;

        // Resources are created on the first frame, once the real size of the desktop image is known.
        private bool _resourcesCreated;
        private bool _useGpuDownscale;
        private int _width;
        private int _height;
        private int _scalingFactorLog2;
        private Texture2D _stagingTexture;
        private bool _stagingIsBgra;

        // GPU downscale path
        private ComputeShader _downscaleShader;
        private Texture2D _downscaledTexture;
        private UnorderedAccessView _downscaledView;

        // Mipmap path (fallback)
        private Texture2D _smallerTexture;
        private ShaderResourceView _smallerTextureView;

        private byte[] _rowBuffer;
        private byte[] _frameBuffer;
        private byte[] _lastCapturedFrame;
        private int _minCaptureTime;
        private Stopwatch _captureTimer;
        private bool _disposed;

        public int CaptureWidth { get; private set; }
        public int CaptureHeight { get; private set; }

        public static String GetAvailableMonitors()
        {
            StringBuilder response = new StringBuilder();
            int lastAdapter = -1;
            foreach ( MonitorInfo monitor in DisplayInfo.EnumerateMonitors() )
            {
                if ( monitor.AdapterIndex != lastAdapter )
                {
                    if ( lastAdapter != -1 )
                        response.Append("\n");
                    response.Append($"Adapter Index {monitor.AdapterIndex}: {monitor.AdapterName}\n");
                    lastAdapter = monitor.AdapterIndex;
                }
                string name = string.IsNullOrEmpty(monitor.FriendlyName) ? "" : $" {monitor.FriendlyName}";
                response.Append($"\tMonitor Index {monitor.MonitorIndex}: {monitor.GdiDeviceName}{name} {monitor.Width}×{monitor.Height}\n");
            }
            return response.ToString();
        }

        public DX11ScreenCapture(int adapterIndex, int monitorIndex, string monitorDevicePath, int scalingFactor, int maxFps, int frameCaptureTimeout)
        {
            _adapterIndex = adapterIndex;
            _monitorIndex = monitorIndex;
            _monitorDevicePath = monitorDevicePath;
            _scalingFactor = scalingFactor;
            _maxFps = maxFps;
            _frameCaptureTimeout = frameCaptureTimeout;
            _disposed = true;
        }

        public void Initialize()
        {
            if ( _scalingFactor < 1 || (_scalingFactor & (_scalingFactor - 1)) != 0 )
                throw new Exception("Invalid scaling factor. Allowed valued are 1, 2, 4, etc.");
            _scalingFactorLog2 = Convert.ToInt32(Math.Log(_scalingFactor, 2));

            int adapterIndex = _adapterIndex;
            int monitorIndex = _monitorIndex;

            // Resolve the monitor from its stable identity, indices can change at any time.
            if ( !string.IsNullOrEmpty(_monitorDevicePath) )
            {
                MonitorInfo monitor = DisplayInfo.FindByDevicePath(_monitorDevicePath);
                if ( monitor == null )
                    throw new CaptureReinitRequiredException($"Monitor not connected: {_monitorDevicePath}");
                adapterIndex = monitor.AdapterIndex;
                monitorIndex = monitor.MonitorIndex;
                LOG.Info($"Resolved monitor {monitor.DisplayName} to adapter {adapterIndex}, monitor {monitorIndex}");
            }

            _factory = new Factory1();
            _adapter = _factory.GetAdapter1(adapterIndex);
            _device = new SharpDX.Direct3D11.Device(_adapter);
            _output = _adapter.GetOutput(monitorIndex);
            _output1 = _output.QueryInterface<Output1>();

            _minCaptureTime = 1000 / Math.Max(1, _maxFps);
            _captureTimer = new Stopwatch();
            _resourcesCreated = false;
            _lastCapturedFrame = null;

            // Exposes a sensible size before the first frame; refined once the frame is received.
            var desktopBounds = _output.Description.DesktopBounds;
            CaptureWidth = Math.Max(1, (desktopBounds.Right - desktopBounds.Left) / _scalingFactor);
            CaptureHeight = Math.Max(1, (desktopBounds.Bottom - desktopBounds.Top) / _scalingFactor);

            try
            {
                _duplicatedOutput = _output1.DuplicateOutput(_device);
            }
            catch ( SharpDXException ex )
            {
                // Typically E_ACCESSDENIED on the secure desktop (UAC, lock screen) or
                // DXGI_ERROR_UNSUPPORTED / NOT_CURRENTLY_AVAILABLE while the display mode changes.
                throw new CaptureReinitRequiredException($"Unable to duplicate the output: {ex.Message}", ex);
            }

            _disposed = false;
        }

        public byte[] Capture()
        {
            _captureTimer.Restart();
            try
            {
                return ManagedCapture();
            }
            finally
            {
                _captureTimer.Stop();
            }
        }

        private byte[] ManagedCapture()
        {
            SharpDX.DXGI.Resource screenResource = null;
            OutputDuplicateFrameInformation frameInformation;
            bool frameAcquired = false;
            bool mapped = false;

            try
            {
                try
                {
                    _duplicatedOutput.AcquireNextFrame(_frameCaptureTimeout, out frameInformation, out screenResource);
                    frameAcquired = true;
                }
                catch ( SharpDXException ex )
                {
                    // Nothing changed on screen during the timeout: resend the last frame (may be null)
                    if ( ex.ResultCode.Code == SharpDX.DXGI.ResultCode.WaitTimeout.Code )
                        return _lastCapturedFrame;

                    // ACCESS_LOST (mode change, fullscreen switch), ACCESS_DENIED (secure desktop),
                    // DEVICE_REMOVED... Everything has to be recreated.
                    throw new CaptureReinitRequiredException($"Desktop duplication lost: {ex.Message}", ex);
                }

                // Only the mouse moved
                if ( frameInformation.LastPresentTime == 0 && _lastCapturedFrame != null )
                    return _lastCapturedFrame;

                using ( var screenTexture = screenResource.QueryInterface<Texture2D>() )
                {
                    var description = screenTexture.Description;
                    if ( !_resourcesCreated )
                        CreateResources(description);
                    else if ( description.Width != _width || description.Height != _height )
                        throw new CaptureReinitRequiredException($"Desktop size changed from {_width}×{_height} to {description.Width}×{description.Height}");

                    var context = _device.ImmediateContext;
                    if ( _scalingFactor == 1 )
                    {
                        context.CopyResource(screenTexture, _stagingTexture);
                    }
                    else if ( _useGpuDownscale )
                    {
                        using ( var sourceView = new ShaderResourceView(_device, screenTexture) )
                        {
                            context.ComputeShader.Set(_downscaleShader);
                            context.ComputeShader.SetShaderResource(0, sourceView);
                            context.ComputeShader.SetUnorderedAccessView(0, _downscaledView);
                            context.Dispatch((CaptureWidth + 7) / 8, (CaptureHeight + 7) / 8, 1);
                            context.ComputeShader.SetShaderResource(0, null);
                            context.ComputeShader.SetUnorderedAccessView(0, null);
                            context.ComputeShader.Set(null);
                        }
                        context.CopyResource(_downscaledTexture, _stagingTexture);
                    }
                    else
                    {
                        context.CopySubresourceRegion(screenTexture, 0, null, _smallerTexture, 0);
                        context.GenerateMips(_smallerTextureView);
                        context.CopySubresourceRegion(_smallerTexture, _scalingFactorLog2, null, _stagingTexture, 0);
                    }
                }

                var mapSource = _device.ImmediateContext.MapSubresource(_stagingTexture, 0, MapMode.Read, SharpDX.Direct3D11.MapFlags.None);
                mapped = true;
                _lastCapturedFrame = ToRGBArray(mapSource);
                return _lastCapturedFrame;
            }
            catch ( SharpDXException ex )
            {
                throw new CaptureReinitRequiredException($"DirectX error during capture: {ex.Message}", ex);
            }
            finally
            {
                screenResource?.Dispose();
                if ( mapped )
                {
                    // Fixed OUT_OF_MEMORY issue on AMD Radeon cards. Ignoring all exceptions during unmapping.
                    try { _device.ImmediateContext.UnmapSubresource(_stagingTexture, 0); } catch { }
                }
                if ( frameAcquired )
                {
                    try { _duplicatedOutput.ReleaseFrame(); } catch { }
                }
            }
        }

        private void CreateResources(Texture2DDescription screenDescription)
        {
            _width = screenDescription.Width;
            _height = screenDescription.Height;
            CaptureWidth = Math.Max(1, _width / _scalingFactor);
            CaptureHeight = Math.Max(1, _height / _scalingFactor);

            _useGpuDownscale = _scalingFactor > 1
                && (screenDescription.BindFlags & BindFlags.ShaderResource) != 0
                && TryCreateGpuDownscale();

            if ( _scalingFactor > 1 && !_useGpuDownscale )
            {
                LOG.Info("Using the mipmap downscale path");
                var smallerTextureDesc = new Texture2DDescription
                {
                    CpuAccessFlags = CpuAccessFlags.None,
                    BindFlags = BindFlags.RenderTarget | BindFlags.ShaderResource,
                    Format = Format.B8G8R8A8_UNorm,
                    Width = _width,
                    Height = _height,
                    OptionFlags = ResourceOptionFlags.GenerateMipMaps,
                    MipLevels = _scalingFactorLog2 + 1,
                    ArraySize = 1,
                    SampleDescription = { Count = 1, Quality = 0 },
                    Usage = ResourceUsage.Default
                };
                _smallerTexture = new Texture2D(_device, smallerTextureDesc);
                _smallerTextureView = new ShaderResourceView(_device, _smallerTexture);
            }

            // The compute shader writes RGBA, the other paths keep the desktop BGRA format.
            _stagingIsBgra = !_useGpuDownscale;
            var stagingTextureDesc = new Texture2DDescription
            {
                CpuAccessFlags = CpuAccessFlags.Read,
                BindFlags = BindFlags.None,
                Format = _stagingIsBgra ? Format.B8G8R8A8_UNorm : Format.R8G8B8A8_UNorm,
                Width = CaptureWidth,
                Height = CaptureHeight,
                OptionFlags = ResourceOptionFlags.None,
                MipLevels = 1,
                ArraySize = 1,
                SampleDescription = { Count = 1, Quality = 0 },
                Usage = ResourceUsage.Staging
            };
            _stagingTexture = new Texture2D(_device, stagingTextureDesc);

            _resourcesCreated = true;
            LOG.Info($"Capture resources created: {_width}×{_height} -> {CaptureWidth}×{CaptureHeight}, GPU downscale: {_useGpuDownscale}");
        }

        private bool TryCreateGpuDownscale()
        {
            if ( _device.FeatureLevel < SharpDX.Direct3D.FeatureLevel.Level_11_0 )
                return false;
            try
            {
                byte[] bytecode = GetDownscaleShaderBytecode(_scalingFactor);
                _downscaleShader = new ComputeShader(_device, bytecode);

                var downscaledDesc = new Texture2DDescription
                {
                    CpuAccessFlags = CpuAccessFlags.None,
                    BindFlags = BindFlags.UnorderedAccess,
                    Format = Format.R8G8B8A8_UNorm,
                    Width = CaptureWidth,
                    Height = CaptureHeight,
                    OptionFlags = ResourceOptionFlags.None,
                    MipLevels = 1,
                    ArraySize = 1,
                    SampleDescription = { Count = 1, Quality = 0 },
                    Usage = ResourceUsage.Default
                };
                _downscaledTexture = new Texture2D(_device, downscaledDesc);
                _downscaledView = new UnorderedAccessView(_device, _downscaledTexture);
                return true;
            }
            catch ( Exception ex )
            {
                LOG.Warn("GPU downscale unavailable, falling back to mipmaps", ex);
                _downscaledView?.Dispose();
                _downscaledView = null;
                _downscaledTexture?.Dispose();
                _downscaledTexture = null;
                _downscaleShader?.Dispose();
                _downscaleShader = null;
                return false;
            }
        }

        private static byte[] GetDownscaleShaderBytecode(int factor)
        {
            lock ( SHADER_CACHE_LOCK )
            {
                byte[] bytecode;
                if ( SHADER_CACHE.TryGetValue(factor, out bytecode) )
                    return bytecode;

                var defines = new[] { new SharpDX.Direct3D.ShaderMacro("FACTOR", factor) };
                using ( CompilationResult result = ShaderBytecode.Compile(DOWNSCALE_SHADER, "main", "cs_5_0",
                    ShaderFlags.OptimizationLevel3, EffectFlags.None, defines, null, "downscale.hlsl") )
                {
                    if ( result.Bytecode == null )
                        throw new Exception($"Shader compilation failed: {result.Message}");
                    bytecode = result.Bytecode.Data;
                }
                SHADER_CACHE[factor] = bytecode;
                return bytecode;
            }
        }

        /// <summary>
        /// Converts the mapped staging texture into a packed RGB array, reusing the same buffers on every frame.
        /// </summary>
        private byte[] ToRGBArray(DataBox mapSource)
        {
            int rowBytes = CaptureWidth * 4;
            int frameBytes = CaptureWidth * CaptureHeight * 3;
            if ( _rowBuffer == null || _rowBuffer.Length != rowBytes )
                _rowBuffer = new byte[rowBytes];
            if ( _frameBuffer == null || _frameBuffer.Length != frameBytes )
                _frameBuffer = new byte[frameBytes];

            byte[] row = _rowBuffer;
            byte[] frame = _frameBuffer;
            IntPtr sourcePtr = mapSource.DataPointer;
            int byteIndex = 0;

            for ( int y = 0; y < CaptureHeight; y++ )
            {
                Marshal.Copy(sourcePtr, row, 0, rowBytes);
                if ( _stagingIsBgra )
                {
                    for ( int i = 0; i < rowBytes; i += 4 )
                    {
                        frame[byteIndex++] = row[i + 2];
                        frame[byteIndex++] = row[i + 1];
                        frame[byteIndex++] = row[i];
                    }
                }
                else
                {
                    for ( int i = 0; i < rowBytes; i += 4 )
                    {
                        frame[byteIndex++] = row[i];
                        frame[byteIndex++] = row[i + 1];
                        frame[byteIndex++] = row[i + 2];
                    }
                }
                sourcePtr = IntPtr.Add(sourcePtr, mapSource.RowPitch);
            }
            return frame;
        }

        public void DelayNextCapture()
        {
            int remainingFrameTime = _minCaptureTime - (int) _captureTimer.ElapsedMilliseconds;
            if ( remainingFrameTime > 0 )
            {
                Thread.Sleep(remainingFrameTime);
            }
        }

        public void Dispose()
        {
            _duplicatedOutput?.Dispose();
            _duplicatedOutput = null;
            _downscaledView?.Dispose();
            _downscaledView = null;
            _downscaledTexture?.Dispose();
            _downscaledTexture = null;
            _downscaleShader?.Dispose();
            _downscaleShader = null;
            _smallerTextureView?.Dispose();
            _smallerTextureView = null;
            _smallerTexture?.Dispose();
            _smallerTexture = null;
            _stagingTexture?.Dispose();
            _stagingTexture = null;
            _output1?.Dispose();
            _output1 = null;
            _output?.Dispose();
            _output = null;
            _device?.Dispose();
            _device = null;
            _adapter?.Dispose();
            _adapter = null;
            _factory?.Dispose();
            _factory = null;
            _resourcesCreated = false;
            _lastCapturedFrame = null;
            _disposed = true;
        }

        public bool IsDisposed()
        {
            return _disposed;
        }
    }
}
