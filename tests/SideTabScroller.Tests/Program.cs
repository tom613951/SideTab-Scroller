using System.Text.Json;
using SideTabScroller.Models;
using SideTabScroller.Native;
using SideTabScroller.Services;

var total = 0;
var failed = 0;

void Check(string name, bool ok)
{
    total++;
    if (!ok) failed++;
    Console.WriteLine($"{(ok ? "PASS" : "FAIL")}  {name}");
}

// --- ScrollerSettings defaults, clone and normalization ---------------------
var defaults = ScrollerSettings.CreateDefault();
Check("CreateDefault has the five browser process names",
    defaults.BrowserProcessNames.SequenceEqual(["msedge", "chrome", "brave", "vivaldi", "chromium"]));
Check("CreateDefault keeps default toggles", defaults.Enabled && defaults.ConsumeHandledWheelEvents && defaults.IgnoreWhenKeyboardModifiersPressed);

var clone = defaults.Clone();
clone.BrowserProcessNames.Add("extra");
Check("Clone deep-copies BrowserProcessNames", clone.BrowserProcessNames.Count == 6 && defaults.BrowserProcessNames.Count == 5);

var normalized = new ScrollerSettings
{
    SidebarWidth = 1,
    TopInset = -1,
    BottomInset = 9999,
    FocusDelayMilliseconds = 9999,
    BrowserProcessNames = [" chrome.EXE ", "CHROME", "   ", "Firefox.exe", " .exe "]
};
normalized.Normalize();
Check("Normalize clamps numeric ranges to the UI slider limits", normalized.SidebarWidth == 48 && normalized.TopInset == 0 && normalized.BottomInset == 120 && normalized.FocusDelayMilliseconds == 120);
Check("Normalize trims, strips .exe and deduplicates process names",
    normalized.BrowserProcessNames.SequenceEqual(["chrome", "Firefox"]));

var nullNames = new ScrollerSettings { BrowserProcessNames = null! };
nullNames.Normalize();
Check("Normalize tolerates a null BrowserProcessNames", nullNames.BrowserProcessNames.Count == 5);

var withNullItem = new ScrollerSettings { BrowserProcessNames = [null!, "chrome", ""] };
withNullItem.Normalize();
Check("Normalize tolerates null entries", withNullItem.BrowserProcessNames.SequenceEqual(["chrome"]));

// --- Source-generated settings JSON round-trip -----------------------------
var roundTrip = JsonSerializer.Deserialize(
    JsonSerializer.Serialize(defaults, SettingsJsonContext.Default.ScrollerSettings),
    SettingsJsonContext.Default.ScrollerSettings)!;
Check("Settings JSON round-trip preserves values", roundTrip.SidebarWidth == defaults.SidebarWidth && roundTrip.BrowserProcessNames.SequenceEqual(defaults.BrowserProcessNames));

// --- ScrollerSettingsSnapshot ------------------------------------------------
var snapshot = new ScrollerSettingsSnapshot(new ScrollerSettings { BrowserProcessNames = ["Chrome", "msedge"] });
Check("Snapshot matches browser names case-insensitively",
    snapshot.TryGetMatchedBrowserName("CHROME".AsSpan(), out var matched) && matched == "Chrome");
Check("Snapshot rejects unknown process names", !snapshot.TryGetMatchedBrowserName("firefox".AsSpan(), out _));
var nextSnapshot = new ScrollerSettingsSnapshot(defaults);
Check("Snapshot versions are monotonic", nextSnapshot.Version > snapshot.Version);

// --- BrowserTabSwitcher.ResolveDirection ------------------------------------
var directionSettings = new ScrollerSettingsSnapshot(new ScrollerSettings());
Check("Wheel up means previous by default", BrowserTabSwitcher.ResolveDirection(120, directionSettings) == SwitchDirection.Previous);
Check("Wheel down means next by default", BrowserTabSwitcher.ResolveDirection(-120, directionSettings) == SwitchDirection.Next);
var reversedSettings = new ScrollerSettingsSnapshot(new ScrollerSettings { ReverseDirection = true });
Check("ReverseDirection flips wheel up", BrowserTabSwitcher.ResolveDirection(120, reversedSettings) == SwitchDirection.Next);
Check("ReverseDirection flips wheel down", BrowserTabSwitcher.ResolveDirection(-120, reversedSettings) == SwitchDirection.Previous);

// --- BrowserTabSwitcher.IsPointInsideSidebar -------------------------------
var sidebarSettings = new ScrollerSettings { SidebarWidth = 104, TopInset = 64, BottomInset = 8 };
var sidebarSettingsSnapshot = new ScrollerSettingsSnapshot(sidebarSettings);
var bounds = new NativeRect(100, 100, 1100, 900);
Check("Point inside sidebar is accepted", BrowserTabSwitcher.IsPointInsideSidebar(new NativePoint(150, 200), bounds, sidebarSettingsSnapshot, 96));
Check("Sidebar right edge is inclusive", BrowserTabSwitcher.IsPointInsideSidebar(new NativePoint(204, 200), bounds, sidebarSettingsSnapshot, 96));
Check("Past sidebar right edge is rejected", !BrowserTabSwitcher.IsPointInsideSidebar(new NativePoint(205, 200), bounds, sidebarSettingsSnapshot, 96));
Check("Top inset boundary is inclusive", BrowserTabSwitcher.IsPointInsideSidebar(new NativePoint(150, 164), bounds, sidebarSettingsSnapshot, 96));
Check("Above top inset is rejected", !BrowserTabSwitcher.IsPointInsideSidebar(new NativePoint(150, 163), bounds, sidebarSettingsSnapshot, 96));
Check("Bottom inset boundary is inclusive", BrowserTabSwitcher.IsPointInsideSidebar(new NativePoint(150, 892), bounds, sidebarSettingsSnapshot, 96));
Check("Below bottom inset is rejected", !BrowserTabSwitcher.IsPointInsideSidebar(new NativePoint(150, 893), bounds, sidebarSettingsSnapshot, 96));
Check("Scale follows window DPI (192 = 2x)",
    BrowserTabSwitcher.IsPointInsideSidebar(new NativePoint(308, 228), bounds, sidebarSettingsSnapshot, 192)
    && !BrowserTabSwitcher.IsPointInsideSidebar(new NativePoint(309, 228), bounds, sidebarSettingsSnapshot, 192));
var narrowBounds = new NativeRect(100, 100, 200, 900);
Check("Sidebar width is capped at half the window width",
    BrowserTabSwitcher.IsPointInsideSidebar(new NativePoint(150, 200), narrowBounds, sidebarSettingsSnapshot, 96)
    && !BrowserTabSwitcher.IsPointInsideSidebar(new NativePoint(151, 200), narrowBounds, sidebarSettingsSnapshot, 96));

// --- NativeMethods.IsEligibleBrowserWindowStyle -----------------------------
Check("Eligible: plain unowned top-level window", NativeMethods.IsEligibleBrowserWindowStyle(0, 0, 0));
Check("Rejected: owned window", !NativeMethods.IsEligibleBrowserWindowStyle(1, 0, 0));
Check("Rejected: child window style", !NativeMethods.IsEligibleBrowserWindowStyle(0, NativeMethods.WsChild, 0));
Check("Rejected: popup window style", !NativeMethods.IsEligibleBrowserWindowStyle(0, NativeMethods.WsPopup, 0));
Check("Rejected: tool window ex-style", !NativeMethods.IsEligibleBrowserWindowStyle(0, 0, NativeMethods.WsExToolWindow));
Check("Rejected: no-activate ex-style", !NativeMethods.IsEligibleBrowserWindowStyle(0, 0, NativeMethods.WsExNoActivate));

// --- StartupManager.EscapeXml ------------------------------------------------
Check("EscapeXml escapes the five XML entities",
    StartupManager.EscapeXml("a<b>&\"'") == "a&lt;b&gt;&amp;&quot;&apos;");

// --- ErrorLog.Format ---------------------------------------------------------
try
{
    throw new InvalidOperationException("outer message", new Exception("inner message"));
}
catch (Exception ex)
{
    var formatted = ErrorLog.Format(ex);
    Check("ErrorLog.Format includes outer and inner exception details",
        formatted.Contains("InvalidOperationException") && formatted.Contains("outer message")
        && formatted.Contains("Inner exception 1") && formatted.Contains("inner message"));
}

Console.WriteLine(failed == 0 ? $"ALL {total} CHECKS PASSED" : $"{failed}/{total} CHECKS FAILED");
return failed == 0 ? 0 : 1;
