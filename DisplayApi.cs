using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace HdrSdrBrightness
{
    public class MonitorSdrInfo
    {
        public DisplayApi.LUID AdapterId;
        public uint TargetId;
        public uint SourceId;
        public string FriendlyName;
        public bool HdrSupported;
        public bool HdrEnabled;
        public uint RawSdrWhiteLevel; // 1000 (80 nits, 0%) .. 6000 (480 nits, 100%)

        public int SliderPercent
        {
            get
            {
                if (RawSdrWhiteLevel <= 1000) return 0;
                if (RawSdrWhiteLevel >= 6000) return 100;
                return (int)Math.Round((RawSdrWhiteLevel - 1000) / 50.0);
            }
        }

        public int Nits
        {
            get
            {
                return (int)Math.Round(RawSdrWhiteLevel * 80.0 / 1000.0);
            }
        }

        public string Key
        {
            get
            {
                return string.Format("{0}:{1}:{2}", AdapterId.HighPart, AdapterId.LowPart, TargetId);
            }
        }
    }

    public static class DisplayApi
    {
        private const uint QDC_ONLY_ACTIVE_PATHS = 0x00000002;
        private const int DISPLAYCONFIG_DEVICE_INFO_GET_TARGET_NAME = 2;
        private const int DISPLAYCONFIG_DEVICE_INFO_GET_ADVANCED_COLOR_INFO = 9;
        private const int DISPLAYCONFIG_DEVICE_INFO_GET_SDR_WHITE_LEVEL = 11;
        private const int DISPLAYCONFIG_DEVICE_INFO_SET_SDR_WHITE_LEVEL = unchecked((int)0xFFFFFFEE);

        [StructLayout(LayoutKind.Sequential)]
        public struct LUID
        {
            public uint LowPart;
            public int HighPart;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct DISPLAYCONFIG_DEVICE_INFO_HEADER
        {
            public int type;
            public uint size;
            public LUID adapterId;
            public uint id;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct DISPLAYCONFIG_SDR_WHITE_LEVEL
        {
            public DISPLAYCONFIG_DEVICE_INFO_HEADER header;
            public uint SDRWhiteLevel;
        }

        [StructLayout(LayoutKind.Sequential, Pack = 4)]
        public struct DISPLAYCONFIG_SET_SDR_WHITE_LEVEL
        {
            public DISPLAYCONFIG_DEVICE_INFO_HEADER header;
            public uint SDRWhiteLevel;
            public byte finalValue;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO
        {
            public DISPLAYCONFIG_DEVICE_INFO_HEADER header;
            public uint value;
            public int colorEncoding;
            public uint bitsPerColorChannel;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct DISPLAYCONFIG_TARGET_DEVICE_NAME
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

        [StructLayout(LayoutKind.Sequential)]
        public struct DISPLAYCONFIG_PATH_SOURCE_INFO
        {
            public LUID adapterId;
            public uint id;
            public uint modeInfoIdx;
            public uint statusFlags;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct DISPLAYCONFIG_RATIONAL
        {
            public uint Numerator;
            public uint Denominator;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct DISPLAYCONFIG_PATH_TARGET_INFO
        {
            public LUID adapterId;
            public uint id;
            public uint modeInfoIdx;
            public uint outputTechnology;
            public uint rotation;
            public uint scaling;
            public DISPLAYCONFIG_RATIONAL refreshRate;
            public uint scanLineOrdering;
            public bool targetAvailable;
            public uint statusFlags;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct DISPLAYCONFIG_PATH_INFO
        {
            public DISPLAYCONFIG_PATH_SOURCE_INFO sourceInfo;
            public DISPLAYCONFIG_PATH_TARGET_INFO targetInfo;
            public uint flags;
        }

        [StructLayout(LayoutKind.Explicit, Size = 64)]
        public struct DISPLAYCONFIG_MODE_INFO
        {
            [FieldOffset(0)] public uint infoType;
            [FieldOffset(4)] public uint id;
            [FieldOffset(8)] public LUID adapterId;
        }

        [DllImport("user32.dll")]
        private static extern int GetDisplayConfigBufferSizes(
            uint flags,
            out uint numPathArrayElements,
            out uint numModeInfoArrayElements);

        [DllImport("user32.dll")]
        private static extern int QueryDisplayConfig(
            uint flags,
            ref uint numPathArrayElements,
            [Out] DISPLAYCONFIG_PATH_INFO[] pathArray,
            ref uint numModeInfoArrayElements,
            [Out] DISPLAYCONFIG_MODE_INFO[] modeInfoArray,
            IntPtr currentTopologyId);

        [DllImport("user32.dll")]
        private static extern int DisplayConfigGetDeviceInfo(ref DISPLAYCONFIG_SDR_WHITE_LEVEL requestPacket);

        [DllImport("user32.dll")]
        private static extern int DisplayConfigGetDeviceInfo(ref DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO requestPacket);

        [DllImport("user32.dll")]
        private static extern int DisplayConfigGetDeviceInfo(ref DISPLAYCONFIG_TARGET_DEVICE_NAME requestPacket);

        [DllImport("user32.dll")]
        private static extern int DisplayConfigSetDeviceInfo(ref DISPLAYCONFIG_SET_SDR_WHITE_LEVEL setPacket);

        public static List<MonitorSdrInfo> GetMonitors()
        {
            var list = new List<MonitorSdrInfo>();
            uint pathCount, modeCount;
            if (GetDisplayConfigBufferSizes(QDC_ONLY_ACTIVE_PATHS, out pathCount, out modeCount) != 0 || pathCount == 0)
            {
                return list;
            }

            var paths = new DISPLAYCONFIG_PATH_INFO[pathCount];
            var modes = new DISPLAYCONFIG_MODE_INFO[modeCount];
            if (QueryDisplayConfig(QDC_ONLY_ACTIVE_PATHS, ref pathCount, paths, ref modeCount, modes, IntPtr.Zero) != 0)
            {
                return list;
            }

            var seenTargets = new HashSet<string>();
            for (int i = 0; i < pathCount; i++)
            {
                var p = paths[i];
                string targetKey = string.Format("{0}:{1}:{2}",
                    p.targetInfo.adapterId.HighPart,
                    p.targetInfo.adapterId.LowPart,
                    p.targetInfo.id);
                if (seenTargets.Contains(targetKey)) continue;
                seenTargets.Add(targetKey);

                var namePkt = new DISPLAYCONFIG_TARGET_DEVICE_NAME();
                namePkt.header.type = DISPLAYCONFIG_DEVICE_INFO_GET_TARGET_NAME;
                namePkt.header.size = (uint)Marshal.SizeOf(typeof(DISPLAYCONFIG_TARGET_DEVICE_NAME));
                namePkt.header.adapterId = p.targetInfo.adapterId;
                namePkt.header.id = p.targetInfo.id;
                DisplayConfigGetDeviceInfo(ref namePkt);

                var aciPkt = new DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO();
                aciPkt.header.type = DISPLAYCONFIG_DEVICE_INFO_GET_ADVANCED_COLOR_INFO;
                aciPkt.header.size = (uint)Marshal.SizeOf(typeof(DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO));
                aciPkt.header.adapterId = p.targetInfo.adapterId;
                aciPkt.header.id = p.targetInfo.id;
                int aciErr = DisplayConfigGetDeviceInfo(ref aciPkt);

                var sdrPkt = new DISPLAYCONFIG_SDR_WHITE_LEVEL();
                sdrPkt.header.type = DISPLAYCONFIG_DEVICE_INFO_GET_SDR_WHITE_LEVEL;
                sdrPkt.header.size = (uint)Marshal.SizeOf(typeof(DISPLAYCONFIG_SDR_WHITE_LEVEL));
                sdrPkt.header.adapterId = p.targetInfo.adapterId;
                sdrPkt.header.id = p.targetInfo.id;
                int sdrErr = DisplayConfigGetDeviceInfo(ref sdrPkt);

                string friendly = namePkt.monitorFriendlyDeviceName;
                if (string.IsNullOrWhiteSpace(friendly))
                {
                    friendly = string.Format("显示器 {0}", list.Count + 1);
                }

                var info = new MonitorSdrInfo();
                info.AdapterId = p.targetInfo.adapterId;
                info.TargetId = p.targetInfo.id;
                info.SourceId = p.sourceInfo.id;
                info.FriendlyName = friendly;
                info.HdrSupported = (aciErr == 0) && ((aciPkt.value & 0x1) != 0);
                info.HdrEnabled = (aciErr == 0) && ((aciPkt.value & 0x2) != 0);
                info.RawSdrWhiteLevel = (sdrErr == 0 && sdrPkt.SDRWhiteLevel >= 1000) ? sdrPkt.SDRWhiteLevel : 1000;
                list.Add(info);
            }

            return list;
        }

        public static uint PercentToWhiteLevel(int percent)
        {
            if (percent < 0) percent = 0;
            if (percent > 100) percent = 100;
            return (uint)(1000 + percent * 50);
        }

        public static int PercentToNits(int percent)
        {
            if (percent < 0) percent = 0;
            if (percent > 100) percent = 100;
            return 80 + percent * 4;
        }

        public static int SetMonitorPercent(MonitorSdrInfo monitor, int percent, bool commitFinal)
        {
            uint level = PercentToWhiteLevel(percent);
            int err = SetWhiteLevel(monitor.AdapterId, monitor.TargetId, level, commitFinal);
            if (err == 0)
            {
                monitor.RawSdrWhiteLevel = level;
            }
            return err;
        }

        public static int SetWhiteLevel(LUID adapterId, uint targetId, uint whiteLevel, bool commitFinal)
        {
            var pkt = new DISPLAYCONFIG_SET_SDR_WHITE_LEVEL();
            pkt.header.type = DISPLAYCONFIG_DEVICE_INFO_SET_SDR_WHITE_LEVEL;
            pkt.header.size = (uint)Marshal.SizeOf(typeof(DISPLAYCONFIG_SET_SDR_WHITE_LEVEL));
            pkt.header.adapterId = adapterId;
            pkt.header.id = targetId;
            pkt.SDRWhiteLevel = whiteLevel;
            pkt.finalValue = commitFinal ? (byte)1 : (byte)0;
            return DisplayConfigSetDeviceInfo(ref pkt);
        }
    }

    /// <summary>
    /// Dedicated background worker with latest-value-wins coalescing.
    /// Commits finalValue=1 immediately on single taps (&lt;2ms) and paces
    /// rapid repeats/drags at ~60Hz so DWM never builds a laggy backlog.
    /// </summary>
    public sealed class AsyncBrightnessController : IDisposable
    {
        private struct PendingUpdate
        {
            public DisplayApi.LUID AdapterId;
            public uint TargetId;
            public uint WhiteLevel;
        }

        private readonly object _lock = new object();
        private readonly Dictionary<string, PendingUpdate> _pending = new Dictionary<string, PendingUpdate>();
        private readonly AutoResetEvent _signal = new AutoResetEvent(false);
        private readonly Thread _worker;
        private readonly Action<int> _onError;
        private volatile bool _disposed;

        // Benchmarked on Win11 24H2 + 240Hz HDR display:
        //   final=1 @ 15ms (66Hz): avg 4.06ms, max 50.50ms (severe frame drops)
        //   final=1 @ 33ms (30Hz): avg 1.86ms, p50 0.69ms, max 7.75ms (zero hitching)
        // Single taps after an idle gap always fire immediately with zero sleep.
        private const int MinCommitIntervalMs = 30;
        private volatile bool _forceFlush;

        public long LastEnqueueTimestampUtcTicks { get; private set; }

        public AsyncBrightnessController(Action<int> onError)
        {
            _onError = onError;
            _worker = new Thread(WorkerLoop)
            {
                Name = "HdrSdrBrightnessWorker",
                IsBackground = true,
                Priority = ThreadPriority.AboveNormal
            };
            _worker.Start();
        }

        public void Enqueue(MonitorSdrInfo monitor, int percent)
        {
            if (_disposed || monitor == null || !monitor.HdrEnabled) return;
            if (percent < 0) percent = 0;
            if (percent > 100) percent = 100;

            uint level = DisplayApi.PercentToWhiteLevel(percent);
            monitor.RawSdrWhiteLevel = level;
            LastEnqueueTimestampUtcTicks = DateTime.UtcNow.Ticks;

            lock (_lock)
            {
                _pending[monitor.Key] = new PendingUpdate
                {
                    AdapterId = monitor.AdapterId,
                    TargetId = monitor.TargetId,
                    WhiteLevel = level
                };
            }
            _signal.Set();
        }

        /// <summary>
        /// Bypass pacing sleep so the very last value on key release / drag end commits immediately.
        /// </summary>
        public void Flush()
        {
            if (_disposed) return;
            _forceFlush = true;
            _signal.Set();
        }

        private void WorkerLoop()
        {
            var batch = new List<PendingUpdate>(4);
            var sw = Stopwatch.StartNew();
            long lastCommitMs = -MinCommitIntervalMs;

            while (!_disposed)
            {
                _signal.WaitOne();
                if (_disposed) break;

                while (!_disposed)
                {
                    bool flushNow = _forceFlush;
                    if (flushNow)
                    {
                        _forceFlush = false;
                    }
                    else
                    {
                        long elapsed = sw.ElapsedMilliseconds - lastCommitMs;
                        if (elapsed < MinCommitIntervalMs)
                        {
                            int waitMs = (int)(MinCommitIntervalMs - elapsed);
                            if (waitMs > 0) Thread.Sleep(waitMs);
                            if (_disposed) break;
                        }
                    }

                    batch.Clear();
                    lock (_lock)
                    {
                        if (_pending.Count == 0) break;
                        foreach (var kv in _pending)
                        {
                            batch.Add(kv.Value);
                        }
                        _pending.Clear();
                    }

                    for (int i = 0; i < batch.Count; i++)
                    {
                        var item = batch[i];
                        int err = DisplayApi.SetWhiteLevel(item.AdapterId, item.TargetId, item.WhiteLevel, true);
                        if (err != 0 && _onError != null)
                        {
                            _onError(err);
                        }
                    }

                    lastCommitMs = sw.ElapsedMilliseconds;
                }
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _signal.Set();
            try { _worker.Join(200); } catch { }
            try { _signal.Close(); } catch { }
        }
    }
}
