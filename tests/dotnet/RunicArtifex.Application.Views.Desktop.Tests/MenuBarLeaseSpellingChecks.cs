extern alias cswebui;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging.Abstractions;
using RunicArtifex.Application.Testing;
using RunicArtifex.Application.Views;
using RunicArtifex.Platform;
using TUnit.Core;
using WebUiMenuBar = cswebui::RunicArtifex.Application.Views.CsWebUi.CsWebUiMenuBar;
using WebUiMenuBarPageWindow = cswebui::RunicArtifex.Application.Views.CsWebUi.CsWebUiMenuBarPageWindow;
using WebUiMenuBarRoutes = cswebui::RunicArtifex.Application.Views.Menus.MenuBarPageRoutes;
using WebUiMenuCommands = cswebui::RunicArtifex.Application.Views.Menus.MenuCommandBinding;

// The shortcut lease in the rename window (specs/desktop/menu-bar-page.md, "Shortcut lease"): the default owner's value,
// which returns the "app" lease, is "rax" through 0.24 and "rax" after the rename of 0.25. The host accepts both under
// either route name, and its reply is the connection's state, which names the owner "app", "host" or "page" whichever
// spelling the request used. Any other value is refused and leaves the lease as it was.
internal sealed class MenuBarLeaseSpellingChecks
{
    // The route and the default owner under their former names, which the rename of 0.25 keeps.
    private const string FormerRoute = "runic.menu-bar";  // rax-rename: keep
    private const string FormerDefaultShortcuts = "runic";  // rax-rename: keep

    [Test]
    public async Task BothSpellingsOfTheDefaultOwnerReturnTheLease()
    {
        using var transport = new InMemoryBridgeTransport();
        using var session = new WindowContentSession(transport, new WindowContentSessionOptions { IncludeFailureDetail = false });
        var bar = new WebUiMenuBar([new DesktopMenu("File", [new DesktopMenuItem("New", "file.new")])]);
        using var routes = new WebUiMenuBarRoutes(bar, transport, NullLogger.Instance);
        using var commands = await WebUiMenuCommands.BindAsync(bar, session.ModelContext, _ => null, NullLogger.Instance, window: session);
        routes.Attach(new WebUiMenuBarPageWindow(bar, commands), commands);
        Send(transport, """{"kind":"hello","protocol":5,"session":"s-1","client":{"name":"t","version":"1"}}""");

        foreach (var route in new[] { FormerRoute, "rax.menu-bar" })
        {
            foreach (var owner in new[] { FormerDefaultShortcuts, "rax" })
            {
                Require(Owner(Lease(transport, route, "app")) == "app", $"{route}: the app lease was not taken.");
                var returned = Lease(transport, route, owner);
                Require(Owner(returned) == "page", $"{route}, {owner}: the lease was not returned: {returned}");
            }
        }

        // Another value, including another case of either spelling, is refused and leaves the lease as it was.
        Require(Owner(Lease(transport, FormerRoute, "app")) == "app", "The app lease was not taken.");
        foreach (var owner in new[] { "none", "host", "page", "Rax", "RUNIC", "" })
        {
            var refused = Lease(transport, "rax.menu-bar", owner);
            Require(refused["error"]?["reason"]?.GetValue<string>() == "invalid-request", $"{owner}: {refused}");
        }
        var watched = Send(transport, $$"""{"kind":"menu-bar-watch","route":"{{FormerRoute}}"}""");
        Require(Owner(watched) == "app", $"A refused value changed the lease: {watched}");
    }

    private static JsonObject Lease(InMemoryBridgeTransport transport, string route, string owner) =>
        Send(transport, $$"""{"kind":"menu-bar-shortcuts","route":"{{route}}","shortcuts":"{{owner}}"}""");

    private static string? Owner(JsonObject reply) => reply["state"]?["shortcuts"]?.GetValue<string>();

    private static JsonObject Send(InMemoryBridgeTransport transport, string json) =>
        JsonNode.Parse(transport.Request(json, InMemoryBridgeTransport.DefaultConnectionKey, InMemoryBridgeTransport.DefaultConnectionKey))!.AsObject();

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
