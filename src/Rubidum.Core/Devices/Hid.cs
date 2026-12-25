using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Rubidum;

public sealed record HidInterface(string Path, ushort VendorId, ushort ProductId, ushort UsagePage, ushort Usage, int InputLength, int OutputLength, string Product);

/// <summary>Packets of a fixed size each way, without the report ID.</summary>
public interface IHidChannel : IAsyncDisposable
{
    event Action<byte[]>? Received;

    /// <summary>The device is gone.</summary>
    event Action? Closed;

    void Start();

    Task SendAsync(byte[] packet, CancellationToken cancel);
}

public static class Hid
{
    private static readonly Guid InterfaceClass = new("4D1E55B2-F16F-11CF-88CB-001111000030");

    /// <summary>Devices whose path has one of the given "vid_xxxx&amp;pid_xxxx". Others are not even opened.</summary>
    public static List<HidInterface> List(IReadOnlyCollection<string> ids)
    {
        var found = new List<HidInterface>();
        foreach (var path in Paths())
        {
            if (ids.Any(id => path.Contains(id, StringComparison.OrdinalIgnoreCase)) && Describe(path) is { } d)
            {
                found.Add(d);
            }
        }
        return found;
    }

    public static IHidChannel Open(HidInterface device)
    {
        var handle = CreateFile(device.Path, 0xC0000000, 3, 0, 3, 0x40000000, 0);
        if (handle.IsInvalid)
        {
            throw new IOException($"Не удалось открыть клавиатуру: {Marshal.GetLastPInvokeErrorMessage()}");
        }
        return new HidChannel(handle, device.InputLength, device.OutputLength);
    }

    private static IEnumerable<string> Paths()
    {
        for (var attempt = 0; attempt < 5; attempt++)
        {
            var guid = InterfaceClass;
            if (CM_Get_Device_Interface_List_Size(out var size, ref guid, null, 0) != 0)
            {
                break;
            }
            var buffer = new char[size];
            if (CM_Get_Device_Interface_List(ref guid, null, buffer, size, 0) == 0) // otherwise the list has just grown
            {
                return new string(buffer).Split('\0', StringSplitOptions.RemoveEmptyEntries);
            }
        }
        return [];
    }

    private static HidInterface? Describe(string path)
    {
        using var handle = CreateFile(path, 0, 3, 0, 3, 0, 0);
        if (handle.IsInvalid)
        {
            return null;
        }
        var attributes = new HidAttributes { Size = Marshal.SizeOf<HidAttributes>() };
        if (!HidD_GetAttributes(handle, ref attributes) || !HidD_GetPreparsedData(handle, out var data))
        {
            return null;
        }
        try
        {
            if (HidP_GetCaps(data, out var caps) != 0x00110000)
            {
                return null;
            }
            var name = new char[127];
            var product = HidD_GetProductString(handle, name, name.Length * 2) ? new string(name).TrimEnd('\0') : "";
            var end = product.IndexOf('\0');
            return new HidInterface(path, attributes.VendorId, attributes.ProductId, caps.UsagePage, caps.Usage, caps.InputReportByteLength,
                caps.OutputReportByteLength, end < 0 ? product : product[..end]);
        }
        finally
        {
            HidD_FreePreparsedData(data);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct HidAttributes
    {
        public int Size;
        public ushort VendorId, ProductId, Version;
    }

    [StructLayout(LayoutKind.Sequential)]
    private unsafe struct HidCaps
    {
        public ushort Usage, UsagePage, InputReportByteLength, OutputReportByteLength, FeatureReportByteLength;
        public fixed ushort Rest[27];
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "CreateFileW")]
    private static extern SafeFileHandle CreateFile(string name, uint access, uint share, nint security, uint disposition, uint flags, nint template);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, EntryPoint = "CM_Get_Device_Interface_List_SizeW")]
    private static extern int CM_Get_Device_Interface_List_Size(out int size, ref Guid guid, string? device, int flags);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, EntryPoint = "CM_Get_Device_Interface_ListW")]
    private static extern int CM_Get_Device_Interface_List(ref Guid guid, string? device, [Out] char[] buffer, int size, int flags);

    [DllImport("hid.dll")]
    [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool HidD_GetAttributes(SafeFileHandle handle, ref HidAttributes attributes);

    [DllImport("hid.dll")]
    [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool HidD_GetPreparsedData(SafeFileHandle handle, out nint data);

    [DllImport("hid.dll")]
    [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool HidD_FreePreparsedData(nint data);

    [DllImport("hid.dll")]
    private static extern int HidP_GetCaps(nint data, out HidCaps caps);

    [DllImport("hid.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool HidD_GetProductString(SafeFileHandle handle, [Out] char[] buffer, int bytes);
}

internal sealed class HidChannel(SafeFileHandle handle, int inputLength, int outputLength) : IHidChannel
{
    private readonly FileStream _stream = new(handle, FileAccess.ReadWrite, 0, isAsync: true);
    private readonly CancellationTokenSource _stop = new();
    private Task _reading = Task.CompletedTask;

    public event Action<byte[]>? Received;

    public event Action? Closed;

    public void Start() => _reading = Task.Run(ReadAsync);

    public async Task SendAsync(byte[] packet, CancellationToken cancel)
    {
        var report = new byte[outputLength];
        packet.CopyTo(report, 1);
        await _stream.WriteAsync(report, cancel).ConfigureAwait(false);
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync().ConfigureAwait(false);
        await _reading.ConfigureAwait(false);
        await _stream.DisposeAsync().ConfigureAwait(false);
        _stop.Dispose();
    }

    private async Task ReadAsync()
    {
        var report = new byte[inputLength];
        try
        {
            while (true)
            {
                var n = await _stream.ReadAsync(report, _stop.Token).ConfigureAwait(false);
                if (n > 1)
                {
                    Received?.Invoke(report[1..n]);
                }
            }
        }
        catch (Exception e) when (e is IOException or OperationCanceledException or ObjectDisposedException or UnauthorizedAccessException)
        {
            if (!_stop.IsCancellationRequested)
            {
                Closed?.Invoke();
            }
        }
    }
}

/// <summary>Says when a HID device has come or gone.</summary>
internal sealed class DeviceWatcher : IDisposable
{
    private const int FilterSize = 416;
    private readonly Callback _callback; // Windows holds only the bare pointer
    private readonly nint _registration;

    public DeviceWatcher(Action changed)
    {
        _callback = (_, _, _, _, _) =>
        {
            changed();
            return 0;
        };
        var filter = new byte[FilterSize];
        BitConverter.TryWriteBytes(filter, FilterSize);
        new Guid("4D1E55B2-F16F-11CF-88CB-001111000030").TryWriteBytes(filter.AsSpan(16));
        var error = CM_Register_Notification(filter, 0, _callback, out _registration);
        if (error != 0)
        {
            _registration = 0; // the regular check still finds the keyboard
        }
    }

    public bool Works => _registration != 0;

    private delegate int Callback(nint notify, nint context, int action, nint data, int size);

    public void Dispose()
    {
        if (_registration != 0)
        {
            CM_Unregister_Notification(_registration);
        }
        GC.KeepAlive(_callback);
    }

    [DllImport("cfgmgr32.dll")]
    private static extern int CM_Register_Notification(byte[] filter, nint context, Callback callback, out nint registration);

    [DllImport("cfgmgr32.dll")]
    private static extern int CM_Unregister_Notification(nint registration);
}
