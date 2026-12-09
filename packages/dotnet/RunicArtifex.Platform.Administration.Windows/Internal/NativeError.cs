using System.Runtime.InteropServices;

namespace RunicArtifex.Platform.Administration.Windows.Internal;

internal static class NativeError
{
    internal static WindowsAdministrationException Win32(string operation, int code) =>
        Create(operation, NativeErrorDomain.Win32, code, code);

    internal static WindowsAdministrationException HResult(string operation, int code, Exception? inner = null) =>
        Create(operation, NativeErrorDomain.HResult, code,
            (code & unchecked((int)0xffff0000)) == unchecked((int)0x80070000) ? code & 0xffff : code, inner);

    internal static AdministrationErrorCategory Categorize(int normalized) => normalized switch
    {
        5 or 1314 or 1326 or unchecked((int)0x80041003) => AdministrationErrorCategory.AccessDenied,
        // File, path, service, share (NERR_NetNameNotFound), directory object and WMI instance absence; an account name
        // or SID without a mapping (1332), a missing local group (ERROR_NO_SUCH_ALIAS, NERR_GroupNotFound) or member
        // account (ERROR_NO_SUCH_MEMBER), and NERR_UserNotFound.
        2 or 3 or 1060 or 2310 or 8240 or unchecked((int)0x80041002) or 1332 or 1376 or 1387 or 2220 or 2221 => AdministrationErrorCategory.NotFound,
        // ERROR_TIMEOUT (1460): for example a DNS server that does not answer.
        53 or 64 or 67 or 1460 or 1722 or 1726 => AdministrationErrorCategory.Unavailable,
        // NERR_DuplicateShare (lmerr.h): an existing SMB share name.
        // Services: dependents running (1051), already running (1056), not accepting the control in its state (1061),
        // not running (1062), marked for deletion (1072), already existing (1073).
        80 or 183 or 1051 or 1056 or 1061 or 1062 or 1072 or 1073 or 2118 => AdministrationErrorCategory.Conflict,
        // ERROR_INVALID_MEMBER: an account of a kind that cannot join a local group.
        13 or 24 or 87 or 1388 or unchecked((int)0x80041318) or unchecked((int)0x8004131D) => AdministrationErrorCategory.InvalidData,
        // REGDB_E_CLASSNOTREG (for example GPMC), WBEM_E_INVALID_NAMESPACE and WBEM_E_INVALID_CLASS (a WMI provider
        // such as MicrosoftDNS): the component is not installed, as opposed to installed but unreachable.
        unchecked((int)0x80040154) or unchecked((int)0x8004100E) or unchecked((int)0x80041010) => AdministrationErrorCategory.NotInstalled,
        // SCHED_E_SERVICE_NOT_RUNNING.
        unchecked((int)0x80041315) => AdministrationErrorCategory.Unavailable,
        _ => AdministrationErrorCategory.NativeFailure
    };

    private static WindowsAdministrationException Create(string operation, NativeErrorDomain domain, int code, int normalized, Exception? inner = null)
    {
        var category = Categorize(normalized);
        return new(operation, category, domain, code, $"{operation} failed ({domain}: 0x{code:X8}).", inner);
    }

    internal static Guid ParseGuid(string value) =>
        Guid.TryParse(value, out var result) ? result : throw Win32("Read native GUID", 13);

    internal static DateTime Date(double value)
    {
        try { return DateTime.FromOADate(value); }
        catch (ArgumentException error)
        {
            throw new WindowsAdministrationException("Read native timestamp", AdministrationErrorCategory.InvalidData,
                NativeErrorDomain.Win32, 13, "Windows returned an invalid timestamp.", error);
        }
    }

    /// <summary>Attaches the zone's offset to a wall-clock time. In a daylight-saving transition, an ambiguous or
    /// invalid time takes the zone's standard offset, as TimeZoneInfo.GetUtcOffset reports it.</summary>
    internal static DateTimeOffset LocalDate(DateTime value, TimeZoneInfo zone)
    {
        var unspecified = DateTime.SpecifyKind(value, DateTimeKind.Unspecified);
        return new DateTimeOffset(unspecified, zone.GetUtcOffset(unspecified));
    }

    internal static void Check(int hresult, string operation)
    {
        if (hresult < 0) throw HResult(operation, hresult);
    }

    internal static void CheckWin32(int result, string operation)
    {
        if (result == 0) throw Win32(operation, Marshal.GetLastPInvokeError());
    }

    internal static void Windows()
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("Windows administration requires Windows.");
    }

    internal static void Text(string value, string parameterName, bool allowEmpty = false)
    {
        ArgumentNullException.ThrowIfNull(value, parameterName);
        if ((!allowEmpty && string.IsNullOrWhiteSpace(value)) || value.Contains('\0'))
            throw new ArgumentException("The value must be valid text without NUL characters.", parameterName);
    }
}
