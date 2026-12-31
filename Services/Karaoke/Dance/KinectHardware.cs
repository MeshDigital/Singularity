#pragma warning disable CA1416 // Read checks for Windows first
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace Singularity.Services.Karaoke.Dance;

/// <summary>What Windows knows about the Kinect V2, without starting it.</summary>
/// <param name="RuntimeVersion">Of the installed Kinect runtime; null when there is none.</param>
/// <param name="Connected">Windows sees a Kinect V2 on a USB port.</param>
/// <param name="DriverWorks">Windows runs the Kinect's driver without a problem.</param>
/// <param name="DriverProblem">Device Manager's problem code; 0 when there is none, or no driver at all.</param>
/// <param name="Usb3">The connection runs at USB 3 speed; null when Windows wouldn't say.</param>
/// <param name="ServiceRuns">The Kinect Monitor service, which starts the sensor for every program, is running.</param>
public sealed record KinectFacts(bool IsWindows, string? RuntimeVersion, bool Connected, bool DriverWorks, int DriverProblem, string? DriverVersion, bool? Usb3, bool ServiceRuns);

/// <summary>Asks Windows about the Kinect: the runtime's file, the device list, and the USB hub for the speed. Reads only, needs no administrator.</summary>
public static class KinectHardware
{
    /// <summary>USB numbers of the sensor: Kinect for Windows V2, and the Xbox One Kinect on its PC adapter.</summary>
    private static readonly string[] SensorIds = { @"USB\VID_045E&PID_02C4", @"USB\VID_045E&PID_02D8" };

    public static KinectFacts Read()
    {
        if (!OperatingSystem.IsWindows()) return new KinectFacts(false, null, false, false, 0, null, null, false);
        string dll = Path.Combine(Environment.SystemDirectory, "Kinect20.dll");
        string? runtime = File.Exists(dll) ? FileVersionInfo.GetVersionInfo(dll).FileVersion ?? "2" : null;

        var devices = PresentUsbDevices().Where(d => SensorIds.Any(s => d.StartsWith(s, StringComparison.OrdinalIgnoreCase))).ToList();
        // The sensor itself, and its parts: the first (MI_00) is the camera, which has Microsoft's Kinect driver.
        string? sensor = devices.FirstOrDefault(d => !d.Contains("&MI_", StringComparison.OrdinalIgnoreCase));
        string? camera = devices.FirstOrDefault(d => d.Contains("&MI_00", StringComparison.OrdinalIgnoreCase)) ?? sensor;
        bool works = false;
        int problem = 0;
        string? driver = null;
        if (camera is not null && CM_Locate_DevNodeW(out uint node, camera, 0) == 0)
        {
            string? service = Text(node, DeviceService);
            if (CM_Get_DevNode_Status(out uint status, out uint code, node, 0) == 0 && (status & HasProblem) != 0) problem = (int)code;
            works = problem == 0 && string.Equals(service, "KinectSensor", StringComparison.OrdinalIgnoreCase);
            if (works) driver = Text(node, DriverVersion);
        }
        return new KinectFacts(true, runtime, devices.Count > 0, works, problem, driver, sensor is null ? null : IsUsb3(sensor), IsRunning("KinectMonitor"));
    }

    private static bool IsRunning(string name)
    {
        var found = Process.GetProcessesByName(name);
        foreach (var p in found) p.Dispose();
        return found.Length > 0;
    }

    private static string[] PresentUsbDevices()
    {
        const uint enumeratorAndPresent = 0x1 | 0x100;
        if (CM_Get_Device_ID_List_SizeW(out uint size, "USB", enumeratorAndPresent) != 0 || size == 0) return Array.Empty<string>();
        var list = new char[size];
        return CM_Get_Device_ID_ListW("USB", list, size, enumeratorAndPresent) != 0 ? Array.Empty<string>()
            : new string(list).Split('\0', StringSplitOptions.RemoveEmptyEntries);
    }

    /// <summary>Asks the hub the sensor is plugged into how fast that port runs.</summary>
    private static bool? IsUsb3(string sensor)
    {
        if (CM_Locate_DevNodeW(out uint node, sensor, 0) != 0 || Number(node, DeviceAddress) is not { } port || CM_Get_Parent(out uint hub, node, 0) != 0) return null;
        var id = new char[256];
        if (CM_Get_Device_IDW(hub, id, (uint)id.Length, 0) != 0) return null;
        string hubId = new string(id).TrimEnd('\0');
        var kind = UsbHub;
        if (CM_Get_Device_Interface_List_SizeW(out uint size, ref kind, hubId, 0) != 0 || size <= 1) return null;
        var path = new char[size];
        if (CM_Get_Device_Interface_ListW(ref kind, hubId, path, size, 0) != 0) return null;
        string hubPath = new string(path).Split('\0')[0];
        if (hubPath.Length == 0) return null;

        const uint genericWrite = 0x40000000, shareWrite = 2, openExisting = 3, connectionInformationExV2 = 0x22045C;
        using var handle = CreateFileW(hubPath, genericWrite, shareWrite, IntPtr.Zero, openExisting, 0, IntPtr.Zero);
        if (handle.IsInvalid) return null;
        var info = new UsbConnection { Port = port, Length = 16, Protocols = 4 /* USB 3 */ };
        if (!DeviceIoControl(handle, connectionInformationExV2, ref info, 16, ref info, 16, out _, IntPtr.Zero)) return null;
        return (info.Flags & 1) != 0; // running at SuperSpeed or faster
    }

    private static string? Text(uint node, PropertyKey key)
    {
        var data = new byte[512];
        uint size = (uint)data.Length;
        return CM_Get_DevNode_PropertyW(node, ref key, out _, data, ref size, 0) == 0
            ? System.Text.Encoding.Unicode.GetString(data, 0, (int)size).TrimEnd('\0') : null;
    }

    private static uint? Number(uint node, PropertyKey key)
    {
        var data = new byte[4];
        uint size = 4;
        return CM_Get_DevNode_PropertyW(node, ref key, out _, data, ref size, 0) == 0 && size == 4 ? BitConverter.ToUInt32(data) : null;
    }

    private const uint HasProblem = 0x400;
    private static readonly Guid UsbHub = new("f18a0e88-c30c-11d0-8815-00a0c906bed8");
    private static readonly PropertyKey DeviceService = new(new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), 6);
    private static readonly PropertyKey DeviceAddress = new(new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), 30);
    private static readonly PropertyKey DriverVersion = new(new Guid("a8b865dd-2e3d-4094-ad97-e593a70c75d6"), 3);

    [StructLayout(LayoutKind.Sequential)]
    private struct PropertyKey(Guid group, uint id)
    {
        public Guid Group = group;
        public uint Id = id;
    }

    /// <summary>USB_NODE_CONNECTION_INFORMATION_EX_V2.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct UsbConnection
    {
        public uint Port, Length, Protocols, Flags;
    }

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int CM_Get_Device_ID_List_SizeW(out uint size, string filter, uint flags);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int CM_Get_Device_ID_ListW(string filter, [Out] char[] buffer, uint size, uint flags);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int CM_Locate_DevNodeW(out uint node, string id, uint flags);
    [DllImport("cfgmgr32.dll", ExactSpelling = true)]
    private static extern int CM_Get_DevNode_Status(out uint status, out uint problem, uint node, uint flags);
    [DllImport("cfgmgr32.dll", ExactSpelling = true)]
    private static extern int CM_Get_DevNode_PropertyW(uint node, ref PropertyKey key, out uint type, [Out] byte[] data, ref uint size, uint flags);
    [DllImport("cfgmgr32.dll", ExactSpelling = true)]
    private static extern int CM_Get_Parent(out uint parent, uint node, uint flags);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int CM_Get_Device_IDW(uint node, [Out] char[] buffer, uint length, uint flags);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int CM_Get_Device_Interface_List_SizeW(out uint size, ref Guid kind, string? device, uint flags);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int CM_Get_Device_Interface_ListW(ref Guid kind, string? device, [Out] char[] buffer, uint size, uint flags);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern Microsoft.Win32.SafeHandles.SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);
    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeviceIoControl(Microsoft.Win32.SafeHandles.SafeFileHandle device, uint code, ref UsbConnection input, int inputSize, ref UsbConnection output, int outputSize, out int returned, IntPtr overlapped);
}
