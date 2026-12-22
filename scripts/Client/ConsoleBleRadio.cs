// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Runtime.InteropServices;

namespace Arcanum.Client;

/// <summary>
/// A mesh radio over Bluetooth LE on a handheld console, through the console build's own native functions (experimental).
/// Over BLE the radio takes one message per write and gives one per read, with no frames; this stream turns the
/// client's frames (0x94 0xC3, length, message) into writes and each message read back into a frame, so
/// <see cref="Arcanum.Data.Mesh.MeshRadio"/> drives it like a serial link. The radio must be set to pair without a PIN.
/// </summary>
public sealed class ConsoleBleRadio : Stream
{
    [DllImport("__Internal", EntryPoint = "ble_radio_open")] private static extern int NativeOpen(int timeoutMs);
    [DllImport("__Internal", EntryPoint = "ble_radio_read")] private static extern int NativeRead([Out] byte[] buffer, int size, int timeoutMs);
    [DllImport("__Internal", EntryPoint = "ble_radio_write")] private static extern int NativeWrite([In] byte[] buffer, int size);
    [DllImport("__Internal", EntryPoint = "ble_radio_describe")] private static extern int NativeDescribe([Out] byte[] text, int size);
    [DllImport("__Internal", EntryPoint = "ble_radio_close")] private static extern void NativeClose();

    private static readonly object Gate = new();
    private static ConsoleBleRadio? _open;
    private readonly List<byte> _written = new();
    private readonly byte[] _message = new byte[1024];
    private byte[] _pending = Array.Empty<byte>();
    private int _at, _reading;
    private volatile bool _closed;

    public string Description { get; }

    private ConsoleBleRadio(string description) => Description = description;

    /// <summary>Looks for a radio advertising its service, connects and finds its characteristics.</summary>
    public static ConsoleBleRadio Open()
    {
        lock (Gate)
        {
            _open?.Dispose();
            int result = NativeOpen(20000);
            if (result < 0) throw new IOException(result switch
            {
                -1 => Loc.T("The console's Bluetooth services couldn't be opened."),
                -2 => Loc.T("No mesh radio was found over Bluetooth: is it on, near, with Bluetooth on and set to pair without a PIN?"),
                -3 => Loc.T("The radio didn't accept the Bluetooth connection."),
                -4 => Loc.T("The radio's service wasn't found over Bluetooth."),
                _ => Loc.T($"The radio couldn't be reached over Bluetooth ({result})."),
            });
            var text = new byte[64];
            int length = NativeDescribe(text, text.Length);
            _open = new ConsoleBleRadio(length > 0 ? System.Text.Encoding.ASCII.GetString(text, 0, Math.Min(length, text.Length - 1)) : "Bluetooth");
            return _open;
        }
    }

    public override int Read(byte[] buffer, int offset, int count)
    {
        Interlocked.Increment(ref _reading);
        try
        {
            while (_at >= _pending.Length)
            {
                if (_closed) return 0;
                int read = NativeRead(_message, _message.Length, 1000);
                if (read < 0) throw new IOException(Loc.T("The radio stopped answering over Bluetooth."));
                if (read == 0)
                {
                    Thread.Sleep(300); // nothing waiting on the radio: ask again shortly
                    continue;
                }
                _pending = new byte[4 + read];
                _pending[0] = 0x94;
                _pending[1] = 0xC3;
                _pending[2] = (byte)(read >> 8);
                _pending[3] = (byte)read;
                Array.Copy(_message, 0, _pending, 4, read);
                _at = 0;
            }
            int take = Math.Min(count, _pending.Length - _at);
            Array.Copy(_pending, _at, buffer, offset, take);
            _at += take;
            return take;
        }
        finally { Interlocked.Decrement(ref _reading); }
    }

    public override void Write(byte[] buffer, int offset, int count)
    {
        if (_closed) throw new ObjectDisposedException(nameof(ConsoleBleRadio));
        lock (_written)
        {
            _written.AddRange(new ArraySegment<byte>(buffer, offset, count));
            // Whole frames go as one write each; bytes before a frame's start (the serial wake-up run) are dropped.
            while (true)
            {
                int start = _written.FindIndex(b => b == 0x94);
                if (start < 0)
                {
                    _written.Clear();
                    return;
                }
                if (start > 0) _written.RemoveRange(0, start);
                if (_written.Count < 4) return;
                if (_written[1] != 0xC3)
                {
                    _written.RemoveAt(0);
                    continue;
                }
                int length = _written[2] << 8 | _written[3];
                if (_written.Count < 4 + length) return;
                var message = _written.GetRange(4, length).ToArray();
                _written.RemoveRange(0, 4 + length);
                if (NativeWrite(message, message.Length) < 0) throw new IOException(Loc.T("The radio didn't take the message over Bluetooth."));
            }
        }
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
                for (int i = 0; i < 150 && Volatile.Read(ref _reading) > 0; i++) Thread.Sleep(10);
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
