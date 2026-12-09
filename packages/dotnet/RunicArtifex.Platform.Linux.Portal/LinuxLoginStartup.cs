using System.Text;
using System.Threading.Channels;
using RunicArtifex.Platform.Linux.DBus;
using RunicArtifex.Platform.Runtime;

namespace RunicArtifex.Platform.Linux.Portal;

// Login startup on Linux. Outside a sandbox: an XDG autostart entry, which every desktop reads at login. Inside
// Flatpak or Snap, where the entry is out of reach: the Background portal, which asks the user.
internal sealed class LinuxLoginStartup(PortalApplication application, string? autostartDirectory = null, bool? sandboxed = null,
    string? address = null, string destination = "org.freedesktop.portal.Desktop") : IDesktopLoginStartup
{
    // Marks entries this provider wrote; it never changes or removes anyone else's.
    internal const string Marker = "X-Rax-Application";
    // The marker as 0.24 wrote it, before the rename of 0.25. An entry that carries it is this provider's, as one with
    // Marker is: enabling replaces it with an entry marked Marker (unless the user turned it off), and disabling removes
    // it. Only Marker is written. Recognised through 1.0.x (D098.1); the rename keeps this spelling.
    internal const string FormerMarker = "X-Runic-Application";  // rax-rename: keep
    private static readonly TimeSpan PortalTimeout = TimeSpan.FromMinutes(2);
    private bool Sandboxed => sandboxed ?? (File.Exists("/.flatpak-info") || Environment.GetEnvironmentVariable("SNAP") is not null);

    public ValueTask<PlatformResult<bool>> IsEnabledAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        // The portal can set autostart but not report it.
        if (Sandboxed) return ValueTask.FromResult<PlatformResult<bool>>(new PlatformResult<bool>.Unavailable(PlatformUnavailableReason.BackendUnavailable));
        if (EntryPath() is not { } path) return ValueTask.FromResult<PlatformResult<bool>>(new PlatformResult<bool>.Unavailable(PlatformUnavailableReason.ProviderNotConfigured));
        try
        {
            var entry = Read(path);
            return ValueTask.FromResult<PlatformResult<bool>>(new PlatformResult<bool>.Success(entry is not null && entry.Enabled));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return ValueTask.FromResult<PlatformResult<bool>>(new PlatformResult<bool>.Failed(PlatformFailureCode.IOError));
        }
    }

    public async ValueTask<PlatformResult<PlatformUnit>> EnableAsync(LoginStartupRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Arguments.IsDefault || request.Arguments.Length > 64 || request.Arguments.Any(argument => argument is null || argument.Contains('\0')))
            throw new ArgumentException("Supply at most 64 arguments without NUL characters.", nameof(request));
        if (request.Reason is { Length: > 256 }) throw new ArgumentException("The reason is at most 256 characters.", nameof(request));
        cancellationToken.ThrowIfCancellationRequested();
        List<string> command;
        try { command = Command(request.Arguments); }
        catch (NativeBackendUnavailableException) { return new PlatformResult<PlatformUnit>.Unavailable(PlatformUnavailableReason.BackendUnavailable); }
        if (Sandboxed) return await RequestAsync(true, request, command, cancellationToken).ConfigureAwait(false);
        if (EntryPath() is not { } path) return new PlatformResult<PlatformUnit>.Unavailable(PlatformUnavailableReason.ProviderNotConfigured);
        try
        {
            var existing = Read(path);
            if (existing is { Ours: false })
            {
                application.Diagnose("login-startup-foreign-entry", "Another autostart entry uses this application's name.", $"Remove {path} or start the application from it.");
                return new PlatformResult<PlatformUnit>.Failed(PlatformFailureCode.ResourceBusy);
            }
            // The user turned it off in the desktop's startup settings; only the user turns it on again.
            if (existing is { Ours: true, Enabled: false })
                return new PlatformResult<PlatformUnit>.Failed(PlatformFailureCode.PermissionDenied);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            string temporary = path + ".rax-" + Guid.NewGuid().ToString("N");
            try
            {
                await File.WriteAllTextAsync(temporary, Entry(command, request.Reason), cancellationToken).ConfigureAwait(false);
                File.Move(temporary, path, overwrite: true);
            }
            finally { File.Delete(temporary); }
            return new PlatformResult<PlatformUnit>.Success(new PlatformUnit());
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return new PlatformResult<PlatformUnit>.Failed(PlatformFailureCode.IOError);
        }
    }

    public async ValueTask<PlatformResult<PlatformUnit>> DisableAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (Sandboxed) return await RequestAsync(false, null, [], cancellationToken).ConfigureAwait(false);
        if (EntryPath() is not { } path) return new PlatformResult<PlatformUnit>.Unavailable(PlatformUnavailableReason.ProviderNotConfigured);
        try
        {
            var existing = Read(path);
            if (existing is { Ours: false }) return new PlatformResult<PlatformUnit>.Failed(PlatformFailureCode.PermissionDenied);
            File.Delete(path);
            return new PlatformResult<PlatformUnit>.Success(new PlatformUnit());
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return new PlatformResult<PlatformUnit>.Failed(PlatformFailureCode.IOError);
        }
    }

    private string? EntryPath()
    {
        if (application.ApplicationId is not { } id)
        {
            application.Diagnose("login-startup-identity-unspecified", "No desktop application ID was supplied for login startup.",
                "Supply the installed reverse-DNS desktop ID; the autostart entry is named after it.");
            return null;
        }
        string? directory = autostartDirectory;
        if (directory is null)
        {
            string? config = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
            if (string.IsNullOrEmpty(config) || !Path.IsPathFullyQualified(config))
                config = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config");
            directory = Path.Combine(config, "autostart");
        }
        return Path.Combine(directory, id + ".desktop");
    }

    private sealed record Existing(bool Ours, bool Enabled);

    private static Existing? Read(string path)
    {
        if (!File.Exists(path)) return null;
        bool ours = false, hidden = false, disabled = false, entry = false;
        foreach (var line in File.ReadLines(path))
        {
            if (line.StartsWith('[')) { entry = line == "[Desktop Entry]"; continue; }
            if (!entry) continue;
            ours |= line.StartsWith(Marker + "=", StringComparison.Ordinal) || line.StartsWith(FormerMarker + "=", StringComparison.Ordinal);
            hidden |= line.Equals("Hidden=true", StringComparison.Ordinal);
            disabled |= line.Equals("X-GNOME-Autostart-enabled=false", StringComparison.Ordinal);
        }
        return new Existing(ours, !hidden && !disabled);
    }

    // This executable; a framework-dependent application runs as `dotnet App.dll`. A package's wrapper that names
    // itself (PackagedExecutable) starts instead of the program behind it.
    private static List<string> Command(IEnumerable<string> arguments)
    {
        string process = PackagedExecutable.Resolve(PackagedExecutable.Wrapper, Environment.ProcessPath)
            ?? throw new NativeBackendUnavailableException();
        var command = new List<string> { process };
        if (Path.GetFileNameWithoutExtension(process) == "dotnet" && Environment.GetCommandLineArgs() is [{ } assembly, ..]
            && assembly.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
            command.Add(Path.GetFullPath(assembly));
        command.AddRange(arguments);
        return command;
    }

    private string Entry(IReadOnlyList<string> command, string? reason)
    {
        var text = new StringBuilder();
        text.Append("[Desktop Entry]\n");
        text.Append("Type=Application\n");
        text.Append("Name=").Append(Value(application.ApplicationId!)).Append('\n');
        if (reason is not null) text.Append("Comment=").Append(Value(reason)).Append('\n');
        text.Append("Exec=").Append(string.Join(' ', command.Select(Quote))).Append('\n');
        text.Append("X-GNOME-Autostart-enabled=true\n");
        text.Append(Marker).Append('=').Append(Value(application.ApplicationId!)).Append('\n');
        return text.ToString();
    }

    // Desktop Entry values escape backslashes and line breaks.
    private static string Value(string value) =>
        value.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\n", "\\n", StringComparison.Ordinal)
            .Replace("\r", "\\r", StringComparison.Ordinal).Replace("\t", "\\t", StringComparison.Ordinal);

    // An Exec argument: quoted when it needs to be, with `"`, `` ` ``, `$` and `\` escaped inside the quotes, and `%`
    // doubled so it is not a field code. Then escaped once more as a value.
    internal static string Quote(string argument)
    {
        string text = argument.Replace("%", "%%", StringComparison.Ordinal);
        if (text.Length > 0 && text.All(c => char.IsAsciiLetterOrDigit(c) || "/._-+=:,@".Contains(c)))
            return Value(text);
        var quoted = new StringBuilder("\"");
        foreach (char c in text)
        {
            if (c is '"' or '`' or '$' or '\\') quoted.Append('\\');
            quoted.Append(c);
        }
        return Value(quoted.Append('"').ToString());
    }

    private async ValueTask<PlatformResult<PlatformUnit>> RequestAsync(bool autostart, LoginStartupRequest? startup, IReadOnlyList<string> command,
        CancellationToken cancellationToken)
    {
        PortalConnection? session = null;
        // A request the portal may hold once its call was sent; closed again unless the portal answered it.
        string? request = null;
        Task<DBusObjectPath>? asked = null;
        try
        {
            session = await PortalConnection.OpenAsync(address, destination, application, cancellationToken).ConfigureAwait(false);
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, session.OwnerChanged);
            deadline.CancelAfter(PortalTimeout);
            var connection = session.Connection;
            var prefix = "/org/freedesktop/portal/desktop/request/" + connection.UniqueName.TrimStart(':').Replace('.', '_') + "/";
            var responses = Channel.CreateUnbounded<(string Path, uint Code, bool Autostart)>();
            // Subscribe before asking: the portal may answer before the call returns.
            await using var subscription = await connection.SubscribeAsync(new DBusSignalFilter
            {
                Sender = session.Destination, PathNamespace = new DBusObjectPath(prefix.TrimEnd('/')),
                Interface = "org.freedesktop.portal.Request", Member = "Response",
            }, deadline.Token).ConfigureAwait(false);
            _ = PortalValues.PumpAsync(subscription, signal =>
            {
                if (PortalValues.TryReadResponse(signal, out uint code, out var results))
                    responses.Writer.TryWrite((signal.Path.Value, code, results.TryGetValue("autostart", out var value) && value.Signature.Value == "b" && value.GetBoolean()));
            }, error => responses.Writer.TryComplete(error));
            string token = "rax_" + Guid.NewGuid().ToString("N");
            var options = new PortalOptions { ["handle_token"] = DBusValue.From(token), ["autostart"] = DBusValue.From(autostart) };
            if (startup?.Reason is { } reason) options["reason"] = DBusValue.From(reason);
            if (autostart) options["commandline"] = DBusValue.StringArray(command);
            request = prefix + token;
            asked = PortalOptions.RequestAsync(new Protocol.Background(connection, session.Destination, "/org/freedesktop/portal/desktop"),
                Protocol.Background.InterfaceName, "RequestBackground", [DBusValue.From(""), options.ToValue()]);
            string handle = (await asked.WaitAsync(deadline.Token).ConfigureAwait(false)).Value;
            if (!handle.StartsWith(prefix, StringComparison.Ordinal)) throw new IOException("Invalid background request handle.");
            request = handle;
            while (true)
            {
                var response = await responses.Reader.ReadAsync(deadline.Token).ConfigureAwait(false);
                if (response.Path != handle) continue;
                // The portal ends a request it answered.
                request = null;
                if (response.Code != 0)
                    return new PlatformResult<PlatformUnit>.Failed(response.Code == 1 ? PlatformFailureCode.PermissionDenied : PlatformFailureCode.Other,
                        PortalErrors.Response(response.Code));
                // Granted background activity can still leave autostart off, for example by the user's choice.
                if (response.Autostart != autostart) return new PlatformResult<PlatformUnit>.Failed(PlatformFailureCode.PermissionDenied);
                return new PlatformResult<PlatformUnit>.Success(new PlatformUnit());
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        { return new PlatformResult<PlatformUnit>.Unavailable(PlatformUnavailableReason.BackendUnavailable); }
        catch (DBusException error) when (error.ErrorName is "org.freedesktop.portal.Error.NotAllowed" or "org.freedesktop.DBus.Error.AccessDenied")
        { return new PlatformResult<PlatformUnit>.Failed(PlatformFailureCode.PermissionDenied, PortalErrors.Reply(error)); }
        catch (Exception error) when (error is DBusException or IOException or NativeBackendUnavailableException)
        {
            application.Diagnose("login-startup-portal-unavailable", error is DBusException reply ? reply.ErrorName : error.GetType().Name,
                "Check that the desktop's portal implements org.freedesktop.portal.Background.");
            return new PlatformResult<PlatformUnit>.Unavailable(PlatformUnavailableReason.BackendUnavailable);
        }
        finally
        {
            // A failed or cancelled request is closed, even one whose handle reply raced cancellation.
            if (request is not null && session is not null) _ = PortalRequests.CloseAbandonedAsync(session, request, asked);
        }
    }
}
