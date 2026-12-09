using System.Runtime.InteropServices;

namespace RunicArtifex.Desktop.Internal.NativeServer;

// The C ABI of native/runic-artifex-server (src/ffi.rs, include/rax_server.h), ABI version 6. Every struct mirrors its
// #[repr(C)] counterpart field by field.
internal static unsafe partial class NativeServerInterop
{
    internal const string Library = "rax_server";
    internal const uint AbiVersion = 6;

    internal const int Ok = 0;
    internal const int Pending = 1;
    internal const int Flush = 2;
    internal const int InvalidArgument = -1;
    internal const int UnknownId = -2;
    internal const int Closed = -3;
    internal const int BindFailed = -4;

    internal const uint FlagAllInterfaces = 1;
    internal const uint FlagIpv6Loopback = 2;
    internal const uint RequestWebSocket = 1;

    internal const uint BodyEmpty = 0;
    internal const uint BodyStream = 1;
    internal const uint BodyFile = 2;

    internal const uint BodyReadData = 1;
    internal const uint BodyReadEnd = 2;
    internal const uint BodyReadFailed = 3;

    internal const uint MessageText = 1;
    internal const uint MessageBinary = 2;

    [StructLayout(LayoutKind.Sequential)]
    internal struct RaxStr
    {
        internal byte* Pointer;
        internal nuint Length;

        internal readonly ReadOnlySpan<byte> Span => Length == 0 ? default : new(Pointer, checked((int)Length));
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct RaxHeader
    {
        internal RaxStr Name;
        internal RaxStr Value;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct RaxRequest
    {
        internal ulong Id;
        internal uint Flags;
        internal ushort RemotePort;
        internal ushort LocalPort;
        internal RaxStr Method;
        internal RaxStr Target;
        internal RaxStr RemoteAddress;
        internal RaxStr LocalAddress;
        internal RaxHeader* Headers;
        internal nuint HeaderCount;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct RaxServerOptions
    {
        internal uint AbiVersion;
        internal uint Flags;
        internal ushort Port;
        internal ushort Reserved;
        internal uint WorkerThreads;
        internal ulong MaxMessageBytes;
        internal uint ReceiveWindow;
        internal void* Context;
        internal delegate* unmanaged[Cdecl]<void*, RaxRequest*, void> OnRequest;
        internal delegate* unmanaged[Cdecl]<void*, ulong, void> OnAborted;
        internal delegate* unmanaged[Cdecl]<void*, ulong, ulong, uint, byte*, nuint, void> OnMessage;
        internal delegate* unmanaged[Cdecl]<void*, ulong, int, byte*, nuint, void> OnClosed;
        internal delegate* unmanaged[Cdecl]<void*, ulong, int, void> OnCompleted;
        internal delegate* unmanaged[Cdecl]<void*, ulong, uint, byte*, nuint, void> OnReceived;
        // Optional (ABI 5): asked about every accepted connection before it is served.
        internal delegate* unmanaged[Cdecl]<void*, byte*, nuint, ushort, byte*, nuint, ushort, int> OnAdmit;
    }

    [LibraryImport(Library, EntryPoint = "rax_server_abi_version")]
    internal static partial uint AbiVersionOfLibrary();

    [LibraryImport(Library, EntryPoint = "rax_server_last_error")]
    internal static partial nuint LastError(byte* buffer, nuint capacity);

    [LibraryImport(Library, EntryPoint = "rax_server_start")]
    internal static partial int Start(RaxServerOptions* options, nint* server, ushort* port);

    [LibraryImport(Library, EntryPoint = "rax_server_stop")]
    internal static partial void Stop(nint server);

    [LibraryImport(Library, EntryPoint = "rax_server_respond")]
    internal static partial int Respond(NativeServerHandle server, ulong id, ushort status, RaxHeader* headers,
        nuint headerCount, uint body, RaxStr filePath);

    [LibraryImport(Library, EntryPoint = "rax_server_write")]
    internal static partial int Write(NativeServerHandle server, ulong id, byte* data, nuint length, ulong token);

    [LibraryImport(Library, EntryPoint = "rax_server_read")]
    internal static partial int Read(NativeServerHandle server, ulong id, ulong token);

    [LibraryImport(Library, EntryPoint = "rax_server_end")]
    internal static partial int End(NativeServerHandle server, ulong id);

    [LibraryImport(Library, EntryPoint = "rax_server_abort")]
    internal static partial void Abort(NativeServerHandle server, ulong id);

    [LibraryImport(Library, EntryPoint = "rax_server_ws_accept")]
    internal static partial int AcceptWebSocket(NativeServerHandle server, ulong id, RaxStr protocol,
        RaxHeader* headers, nuint headerCount);

    [LibraryImport(Library, EntryPoint = "rax_server_ws_queue")]
    internal static partial int Queue(NativeServerHandle server, ulong connection, uint kind, byte* data, nuint length,
        ulong token);

    [LibraryImport(Library, EntryPoint = "rax_server_ws_flush")]
    internal static partial void FlushQueue(NativeServerHandle server, ulong connection);

    [LibraryImport(Library, EntryPoint = "rax_server_ws_close")]
    internal static partial int Close(NativeServerHandle server, ulong connection, ushort code, RaxStr reason, ulong token);

    [LibraryImport(Library, EntryPoint = "rax_server_ws_consume")]
    internal static partial void Consume(NativeServerHandle server, ulong connection, ulong message);

    [LibraryImport(Library, EntryPoint = "rax_server_ws_abort")]
    internal static partial void AbortWebSocket(NativeServerHandle server, ulong connection);

    [LibraryImport(Library, EntryPoint = "rax_server_ws_release")]
    internal static partial void Release(NativeServerHandle server, ulong connection);

    // The calling thread's last error message from the library.
    internal static string LastErrorMessage()
    {
        Span<byte> buffer = stackalloc byte[512];
        nuint length;
        fixed (byte* pointer = buffer)
        {
            length = LastError(pointer, (nuint)buffer.Length);
        }
        return System.Text.Encoding.UTF8.GetString(buffer[..(int)Math.Min(length, (nuint)buffer.Length)]);
    }
}

// The server pointer. Every call holds a reference, so rax_server_stop runs only after the calls in progress ended.
// It also owns the callbacks' context, which it frees after the library stopped.
internal sealed class NativeServerHandle : SafeHandle
{
    private GCHandle _context;

    public NativeServerHandle() : base(nint.Zero, ownsHandle: true)
    {
    }

    internal NativeServerHandle(nint server, GCHandle context) : base(nint.Zero, ownsHandle: true)
    {
        SetHandle(server);
        _context = context;
    }

    public override bool IsInvalid => handle == nint.Zero;

    protected override bool ReleaseHandle()
    {
        NativeServerInterop.Stop(handle);
        if (_context.IsAllocated)
        {
            _context.Free();
        }
        return true;
    }
}
