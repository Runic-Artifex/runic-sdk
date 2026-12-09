using RunicArtifex.Platform;

namespace RunicArtifex.Desktop;

/// <summary>macOS application configuration: the Dock menu, Open Recent and an application delegate of the application's own.</summary>
/// <remarks>Other platforms ignore these options.</remarks>
public sealed record MacOSDesktopOptions
{
    /// <summary>Gets the items that the application's Dock menu shows above the system's; empty, the default, for none.</summary>
    /// <remarks>
    /// <para>
    /// Items, separators and submenus follow the rules of a context menu; shortcuts are not shown. Choosing an item runs
    /// its command through <see cref="DesktopHost.MenuCommands"/>, as a menu bar item does while no window is key, and an
    /// item is enabled when its <see cref="DesktopMenuItem.IsEnabled"/> is <see langword="true"/> and that target's
    /// <see cref="IDesktopMenuCommandTarget.CanExecute"/> answers <see langword="true"/> as the menu opens.
    /// </para>
    /// <para>
    /// The menu exists while <see cref="DesktopEventLoop"/> runs. With several hosts, the first host started with a Dock
    /// menu supplies it.
    /// </para>
    /// </remarks>
    public IReadOnlyList<DesktopMenuEntry> DockMenu { get; init; } = [];

    /// <summary>
    /// Gets whether the standard File menu starts with Open Recent, the submenu of the documents noted with
    /// <see cref="DesktopHost.AddRecentDocumentAsync"/>; <see langword="false"/>, the default, for none.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Each time the submenu opens, Runic Artifex lists the application's recent documents
    /// (<c>NSDocumentController.recentDocumentURLs</c>, the list the Dock menu also shows), most recent first, with
    /// their display names and file icons, above a Clear Menu item that empties the list and is disabled while it is
    /// empty. Choosing a document delivers its path as an open request (<c>IDesktopOpenRequests.Opened</c> of
    /// RunicArtifex.Platform.MacOS with <c>DesktopOpenOptions.IncludeFiles</c>), as choosing it in the Dock or opening it in the
    /// Finder does; the open requests keep it until they are created. Declared items of a
    /// <see cref="DesktopMenuRole.File"/> menu, such as Open…, come before it.
    /// </para>
    /// <para>
    /// The menu uses public AppKit API only, so the App Sandbox grants no access to a document chosen in it: a
    /// sandboxed application keeps a bookmark of each document (A1: <c>ISaveFileLease.CreateBookmarkAsync</c>), finds
    /// the one for the delivered path and reopens the document with <c>IDesktopFileBookmarks.OpenDocumentAsync</c>.
    /// </para>
    /// <para>
    /// Runic Artifex adds Open Recent to the main menu that it completes, as the other standard menus, not to a main menu of
    /// the application's own. <see cref="DesktopStandardMenuTitles.OpenRecent"/> and
    /// <see cref="DesktopStandardMenuTitles.ClearMenu"/> give the titles. The first host started with this option
    /// adds it; the menu stays for the process.
    /// </para>
    /// </remarks>
    public bool OpenRecentMenu { get; init; }

    /// <summary>
    /// Gets an Objective-C object that implements <c>NSApplicationDelegate</c> methods of the application's own, or 0,
    /// the default, for none.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <see cref="DesktopEventLoop"/> sets Runic Artifex's own application delegate before the application's code runs; an
    /// application that sets <c>NSApp.delegate</c> itself replaces it and loses quit handling, reopen, the Dock menu, open
    /// requests and universal links. Runic Artifex's delegate forwards every message it does not handle to this object, such as
    /// <c>applicationDidFinishLaunching:</c>, <c>applicationDidBecomeActive:</c> or
    /// <c>applicationShouldTerminateAfterLastWindowClosed:</c>, and also <c>applicationWillFinishLaunching:</c>
    /// after its own handling. It asks this object when Runic Artifex does not answer: a Dock menu while
    /// <see cref="DockMenu"/> is empty, a continued user activity that is not one of the application's universal links,
    /// and reopen, whose answer it uses after raising <see cref="DesktopHost.ReopenRequested"/>.
    /// <c>applicationShouldTerminate:</c> is Runic Artifex's: use <see cref="DesktopHostOptions.ConfirmQuitAsync"/>. The
    /// open-documents and get-URL Apple events go to the open requests of RunicArtifex.Platform.MacOS, not to
    /// <c>application:openURLs:</c>.
    /// </para>
    /// <para>Runic Artifex retains the object for the process lifetime. The first host started with one supplies it.</para>
    /// </remarks>
    public nint ForwardingApplicationDelegate { get; init; }
}
