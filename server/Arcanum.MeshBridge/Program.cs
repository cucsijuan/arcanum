// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Collections.Concurrent;
using System.Net.Http.Headers;
using System.Text;
using Arcanum.Data.Career;
using Arcanum.Data.Mesh;

// The mesh bridge: a mesh radio with the internet (on the network or on USB) carries the career checks that devices
// without it send over the mesh to the career service, and its answers back (see CareerRelay). It holds no secret:
// requests and answers are signed by the device and the service.
//
//   Arcanum.MeshBridge <radio> [service url]
//     radio        "192.168.1.50", "radio.home:4403", "/dev/ttyACM0" or "COM3"; or "listen:<port>" for a bridge node that
//                  puts the messages together itself and wakes its network only to send a whole one (see Listen below)
//     service url  default https://arcanum-career.duckdns.org/
if (args.Length is < 1 or > 2)
{
    Console.Error.WriteLine("Usage: Arcanum.MeshBridge <radio address, serial device or listen:<port>> [career service url]");
    return 2;
}
string radioAddress = args[0];
var service = new Uri(args.Length > 1 ? args[1] : "https://arcanum-career.duckdns.org/");
using var http = new HttpClient { BaseAddress = service, Timeout = TimeSpan.FromSeconds(60) };
using var stop = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; stop.Cancel(); };
AppDomain.CurrentDomain.ProcessExit += (_, _) => stop.Cancel();

// One request at a time from each node: a device waits for its answer before it sends another.
var busy = new ConcurrentDictionary<uint, bool>();

void Log(string text) => Console.WriteLine($"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {text}");

// Posts a request to the career service: its answer to send back as a reply, or a short text to send as an error.
async Task<(MeshMessageKind Kind, byte[] Answer)> Forward(byte[] body, CancellationToken cancel)
{
    try
    {
        using var content = new ByteArrayContent(body);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        using var reply = await http.PostAsync("career/relay", content, cancel);
        var bytes = await reply.Content.ReadAsByteArrayAsync(cancel);
        return reply.IsSuccessStatusCode
            ? (MeshMessageKind.Reply, bytes)
            : (MeshMessageKind.Error, Encoding.UTF8.GetBytes(Short($"The career service answered {(int)reply.StatusCode}: {Encoding.UTF8.GetString(bytes)}")));
    }
    catch (Exception e) when (e is HttpRequestException or TaskCanceledException && !stop.IsCancellationRequested)
    {
        return (MeshMessageKind.Error, Encoding.UTF8.GetBytes(Short($"The bridge can't reach the career service: {e.GetBaseException().Message}")));
    }
}

async Task Carry(MeshMessenger messenger, uint from, ushort id, byte[] body)
{
    string node = MeshNode.IdOf(from);
    if (!busy.TryAdd(from, true))
    {
        Log($"{node}: request {id} while another is open, dropped");
        return;
    }
    try
    {
        Log($"{node}: request {id}, {body.Length} bytes");
        var (kind, answer) = await Forward(body, stop.Token);
        Log($"{node}: {kind} to request {id}, {answer.Length} bytes");
        await messenger.ReplyAsync(from, id, kind, answer, stop.Token);
        Log($"{node}: answer to request {id} delivered");
    }
    catch (Exception e) when (!stop.IsCancellationRequested)
    {
        Log($"{node}: request {id} failed: {e.Message}");
    }
    finally { busy.TryRemove(from, out _); }
}

static string Short(string text) => text.Length <= 200 ? text : text[..200];

if (radioAddress.StartsWith("listen:", StringComparison.Ordinal))
{
    if (!int.TryParse(radioAddress["listen:".Length..], out int port) || port is < 1 or > 65535)
    {
        Console.Error.WriteLine("listen:<port> needs a port number.");
        return 2;
    }
    await Listen(port);
    return 0;
}

// A bridge node that sleeps (a microcontroller next to the home radio, on a battery): it puts each request together from
// its parts itself, with its network off, then wakes the network for one plain HTTP POST of the whole request to
// /relay and sends the parts of the answer back over the mesh with the network off again. 200: the body is the reply;
// any other status: the body is a short text to send as an error. The answer comes within 20 s, so the node knows
// how long to stay awake. Plain HTTP on the home network: requests and answers are signed by the device and the service.
async Task Listen(int port)
{
    var relayWait = TimeSpan.FromSeconds(20);
    using var listener = new System.Net.HttpListener();
    listener.Prefixes.Add($"http://+:{port}/");
    listener.Start();
    Log($"Waiting for bridge nodes on port {port}. Career service: {service}");
    using var stopping = stop.Token.Register(listener.Stop);
    while (!stop.IsCancellationRequested)
    {
        System.Net.HttpListenerContext context;
        try { context = await listener.GetContextAsync(); }
        catch (Exception) when (stop.IsCancellationRequested) { break; }
        _ = Task.Run(() => Serve(context, relayWait));
    }
}

async Task Serve(System.Net.HttpListenerContext context, TimeSpan wait)
{
    var request = context.Request;
    using var response = context.Response;
    string node = request.Headers["X-Mesh-From"] is { Length: > 0 and <= 12 } from ? from : request.RemoteEndPoint.Address.ToString();
    try
    {
        if (request.HttpMethod != "POST" || request.Url?.AbsolutePath != "/relay")
        {
            await Answer(response, 404, Encoding.UTF8.GetBytes("POST /relay"));
            return;
        }
        if (request.ContentLength64 is < 1 or > MeshMessenger.MaxMessage)
        {
            await Answer(response, 413, Encoding.UTF8.GetBytes("The request is empty or longer than a mesh message."));
            return;
        }
        var body = new byte[request.ContentLength64];
        await request.InputStream.ReadExactlyAsync(body, stop.Token);
        Log($"{node}: request, {body.Length} bytes");
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
        limit.CancelAfter(wait);
        var (kind, answer) = await Forward(body, limit.Token);
        if (limit.IsCancellationRequested && !stop.IsCancellationRequested)
        {
            kind = MeshMessageKind.Error;
            answer = Encoding.UTF8.GetBytes("The career service didn't answer in time.");
        }
        Log($"{node}: {kind}, {answer.Length} bytes");
        await Answer(response, kind == MeshMessageKind.Reply ? 200 : kind == MeshMessageKind.Error && limit.IsCancellationRequested ? 504 : 502, answer);
    }
    catch (Exception e) when (!stop.IsCancellationRequested)
    {
        Log($"{node}: failed: {e.Message}");
    }
}

static async Task Answer(System.Net.HttpListenerResponse response, int status, byte[] body)
{
    response.StatusCode = status;
    response.ContentType = status == 200 ? "application/octet-stream" : "text/plain; charset=utf-8";
    response.ContentLength64 = body.Length;
    await response.OutputStream.WriteAsync(body);
}

// Connects, serves until the radio goes, and connects again.
while (!stop.IsCancellationRequested)
{
    try
    {
        var stream = await MeshLinks.OpenAsync(radioAddress, stop.Token);
        await using var radio = new MeshRadio(stream);
        var closed = new TaskCompletionSource<Exception?>(TaskCreationOptions.RunContinuationsAsynchronously);
        radio.Closed += e => closed.TrySetResult(e);
        await radio.ConnectAsync(stop.Token);
        Log($"Connected to the radio {MeshNode.IdOf(radio.NodeNum)} at {radioAddress}; it knows {radio.Nodes.Count} nodes. Career service: {service}");
        using var messenger = new MeshMessenger(radio);
        messenger.RequestReceived += (from, id, body) => _ = Task.Run(() => Carry(messenger, from, id, body));
        var why = await closed.Task.WaitAsync(stop.Token);
        Log($"The radio went: {why?.Message ?? "connection closed"}");
    }
    catch (OperationCanceledException) when (stop.IsCancellationRequested) { break; }
    catch (Exception e)
    {
        Log($"No radio: {e.Message}");
    }
    try { await Task.Delay(TimeSpan.FromSeconds(15), stop.Token); }
    catch (OperationCanceledException) { break; }
}
return 0;
