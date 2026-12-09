using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;
using System.Xml.Linq;

namespace RunicArtifex.Application.Tool.Packaging;

/// <summary>
/// <c>package macos</c>: an .app bundle (code in Contents/MacOS; the frontend, icon and other files in Contents/Resources)
/// signed inside out with the hardened runtime, in a disk image. Ad-hoc signed unless the consumer passes a Developer ID with
/// <c>--sign</c>; notarized and stapled with <c>--notary-profile</c>. For osx-arm64 only: Runic Artifex does not target Intel Macs.
/// <c>--sandbox</c> (<c>RaxMacSandbox</c>) signs it for the App Sandbox, <c>--provisioning-profile</c> embeds a profile
/// and its identifiers, and <c>--pkg</c> also writes an installer package with productbuild, as App Store Connect
/// takes it (D045.5, D045.6). Nothing is uploaded.
/// </summary>
internal static class MacOSPackager
{
    internal static async Task RunAsync(PackageContext context, CancellationToken cancellationToken)
    {
        PackageIdentity identity = context.Identity;
        string icon = context.RequireIcon();
        string codesign = PackageTools.Require("codesign", "the Xcode command line tools (xcode-select --install)");
        string sips = PackageTools.Require("sips", "macOS");
        string iconutil = PackageTools.Require("iconutil", "the Xcode command line tools (xcode-select --install)");
        string ditto = PackageTools.Require("ditto", "macOS");
        string hdiutil = PackageTools.Require("hdiutil", "macOS");
        string? xcrun = context.Options.NotaryProfile is { Length: > 0 } ? PackageTools.Require("xcrun", "the Xcode command line tools (xcode-select --install)") : null;
        string? productbuild = context.Options.InstallerPackage ? PackageTools.Require("productbuild", "the Xcode command line tools (xcode-select --install)") : null;
        string? security = context.Options.ProvisioningProfile is { Length: > 0 } ? PackageTools.Require("security", "macOS") : null;
        string output = context.Output;
        bool sandbox = context.Options.Sandbox || identity.MacSandbox;
        string? profile = null;
        ProfileIdentity? profileIdentity = null;
        if (context.Options.ProvisioningProfile is { Length: > 0 } selectedProfile)
        {
            profile = Path.GetFullPath(selectedProfile, Environment.CurrentDirectory);
            if (!File.Exists(profile))
                throw new DevDevelopmentException(PackageCodes.ValidationFailed, "The provisioning profile does not exist.", $"Profile: {profile}\n");
            // The profile is a CMS-signed property list; security decodes it without the keychain.
            string decoded = await PackageTools.RunAsync(security!, ["cms", "-D", "-i", profile], output, cancellationToken,
                PackageCodes.ValidationFailed, capture: true).ConfigureAwait(false);
            profileIdentity = ReadProfile(decoded, identity.Id);
        }

        string app = Path.Combine(output, $"{identity.Name}.app");
        PackageTools.Delete(app);
        string resources = Path.Combine(app, "Contents", "Resources");
        string published = Path.Combine(output, $"publish-{context.Runtime}");
        await context.PublishAsync(context.Runtime, published, cancellationToken).ConfigureAwait(false);
        // Code in Contents/MacOS, everything else in Contents/Resources: the frontend, which Runic Artifex finds in
        // Contents/Resources/www, and other files with a link in Contents/MacOS. An application that embeds its frontend
        // (RaxApplicationFrontendDelivery=Embedded) publishes none.
        IReadOnlyList<NestedCode> nested = MacOSBundleLayout.Place(published, app, identity.Executable);
        await IcnsAsync(sips, iconutil, icon, Path.Combine(resources, "icon.icns"), output, cancellationToken).ConfigureAwait(false);
        Dictionary<string, string> fields = PackageManifests.Fields(identity, PackageTarget.MacOS);
        string info = PackageManifests.Render(identity, "macos/Info.plist", fields);
        CheckInfo(info, identity);
        await File.WriteAllTextAsync(Path.Combine(app, "Contents", "Info.plist"), info, cancellationToken).ConfigureAwait(false);
        await WriteLocalizationsAsync(identity, resources, cancellationToken).ConfigureAwait(false);
        string[] devices = DeviceEntitlements(identity);
        fields["Entitlements"] = Entitlements(sandbox, profileIdentity, devices);
        string entitlementsText = PackageManifests.Render(identity, "macos/entitlements.plist", fields);
        CheckEntitlements(entitlementsText, sandbox, profileIdentity, devices);
        string entitlements = Path.Combine(output, "entitlements.plist");
        await File.WriteAllTextAsync(entitlements, entitlementsText, cancellationToken).ConfigureAwait(false);
        string? inherit = null;
        if (sandbox && nested.Any(code => code.Kind == MachOKind.Executable))
        {
            inherit = Path.Combine(output, "inherit-entitlements.plist");
            await File.WriteAllTextAsync(inherit, MacOSBundleLayout.InheritEntitlements, cancellationToken).ConfigureAwait(false);
        }
        if (profile is not null) PackageTools.CopyFile(profile, ProfilePath(app));

        string signingIdentity = context.Options.SigningIdentity is { Length: > 0 } selected ? selected : "-";
        bool adhoc = signingIdentity == "-";
        // Inside out, each nested library and executable before the bundle, as notarization requires; --deep would sign
        // them all with the bundle's entitlements.
        foreach (IReadOnlyList<string> arguments in MacOSBundleLayout.SigningCommands(signingIdentity, entitlements, inherit, app, nested))
            await PackageTools.RunAsync(codesign, arguments, output, cancellationToken).ConfigureAwait(false);
        await PackageTools.RunAsync(codesign, ["--verify", "--deep", "--strict", "--verbose=2", app], output, cancellationToken, PackageCodes.ValidationFailed).ConfigureAwait(false);
        File.Delete(entitlements);
        if (inherit is not null) File.Delete(inherit);
        context.Add(app, "app", adhoc ? "adhoc" : "identity");

        string staging = Path.Combine(output, "dmg");
        PackageTools.Delete(staging);
        Directory.CreateDirectory(staging);
        await PackageTools.RunAsync(ditto, [app, Path.Combine(staging, Path.GetFileName(app))], output, cancellationToken).ConfigureAwait(false);
        File.CreateSymbolicLink(Path.Combine(staging, "Applications"), "/Applications");
        string dmg = Path.Combine(output, $"{identity.Name}-{identity.Version}.dmg");
        PackageTools.Delete(dmg);
        await CreateDiskImageAsync(hdiutil, ["create", "-volname", identity.Name, "-srcfolder", staging, "-format", "UDZO", "-ov", dmg],
            output, cancellationToken).ConfigureAwait(false);
        PackageTools.Delete(staging);
        if (!adhoc)
            await PackageTools.RunAsync(codesign, ["--force", "--timestamp", "--sign", signingIdentity, dmg], output, cancellationToken).ConfigureAwait(false);
        if (context.Options.NotaryProfile is { Length: > 0 } notaryProfile)
        {
            await PackageTools.RunAsync(xcrun!, ["notarytool", "submit", dmg, "--keychain-profile", notaryProfile, "--wait"], output, cancellationToken).ConfigureAwait(false);
            await PackageTools.RunAsync(xcrun!, ["stapler", "staple", dmg], output, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            context.Warn(PackageCodes.NotNotarized, adhoc
                ? "The bundle is ad-hoc signed and the disk image is not notarized: Gatekeeper blocks it on other Macs until you sign it with a Developer ID (--sign) and notarize it (--notary-profile)."
                : "The disk image is not notarized: Gatekeeper blocks it on other Macs until it is (--notary-profile).");
        }
        context.Add(dmg, "dmg", adhoc ? "none" : "identity");

        if (productbuild is not null)
        {
            string pkg = Path.Combine(output, $"{identity.Name}-{identity.Version}.pkg");
            PackageTools.Delete(pkg);
            string? installer = context.Options.InstallerSigningIdentity is { Length: > 0 } selectedInstaller ? selectedInstaller : null;
            await PackageTools.RunAsync(productbuild, ProductbuildArguments(app, installer, pkg), output, cancellationToken).ConfigureAwait(false);
            if (installer is null)
            {
                context.Warn(PackageCodes.Unsigned,
                    "The installer package is unsigned: App Store Connect and Gatekeeper accept it only signed with an installer identity (--installer-sign).");
            }
            else if (context.Options.NotaryProfile is { Length: > 0 } pkgProfile)
            {
                // A Developer ID Installer package outside the App Store is notarized as the disk image is.
                await PackageTools.RunAsync(xcrun!, ["notarytool", "submit", pkg, "--keychain-profile", pkgProfile, "--wait"], output, cancellationToken).ConfigureAwait(false);
                await PackageTools.RunAsync(xcrun!, ["stapler", "staple", pkg], output, cancellationToken).ConfigureAwait(false);
            }
            context.Add(pkg, "pkg", installer is null ? "none" : "identity");
        }
    }

    /// <summary>The App Sandbox entitlements that a Runic Artifex Desktop application needs.</summary>
    /// <remarks>
    /// Every page is served from a loopback listener with a WebSocket bridge, also to WKWebView, so the process listens
    /// (network.server) and WebKit connects to it (network.client). File dialogs grant the selected files
    /// (files.user-selected.read-write), and security-scoped bookmarks keep them (files.bookmarks.app-scope).
    /// </remarks>
    // hdiutil create attaches the new image to copy the staged bundle onto it, and fails now and then while Disk
    // Arbitration or Spotlight is still busy with another image: "Resource busy" or "Resource temporarily unavailable"
    // (EAGAIN), as on the hosted macOS runners (sdk#1018). Those failures are retried 2, 4, 8, 16 and 30 s apart, 60 s in
    // all; -ov replaces what a failed attempt wrote. Any other failure, and the last one, fails the package.
    internal static readonly TimeSpan[] DiskImageRetryDelays =
        [TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(4), TimeSpan.FromSeconds(8), TimeSpan.FromSeconds(16), TimeSpan.FromSeconds(30)];

    internal static bool IsTransientDiskImageFailure(string errors) =>
        errors.Contains("Resource busy", StringComparison.Ordinal) || errors.Contains("Resource temporarily unavailable", StringComparison.Ordinal);

    private static async Task CreateDiskImageAsync(string hdiutil, IReadOnlyList<string> arguments, string output, CancellationToken cancellationToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            var errors = new StringBuilder();
            try
            {
                await PackageTools.RunAsync(hdiutil, arguments, output, cancellationToken, errors: errors).ConfigureAwait(false);
                return;
            }
            catch (DevDevelopmentException) when (attempt <= DiskImageRetryDelays.Length && IsTransientDiskImageFailure(errors.ToString()))
            {
                var delay = DiskImageRetryDelays[attempt - 1];
                Console.Out.WriteLine($"hdiutil create failed with a transient error (attempt {attempt} of {DiskImageRetryDelays.Length + 1}); retrying in {delay.TotalSeconds} s.");
                await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    internal static readonly string[] SandboxEntitlements =
    [
        "com.apple.security.app-sandbox",
        "com.apple.security.network.server",
        "com.apple.security.network.client",
        "com.apple.security.files.user-selected.read-write",
        "com.apple.security.files.bookmarks.app-scope",
    ];

    /// <summary>What a provisioning profile grants the bundle: its application identifier and team.</summary>
    internal sealed record ProfileIdentity(string ApplicationIdentifier, string TeamIdentifier);

    /// <summary>
    /// The device entitlements the hardened runtime and the App Sandbox require before macOS lets the application, or
    /// the WKWebView in it, use the camera or the microphone: one for each usage description the project sets
    /// (<c>RaxMacCameraUsageDescription</c>, <c>RaxMacMicrophoneUsageDescription</c>).
    /// </summary>
    internal static string[] DeviceEntitlements(PackageIdentity identity) =>
    [
        .. identity.MacCameraUsageDescription is null ? Array.Empty<string>() : ["com.apple.security.device.camera"],
        .. identity.MacMicrophoneUsageDescription is null ? Array.Empty<string>() : ["com.apple.security.device.audio-input"],
    ];

    /// <summary>The Entitlements field: the sandbox entitlements, the device entitlements, and the profile's identifiers,
    /// which App Store Connect checks against the embedded profile.</summary>
    internal static string Entitlements(bool sandbox, ProfileIdentity? profile, IReadOnlyList<string>? devices = null)
    {
        var text = new StringBuilder();
        IEnumerable<string> keys = [.. sandbox ? SandboxEntitlements : [], .. devices ?? []];
        foreach (string key in keys) text.Append(CultureInfo.InvariantCulture, $"\n  <key>{key}</key><true/>");
        if (profile is not null)
        {
            text.Append(CultureInfo.InvariantCulture, $"\n  <key>com.apple.application-identifier</key><string>{PackageManifests.EscapeXml(profile.ApplicationIdentifier)}</string>");
            text.Append(CultureInfo.InvariantCulture, $"\n  <key>com.apple.developer.team-identifier</key><string>{PackageManifests.EscapeXml(profile.TeamIdentifier)}</string>");
        }
        return text.ToString();
    }

    /// <summary>
    /// Checks the filled entitlements: a property list without a key twice, which enables the sandbox when it was asked
    /// for and carries the device entitlements and the profile's identifiers. An override without the Entitlements field
    /// fails here instead of signing a bundle that silently lacks them.
    /// </summary>
    internal static void CheckEntitlements(string text, bool sandbox, ProfileIdentity? profile, IReadOnlyList<string>? devices = null)
    {
        Dictionary<string, XElement> entries;
        try
        {
            XElement dict = XDocument.Parse(text, LoadOptions.None).Root?.Element("dict")
                ?? throw new XmlException("The property list has no dict.");
            entries = new Dictionary<string, XElement>(StringComparer.Ordinal);
            foreach (XElement key in dict.Elements("key"))
            {
                if (!entries.TryAdd(key.Value, key.ElementsAfterSelf().FirstOrDefault() ?? key))
                    throw new DevDevelopmentException(PackageCodes.ValidationFailed, $"The manifest macos/entitlements.plist has the key {key.Value} twice.");
            }
        }
        catch (XmlException error)
        {
            throw new DevDevelopmentException(PackageCodes.ValidationFailed, "The manifest macos/entitlements.plist is not a property list.", error.Message + "\n");
        }
        var required = new List<string>();
        if (sandbox) required.AddRange(SandboxEntitlements);
        required.AddRange(devices ?? []);
        if (profile is not null) required.AddRange(["com.apple.application-identifier", "com.apple.developer.team-identifier"]);
        foreach (string key in required)
        {
            if (!entries.ContainsKey(key))
            {
                throw new DevDevelopmentException(PackageCodes.ValidationFailed,
                    $"The manifest macos/entitlements.plist has no {key}. Add {{{{Entitlements}}}} to its dict, which fills it for --sandbox, --provisioning-profile and the usage descriptions.");
            }
        }
        if (sandbox && entries["com.apple.security.app-sandbox"].Name != "true")
            throw new DevDevelopmentException(PackageCodes.ValidationFailed, "The manifest macos/entitlements.plist turns com.apple.security.app-sandbox off.");
    }

    /// <summary>
    /// RaxApplicationLocales: a <c>Contents/Resources/&lt;tag&gt;.lproj</c> for each locale, which macOS reads as a
    /// localization of the bundle, with an <c>InfoPlist.strings</c> that names the application in that language when the
    /// project gives a name (the <c>Name</c> metadata of a <c>RaxApplicationLocale</c> item).
    /// </summary>
    internal static async Task WriteLocalizationsAsync(PackageIdentity identity, string resources, CancellationToken cancellationToken)
    {
        foreach (PackageLocale locale in identity.Locales)
        {
            string folder = Path.Combine(resources, locale.Tag + ".lproj");
            Directory.CreateDirectory(folder);
            if (PackageManifests.MacOSInfoStrings(locale) is { } strings)
            {
                await File.WriteAllTextAsync(Path.Combine(folder, "InfoPlist.strings"), strings, new System.Text.UTF8Encoding(false),
                    cancellationToken).ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// Checks the filled Info.plist for the usage descriptions the project sets: macOS ends or refuses camera and
    /// microphone access without them, so an override without the UsageDescriptions field fails here.
    /// </summary>
    internal static void CheckInfo(string text, PackageIdentity identity)
    {
        foreach ((string key, string? value, string property) in new[]
        {
            ("NSCameraUsageDescription", identity.MacCameraUsageDescription, "RaxMacCameraUsageDescription"),
            ("NSMicrophoneUsageDescription", identity.MacMicrophoneUsageDescription, "RaxMacMicrophoneUsageDescription"),
        })
        {
            if (value is not null && !text.Contains($"<key>{key}</key>", StringComparison.Ordinal))
            {
                throw new DevDevelopmentException(PackageCodes.ValidationFailed,
                    $"The manifest macos/Info.plist has no {key}, which {property} sets. Add {{{{UsageDescriptions}}}} to its dict.");
            }
        }
    }

    /// <summary>
    /// Reads a decoded provisioning profile (<c>security cms -D</c>): its team and the application identifier it grants,
    /// which must be <c>TEAMID.&lt;ApplicationId&gt;</c> or a wildcard that covers it.
    /// </summary>
    internal static ProfileIdentity ReadProfile(string plist, string bundleIdentifier)
    {
        XElement? root;
        try { root = XDocument.Parse(plist).Root?.Element("dict"); }
        catch (XmlException error)
        {
            throw new DevDevelopmentException(PackageCodes.ValidationFailed, "The provisioning profile is not a property list.", error.Message + "\n");
        }
        string? team = Value(root, "TeamIdentifier")?.Elements("string").FirstOrDefault()?.Value;
        string? granted = Value(Value(root, "Entitlements"), "com.apple.application-identifier")?.Value;
        if (team is null || granted is null)
        {
            throw new DevDevelopmentException(PackageCodes.ValidationFailed,
                "The provisioning profile names no team or com.apple.application-identifier; use a macOS profile from your Apple Developer account.");
        }
        string expected = $"{team}.{bundleIdentifier}";
        bool covers = granted == expected
            || granted.EndsWith('*') && expected.StartsWith(granted[..^1], StringComparison.Ordinal) && granted.StartsWith(team + ".", StringComparison.Ordinal);
        if (!covers)
        {
            throw new DevDevelopmentException(PackageCodes.ValidationFailed,
                $"The provisioning profile is for {granted}, not ApplicationId {bundleIdentifier} of team {team}.");
        }
        return new ProfileIdentity(expected, team);

        static XElement? Value(XElement? dict, string key) =>
            dict?.Elements("key").FirstOrDefault(element => element.Value == key)?.ElementsAfterSelf().FirstOrDefault();
    }

    /// <summary>Where the bundle carries its provisioning profile.</summary>
    internal static string ProfilePath(string app) => Path.Combine(app, "Contents", "embedded.provisionprofile");

    /// <summary>
    /// productbuild for the bundle as a product archive that installs it in /Applications, as App Store Connect and
    /// Installer take it; signed with an installer identity when one is given.
    /// </summary>
    internal static IReadOnlyList<string> ProductbuildArguments(string app, string? installerIdentity, string pkg) =>
        ["--component", app, "/Applications", .. installerIdentity is null ? Array.Empty<string>() : ["--sign", installerIdentity], pkg];

    /// <summary>An .icns from the 512 px PNG: iconutil reads an .iconset folder of the standard sizes.</summary>
    private static async Task IcnsAsync(string sips, string iconutil, string png, string destination, string output, CancellationToken cancellationToken)
    {
        string iconset = Path.Combine(output, "icon.iconset");
        PackageTools.Delete(iconset);
        Directory.CreateDirectory(iconset);
        foreach (int size in new[] { 16, 32, 128, 256, 512 })
        {
            string text = size.ToString(CultureInfo.InvariantCulture);
            await PackageTools.RunAsync(sips, ["-z", text, text, png, "--out", Path.Combine(iconset, $"icon_{size}x{size}.png")],
                output, cancellationToken, capture: true).ConfigureAwait(false);
            // Every size at 2x too: the Mac App Store requires the 512 px icon at 2x, 1024 px, which a 512 px source scales up.
            string twice = (size * 2).ToString(CultureInfo.InvariantCulture);
            await PackageTools.RunAsync(sips, ["-z", twice, twice, png, "--out", Path.Combine(iconset, $"icon_{size}x{size}@2x.png")],
                output, cancellationToken, capture: true).ConfigureAwait(false);
        }
        await PackageTools.RunAsync(iconutil, ["-c", "icns", iconset, "-o", destination], output, cancellationToken).ConfigureAwait(false);
        PackageTools.Delete(iconset);
    }
}
