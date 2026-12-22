using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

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
            var pkt = new DISPLAYCONFIG_SET_SDR_WHITE_LEVEL();
            pkt.header.type = DISPLAYCONFIG_DEVICE_INFO_SET_SDR_WHITE_LEVEL;
            pkt.header.size = (uint)Marshal.SizeOf(typeof(DISPLAYCONFIG_SET_SDR_WHITE_LEVEL));
            pkt.header.adapterId = monitor.AdapterId;
            pkt.header.id = monitor.TargetId;
            pkt.SDRWhiteLevel = level;
            pkt.finalValue = commitFinal ? (byte)1 : (byte)0;

            int err = DisplayConfigSetDeviceInfo(ref pkt);
            if (err == 0)
            {
                monitor.RawSdrWhiteLevel = level;
            }
            return err;
        }
    }
}
