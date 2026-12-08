using System.ComponentModel;
using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Runic.Application.Views;
using Runic.Application.Views.Desktop;
using Runic.Desktop;
using TUnit.Core;

// blobs/1 on a Desktop surface, over HTTP as a page uses it: a blob URL serves only the window's page (its client
// cookie), an upload needs the page's origin and its connection's token, and a command then reads the upload. The
// surface runs on the repository's default server (Kestrel) and, with -p:RunicDesktopServer=Native, on the native one.
internal sealed class BlobChecks
{
    [Test]
    public async Task ABlobAndAnUploadCrossTheSurfaceOverHttp()
    {
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var cancellation = stop.Token;
        var services = new ServiceCollection();
        services.AddScoped<BlobModel>();
        services.AddScoped<Func<IBridgeTransport, WindowContentSession, BlobModel, IDisposable>>(
            _ => (transport, content, model) => new BlobModelBridge(transport, model, content));
        await using var provider = services.BuildServiceProvider();
        await using var desktop = await DesktopHost.StartAsync(new DesktopHostOptions
        {
            WindowHostFactory = new NativeDispatchFactory(),
            WaitForConnection = false,
        });
        await using var window = await TestWindows.EmbeddedHtml(provider, desktop).OpenWindowAsync<BlobWindow>();
        var host = (DesktopBridgeWindow<BlobModel>)window.Host;
        var surface = host.Surface;
        var origin = $"{surface.Url.Scheme}://{surface.Url.Authority}";

        // The page: its document request sets the window's client cookie.
        var cookies = new CookieContainer();
        using var page = new HttpClient(new HttpClientHandler { CookieContainer = cookies });
        (await page.GetAsync(surface.Url, cancellation)).EnsureSuccessStatusCode();
        using var wire = await DesktopWireClient.ConnectAsync(surface, cancellation, cookies);
        using var hello = JsonDocument.Parse(await wire.RequestAsync(
            """{"kind":"hello","protocol":4,"session":"s-blobs","client":{"name":"desktop-wire-client","version":"0"},"features":["blobs/1"]}""",
            cancellation));
        var grant = hello.RootElement.GetProperty("blobs");
        var uploadUrl = grant.GetProperty("upload").GetString()!;
        var token = grant.GetProperty("token").GetString()!;
        Check(uploadUrl == new Uri(surface.Url, "_runic/upload").AbsoluteUri, $"The upload URL is not the surface's: {uploadUrl}");

        using var opened = JsonDocument.Parse(await wire.RequestAsync("""{"kind":"open","route":"blobs","presentation":"p1"}""", cancellation));
        var url = opened.RootElement.GetProperty("state").GetProperty("avatar").GetProperty("url").GetString()!;
        Check(url.StartsWith(new Uri(surface.Url, "_runic/blobs/").AbsoluteUri, StringComparison.Ordinal), $"The blob URL is not the surface's: {url}");

        using (var blob = await page.GetAsync(url, cancellation))
        {
            Check(blob.StatusCode == HttpStatusCode.OK && await blob.Content.ReadAsStringAsync(cancellation) == "avatar",
                $"The page could not load the blob: {blob.StatusCode}");
            Check(blob.Content.Headers.ContentType?.MediaType == "image/png", $"Content-Type: {blob.Content.Headers.ContentType}");
            Check(blob.Headers.CacheControl is { Private: true, MaxAge.TotalDays: 365 } cache && cache.Extensions.Any(item => item.Name == "immutable"),
                $"Cache-Control: {blob.Headers.CacheControl}");
        }
        using (var ranged = new HttpRequestMessage(HttpMethod.Get, url))
        {
            ranged.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(1, 3);
            using var partial = await page.SendAsync(ranged, cancellation);
            Check(partial.StatusCode == HttpStatusCode.PartialContent && await partial.Content.ReadAsStringAsync(cancellation) == "vat",
                $"A range was not served: {partial.StatusCode}");
        }
        // Another client of the machine, without the window's cookie, and another site, are refused.
        using (var stranger = new HttpClient())
            Check((await stranger.GetAsync(url, cancellation)).StatusCode == HttpStatusCode.Forbidden, "A client without the cookie loaded the blob.");
        using (var embedded = new HttpRequestMessage(HttpMethod.Get, url))
        {
            embedded.Headers.Add("Sec-Fetch-Site", "cross-site");
            Check((await page.SendAsync(embedded, cancellation)).StatusCode == HttpStatusCode.Forbidden, "Another site embedded the blob.");
        }

        // A streamed upload of 300 000 bytes: refused without the token or from another origin, then stored.
        var content = string.Concat(Enumerable.Repeat("0123456789", 30_000));
        Check((await page.SendAsync(Upload(uploadUrl, content, origin, token: null), cancellation)).StatusCode == HttpStatusCode.Forbidden,
            "An upload without the connection's token was stored.");
        Check((await page.SendAsync(Upload(uploadUrl, content, "http://attacker.example", token), cancellation)).StatusCode == HttpStatusCode.Forbidden,
            "An upload from another origin was stored.");
        using var stored = await page.SendAsync(Upload(uploadUrl, content, origin, token), cancellation);
        var answer = await stored.Content.ReadAsStringAsync(cancellation);
        Check(stored.StatusCode == HttpStatusCode.Created, $"The upload was not stored: {stored.StatusCode} {answer}");
        using var reply = JsonDocument.Parse(answer);
        var upload = reply.RootElement.GetProperty("upload");
        Check(upload.GetProperty("size").GetInt64() == content.Length && upload.GetProperty("name").GetString() == "notes ä.txt",
            $"The upload's record is wrong: {upload}");

        var command = await wire.RequestAsync(
            $$"""{"kind":"command","route":"blobs","member":"attach","input":{{upload.GetRawText()}}}""", cancellation);
        Check(command.StartsWith("{\"ok\":true", StringComparison.Ordinal), $"The command did not take the upload: {command}");
        var model = (BlobModel)window.DataContext!;
        Check(await model.Attached.Task.WaitAsync(cancellation) == content, "The command read other bytes than the page uploaded.");

        // Clients that go away mid-upload, more of them than the window receives at once: each frees its slot, its bytes
        // and its partial file, so the next upload is stored.
        var blobs = BridgeDispatcher.For(host.Transport).Blobs;
        for (var attempt = 0; attempt < BridgeBlobs.MaximumConcurrentUploads + 2; attempt++)
        {
            using var abort = new CancellationTokenSource();
            using var aborted = new HttpRequestMessage(HttpMethod.Post, uploadUrl) { Content = new StreamContent(new AbortingBody(abort)) };
            aborted.Content.Headers.ContentLength = 1_000_000;
            aborted.Headers.Add("Origin", origin);
            aborted.Headers.Add("X-Runic-Upload-Token", token);
            try { using var _ = await page.SendAsync(aborted, abort.Token); }
            catch (Exception error) when (error is OperationCanceledException or HttpRequestException or IOException) { }
        }
        await WaitUntil(() => blobs.UploadCounters == (0, 0), cancellation);
        Check(blobs.UploadFolder is not { } folder || !Directory.EnumerateFileSystemEntries(folder).Any(),
            "An aborted upload left its partial file.");
        using var after = await page.SendAsync(Upload(uploadUrl, "after", origin, token), cancellation);
        Check(after.StatusCode == HttpStatusCode.Created, $"An upload after the aborted ones was refused: {after.StatusCode}");
    }

    // The connection after a refusal and a window that closes mid-body (specs/application/README.md, "Uploads"; the
    // corpus's uploads.token and uploads.window-closed): a refused upload's connection ends after the answer, without
    // the rest of the body the head declared, and an upload whose window closes while its body is read is 410 released.
    [Test]
    public async Task ARefusedUploadEndsItsConnectionAndAClosedWindowReleasesAnUploadBeingRead()
    {
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var cancellation = stop.Token;
        var services = new ServiceCollection();
        services.AddScoped<BlobModel>();
        services.AddScoped<Func<IBridgeTransport, WindowContentSession, BlobModel, IDisposable>>(
            _ => (transport, content, model) => new BlobModelBridge(transport, model, content));
        await using var provider = services.BuildServiceProvider();
        await using var desktop = await DesktopHost.StartAsync(new DesktopHostOptions
        {
            WindowHostFactory = new NativeDispatchFactory(),
            WaitForConnection = false,
        });
        await using var window = await TestWindows.EmbeddedHtml(provider, desktop).OpenWindowAsync<BlobWindow>();
        var surface = ((DesktopBridgeWindow<BlobModel>)window.Host).Surface;
        var origin = $"{surface.Url.Scheme}://{surface.Url.Authority}";
        var cookies = new CookieContainer();
        using var page = new HttpClient(new HttpClientHandler { CookieContainer = cookies });
        (await page.GetAsync(surface.Url, cancellation)).EnsureSuccessStatusCode();
        using var wire = await DesktopWireClient.ConnectAsync(surface, cancellation, cookies);
        using var hello = JsonDocument.Parse(await wire.RequestAsync(
            """{"kind":"hello","protocol":4,"session":"s-refused","client":{"name":"desktop-wire-client","version":"0"},"features":["blobs/1"]}""",
            cancellation));
        var grant = hello.RootElement.GetProperty("blobs");
        var upload = new Uri(grant.GetProperty("upload").GetString()!);
        var token = grant.GetProperty("token").GetString()!;
        var cookie = cookies.GetCookieHeader(surface.Url);

        // Another token: 403 before the body ended, and the connection ends while the runner keeps sending.
        using (var refused = await RawUpload.StartAsync(upload, origin, cookie, "not-this-token", cancellation))
        {
            var (status, _) = await refused.AnswerAsync(cancellation);
            Check(status == 403, $"An upload with another token was answered {status}.");
            Check(await refused.EndsAsync(TimeSpan.FromSeconds(2), cancellation), "The refused upload's connection stayed open.");
        }
        // Without Origin: 403 before the window is known, and the connection ends the same way.
        using (var refused = await RawUpload.StartAsync(upload, origin: null, cookie, token, cancellation))
        {
            var (status, _) = await refused.AnswerAsync(cancellation);
            Check(status == 403, $"An upload without Origin was answered {status}.");
            Check(await refused.EndsAsync(TimeSpan.FromSeconds(2), cancellation), "The connection of an upload without Origin stayed open.");
        }
        // The window closes while the host reads the body.
        using (var reading = await RawUpload.StartAsync(upload, origin, cookie, token, cancellation))
        {
            await WaitUntil(() => BridgeDispatcher.For(((DesktopBridgeWindow<BlobModel>)window.Host).Transport).Blobs.UploadCounters.Receiving == 1, cancellation);
            await window.CloseAsync(TimeSpan.Zero, cancellation);
            await reading.SendAsync("more of the body", cancellation);
            var (status, body) = await reading.AnswerAsync(cancellation);
            Check(status == 410 && body.Contains("\"reason\":\"released\"", StringComparison.Ordinal),
                $"An upload whose window closed was answered {status} {body}.");
            Check(await reading.EndsAsync(TimeSpan.FromSeconds(2), cancellation), "The released upload's connection stayed open.");
        }
    }

    // An upload over a connection of its own, whose head declares 1,000 bytes of which it sends 5 at first.
    private sealed class RawUpload : IDisposable
    {
        private readonly System.Net.Sockets.TcpClient _client;
        private readonly System.Net.Sockets.NetworkStream _stream;

        private RawUpload(System.Net.Sockets.TcpClient client)
        {
            _client = client;
            _stream = client.GetStream();
        }

        public static async Task<RawUpload> StartAsync(Uri url, string? origin, string cookie, string token, CancellationToken cancellationToken)
        {
            var client = new System.Net.Sockets.TcpClient();
            await client.ConnectAsync(url.Host, url.Port, cancellationToken);
            var upload = new RawUpload(client);
            var head = $"POST {url.PathAndQuery} HTTP/1.1\r\nHost: {url.Authority}\r\n" +
                (origin is null ? "" : $"Origin: {origin}\r\n") +
                $"Cookie: {cookie}\r\nX-Runic-Upload-Token: {token}\r\nX-Runic-Upload-Name: notes.txt\r\nContent-Type: text/plain\r\n" +
                "Content-Length: 1000\r\n\r\nhello";
            await upload.SendAsync(head, cancellationToken);
            return upload;
        }

        public async Task SendAsync(string text, CancellationToken cancellationToken)
        {
            await _stream.WriteAsync(Encoding.ASCII.GetBytes(text), cancellationToken);
            await _stream.FlushAsync(cancellationToken);
        }

        // The answer's status and body (by its Content-Length).
        public async Task<(int Status, string Body)> AnswerAsync(CancellationToken cancellationToken)
        {
            var received = new List<byte>();
            var buffer = new byte[4096];
            int end;
            while ((end = IndexOf(received, "\r\n\r\n"u8)) < 0)
            {
                var read = await _stream.ReadAsync(buffer, cancellationToken);
                if (read == 0) throw new IOException("The connection ended before the answer's head.");
                received.AddRange(buffer.AsSpan(0, read));
            }
            var head = Encoding.ASCII.GetString(received.ToArray(), 0, end);
            var status = int.Parse(head.Split(' ')[1], System.Globalization.CultureInfo.InvariantCulture);
            var length = head.Split("\r\n").Select(static line => line.Split(':', 2)).Where(static pair => pair.Length == 2 &&
                pair[0].Trim().Equals("Content-Length", StringComparison.OrdinalIgnoreCase)).Select(static pair => int.Parse(pair[1].Trim(),
                System.Globalization.CultureInfo.InvariantCulture)).FirstOrDefault();
            while (received.Count < end + 4 + length)
            {
                var read = await _stream.ReadAsync(buffer, cancellationToken);
                if (read == 0) break;
                received.AddRange(buffer.AsSpan(0, read));
            }
            return (status, Encoding.UTF8.GetString(received.ToArray(), end + 4, Math.Min(length, received.Count - end - 4)));
        }

        // Whether the host ends the connection within the time while the peer keeps sending the declared body.
        public async Task<bool> EndsAsync(TimeSpan within, CancellationToken cancellationToken)
        {
            var deadline = DateTime.UtcNow + within;
            var buffer = new byte[256];
            // One read waits for the end the whole time; the host sends nothing after its answer.
            var read = _stream.ReadAsync(buffer, cancellationToken).AsTask();
            while (DateTime.UtcNow < deadline)
            {
                try
                {
                    if (await read.CompletesWithinAsync(TimeSpan.FromMilliseconds(100))) return await read == 0;
                    await SendAsync("0123456789", cancellationToken);
                }
                catch (IOException) { return true; }
                catch (ObjectDisposedException) { return true; }
            }
            return false;
        }

        private static int IndexOf(List<byte> bytes, ReadOnlySpan<byte> value) => System.Runtime.InteropServices.CollectionsMarshal.AsSpan(bytes).IndexOf(value);

        public void Dispose()
        {
            _stream.Dispose();
            _client.Dispose();
        }
    }

    private static HttpRequestMessage Upload(string url, string content, string origin, string? token)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = new StreamContent(new MemoryStream(Encoding.UTF8.GetBytes(content))),
        };
        request.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("text/plain");
        request.Headers.Add("Origin", origin);
        request.Headers.Add("X-Runic-Upload-Name", Uri.EscapeDataString("notes ä.txt"));
        if (token is not null) request.Headers.Add("X-Runic-Upload-Token", token);
        return request;
    }

    private static async Task WaitUntil(Func<bool> condition, CancellationToken cancellationToken)
    {
        while (!condition()) await Task.Delay(20, cancellationToken);
    }

    // A request body that sends 64 KiB, then cancels the request, as a page that closes mid-upload.
    private sealed class AbortingBody(CancellationTokenSource abort) : Stream
    {
        private bool _sent;
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (!_sent)
            {
                _sent = true;
                var count = Math.Min(buffer.Length, 65_536);
                buffer.Span[..count].Fill((byte)'x');
                return count;
            }
            await Task.Delay(50, CancellationToken.None);
            await abort.CancelAsync();
            cancellationToken.ThrowIfCancellationRequested();
            throw new IOException("The page closed.");
        }

        public override int Read(byte[] buffer, int offset, int count) => ReadAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}

sealed class BlobModel : INotifyPropertyChanged
{
    public RunicBlob Avatar { get; } = RunicBlob.FromBytes("avatar"u8.ToArray(), "image/png", "avatar.png");
    public TaskCompletionSource<string> Attached { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public System.Windows.Input.ICommand Attach { get; } = new NoopCommand();

    public async Task AttachAsync(RunicUpload upload, CancellationToken cancellationToken)
    {
        await using var stream = await upload.OpenReadAsync(cancellationToken);
        using var reader = new StreamReader(stream, Encoding.UTF8);
        Attached.TrySetResult(await reader.ReadToEndAsync(cancellationToken));
    }

    public event PropertyChangedEventHandler? PropertyChanged { add { } remove { } }
}

// What the generator writes for the model: the blob as a state member, the upload as the command's input.
sealed class BlobModelBridge(IBridgeTransport transport, BlobModel model, WindowContentSession content)
    : ViewModelBridge(transport, model, typeof(BlobModel), "blobs",
        [new BridgeStateMember("avatar", static (writer, vm) => BridgeWire.WriteBlob(writer, ((BlobModel)vm).Avatar))],
        [new("Avatar", "avatar", vm => ((BlobModel)vm).Avatar, null)], [],
        [new("Attach", vm => ((BlobModel)vm).Attach)
        {
            ReadInput = static element => BridgeWire.ReadUpload(element),
            ExecuteAsync = static (vm, token, argument) => ((BlobModel)vm).AttachAsync((RunicUpload)argument!, token),
            CanExecute = static (_, _) => true,
        }],
        content: content);

sealed class BlobWindow : RunicWindow<BlobModel>;
