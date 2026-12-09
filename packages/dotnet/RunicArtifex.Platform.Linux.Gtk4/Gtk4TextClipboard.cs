using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using RunicArtifex.Platform;
using RunicArtifex.Platform.Runtime;

namespace RunicArtifex.Platform.Linux.Gtk4;

/// <summary>GTK 4 clipboard operations confined to a verified presentation dispatcher.</summary>
/// <remarks>Gtk4ClipboardData.cs adds the formats beyond text and the watch.</remarks>
internal sealed partial class Gtk4TextClipboard(INativeWindowOwner owner) : IDesktopClipboard, IAsyncDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private Ownership? _ownership;
    private bool _disposed;

    public async ValueTask<PlatformResult<string?>> ReadTextAsync(int maximumCharacters, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(maximumCharacters);
        cancellationToken.ThrowIfCancellationRequested();
        if (!await _gate.WaitAsync(0, cancellationToken).ConfigureAwait(false))
        {
            return new PlatformResult<string?>.Failed(PlatformFailureCode.ResourceBusy);
        }

        var dispatched = false;
        try
        {
            if (_disposed || !owner.IsAvailable)
            {
                return new PlatformResult<string?>.Unavailable(PlatformUnavailableReason.OwnerClosed);
            }

            using var request = new ReadRequest(maximumCharacters, cancellationToken);
            await owner.InvokeAsync(_ =>
            {
                dispatched = true;
                cancellationToken.ThrowIfCancellationRequested();
                var handle = GCHandle.Alloc(request);
                try
                {
                    ReadTextAsync(GetClipboard(), request.Cancellable, ReadCompletedPointer, GCHandle.ToIntPtr(handle));
                }
                catch
                {
                    handle.Free();
                    throw;
                }
            }, cancellationToken).ConfigureAwait(false);

            // GTK owns the callback context after scheduling. Drain it before
            // observing cancellation so its GCHandle cannot outlive native use.
            var result = await request.Result.Task.ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            return result;
        }
        catch (OwnerClosedException) when (!dispatched) { return new PlatformResult<string?>.Unavailable(PlatformUnavailableReason.OwnerClosed); }
        catch (ObjectDisposedException) when (!dispatched) { return new PlatformResult<string?>.Unavailable(PlatformUnavailableReason.OwnerClosed); }
        catch (UnauthorizedAccessException) { return new PlatformResult<string?>.Failed(PlatformFailureCode.PermissionDenied); }
        catch (DllNotFoundException) { return new PlatformResult<string?>.Unavailable(PlatformUnavailableReason.BackendUnavailable); }
        catch (EntryPointNotFoundException) { return new PlatformResult<string?>.Unavailable(PlatformUnavailableReason.BackendUnavailable); }
        catch (NativeBackendUnavailableException) { return new PlatformResult<string?>.Unavailable(PlatformUnavailableReason.BackendUnavailable); }
        finally
        {
            _gate.Release();
        }
    }

    public ValueTask<PlatformResult<PlatformUnit>> WriteTextAsync(string text, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(text);
        var bytes = Encoding.UTF8.GetBytes(text);
        return OfferAsync(() => BytesProvider("text/plain;charset=utf-8", bytes), cancellationToken);
    }

    // Sets the clipboard's content to a provider that create makes on the GTK thread.
    private async ValueTask<PlatformResult<PlatformUnit>> OfferAsync(Func<nint> create, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!await _gate.WaitAsync(0, cancellationToken).ConfigureAwait(false))
        {
            return new PlatformResult<PlatformUnit>.Failed(PlatformFailureCode.ResourceBusy);
        }

        var dispatched = false;
        try
        {
            if (_disposed || !owner.IsAvailable)
            {
                return new PlatformResult<PlatformUnit>.Unavailable(PlatformUnavailableReason.OwnerClosed);
            }

            PlatformResult<PlatformUnit> result = new PlatformResult<PlatformUnit>.Unavailable(PlatformUnavailableReason.BackendUnavailable);
            await owner.InvokeAsync(_ =>
            {
                dispatched = true;
                cancellationToken.ThrowIfCancellationRequested();
                var clipboard = GetClipboard();
                var ownership = new Ownership(clipboard, create());
                if (SetContent(clipboard, ownership.Provider) == 0)
                {
                    Unref(ownership.Provider);
                    result = new PlatformResult<PlatformUnit>.Failed(PlatformFailureCode.ResourceBusy);
                    return;
                }
                var previous = _ownership;
                _ownership = ownership;
                if (previous is not null)
                {
                    // Retain one provider reference while it is our identity
                    // token; a reused native address must never clear another
                    // application's later clipboard content.
                    Unref(previous.Provider);
                }
                result = new PlatformResult<PlatformUnit>.Success(new PlatformUnit());
            }, cancellationToken).ConfigureAwait(false);
            return result;
        }
        catch (OwnerClosedException) when (!dispatched) { return new PlatformResult<PlatformUnit>.Unavailable(PlatformUnavailableReason.OwnerClosed); }
        catch (ObjectDisposedException) when (!dispatched) { return new PlatformResult<PlatformUnit>.Unavailable(PlatformUnavailableReason.OwnerClosed); }
        catch (UnauthorizedAccessException) { return new PlatformResult<PlatformUnit>.Failed(PlatformFailureCode.PermissionDenied); }
        catch (DllNotFoundException) { return new PlatformResult<PlatformUnit>.Unavailable(PlatformUnavailableReason.BackendUnavailable); }
        catch (EntryPointNotFoundException) { return new PlatformResult<PlatformUnit>.Unavailable(PlatformUnavailableReason.BackendUnavailable); }
        catch (NativeBackendUnavailableException) { return new PlatformResult<PlatformUnit>.Unavailable(PlatformUnavailableReason.BackendUnavailable); }
        finally
        {
            _gate.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            var ownership = _ownership;
            if (ownership is not null && owner.IsAvailable)
            {
                try
                {
                    await owner.InvokeAsync(_ =>
                    {
                        if (GetContent(ownership.Clipboard) == ownership.Provider)
                        {
                            _ = SetContent(ownership.Clipboard, 0);
                        }
                        Unref(ownership.Provider);
                    }, CancellationToken.None).ConfigureAwait(false);
                }
                // GObjects are released only on the GTK thread. Without a live owner,
                // keep this one provider reference rather than finalizing it elsewhere.
                catch (OwnerClosedException) { }
                catch (ObjectDisposedException) when (!owner.IsAvailable) { }
            }
            _ownership = null;
            _disposed = true;
        }
        finally
        {
            _gate.Release();
        }
    }

    private static nint GetClipboard()
    {
        var display = DefaultDisplay();
        if (display == 0)
        {
            throw new NativeBackendUnavailableException();
        }
        var clipboard = GetClipboardForDisplay(display);
        if (clipboard == 0)
        {
            throw new NativeBackendUnavailableException();
        }
        return clipboard;
    }

    private sealed class ReadRequest : IDisposable
    {
        private readonly CancellationTokenRegistration _cancellation;
        internal ReadRequest(int maximumCharacters, CancellationToken cancellationToken)
        {
            MaximumCharacters = maximumCharacters;
            Cancellable = CancellableNew();
            _cancellation = cancellationToken.Register(static state => CancellableCancel((nint)state!), Cancellable);
        }

        internal int MaximumCharacters { get; }
        internal TaskCompletionSource<PlatformResult<string?>> Result { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal nint Cancellable { get; }

        public void Dispose()
        {
            _cancellation.Dispose();
            CancellableUnref(Cancellable);
        }
    }

    private sealed class Ownership(nint clipboard, nint provider)
    {
        internal nint Clipboard { get; } = clipboard;
        internal nint Provider { get; } = provider;
    }

    // A provider of bytes in one MIME type; the caller owns the reference.
    private static unsafe nint BytesProvider(string mimeType, byte[] bytes)
    {
        byte empty = 0;
        fixed (byte* content = bytes)
        {
            var nativeBytes = BytesNew(bytes.Length == 0 ? &empty : content, (nuint)bytes.Length);
            if (nativeBytes == 0)
            {
                throw new NativeBackendUnavailableException();
            }
            try
            {
                var provider = ContentProviderForBytes(mimeType, nativeBytes);
                if (provider == 0)
                {
                    throw new NativeBackendUnavailableException();
                }
                return provider;
            }
            finally
            {
                BytesUnref(nativeBytes);
            }
        }
    }

    private static unsafe nint ReadCompletedPointer => (nint)(delegate* unmanaged[Cdecl]<nint, nint, nint, void>)&ReadCompleted;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static unsafe void ReadCompleted(nint clipboard, nint asyncResult, nint context)
    {
        var handle = GCHandle.FromIntPtr(context);
        var request = (ReadRequest)handle.Target!;
        nint error = 0;
        nint text = 0;
        try
        {
            text = ReadTextFinish(clipboard, asyncResult, out error);
            if (error != 0)
            {
                // GDK reports an empty or non-text clipboard as an unavailable format.
                request.Result.TrySetResult(IsMissingFormat(error)
                    ? new PlatformResult<string?>.Success(null)
                    : new PlatformResult<string?>.Failed(PlatformFailureCode.Other, Diagnostic(error)));
                return;
            }
            if (text == 0)
            {
                request.Result.TrySetResult(new PlatformResult<string?>.Success(null));
                return;
            }

            var bytes = BoundedUtf8(text, request.MaximumCharacters);
            var decoder = new UTF8Encoding(false, true);
            request.Result.TrySetResult(new PlatformResult<string?>.Success(decoder.GetString(bytes)));
        }
        catch (TooLargeClipboardException)
        {
            request.Result.TrySetResult(new PlatformResult<string?>.Failed(PlatformFailureCode.TooLarge));
        }
        catch (DecoderFallbackException)
        {
            request.Result.TrySetResult(new PlatformResult<string?>.Failed(PlatformFailureCode.InvalidData));
        }
        catch
        {
            request.Result.TrySetResult(new PlatformResult<string?>.Failed(PlatformFailureCode.Other));
        }
        finally
        {
            if (error != 0)
            {
                ErrorFree(error);
            }
            if (text != 0)
            {
                Free(text);
            }
            handle.Free();
        }
    }

    // GError begins with its GQuark domain and integer code. GDK uses NOT_SUPPORTED when
    // no offered format converts to text, and X11 uses NOT_FOUND when the owner refuses it.
    private static bool IsMissingFormat(nint error) =>
        (uint)Marshal.ReadInt32(error) == IoErrorQuark()
        && Marshal.ReadInt32(error, sizeof(uint)) is 15 or 1; // G_IO_ERROR_NOT_SUPPORTED, G_IO_ERROR_NOT_FOUND

    // The GError domain and code identify the error. Its free-form message is omitted
    // because it is not guaranteed to be free of paths or clipboard content.
    private static PlatformDiagnostic Diagnostic(nint error) => new(
        Marshal.PtrToStringUTF8(QuarkToString((uint)Marshal.ReadInt32(error))) ?? "GError",
        Marshal.ReadInt32(error, sizeof(uint)));

    private static unsafe ReadOnlySpan<byte> BoundedUtf8(nint text, int maximumCharacters)
    {
        var maximumBytes = checked((long)maximumCharacters * 4 + 1);
        for (long length = 0; length < maximumBytes; length++)
        {
            if (((byte*)text)[length] == 0)
            {
                var bytes = new ReadOnlySpan<byte>((void*)text, checked((int)length));
                if (new UTF8Encoding(false, true).GetCharCount(bytes) > maximumCharacters)
                {
                    throw new TooLargeClipboardException();
                }
                return bytes;
            }
        }
        throw new TooLargeClipboardException();
    }

    private sealed class TooLargeClipboardException : Exception;

    [LibraryImport("libgtk-4.so.1", EntryPoint = "gdk_display_get_default")]
    private static partial nint DefaultDisplay();
    [LibraryImport("libgtk-4.so.1", EntryPoint = "gdk_display_get_clipboard")]
    private static partial nint GetClipboardForDisplay(nint display);
    [LibraryImport("libgtk-4.so.1", EntryPoint = "gdk_clipboard_set_content")]
    private static partial int SetContent(nint clipboard, nint provider);
    [LibraryImport("libgtk-4.so.1", EntryPoint = "gdk_clipboard_get_content")]
    private static partial nint GetContent(nint clipboard);
    [LibraryImport("libgtk-4.so.1", EntryPoint = "gdk_content_provider_new_for_bytes", StringMarshalling = StringMarshalling.Utf8)]
    private static partial nint ContentProviderForBytes(string mimeType, nint bytes);
    [LibraryImport("libgtk-4.so.1", EntryPoint = "gdk_clipboard_read_text_async")]
    private static partial void ReadTextAsync(nint clipboard, nint cancellable, nint callback, nint context);
    [LibraryImport("libgtk-4.so.1", EntryPoint = "gdk_clipboard_read_text_finish")]
    private static partial nint ReadTextFinish(nint clipboard, nint asyncResult, out nint error);
    [LibraryImport("libglib-2.0.so.0", EntryPoint = "g_free")]
    private static partial void Free(nint pointer);
    [LibraryImport("libglib-2.0.so.0", EntryPoint = "g_bytes_new")]
    private static unsafe partial nint BytesNew(byte* data, nuint length);
    [LibraryImport("libglib-2.0.so.0", EntryPoint = "g_bytes_unref")]
    private static partial void BytesUnref(nint bytes);
    [LibraryImport("libgobject-2.0.so.0", EntryPoint = "g_object_unref")]
    private static partial void Unref(nint instance);
    [LibraryImport("libglib-2.0.so.0", EntryPoint = "g_quark_to_string")]
    private static partial nint QuarkToString(uint quark);
    [LibraryImport("libglib-2.0.so.0", EntryPoint = "g_error_free")]
    private static partial void ErrorFree(nint error);
    [LibraryImport("libgio-2.0.so.0", EntryPoint = "g_io_error_quark")]
    private static partial uint IoErrorQuark();
    [LibraryImport("libgio-2.0.so.0", EntryPoint = "g_cancellable_new")]
    private static partial nint CancellableNew();
    [LibraryImport("libgio-2.0.so.0", EntryPoint = "g_cancellable_cancel")]
    private static partial void CancellableCancel(nint cancellable);
    [LibraryImport("libgobject-2.0.so.0", EntryPoint = "g_object_unref")]
    private static partial void CancellableUnref(nint cancellable);
}
