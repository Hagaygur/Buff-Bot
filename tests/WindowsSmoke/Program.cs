using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Runtime.Loader;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows.Forms;

internal static class Program
{
    private static int _passed;
    private static int _failed;

    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Length < 2)
        {
            Console.Error.WriteLine("Usage: WindowsSmoke <path-to-dh4-plugin.zip> <path-to-dh4-sdk-dir>");
            return 2;
        }

        string zipPath = Path.GetFullPath(args[0]);
        string sdkDir = Path.GetFullPath(args[1]);
        string sdkDllPath = Path.Combine(sdkDir, "VoK.Sdk.dll");

        if (!File.Exists(zipPath))
        {
            Console.Error.WriteLine($"Plugin ZIP not found: {zipPath}");
            return 2;
        }

        if (!File.Exists(sdkDllPath))
        {
            Console.Error.WriteLine($"VoK.Sdk.dll not found: {sdkDllPath}");
            return 2;
        }

        string tempRoot = Path.Combine(Path.GetTempPath(), "BuffBot-WindowsSmoke-" + Guid.NewGuid().ToString("N"));
        string extractDir = Path.Combine(tempRoot, "extract");
        string dataDir = Path.Combine(tempRoot, "data");
        Directory.CreateDirectory(extractDir);
        Directory.CreateDirectory(dataDir);

        try
        {
            RunAllTests(zipPath, sdkDllPath, extractDir, dataDir);
        }
        catch (Exception ex)
        {
            _failed++;
            Console.Error.WriteLine($"[FAIL] Unhandled exception: {ex}");
        }
        finally
        {
            try
            {
                if (Directory.Exists(tempRoot))
                    Directory.Delete(tempRoot, recursive: true);
            }
            catch
            {
                // Best-effort temp cleanup.
            }
        }

        Console.WriteLine($"WindowsSmoke summary: {_passed} passed, {_failed} failed.");
        return _failed == 0 ? 0 : 1;
    }

    private static void RunAllTests(string zipPath, string sdkDllPath, string extractDir, string dataDir)
    {
        // 1. Validate packaged ZIP contents and metadata
        RunTest("ZIP packaging contains exact DH 4 plugin entries and valid metadata", () =>
        {
            using var archive = ZipFile.OpenRead(zipPath);
            var entryNames = archive.Entries.Select(e => e.FullName.Replace('\\', '/')).OrderBy(x => x, StringComparer.Ordinal).ToArray();
            string[] expected =
            [
                "plugins/BuffBot/VoK.BuffBot.deps.json",
                "plugins/BuffBot/VoK.BuffBot.dll",
                "plugins/BuffBot/VoK.BuffBot.metadata"
            ];

            AssertEqual(expected.Length, entryNames.Length, "ZIP entry count");
            for (int i = 0; i < expected.Length; i++)
                AssertEqual(expected[i], entryNames[i], $"ZIP entry[{i}]");

            archive.ExtractToDirectory(extractDir, overwriteFiles: true);
            string metaPath = Path.Combine(extractDir, "plugins", "BuffBot", "VoK.BuffBot.metadata");
            using var doc = JsonDocument.Parse(File.ReadAllText(metaPath));
            AssertEqual("VoK.BuffBot", doc.RootElement.GetProperty("PluginName").GetString(), "metadata.PluginName");
            AssertEqual("4.2.0.0", doc.RootElement.GetProperty("MinimumFrameworkVersion").GetString(), "metadata.MinimumFrameworkVersion");
        });

        // Load VoK.Sdk.dll and VoK.BuffBot.dll in a dedicated AssemblyLoadContext
        string pluginDllPath = Path.Combine(extractDir, "plugins", "BuffBot", "VoK.BuffBot.dll");
        var alc = new SmokeLoadContext(sdkDllPath, Path.GetDirectoryName(pluginDllPath)!);
        Assembly sdkAsm = alc.LoadFromAssemblyPath(sdkDllPath);
        Assembly pluginAsm = alc.LoadFromAssemblyPath(pluginDllPath);

        Type ddoPluginIface = sdkAsm.GetType("VoK.Sdk.Ddo.IDdoPlugin", throwOnError: true)!;
        Type pluginType = pluginAsm.GetType("VoK.BuffBot.BuffBotPlugin", throwOnError: true)!;
        object plugin = Activator.CreateInstance(pluginType)!;

        // 2. Verify IDdoPlugin identity
        RunTest("BuffBotPlugin implements IDdoPlugin with expected metadata", () =>
        {
            AssertTrue(ddoPluginIface.IsAssignableFrom(pluginType), "Implements IDdoPlugin");
            AssertEqual(new Guid("2b33003c-5e26-40b2-9097-b14c2e7c66ca"), GetProp<Guid>(plugin, "PluginId"), "PluginId");
            AssertEqual("Buff Bot", GetProp<string>(plugin, "Name"), "Name");
            AssertEqual("ddo-buff-bot", GetProp<string>(plugin, "PluginKey"), "PluginKey");
            AssertEqual("Warned", GetProp<string>(plugin, "Author"), "Author");
        });

        // Create dynamic DH 4 mock host
        var host = new MockDh4Host(sdkAsm);

        // 3. Initialize + IPluginUI
        RunTest("Initialize and GetPluginUI succeed against mocked DH 4 SDK", () =>
        {
            InvokeMethod(plugin, "Initialize", host.GameDataProvider, dataDir);
            object ui = InvokeMethod(plugin, "GetPluginUI")!;
            AssertTrue(ui is not null, "GetPluginUI returned object");
            object? form = GetProp<object>(ui!, "UserInterfaceForm");
            AssertTrue(form is Form, "UserInterfaceForm is Form");
            object? img = GetProp<object>(ui!, "ToolbarImage");
            AssertTrue(img is Image, "ToolbarImage is Image");
        });

        object engine = GetProp<object>(plugin, "Engine")!;
        object overlay = GetProp<object>(plugin, "OverlayForm")!;
        Type buffDefType = pluginAsm.GetType("VoK.BuffBot.BuffDefinition", throwOnError: true)!;
        Type buffCatType = pluginAsm.GetType("VoK.BuffBot.BuffCategory", throwOnError: true)!;
        Type settingsType = pluginAsm.GetType("VoK.BuffBot.Settings", throwOnError: true)!;

        object catEssential = Enum.Parse(buffCatType, "Essential");
        object catOptional = Enum.Parse(buffCatType, "Optional");
        object catPreFight = Enum.Parse(buffCatType, "PreFight");

        // Configure 4 buffs across Essential / Optional / PreFight
        Array buffsArray = Array.CreateInstance(buffDefType, 4);
        buffsArray.SetValue(CreateBuffDef(buffDefType, "death-ward", "Death Ward", catEssential, 1, 1), 0);
        buffsArray.SetValue(CreateBuffDef(buffDefType, "displacement", "Displacement", catEssential, 1, 2), 1);
        buffsArray.SetValue(CreateBuffDef(buffDefType, "haste", "Haste", catOptional, 1, 3), 2);
        buffsArray.SetValue(CreateBuffDef(buffDefType, "tensers", "Tenser's Transformation", catPreFight, 1, 4), 3);

        ApplySettingsAction(engine, settingsType, s =>
        {
            AssertTrue(Math.Abs(GetProp<double>(s, "GlobalCooldownFloorSeconds")) < 1e-9, "v1.1.2 DefaultGlobalCooldownFloorSeconds == 0.0");
            AssertTrue(Math.Abs(GetProp<double>(s, "CastAnimationDelaySeconds")) < 1e-9, "v1.1.2 DefaultCastAnimationDelaySeconds == 0.0");
            SetProp(s, "Buffs", buffsArray);
            SetProp(s, "SuppressInTown", true);
            SetProp(s, "SuppressWhileDead", true);
            SetProp(s, "AutoHideWhenAllActive", true);
            SetProp(s, "CastAnimationDelaySeconds", 1.25);
            SetProp(s, "GlobalCooldownFloorSeconds", 1.0);
        });

        // 4. Multi-buff queue ordering
        RunTest("Multi-buff queue orders Essential before Optional and excludes unarmed PreFight", () =>
        {
            object snap = InvokeMethod(engine, "PollOnce", (double?)100.0)!;
            Array queue = GetProp<Array>(snap, "Queue")!;
            AssertEqual(3, queue.Length, "Queue length with unarmed PreFight");
            AssertEqual("Death Ward", GetPrimaryBuffName(snap), "Primary #1 buff");
            AssertTrue(GetProp<bool>(snap, "Visible"), "HUD visible when buffs missing");
        });

        // 5. 2.2s pending-cast grace advancing #1 -> #2 + single-tap GCD protection + auto-learning EffectDid
        RunTest("Manual cast respects GCD/animation delay, advances #1->#2 within 2.2s grace, and learns EffectDid", () =>
        {
            host.SentKeys.Clear();
            object cast1 = InvokeMethod(engine, "TryCastNext", null, (double?)100.0)!;
            AssertTrue(GetProp<bool>(cast1, "Dispatched"), "Cast #1 dispatched");
            AssertEqual("Death Ward", GetProp<string>(cast1, "BuffName"), "Cast #1 buff name");
            AssertEqual(1, host.SentKeys.Count, "SendKey count after cast #1");

            object snapAfter1 = InvokeMethod(engine, "PollOnce", (double?)100.2)!;
            AssertEqual("Displacement", GetPrimaryBuffName(snapAfter1), "Queue advanced #1 -> #2 during 2.2s grace");

            // At t=100.3 (inside 1.35s animation delay & 1.0s GCD floor), RespectGlobalCooldownOnSingleCast blocks single-tap!
            object castBlocked = InvokeMethod(engine, "TryCastNext", null, (double?)100.3)!;
            AssertTrue(!GetProp<bool>(castBlocked, "Dispatched"), "Cast #2 blocked during GCD/animation window");
            AssertTrue(GetProp<string>(castBlocked, "Message").StartsWith("Waiting on ", StringComparison.Ordinal),
                $"Expected 'Waiting on ...', got '{GetProp<string>(castBlocked, "Message")}'");
            AssertEqual(1, host.SentKeys.Count, "Blocked single-tap must not send hotbar key");

            // At t=101.5 (past 1.35s animation delay, still within 2.2s PendingCastGraceSeconds!), Cast #2 advances cleanly!
            object cast2 = InvokeMethod(engine, "TryCastNext", null, (double?)101.5)!;
            AssertTrue(GetProp<bool>(cast2, "Dispatched"), "Cast #2 dispatched after animation/GCD clears");
            AssertEqual("Displacement", GetProp<string>(cast2, "BuffName"), "Cast #2 buff name");
            AssertEqual(2, host.SentKeys.Count, "SendKey count after cast #2");

            // Simulate Death Ward landing within 3.0s -> auto-learns EffectDid 0x55AA1
            host.AddActiveEffect(effectId: 101, effectDid: 0x55AA1, name: "Death Ward", remainingSeconds: 600.0, durationSeconds: 600f);
            InvokeMethod(engine, "PollOnce", (double?)102.0);

            object settingsSnap = InvokeMethod(engine, "GetSettingsSnapshot")!;
            Array savedBuffs = GetProp<Array>(settingsSnap, "Buffs")!;
            object dwDef = savedBuffs.GetValue(0)!;
            int[]? learnedDids = GetProp<int[]>(dwDef, "EffectDids");
            AssertTrue(learnedDids is not null && learnedDids.Contains(0x55AA1), "Auto-learned Death Ward EffectDid 0x55AA1");
        });

        // 6. Pre-Fight arming & disarming
        RunTest("Pre-Fight arming includes PreFight buffs ahead of Optional", () =>
        {
            SetProp(engine, "ClockOffsetSeconds", 105.0);
            string armMsg = (string)InvokeMethod(plugin, "ExecuteCommand", "/bb prep", (double?)105.0)!;
            AssertTrue(armMsg.Contains("Pre-Fight armed", StringComparison.OrdinalIgnoreCase), "Arm response text");

            object snap = InvokeMethod(engine, "PollOnce", (double?)105.1)!;
            AssertTrue(GetProp<bool>(snap, "PreFightArmed"), "PreFightArmed true");

            // Cast Displacement active so next ready buff is PreFight (Tenser's) ahead of Optional (Haste)
            host.AddActiveEffect(effectId: 102, effectDid: 0x55AA2, name: "Displacement", remainingSeconds: 90.0, durationSeconds: 90f);
            object snap2 = InvokeMethod(engine, "PollOnce", (double?)105.2)!;
            AssertEqual("Tenser's Transformation", GetPrimaryBuffName(snap2), "PreFight prioritized ahead of Optional");

            string offMsg = (string)InvokeMethod(plugin, "ExecuteCommand", "/bb prep off", (double?)105.3)!;
            AssertTrue(offMsg.Contains("disarmed", StringComparison.OrdinalIgnoreCase), "Disarm response text");

            object snap3 = InvokeMethod(engine, "PollOnce", (double?)105.4)!;
            AssertTrue(!GetProp<bool>(snap3, "PreFightArmed"), "PreFightArmed false");
            AssertEqual("Haste", GetPrimaryBuffName(snap3), "Falls back to Optional Haste");
        });

        // 7. /bb and /buffbot commands
        RunTest("Chat commands (/bb and /buffbot) handle status, snooze, town, hud, theme, help", () =>
        {
            string status = (string)InvokeMethod(plugin, "ExecuteCommand", "/bb status", (double?)106.0)!;
            AssertTrue(status.Contains("Core", StringComparison.OrdinalIgnoreCase) || status.Contains("Next:", StringComparison.OrdinalIgnoreCase), "status output");

            string help = (string)InvokeMethod(plugin, "ExecuteCommand", "/buffbot help", (double?)106.0)!;
            AssertTrue(help.Contains("/bb status", StringComparison.OrdinalIgnoreCase), "help output");

            string snooze = (string)InvokeMethod(plugin, "ExecuteCommand", "/bb snooze", (double?)106.1)!;
            AssertTrue(snooze.Contains("Snoozed", StringComparison.OrdinalIgnoreCase), "snooze output");

            string clearSnooze = (string)InvokeMethod(plugin, "ExecuteCommand", "/bb snooze clear", (double?)106.2)!;
            AssertTrue(clearSnooze.Contains("Cleared", StringComparison.OrdinalIgnoreCase), "snooze clear output");

            string townOff = (string)InvokeMethod(plugin, "ExecuteCommand", "/bb town off", (double?)106.3)!;
            AssertTrue(townOff.Contains("OFF", StringComparison.OrdinalIgnoreCase), "town off output");
            string townOn = (string)InvokeMethod(plugin, "ExecuteCommand", "/bb town on", (double?)106.3)!;
            AssertTrue(townOn.Contains("ON", StringComparison.OrdinalIgnoreCase), "town on output");

            string hudOff = (string)InvokeMethod(plugin, "ExecuteCommand", "/bb hud off", (double?)106.4)!;
            AssertTrue(hudOff.Contains("OFF", StringComparison.OrdinalIgnoreCase), "hud off output");
            string hudOn = (string)InvokeMethod(plugin, "ExecuteCommand", "/bb hud on", (double?)106.4)!;
            AssertTrue(hudOn.Contains("ON", StringComparison.OrdinalIgnoreCase), "hud on output");
            string hudStrip = (string)InvokeMethod(plugin, "ExecuteCommand", "/bb hud strip", (double?)106.4)!;
            AssertTrue(hudStrip.Contains("ChipStrip", StringComparison.OrdinalIgnoreCase), "hud strip output");
            AssertEqual("ChipStrip", GetProp<object>(InvokeMethod(engine, "GetSettingsSnapshot")!, "HudStyle").ToString(), "/bb hud strip sets HudStyle=ChipStrip");
            string hudPill = (string)InvokeMethod(plugin, "ExecuteCommand", "/bb hud pill", (double?)106.4)!;
            AssertTrue(hudPill.Contains("CompactPill", StringComparison.OrdinalIgnoreCase), "hud pill output");
            AssertEqual("CompactPill", GetProp<object>(InvokeMethod(engine, "GetSettingsSnapshot")!, "HudStyle").ToString(), "/bb hud pill sets HudStyle=CompactPill");
            string hudRadial = (string)InvokeMethod(plugin, "ExecuteCommand", "/bb hud radial", (double?)106.4)!;
            AssertTrue(hudRadial.Contains("RadialRing", StringComparison.OrdinalIgnoreCase), "hud radial output");
            AssertEqual("RadialRing", GetProp<object>(InvokeMethod(engine, "GetSettingsSnapshot")!, "HudStyle").ToString(), "/bb hud radial sets HudStyle=RadialRing");
            string hudAutoOff = (string)InvokeMethod(plugin, "ExecuteCommand", "/bb hud autohide off", (double?)106.4)!;
            AssertTrue(hudAutoOff.Contains("OFF", StringComparison.OrdinalIgnoreCase), "hud autohide off output");
            AssertTrue(!GetProp<bool>(InvokeMethod(engine, "GetSettingsSnapshot")!, "AutoHideWhenAllActive"), "/bb hud autohide off sets false");
            string hudAutoOn = (string)InvokeMethod(plugin, "ExecuteCommand", "/bb hud autohide on", (double?)106.4)!;
            AssertTrue(hudAutoOn.Contains("ON", StringComparison.OrdinalIgnoreCase), "hud autohide on output");
            AssertTrue(GetProp<bool>(InvokeMethod(engine, "GetSettingsSnapshot")!, "AutoHideWhenAllActive"), "/bb hud autohide on sets true");
            _ = (string)InvokeMethod(plugin, "ExecuteCommand", "/bb hud pill", (double?)106.4)!;
            ApplySettingsAction(engine, settingsType, s => { SetProp(s, "HudX", 0.25); SetProp(s, "HudY", 0.75); });
            string hudReset = (string)InvokeMethod(plugin, "ExecuteCommand", "/bb hud reset", (double?)106.4)!;
            AssertTrue(hudReset.Contains("reset", StringComparison.OrdinalIgnoreCase), "hud reset output");
            object afterHudReset = InvokeMethod(engine, "GetSettingsSnapshot")!;
            AssertTrue(Math.Abs(GetProp<double>(afterHudReset, "HudX") - 0.82) < 1e-6 && Math.Abs(GetProp<double>(afterHudReset, "HudY") - 0.16) < 1e-6,
                "/bb hud reset restores default coordinates");

            string themeC = (string)InvokeMethod(plugin, "ExecuteCommand", "/bb theme cannith", (double?)106.5)!;
            AssertTrue(themeC.Contains("Cannith", StringComparison.OrdinalIgnoreCase), "theme cannith");
            string themeF = (string)InvokeMethod(plugin, "ExecuteCommand", "/buffbot theme feywild", (double?)106.5)!;
            AssertTrue(themeF.Contains("Feywild", StringComparison.OrdinalIgnoreCase), "theme feywild");
            string themeE = (string)InvokeMethod(plugin, "ExecuteCommand", "/bb theme eberron", (double?)106.5)!;
            AssertTrue(themeE.Contains("Eberron", StringComparison.OrdinalIgnoreCase), "theme eberron");
        });

        // 8. 0 px overlay layout stability across 11 countdown ticks (12.0 -> 0.1)
        RunTest("Overlay layout maintains 0.000 px stability across 11 countdown ticks (12.0 -> 0.1)", () =>
        {
            SetProp(engine, "ClockOffsetSeconds", 110.0);
            double[] ticks = [12.0, 10.8, 9.6, 8.4, 7.2, 6.0, 4.8, 3.6, 2.4, 1.2, 0.1];
            int? baselineW = null;
            int? baselineH = null;
            RectangleF? baselineSlot = null;
            RectangleF? baselinePrep = null;

            for (int i = 0; i < ticks.Length; i++)
            {
                double rem = ticks[i];
                host.AddActiveEffect(effectId: 103, effectDid: 0x55AA3, name: "Haste", remainingSeconds: rem, durationSeconds: 60f);
                object snap = InvokeMethod(engine, "PollOnce", (double?)(110.0 + i * 0.2))!;
                object settingsSnap = InvokeMethod(engine, "GetSettingsSnapshot")!;
                InvokeMethod(overlay, "ApplySnapshot", snap, settingsSnap);

                object frame = GetProp<object>(overlay, "CurrentFrame")!;
                string timerText = GetProp<string>(frame, "PrimaryTimerText")!;
                AssertTrue(!timerText.Contains(":0.", StringComparison.Ordinal), $"No ':0.' format in '{timerText}'");

                object layout = GetProp<object>(overlay, "CurrentLayout")!;
                int w = GetProp<int>(layout, "WidthPx");
                int h = GetProp<int>(layout, "HeightPx");
                RectangleF slotRect = GetProp<RectangleF>(layout, "CountdownSlotRect");
                RectangleF prepRect = GetProp<RectangleF>(layout, "PrepButtonRect");

                if (baselineW is null)
                {
                    baselineW = w;
                    baselineH = h;
                    baselineSlot = slotRect;
                    baselinePrep = prepRect;
                }
                else
                {
                    AssertEqual(baselineW.Value, w, $"Tick {i} ({rem:0.0}s) WidthPx drift");
                    AssertEqual(baselineH!.Value, h, $"Tick {i} ({rem:0.0}s) HeightPx drift");
                    AssertEqual(baselineSlot!.Value.X, slotRect.X, $"Tick {i} ({rem:0.0}s) CountdownSlotRect.X drift");
                    AssertEqual(baselineSlot!.Value.Width, slotRect.Width, $"Tick {i} ({rem:0.0}s) CountdownSlotRect.Width drift");
                    AssertEqual(baselinePrep!.Value.X, prepRect.X, $"Tick {i} ({rem:0.0}s) PrepButtonRect.X drift");
                }
            }
        });

        // 8b. RadialRing layout 0.000 px stability + calm ambient closest-to-refresh visibility
        RunTest("RadialRing layout maintains 0.000 px stability across 11 countdown ticks and supports calm ambient closest-to-refresh", () =>
        {
            SetProp(engine, "ClockOffsetSeconds", 115.0);
            _ = InvokeMethod(plugin, "ExecuteCommand", "/bb hud radial", (double?)115.0);
            _ = InvokeMethod(plugin, "ExecuteCommand", "/bb hud autohide off", (double?)115.0);

            host.AddActiveEffect(101, 0x55AA1, "Death Ward", 300.0, 600f);
            host.AddActiveEffect(102, 0x55AA2, "Displacement", 60.0, 90f);

            double[] ticks = [45.0, 35.0, 28.5, 20.0, 15.0, 12.0, 9.6, 6.0, 3.2, 1.1, 0.1];
            int? baselineW = null;
            int? baselineH = null;
            RectangleF? baselineRing = null;
            RectangleF? baselinePrep = null;

            for (int i = 0; i < ticks.Length; i++)
            {
                double rem = ticks[i];
                host.AddActiveEffect(effectId: 103, effectDid: 0x55AA3, name: "Haste", remainingSeconds: rem, durationSeconds: 60f);
                object snap = InvokeMethod(engine, "PollOnce", (double?)(115.1 + i * 0.1))!;
                object settingsSnap = InvokeMethod(engine, "GetSettingsSnapshot")!;
                InvokeMethod(overlay, "ApplySnapshot", snap, settingsSnap);

                object frame = GetProp<object>(overlay, "CurrentFrame")!;
                AssertEqual("RadialRing", GetProp<object>(frame, "Style").ToString(), "CurrentFrame.Style == RadialRing");
                AssertTrue(GetProp<bool>(frame, "Visible"), $"RadialRing visible at {rem:0.0}s");
                if (i == 0)
                {
                    AssertTrue(GetProp<bool>(frame, "IsAmbientHealthy"), "All healthy buffs mark IsAmbientHealthy=true");
                    AssertEqual("Haste", GetProp<string>(frame, "PrimaryTitle"), "Closest-to-refresh selects Haste");
                    AssertTrue(GetProp<double?>(frame, "ProgressFraction") is > 0.5 and <= 1.0, "ProgressFraction computed for active Haste");
                }

                object layout = GetProp<object>(overlay, "CurrentLayout")!;
                int w = GetProp<int>(layout, "WidthPx");
                int h = GetProp<int>(layout, "HeightPx");
                RectangleF ringRect = GetProp<RectangleF>(layout, "RingRect");
                RectangleF prepRect = GetProp<RectangleF>(layout, "PrepButtonRect");

                AssertTrue(ringRect.Width >= 52f && ringRect.Width <= 64f, $"RadialRing diameter in [52,64], got {ringRect.Width}");
                if (baselineW is null)
                {
                    baselineW = w;
                    baselineH = h;
                    baselineRing = ringRect;
                    baselinePrep = prepRect;
                }
                else
                {
                    AssertEqual(baselineW.Value, w, $"RadialRing tick {i} WidthPx drift");
                    AssertEqual(baselineH!.Value, h, $"RadialRing tick {i} HeightPx drift");
                    AssertEqual(baselineRing!.Value.X, ringRect.X, $"RadialRing tick {i} RingRect.X drift");
                    AssertEqual(baselineRing!.Value.Width, ringRect.Width, $"RadialRing tick {i} RingRect.Width drift");
                    AssertEqual(baselinePrep!.Value.X, prepRect.X, $"RadialRing tick {i} PrepButtonRect.X drift");
                }
            }

            // Restore CompactPill + AutoHideWhenAllActive=true for Section 9
            _ = InvokeMethod(plugin, "ExecuteCommand", "/bb hud pill", (double?)118.0);
            _ = InvokeMethod(plugin, "ExecuteCommand", "/bb hud autohide on", (double?)118.0);
        });

        // 9. Suppression (InTown, Dead) and AutoHideWhenAllActive
        RunTest("SuppressInTown, SuppressWhileDead, and AutoHideWhenAllActive hide HUD cleanly", () =>
        {
            SetProp(engine, "ClockOffsetSeconds", 120.0);
            host.InTownFlag = true;
            object townSnap = InvokeMethod(engine, "PollOnce", (double?)120.0)!;
            AssertTrue(GetProp<bool>(townSnap, "SuppressActive"), "SuppressActive in town");
            AssertEqual("In Town", GetProp<string>(townSnap, "SuppressReason"), "SuppressReason in town");
            AssertTrue(!GetProp<bool>(townSnap, "Visible"), "HUD hidden in town");
            host.InTownFlag = false;

            host.CurrentHp = 0;
            object deadSnap = InvokeMethod(engine, "PollOnce", (double?)120.5)!;
            AssertTrue(GetProp<bool>(deadSnap, "SuppressActive"), "SuppressActive while dead");
            AssertEqual("Dead", GetProp<string>(deadSnap, "SuppressReason"), "SuppressReason while dead");
            AssertTrue(!GetProp<bool>(deadSnap, "Visible"), "HUD hidden while dead");
            host.CurrentHp = 500;

            // Make all 3 non-PreFight buffs healthy (> early refresh)
            host.AddActiveEffect(101, 0x55AA1, "Death Ward", 300.0, 600f);
            host.AddActiveEffect(102, 0x55AA2, "Displacement", 60.0, 90f);
            host.AddActiveEffect(103, 0x55AA3, "Haste", 45.0, 60f);
            object healthySnap = InvokeMethod(engine, "PollOnce", (double?)121.0)!;
            AssertTrue(!GetProp<bool>(healthySnap, "Visible"), "AutoHideWhenAllActive hides HUD");
        });

        // 10. Hotkey KeyDown/KeyUp filtering (reject Win and KeyUp, accept Ctrl+Shift+B)
        RunTest("KeyDown rejects Win/KeyUp events and accepts bound Ctrl+Shift+B once per press", () =>
        {
            // Expire Haste so unified hotkey has a target to cast (align engine clock with t=130.0)
            SetProp(engine, "ClockOffsetSeconds", 130.0);
            host.RemoveActiveEffect(103);
            InvokeMethod(engine, "PollOnce", (double?)null);

            int before = host.SentKeys.Count;
            // Win=true must be rejected
            host.FireKeyDown(0x42, ctrl: true, shift: true, alt: false, win: true, keyUp: false);
            AssertEqual(before, host.SentKeys.Count, "Win=true rejected");

            // KeyUp=true on KeyDown must be rejected
            host.FireKeyDown(0x42, ctrl: true, shift: true, alt: false, win: false, keyUp: true);
            AssertEqual(before, host.SentKeys.Count, "KeyUp=true rejected");

            // Valid Ctrl+Shift+B press triggers Attempt #1 (with SingleButtonCastAll=true default, starts sequence & casts immediately)
            host.FireKeyDown(0x42, ctrl: true, shift: true, alt: false, win: false, keyUp: false);
            AssertEqual(before + 1, host.SentKeys.Count, "Valid Ctrl+Shift+B triggered 1 cast");

            // Repeated KeyDown while still held (key repeat) must NOT re-trigger
            host.FireKeyDown(0x42, ctrl: true, shift: true, alt: false, win: false, keyUp: false);
            AssertEqual(before + 1, host.SentKeys.Count, "Held key repeat suppressed");

            host.FireKeyUp(0x42);
            // Stop the active single-button sequence cleanly before subsequent tests
            InvokeMethod(plugin, "ExecuteCommand", "/bb stop", (double?)null);
        });

        // 11. Bug #7: 0x1000B046 Guild Buff detection & PropertyType=19 server cooldown snapshot
        RunTest("DH 4 detects 0x1000B046 guild buffs and reads PropertyType=19 server cooldown timers", () =>
        {
            const uint shrineEffectDid = 0x7000F5DBu;
            host.WeenieGuildBuffDids.Add(shrineEffectDid);
            host.AddActiveEffect(effectId: 301, effectDid: unchecked((int)shrineEffectDid), name: "Strength Shrine +1", remainingSeconds: 3600.0, durationSeconds: 3600f);

            // Hotbar Bar 1 Slot 3 (Haste) has ReferenceDid = 0x70000003u -> assign PropertyType=19 timer ref 0x10009991u + Spell_MetamagicFlags 0xB1
            const uint hasteTimerPropId = 0x10009991u;
            host.WeenieCooldownTimer1[0x70000003u] = hasteTimerPropId;
            host.WeenieSpellMetamagicFlags[0x70000003u] = 0xB1UL;
            host.WeenieSpellMetamagicFlags[0x70000004u] = 0x10UL;
            host.ServerTimestamp = 2000.0;
            host.EntityDoubleProps[hasteTimerPropId] = 2025.0; // 25s server cooldown remaining!

            object snap = InvokeMethod(engine, "PollOnce", (double?)140.0)!;

            // Verify 0x1000B046 guild buff flag on Strength Shrine +1 (no "Guild" or "Airship" in name!)
            Array activeEffects = (Array)InvokeMethod(engine, "GetLastActiveEffects")!;
            bool foundGuildShrine = false;
            foreach (object eff in activeEffects)
            {
                if (GetProp<int>(eff, "EffectId") == 301)
                {
                    AssertTrue(GetProp<bool>(eff, "IsGuildBuff"), "0x1000B046 Effect_IsGuildBuff must flag 'Strength Shrine +1' as guild buff");
                    foundGuildShrine = true;
                }
            }
            AssertTrue(foundGuildShrine, "Expected active effect #301 in GetLastActiveEffects");

            // Verify Haste is marked OnCooldown via PropertyType=19 GetPropertyIdProperty + UpdateServerSnapshot
            Array statuses = GetProp<Array>(snap, "AllStatuses")!;
            object? hasteStatus = null;
            foreach (object st in statuses)
            {
                object def = GetProp<object>(st, "Definition")!;
                if (GetProp<string>(def, "Id") == "haste")
                {
                    hasteStatus = st;
                    break;
                }
            }
            AssertTrue(hasteStatus is not null, "Haste status found");
            AssertEqual("OnCooldown", GetProp<object>(hasteStatus!, "Readiness").ToString(), "Haste must be OnCooldown via PropertyType=19 timer");
            AssertTrue(GetProp<double>(hasteStatus!, "CooldownRemainingSeconds") > 20.0, "Server cooldown remaining ~25s");

            host.EntityDoubleProps.Clear();
            host.RemoveActiveEffect(301);
        });

        // 12. Bug #7: Character-swap (CharA -> blank CharB -> Lyra) & implicit logout (charId=null) isolation
        RunTest("DH 4 isolates profiles across CharA -> unnamed CharB -> Lyra swap and charId=null logout", () =>
        {
            // Flush Arannis profile (currently has 4 buffs)
            InvokeMethod(engine, "FlushPendingSave");

            // Swap to unnamed/loading CharB (new CharacterId, blank CharacterName)
            host.CharacterId = 0x2002UL;
            host.CharacterName = "";
            InvokeMethod(engine, "PollOnce", (double?)145.0);

            object blankSwapSettings = InvokeMethod(engine, "GetSettingsSnapshot")!;
            Array blankSwapBuffs = GetProp<Array>(blankSwapSettings, "Buffs")!;
            AssertEqual(0, blankSwapBuffs.Length, "CharA's buffs must NOT bleed into unnamed/loading CharB");
            AssertTrue(File.Exists(Path.Combine(dataDir, "characters", "Cormyr_Arannis.json")), "CharA profile flushed before swap");

            // CharB name resolves -> loads isolated Cormyr_Lyra profile
            host.CharacterName = "Lyra";
            InvokeMethod(engine, "PollOnce", (double?)146.0);
            AssertTrue(File.Exists(Path.Combine(dataDir, "characters", "Cormyr_Lyra.json")), "CharB profile created");

            // Add 1 buff onto Lyra
            Array lyraBuffs = Array.CreateInstance(buffDefType, 1);
            lyraBuffs.SetValue(CreateBuffDef(buffDefType, "lyra-shield", "Shield", catEssential, 1, 1), 0);
            ApplySettingsAction(engine, settingsType, s => SetProp(s, "Buffs", lyraBuffs));

            // Implicit logout without OnLogout event (CharacterId becomes null) -> must revert to shared profile (0 buffs)
            host.CharacterId = null;
            host.CharacterName = "";
            InvokeMethod(engine, "PollOnce", (double?)147.0);
            object afterLogoutSettings = InvokeMethod(engine, "GetSettingsSnapshot")!;
            AssertEqual(0, GetProp<Array>(afterLogoutSettings, "Buffs")!.Length, "charId=null logout must revert to shared profile");

            // Restore Arannis for subsequent checks
            host.CharacterId = 0x1001UL;
            host.CharacterName = "Arannis";
            InvokeMethod(engine, "PollOnce", (double?)148.0);
            AssertEqual(4, GetProp<Array>(InvokeMethod(engine, "GetSettingsSnapshot")!, "Buffs")!.Length, "Swapping back to Arannis restores 4 buffs");
        });

        // 12b. v1.1.0: DDO GCD + CastStage awareness, 0.5s retry-until-DH-confirms, CastAllPreFightHotkey, /bb commands, and hard-stop on user action
        RunTest("v1.1.0 DH 4 GCD/CastStage, 0.5s retry-until-DH-confirms, CastAllPreFightHotkey, /bb commands & user-action hard-stops", () =>
        {
            const uint spellGcdProp = 0x10001DCEu;
            const uint spellCastStageProp = 0x10000B7Bu;
            Type hotkeyBindingType = pluginAsm.GetType("VoK.BuffBot.HotkeyBinding", throwOnError: true)!;
            object hkCastAll = Activator.CreateInstance(hotkeyBindingType, 0x41, true, true, false)!;     // Ctrl+Shift+A
            object hkCastAllPrep = Activator.CreateInstance(hotkeyBindingType, 0x50, true, true, false)!; // Ctrl+Shift+P

            ApplySettingsAction(engine, settingsType, s =>
            {
                SetProp(s, "CastAllHotkey", hkCastAll);
                SetProp(s, "CastAllPreFightHotkey", hkCastAllPrep);
                SetProp(s, "CastAnimationDelaySeconds", 1.0);
                SetProp(s, "GlobalCooldownFloorSeconds", 0.8);
                SetProp(s, "CastRetryIntervalSeconds", 0.5);
                SetProp(s, "StopCastAllOnUserAction", true);
            });

            // Remove all active effects so Death Ward, Displacement, Haste are missing
            host.RemoveActiveEffect(101);
            host.RemoveActiveEffect(102);
            host.RemoveActiveEffect(103);

            // Sync deterministic ClockOffsetSeconds so PollOnce and all event handlers share identical monotonic time!
            SetProp(engine, "ClockOffsetSeconds", 250.0);

            // Server Spell GCD + Spell_CastStage=2 (Charge) must block single-tap and show IsActivelyCasting=true;
            // OnProgressStart/OnProgressStop must preserve hydrated server GCD & Spell_CastStage!
            host.ServerTimestamp = 3000.0;
            host.EntityDoubleProps[spellGcdProp] = 3001.0;
            host.EntityInt32Props[spellCastStageProp] = 2;
            object castingSnap = InvokeMethod(engine, "PollOnce", (double?)null)!;
            AssertTrue(GetProp<bool>(castingSnap, "IsActivelyCasting"), "Spell_CastStage=2 sets IsActivelyCasting=true");
            AssertTrue(GetProp<double>(castingSnap, "GlobalCooldownRemainingSeconds") > 0.8, "0x10001DCE reports remaining server Spell GCD");
            host.FireProgressStart("Using Scroll...");
            host.FireProgressStop("Using Scroll...");
            object afterProgStopSnap = InvokeMethod(engine, "PollOnce", (double?)null)!;
            AssertTrue(GetProp<bool>(afterProgStopSnap, "IsActivelyCasting"), "OnProgressStop preserves hydrated Spell_CastStage=2");
            AssertTrue(GetProp<double>(afterProgStopSnap, "GlobalCooldownRemainingSeconds") > 0.8, "OnProgressStop preserves hydrated 0x10001DCE server Spell GCD");

            host.EntityDoubleProps.Clear();
            host.EntityInt32Props[spellCastStageProp] = 0;
            SetProp(engine, "ClockOffsetSeconds", 252.0);
            InvokeMethod(engine, "PollOnce", (double?)null);

            // Start CastAll via Ctrl+Shift+A (verifies initial hotkey does NOT self-cancel!)
            host.SentKeys.Clear();
            SetProp(engine, "ClockOffsetSeconds", 255.0);
            host.FireKeyDown(0x41, ctrl: true, shift: true, alt: false, win: false, keyUp: false);
            host.FireKeyUp(0x41);
            AssertEqual(1, host.SentKeys.Count, "CastAllHotkey immediately fires Attempt #1 for Buff #1 (Death Ward)");
            // Synthetic SendKey echo within 0.25s MUST NOT self-cancel!
            host.FireKeyDown(0x31, ctrl: false, shift: false, alt: false, win: false, keyUp: false);
            host.FireKeyUp(0x31);
            AssertTrue(GetProp<object?>(InvokeMethod(engine, "GetLastSnapshot")!, "CastSequence") is not null,
                "Synthetic SendKey echo must NOT self-cancel CastAll");

            // Simulate ignored click on Attempt #1 & #2 -> at +0.5s retries Buff #1 again (still Bar 1 Slot 1, VK 0x31)!
            SetProp(engine, "ClockOffsetSeconds", 255.55);
            InvokeMethod(engine, "PollOnce", (double?)null);
            AssertEqual(2, host.SentKeys.Count, "0.5s retry #2 fires for unconfirmed Buff #1");

            // At +1.10s, retry #3 fires -> DH confirms via OnHotbarUsage(Bar 1 Slot 1) + duplicate echo within 0.50s MUST NOT self-cancel!
            SetProp(engine, "ClockOffsetSeconds", 256.10);
            InvokeMethod(engine, "PollOnce", (double?)null);
            AssertEqual(3, host.SentKeys.Count, "0.5s retry #3 fires for Buff #1");
            host.FireHotbarUsage(bar: 1u, slot: 1u, refDid: 0x70000001u);
            SetProp(engine, "ClockOffsetSeconds", 256.15);
            host.FireHotbarUsage(bar: 1u, slot: 1u, refDid: 0x70000001u);
            host.AddActiveEffect(101, 0x55AA1, "Death Ward", 600.0, 600f);
            AssertTrue(GetProp<object?>(InvokeMethod(engine, "GetLastSnapshot")!, "CastSequence") is not null,
                "Expected OnHotbarUsage + duplicate echo within 0.50s confirms Buff #1 without self-cancelling sequence");

            // At +1.50s (still within 1.0s post-confirm animation delay): must wait before Buff #2!
            SetProp(engine, "ClockOffsetSeconds", 256.50);
            InvokeMethod(engine, "PollOnce", (double?)null);
            AssertEqual(3, host.SentKeys.Count, "Waits on post-confirm animation delay before Buff #2");

            // At +2.20s (past 1.0s animation delay): advances to Buff #2 (Displacement)!
            SetProp(engine, "ClockOffsetSeconds", 257.20);
            InvokeMethod(engine, "PollOnce", (double?)null);
            AssertEqual(4, host.SentKeys.Count, "Advances to Buff #2 once Buff #1 confirmed & animation clears");

            // Hard-stop #1: RunningForward = true aborts immediately with 0 further casts!
            host.RunningForward = true;
            SetProp(engine, "ClockOffsetSeconds", 257.80);
            object afterMoveSnap = InvokeMethod(engine, "PollOnce", (double?)null)!;
            AssertTrue(GetProp<object?>(afterMoveSnap, "CastSequence") is null, "RunningForward=true hard-stops CastAll");
            AssertEqual(4, host.SentKeys.Count, "0 casts dispatched after RunningForward hard-stop");
            host.RunningForward = false;

            // Hard-stop #2: Unsolicited OnHotbarUsage for another slot (Bar 2 Slot 9) aborts immediately!
            SetProp(engine, "ClockOffsetSeconds", 260.0);
            InvokeMethod(plugin, "ExecuteCommand", "/bb castall", (double?)null);
            int countBeforeUnsolicited = host.SentKeys.Count;
            host.FireHotbarUsage(bar: 2u, slot: 9u, refDid: 0x70009999u);
            AssertTrue(GetProp<object?>(InvokeMethod(engine, "GetLastSnapshot")!, "CastSequence") is null,
                "Unsolicited OnHotbarUsage hard-stops CastAll");
            SetProp(engine, "ClockOffsetSeconds", 261.0);
            InvokeMethod(engine, "PollOnce", (double?)null);
            AssertEqual(countBeforeUnsolicited, host.SentKeys.Count, "0 casts after unsolicited OnHotbarUsage");

            // Hard-stop #3: OnUserInput outside 0.25s guard window aborts immediately!
            SetProp(engine, "ClockOffsetSeconds", 265.0);
            InvokeMethod(plugin, "ExecuteCommand", "/bb castall", (double?)null);
            int countBeforeInput = host.SentKeys.Count;
            SetProp(engine, "ClockOffsetSeconds", 265.35); // > 0.25s start guard & > 0.20s dispatch guard
            host.FireUserInput(100u, 1UL);
            AssertTrue(GetProp<object?>(InvokeMethod(engine, "GetLastSnapshot")!, "CastSequence") is null,
                "OnUserInput outside guard window hard-stops CastAll");
            SetProp(engine, "ClockOffsetSeconds", 266.0);
            InvokeMethod(engine, "PollOnce", (double?)null);
            AssertEqual(countBeforeInput, host.SentKeys.Count, "0 casts after OnUserInput hard-stop");

            // Hard-stop #4: KeyDown(Escape) aborts immediately!
            SetProp(engine, "ClockOffsetSeconds", 270.0);
            host.FireKeyDown(0x50, ctrl: true, shift: true, alt: false, win: false, keyUp: false); // CastAllPreFightHotkey
            host.FireKeyUp(0x50);
            object prepSnap = InvokeMethod(engine, "GetLastSnapshot")!;
            AssertTrue(GetProp<bool>(prepSnap, "PreFightArmed"), "CastAllPreFightHotkey auto-arms PreFight window");
            int countBeforeEsc = host.SentKeys.Count;
            host.FireKeyDown(0x1B, ctrl: false, shift: false, alt: false, win: false, keyUp: false);
            host.FireKeyUp(0x1B);
            AssertTrue(GetProp<object?>(InvokeMethod(engine, "GetLastSnapshot")!, "CastSequence") is null,
                "KeyDown(Escape) hard-stops CastAll");
            SetProp(engine, "ClockOffsetSeconds", 271.0);
            InvokeMethod(engine, "PollOnce", (double?)null);
            AssertEqual(countBeforeEsc, host.SentKeys.Count, "0 casts after Escape hard-stop");

            // Audit #224 regression: StartOrToggleCastAll when all buffs active returns "All buffs active." (not "All all buffs active." or "Cast All started.")
            host.AddActiveEffect(101, 0x55AA1, "Death Ward", 600.0, 600f);
            host.AddActiveEffect(102, 0x55AA2, "Displacement", 600.0, 600f);
            host.AddActiveEffect(103, 0x55AA3, "Haste", 600.0, 600f);
            host.AddActiveEffect(104, 0x55AA4, "Tenser's Transformation", 600.0, 600f);
            SetProp(engine, "ClockOffsetSeconds", 275.0);
            string allActiveOut = (string)InvokeMethod(plugin, "ExecuteCommand", "/bb castall", (double?)null)!;
            AssertEqual("All buffs active.", allActiveOut, "All-active /bb castall must return 'All buffs active.' without overwrite");
            host.RemoveActiveEffect(104);

            // /bb retry, /bb delay, and /bb gcd update settings cleanly
            string retryOut = (string)InvokeMethod(plugin, "ExecuteCommand", "/bb retry 0.40", (double?)null)!;
            AssertTrue(retryOut.Contains("0.40", StringComparison.Ordinal), $"/bb retry output: '{retryOut}'");
            string delayOut = (string)InvokeMethod(plugin, "ExecuteCommand", "/bb delay 0.65", (double?)null)!;
            AssertTrue(delayOut.Contains("0.65", StringComparison.Ordinal), $"/bb delay output: '{delayOut}'");
            string gcdOut = (string)InvokeMethod(plugin, "ExecuteCommand", "/bb gcd 0.75", (double?)null)!;
            AssertTrue(gcdOut.Contains("0.75", StringComparison.Ordinal), $"/bb gcd output: '{gcdOut}'");
            object afterTune = InvokeMethod(engine, "GetSettingsSnapshot")!;
            AssertTrue(Math.Abs(GetProp<double>(afterTune, "CastRetryIntervalSeconds") - 0.40) < 1e-6, "/bb retry persisted 0.40");
            AssertTrue(Math.Abs(GetProp<double>(afterTune, "CastAnimationDelaySeconds") - 0.65) < 1e-6, "/bb delay persisted 0.65");
            AssertTrue(Math.Abs(GetProp<double>(afterTune, "GlobalCooldownFloorSeconds") - 0.75) < 1e-6, "/bb gcd persisted 0.75");
            SetProp(engine, "ClockOffsetSeconds", 0.0);
        });

        // 12c. v1.1.0: DH 4 Per-Buff Extend gating (0x1000203D & 0x1000204C), /bb extend & live IHotbarSlot.MetamagicsOn status
        RunTest("v1.1.0 DH 4 Per-Buff Extend gating (0x1000203D / 0x1000204C), /bb extend & live hotbar MetamagicsOn status", () =>
        {
            const uint featExtendProp = 0x1000203Du;
            host.HotbarMetamagics[3u] = (0x0001, 0x0000); // Live DDO hotbar slot 3 has Extend ON

            // 1. Non-Extend character (0x1000203D == 0): CharacterHasExtend == false, /bb extend rejected
            host.EntityInt32Props[featExtendProp] = 0;
            object snapNoFeat = InvokeMethod(engine, "PollOnce", (double?)280.0)!;
            AssertTrue(!GetProp<bool>(engine, "CharacterHasExtend"), "0x1000203D == 0 must set CharacterHasExtend == false");
            AssertTrue(!GetProp<bool>(snapNoFeat, "CharacterHasExtend"), "Snapshot CharacterHasExtend == false");

            string refuseNoFeat = (string)InvokeMethod(plugin, "ExecuteCommand", "/bb extend haste on", (double?)280.1)!;
            AssertTrue(refuseNoFeat.Contains("Extend Spell feat", StringComparison.OrdinalIgnoreCase),
                $"Expected missing Extend feat refusal, got '{refuseNoFeat}'");

            // 2. Extend character (0x1000203D == 1): CharacterHasExtend == true, accepts Haste, rejects non-extendable Tenser's
            host.EntityInt32Props[featExtendProp] = 1;
            object snapWithFeat = InvokeMethod(engine, "PollOnce", (double?)281.0)!;
            AssertTrue(GetProp<bool>(engine, "CharacterHasExtend"), "0x1000203D == 1 must set CharacterHasExtend == true");
            AssertTrue(GetProp<bool>(snapWithFeat, "CharacterHasExtend"), "Snapshot CharacterHasExtend == true");

            string acceptHaste = (string)InvokeMethod(plugin, "ExecuteCommand", "/bb extend haste on", (double?)281.1)!;
            AssertTrue(acceptHaste.Contains("Always On", StringComparison.OrdinalIgnoreCase),
                $"Expected Always On confirmation for Haste, got '{acceptHaste}'");

            object afterAcceptSettings = InvokeMethod(engine, "GetSettingsSnapshot")!;
            object hasteDef = GetProp<Array>(afterAcceptSettings, "Buffs")!.Cast<object>()
                .Single(b => GetProp<string>(b, "Id") == "haste");
            AssertEqual("AlwaysOn", GetProp<object>(hasteDef, "ExtendMode").ToString(), "Haste ExtendMode persisted as AlwaysOn");

            // Non-extendable ability (0x1000204C = 0x10 without bit 0x1) must be rejected
            string refuseUnsupported = (string)InvokeMethod(plugin, "ExecuteCommand", "/bb extend tensers on", (double?)281.2)!;
            AssertTrue(refuseUnsupported.Contains("does not accept Extend Spell", StringComparison.OrdinalIgnoreCase),
                $"Expected unsupported Extend refusal, got '{refuseUnsupported}'");

            // Live read-only hotbar MetamagicsOn inspection (Bar 1 Slot 3 has 0x0001)
            object liveState = InvokeMethod(engine, "GetHotbarSlotExtendState", 1, 3)!;
            AssertTrue((bool)liveState.GetType().GetField("Item1")!.GetValue(liveState)!, "GetHotbarSlotExtendState found Bar 1 Slot 3");
            AssertEqual("AlwaysOn", liveState.GetType().GetField("Item2")!.GetValue(liveState)!.ToString(),
                "Live IHotbarSlot.MetamagicsOn = 0x0001 reported as AlwaysOn");

            // Swapping to non-Extend character resets CharacterHasExtend == false
            host.CharacterId = 0x3003UL;
            host.CharacterName = "FighterAlt";
            host.EntityInt32Props[featExtendProp] = 0;
            object swapSnap = InvokeMethod(engine, "PollOnce", (double?)282.0)!;
            AssertTrue(!GetProp<bool>(engine, "CharacterHasExtend"), "Swapping to non-Extend char resets CharacterHasExtend == false");
            AssertTrue(!GetProp<bool>(swapSnap, "CharacterHasExtend"), "Swap snapshot CharacterHasExtend == false");

            // Restore Arannis & clean up
            host.CharacterId = 0x1001UL;
            host.CharacterName = "Arannis";
            host.EntityInt32Props.Remove(featExtendProp);
            host.HotbarMetamagics.Clear();
            host.WeenieSpellMetamagicFlags.Clear();
            InvokeMethod(engine, "PollOnce", (double?)283.0);
        });

        // 12d. #228 regression: DH 4 OnKeyDownAsync must NOT pass stale monotonicNowOverride to StartOrToggleCastAll / CancelCastAll / TryCastNext / SnoozePrimary
        RunTest("#228 regression: DH 4 OnKeyDownAsync samples fresh GetMonotonicNow() after PollOnceCore and SendKey", () =>
        {
            host.RemoveActiveEffect(101);
            host.RemoveActiveEffect(102);
            host.RemoveActiveEffect(103);
            host.SentKeys.Clear();

            // Simulate 0.30s real latency inside SendKey (advancing ClockOffsetSeconds while SendKey runs).
            // If OnKeyDownAsync erroneously forwarded its entry `now` (300.0) into StartOrToggleCastAll(null, now),
            // _lastSyntheticSendKeyUntil would be stamped at 300.25 instead of 300.55, causing a synthetic echo at 300.40 to self-cancel CastAll!
            SetProp(engine, "ClockOffsetSeconds", 300.0);
            InvokeMethod(engine, "PollOnce", (double?)null);

            host.OnSendKeyCallback = () =>
            {
                double cur = GetProp<double>(engine, "ClockOffsetSeconds");
                SetProp(engine, "ClockOffsetSeconds", cur + 0.30);
            };
            try
            {
                host.FireKeyDown(0x41, ctrl: true, shift: true, alt: false, win: false, keyUp: false); // CastAllHotkey (Ctrl+Shift+A)
                host.FireKeyUp(0x41);
            }
            finally
            {
                host.OnSendKeyCallback = null;
            }

            AssertEqual(1, host.SentKeys.Count, "CastAllHotkey fired Attempt #1");
            // Advance +0.10s after SendKey (total +0.40s after KeyDown entry -> > 0.25s stale window, <= 0.25s fresh post-SendKey window!)
            SetProp(engine, "ClockOffsetSeconds", 300.40);
            host.FireKeyDown(0x31, ctrl: false, shift: false, alt: false, win: false, keyUp: false); // Synthetic SendKey echo for Slot 1
            host.FireKeyUp(0x31);

            AssertTrue(GetProp<object?>(InvokeMethod(engine, "GetLastSnapshot")!, "CastSequence") is not null,
                "Synthetic SendKey echo at t_entry+0.40s (t_postSend+0.10s) must NOT self-cancel CastAll — proves OnKeyDownAsync passed null override");

            InvokeMethod(plugin, "ExecuteCommand", "/bb stop", (double?)null);
            SetProp(engine, "ClockOffsetSeconds", 0.0);
        });

        // 12e. v1.1.0: Single-Button Sequential Cast-All default UX (Ctrl+Shift+B & Micro-HUD click) + /bb single off fallback
        RunTest("v1.1.0 DH 4 SingleButtonCastAll default: Ctrl+Shift+B & Micro-HUD click cast Buff #1 -> #2 sequentially, toggle off, and /bb single off casts 1 per tap", () =>
        {
            // Verify default SingleButtonCastAll == true
            object defS = InvokeMethod(engine, "GetSettingsSnapshot")!;
            AssertTrue(GetProp<bool>(defS, "SingleButtonCastAll"), "SingleButtonCastAll must default to true");

            // Configure fast pacing so sequential test is deterministic
            InvokeMethod(plugin, "ExecuteCommand", "/bb delay 0.50", (double?)null);
            InvokeMethod(plugin, "ExecuteCommand", "/bb gcd 0.40", (double?)null);
            InvokeMethod(plugin, "ExecuteCommand", "/bb retry 0.50", (double?)null);

            host.RemoveActiveEffect(101);
            host.RemoveActiveEffect(102);
            host.AddActiveEffect(103, 0x55AA3, "Haste", 45.0, 60f);
            host.SentKeys.Clear();

            SetProp(engine, "ClockOffsetSeconds", 350.0);
            InvokeMethod(engine, "PollOnce", (double?)null);

            // 1. Single press of Ctrl+Shift+B starts Cast All and fires Buff #1 (Death Ward)
            host.FireKeyDown(0x42, ctrl: true, shift: true, alt: false, win: false, keyUp: false);
            host.FireKeyUp(0x42);
            AssertEqual(1, host.SentKeys.Count, "Single Ctrl+Shift+B fires Buff #1");
            AssertTrue(GetProp<object?>(InvokeMethod(engine, "GetLastSnapshot")!, "CastSequence") is not null,
                "Single Ctrl+Shift+B activates CastSequence when SingleButtonCastAll=true");

            // Confirm Buff #1 via OnHotbarUsage -> advance past 0.50s animation -> Buff #2 fires automatically!
            host.FireHotbarUsage(0, 0, 0x70000001u);
            SetProp(engine, "ClockOffsetSeconds", 350.65);
            InvokeMethod(engine, "PollOnce", (double?)null);
            AssertEqual(2, host.SentKeys.Count, "Buff #2 (Displacement) fires automatically from single Ctrl+Shift+B press");

            // Second press of Ctrl+Shift+B toggles sequence OFF cleanly!
            SetProp(engine, "ClockOffsetSeconds", 351.0);
            host.FireKeyDown(0x42, ctrl: true, shift: true, alt: false, win: false, keyUp: false);
            host.FireKeyUp(0x42);
            AssertTrue(GetProp<object?>(InvokeMethod(engine, "GetLastSnapshot")!, "CastSequence") is null,
                "Second Ctrl+Shift+B toggles active CastSequence OFF cleanly");

            // 2. Micro-HUD pill click (onCastPrimary) starts Cast All when SingleButtonCastAll == true
            SetProp(engine, "ClockOffsetSeconds", 355.0);
            InvokeMethod(engine, "PollOnce", (double?)null);
            host.SentKeys.Clear();
            FieldInfo castPrimaryField = overlay.GetType().GetField("_onCastPrimary", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var castPrimaryAction = (Action)castPrimaryField.GetValue(overlay)!;
            castPrimaryAction();
            AssertEqual(1, host.SentKeys.Count, "Micro-HUD click fires Buff #1");
            AssertTrue(GetProp<object?>(InvokeMethod(engine, "GetLastSnapshot")!, "CastSequence") is not null,
                "Micro-HUD click starts CastSequence when SingleButtonCastAll=true");
            castPrimaryAction(); // Second click toggles off!
            AssertTrue(GetProp<object?>(InvokeMethod(engine, "GetLastSnapshot")!, "CastSequence") is null,
                "Second Micro-HUD click toggles CastSequence OFF");

            // 3. /bb single off -> SingleButtonCastAll == false -> Ctrl+Shift+B casts 1 single buff per tap (no CastSequence)
            string singleOffOut = (string)InvokeMethod(plugin, "ExecuteCommand", "/bb single off", (double?)null)!;
            AssertTrue(singleOffOut.Contains("OFF", StringComparison.OrdinalIgnoreCase), $"/bb single off output: '{singleOffOut}'");
            AssertTrue(!GetProp<bool>(InvokeMethod(engine, "GetSettingsSnapshot")!, "SingleButtonCastAll"), "/bb single off persisted false");

            SetProp(engine, "ClockOffsetSeconds", 360.0);
            InvokeMethod(engine, "PollOnce", (double?)null);
            host.SentKeys.Clear();

            host.FireKeyDown(0x42, ctrl: true, shift: true, alt: false, win: false, keyUp: false);
            host.FireKeyUp(0x42);
            AssertEqual(1, host.SentKeys.Count, "With SingleButtonCastAll=false, Ctrl+Shift+B casts 1 buff");
            AssertTrue(GetProp<object?>(InvokeMethod(engine, "GetLastSnapshot")!, "CastSequence") is null,
                "With SingleButtonCastAll=false, Ctrl+Shift+B must NOT start CastSequence");

            // Advancing time + PollOnce must NOT auto-cast Buff #2
            SetProp(engine, "ClockOffsetSeconds", 362.0);
            InvokeMethod(engine, "PollOnce", (double?)null);
            AssertEqual(1, host.SentKeys.Count, "With SingleButtonCastAll=false, no auto-cast of Buff #2 on subsequent poll");

            // Restore /bb single on
            string singleOnOut = (string)InvokeMethod(plugin, "ExecuteCommand", "/bb single on", (double?)null)!;
            AssertTrue(singleOnOut.Contains("ON", StringComparison.OrdinalIgnoreCase), $"/bb single on output: '{singleOnOut}'");
            AssertTrue(GetProp<bool>(InvokeMethod(engine, "GetSettingsSnapshot")!, "SingleButtonCastAll"), "/bb single on restored true");
            SetProp(engine, "ClockOffsetSeconds", 0.0);
        });

        // 12f. v1.2.0: DH 4 zero per-tick GetActiveEffects() polling, zero idle IsUserMoving() calls, event lifecycle & float/int/ReadFailed cooldown spec
        RunTest("v1.2.0 DH 4 zero per-tick GetActiveEffects() polling, zero idle IsUserMoving() calls, event lifecycle & cooldown spec", () =>
        {
            SetProp(engine, "ClockOffsetSeconds", 400.0);
            InvokeMethod(engine, "PollOnce", (double?)null);

            int activeCallsBefore = host.GetActiveEffectsCallCount;
            int movementCallsBefore = host.RunningForwardCallCount;

            // Express Haste (60s duration, AblativeReduction=100) via event
            const int hasteEffId = 505;
            const int hasteEffDid = 0x55CC01;
            host.WeeniePropCallCounts.Remove(unchecked((uint)hasteEffDid));
            host.AddActiveEffect(hasteEffId, hasteEffDid, "Haste", remainingSeconds: 60.0, durationSeconds: 60f, ablativeReduction: 100);

            // 16 consecutive idle polls across 50s -> 0 GetActiveEffects() calls, 0 RunningForward calls, and countdown projects Active -> Expiring!
            for (int tick = 1; tick <= 16; tick++)
            {
                SetProp(engine, "ClockOffsetSeconds", 400.0 + tick * (50.0 / 16.0));
                InvokeMethod(engine, "PollOnce", (double?)null);
            }
            AssertEqual(activeCallsBefore, host.GetActiveEffectsCallCount, "Zero GetActiveEffects() calls across 16 idle DH4 polls");
            AssertEqual(movementCallsBefore, host.RunningForwardCallCount, "Zero IsUserMoving()/RunningForward calls during idle DH4 polls");

            object snapExp = InvokeMethod(engine, "GetLastSnapshot")!;
            object hasteSt = GetProp<Array>(snapExp, "AllStatuses")!.Cast<object>()
                .Single(s => GetProp<string>(GetProp<object>(s, "Definition")!, "Id") == "haste");
            AssertEqual("Expiring", GetProp<object>(hasteSt, "State").ToString(), "In-memory countdown projection transitions Haste Active -> Expiring");

            // Pause via OnEffectUpdateDuration -> holds remaining across +20s; OnEffectAblativeUse updates AblativeReduction
            SetProp(engine, "ClockOffsetSeconds", 460.0);
            host.FireEffectUpdateDuration(hasteEffId, remainingSeconds: 30, originalDuration: 60f, isPaused: true);
            SetProp(engine, "ClockOffsetSeconds", 480.0);
            InvokeMethod(engine, "PollOnce", (double?)null);
            object hastePaused = GetProp<Array>(InvokeMethod(engine, "GetLastSnapshot")!, "AllStatuses")!.Cast<object>()
                .Single(s => GetProp<string>(GetProp<object>(s, "Definition")!, "Id") == "haste");
            AssertTrue(GetProp<bool>(hastePaused, "IsPaused"), "OnEffectUpdateDuration sets IsPaused=true");
            AssertTrue(Math.Abs((GetProp<double?>(hastePaused, "RemainingSeconds") ?? 0.0) - 30.0) < 0.25, "Paused effect holds 30s across +20s");

            host.FireEffectAblativeUse(hasteEffId, damageAmount: 60);
            object hasteAbl = GetProp<Array>(InvokeMethod(engine, "GetLastSnapshot")!, "AllStatuses")!.Cast<object>()
                .Single(s => GetProp<string>(GetProp<object>(s, "Definition")!, "Id") == "haste");
            AssertEqual(40, GetProp<int>(hasteAbl, "AblativeReduction"), "OnEffectAblativeUse reduces AblativeReduction 100 -> 40");

            // Suppress -> Missing with 0 GetActiveEffects() calls
            host.RemoveActiveEffect(hasteEffId);
            object hasteMissing = GetProp<Array>(InvokeMethod(engine, "GetLastSnapshot")!, "AllStatuses")!.Cast<object>()
                .Single(s => GetProp<string>(GetProp<object>(s, "Definition")!, "Id") == "haste");
            AssertEqual("Missing", GetProp<object>(hasteMissing, "State").ToString(), "OnEffectSuppress transitions Haste -> Missing");
            AssertEqual(activeCallsBefore, host.GetActiveEffectsCallCount, "Full DH4 event lifecycle used 0 GetActiveEffects() calls");

            // DH4 float timer (IFloatProperty), int timer (IInt32Property), and corrupt property -> CooldownUnreadable!
            const uint hasteTimerProp = 0x10009991u;
            host.ServerTimestamp = 5000.0;
            host.EntityDoubleProps.Clear();
            host.EntityFloatProps[hasteTimerProp] = 5015.0f;
            SetProp(engine, "ClockOffsetSeconds", 485.0);
            object snapFloat = InvokeMethod(engine, "PollOnce", (double?)null)!;
            object stFloat = GetProp<Array>(snapFloat, "AllStatuses")!.Cast<object>()
                .Single(s => GetProp<string>(GetProp<object>(s, "Definition")!, "Id") == "haste");
            AssertEqual("OnCooldown", GetProp<object>(stFloat, "Readiness").ToString(), "DH4 IFloatProperty future timer marks OnCooldown");

            host.EntityFloatProps.Clear();
            host.EntityInt32Props[hasteTimerProp] = 5020;
            SetProp(engine, "ClockOffsetSeconds", 486.0);
            object snapInt = InvokeMethod(engine, "PollOnce", (double?)null)!;
            object stInt = GetProp<Array>(snapInt, "AllStatuses")!.Cast<object>()
                .Single(s => GetProp<string>(GetProp<object>(s, "Definition")!, "Id") == "haste");
            AssertEqual("OnCooldown", GetProp<object>(stInt, "Readiness").ToString(), "DH4 IInt32Property future timer marks OnCooldown");

            host.EntityInt32Props.Remove(hasteTimerProp);
            host.EntityCorruptTimerProps.Add(hasteTimerProp);
            SetProp(engine, "ClockOffsetSeconds", 487.0);
            object snapCorrupt = InvokeMethod(engine, "PollOnce", (double?)null)!;
            object stCorrupt = GetProp<Array>(snapCorrupt, "AllStatuses")!.Cast<object>()
                .Single(s => GetProp<string>(GetProp<object>(s, "Definition")!, "Id") == "haste");
            AssertEqual("CooldownUnreadable", GetProp<object>(stCorrupt, "Readiness").ToString(), "DH4 corrupt timer property marks CooldownUnreadable");

            host.EntityCorruptTimerProps.Clear();
            SetProp(engine, "ClockOffsetSeconds", 0.0);
        });

        // 12g. v1.2.1: DH 4 active-buff expiration math (AppTs=120.5/ServerTs=500k, zone-in AppTs=-40, Dur=-1f) & Alchemist recipe 0x100011AF->0x100011CB->0x10000A8D matching
        RunTest("v1.2.1 DH 4 active-buff expiration math & Alchemist recipe 0x100011AF->0x10000A8D matching (0 recasts)", () =>
        {
            const uint recipeGlcDid = 0x70033522u;
            const uint spellGlcDid = 0x70032B5Cu;
            const uint masterGlcDid = 0x70032B7Du;
            const int ghEffectDid = 1879049697; // 0x700005E1 Greater Heroism

            host.WeenieSpellLink[recipeGlcDid] = spellGlcDid;
            host.WeenieSpellMaster[spellGlcDid] = masterGlcDid;
            host.WeenieGrantedEffectDids[masterGlcDid] = [ghEffectDid, 1879052055, 1879072774];
            host.HotbarRefDidOverrides[1u] = recipeGlcDid;

            object origSettings = InvokeMethod(engine, "GetSettingsSnapshot")!;
            Array origBuffs = GetProp<Array>(origSettings, "Buffs")!;
            double origServerTs = host.ServerTimestamp;

            Array v121Buffs = Array.CreateInstance(buffDefType, 2);
            v121Buffs.SetValue(CreateBuffDef(buffDefType, "glc", "Greater Liquid Courage", catEssential, 1, 1), 0);
            v121Buffs.SetValue(CreateBuffDef(buffDefType, "true-seeing", "True Seeing", catEssential, 1, 2), 1);
            ApplySettingsAction(engine, settingsType, s => SetProp(s, "Buffs", v121Buffs));

            host.ServerTimestamp = 500_000.0;
            SetProp(engine, "ClockOffsetSeconds", 600.0);
            InvokeMethod(engine, "PollOnce", (double?)null);

            // 1. Positive ApplicationTimestamp (120.5) with ServerTimestamp=500,000 -> ~360s Active (NEVER 0.0s Missing!)
            host.FireEffectExpressRaw(9201, ghEffectDid, "Greater Heroism", duration: 360f, applicationTimestamp: 120.5);
            host.FireEffectExpressRaw(9202, 0x70009911, "True Seeing", duration: -1f, applicationTimestamp: 50.0);
            object snap1 = InvokeMethod(engine, "PollOnce", (double?)null)!;

            object stGlc = GetProp<Array>(snap1, "AllStatuses")!.Cast<object>()
                .Single(s => GetProp<string>(GetProp<object>(s, "Definition")!, "Id") == "glc");
            AssertEqual("Active", GetProp<object>(stGlc, "State").ToString(), "Greater Liquid Courage must match active Greater Heroism via 0x100011AF->0x100011CB->0x10000A8D");
            double? remGlc = GetProp<double?>(stGlc, "RemainingSeconds");
            AssertTrue(remGlc.HasValue && remGlc.Value > 350.0 && remGlc.Value <= 360.5, $"Expected ~360s remaining with AppTs=120.5/ServerTs=500k, got {remGlc}");

            object stPerm = GetProp<Array>(snap1, "AllStatuses")!.Cast<object>()
                .Single(s => GetProp<string>(GetProp<object>(s, "Definition")!, "Id") == "true-seeing");
            AssertEqual("Active", GetProp<object>(stPerm, "State").ToString(), "Duration=-1f marks True Seeing Active");
            AssertTrue(GetProp<bool>(stPerm, "IsPermanent"), "Duration=-1f marks IsPermanent == true");

            // Cast All must perform 0 recasts!
            int keysBefore = host.SentKeys.Count;
            InvokeMethod(engine, "ExecuteCommand", "/bb castall", (double?)null);
            AssertEqual(keysBefore, host.SentKeys.Count, "Active recipe + permanent buffs must trigger 0 recasts");

            // 2. Negative ApplicationTimestamp (-40.0) on zone-in -> ~320s remaining (Active)!
            host.FireEffectExpressRaw(9201, ghEffectDid, "Greater Heroism", duration: 360f, applicationTimestamp: -40.0);
            object snap2 = InvokeMethod(engine, "PollOnce", (double?)null)!;
            object stZone = GetProp<Array>(snap2, "AllStatuses")!.Cast<object>()
                .Single(s => GetProp<string>(GetProp<object>(s, "Definition")!, "Id") == "glc");
            double? remZone = GetProp<double?>(stZone, "RemainingSeconds");
            AssertEqual("Active", GetProp<object>(stZone, "State").ToString(), "Zone-in AppTs=-40 stays Active");
            AssertTrue(remZone.HasValue && remZone.Value > 314.0 && remZone.Value <= 320.5, $"Zone-in AppTs=-40 must produce ~320s remaining, got {remZone}");

            // Restore
            host.RemoveActiveEffect(9201);
            host.RemoveActiveEffect(9202);
            host.HotbarRefDidOverrides.Remove(1u);
            host.ServerTimestamp = origServerTs;
            ApplySettingsAction(engine, settingsType, s => SetProp(s, "Buffs", origBuffs));
            SetProp(engine, "ClockOffsetSeconds", 0.0);
        });

        // 12h. v1.2.1 DH 4 proactive .dat audit: Feat_BaseFeat (0x10001809), ExecutionEffects (0x10001D75) & Toggle protection (0x10001D47)
        RunTest("v1.2.1 DH 4 Feat_BaseFeat (0x10001809), ExecutionEffects (0x10001D75) & active Toggle protection (0x10001D47)", () =>
        {
            const uint sdRank2Did = 0x70020444u;
            const uint sdBaseDid = 0x70020440u;
            const uint sdToggleProp = 0x100088F9u;
            const int sdExecEffDid = 0x700204EB;

            host.WeenieBaseFeatLink[sdRank2Did] = sdBaseDid;
            host.WeenieIsToggle.Add(sdBaseDid);
            host.WeenieIsActive.Add(sdBaseDid);
            host.WeenieTogglePropName[sdBaseDid] = sdToggleProp;
            host.WeenieExecutionEffectDids[sdBaseDid] = [sdExecEffDid];
            host.HotbarRefDidOverrides[2u] = sdRank2Did;

            object origSettings = InvokeMethod(engine, "GetSettingsSnapshot")!;
            Array origBuffs = GetProp<Array>(origSettings, "Buffs")!;

            Array toggleBuffs = Array.CreateInstance(buffDefType, 1);
            toggleBuffs.SetValue(CreateBuffDef(buffDefType, "sacred-defense", "Sacred Defense", catEssential, 1, 2), 0);
            ApplySettingsAction(engine, settingsType, s => SetProp(s, "Buffs", toggleBuffs));

            // 1. Toggle ON on entity -> Active (Permanent) & 0 recasts even with 0 active effects!
            host.EntityInt32Props[sdToggleProp] = 1;
            SetProp(engine, "ClockOffsetSeconds", 620.0);
            object snapOn = InvokeMethod(engine, "PollOnce", (double?)null)!;
            object stOn = GetProp<Array>(snapOn, "AllStatuses")!.Cast<object>()
                .Single(s => GetProp<string>(GetProp<object>(s, "Definition")!, "Id") == "sacred-defense");
            AssertEqual("Active", GetProp<object>(stOn, "State").ToString(), "DH4 active toggle (0x10001D47 != 0) marks Sacred Defense Active");
            AssertTrue(GetProp<bool>(stOn, "IsPermanent"), "DH4 active toggle is marked IsPermanent");

            int keysBefore = host.SentKeys.Count;
            InvokeMethod(engine, "ExecuteCommand", "/bb castall", (double?)null);
            AssertEqual(keysBefore, host.SentKeys.Count, "DH4 active toggle must NEVER be recast/toggled OFF");

            // 2. Toggle OFF on entity -> Missing, then matches ExecutionEffectDids (0x10001D75) when active effect appears!
            host.EntityInt32Props[sdToggleProp] = 0;
            SetProp(engine, "ClockOffsetSeconds", 621.0);
            object snapOff = InvokeMethod(engine, "PollOnce", (double?)null)!;
            object stOff = GetProp<Array>(snapOff, "AllStatuses")!.Cast<object>()
                .Single(s => GetProp<string>(GetProp<object>(s, "Definition")!, "Id") == "sacred-defense");
            AssertEqual("Missing", GetProp<object>(stOff, "State").ToString(), "DH4 inactive toggle transitions to Missing");

            host.FireEffectExpressRaw(9255, sdExecEffDid, "Stance Aura", duration: -1f, applicationTimestamp: 0.0);
            object snapExec = InvokeMethod(engine, "PollOnce", (double?)null)!;
            object stExec = GetProp<Array>(snapExec, "AllStatuses")!.Cast<object>()
                .Single(s => GetProp<string>(GetProp<object>(s, "Definition")!, "Id") == "sacred-defense");
            AssertEqual("Active", GetProp<object>(stExec, "State").ToString(), "DH4 ExecutionEffectDids (0x10001D75) matches differently-named active stance effect");

            // Restore
            host.RemoveActiveEffect(9255);
            host.EntityInt32Props.Remove(sdToggleProp);
            host.HotbarRefDidOverrides.Remove(2u);
            ApplySettingsAction(engine, settingsType, s => SetProp(s, "Buffs", origBuffs));
            SetProp(engine, "ClockOffsetSeconds", 0.0);
        });

        // 13. Clean Terminate & settings persistence
        RunTest("Terminate disposes engine, overlay, and flushes settings cleanly (idempotent)", () =>
        {
            InvokeMethod(plugin, "Terminate");
            InvokeMethod(plugin, "Terminate");

            AssertTrue(GetProp<object?>(plugin, "Engine") is null, "Engine cleared after Terminate");
            AssertTrue(GetProp<object?>(plugin, "OverlayForm") is null, "OverlayForm cleared after Terminate");
            AssertTrue(File.Exists(Path.Combine(dataDir, "buff-bot.json")), "buff-bot.json persisted");
        });

        // 14. Bug #3: Hidden init -> background thread poll -> show -> Terminate() must NOT deadlock or create HWND on ThreadPool
        RunTest("Hidden init -> background poll -> show -> Terminate completes cleanly without WinForms HWND deadlock", () =>
        {
            string bgDataDir = Path.Combine(dataDir, "bg-hwnd-test");
            Directory.CreateDirectory(bgDataDir);

            var bgHost = new MockDh4Host(sdkAsm);
            object bgPlugin = Activator.CreateInstance(pluginType)!;
            InvokeMethod(bgPlugin, "Initialize", bgHost.GameDataProvider, bgDataDir);

            Form bgOverlay = (Form)GetProp<object>(bgPlugin, "OverlayForm")!;
            Control bgConfig = (Control)GetProp<object>(bgPlugin, "ConfigControl")!;
            object bgEngine = GetProp<object>(bgPlugin, "Engine")!;

            // Initially hidden (Buffs = [], AutoHideWhenAllActive = true), handles must ALREADY exist on the STA UI thread!
            AssertTrue(!bgOverlay.Visible, "Overlay starts hidden when Buffs is empty");
            AssertTrue(bgOverlay.IsHandleCreated, "Overlay HWND must be created on UI thread during Initialize");
            AssertTrue(!bgOverlay.InvokeRequired, "Overlay HWND must belong to UI thread after Initialize");
            AssertTrue(bgConfig.IsHandleCreated, "ConfigControl HWND must be created on UI thread during Initialize");
            AssertTrue(!bgConfig.InvokeRequired, "ConfigControl HWND must belong to UI thread after Initialize");

            // Add a buff that is currently active so overlay stays hidden after UpdateSettings
            bgHost.AddActiveEffect(effectId: 401, effectDid: 0x55AA9, name: "Death Ward", remainingSeconds: 300.0, durationSeconds: 600f);
            Array singleBuff = Array.CreateInstance(buffDefType, 1);
            singleBuff.SetValue(CreateBuffDef(buffDefType, "bg-dw", "Death Ward", catEssential, 1, 1), 0);
            ApplySettingsAction(bgEngine, settingsType, s =>
            {
                SetProp(s, "Buffs", singleBuff);
                SetProp(s, "AutoHideWhenAllActive", true);
            });
            AssertTrue(!bgOverlay.Visible, "Overlay remains hidden while Death Ward is active");

            // Expire Death Ward and trigger PollOnce on a background ThreadPool thread (simulating _pollTimer!)
            bgHost.RemoveActiveEffect(401);
            Task.Run(() => InvokeMethod(bgEngine, "PollOnce", (double?)200.0)).GetAwaiter().GetResult();

            // Overlay HWND must STILL belong to the UI thread (InvokeRequired == false on UI thread!)
            AssertTrue(!bgOverlay.InvokeRequired, "Background PollOnce must NEVER create/move HWND onto a ThreadPool thread");

            // Pump queued UI posts and verify overlay shows cleanly
            Application.DoEvents();
            AssertTrue(bgOverlay.Visible, "Overlay becomes visible on UI thread after pumping posted snapshot");

            // Terminate() must complete immediately with zero deadlock (guarded by watchdog)
            var sw = System.Diagnostics.Stopwatch.StartNew();
            InvokeMethod(bgPlugin, "Terminate");
            sw.Stop();
            AssertTrue(sw.ElapsedMilliseconds < 3000, $"Terminate() must complete without hanging (took {sw.ElapsedMilliseconds}ms)");
            AssertTrue(bgOverlay.IsDisposed, "Overlay disposed cleanly on Terminate");
        });
    }

    private static object CreateBuffDef(Type buffDefType, string id, string name, object category, int hotbar, int slot)
    {
        Type extendType = buffDefType.Assembly.GetType("VoK.BuffBot.BuffExtendMode", throwOnError: true)!;
        object stdExtend = Enum.Parse(extendType, "Standard");
        return Activator.CreateInstance(
            buffDefType,
            id,
            name,
            category,
            hotbar,
            slot,
            0u,
            null,
            0.0,
            0.0,
            true,
            0.0,
            stdExtend)!;
    }

    private static void ApplySettingsAction(object engine, Type settingsType, Action<object> mutator)
    {
        Type actionType = typeof(Action<>).MakeGenericType(settingsType);
        MethodInfo wrapper = typeof(Program).GetMethod(nameof(InvokeObjectAction), BindingFlags.NonPublic | BindingFlags.Static)!;
        var holder = new ActionHolder(mutator);
        Delegate del = Delegate.CreateDelegate(actionType, holder, typeof(ActionHolder).GetMethod(nameof(ActionHolder.Invoke))!.MakeGenericMethod(settingsType));
        MethodInfo updateMethod = engine.GetType().GetMethod("UpdateSettings")!;
        updateMethod.Invoke(engine, [del, true]);
    }

    private static void InvokeObjectAction<T>(Action<object> action, T target) where T : class => action(target);

    private sealed class ActionHolder(Action<object> inner)
    {
        public void Invoke<T>(T target) where T : class => inner(target);
    }

    private static string GetPrimaryBuffName(object snapshot)
    {
        object? primary = GetProp<object?>(snapshot, "PrimaryItem");
        AssertTrue(primary is not null, "PrimaryItem is not null");
        object status = GetProp<object>(primary!, "Status")!;
        object def = GetProp<object>(status, "Definition")!;
        return GetProp<string>(def, "DisplayName")!;
    }

    private static T GetProp<T>(object target, string name)
    {
        PropertyInfo prop = target.GetType().GetProperty(name, BindingFlags.Public | BindingFlags.Instance)
            ?? throw new MissingMemberException(target.GetType().FullName, name);
        return (T)prop.GetValue(target)!;
    }

    private static void SetProp(object target, string name, object? value)
    {
        PropertyInfo prop = target.GetType().GetProperty(name, BindingFlags.Public | BindingFlags.Instance)
            ?? throw new MissingMemberException(target.GetType().FullName, name);
        prop.SetValue(target, value);
    }

    private static object? InvokeMethod(object target, string name, params object?[] args)
    {
        MethodInfo? method = target.GetType().GetMethods(BindingFlags.Public | BindingFlags.Instance)
            .FirstOrDefault(m => m.Name == name && m.GetParameters().Length == args.Length);
        if (method is null)
            throw new MissingMethodException(target.GetType().FullName, name);
        return method.Invoke(target, args);
    }

    private static void RunTest(string name, Action body)
    {
        try
        {
            body();
            _passed++;
            Console.WriteLine($"[PASS] {name}");
        }
        catch (Exception ex)
        {
            _failed++;
            Console.Error.WriteLine($"[FAIL] {name}: {ex.Message}");
        }
    }

    private static void AssertTrue(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException($"Assertion failed: {message}");
    }

    private static void AssertEqual<T>(T expected, T actual, string message)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new InvalidOperationException($"Assertion failed ({message}): expected '{expected}', got '{actual}'");
    }

    private sealed class SmokeLoadContext(string sdkDllPath, string pluginDir) : AssemblyLoadContext(isCollectible: false)
    {
        protected override Assembly? Load(AssemblyName assemblyName)
        {
            if (string.Equals(assemblyName.Name, "VoK.Sdk", StringComparison.OrdinalIgnoreCase))
                return LoadFromAssemblyPath(sdkDllPath);

            string candidate = Path.Combine(pluginDir, assemblyName.Name + ".dll");
            if (File.Exists(candidate))
                return LoadFromAssemblyPath(candidate);

            return null;
        }
    }

    private sealed class MockDh4Host
    {
        private readonly Assembly _sdkAsm;
        private readonly Type _hotKeyArgsType;
        private readonly Type _inputActionsType;
        private readonly Type _lifeStateType;

        private readonly Dictionary<int, object> _activeEffects = new();
        private readonly List<Func<object?, Task>> _effectExpressHandlers = new();
        private readonly List<Func<object?, Task>> _effectSuppressHandlers = new();
        private readonly List<Func<object?, Task>> _effectDurationHandlers = new();
        private readonly List<Func<object?, Task>> _effectAblativeHandlers = new();
        private readonly List<Func<object?, Task>> _keyDownHandlers = new();
        private readonly List<Func<object?, Task>> _keyUpHandlers = new();
        private readonly List<Func<object?, Task>> _hotbarUsageHandlers = new();
        private readonly List<Func<object?, Task>> _progressStartHandlers = new();
        private readonly List<Func<object?, Task>> _progressStopHandlers = new();
        private readonly List<Delegate> _userInputHandlers = new();

        public object GameDataProvider { get; }
        public List<object> SentKeys { get; } = new();
        public bool InTownFlag { get; set; }
        public bool RunningForward { get; set; }
        public int CurrentHp { get; set; } = 500;
        public int CurrentSp { get; set; } = 1200;
        public ulong? CharacterId { get; set; } = 0x1001UL;
        public string ServerName { get; set; } = "Cormyr";
        public string CharacterName { get; set; } = "Arannis";
        public double ServerTimestamp { get; set; } = 1000.0;
        public HashSet<uint> WeenieGuildBuffDids { get; } = new();
        public Dictionary<uint, uint> WeenieCooldownTimer1 { get; } = new();
        public Dictionary<uint, ulong> WeenieSpellMetamagicFlags { get; } = new();
        public Dictionary<uint, uint> WeenieSpellLink { get; } = new();
        public Dictionary<uint, uint> WeenieSpellMaster { get; } = new();
        public Dictionary<uint, int[]> WeenieGrantedEffectDids { get; } = new();
        public Dictionary<uint, uint> WeenieBaseFeatLink { get; } = new();
        public HashSet<uint> WeenieIsToggle { get; } = new();
        public HashSet<uint> WeenieIsActive { get; } = new();
        public Dictionary<uint, uint> WeenieTogglePropName { get; } = new();
        public Dictionary<uint, int[]> WeenieExecutionEffectDids { get; } = new();
        public Dictionary<uint, uint> HotbarRefDidOverrides { get; } = new();
        public Dictionary<uint, (ushort On, ushort Off)> HotbarMetamagics { get; } = new();
        public Dictionary<uint, double> EntityDoubleProps { get; } = new();
        public Dictionary<uint, float> EntityFloatProps { get; } = new();
        public Dictionary<uint, int> EntityInt32Props { get; } = new();
        public HashSet<uint> EntityCorruptTimerProps { get; } = new();
        public int GetActiveEffectsCallCount { get; private set; }
        public int RunningForwardCallCount { get; private set; }
        public Dictionary<uint, int> WeeniePropCallCounts { get; } = new();
        public Action? OnSendKeyCallback { get; set; }

        public MockDh4Host(Assembly sdkAsm)
        {
            _sdkAsm = sdkAsm;
            _hotKeyArgsType = sdkAsm.GetType("VoK.Sdk.Events.HotKeyEventArgs", throwOnError: true)!;
            _inputActionsType = sdkAsm.GetType("VoK.Sdk.Ddo.Enums.InputActions", throwOnError: true)!;
            _lifeStateType = sdkAsm.GetType("VoK.Sdk.Ddo.Enums.LifeState", throwOnError: true)!;

            // Immutable .dat weenie metadata (loaded once & cached just like real client_gamelogic.dat)
            WeenieCooldownTimer1[0x70000003u] = 0x10009991u;
            WeenieSpellMetamagicFlags[0x70000003u] = 0xB1UL;
            WeenieSpellMetamagicFlags[0x70000004u] = 0x10UL;

            object keymap = CreateProxy(sdkAsm.GetType("VoK.Sdk.Common.IKeymap", throwOnError: true)!, HandleKeymap);
            object eventProvider = CreateProxy(sdkAsm.GetType("VoK.Sdk.Ddo.IDdoEventProvider", throwOnError: true)!, HandleEventProvider);
            object currentChar = CreateProxy(sdkAsm.GetType("VoK.Sdk.IEntity", throwOnError: true)!, HandleEntity);

            Array hotbarSlots = BuildHotbarSlots();

            GameDataProvider = CreateProxy(
                sdkAsm.GetType("VoK.Sdk.Ddo.IDdoGameDataProvider", throwOnError: true)!,
                (method, args) => method.Name switch
                {
                    "get_EventProvider" => eventProvider,
                    "get_Keymap" => keymap,
                    "GetCurrentCharacterId" => CharacterId,
                    "GetServerName" => ServerName,
                    "GetCurrentCharacterName" => CharacterName,
                    "InTown" => (bool?)InTownFlag,
                    "get_RunningForward" => ReadRunningForward(),
                    "GetCurrentCharacter" => currentChar,
                    "GetActiveEffects" => BuildTypedEffectDictionary(),
                    "GetHotbarMap" => hotbarSlots,
                    "GetServerTimestamp" => ServerTimestamp,
                    "GetWeenieProperties" => BuildWeenieProperties((uint)args[0]!),
                    "SendKey" => RecordSentKey(args[0]!),
                    _ => GetDefaultValue(method.ReturnType)
                });
        }

        private bool ReadRunningForward()
        {
            RunningForwardCallCount++;
            return RunningForward;
        }

        public void AddActiveEffect(int effectId, int effectDid, string name, double remainingSeconds, float durationSeconds, int ablativeReduction = 0)
        {
            DateTime expirationUtc = DateTime.UtcNow.AddSeconds(remainingSeconds);
            object nameProp = CreateProxy(
                _sdkAsm.GetType("VoK.Sdk.Properties.IStringProperty", throwOnError: true)!,
                (m, _) => m.Name switch
                {
                    "get_PropertyId" => 0x1000048Du,
                    "get_StringValue" => name,
                    "get_Value" => name,
                    _ => GetDefaultValue(m.ReturnType)
                });

            Type propType = _sdkAsm.GetType("VoK.Sdk.Properties.IProperty", throwOnError: true)!;
            object propList = Activator.CreateInstance(typeof(List<>).MakeGenericType(propType))!;
            propList.GetType().GetMethod("Add")!.Invoke(propList, [nameProp]);

            object eff = CreateProxy(
                _sdkAsm.GetType("VoK.Sdk.Ddo.IActiveEffect", throwOnError: true)!,
                (m, _) => m.Name switch
                {
                    "get_EffectId" => effectId,
                    "get_EffectDid" => effectDid,
                    "get_Duration" => (float?)durationSeconds,
                    "get_IsPaused" => false,
                    "get_AblativeReduction" => 0,
                    "get_Properties" => propList,
                    "CalculateExpiration" => (DateTime?)expirationUtc,
                    _ => GetDefaultValue(m.ReturnType)
                });

            _activeEffects[effectId] = eff;

            // Emit OnEffectExpress with real DDO negative elapsed offset semantics (NEVER ServerTimestamp-relative!)
            double appTs = remainingSeconds < durationSeconds ? -(durationSeconds - remainingSeconds) : 0.0;
            object expressProxy = CreateProxy(
                _sdkAsm.GetType("VoK.Sdk.Ddo.IEffectExpress", throwOnError: true)!,
                (m, _) => m.Name switch
                {
                    "get_EffectId" => (int?)effectId,
                    "get_EffectDid" => effectDid,
                    "get_Duration" => (float?)durationSeconds,
                    "get_ApplicationTimestamp" => (double?)appTs,
                    "get_AblativeReduction" => (int?)ablativeReduction,
                    "get_Properties" => propList,
                    _ => GetDefaultValue(m.ReturnType)
                });
            foreach (var h in _effectExpressHandlers)
                h(expressProxy).GetAwaiter().GetResult();
        }

        public void FireEffectExpressRaw(int effectId, int effectDid, string name, float? duration, double? applicationTimestamp, int ablativeReduction = 0)
        {
            object nameProp = CreateProxy(
                _sdkAsm.GetType("VoK.Sdk.Properties.IStringProperty", throwOnError: true)!,
                (m, _) => m.Name switch
                {
                    "get_PropertyId" => 0x1000048Du,
                    "get_StringValue" => name,
                    "get_Value" => name,
                    _ => GetDefaultValue(m.ReturnType)
                });

            Type propType = _sdkAsm.GetType("VoK.Sdk.Properties.IProperty", throwOnError: true)!;
            object propList = Activator.CreateInstance(typeof(List<>).MakeGenericType(propType))!;
            propList.GetType().GetMethod("Add")!.Invoke(propList, [nameProp]);

            object expressProxy = CreateProxy(
                _sdkAsm.GetType("VoK.Sdk.Ddo.IEffectExpress", throwOnError: true)!,
                (m, _) => m.Name switch
                {
                    "get_EffectId" => (int?)effectId,
                    "get_EffectDid" => effectDid,
                    "get_Duration" => duration,
                    "get_ApplicationTimestamp" => applicationTimestamp,
                    "get_AblativeReduction" => (int?)ablativeReduction,
                    "get_Properties" => propList,
                    _ => GetDefaultValue(m.ReturnType)
                });
            foreach (var h in _effectExpressHandlers)
                h(expressProxy).GetAwaiter().GetResult();
        }

        public void FireEffectUpdateDuration(int effectId, int remainingSeconds, float originalDuration, bool isPaused)
        {
            object proxy = CreateProxy(
                _sdkAsm.GetType("VoK.Sdk.Ddo.IEffectUpdateDuration", throwOnError: true)!,
                (m, _) => m.Name switch
                {
                    "get_EffectId" => effectId,
                    "get_RemainingSeconds" => remainingSeconds,
                    "get_OriginalDuration" => originalDuration,
                    "get_IsPaused" => isPaused,
                    _ => GetDefaultValue(m.ReturnType)
                });
            foreach (var h in _effectDurationHandlers)
                h(proxy).GetAwaiter().GetResult();
        }

        public void FireEffectAblativeUse(int effectId, int damageAmount)
        {
            object proxy = CreateProxy(
                _sdkAsm.GetType("VoK.Sdk.Ddo.IEffectAblativeUse", throwOnError: true)!,
                (m, _) => m.Name switch
                {
                    "get_EffectId" => effectId,
                    "get_DamageAmount" => damageAmount,
                    _ => GetDefaultValue(m.ReturnType)
                });
            foreach (var h in _effectAblativeHandlers)
                h(proxy).GetAwaiter().GetResult();
        }

        public void RemoveActiveEffect(int effectId)
        {
            _activeEffects.Remove(effectId);
            foreach (var h in _effectSuppressHandlers)
                h(effectId).GetAwaiter().GetResult();
        }

        public void FireKeyDown(int vk, bool ctrl, bool shift, bool alt, bool win, bool keyUp)
        {
            object args = CreateHotKeyEventArgs(vk, ctrl, shift, alt, win, keyUp, !keyUp);
            foreach (var h in _keyDownHandlers)
                h(args).GetAwaiter().GetResult();
        }

        public void FireKeyUp(int vk)
        {
            object args = CreateHotKeyEventArgs(vk, false, false, false, false, true, false);
            foreach (var h in _keyUpHandlers)
                h(args).GetAwaiter().GetResult();
        }

        public void FireHotbarUsage(uint bar, uint slot, uint refDid)
        {
            Type slotType = _sdkAsm.GetType("VoK.Sdk.Ddo.IHotbarSlot", throwOnError: true)!;
            object proxy = CreateProxy(slotType, (m, _) => m.Name switch
            {
                "get_Bar" => bar,
                "get_Slot" => slot,
                "get_ReferenceDid" => refDid,
                _ => GetDefaultValue(m.ReturnType)
            });
            foreach (var h in _hotbarUsageHandlers)
                h(proxy).GetAwaiter().GetResult();
        }

        public void FireUserInput(uint inputAction, ulong timestamp)
        {
            foreach (var d in _userInputHandlers)
                ((Task)d.DynamicInvoke(inputAction, timestamp)!).GetAwaiter().GetResult();
        }

        public void FireProgressStart(string text)
        {
            foreach (var h in _progressStartHandlers)
                h(text).GetAwaiter().GetResult();
        }

        public void FireProgressStop(string text)
        {
            foreach (var h in _progressStopHandlers)
                h(text).GetAwaiter().GetResult();
        }

        private object CreateHotKeyEventArgs(int vk, bool ctrl, bool shift, bool alt, bool win, bool keyUp, bool keyDown)
        {
            ConstructorInfo ctor = _hotKeyArgsType
                .GetConstructors(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                .Single(c => c.GetParameters().Length == 8);
            return ctor.Invoke([vk, 0u, ctrl, shift, alt, win, keyUp, keyDown]);
        }

        private object? RecordSentKey(object hk)
        {
            SentKeys.Add(hk);
            OnSendKeyCallback?.Invoke();
            return null;
        }

        private object BuildTypedEffectDictionary()
        {
            GetActiveEffectsCallCount++;
            Type effType = _sdkAsm.GetType("VoK.Sdk.Ddo.IActiveEffect", throwOnError: true)!;
            object dict = Activator.CreateInstance(typeof(Dictionary<,>).MakeGenericType(typeof(int), effType))!;
            MethodInfo add = dict.GetType().GetMethod("Add")!;
            foreach (var kv in _activeEffects)
                add.Invoke(dict, [kv.Key, kv.Value]);
            return dict;
        }

        private Array BuildHotbarSlots()
        {
            Type slotType = _sdkAsm.GetType("VoK.Sdk.Ddo.IHotbarSlot", throwOnError: true)!;
            Array arr = Array.CreateInstance(slotType, 4);
            string[] actions = ["SHORTCUT_BAR_1_KEY", "SHORTCUT_BAR_2_KEY", "SHORTCUT_BAR_3_KEY", "SHORTCUT_BAR_4_KEY"];

            for (int i = 0; i < 4; i++)
            {
                uint slotNum = (uint)(i + 1);
                uint actionVal = Convert.ToUInt32(Enum.Parse(_inputActionsType, actions[i]), CultureInfo.InvariantCulture);
                object slot = CreateProxy(slotType, (m, _) => m.Name switch
                {
                    "get_Bar" => 1u,
                    "get_Slot" => slotNum,
                    "get_ShortcutType" => 2u,
                    "get_ReferenceDid" => HotbarRefDidOverrides.TryGetValue(slotNum, out uint ovDid) ? ovDid : (0x70000000u + slotNum),
                    "get_MetamagicsOn" => HotbarMetamagics.TryGetValue(slotNum, out var mm) ? mm.On : (ushort)0,
                    "get_MetamagicsOff" => HotbarMetamagics.TryGetValue(slotNum, out var mm2) ? mm2.Off : (ushort)0,
                    "GetInputAction" => (uint?)actionVal,
                    _ => GetDefaultValue(m.ReturnType)
                });
                arr.SetValue(slot, i);
            }

            return arr;
        }

        private object? HandleKeymap(MethodInfo method, object?[] args)
        {
            if (method.Name == "GetHotkey")
            {
                string? actionName = args[0] as string;
                int vk = actionName switch
                {
                    "SHORTCUT_BAR_1_KEY" => 0x31,
                    "SHORTCUT_BAR_2_KEY" => 0x32,
                    "SHORTCUT_BAR_3_KEY" => 0x33,
                    "SHORTCUT_BAR_4_KEY" => 0x34,
                    _ => 0x31
                };
                return CreateHotKeyEventArgs(vk, false, false, false, false, false, true);
            }
            return GetDefaultValue(method.ReturnType);
        }

        private object? HandleEventProvider(MethodInfo method, object?[] args)
        {
            if (method.Name == "get_OnEffectExpress")
                return CreateEventRegistrar(method.ReturnType, _effectExpressHandlers);
            if (method.Name == "get_OnEffectSuppress")
                return CreateEventRegistrar(method.ReturnType, _effectSuppressHandlers);
            if (method.Name == "get_OnEffectUpdateDuration")
                return CreateEventRegistrar(method.ReturnType, _effectDurationHandlers);
            if (method.Name == "get_OnEffectAblativeUse")
                return CreateEventRegistrar(method.ReturnType, _effectAblativeHandlers);
            if (method.Name == "get_KeyDown")
                return CreateEventRegistrar(method.ReturnType, _keyDownHandlers);
            if (method.Name == "get_KeyUp")
                return CreateEventRegistrar(method.ReturnType, _keyUpHandlers);
            if (method.Name == "get_OnHotbarUsage")
                return CreateEventRegistrar(method.ReturnType, _hotbarUsageHandlers);
            if (method.Name == "get_OnProgressStart")
                return CreateEventRegistrar(method.ReturnType, _progressStartHandlers);
            if (method.Name == "get_OnProgressStop")
                return CreateEventRegistrar(method.ReturnType, _progressStopHandlers);
            if (method.Name == "get_OnUserInput")
                return CreateDelegateRegistrar(method.ReturnType, _userInputHandlers);

            if (method.Name.StartsWith("get_", StringComparison.Ordinal) && method.ReturnType.IsInterface)
                return CreateEventRegistrar(method.ReturnType, null);

            return GetDefaultValue(method.ReturnType);
        }

        private object CreateDelegateRegistrar(Type registrarInterface, List<Delegate> sink)
        {
            return CreateProxy(registrarInterface, (m, a) =>
            {
                if (m.Name == "AddHandler" && a.Length == 1 && a[0] is Delegate del)
                    sink.Add(del);
                return null;
            });
        }

        private object CreateEventRegistrar(Type registrarInterface, List<Func<object?, Task>>? sink)
        {
            return CreateProxy(registrarInterface, (m, a) =>
            {
                if (m.Name == "AddHandler" && sink is not null && a.Length == 1 && a[0] is Delegate del)
                {
                    sink.Add(arg => (Task)del.DynamicInvoke(arg)!);
                }
                return null;
            });
        }

        private object? BuildWeenieProperties(uint did)
        {
            WeeniePropCallCounts[did] = WeeniePropCallCounts.GetValueOrDefault(did) + 1;
            bool isGuild = WeenieGuildBuffDids.Contains(did);
            bool hasTimer = WeenieCooldownTimer1.TryGetValue(did, out uint timerId);
            bool hasMetaFlags = WeenieSpellMetamagicFlags.TryGetValue(did, out ulong metaFlags);
            bool hasSpellLink = WeenieSpellLink.TryGetValue(did, out uint spellLinkDid);
            bool hasSpellMaster = WeenieSpellMaster.TryGetValue(did, out uint spellMasterDid);
            bool hasGranted = WeenieGrantedEffectDids.TryGetValue(did, out int[]? grantedDids) && grantedDids is { Length: > 0 };
            bool hasBaseFeat = WeenieBaseFeatLink.TryGetValue(did, out uint baseFeatDid);
            bool isToggle = WeenieIsToggle.Contains(did);
            bool isActive = WeenieIsActive.Contains(did);
            bool hasToggleProp = WeenieTogglePropName.TryGetValue(did, out uint togglePropId);
            bool hasExecEffects = WeenieExecutionEffectDids.TryGetValue(did, out int[]? execDids) && execDids is { Length: > 0 };
            bool isKnownHotbarSpell = did is >= 0x70000001u and <= 0x70000004u;
            if (!isGuild && !hasTimer && !hasMetaFlags && !hasSpellLink && !hasSpellMaster && !hasGranted && !hasBaseFeat && !isToggle && !isActive && !hasToggleProp && !hasExecEffects && !isKnownHotbarSpell)
                return null;

            return CreateProxy(
                _sdkAsm.GetType("VoK.Sdk.Properties.IPropertyCollection", throwOnError: true)!,
                (m, a) =>
                {
                    if (a.Length == 0)
                        return GetDefaultValue(m.ReturnType);
                    uint pid = (uint)a[0]!;
                    return m.Name switch
                    {
                        // PropertyType=19 cooldown timer reference: ONLY via GetPropertyIdProperty (not GetUInt32PropertyValue!)
                        "GetPropertyIdProperty" when hasTimer && pid == 0x10001DCAu => CreateUInt32Prop(pid, timerId),
                        "GetPropertyIdProperty" when hasSpellLink && pid == 0x100011AFu => CreateUInt32Prop(pid, spellLinkDid),
                        "GetPropertyIdProperty" when hasSpellMaster && pid == 0x100011CBu => CreateUInt32Prop(pid, spellMasterDid),
                        "GetPropertyIdProperty" when hasBaseFeat && pid == 0x10001809u => CreateUInt32Prop(pid, baseFeatDid),
                        "GetPropertyIdProperty" when hasToggleProp && pid == 0x10001D47u => CreateUInt32Prop(pid, togglePropId),
                        "GetArrayProperty" when hasGranted && pid == 0x10000A8Du => CreateOnSpellEffectsArrayProp(grantedDids!),
                        "GetArrayProperty" when hasExecEffects && pid == 0x10001D75u => CreateDirectEffectArrayProp(0x10001D75u, execDids!),
                        "GetBitFieldProperty" when hasMetaFlags && pid == 0x1000204Cu => CreateBitFieldProp(pid, metaFlags),
                        "GetProperty" when hasSpellLink && pid == 0x100011AFu => CreateUInt32Prop(pid, spellLinkDid),
                        "GetProperty" when hasSpellMaster && pid == 0x100011CBu => CreateUInt32Prop(pid, spellMasterDid),
                        "GetProperty" when hasBaseFeat && pid == 0x10001809u => CreateUInt32Prop(pid, baseFeatDid),
                        "GetProperty" when hasToggleProp && pid == 0x10001D47u => CreateUInt32Prop(pid, togglePropId),
                        "GetProperty" when hasGranted && pid == 0x10000A8Du => CreateOnSpellEffectsArrayProp(grantedDids!),
                        "GetProperty" when hasExecEffects && pid == 0x10001D75u => CreateDirectEffectArrayProp(0x10001D75u, execDids!),
                        "GetProperty" when hasMetaFlags && pid == 0x1000204Cu => CreateBitFieldProp(pid, metaFlags),
                        "GetBytePropertyValue" when isGuild && pid == 0x1000B046u => (byte?)1,
                        "GetInt32PropertyValue" when isGuild && pid == 0x1000B046u => (int?)1,
                        "GetInt32PropertyValue" when isToggle && pid == 0x10001AE5u => (int?)1,
                        "GetInt32PropertyValue" when isActive && pid == 0x10001AE6u => (int?)1,
                        _ => GetDefaultValue(m.ReturnType)
                    };
                });
        }

        private object CreateDirectEffectArrayProp(uint arrayPropId, int[] effectDids)
        {
            Type propType = _sdkAsm.GetType("VoK.Sdk.Properties.IProperty", throwOnError: true)!;
            Type listType = typeof(List<>).MakeGenericType(propType);
            object outerList = Activator.CreateInstance(listType)!;
            MethodInfo add = listType.GetMethod("Add")!;
            foreach (int effDid in effectDids)
                add.Invoke(outerList, [CreateUInt32Prop(0x10000919u, unchecked((uint)effDid))]);

            return CreateProxy(_sdkAsm.GetType("VoK.Sdk.Properties.IArrayProperty", throwOnError: true)!, (m, _) => m.Name switch
            {
                "get_PropertyId" => arrayPropId,
                "get_Properties" => outerList,
                _ => GetDefaultValue(m.ReturnType)
            });
        }

        private object CreateOnSpellEffectsArrayProp(int[] effectDids)
        {
            Type propType = _sdkAsm.GetType("VoK.Sdk.Properties.IProperty", throwOnError: true)!;
            Type listType = typeof(List<>).MakeGenericType(propType);
            object outerList = Activator.CreateInstance(listType)!;
            MethodInfo add = listType.GetMethod("Add")!;

            foreach (int effDid in effectDids)
            {
                object innerList = Activator.CreateInstance(listType)!;
                add.Invoke(innerList, [CreateUInt32Prop(0x10000919u, unchecked((uint)effDid))]);
                object entryArr = CreateProxy(_sdkAsm.GetType("VoK.Sdk.Properties.IArrayProperty", throwOnError: true)!, (m, a) => m.Name switch
                {
                    "get_PropertyId" => 0x10000909u,
                    "get_Properties" => innerList,
                    "GetProperty" when a.Length == 1 && (uint)a[0]! == 0x10000919u => CreateUInt32Prop(0x10000919u, unchecked((uint)effDid)),
                    "GetPropertyIdProperty" when a.Length == 1 && (uint)a[0]! == 0x10000919u => CreateUInt32Prop(0x10000919u, unchecked((uint)effDid)),
                    _ => GetDefaultValue(m.ReturnType)
                });
                add.Invoke(outerList, [entryArr]);
            }

            return CreateProxy(_sdkAsm.GetType("VoK.Sdk.Properties.IArrayProperty", throwOnError: true)!, (m, _) => m.Name switch
            {
                "get_PropertyId" => 0x10000A8Du,
                "get_Properties" => outerList,
                _ => GetDefaultValue(m.ReturnType)
            });
        }

        private object CreateBitFieldProp(uint propId, ulong rawMask) =>
            CreateProxy(_sdkAsm.GetType("VoK.Sdk.Properties.IBitFieldProperty", throwOnError: true)!, (m, _) => m.Name switch
            {
                "get_PropertyId" => propId,
                "get_RawValue" => (ulong?)rawMask,
                "get_Value" => (object)rawMask,
                _ => GetDefaultValue(m.ReturnType)
            });

        private object CreateUInt32Prop(uint propId, uint value) =>
            CreateProxy(_sdkAsm.GetType("VoK.Sdk.Properties.IUInt32Property", throwOnError: true)!, (m, _) => m.Name switch
            {
                "get_PropertyId" => propId,
                "get_UInt32Value" => (uint?)value,
                "get_RawUInt32" => value,
                "get_Value" => (object)value,
                _ => GetDefaultValue(m.ReturnType)
            });

        private object CreateDoubleProp(uint propId, double value) =>
            CreateProxy(_sdkAsm.GetType("VoK.Sdk.Properties.IDoubleProperty", throwOnError: true)!, (m, _) => m.Name switch
            {
                "get_PropertyId" => propId,
                "get_DoubleValue" => (double?)value,
                "get_Value" => (object)value,
                _ => GetDefaultValue(m.ReturnType)
            });

        private object CreateFloatProp(uint propId, float value) =>
            CreateProxy(_sdkAsm.GetType("VoK.Sdk.Properties.IFloatProperty", throwOnError: true)!, (m, _) => m.Name switch
            {
                "get_PropertyId" => propId,
                "get_FloatValue" => (float?)value,
                "get_Value" => (object)value,
                _ => GetDefaultValue(m.ReturnType)
            });

        private object CreateStringProp(uint propId, string value) =>
            CreateProxy(_sdkAsm.GetType("VoK.Sdk.Properties.IStringProperty", throwOnError: true)!, (m, _) => m.Name switch
            {
                "get_PropertyId" => propId,
                "get_StringValue" => value,
                "get_Value" => (object)value,
                _ => GetDefaultValue(m.ReturnType)
            });

        private object CreateInt32Prop(uint propId, int value) =>
            CreateProxy(_sdkAsm.GetType("VoK.Sdk.Properties.IInt32Property", throwOnError: true)!, (m, _) => m.Name switch
            {
                "get_PropertyId" => propId,
                "get_Int32Value" => (int?)value,
                "get_RawUInt32" => unchecked((uint)value),
                "get_Value" => (object)value,
                _ => GetDefaultValue(m.ReturnType)
            });

        private object? HandleEntity(MethodInfo method, object?[] args)
        {
            return method.Name switch
            {
                "get_HitPoints_Current" => (int?)CurrentHp,
                "get_SpellPoints_Current" => (int?)CurrentSp,
                "get_LifeState" => Activator.CreateInstance(
                    typeof(Nullable<>).MakeGenericType(_lifeStateType),
                    Enum.Parse(_lifeStateType, CurrentHp <= 0 ? "Dead" : "Alive")),
                "GetProperty" when args.Length == 1 && args[0] is uint pid && EntityCorruptTimerProps.Contains(pid) =>
                    CreateStringProp(pid, "not-a-number"),
                "GetProperty" when args.Length == 1 && args[0] is uint pid && EntityDoubleProps.TryGetValue(pid, out double dv) =>
                    CreateDoubleProp(pid, dv),
                "GetProperty" when args.Length == 1 && args[0] is uint pid && EntityFloatProps.TryGetValue(pid, out float fv) =>
                    CreateFloatProp(pid, fv),
                "GetProperty" when args.Length == 1 && args[0] is uint pid && EntityInt32Props.TryGetValue(pid, out int iv) =>
                    CreateInt32Prop(pid, iv),
                _ => GetDefaultValue(method.ReturnType)
            };
        }

        private static object CreateProxy(Type iface, Func<MethodInfo, object?[], object?> handler)
        {
            MethodInfo create = typeof(DispatchProxy).GetMethod(nameof(DispatchProxy.Create), Type.EmptyTypes)!
                .MakeGenericMethod(iface, typeof(FuncProxy));
            object proxy = create.Invoke(null, null)!;
            ((FuncProxy)proxy).Handler = handler;
            return proxy;
        }

        private static object? GetDefaultValue(Type t) =>
            t == typeof(void) || !t.IsValueType ? null : Activator.CreateInstance(t);
    }

    public class FuncProxy : DispatchProxy
    {
        public Func<MethodInfo, object?[], object?>? Handler { get; set; }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod is null)
                return null;
            return Handler?.Invoke(targetMethod, args ?? Array.Empty<object?>());
        }
    }
}
