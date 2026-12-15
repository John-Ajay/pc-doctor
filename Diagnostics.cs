using System;
using System.Collections.Generic;
using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using System.Xml.Linq;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace PcDoctor
{
    internal sealed class BatteryReading
    {
        public bool NoBattery, Charging, PluggedIn;
        public int? Percent;
        public string StatusText
        {
            get { return Percent.HasValue ? Percent.Value + "%" : NoBattery ? "No battery" : "Unavailable"; }
        }
    }

    internal sealed class Snapshot
    {
        public string Model, Windows, Architecture, Processor, Graphics, Memory, Board, Bios;
        public string Storage, Battery, BatteryDetail, Charge;
        public DateTime Captured;
    }

    internal sealed class Update
    {
        public string Key, Title, Detail;
    }

    internal sealed class Inspection
    {
        public string Name, Compatibility, Signature, Defender;
    }

    internal static class Diagnostics
    {
        public const string Unknown = "Unavailable";
        private const uint UnknownCapacity = uint.MaxValue;
        private const string BiosKey = @"HARDWARE\DESCRIPTION\System\BIOS";
        private const string WindowsKey = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion";

        private static List<Dictionary<string, object>> Query(string scope, string table, string fields, string filter = "")
        {
            var rows = new List<Dictionary<string, object>>();
            string[] names = fields.Split(',');
            try
            {
                using (var search = new ManagementObjectSearcher(scope, "SELECT " + fields + " FROM " + table + filter))
                using (var results = search.Get())
                {
                    foreach (ManagementObject row in results)
                    using (row)
                        rows.Add(names.ToDictionary(name => name, name => row[name]));
                }
            }
            catch (ManagementException) { }
            catch (UnauthorizedAccessException) { }
            catch (COMException) { }
            return rows;
        }

        private static List<Dictionary<string, object>> Cim(string table, string fields, string filter = "")
        {
            return Query(@"root\CIMV2", table, fields, filter);
        }

        private static string StringValue(Dictionary<string, object> row, string name)
        {
            return row == null ? "" : Convert.ToString(row[name], CultureInfo.InvariantCulture).Trim();
        }

        private static string Join(params string[] values)
        {
            var actual = values.Where(value => !String.IsNullOrWhiteSpace(value)).Distinct().ToArray();
            return actual.Length == 0 ? Unknown : String.Join(" · ", actual);
        }

        private static ulong Number(Dictionary<string, object> row, string column)
        {
            ulong result;
            return UInt64.TryParse(StringValue(row, column), out result) ? result : 0;
        }

        private static string Gib(ulong bytes)
        {
            return (bytes / 1073741824d).ToString("0.#") + " GiB";
        }

        public static Snapshot Read()
        {
            var computer = Cim("Win32_ComputerSystem", "Manufacturer,Model,TotalPhysicalMemory").FirstOrDefault();
            var os = Cim("Win32_OperatingSystem", "Caption,BuildNumber").FirstOrDefault();
            var board = Cim("Win32_BaseBoard", "Manufacturer,Product").FirstOrDefault();
            var bios = Cim("Win32_BIOS", "SMBIOSBIOSVersion").FirstOrDefault();
            var disks = Cim("Win32_LogicalDisk", "DeviceID,Size,FreeSpace", " WHERE DriveType=3");
            var storage = disks.Where(row => Number(row, "Size") > 0).Select(row =>
                StringValue(row, "DeviceID") + "  " + (row["FreeSpace"] == null ? "free space unavailable" :
                Gib(Number(row, "FreeSpace")) + " free") + " / " + Gib(Number(row, "Size"))).ToArray();
            ulong memory = Number(computer, "TotalPhysicalMemory");
            var memoryStatus = new MemoryStatus { Length = (uint)Marshal.SizeOf(typeof(MemoryStatus)) };
            if (memory == 0 && GlobalMemoryStatusEx(ref memoryStatus)) memory = memoryStatus.TotalPhysical;
            var result = new Snapshot
            {
                Model = Join(StringValue(computer, "Manufacturer"), StringValue(computer, "Model")),
                Windows = Join(StringValue(os, "Caption"), os == null ? "" : "Build " + StringValue(os, "BuildNumber")),
                Architecture = NativeArchitecture(),
                Processor = Join(Cim("Win32_Processor", "Name,NumberOfCores,NumberOfLogicalProcessors")
                    .Select(row => StringValue(row, "Name") + " (" + StringValue(row, "NumberOfCores") +
                        " cores / " + StringValue(row, "NumberOfLogicalProcessors") + " threads)").ToArray()),
                Graphics = Join(Cim("Win32_VideoController", "Name").Select(row => StringValue(row, "Name")).ToArray()),
                Memory = memory > 0 ? Gib(memory) : Unknown,
                Board = Join(StringValue(board, "Manufacturer"), StringValue(board, "Product")),
                Bios = Join(StringValue(bios, "SMBIOSBIOSVersion")),
                Storage = storage.Length == 0 ? Unknown : String.Join(Environment.NewLine, storage),
                Captured = DateTime.Now
            };
            if (result.Model == Unknown)
                result.Model = Join(RegistryText(BiosKey, "SystemManufacturer"), RegistryText(BiosKey, "SystemProductName"));
            if (result.Windows == Unknown)
            {
                int build = WindowsBuild();
                result.Windows = build == 0 ? Unknown : Join(build >= 22000 ? "Windows 11" : "Windows 10",
                    RegistryText(WindowsKey, "EditionID"), "Build " + build);
            }
            if (result.Processor == Unknown)
                result.Processor = Join(RegistryText(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0", "ProcessorNameString"));
            if (result.Graphics == Unknown) result.Graphics = DisplayAdapters();
            if (result.Board == Unknown)
                result.Board = Join(RegistryText(BiosKey, "BaseBoardManufacturer"), RegistryText(BiosKey, "BaseBoardProduct"));
            if (result.Bios == Unknown) result.Bios = Join(RegistryText(BiosKey, "BIOSVersion"));
            if (result.Storage == Unknown)
            {
                var volumes = new List<string>();
                foreach (var drive in DriveInfo.GetDrives())
                {
                    try
                    {
                        if (drive.DriveType == DriveType.Fixed && drive.IsReady)
                            volumes.Add(drive.Name + "  " + Gib((ulong)drive.AvailableFreeSpace) + " free / " + Gib((ulong)drive.TotalSize));
                    }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
                if (volumes.Count > 0) result.Storage = String.Join(Environment.NewLine, volumes);
            }
            ReadBattery(result);
            return result;
        }

        private static string RegistryText(string path, string name)
        {
            try
            {
                using (var key = Registry.LocalMachine.OpenSubKey(path, false))
                    return key == null ? "" : Convert.ToString(key.GetValue(name), CultureInfo.InvariantCulture).Trim();
            }
            catch (System.Security.SecurityException) { return ""; }
            catch (UnauthorizedAccessException) { return ""; }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MemoryStatus
        {
            public uint Length, Load;
            public ulong TotalPhysical, AvailablePhysical, TotalPage, AvailablePage, TotalVirtual, AvailableVirtual, ExtendedVirtual;
        }

        [DllImport("kernel32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct DisplayDevice
        {
            public int Size;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Description;
            public int Flags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceId;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceKey;
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool EnumDisplayDevices(string device, uint index, ref DisplayDevice output, uint flags);

        private static string DisplayAdapters()
        {
            var adapters = new List<string>();
            for (uint i = 0; i < 64; i++)
            {
                var info = new DisplayDevice { Size = Marshal.SizeOf(typeof(DisplayDevice)) };
                if (!EnumDisplayDevices(null, i, ref info, 0)) break;
                if ((info.Flags & 8) == 0) adapters.Add(info.Description);
            }
            return Join(adapters.ToArray());
        }

        private static void ReadBattery(Snapshot result)
        {
            const string scope = @"root\WMI";
            var staticRows = Query(scope, "BatteryStaticData", "InstanceName,DesignedCapacity", " WHERE Active=TRUE");
            var fullRows = Query(scope, "BatteryFullChargedCapacity", "InstanceName,FullChargedCapacity", " WHERE Active=TRUE");
            BatteryReading power = ReadBatteryStatus();
            bool noBattery = power.NoBattery;
            result.Charge = power.StatusText + (power.Percent.HasValue && power.Charging ? " · Charging" :
                power.Percent.HasValue && power.PluggedIn ? " · Plugged in" : "");
            var estimates = new List<string>();
            foreach (var design in staticRows)
            {
                string instance = StringValue(design, "InstanceName");
                var full = fullRows.FirstOrDefault(row => String.Equals(
                    StringValue(row, "InstanceName"), instance, StringComparison.OrdinalIgnoreCase));
                ulong designed = Number(design, "DesignedCapacity");
                ulong charged = Number(full, "FullChargedCapacity");
                if (instance.Length == 0 || designed == 0 || charged == 0 ||
                    designed == UnknownCapacity || charged == UnknownCapacity)
                    continue;
                estimates.Add(((double)charged / designed).ToString("P0") +
                    " health · " + charged.ToString("N0") + " / " + designed.ToString("N0") + " mWh");
            }
            if (estimates.Count == 0 && !noBattery) estimates = NativeBattery.Estimates();
            result.Battery = estimates.Count > 0 ? "Capacity estimate" :
                noBattery ? "No system battery" : "Health unavailable";
            result.BatteryDetail = estimates.Count > 0 ? String.Join(Environment.NewLine, estimates) :
                noBattery ? "Windows reports no system battery." : "Windows did not provide both battery capacity readings.";
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct PowerStatus
        {
            public byte Ac, BatteryFlags, BatteryPercent, SystemStatus;
            public uint BatteryLifeSeconds, FullLifeSeconds;
        }

        [DllImport("kernel32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetSystemPowerStatus(out PowerStatus status);

        internal static BatteryReading ReadBatteryStatus()
        {
            var reading = new BatteryReading();
            PowerStatus status;
            if (!GetSystemPowerStatus(out status)) return reading;
            reading.NoBattery = status.BatteryFlags != 255 && (status.BatteryFlags & 128) != 0;
            reading.Charging = status.BatteryFlags != 255 && (status.BatteryFlags & 8) != 0;
            reading.PluggedIn = status.Ac == 1;
            if (!reading.NoBattery && status.BatteryPercent <= 100) reading.Percent = status.BatteryPercent;
            return reading;
        }

        // Native architecture, including when Windows is emulating this process.
        [StructLayout(LayoutKind.Sequential)]
        private struct SystemInfo
        {
            public ushort Architecture, Reserved;
            public uint PageSize;
            public IntPtr Minimum, Maximum, ProcessorMask;
            public uint ProcessorCount, ProcessorType, AllocationGranularity;
            public ushort ProcessorLevel, ProcessorRevision;
        }

        [DllImport("kernel32.dll")]
        private static extern void GetNativeSystemInfo(out SystemInfo info);

        [DllImport("kernel32.dll")]
        private static extern IntPtr GetCurrentProcess();

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool IsWow64Process2(IntPtr process, out ushort processMachine, out ushort nativeMachine);

        internal static string NativeArchitecture()
        {
            try
            {
                ushort process, native;
                if (IsWow64Process2(GetCurrentProcess(), out process, out native))
                {
                    if (native == 0x014c) return "x86";
                    if (native == 0x8664) return "x64";
                    if (native == 0xaa64) return "Arm64";
                }
            }
            catch (EntryPointNotFoundException) { }
            SystemInfo info;
            GetNativeSystemInfo(out info);
            switch (info.Architecture)
            {
                case 0: return "x86";
                case 9: return "x64";
                case 12: return "Arm64";
                default: return Unknown;
            }
        }

        internal static int WindowsBuild()
        {
            int build;
            if (Int32.TryParse(RegistryText(WindowsKey, "CurrentBuildNumber"), out build)) return build;
            var win = Cim("Win32_OperatingSystem", "BuildNumber").FirstOrDefault();
            return (int)Number(win, "BuildNumber");
        }

        public static List<Update> CheckUpdates()
        {
            object session = null, searcher = null, result = null, updates = null;
            try
            {
                session = Activator.CreateInstance(Type.GetTypeFromProgID("Microsoft.Update.Session", true));
                ((dynamic)session).ClientApplicationID = "PC Doctor";
                searcher = ((dynamic)session).CreateUpdateSearcher();
                ((dynamic)searcher).CanAutomaticallyUpgradeService = false;
                ((dynamic)searcher).Online = true;
                result = ((dynamic)searcher).Search("IsInstalled=0 and IsHidden=0");
                if ((int)((dynamic)result).ResultCode != 2)
                    throw new InvalidOperationException("Windows Update did not finish the search successfully.");
                updates = ((dynamic)result).Updates;
                var entries = new List<Update>();
                int count = ((dynamic)updates).Count;
                for (int i = 0; i < count; i++)
                {
                    object item = ((dynamic)updates).Item(i), identity = null, behavior = null;
                    try
                    {
                        identity = ((dynamic)item).Identity;
                        behavior = ((dynamic)item).InstallationBehavior;
                        int restart = (int)((dynamic)behavior).RebootBehavior;
                        entries.Add(new Update
                        {
                            Key = (string)((dynamic)identity).UpdateID + ":" + (int)((dynamic)identity).RevisionNumber,
                            Title = ((dynamic)item).Title,
                            Detail = restart == 1 ? "Restart required after installation" :
                                restart == 2 ? "May require a restart after installation" : "No restart expected"
                        });
                    }
                    finally { Release(behavior); Release(identity); Release(item); }
                }
                return entries;
            }
            finally { Release(updates); Release(result); Release(searcher); Release(session); }
        }

        private static void Release(object value)
        {
            if (value != null && Marshal.IsComObject(value))
                Marshal.ReleaseComObject(value);
        }

        public static Inspection Inspect(string path)
        {
            string type = Path.GetExtension(path).ToLowerInvariant();
            if (type != ".exe" && type != ".msi")
                throw new IOException("Choose an EXE or MSI installer.");
            var drive = new DriveInfo(Path.GetPathRoot(path));
            if (drive.DriveType == DriveType.Network || path.StartsWith(@"\\", StringComparison.Ordinal))
                throw new IOException("Choose an installer on a local drive.");

            // Keep a shared read handle open for the complete inspection so the file cannot be replaced mid-check.
            using (var file = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                string arch = type == ".exe" ? ReadPeArchitecture(file) : ReadMsiArchitecture(path);
                return new Inspection
                {
                    Name = Path.GetFileName(path),
                    Compatibility = Compatibility(arch, NativeArchitecture(), WindowsBuild(), type == ".msi"),
                    Signature = Authenticode.Check(path),
                    Defender = DefenderHistory(path)
                };
            }
        }

        internal static string ReadPeArchitecture(Stream stream)
        {
            using (var reader = new BinaryReader(stream, Encoding.UTF8, true))
            {
                if (stream.Length < 64 || reader.ReadUInt16() != 0x5a4d) return Unknown;
                stream.Position = 60;
                int offset = reader.ReadInt32();
                if (offset < 64 || offset > stream.Length - 26) return Unknown;
                stream.Position = offset;
                if (reader.ReadUInt32() != 0x00004550) return Unknown;
                ushort machine = reader.ReadUInt16();
                stream.Position = offset + 20L;
                ushort optionalSize = reader.ReadUInt16();
                ushort flags = reader.ReadUInt16();
                ushort magic = reader.ReadUInt16();
                if (optionalSize < 2 || offset + 24L + optionalSize > stream.Length ||
                    (flags & 2) == 0 || (flags & 0x2000) != 0 || (magic != 0x10b && magic != 0x20b))
                    return Unknown;
                switch (machine)
                {
                    case 0x014c: return "x86";
                    case 0x8664: return "x64";
                    case 0xaa64: return "Arm64";
                    case 0x01c4: return "Arm";
                    case 0x0200: return "Itanium";
                    default: return Unknown;
                }
            }
        }

        [DllImport("msi.dll", CharSet = CharSet.Unicode)]
        private static extern uint MsiGetSummaryInformation(IntPtr database, string path, uint updateCount, out uint summary);

        [DllImport("msi.dll", CharSet = CharSet.Unicode)]
        private static extern uint MsiSummaryInfoGetProperty(uint summary, uint property, out uint type,
            IntPtr integer, IntPtr time, StringBuilder value, ref uint length);

        [DllImport("msi.dll")]
        private static extern uint MsiCloseHandle(uint handle);

        private static string ReadMsiArchitecture(string path)
        {
            uint handle;
            if (MsiGetSummaryInformation(IntPtr.Zero, path, 0, out handle) != 0) return Unknown;
            try
            {
                uint length = 256, type;
                var buffer = new StringBuilder((int)length);
                if (MsiSummaryInfoGetProperty(handle, 7, out type, IntPtr.Zero, IntPtr.Zero, buffer, ref length) != 0 ||
                    type != 30)
                    return Unknown;
                switch (buffer.ToString().Split(';')[0].Trim().ToUpperInvariant())
                {
                    case "":
                    case "INTEL": return "x86";
                    case "X64": return "x64";
                    case "ARM64": return "Arm64";
                    case "ARM": return "Arm";
                    case "INTEL64": return "Itanium";
                    default: return Unknown;
                }
            }
            finally { MsiCloseHandle(handle); }
        }

        internal static string Compatibility(string installer, string pc, int build, bool msi)
        {
            if (installer == Unknown || pc == Unknown)
                return "Inconclusive. Could not identify the installer or Windows architecture.";
            string context = installer + " installer · " + pc + " Windows.";
            if (installer == pc || (installer == "x86" && pc == "x64"))
                return "Architecture looks compatible. " + context;
            if (installer == "x86" && pc == "Arm64")
                return "May run under Windows emulation. " + context;
            if (installer == "x64" && pc == "Arm64" && !msi)
            {
                if (build >= 22000) return "May run under Windows 11 emulation. " + context;
                if (build == 0) return "Check the Windows version. x64 emulation requires Windows 11 on Arm.";
            }
            return "Likely architecture mismatch. " + context + " Check for a matching build from the publisher.";
        }

        private static string DefenderHistory(string path)
        {
            // Pass exact paths to the event service. Unrelated event contents never enter the app.
            string[] values = path.IndexOf('\'') < 0
                ? new[] { "'" + path + "'", "'file:_" + path + "'" }
                : new[] { "\"" + path + "\"", "\"file:_" + path + "\"" };
            string filter = "*[System[(EventID=1116 or EventID=1006)] and EventData[" +
                String.Join(" or ", values.Select(value => "Data[@Name='Path']=" + value)) + "]]";
            try
            {
                var query = new EventLogQuery("Microsoft-Windows-Windows Defender/Operational", PathType.LogName, filter)
                    { ReverseDirection = true };
                using (var reader = new EventLogReader(query))
                using (var match = reader.ReadEvent())
                {
                    if (match == null) return "No exact path match in Defender's local history. No malware scan was run.";
                    var document = XDocument.Parse(match.ToXml());
                    var field = document.Descendants().FirstOrDefault(node =>
                        node.Name.LocalName == "Data" && (string)node.Attribute("Name") == "Threat Name");
                    return "Defender previously flagged this path" + (field == null ? "." : ": " + field.Value + ".") +
                        " Open Windows Security to review. The file at this path may have changed.";
                }
            }
            catch (EventLogException) { return "Defender history is unavailable for this check."; }
            catch (UnauthorizedAccessException) { return "Windows denied access to Defender history."; }
        }
    }

    internal static class NativeBattery
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct InterfaceData
        {
            public uint Length;
            public Guid Class;
            public uint Flags;
            public IntPtr Reserved;
        }

        [DllImport("setupapi.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr SetupDiGetClassDevs(ref Guid type, string enumerator, IntPtr window, uint flags);
        [DllImport("setupapi.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetupDiEnumDeviceInterfaces(IntPtr devices, IntPtr device, ref Guid type,
            uint index, ref InterfaceData data);
        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr devices, ref InterfaceData data,
            IntPtr detail, int detailSize, out int required, IntPtr device);
        [DllImport("setupapi.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetupDiDestroyDeviceInfoList(IntPtr devices);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern SafeFileHandle CreateFile(string path, uint access, uint share, IntPtr security,
            uint disposition, uint flags, IntPtr template);
        [DllImport("kernel32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool DeviceIoControl(SafeFileHandle file, uint code, byte[] input, int inputSize,
            [Out] byte[] output, int outputSize, out int returned, IntPtr overlapped);

        public static List<string> Estimates()
        {
            var result = new List<string>();
            var type = new Guid("72631e54-78a4-11d0-bcf7-00aa00b7b32a");
            IntPtr devices = SetupDiGetClassDevs(ref type, null, IntPtr.Zero, 0x12); // present device interfaces
            if (devices == new IntPtr(-1)) return result;
            try
            {
                for (uint index = 0; index < 64; index++)
                {
                    var entry = new InterfaceData { Length = (uint)Marshal.SizeOf(typeof(InterfaceData)) };
                    if (!SetupDiEnumDeviceInterfaces(devices, IntPtr.Zero, ref type, index, ref entry))
                    {
                        if (Marshal.GetLastWin32Error() == 259) break;
                        continue;
                    }
                    int size;
                    SetupDiGetDeviceInterfaceDetail(devices, ref entry, IntPtr.Zero, 0, out size, IntPtr.Zero);
                    if (size < 8 || size > 65536) continue;
                    var detail = Marshal.AllocHGlobal(size);
                    try
                    {
                        Marshal.WriteInt32(detail, IntPtr.Size == 8 ? 8 : 6);
                        if (!SetupDiGetDeviceInterfaceDetail(devices, ref entry, detail, size, out size, IntPtr.Zero)) continue;
                        string estimate = Query(Marshal.PtrToStringUni(IntPtr.Add(detail, 4)));
                        if (estimate != null) result.Add(estimate);
                    }
                    finally { Marshal.FreeHGlobal(detail); }
                }
            }
            finally { SetupDiDestroyDeviceInfoList(devices); }
            return result;
        }

        private static string Query(string path)
        {
            using (var battery = CreateFile(path, 0x80000000, 3, IntPtr.Zero, 3, 0x80, IntPtr.Zero))
            {
                if (battery.IsInvalid) return null;
                const uint queryTag = 0x294040, queryInformation = 0x294044;
                var tag = new byte[4];
                int returned;
                if (!DeviceIoControl(battery, queryTag, new byte[4], 4, tag, tag.Length, out returned, IntPtr.Zero) ||
                    returned != 4 || BitConverter.ToUInt32(tag, 0) == 0) return null;
                var input = new byte[12]; // tag, BatteryInformation level (0), at-rate (0)
                Buffer.BlockCopy(tag, 0, input, 0, 4);
                var info = new byte[36];
                if (!DeviceIoControl(battery, queryInformation, input, input.Length, info, info.Length, out returned, IntPtr.Zero) ||
                    returned < 36) return null;
                uint flags = BitConverter.ToUInt32(info, 0);
                uint design = BitConverter.ToUInt32(info, 12);
                uint full = BitConverter.ToUInt32(info, 16);
                if ((flags & 0x80000000) == 0 || (flags & 0x20000000) != 0 ||
                    design == 0 || full == 0 || design == uint.MaxValue || full == uint.MaxValue) return null;
                string unit = (flags & 0x40000000) == 0 ? " mWh" : " (relative units)";
                return ((double)full / design).ToString("P0") + " health · " + full.ToString("N0") +
                    " / " + design.ToString("N0") + unit;
            }
        }
    }

    internal static class Authenticode
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct FileInfo
        {
            public uint Size;
            [MarshalAs(UnmanagedType.LPWStr)] public string Path;
            public IntPtr File, Subject;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct TrustData
        {
            public uint Size;
            public IntPtr PolicyData, SipData;
            public uint UiChoice, RevocationChecks, UnionChoice;
            public IntPtr File;
            public uint StateAction;
            public IntPtr State, Url;
            public uint ProviderFlags, UiContext;
            public IntPtr SignatureSettings;
        }

        [DllImport("wintrust.dll", ExactSpelling = true)]
        private static extern uint WinVerifyTrust(IntPtr hwnd, ref Guid action, ref TrustData data);

        public static string Check(string path)
        {
            var file = new FileInfo { Size = (uint)Marshal.SizeOf(typeof(FileInfo)), Path = path };
            IntPtr pointer = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(FileInfo)));
            try
            {
                Marshal.StructureToPtr(file, pointer, false);
                var verify = new Guid("00AAC56B-CD44-11D0-8CC2-00C04FC295EE");
                var data = new TrustData
                {
                    Size = (uint)Marshal.SizeOf(typeof(TrustData)), UiChoice = 2, UnionChoice = 1,
                    File = pointer, StateAction = 1, ProviderFlags = 0x1000 | 0x10
                };
                uint status;
                try { status = WinVerifyTrust(new IntPtr(-1), ref verify, ref data); }
                finally
                {
                    data.StateAction = 2;
                    WinVerifyTrust(new IntPtr(-1), ref verify, ref data);
                }
                if (status == 0) return "Windows verified the signature offline. Online revocation was not checked.";
                if (status == 0x800b0100) return "Windows found no verifiable embedded signature.";
                if (status == 0x80096010) return "Signature mismatch. The signed file contents did not match.";
                return "Windows could not verify trust offline (0x" + status.ToString("X8") + ").";
            }
            finally
            {
                Marshal.DestroyStructure(pointer, typeof(FileInfo));
                Marshal.FreeHGlobal(pointer);
            }
        }
    }

    internal static class OfflineChat
    {
        public static string Answer(string question, Snapshot pc, List<Update> updates, Inspection report, string previous = "")
        {
            string text = question.ToLowerInvariant();
            if (Regex.IsMatch(text, @"\b(keylogg\w*|malware|virus|trojan|safe|signature|defender|installer|compatible|install)\b"))
            {
                if (report == null)
                    return "Open Installer check and choose a local EXE or MSI. I can explain the architecture, signature, and Defender history. A clean-looking report cannot rule out a keylogger.";
                return report.Name + "\r\n" + report.Compatibility + "\r\n" + report.Signature + "\r\n" +
                    report.Defender + "\r\nA signature or empty history cannot rule out a keylogger.";
            }
            if (Regex.IsMatch(text, @"\b(update\w*|patch\w*|restart|reboot)\b"))
            {
                if (updates == null) return "Open Update inbox and choose Check now to search Windows Update. I can explain the results after the check finishes.";
                if (updates.Count == 0) return "Windows Update reported no available updates at the last completed check.";
                return updates.Count + " update(s) at the last completed check.\r\n" +
                    String.Join("\r\n", updates.Take(4).Select(update => "• " + update.Title + " — " + update.Detail));
            }
            if (pc == null) return "The PC readings are not available yet. Use Refresh specs on the Overview and try again.";
            if (Regex.IsMatch(text, @"\b(battery|charg\w*|drain\w*|unplug\w*)\b") ||
                (Regex.IsMatch(text, @"\b(good|bad|last|replace|mean|normal)\b") &&
                 Regex.IsMatch(previous, @"\b(battery|charg\w*|drain\w*)\b", RegexOptions.IgnoreCase)))
                return pc.Battery + " · Current charge " + pc.Charge + "\r\n" + pc.BatteryDetail +
                    "\r\nCapacity compares what the battery holds at full charge with its original capacity. Runtime also depends on workload and screen brightness.";
            if (Regex.IsMatch(text, @"\b(storage|space|ssd|hdd|disk|drive)\b"))
                return "Windows reports this free space on fixed drives:\r\n" + pc.Storage +
                    "\r\nFree space measures space available for files. It does not measure drive health.";
            if (Regex.IsMatch(text, @"\b(ram|memory)\b"))
                return "Windows reports " + pc.Memory + " of usable physical memory. To confirm upgrade capacity, check the specifications for " + pc.Model + ".";
            if (Regex.IsMatch(text, @"\b(graphic\w*|gpu|video)\b")) return "Graphics reported by Windows: " + pc.Graphics;
            if (Regex.IsMatch(text, @"\b(cpu|processor|cores)\b")) return "Processor: " + pc.Processor;
            if (Regex.IsMatch(text, @"\b(board|motherboard|firmware|bios)\b")) return "Board: " + pc.Board + "\r\nBIOS: " + pc.Bios;
            if (Regex.IsMatch(text, @"\b(windows|architecture|version)\b")) return pc.Windows + " · " + pc.Architecture;
            if (Regex.IsMatch(text, @"\b(spec\w*|hardware|model|computer|pc)\b"))
                return pc.Model + "\r\n" + pc.Windows + " · " + pc.Architecture + "\r\n" + pc.Processor +
                    "\r\nMemory: " + pc.Memory + "\r\nGraphics: " + pc.Graphics;
            return "I can answer questions about this PC's specs, battery, storage, Windows updates, and the most recent installer report. Try “How healthy is my battery?” or “What updates are waiting?”";
        }
    }
}
