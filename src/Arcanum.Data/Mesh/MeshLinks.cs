// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Diagnostics;
using System.Net.Sockets;

namespace Arcanum.Data.Mesh;

/// <summary>
/// Opens the byte stream to a mesh radio on a computer: a serial device (a radio on USB: "/dev/ttyACM0", "COM3") or a
/// radio on the network ("192.168.1.50", "radio.home:4403"; its client port is <see cref="TcpPort"/>).
/// </summary>
public static class MeshLinks
{
    public const int TcpPort = 4403;

    /// <summary>The serial speed radios with a USB serial chip use for their client interface.</summary>
    public const int Baud = 115200;

    public static bool IsSerial(string address) =>
        address.StartsWith("/dev/", StringComparison.Ordinal) || address.StartsWith("COM", StringComparison.OrdinalIgnoreCase);

    public static async Task<Stream> OpenAsync(string address, CancellationToken cancel = default)
    {
        address = address.Trim();
        if (address.Length == 0) throw new ArgumentException("No radio address.");
        return IsSerial(address) ? OpenSerial(address) : await OpenTcpAsync(address, cancel);
    }

    private static async Task<Stream> OpenTcpAsync(string address, CancellationToken cancel)
    {
        string host = address;
        int port = TcpPort;
        int colon = address.LastIndexOf(':');
        if (colon > 0 && !address.Contains(']') && address.IndexOf(':') == colon && int.TryParse(address[(colon + 1)..], out int given))
        {
            host = address[..colon];
            port = given;
        }
        var client = new TcpClient { NoDelay = true };
        try
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            limit.CancelAfter(TimeSpan.FromSeconds(10));
            await client.ConnectAsync(host, port, limit.Token);
            return client.GetStream();
        }
        catch
        {
            client.Dispose();
            throw;
        }
    }

    private static Stream OpenSerial(string device)
    {
        // The line is set raw (no echo, no line editing) at the radio's speed; -hupcl keeps the control lines up on close,
        // since dropping them restarts radios whose USB chip is wired to their reset.
        if (OperatingSystem.IsWindows())
            Run("mode", $"{device} BAUD={Baud} PARITY=n DATA=8 STOP=1 DTR=on RTS=on");
        else
            Run("stty", $"-F {device} {Baud} raw -echo -echoe -echok -echoctl -echoke -hupcl -crtscts clocal");
        string path = OperatingSystem.IsWindows() ? $@"\\.\{device}" : device;
        if (OperatingSystem.IsWindows()) return new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None, 1, useAsync: true);
        // One handle reads while another writes: a read waits on the device for as long as the radio is quiet.
        return new SerialDuplex(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1, useAsync: false),
            new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite, 1, useAsync: false));
    }

    /// <summary>A serial device opened twice, for reading and for writing.</summary>
    private sealed class SerialDuplex(FileStream input, FileStream output) : Stream
    {
        public override int Read(byte[] buffer, int offset, int count) => input.Read(buffer, offset, count);
        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancel) =>
            Task.Run(() => input.Read(buffer, offset, count), cancel);
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancel = default)
        {
            var array = new byte[buffer.Length];
            return new ValueTask<int>(Task.Run(() =>
            {
                int read = input.Read(array, 0, array.Length);
                array.AsSpan(0, read).CopyTo(buffer.Span);
                return read;
            }, cancel));
        }
        public override void Write(byte[] buffer, int offset, int count) => output.Write(buffer, offset, count);
        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancel) => output.WriteAsync(buffer, offset, count, cancel);
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancel = default) => output.WriteAsync(buffer, cancel);
        public override void Flush() => output.Flush();
        public override Task FlushAsync(CancellationToken cancel) => output.FlushAsync(cancel);
        public override bool CanRead => true;
        public override bool CanWrite => true;
        public override bool CanSeek => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                output.Dispose();
                input.Dispose();
            }
            base.Dispose(disposing);
        }
    }

    private static void Run(string program, string arguments)
    {
        using var process = Process.Start(new ProcessStartInfo(program, arguments) { UseShellExecute = false, RedirectStandardError = true, RedirectStandardOutput = true })
            ?? throw new IOException($"{program} couldn't start.");
        string error = process.StandardError.ReadToEnd();
        process.WaitForExit();
        if (process.ExitCode != 0) throw new IOException($"The serial device couldn't be set up: {error.Trim()}");
    }
}
