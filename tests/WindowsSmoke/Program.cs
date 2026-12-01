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
            AssertEqual(new Guid("7b64d8f2-9c31-4e7a-a8b5-1f42c8903d61"), GetProp<Guid>(plugin, "PluginId"), "PluginId");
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
            SetProp(s, "Buffs", buffsArray);
            SetProp(s, "SuppressInTown", true);
            SetProp(s, "SuppressWhileDead", true);
            SetProp(s, "AutoHideWhenAllActive", true);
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

        // 5. 2.2s pending-cast grace advancing #1 -> #2 + auto-learning EffectDid
        RunTest("Manual cast dispatches hotbar key, sets 2.2s PendingCast grace advancing #1->#2, and learns EffectDid", () =>
        {
            host.SentKeys.Clear();
            object cast1 = InvokeMethod(engine, "TryCastNext", null, (double?)100.0)!;
            AssertTrue(GetProp<bool>(cast1, "Dispatched"), "Cast #1 dispatched");
            AssertEqual("Death Ward", GetProp<string>(cast1, "BuffName"), "Cast #1 buff name");
            AssertEqual(1, host.SentKeys.Count, "SendKey count after cast #1");

            object snapAfter1 = InvokeMethod(engine, "PollOnce", (double?)100.2)!;
            AssertEqual("Displacement", GetPrimaryBuffName(snapAfter1), "Queue advanced #1 -> #2 during 2.2s grace");

            object cast2 = InvokeMethod(engine, "TryCastNext", null, (double?)100.3)!;
            AssertTrue(GetProp<bool>(cast2, "Dispatched"), "Cast #2 dispatched");
            AssertEqual("Displacement", GetProp<string>(cast2, "BuffName"), "Cast #2 buff name");
            AssertEqual(2, host.SentKeys.Count, "SendKey count after cast #2");

            // Simulate Death Ward landing within 3.0s -> auto-learns EffectDid 0x55AA1
            host.AddActiveEffect(effectId: 101, effectDid: 0x55AA1, name: "Death Ward", remainingSeconds: 600.0, durationSeconds: 600f);
            InvokeMethod(engine, "PollOnce", (double?)101.0);

            object settingsSnap = InvokeMethod(engine, "GetSettingsSnapshot")!;
            Array savedBuffs = GetProp<Array>(settingsSnap, "Buffs")!;
            object dwDef = savedBuffs.GetValue(0)!;
            int[]? learnedDids = GetProp<int[]>(dwDef, "EffectDids");
            AssertTrue(learnedDids is not null && learnedDids.Contains(0x55AA1), "Auto-learned Death Ward EffectDid 0x55AA1");
        });

        // 6. Pre-Fight arming & disarming
        RunTest("Pre-Fight arming includes PreFight buffs ahead of Optional", () =>
        {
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

        // 9. Suppression (InTown, Dead) and AutoHideWhenAllActive
        RunTest("SuppressInTown, SuppressWhileDead, and AutoHideWhenAllActive hide HUD cleanly", () =>
        {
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
            // Expire Haste so unified hotkey has a target to cast
            host.RemoveActiveEffect(103);
            InvokeMethod(engine, "PollOnce", (double?)130.0);

            int before = host.SentKeys.Count;
            // Win=true must be rejected
            host.FireKeyDown(0x42, ctrl: true, shift: true, alt: false, win: true, keyUp: false);
            AssertEqual(before, host.SentKeys.Count, "Win=true rejected");

            // KeyUp=true on KeyDown must be rejected
            host.FireKeyDown(0x42, ctrl: true, shift: true, alt: false, win: false, keyUp: true);
            AssertEqual(before, host.SentKeys.Count, "KeyUp=true rejected");

            // Valid Ctrl+Shift+B press triggers exactly 1 cast
            host.FireKeyDown(0x42, ctrl: true, shift: true, alt: false, win: false, keyUp: false);
            AssertEqual(before + 1, host.SentKeys.Count, "Valid Ctrl+Shift+B triggered 1 cast");

            // Repeated KeyDown while still held (key repeat) must NOT re-trigger
            host.FireKeyDown(0x42, ctrl: true, shift: true, alt: false, win: false, keyUp: false);
            AssertEqual(before + 1, host.SentKeys.Count, "Held key repeat suppressed");

            host.FireKeyUp(0x42);
        });

        // 11. Bug #7: 0x1000B046 Guild Buff detection & PropertyType=19 server cooldown snapshot
        RunTest("DH 4 detects 0x1000B046 guild buffs and reads PropertyType=19 server cooldown timers", () =>
        {
            const uint shrineEffectDid = 0x7000F5DBu;
            host.WeenieGuildBuffDids.Add(shrineEffectDid);
            host.AddActiveEffect(effectId: 301, effectDid: unchecked((int)shrineEffectDid), name: "Strength Shrine +1", remainingSeconds: 3600.0, durationSeconds: 3600f);

            // Hotbar Bar 1 Slot 3 (Haste) has ReferenceDid = 0x70000003u -> assign PropertyType=19 timer ref 0x10009991u
            const uint hasteTimerPropId = 0x10009991u;
            host.WeenieCooldownTimer1[0x70000003u] = hasteTimerPropId;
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
            true)!;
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
        private readonly List<Func<object?, Task>> _keyDownHandlers = new();
        private readonly List<Func<object?, Task>> _keyUpHandlers = new();

        public object GameDataProvider { get; }
        public List<object> SentKeys { get; } = new();
        public bool InTownFlag { get; set; }
        public int CurrentHp { get; set; } = 500;
        public int CurrentSp { get; set; } = 1200;
        public ulong? CharacterId { get; set; } = 0x1001UL;
        public string ServerName { get; set; } = "Cormyr";
        public string CharacterName { get; set; } = "Arannis";
        public double ServerTimestamp { get; set; } = 1000.0;
        public HashSet<uint> WeenieGuildBuffDids { get; } = new();
        public Dictionary<uint, uint> WeenieCooldownTimer1 { get; } = new();
        public Dictionary<uint, double> EntityDoubleProps { get; } = new();

        public MockDh4Host(Assembly sdkAsm)
        {
            _sdkAsm = sdkAsm;
            _hotKeyArgsType = sdkAsm.GetType("VoK.Sdk.Events.HotKeyEventArgs", throwOnError: true)!;
            _inputActionsType = sdkAsm.GetType("VoK.Sdk.Ddo.Enums.InputActions", throwOnError: true)!;
            _lifeStateType = sdkAsm.GetType("VoK.Sdk.Ddo.Enums.LifeState", throwOnError: true)!;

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
                    "GetCurrentCharacter" => currentChar,
                    "GetActiveEffects" => BuildTypedEffectDictionary(),
                    "GetHotbarMap" => hotbarSlots,
                    "GetServerTimestamp" => ServerTimestamp,
                    "GetWeenieProperties" => BuildWeenieProperties((uint)args[0]!),
                    "SendKey" => RecordSentKey(args[0]!),
                    _ => GetDefaultValue(method.ReturnType)
                });
        }

        public void AddActiveEffect(int effectId, int effectDid, string name, double remainingSeconds, float durationSeconds)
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
        }

        public void RemoveActiveEffect(int effectId) => _activeEffects.Remove(effectId);

        public void FireKeyDown(int vk, bool ctrl, bool shift, bool alt, bool win, bool keyUp)
        {
            MethodInfo fromKeys = _hotKeyArgsType.GetMethod(
                "FromKeys",
                [typeof(int), typeof(bool), typeof(bool), typeof(bool), typeof(bool), typeof(bool), typeof(bool)])!;
            object args = fromKeys.Invoke(null, [vk, ctrl, shift, alt, win, keyUp, !keyUp])!;
            foreach (var h in _keyDownHandlers)
                h(args).GetAwaiter().GetResult();
        }

        public void FireKeyUp(int vk)
        {
            MethodInfo fromKeys = _hotKeyArgsType.GetMethod(
                "FromKeys",
                [typeof(int), typeof(bool), typeof(bool), typeof(bool), typeof(bool), typeof(bool), typeof(bool)])!;
            object args = fromKeys.Invoke(null, [vk, false, false, false, false, true, false])!;
            foreach (var h in _keyUpHandlers)
                h(args).GetAwaiter().GetResult();
        }

        private object? RecordSentKey(object hk)
        {
            SentKeys.Add(hk);
            return null;
        }

        private object BuildTypedEffectDictionary()
        {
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
                    "get_ReferenceDid" => 0x70000000u + slotNum,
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
                MethodInfo fromKeys = _hotKeyArgsType.GetMethod("FromKeys", [typeof(int), typeof(bool), typeof(bool), typeof(bool)])!;
                return fromKeys.Invoke(null, [vk, false, false, false]);
            }
            return GetDefaultValue(method.ReturnType);
        }

        private object? HandleEventProvider(MethodInfo method, object?[] args)
        {
            if (method.Name == "get_KeyDown")
                return CreateEventRegistrar(method.ReturnType, _keyDownHandlers);
            if (method.Name == "get_KeyUp")
                return CreateEventRegistrar(method.ReturnType, _keyUpHandlers);

            if (method.Name.StartsWith("get_", StringComparison.Ordinal) && method.ReturnType.IsInterface)
                return CreateEventRegistrar(method.ReturnType, null);

            return GetDefaultValue(method.ReturnType);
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
            bool isGuild = WeenieGuildBuffDids.Contains(did);
            bool hasTimer = WeenieCooldownTimer1.TryGetValue(did, out uint timerId);
            if (!isGuild && !hasTimer)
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
                        "GetBytePropertyValue" when isGuild && pid == 0x1000B046u => (byte?)1,
                        "GetInt32PropertyValue" when isGuild && pid == 0x1000B046u => (int?)1,
                        _ => GetDefaultValue(m.ReturnType)
                    };
                });
        }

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

        private object? HandleEntity(MethodInfo method, object?[] args)
        {
            return method.Name switch
            {
                "get_HitPoints_Current" => (int?)CurrentHp,
                "get_SpellPoints_Current" => (int?)CurrentSp,
                "get_LifeState" => Activator.CreateInstance(
                    typeof(Nullable<>).MakeGenericType(_lifeStateType),
                    Enum.Parse(_lifeStateType, CurrentHp <= 0 ? "Dead" : "Alive")),
                "GetProperty" when args.Length == 1 && args[0] is uint pid && EntityDoubleProps.TryGetValue(pid, out double dv) =>
                    CreateDoubleProp(pid, dv),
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
