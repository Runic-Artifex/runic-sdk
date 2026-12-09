using RunicArtifex.Desktop.Internal;
using TUnit.Core;

namespace RunicArtifex.Desktop.Tests;

// Editing keys in an editable target belong to the page (D089.21): WindowsMenuKeys.Script does not report them to the
// host, so a menu shortcut bound to Ctrl+Backspace does not also run while a text field erases a word. Keys without an
// editing meaning in the field, and every key outside an editable target, still reach the bar. The script runs in
// Node with a WebView2 shim; each case is a trusted keydown on a target that has the members the script reads.
public sealed class WindowsMenuKeysEditingTests
{
    private const string Token = "0123456789abcdef0123456789abcdef";

    // argv: the script and the cases as JSON. Writes, per case, whether the key was reported.
    private const string Harness = """
        "use strict";
        const fs = require("fs");
        const [scriptPath, casesJson] = process.argv.slice(2);
        const posted = [];
        const listeners = [];
        const timers = [];
        globalThis.top = globalThis;
        globalThis.chrome = { webview: { postMessage(message) { posted.push(message); } } };
        globalThis.addEventListener = (type, listener) => { if (type === "keydown") listeners.push(listener); };
        globalThis.setTimeout = callback => { timers.push(callback); return 0; };
        (0, eval)(fs.readFileSync(scriptPath, "utf8"));

        const document = designMode => ({ designMode: designMode ? "on" : "off" });
        const targets = {
          none: () => null,
          body: () => ({ localName: "body", isContentEditable: false, ownerDocument: document(false) }),
          button: () => ({ localName: "button", type: "submit", isContentEditable: false, ownerDocument: document(false) }),
          text: () => ({ localName: "input", type: "text", readOnly: false, disabled: false, isContentEditable: false, ownerDocument: document(false) }),
          search: () => ({ localName: "input", type: "search", readOnly: false, disabled: false, isContentEditable: false, ownerDocument: document(false) }),
          password: () => ({ localName: "input", type: "password", readOnly: false, disabled: false, isContentEditable: false, ownerDocument: document(false) }),
          checkbox: () => ({ localName: "input", type: "checkbox", readOnly: false, disabled: false, isContentEditable: false, ownerDocument: document(false) }),
          readonly: () => ({ localName: "input", type: "text", readOnly: true, disabled: false, isContentEditable: false, ownerDocument: document(false) }),
          textarea: () => ({ localName: "textarea", readOnly: false, disabled: false, isContentEditable: false, ownerDocument: document(false) }),
          contenteditable: () => ({ localName: "div", isContentEditable: true, ownerDocument: document(false) }),
          designmode: () => ({ localName: "body", isContentEditable: false, ownerDocument: document(true) }),
          throwing: () => ({ get localName() { throw new Error("page"); }, isContentEditable: false, ownerDocument: document(false) }),
        };

        const results = [];
        for (const { target, key, keyCode, ctrl = false, shift = false, alt = false, meta = false, prevented = false, shadow = false } of JSON.parse(casesJson)) {
          const element = targets[target]();
          const event = {
            isTrusted: true, isComposing: false, key, keyCode, ctrlKey: ctrl, shiftKey: shift, altKey: alt, metaKey: meta,
            defaultPrevented: false, getModifierState: () => false,
            // Inside a shadow root the event's target is the host; the path starts at the element.
            target: shadow ? targets.body() : element,
            composedPath: () => element ? [element] : [],
          };
          const before = posted.length;
          for (const listener of listeners) listener(event);
          if (prevented) event.defaultPrevented = true; // A bubbling listener of the page cancelled it.
          for (const callback of timers.splice(0)) callback();
          results.push(posted.length > before);
        }
        process.stdout.write(JSON.stringify(results));
        """;

    private sealed record Case(string Target, string Key, int KeyCode, bool Ctrl = false, bool Shift = false, bool Alt = false,
        bool Meta = false, bool Prevented = false, bool Shadow = false, bool Reported = false);

    private static readonly string[] EditableTargets = ["text", "search", "password", "textarea", "contenteditable", "designmode"];
    private static readonly string[] OtherTargets = ["none", "body", "button", "checkbox", "readonly", "throwing"];

    // The editing keys: with no modifier, Shift, Ctrl or Ctrl+Shift.
    private static readonly (string Key, int KeyCode)[] EditingKeys =
    [
        ("Backspace", 8), ("Delete", 46), ("ArrowLeft", 37), ("ArrowRight", 39), ("ArrowUp", 38), ("ArrowDown", 40), ("Home", 36), ("End", 35),
    ];

    // The reserved editing shortcuts with Ctrl (DesktopShortcutKeys.ReservedOther): select all, copy, paste, cut, redo,
    // undo, and Ctrl+Shift+Z for redo.
    private static readonly (string Key, int KeyCode, bool Shift)[] EditingShortcuts =
    [
        ("a", 65, false), ("c", 67, false), ("v", 86, false), ("x", 88, false), ("y", 89, false), ("z", 90, false), ("Z", 90, true),
    ];

    // Keys with no editing meaning in a field, which reach the bar from one.
    private static readonly Case[] Shortcuts =
    [
        new("", "n", 78, Ctrl: true),
        new("", "o", 79, Ctrl: true),
        new("", "s", 83, Ctrl: true),
        new("", "N", 78, Ctrl: true, Shift: true),
        new("", "V", 86, Ctrl: true, Shift: true),
        new("", "A", 65, Ctrl: true, Shift: true),
        new("", "F2", 113),
        new("", "Escape", 27),
        new("", "Enter", 13, Ctrl: true),
        new("", "Backspace", 8, Alt: true),
        new("", "ArrowLeft", 37, Alt: true),
        new("", "Delete", 46, Meta: true),
        new("", "c", 67, Ctrl: true, Alt: true),
    ];

    [Test]
    public async Task EditingKeysInAnEditableTargetAreNotReported()
    {
        var cases = new List<Case>();
        foreach (var target in EditableTargets)
        {
            foreach (var (key, code) in EditingKeys)
                foreach (var (ctrl, shift) in (ReadOnlySpan<(bool, bool)>)[(false, false), (false, true), (true, false), (true, true)])
                    cases.Add(new(target, key, code, Ctrl: ctrl, Shift: shift));
            foreach (var (key, code, shift) in EditingShortcuts) cases.Add(new(target, key, code, Ctrl: true, Shift: shift));
        }
        // An input inside an open shadow root: the event's target is its host.
        cases.Add(new("text", "Backspace", 8, Ctrl: true, Shadow: true));
        await AssertAsync(cases);
    }

    [Test]
    public async Task KeysWithoutAnEditingMeaningReachTheBarFromAnEditableTarget()
    {
        var cases = new List<Case>();
        foreach (var target in EditableTargets)
            foreach (var shortcut in Shortcuts) cases.Add(shortcut with { Target = target, Reported = true });
        await AssertAsync(cases);
    }

    [Test]
    public async Task EditingKeysOutsideAnEditableTargetReachTheBar()
    {
        var cases = new List<Case>();
        foreach (var target in OtherTargets)
        {
            foreach (var (key, code) in EditingKeys)
            {
                cases.Add(new(target, key, code, Reported: true));
                cases.Add(new(target, key, code, Ctrl: true, Reported: true));
            }
            foreach (var (key, code, shift) in EditingShortcuts) cases.Add(new(target, key, code, Ctrl: true, Shift: shift, Reported: true));
            foreach (var shortcut in Shortcuts) cases.Add(shortcut with { Target = target, Reported = true });
        }
        await AssertAsync(cases);
    }

    [Test]
    public async Task APageThatCancelsAKeyKeepsItFromTheBar()
    {
        Case[] cases =
        [
            new("body", "n", 78, Ctrl: true, Prevented: true),
            new("text", "n", 78, Ctrl: true, Prevented: true),
            new("body", "Backspace", 8, Ctrl: true, Prevented: true),
            // Characters without Ctrl, Alt or the Windows key are never reported.
            new("body", "n", 78),
            new("body", "N", 78, Shift: true),
        ];
        await AssertAsync(cases);
    }

    private static async Task AssertAsync(IReadOnlyList<Case> cases)
    {
        var json = System.Text.Json.JsonSerializer.Serialize(cases.Select(item => new Dictionary<string, object>
        {
            ["target"] = item.Target,
            ["key"] = item.Key,
            ["keyCode"] = item.KeyCode,
            ["ctrl"] = item.Ctrl,
            ["shift"] = item.Shift,
            ["alt"] = item.Alt,
            ["meta"] = item.Meta,
            ["prevented"] = item.Prevented,
            ["shadow"] = item.Shadow,
        }));
        var results = (await NodeScript.RunAsync(Harness, WindowsMenuKeys.Script(Token), json)).AsArray();
        Assert.Equal(cases.Count, results.Count);
        var wrong = cases.Where((item, index) => results[index]!.GetValue<bool>() != item.Reported).ToArray();
        Assert.True(wrong.Length == 0, "Reported wrongly: " + string.Join("; ", wrong.Select(item => item.ToString())));
    }
}
