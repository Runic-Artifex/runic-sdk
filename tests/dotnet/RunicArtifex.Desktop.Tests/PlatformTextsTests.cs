using System.Net;
using RunicArtifex.Desktop.Internal;
using RunicArtifex.Platform;
using TUnit.Core;

namespace RunicArtifex.Desktop.Tests;

// S4 (L3-7, L3-8, L3-21): the text Runic Artifex itself shows comes from DesktopPlatformTexts.Current, which the application
// replaces at run time; the error pages take the window's language and direction.
public sealed class PlatformTextsTests
{
    [Test]
    public void TheTextsDefaultToEnglishAndAreCheckedWhenSet()
    {
        try
        {
            var defaults = DesktopPlatformTexts.Current;
            Assert.Equal("Untitled", defaults.UntitledFileName);
            Assert.Equal("Open file", defaults.OpenFileTitle);
            Assert.Equal("Loading…", defaults.LoadingTitle);
            Assert.Null(defaults.ControlKeyName);
            DesktopPlatformTexts.Current = new DesktopPlatformTexts { UntitledFileName = "Unbenannt" };
            Assert.Equal("Unbenannt", DesktopPlatformTexts.Current.UntitledFileName);
            DesktopPlatformTexts.Current = null!;
            Assert.Equal("Untitled", DesktopPlatformTexts.Current.UntitledFileName);
            Assert.Throws<ArgumentException>(() => DesktopPlatformTexts.Current = new DesktopPlatformTexts { SaveFileTitle = " " });
            Assert.Throws<ArgumentException>(() => DesktopPlatformTexts.Current = new DesktopPlatformTexts { UntitledFileName = "a/b" });
            Assert.Throws<ArgumentException>(() => DesktopPlatformTexts.Current = new DesktopPlatformTexts { ControlKeyName = "St\0rg" });
            Assert.Throws<ArgumentException>(() => DesktopPlatformTexts.Current = new DesktopPlatformTexts { AccessDeniedTitle = new string('x', 1025) });
            Assert.Throws<ArgumentException>(() => DesktopPlatformTexts.Current = new DesktopPlatformTexts { LoadingTitle = "" });
            Assert.Equal("Untitled", DesktopPlatformTexts.Current.UntitledFileName);
        }
        finally { DesktopPlatformTexts.Current = null!; }
    }

    [Test]
    public void ShortcutLabelsTakeTheApplicationsModifierNames()
    {
        var shortcut = DesktopShortcut.Parse("Primary+Alt+Shift+S");
        try
        {
            if (!OperatingSystem.IsWindows())
                Assert.Equal("Ctrl+Alt+Shift+S", DesktopMenuPlanner.MapShortcut(shortcut, MenuPlatform.Windows).DisplayText);
            DesktopPlatformTexts.Current = new DesktopPlatformTexts { ControlKeyName = "Strg", ShiftKeyName = "Umschalt", AltKeyName = "Alt" };
            Assert.Equal("Strg+Alt+Umschalt+S", DesktopMenuPlanner.MapShortcut(shortcut, MenuPlatform.Windows).DisplayText);
            Assert.Equal("Umschalt+Strg+Alt+S", DesktopMenuPlanner.MapShortcut(shortcut, MenuPlatform.Linux).DisplayText);
            Assert.Equal("Strg+Alt+Umschalt+S‏".TrimEnd('‏'), DesktopMenuPlanner.MapShortcut(shortcut, MenuPlatform.Windows).DisplayText);
            // macOS draws its symbols; the names do not apply.
            Assert.Equal("⌥⇧⌘S", DesktopMenuPlanner.MapShortcut(shortcut, MenuPlatform.MacOS).DisplayText);
            // The Win32 label of a planned item carries them.
            var plan = DesktopMenuPlanner.PlanBar([new DesktopMenu("File", [new DesktopMenuItem("Save", "file.save") { Shortcut = DesktopShortcut.Parse("Primary+S") }])],
                MenuPlatform.Windows);
            Assert.EndsWith("\tStrg+S", plan[0].Children[0].Win32Label, StringComparison.Ordinal);
        }
        finally { DesktopPlatformTexts.Current = null!; }
    }

    [Test]
    public void ShortcutLabelsTakeTheKeyboardLayoutsNamesFromOneSourceAndAnnounceAChange()
    {
        var shortcut = DesktopShortcut.Parse("Primary+Alt+Shift+S");
        var changes = 0;
        void OnChanged(object? sender, EventArgs args) => changes++;
        ShortcutModifierNames.Changed += OnChanged;
        try
        {
            // The names a Windows window thread read from its keyboard layout, for every bar that plans after it.
            ShortcutModifierNames.UseLayoutNames("Strg", "Umschalt", "Alt");
            Assert.Equal(1, changes);
            Assert.Equal("Strg+Alt+Umschalt+S", DesktopMenuPlanner.MapShortcut(shortcut, MenuPlatform.Windows).DisplayText);
            // Linux labels stay English: the layout's names are Windows'.
            Assert.Equal("Shift+Ctrl+Alt+S", DesktopMenuPlanner.MapShortcut(shortcut, MenuPlatform.Linux).DisplayText);
            ShortcutModifierNames.UseLayoutNames("Strg", "Umschalt", "Alt");
            Assert.Equal(1, changes);

            // One name of the application's makes it the source of all three; the others are English, not the layout's.
            DesktopPlatformTexts.Current = new DesktopPlatformTexts { ControlKeyName = "Ctrl" };
            Assert.Equal("Ctrl+Alt+Shift+S", DesktopMenuPlanner.MapShortcut(shortcut, MenuPlatform.Windows).DisplayText);
            DesktopPlatformTexts.Current = null!;

            // A layout that lacks a name gives no names: English for all three.
            ShortcutModifierNames.UseLayoutNames("Strg", null, "Alt");
            Assert.Equal(2, changes);
            Assert.Equal("Ctrl+Alt+Shift+S", DesktopMenuPlanner.MapShortcut(shortcut, MenuPlatform.Windows).DisplayText);
            ShortcutModifierNames.UseLayoutNames("Ctrl", "Maj", "Alt");
            Assert.Equal(3, changes);
            Assert.Equal("Ctrl+Alt+Maj+S", DesktopMenuPlanner.MapShortcut(shortcut, MenuPlatform.Windows).DisplayText);
        }
        finally
        {
            ShortcutModifierNames.Changed -= OnChanged;
            ShortcutModifierNames.UseLayoutNames(null, null, null);
            DesktopPlatformTexts.Current = null!;
        }
    }

    [Test]
    public async Task TheResourceUnavailablePageIsInTheWindowsLanguageAndDirection()
    {
        await using var window = new WebUiWindow();
        var url = await window.StartServerAsync("<h1>page</h1>");
        using var client = new HttpClient { BaseAddress = url };
        try
        {
            var english = await client.GetAsync("missing.txt");
            Assert.Equal(HttpStatusCode.NotFound, english.StatusCode);
            var page = await english.Content.ReadAsStringAsync();
            Assert.StartsWith("<html><head><meta charset=\"utf-8\"><title>Resource Not Available</title>", page, StringComparison.Ordinal);

            DesktopPlatformTexts.Current = new DesktopPlatformTexts
            {
                ResourceUnavailableTitle = "غير متاح", ResourceUnavailableMessage = "المورد <المطلوب> غير متاح.",
            };
            window.PageLanguage = "ar-EG";
            page = await client.GetStringAsyncAllowingNotFound("missing.txt");
            Assert.StartsWith("<html lang=\"ar-EG\" dir=\"rtl\">", page, StringComparison.Ordinal);
            Assert.Contains("<title>غير متاح</title>", page, StringComparison.Ordinal);
            Assert.Contains("المورد &lt;المطلوب&gt; غير متاح.", page, StringComparison.Ordinal);
            window.PageLanguage = "de";
            Assert.StartsWith("<html lang=\"de\" dir=\"ltr\">", await client.GetStringAsyncAllowingNotFound("missing.txt"), StringComparison.Ordinal);
            // An extension is not a script: Arabic with Latin digits stays right to left, English with the Hebrew
            // calendar left to right, with culture data and without it (InvariantGlobalization).
            window.PageLanguage = "ar-u-nu-latn";
            Assert.StartsWith("<html lang=\"ar-u-nu-latn\" dir=\"rtl\">", await client.GetStringAsyncAllowingNotFound("missing.txt"), StringComparison.Ordinal);
            window.PageLanguage = "en-u-ca-hebr";
            Assert.StartsWith("<html lang=\"en-u-ca-hebr\" dir=\"ltr\">", await client.GetStringAsyncAllowingNotFound("missing.txt"), StringComparison.Ordinal);
            Assert.Throws<ArgumentException>(() => window.PageLanguage = "de\"><script>");
        }
        finally { DesktopPlatformTexts.Current = null!; }
    }
}

internal static class NotFoundPages
{
    internal static async Task<string> GetStringAsyncAllowingNotFound(this HttpClient client, string path)
    {
        using var response = await client.GetAsync(path);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        return await response.Content.ReadAsStringAsync();
    }
}
