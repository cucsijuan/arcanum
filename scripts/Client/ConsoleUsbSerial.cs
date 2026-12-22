// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Runtime.InteropServices;

namespace Arcanum.Client;

/// <summary>
/// A USB serial device on a handheld console's USB host, through the console build's own native functions (the
/// program's "__Internal" library): CDC-ACM devices and the common USB serial bridges, at 115200 8N1. One at a time.
/// Only the console build has these functions; elsewhere opening throws.
/// </summary>
public sealed class ConsoleUsbSerial : Stream
{
    [DllImport("__Internal", EntryPoint = "usb_serial_open")] private static extern int NativeOpen();
    [DllImport("__Internal", EntryPoint = "usb_serial_read")] private static extern int NativeRead([Out] byte[] buffer, int size, int timeoutMs);
    [DllImport("__Internal", EntryPoint = "usb_serial_write")] private static extern int NativeWrite([In] byte[] buffer, int size);
    [DllImport("__Internal", EntryPoint = "usb_serial_describe")] private static extern int NativeDescribe([Out] byte[] text, int size);
    [DllImport("__Internal", EntryPoint = "usb_serial_close")] private static extern void NativeClose();

    private static readonly object Gate = new();
    private static ConsoleUsbSerial? _open;
    private volatile bool _closed;
    private int _reading;

    /// <summary>The device, as the native side names it ("CP210x 10c4:ea60").</summary>
    public string Description { get; }

    private ConsoleUsbSerial(string description) => Description = description;

    /// <summary>Opens the first supported device plugged in.</summary>
    /// <exception cref="IOException">None is, or it couldn't be set up.</exception>
    public static ConsoleUsbSerial Open()
    {
        lock (Gate)
        {
            _open?.Dispose();
            int result = NativeOpen();
            if (result < 0) throw new IOException(result switch
            {
                -1 => Loc.T("The console's USB host service couldn't be opened."),
                -2 => Loc.T("No USB serial device is plugged in (a radio on the dock's USB port, or on the USB-C port with an OTG adapter)."),
                -3 => Loc.T("The USB device couldn't be taken."),
                -4 => Loc.T("The USB device has no serial data connection."),
                -5 => Loc.T("The USB device refused the serial settings."),
                _ => Loc.T($"The USB device couldn't be opened ({result})."),
            });
            _open = new ConsoleUsbSerial(Describe());
            return _open;
        }
    }

    private static string Describe()
    {
        var text = new byte[64];
        int length = NativeDescribe(text, text.Length);
        return length > 0 ? System.Text.Encoding.ASCII.GetString(text, 0, Math.Min(length, text.Length - 1)) : "USB serial";
    }

    private readonly byte[] _in = new byte[4096];

    public override int Read(byte[] buffer, int offset, int count)
    {
        // Waits in short steps, so closing the stream ends a read within one of them (and the device is closed only
        // once no read is inside the native side).
        Interlocked.Increment(ref _reading);
        try
        {
            while (!_closed)
            {
                int read = NativeRead(_in, Math.Min(count, _in.Length), 200);
                if (read > 0)
                {
                    Array.Copy(_in, 0, buffer, offset, read);
                    return read;
                }
                if (read < 0) throw new IOException(Loc.T("The USB device stopped answering (unplugged?)."));
            }
            return 0;
        }
        finally { Interlocked.Decrement(ref _reading); }
    }

    public override void Write(byte[] buffer, int offset, int count)
    {
        if (_closed) throw new ObjectDisposedException(nameof(ConsoleUsbSerial));
        var bytes = offset == 0 && count == buffer.Length ? buffer : buffer.AsSpan(offset, count).ToArray();
        int written = NativeWrite(bytes, count);
        if (written != count) throw new IOException(Loc.T("The USB device didn't take the data (unplugged?)."));
    }

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancel) =>
        Task.Run(() => Read(buffer, offset, count), cancel);

    public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancel = default)
    {
        var array = new byte[buffer.Length];
        return new ValueTask<int>(Task.Run(() =>
        {
            int read = Read(array, 0, array.Length);
            array.AsSpan(0, read).CopyTo(buffer.Span);
            return read;
        }, cancel));
    }

    public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancel) =>
        Task.Run(() => Write(buffer, offset, count), cancel);

    public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancel = default)
    {
        var array = buffer.ToArray();
        return new ValueTask(Task.Run(() => Write(array, 0, array.Length), cancel));
    }

    public override void Flush() { }
    public override bool CanRead => !_closed;
    public override bool CanWrite => !_closed;
    public override bool CanSeek => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        lock (Gate)
        {
            if (!_closed)
            {
                _closed = true;
                for (int i = 0; i < 50 && Volatile.Read(ref _reading) > 0; i++) Thread.Sleep(10);
                if (ReferenceEquals(_open, this))
                {
                    NativeClose();
                    _open = null;
                }
            }
        }
        base.Dispose(disposing);
    }
}
