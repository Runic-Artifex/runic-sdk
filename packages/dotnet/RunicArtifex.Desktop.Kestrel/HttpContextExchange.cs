using System.Net;
using System.Net.WebSockets;
using Microsoft.AspNetCore.Http;
using RunicArtifex.Desktop.Internal;

namespace RunicArtifex.Desktop.Kestrel;

// A Kestrel request as a PresentationExchange: every member reads or writes the HttpContext.
internal sealed class HttpContextExchange(HttpContext context)
    : PresentationExchange(context.Request.Method, context.Request.Path.Value ?? "/", context.Request.QueryString.Value ?? string.Empty)
{
    internal override IPAddress? RemoteIpAddress => context.Connection.RemoteIpAddress;

    internal override int RemotePort => context.Connection.RemotePort;

    internal override IPAddress? LocalIpAddress => context.Connection.LocalIpAddress;

    internal override int LocalPort => context.Connection.LocalPort;

    internal override CancellationToken RequestAborted
    {
        get => context.RequestAborted;
        set => context.RequestAborted = value;
    }

    internal override bool IsWebSocketRequest => context.WebSockets.IsWebSocketRequest;

    internal override string GetRequestHeader(string name) =>
        context.Request.Headers.TryGetValue(name, out var values) ? values.ToString() : string.Empty;

    internal override IEnumerable<KeyValuePair<string, string>> RequestHeaders =>
        context.Request.Headers.Select(static header => new KeyValuePair<string, string>(header.Key, header.Value.ToString()));

    internal override int StatusCode
    {
        get => context.Response.StatusCode;
        set => context.Response.StatusCode = value;
    }

    internal override string? ContentType
    {
        get => context.Response.ContentType;
        set => context.Response.ContentType = value;
    }

    internal override long? ContentLength
    {
        get => context.Response.ContentLength;
        set => context.Response.ContentLength = value;
    }

    internal override void SetResponseHeader(string name, string value) => context.Response.Headers[name] = value;

    internal override void AppendResponseHeader(string name, string value) => context.Response.Headers.Append(name, value);

    internal override IReadOnlyList<string> GetResponseHeader(string name) =>
        context.Response.Headers.TryGetValue(name, out var values) ? values.OfType<string>().ToArray() : [];

    internal override Stream ResponseBody => context.Response.Body;

    // An upload (blobs/1) is limited by the window's own upload limits, which it checks while it reads, not by Kestrel's
    // 30 MB default, nor by its minimum data rate: the window drops a body that sends nothing for 30 seconds itself, with
    // 408 (specs/application/README.md, "Uploads"), where Kestrel's rate would fail a slow body after 5 seconds.
    internal override Stream RequestBody
    {
        get
        {
            if (context.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } limit)
                limit.MaxRequestBodySize = null;
            if (context.Features.Get<Microsoft.AspNetCore.Server.Kestrel.Core.Features.IHttpMinRequestBodyDataRateFeature>() is { } rate)
                rate.MinDataRate = null;
            return context.Request.Body;
        }
    }

    // How long the connection of a refused upload stays after its answer, for Kestrel's transport to send the answer.
    private static readonly TimeSpan AbortAfterAnswer = TimeSpan.FromMilliseconds(100);

    // Kestrel drains an unread request body for up to 5 seconds after the response, also with Connection: close, which
    // only keeps the connection from serving another request. The connection is aborted once the answer had time to
    // leave: Kestrel's transport sends it on its own thread, and an abort drops what it has not sent yet.
    internal override Task CloseConnectionAfterResponseAsync()
    {
        if (!context.Response.HasStarted) context.Response.Headers.Connection = "close";
        var lifetime = context.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpRequestLifetimeFeature>();
        if (lifetime is not null)
            _ = Task.Delay(AbortAfterAnswer).ContinueWith(static (_, state) =>
            {
                try { ((Microsoft.AspNetCore.Http.Features.IHttpRequestLifetimeFeature)state!).Abort(); }
                catch (Exception exception) when (exception is ObjectDisposedException or InvalidOperationException) { }
            }, lifetime, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
        return Task.CompletedTask;
    }

    internal override Task SendFileAsync(string path, CancellationToken cancellationToken) =>
        context.Response.SendFileAsync(path, cancellationToken);

    internal override Task<WebSocket> AcceptWebSocketAsync(string? subProtocol) =>
        context.WebSockets.AcceptWebSocketAsync(subProtocol);
}
