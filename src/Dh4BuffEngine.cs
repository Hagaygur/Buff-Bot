using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using VoK.Sdk;
using VoK.Sdk.Common;
using VoK.Sdk.Ddo;
using VoK.Sdk.Ddo.Enums;
using VoK.Sdk.Events;
using VoK.Sdk.Properties;

namespace VoK.BuffBot;

public sealed record CastDispatchOutcome(
    bool Dispatched,
    string? BuffId,
    string? BuffName,
    string Message);

public sealed class Dh4BuffEngine : IDisposable
{
    private const uint PropName = 0x0000011Cu;
    private const uint PropEffectName = 0x1000048Du;
    private const uint PropEffectDuration = 0x10000907u;
    private const uint PropEffectCategory = 0x10000917u;
    private const uint PropEffectSource = 0x1000091Bu;
    private const uint PropEffectIsHarmful = 0x10000A49u;
    private const uint PropEffectSpellDid = 0x10000DB3u;
    private const uint PropLifeState = 0x10000E0Cu;
    private const uint PropSoulStone = 0x10001868u;
    private const uint PropCooldownTimer1 = 0x10001DCAu;
    private const uint PropCooldownTimer2 = 0x10001DC6u;
    private const uint PropCooldownTimer3 = 0x10001DC7u;
    private const uint PropCooldownDuration1 = 0x10001DCBu;
    private const uint PropCooldownDuration2 = 0x10001DCCu;
    private const uint PropCooldownDuration3 = 0x10001DCDu;
    private const uint PropEffectIsGuildBuff = 0x1000B046u;

    private const int PollIntervalMs = 200;
    private const int SaveDebounceMs = 250;
    private const int MaxWeenieCacheEntries = 512;
    private const double EffectLearningWindowSeconds = 3.0;
    private const double LogRateLimitSeconds = 10.0;
    private const long MaxLogFileBytes = 512 * 1024;

    private readonly IDdoGameDataProvider _data;
    private readonly string _folder;
    private readonly SettingsStore _store;
    private readonly BuffQueueEngine _queueEngine = new();
    private readonly BuffCooldownTracker _cooldowns = new();
    private readonly HotkeyMatcher _hotkeyMatcher = new();
    private readonly Stopwatch _clock = Stopwatch.StartNew();

    private readonly object _stateLock = new();
    private readonly object _diskLock = new();
    private readonly object _logLock = new();

    private readonly Dictionary<uint, CachedWeenieInfo> _weenieCache = new();
    private readonly Dictionary<int, DurationOverride> _durationOverrides = new();
    private readonly Dictionary<string, PendingLearnEntry> _pendingLearns = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, double> _lastLogByKey = new(StringComparer.OrdinalIgnoreCase);

    private Settings _settings;
    private string? _characterKey;
    private ulong? _activeProfileCharacterId;
    private ulong? _lastCharacterId;
    private string _lastServerName = "";
    private string _lastCharacterName = "";
    private ActiveBuffObservation[] _lastActiveEffects = Array.Empty<ActiveBuffObservation>();
    private BuffHudSnapshot _lastSnapshot;
    private IHotbarSlot[] _cachedHotbar = Array.Empty<IHotbarSlot>();
    private double _lastHotbarRefreshMono = double.NegativeInfinity;

    private readonly System.Threading.Timer _pollTimer;
    private readonly System.Threading.Timer _saveTimer;
    private int _pollInProgress;
    private volatile bool _savePending;
    private volatile bool _disposed;

    public event Action<BuffHudSnapshot, Settings>? SnapshotUpdated;
    public event Action<Settings>? SettingsChanged;
    public event Action<string>? StatusMessageRaised;

    public Dh4BuffEngine(IDdoGameDataProvider gameDataProvider, string folder, bool startPolling = true)
    {
        _data = gameDataProvider ?? throw new ArgumentNullException(nameof(gameDataProvider));
        _folder = string.IsNullOrWhiteSpace(folder)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Dungeon Helper", "plugins", "BuffBot")
            : folder;
        Directory.CreateDirectory(_folder);

        _store = new SettingsStore(_folder, msg => LogWarning("settings-store", msg));
        lock (_diskLock)
        {
            _settings = _store.Load();
        }

        _lastSnapshot = _queueEngine.Evaluate(
            _settings.Buffs,
            Array.Empty<ActiveBuffObservation>(),
            _settings,
            _cooldowns,
            inTown: false,
            isDead: false,
            monotonicNow: GetMonotonicNow());

        SubscribeSdkEvents();

        _saveTimer = new System.Threading.Timer(OnSaveTimerElapsed, null, Timeout.Infinite, Timeout.Infinite);
        _pollTimer = new System.Threading.Timer(
            OnPollTimerElapsed,
            null,
            startPolling ? 100 : Timeout.Infinite,
            startPolling ? PollIntervalMs : Timeout.Infinite);
    }

    public Settings GetSettingsSnapshot()
    {
        lock (_stateLock)
        {
            return _settings.Copy();
        }
    }

    public BuffHudSnapshot GetLastSnapshot()
    {
        lock (_stateLock)
        {
            return _lastSnapshot;
        }
    }

    public ActiveBuffObservation[] GetLastActiveEffects()
    {
        lock (_stateLock)
        {
            return _lastActiveEffects.Length == 0
                ? Array.Empty<ActiveBuffObservation>()
                : (ActiveBuffObservation[])_lastActiveEffects.Clone();
        }
    }

    public double GetMonotonicNow() => _clock.Elapsed.TotalSeconds;

    public void UpdateSettings(Action<Settings> mutator, bool saveImmediately = false)
    {
        ArgumentNullException.ThrowIfNull(mutator);
        Settings updatedCopy;
        lock (_stateLock)
        {
            if (_disposed)
                return;

            var working = _settings.Copy();
            mutator(working);
            working.Validate();
            _settings = working;
            updatedCopy = working.Copy();
            _savePending = true;
        }

        if (saveImmediately)
            FlushPendingSave();
        else
            ScheduleDebouncedSave();

        SettingsChanged?.Invoke(updatedCopy);
        PollOnce();
    }

    public void SaveHudPosition(double normalizedX, double normalizedY)
    {
        UpdateSettings(s =>
        {
            s.HudX = Math.Clamp(normalizedX, 0.0, 1.0);
            s.HudY = Math.Clamp(normalizedY, 0.0, 1.0);
        });
    }

    public BuffHudSnapshot PollOnce(double? monotonicNowOverride = null)
    {
        if (_disposed)
            return GetLastSnapshot();

        double now = monotonicNowOverride ?? GetMonotonicNow();
        try
        {
            CheckCharacterIdentity();

            bool inTown = SafeReadInTown();
            IEntity? character = SafeGetCurrentCharacter();
            bool isDead = EvaluateIsDead(character);
            int? currentSelfSp = character?.SpellPoints_Current;
            double serverTs = SafeGetServerTimestamp();

            var activeEffects = ReadActiveEffects(now, serverTs);
            var actionMeta = ResolveActionMetadata(now);
            var timerExpiries = ReadServerCooldownExpiries(character, actionMeta);

            BuffHudSnapshot snapshot;
            Settings settingsCopy;
            bool settingsMutatedByLearn = false;

            lock (_stateLock)
            {
                if (_disposed)
                    return _lastSnapshot;

                if (serverTs > 0.0 || timerExpiries is not null)
                {
                    _cooldowns.UpdateServerSnapshot(
                        serverTs,
                        timerExpiries,
                        chargeObservations: null,
                        hydrationSucceeded: character is not null,
                        now: now);
                }

                if (_settings.AutoLearnEffectDids && _pendingLearns.Count > 0)
                {
                    settingsMutatedByLearn = TryProcessPendingLearnsLocked(activeEffects, now);
                }

                snapshot = _queueEngine.Evaluate(
                    _settings.Buffs,
                    activeEffects,
                    _settings,
                    _cooldowns,
                    inTown,
                    isDead,
                    now,
                    actionMeta,
                    currentSelfSp);

                _lastActiveEffects = activeEffects;
                _lastSnapshot = snapshot;
                settingsCopy = _settings.Copy();
            }

            if (settingsMutatedByLearn)
            {
                ScheduleDebouncedSave();
                SettingsChanged?.Invoke(settingsCopy);
            }

            SnapshotUpdated?.Invoke(snapshot, settingsCopy);
            return snapshot;
        }
        catch (Exception ex)
        {
            LogError("poll-once", $"PollOnce failed: {ex.GetType().Name}: {ex.Message}");
            return GetLastSnapshot();
        }
    }

    public CastDispatchOutcome TryCastNext(BuffCategory? categoryFilter = null, double? monotonicNowOverride = null)
    {
        if (_disposed)
            return new CastDispatchOutcome(false, null, null, "Plugin disposed");

        double now = monotonicNowOverride ?? GetMonotonicNow();

        // Ensure snapshot is fresh before selecting the #1 castable buff.
        BuffHudSnapshot snapshot = PollOnce(now);

        Settings settingsCopy;
        CastSelectionResult selection;
        ActiveBuffObservation[] baselineEffects;
        lock (_stateLock)
        {
            settingsCopy = _settings.Copy();
            selection = _queueEngine.SelectNextCastable(snapshot, categoryFilter, settingsCopy, now);
            baselineEffects = _lastActiveEffects;
        }

        if (selection.Item is null)
        {
            RaiseStatus(selection.Reason);
            return new CastDispatchOutcome(false, null, null, selection.Reason);
        }

        BuffDefinition def = selection.Item.Status.Definition;
        if (!DispatchCastAction(def, out string dispatchError, out ResolvedBuffActionMeta? meta))
        {
            LogWarning("cast-dispatch", $"Failed to cast '{def.DisplayName}': {dispatchError}");
            RaiseStatus($"Cannot cast {def.DisplayName}: {dispatchError}");
            return new CastDispatchOutcome(false, def.Id, def.DisplayName, dispatchError);
        }

        lock (_stateLock)
        {
            _queueEngine.RecordCastDispatched(
                def.Id,
                now,
                _settings.PendingCastGraceSeconds,
                _cooldowns,
                def,
                meta);

            if (_settings.AutoLearnEffectDids)
            {
                _pendingLearns[def.Id] = new PendingLearnEntry(def.Id, now, baselineEffects);
            }
        }

        // Immediately advance the queue so #1 -> #2 reflects PendingCast grace without waiting for next poll.
        PollOnce(now);

        string okMsg = $"Cast {def.DisplayName} ({def.FormatCastSource()})";
        RaiseStatus(okMsg);
        return new CastDispatchOutcome(true, def.Id, def.DisplayName, okMsg);
    }

    public string SnoozePrimary(double? monotonicNowOverride = null)
    {
        double now = monotonicNowOverride ?? GetMonotonicNow();
        string? snoozedName = null;
        double snoozeSec;

        lock (_stateLock)
        {
            snoozeSec = _settings.SnoozeSeconds;
            var primary = _lastSnapshot.PrimaryItem;
            if (primary is not null)
            {
                snoozedName = primary.Status.Definition.DisplayName;
                _cooldowns.Snooze(primary.Status.Definition.Id, now, snoozeSec);
            }
        }

        if (snoozedName is null)
        {
            const string msg = "No active buff in queue to snooze.";
            RaiseStatus(msg);
            return msg;
        }

        PollOnce(now);
        string result = string.Create(CultureInfo.InvariantCulture, $"Snoozed {snoozedName} for {snoozeSec:0}s.");
        RaiseStatus(result);
        return result;
    }

    public string ArmPreFight(double? monotonicNowOverride = null)
    {
        double now = monotonicNowOverride ?? GetMonotonicNow();
        double window;
        lock (_stateLock)
        {
            window = _settings.PreFightWindowSeconds;
            _queueEngine.ArmPreFight(now, window);
        }

        PollOnce(now);
        string result = string.Create(CultureInfo.InvariantCulture, $"Pre-Fight armed for {window:0}s.");
        RaiseStatus(result);
        return result;
    }

    public string TogglePreFight(double? monotonicNowOverride = null)
    {
        double now = monotonicNowOverride ?? GetMonotonicNow();
        bool armed;
        double window;
        lock (_stateLock)
        {
            window = _settings.PreFightWindowSeconds;
            if (_queueEngine.IsPreFightArmed(now))
            {
                _queueEngine.CancelPreFight();
                armed = false;
            }
            else
            {
                _queueEngine.ArmPreFight(now, window);
                armed = true;
            }
        }

        PollOnce(now);
        string result = armed
            ? string.Create(CultureInfo.InvariantCulture, $"Pre-Fight armed for {window:0}s.")
            : "Pre-Fight disarmed.";
        RaiseStatus(result);
        return result;
    }

    public string ExecuteCommand(string? rawCommand, double? monotonicNowOverride = null)
    {
        if (string.IsNullOrWhiteSpace(rawCommand))
            return FormatHelpText();

        string trimmed = rawCommand.Trim();
        string[] parts = trimmed.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0)
            return FormatHelpText();

        int idx = 0;
        if (parts[0].Equals("/bb", StringComparison.OrdinalIgnoreCase)
            || parts[0].Equals("/buffbot", StringComparison.OrdinalIgnoreCase)
            || parts[0].Equals("bb", StringComparison.OrdinalIgnoreCase)
            || parts[0].Equals("buffbot", StringComparison.OrdinalIgnoreCase))
        {
            idx = 1;
        }

        if (idx >= parts.Length)
            return BuildStatusSummary(monotonicNowOverride);

        string cmd = parts[idx].ToLowerInvariant();
        string arg = idx + 1 < parts.Length ? parts[idx + 1] : "";

        switch (cmd)
        {
            case "status":
                return BuildStatusSummary(monotonicNowOverride);

            case "cast":
                return TryCastNext(null, monotonicNowOverride).Message;

            case "core":
                return TryCastNext(BuffCategory.Essential, monotonicNowOverride).Message;

            case "opt":
            case "optional":
                return TryCastNext(BuffCategory.Optional, monotonicNowOverride).Message;

            case "prep":
            case "prefight":
                if (arg.Equals("off", StringComparison.OrdinalIgnoreCase) || arg.Equals("cancel", StringComparison.OrdinalIgnoreCase))
                {
                    lock (_stateLock) { _queueEngine.CancelPreFight(); }
                    PollOnce(monotonicNowOverride);
                    return "Pre-Fight disarmed.";
                }
                if (arg.Equals("cast", StringComparison.OrdinalIgnoreCase))
                {
                    double now = monotonicNowOverride ?? GetMonotonicNow();
                    lock (_stateLock)
                    {
                        if (!_queueEngine.IsPreFightArmed(now))
                            _queueEngine.ArmPreFight(now, _settings.PreFightWindowSeconds);
                    }
                    return TryCastNext(BuffCategory.PreFight, now).Message;
                }
                return ArmPreFight(monotonicNowOverride);

            case "snooze":
                if (arg.Equals("clear", StringComparison.OrdinalIgnoreCase))
                {
                    lock (_stateLock) { _cooldowns.ClearAllSnoozes(); }
                    PollOnce(monotonicNowOverride);
                    return "Cleared all buff snoozes.";
                }
                return SnoozePrimary(monotonicNowOverride);

            case "town":
                {
                    bool nextTown = false;
                    UpdateSettings(s =>
                    {
                        s.SuppressInTown = arg.Equals("on", StringComparison.OrdinalIgnoreCase)
                            ? true
                            : arg.Equals("off", StringComparison.OrdinalIgnoreCase)
                                ? false
                                : !s.SuppressInTown;
                        nextTown = s.SuppressInTown;
                    });
                    return $"Suppress in town: {(nextTown ? "ON" : "OFF")}.";
                }

            case "hud":
                {
                    string hudArg = arg.ToLowerInvariant();
                    if (hudArg is "pill" or "compact")
                    {
                        UpdateSettings(s =>
                        {
                            s.HudEnabled = true;
                            s.HudStyle = HudDisplayStyle.CompactPill;
                        });
                        return "Micro-HUD set to CompactPill.";
                    }
                    if (hudArg is "strip" or "chips" or "chipstrip")
                    {
                        UpdateSettings(s =>
                        {
                            s.HudEnabled = true;
                            s.HudStyle = HudDisplayStyle.ChipStrip;
                        });
                        return "Micro-HUD set to ChipStrip.";
                    }
                    if (hudArg == "reset")
                    {
                        UpdateSettings(s =>
                        {
                            s.HudX = Settings.DefaultHudX;
                            s.HudY = Settings.DefaultHudY;
                        });
                        return "Micro-HUD position reset.";
                    }

                    bool nextHud = false;
                    UpdateSettings(s =>
                    {
                        s.HudEnabled = hudArg == "on"
                            ? true
                            : hudArg == "off"
                                ? false
                                : !s.HudEnabled;
                        nextHud = s.HudEnabled;
                    });
                    return $"Micro-HUD: {(nextHud ? "ON" : "OFF")}.";
                }

            case "theme":
                {
                    if (string.IsNullOrWhiteSpace(arg))
                    {
                        var cur = GetSettingsSnapshot().Theme;
                        var next = (UiTheme)(((int)cur + 1) % UiThemePalette.All.Length);
                        UpdateSettings(s => s.Theme = next);
                        return $"Theme set to {UiThemePalette.For(next).DisplayName}.";
                    }
                    if (UiThemePalette.TryParse(arg, out var parsedTheme))
                    {
                        UpdateSettings(s => s.Theme = parsedTheme);
                        return $"Theme set to {UiThemePalette.For(parsedTheme).DisplayName}.";
                    }
                    return "Unknown theme. Valid themes: eberron, cannith, feywild.";
                }

            case "help":
            default:
                return FormatHelpText();
        }
    }

    public void FlushPendingSave()
    {
        Settings? toSave = null;
        string? charKey = null;

        lock (_stateLock)
        {
            if (!_savePending)
                return;
            _savePending = false;
            toSave = _settings.Copy();
            charKey = _characterKey;
        }

        if (toSave is null)
            return;

        lock (_diskLock)
        {
            try
            {
                if (!string.IsNullOrEmpty(charKey))
                    _store.SaveForCharacter(charKey, toSave);
                else
                    _store.Save(toSave);
            }
            catch (Exception ex)
            {
                LogError("save-settings", $"Failed saving settings: {ex.GetType().Name}: {ex.Message}");
            }
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;

        try { _pollTimer.Change(Timeout.Infinite, Timeout.Infinite); } catch (ObjectDisposedException) { }
        try { _saveTimer.Change(Timeout.Infinite, Timeout.Infinite); } catch (ObjectDisposedException) { }

        FlushPendingSave();

        try { _pollTimer.Dispose(); } catch (Exception ex) { LogWarning("dispose-poll", ex.Message); }
        try { _saveTimer.Dispose(); } catch (Exception ex) { LogWarning("dispose-save", ex.Message); }
    }

    private void SubscribeSdkEvents()
    {
        IDdoEventProvider? events = null;
        try
        {
            events = _data.EventProvider;
        }
        catch (Exception ex)
        {
            LogError("event-provider", $"Failed accessing EventProvider: {ex.Message}");
            return;
        }

        if (events is null)
            return;

        TryRegister(events.OnEffectExpress, OnEffectExpressAsync, "OnEffectExpress");
        TryRegister(events.OnEffectSuppress, OnEffectSuppressAsync, "OnEffectSuppress");
        TryRegister(events.OnEffectUpdateDuration, OnEffectUpdateDurationAsync, "OnEffectUpdateDuration");
        TryRegister(events.OnLogin, OnLoginAsync, "OnLogin");
        TryRegister(events.OnLogout, OnLogoutAsync, "OnLogout");
        TryRegister(events.KeyDown, OnKeyDownAsync, "KeyDown");
        TryRegister(events.KeyUp, OnKeyUpAsync, "KeyUp");
    }

    private void TryRegister<T>(IEventRegistrar<T>? registrar, Func<T, Task> handler, string name)
    {
        if (registrar is null)
            return;
        try
        {
            registrar.AddHandler(handler);
        }
        catch (Exception ex)
        {
            LogWarning($"reg-{name}", $"Could not subscribe to {name}: {ex.Message}");
        }
    }

    private void TryRegister(IEventRegistrar? registrar, Func<Task> handler, string name)
    {
        if (registrar is null)
            return;
        try
        {
            registrar.AddHandler(handler);
        }
        catch (Exception ex)
        {
            LogWarning($"reg-{name}", $"Could not subscribe to {name}: {ex.Message}");
        }
    }

    private Task OnEffectExpressAsync(IEffectExpress? effect)
    {
        if (_disposed || effect is null)
            return Task.CompletedTask;

        if (effect.EffectId is int id)
        {
            lock (_stateLock)
            {
                _durationOverrides.Remove(id);
            }
        }

        PollOnce();
        return Task.CompletedTask;
    }

    private Task OnEffectSuppressAsync(int effectId)
    {
        if (_disposed)
            return Task.CompletedTask;

        lock (_stateLock)
        {
            _durationOverrides.Remove(effectId);
        }

        PollOnce();
        return Task.CompletedTask;
    }

    private Task OnEffectUpdateDurationAsync(IEffectUpdateDuration? update)
    {
        if (_disposed || update is null)
            return Task.CompletedTask;

        double now = GetMonotonicNow();
        lock (_stateLock)
        {
            _durationOverrides[update.EffectId] = new DurationOverride(
                Math.Max(0.0, update.RemainingSeconds),
                update.OriginalDuration > 0f ? update.OriginalDuration : null,
                update.IsPaused,
                now);
        }

        return Task.CompletedTask;
    }

    private Task OnLoginAsync(ulong characterId)
    {
        if (_disposed)
            return Task.CompletedTask;

        lock (_stateLock)
        {
            _lastHotbarRefreshMono = double.NegativeInfinity;
        }

        PollOnce();
        return Task.CompletedTask;
    }

    private Task OnLogoutAsync()
    {
        if (_disposed)
            return Task.CompletedTask;

        FlushPendingSave();

        Settings sharedSettings;
        lock (_diskLock)
        {
            sharedSettings = _store.Load();
        }

        lock (_stateLock)
        {
            _characterKey = null;
            _activeProfileCharacterId = null;
            _lastCharacterId = null;
            _lastServerName = "";
            _lastCharacterName = "";
            _settings = sharedSettings;
            _queueEngine.Reset();
            _cooldowns.Reset();
            _hotkeyMatcher.Reset();
            _durationOverrides.Clear();
            _pendingLearns.Clear();
            _cachedHotbar = Array.Empty<IHotbarSlot>();
            _lastHotbarRefreshMono = double.NegativeInfinity;
            _lastActiveEffects = Array.Empty<ActiveBuffObservation>();
        }

        SettingsChanged?.Invoke(sharedSettings.Copy());
        PollOnce();
        return Task.CompletedTask;
    }

    private Task OnKeyDownAsync(HotKeyEventArgs? args)
    {
        if (_disposed || args is null || args.Win || args.KeyUp)
            return Task.CompletedTask;

        int vk = args.Key;
        if (vk <= 0 || vk > 0xFE || HotkeyMatcher.IsModifierKey(vk))
            return Task.CompletedTask;

        double now = GetMonotonicNow();
        bool firstPress;
        Settings snapshotSettings;

        lock (_stateLock)
        {
            firstPress = _hotkeyMatcher.UpdateSdkKeyState(vk, isDown: true);
            if (!firstPress)
                return Task.CompletedTask;
            snapshotSettings = _settings.Copy();
        }

        if (_hotkeyMatcher.ShouldTrigger(snapshotSettings.TogglePluginHotkey, vk, args.Control, args.Shift, args.Alt, now))
        {
            bool nextEnabled = false;
            UpdateSettings(s =>
            {
                s.PluginEnabled = !s.PluginEnabled;
                nextEnabled = s.PluginEnabled;
            });
            RaiseStatus(nextEnabled ? "Buff Bot enabled." : "Buff Bot paused.");
            return Task.CompletedTask;
        }

        if (!snapshotSettings.PluginEnabled)
            return Task.CompletedTask;

        if (_hotkeyMatcher.ShouldTrigger(snapshotSettings.CastNextUnifiedHotkey, vk, args.Control, args.Shift, args.Alt, now))
        {
            TryCastNext(null, now);
        }
        else if (_hotkeyMatcher.ShouldTrigger(snapshotSettings.CastNextEssentialHotkey, vk, args.Control, args.Shift, args.Alt, now))
        {
            TryCastNext(BuffCategory.Essential, now);
        }
        else if (_hotkeyMatcher.ShouldTrigger(snapshotSettings.CastNextOptionalHotkey, vk, args.Control, args.Shift, args.Alt, now))
        {
            TryCastNext(BuffCategory.Optional, now);
        }
        else if (_hotkeyMatcher.ShouldTrigger(snapshotSettings.CastNextPreFightHotkey, vk, args.Control, args.Shift, args.Alt, now))
        {
            lock (_stateLock)
            {
                if (!_queueEngine.IsPreFightArmed(now))
                    _queueEngine.ArmPreFight(now, _settings.PreFightWindowSeconds);
            }
            TryCastNext(BuffCategory.PreFight, now);
        }
        else if (_hotkeyMatcher.ShouldTrigger(snapshotSettings.SnoozeCurrentHotkey, vk, args.Control, args.Shift, args.Alt, now))
        {
            SnoozePrimary(now);
        }

        return Task.CompletedTask;
    }

    private Task OnKeyUpAsync(HotKeyEventArgs? args)
    {
        if (_disposed || args is null)
            return Task.CompletedTask;

        int vk = args.Key;
        if (vk > 0 && vk <= 0xFE)
        {
            lock (_stateLock)
            {
                _hotkeyMatcher.ReleaseSdkKey(vk);
            }
        }

        return Task.CompletedTask;
    }

    private void OnPollTimerElapsed(object? state)
    {
        if (_disposed)
            return;
        if (Interlocked.CompareExchange(ref _pollInProgress, 1, 0) != 0)
            return;

        try
        {
            PollOnce();
        }
        finally
        {
            Interlocked.Exchange(ref _pollInProgress, 0);
        }
    }

    private void OnSaveTimerElapsed(object? state)
    {
        if (!_disposed)
            FlushPendingSave();
    }

    private void ScheduleDebouncedSave()
    {
        if (_disposed)
            return;
        try
        {
            _saveTimer.Change(SaveDebounceMs, Timeout.Infinite);
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private void CheckCharacterIdentity()
    {
        ulong? charId = null;
        string server = "";
        string charName = "";

        try { charId = _data.GetCurrentCharacterId(); }
        catch (Exception ex) { LogWarning("char-id", $"GetCurrentCharacterId failed: {ex.Message}"); }

        try { server = _data.GetServerName() ?? ""; }
        catch (Exception ex) { LogWarning("server-name", $"GetServerName failed: {ex.Message}"); }

        try { charName = _data.GetCurrentCharacterName() ?? ""; }
        catch (Exception ex) { LogWarning("char-name", $"GetCurrentCharacterName failed: {ex.Message}"); }

        bool hasValidCharId = charId is > 0 and < ulong.MaxValue;
        string? nextKey = hasValidCharId ? SettingsStore.BuildCharacterKey(server, charName) : null;

        ulong? prevCharId;
        string? activeCharKey;
        ulong? activeProfileCharId;
        lock (_stateLock)
        {
            prevCharId = _lastCharacterId;
            activeCharKey = _characterKey;
            activeProfileCharId = _activeProfileCharacterId;
        }

        bool characterChanged = hasValidCharId
            && prevCharId.HasValue
            && prevCharId.Value != charId!.Value;

        bool shouldFallbackToShared =
            (activeCharKey is not null || activeProfileCharId.HasValue)
            && (!hasValidCharId || (characterChanged && nextKey is null));

        bool shouldLoadCharProfile =
            hasValidCharId
            && nextKey is not null
            && (!string.Equals(nextKey, activeCharKey, StringComparison.OrdinalIgnoreCase)
                || (activeProfileCharId.HasValue && activeProfileCharId.Value != charId!.Value));

        if (shouldFallbackToShared)
        {
            // Flush previous character profile before reverting to shared settings.
            FlushPendingSave();

            Settings shared;
            lock (_diskLock)
            {
                shared = _store.Load();
            }

            lock (_stateLock)
            {
                _characterKey = null;
                _activeProfileCharacterId = null;
                _lastCharacterId = hasValidCharId ? charId : null;
                _lastServerName = server;
                _lastCharacterName = charName;
                _settings = shared;
                _queueEngine.Reset();
                _cooldowns.Reset();
                _durationOverrides.Clear();
                _pendingLearns.Clear();
                _cachedHotbar = Array.Empty<IHotbarSlot>();
                _lastHotbarRefreshMono = double.NegativeInfinity;
                _lastActiveEffects = Array.Empty<ActiveBuffObservation>();
            }

            SettingsChanged?.Invoke(shared.Copy());
            return;
        }

        if (shouldLoadCharProfile && nextKey is not null)
        {
            // Flush previous character profile before loading the new one.
            FlushPendingSave();

            Settings loaded;
            lock (_diskLock)
            {
                loaded = _store.LoadForCharacter(nextKey);
            }

            lock (_stateLock)
            {
                _characterKey = nextKey;
                _activeProfileCharacterId = charId;
                _lastCharacterId = charId;
                _lastServerName = server;
                _lastCharacterName = charName;
                _settings = loaded;
                _queueEngine.Reset();
                _cooldowns.Reset();
                _durationOverrides.Clear();
                _pendingLearns.Clear();
                _cachedHotbar = Array.Empty<IHotbarSlot>();
                _lastHotbarRefreshMono = double.NegativeInfinity;
                _lastActiveEffects = Array.Empty<ActiveBuffObservation>();
            }

            SettingsChanged?.Invoke(loaded.Copy());
            return;
        }

        lock (_stateLock)
        {
            _lastCharacterId = hasValidCharId ? charId : null;
            _lastServerName = server;
            _lastCharacterName = charName;
            if (characterChanged)
            {
                _queueEngine.Reset();
                _cooldowns.Reset();
                _durationOverrides.Clear();
                _pendingLearns.Clear();
                _cachedHotbar = Array.Empty<IHotbarSlot>();
                _lastHotbarRefreshMono = double.NegativeInfinity;
                _lastActiveEffects = Array.Empty<ActiveBuffObservation>();
            }
        }
    }

    private bool SafeReadInTown()
    {
        try
        {
            return _data.InTown() == true;
        }
        catch (Exception ex)
        {
            LogWarning("in-town", $"InTown failed: {ex.Message}");
            return false;
        }
    }

    private IEntity? SafeGetCurrentCharacter()
    {
        try
        {
            return _data.GetCurrentCharacter();
        }
        catch (Exception ex)
        {
            LogWarning("current-char", $"GetCurrentCharacter failed: {ex.Message}");
            return null;
        }
    }

    private bool EvaluateIsDead(IEntity? character)
    {
        if (character is null)
            return false;

        try
        {
            if (character.LifeState is LifeState ls && ls is LifeState.Dead or LifeState.Incapacitated)
                return true;

            if (character.HitPoints_Current is int hp && hp <= 0)
                return true;

            IProperty? lifeProp = character.GetProperty(PropLifeState)
                ?? character.PropertyCollection?.GetProperty(PropLifeState)
                ?? character.InstanceProperties?.GetProperty(PropLifeState);
            if (lifeProp is not null)
            {
                uint rawLife = lifeProp.RawUInt32;
                if (rawLife == (uint)LifeState.Dead || rawLife == (uint)LifeState.Incapacitated)
                    return true;
            }

            IProperty? soulProp = character.GetProperty(PropSoulStone)
                ?? character.PropertyCollection?.GetProperty(PropSoulStone)
                ?? character.InstanceProperties?.GetProperty(PropSoulStone);
            if (soulProp is not null && TryReadPositiveUInt(soulProp))
                return true;
        }
        catch (Exception ex)
        {
            LogWarning("is-dead", $"Death check failed: {ex.Message}");
        }

        return false;
    }

    private static bool TryReadPositiveUInt(IProperty prop)
    {
        if (prop.RawUInt32 > 0)
            return true;
        if (prop is IUInt32Property u32 && u32.UInt32Value is > 0)
            return true;
        if (prop is IInt32Property i32 && i32.Int32Value is > 0)
            return true;
        if (prop is IUInt64Property u64 && u64.UInt64Value is > 0)
            return true;
        if (prop.Value is bool b && b)
            return true;
        return false;
    }

    private double SafeGetServerTimestamp()
    {
        try
        {
            double ts = _data.GetServerTimestamp();
            return double.IsFinite(ts) && ts > 0.0 ? ts : 0.0;
        }
        catch (Exception ex)
        {
            LogWarning("server-ts", $"GetServerTimestamp failed: {ex.Message}");
            return 0.0;
        }
    }

    private static Dictionary<uint, double>? ReadServerCooldownExpiries(
        IEntity? character,
        Dictionary<string, ResolvedBuffActionMeta>? actionMeta)
    {
        if (character is null || actionMeta is null || actionMeta.Count == 0)
            return null;

        Dictionary<uint, double>? result = null;
        foreach (var meta in actionMeta.Values)
        {
            if (meta?.CooldownTimerPropIds is not { Length: > 0 } timerIds)
                continue;

            for (int i = 0; i < timerIds.Length; i++)
            {
                uint tid = timerIds[i];
                if (tid == 0)
                    continue;
                result ??= new Dictionary<uint, double>();
                if (result.ContainsKey(tid))
                    continue;

                double? expiry = TryReadEntityDoubleProperty(character, tid);
                result[tid] = expiry.HasValue && double.IsFinite(expiry.Value) && expiry.Value > 0.0
                    ? expiry.Value
                    : 0.0;
            }
        }

        return result;
    }

    private static double? TryReadEntityDoubleProperty(IEntity character, uint propId)
    {
        try
        {
            IProperty? prop = character.GetProperty(propId)
                ?? character.PropertyCollection?.GetProperty(propId)
                ?? character.InstanceProperties?.GetProperty(propId);
            if (prop is IDoubleProperty dp && dp.DoubleValue.HasValue && double.IsFinite(dp.DoubleValue.Value))
                return dp.DoubleValue.Value;
            if (prop is IFloatProperty fp && fp.FloatValue.HasValue && float.IsFinite(fp.FloatValue.Value))
                return fp.FloatValue.Value;
            if (prop?.Value is double dv && double.IsFinite(dv))
                return dv;
            if (prop?.Value is float fv && float.IsFinite(fv))
                return fv;

            double? instD = character.InstanceProperties?.GetDoublePropertyValue(propId)
                ?? character.PropertyCollection?.GetDoublePropertyValue(propId);
            if (instD.HasValue && double.IsFinite(instD.Value))
                return instD.Value;
            return null;
        }
        catch
        {
            return null;
        }
    }

    private ActiveBuffObservation[] ReadActiveEffects(double now, double serverTs)
    {
        IReadOnlyDictionary<int, IActiveEffect>? rawEffects;
        try
        {
            rawEffects = _data.GetActiveEffects();
        }
        catch (Exception ex)
        {
            LogWarning("active-effects", $"GetActiveEffects failed: {ex.Message}");
            return Array.Empty<ActiveBuffObservation>();
        }

        if (rawEffects is null || rawEffects.Count == 0)
            return Array.Empty<ActiveBuffObservation>();

        DateTime utcNow = DateTime.UtcNow;
        var list = new List<ActiveBuffObservation>(rawEffects.Count);

        foreach (var kv in rawEffects)
        {
            IActiveEffect? eff = kv.Value;
            if (eff is null)
                continue;

            int effectId = eff.EffectId != 0 ? eff.EffectId : kv.Key;
            int effectDid = eff.EffectDid;

            CachedWeenieInfo? weenieInfo = effectDid > 0 ? GetWeenieInfoCached((uint)effectDid) : null;

            string name = ExtractEffectName(eff, weenieInfo);
            bool isHarmful = ExtractIsHarmful(eff, weenieInfo);
            uint spellDid = ExtractUIntProp(eff.Properties, PropEffectSpellDid) ?? weenieInfo?.SpellDid ?? 0u;
            uint sourceDid = ExtractUIntProp(eff.Properties, PropEffectSource) ?? weenieInfo?.SourceDid ?? 0u;
            bool isGuild = IsGuildOrShipBuff(eff, name, weenieInfo);

            double? durationSec = eff.Duration is float d && float.IsFinite(d) && d > 0f
                ? (double)d
                : weenieInfo?.DurationSeconds;
            bool isPaused = eff.IsPaused;
            double? remainingSec = ComputeRemainingSeconds(eff, durationSec, serverTs, utcNow, now, effectId, ref isPaused);
            bool isPermanent = !remainingSec.HasValue && (!durationSec.HasValue || durationSec.Value <= 0.0);

            list.Add(new ActiveBuffObservation(
                effectId,
                effectDid,
                name,
                remainingSec,
                durationSec,
                isPermanent,
                isPaused,
                isHarmful,
                isGuild,
                eff.AblativeReduction,
                spellDid,
                sourceDid));
        }

        return list.ToArray();
    }

    private double? ComputeRemainingSeconds(
        IActiveEffect eff,
        double? durationSec,
        double serverTs,
        DateTime utcNow,
        double monoNow,
        int effectId,
        ref bool isPaused)
    {
        DurationOverride? ov = null;
        lock (_stateLock)
        {
            if (_durationOverrides.TryGetValue(effectId, out var existing))
                ov = existing;
        }

        if (ov is not null)
        {
            isPaused = ov.IsPaused;
            if (ov.IsPaused)
                return ov.RemainingAtSample;
            double elapsed = Math.Max(0.0, monoNow - ov.SampledAtMono);
            return Math.Max(0.0, ov.RemainingAtSample - elapsed);
        }

        try
        {
            DateTime? exp = eff.CalculateExpiration();
            if (exp.HasValue)
            {
                DateTime targetUtc = exp.Value.Kind == DateTimeKind.Local
                    ? exp.Value.ToUniversalTime()
                    : exp.Value;
                double delta = (targetUtc - utcNow).TotalSeconds;
                if (double.IsFinite(delta))
                    return Math.Max(0.0, delta);
            }
        }
        catch (Exception ex)
        {
            LogWarning("calc-exp", $"CalculateExpiration failed: {ex.Message}");
        }

        if (durationSec is double dur && dur > 0.0)
        {
            if (eff.ApplicationTimestamp is double appTs && double.IsFinite(appTs) && serverTs > 0.0 && serverTs >= appTs)
            {
                double elapsed = serverTs - appTs;
                return Math.Max(0.0, dur - elapsed);
            }

            return dur;
        }

        return null;
    }

    private CachedWeenieInfo? GetWeenieInfoCached(uint weenieDid)
    {
        if (weenieDid == 0)
            return null;

        lock (_stateLock)
        {
            if (_weenieCache.TryGetValue(weenieDid, out var cached))
                return cached;
        }

        IPropertyCollection? props = null;
        try
        {
            props = _data.GetWeenieProperties(weenieDid);
        }
        catch (Exception ex)
        {
            LogWarning("weenie-props", $"GetWeenieProperties(0x{weenieDid:X8}) failed: {ex.Message}");
            return null;
        }

        if (props is null)
            return null;

        string name = ReadCollectionName(props, weenieDid);
        bool isHarmful = ReadBoolProperty(props, PropEffectIsHarmful);
        bool isGuildBuff = ReadBoolProperty(props, PropEffectIsGuildBuff);
        uint spellDid = props.GetUInt32PropertyValue(PropEffectSpellDid) ?? 0u;
        uint sourceDid = props.GetUInt32PropertyValue(PropEffectSource) ?? 0u;
        float? durF = props.GetFloatPropertyValue(PropEffectDuration);
        double? durSec = durF is float df && float.IsFinite(df) && df > 0f ? (double)df : null;

        var timers = new List<uint>(3);
        uint? t1 = ReadPropertyIdRef(props, PropCooldownTimer1);
        uint? t2 = ReadPropertyIdRef(props, PropCooldownTimer2);
        uint? t3 = ReadPropertyIdRef(props, PropCooldownTimer3);
        if (t1 is > 0) timers.Add(t1.Value);
        if (t2 is > 0 && !timers.Contains(t2.Value)) timers.Add(t2.Value);
        if (t3 is > 0 && !timers.Contains(t3.Value)) timers.Add(t3.Value);

        double knownCd = 0.0;
        knownCd = Math.Max(knownCd, ReadCooldownDurationProperty(props, PropCooldownDuration1));
        knownCd = Math.Max(knownCd, ReadCooldownDurationProperty(props, PropCooldownDuration2));
        knownCd = Math.Max(knownCd, ReadCooldownDurationProperty(props, PropCooldownDuration3));

        var info = new CachedWeenieInfo(
            name,
            isHarmful,
            isGuildBuff,
            spellDid,
            sourceDid,
            durSec,
            timers.Count > 0 ? timers.ToArray() : null,
            knownCd);

        lock (_stateLock)
        {
            if (_weenieCache.Count >= MaxWeenieCacheEntries)
                _weenieCache.Clear();
            _weenieCache[weenieDid] = info;
        }

        return info;
    }

    private string ReadCollectionName(IPropertyCollection props, uint weenieDid)
    {
        try
        {
            IStringInfoProperty? effNameInfo = props.GetStringInfoProperty(PropEffectName);
            string? resolved = ResolveStringInfo(effNameInfo, weenieDid, props);
            if (!string.IsNullOrWhiteSpace(resolved))
                return resolved.Trim();

            IStringProperty? effNameStr = props.GetStringProperty(PropEffectName);
            if (!string.IsNullOrWhiteSpace(effNameStr?.StringValue))
                return effNameStr.StringValue.Trim();

            IStringInfoProperty? nameInfo = props.GetStringInfoProperty(PropName);
            resolved = ResolveStringInfo(nameInfo, weenieDid, props);
            if (!string.IsNullOrWhiteSpace(resolved))
                return resolved.Trim();

            IStringProperty? nameStr = props.GetStringProperty(PropName);
            if (!string.IsNullOrWhiteSpace(nameStr?.StringValue))
                return nameStr.StringValue.Trim();

            if (!string.IsNullOrWhiteSpace(props.Name))
                return props.Name.Trim();
        }
        catch (Exception ex)
        {
            LogWarning("read-name", $"Failed reading name for 0x{weenieDid:X8}: {ex.Message}");
        }

        return "";
    }

    private string? ResolveStringInfo(IStringInfoProperty? prop, uint weenieDid, IPropertyCollection props)
    {
        if (prop is null)
            return null;
        if (!string.IsNullOrWhiteSpace(prop.Text))
            return prop.Text;

        IPropertyMaster? pm = _data.PropertyMaster;
        if (pm is not null)
        {
            try
            {
                string? text = prop.GetText(pm, weenieDid, props);
                if (!string.IsNullOrWhiteSpace(text))
                    return text;
            }
            catch (Exception ex)
            {
                LogWarning("str-info", $"GetText failed: {ex.Message}");
            }
        }

        return null;
    }

    private static string ExtractEffectName(IActiveEffect eff, CachedWeenieInfo? weenie)
    {
        if (eff.Properties is { Count: > 0 } props)
        {
            for (int i = 0; i < props.Count; i++)
            {
                var p = props[i];
                if (p is null) continue;
                if (p.PropertyId == PropEffectName || p.PropertyId == PropName)
                {
                    if (p is IStringProperty sp && !string.IsNullOrWhiteSpace(sp.StringValue))
                        return sp.StringValue.Trim();
                    if (p is IStringInfoProperty sip && !string.IsNullOrWhiteSpace(sip.Text))
                        return sip.Text.Trim();
                    if (p.Value is string s && !string.IsNullOrWhiteSpace(s))
                        return s.Trim();
                }
            }
        }

        if (!string.IsNullOrWhiteSpace(weenie?.Name))
            return weenie.Name;

        return eff.EffectDid > 0
            ? string.Create(CultureInfo.InvariantCulture, $"Effect 0x{eff.EffectDid:X8}")
            : string.Create(CultureInfo.InvariantCulture, $"Effect #{eff.EffectId}");
    }

    private static bool ExtractIsHarmful(IActiveEffect eff, CachedWeenieInfo? weenie)
    {
        if (eff.Properties is { Count: > 0 } props)
        {
            for (int i = 0; i < props.Count; i++)
            {
                var p = props[i];
                if (p is not null && p.PropertyId == PropEffectIsHarmful)
                    return TryReadPositiveUInt(p);
            }
        }

        return weenie?.IsHarmful ?? false;
    }

    private static uint? ExtractUIntProp(List<IProperty>? props, uint propId)
    {
        if (props is null || props.Count == 0)
            return null;
        for (int i = 0; i < props.Count; i++)
        {
            var p = props[i];
            if (p is null || p.PropertyId != propId)
                continue;
            if (p is IUInt32Property u32 && u32.UInt32Value.HasValue)
                return u32.UInt32Value.Value;
            if (p is IInt32Property i32 && i32.Int32Value is > 0)
                return (uint)i32.Int32Value.Value;
            if (p.RawUInt32 > 0)
                return p.RawUInt32;
        }
        return null;
    }

    private static bool ReadBoolProperty(IPropertyCollection props, uint propId)
    {
        try
        {
            IProperty? raw = props.GetProperty(propId);
            if (raw is not null && TryReadPositiveUInt(raw))
                return true;
            if ((props.GetBytePropertyValue(propId) ?? 0) != 0)
                return true;
            if ((props.GetInt32PropertyValue(propId) ?? 0) != 0)
                return true;
            if ((props.GetUInt32PropertyValue(propId) ?? 0) != 0)
                return true;
            return false;
        }
        catch
        {
            return false;
        }
    }

    private static uint? ReadPropertyIdRef(IPropertyCollection props, uint propId)
    {
        try
        {
            // Exact DDO PropertyType = 19 rule: GetPropertyIdProperty(id)?.UInt32Value ?? GetUInt32PropertyValue(id)
            uint? val = props.GetPropertyIdProperty(propId)?.UInt32Value
                ?? props.GetUInt32PropertyValue(propId);
            if (val is > 0)
                return val;

            IProperty? raw = props.GetProperty(propId);
            if (raw is IUInt32Property u32 && u32.UInt32Value is > 0)
                return u32.UInt32Value;
            if (raw is IInt32Property i32 && i32.Int32Value is > 0)
                return unchecked((uint)i32.Int32Value.Value);
            if (raw is not null && raw.RawUInt32 > 0)
                return raw.RawUInt32;
            return null;
        }
        catch
        {
            return null;
        }
    }

    private static double ReadCooldownDurationProperty(IPropertyCollection props, uint propId)
    {
        try
        {
            double? d = props.GetDoublePropertyValue(propId);
            if (d.HasValue && double.IsFinite(d.Value) && d.Value is > 0.0 and <= 3600.0)
                return d.Value;
            float? f = props.GetFloatPropertyValue(propId);
            if (f.HasValue && float.IsFinite(f.Value) && f.Value is > 0f and <= 3600f)
                return f.Value;
            int? i32 = props.GetInt32PropertyValue(propId);
            if (i32.HasValue && i32.Value is > 0 and <= 3600)
                return i32.Value;
            return 0.0;
        }
        catch
        {
            return 0.0;
        }
    }

    private static bool IsGuildOrShipBuff(IActiveEffect eff, string name, CachedWeenieInfo? weenie)
    {
        if (eff.Properties is { Count: > 0 } props)
        {
            for (int i = 0; i < props.Count; i++)
            {
                var p = props[i];
                if (p is not null && p.PropertyId == PropEffectIsGuildBuff && TryReadPositiveUInt(p))
                    return true;
            }
        }

        if (weenie?.IsGuildBuff == true)
            return true;

        if (string.IsNullOrWhiteSpace(name))
            return false;

        return name.Contains("Guild", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Airship", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Ship Buff", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Amenity", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Cargo Hold", StringComparison.OrdinalIgnoreCase);
    }

    private IHotbarSlot[] GetHotbarCached(double now, bool forceRefresh = false)
    {
        lock (_stateLock)
        {
            if (!forceRefresh && (now - _lastHotbarRefreshMono) < 2.0 && _cachedHotbar.Length > 0)
                return _cachedHotbar;
        }

        try
        {
            IHotbarSlot[]? map = _data.GetHotbarMap();
            IHotbarSlot[] normalized = map ?? Array.Empty<IHotbarSlot>();
            lock (_stateLock)
            {
                _cachedHotbar = normalized;
                _lastHotbarRefreshMono = now;
            }
            return normalized;
        }
        catch (Exception ex)
        {
            LogWarning("hotbar-map", $"GetHotbarMap failed: {ex.Message}");
            lock (_stateLock)
            {
                return _cachedHotbar;
            }
        }
    }

    private Dictionary<string, ResolvedBuffActionMeta>? ResolveActionMetadata(double now)
    {
        BuffDefinition[] buffs;
        lock (_stateLock)
        {
            buffs = _settings.Buffs;
        }

        if (buffs.Length == 0)
            return null;

        IHotbarSlot[] hotbar = GetHotbarCached(now);
        var map = new Dictionary<string, ResolvedBuffActionMeta>(buffs.Length, StringComparer.OrdinalIgnoreCase);

        for (int i = 0; i < buffs.Length; i++)
        {
            var def = buffs[i];
            if (def is null || !def.Enabled)
                continue;

            uint resolvedDid = def.ActionDid;
            if (def.IsHotbar && TryFindHotbarSlot(hotbar, def.Hotbar, def.Slot, out var slot) && slot is not null && slot.ReferenceDid > 0)
                resolvedDid = slot.ReferenceDid;

            CachedWeenieInfo? info = resolvedDid > 0 ? GetWeenieInfoCached(resolvedDid) : null;
            if (resolvedDid > 0 || info is not null)
            {
                map[def.Id] = new ResolvedBuffActionMeta(
                    resolvedDid,
                    info?.CooldownTimerPropIds,
                    null,
                    0,
                    info?.KnownCooldownSeconds ?? 0.0);
            }
        }

        return map;
    }

    private bool DispatchCastAction(BuffDefinition def, out string error, out ResolvedBuffActionMeta? meta)
    {
        error = "";
        meta = null;

        if (!def.IsHotbar)
        {
            error = def.IsDirectAction
                ? "Direct ActionDid cast requires a bound Hotbar/Slot in DH 4."
                : "Buff is not bound to a hotbar slot.";
            return false;
        }

        IHotbarSlot[] hotbar = GetHotbarCached(GetMonotonicNow(), forceRefresh: true);
        if (!TryFindHotbarSlot(hotbar, def.Hotbar, def.Slot, out IHotbarSlot? slot) || slot is null)
        {
            error = $"Hotbar {def.Hotbar} Slot {def.Slot} not found.";
            return false;
        }

        uint? inputAction = slot.GetInputAction();
        if (!inputAction.HasValue)
        {
            error = $"Hotbar {def.Hotbar} Slot {def.Slot} has no input action.";
            return false;
        }

        IKeymap? keymap = _data.Keymap;
        if (keymap is null)
        {
            error = "Game keymap is unavailable.";
            return false;
        }

        HotKeyEventArgs? hotkey = ResolveHotkeyForInputAction(keymap, inputAction.Value);
        if (hotkey is null)
        {
            error = $"No keybind mapped for Hotbar {def.Hotbar} Slot {def.Slot}.";
            return false;
        }

        try
        {
            _data.SendKey(hotkey);
        }
        catch (Exception ex)
        {
            error = $"SendKey failed: {ex.Message}";
            return false;
        }

        uint resolvedDid = slot.ReferenceDid > 0 ? slot.ReferenceDid : def.ActionDid;
        CachedWeenieInfo? info = resolvedDid > 0 ? GetWeenieInfoCached(resolvedDid) : null;
        meta = new ResolvedBuffActionMeta(
            resolvedDid,
            info?.CooldownTimerPropIds,
            null,
            0,
            info?.KnownCooldownSeconds ?? 0.0);

        return true;
    }

    private static HotKeyEventArgs? ResolveHotkeyForInputAction(IKeymap keymap, uint inputAction)
    {
        string? enumName = Enum.GetName(typeof(InputActions), inputAction);
        if (!string.IsNullOrEmpty(enumName))
        {
            HotKeyEventArgs? hk = keymap.GetHotkey(enumName);
            if (hk is not null)
                return hk;
        }

        return keymap.GetHotkey(inputAction.ToString(CultureInfo.InvariantCulture));
    }

    private static bool TryFindHotbarSlot(IHotbarSlot[] hotbar, int bar1, int slot1, out IHotbarSlot? matched)
    {
        matched = null;
        if (hotbar is null || hotbar.Length == 0)
            return false;

        // First try exact 1-based match (Bar == bar1 && Slot == slot1).
        for (int i = 0; i < hotbar.Length; i++)
        {
            var s = hotbar[i];
            if (s is not null && s.Bar == (uint)bar1 && s.Slot == (uint)slot1)
            {
                matched = s;
                return true;
            }
        }

        // Fallback to 0-based match (Bar + 1 == bar1 && Slot + 1 == slot1).
        for (int i = 0; i < hotbar.Length; i++)
        {
            var s = hotbar[i];
            if (s is not null && (s.Bar + 1) == (uint)bar1 && (s.Slot + 1) == (uint)slot1)
            {
                matched = s;
                return true;
            }
        }

        return false;
    }

    private bool TryProcessPendingLearnsLocked(ActiveBuffObservation[] currentEffects, double now)
    {
        bool mutated = false;
        List<string>? toRemove = null;

        foreach (var kv in _pendingLearns)
        {
            PendingLearnEntry entry = kv.Value;
            if ((now - entry.CastDispatchedAt) > EffectLearningWindowSeconds)
            {
                (toRemove ??= new List<string>()).Add(kv.Key);
                continue;
            }

            int idx = FindBuffIndexLocked(entry.BuffId);
            if (idx < 0)
            {
                (toRemove ??= new List<string>()).Add(kv.Key);
                continue;
            }

            BuffDefinition def = _settings.Buffs[idx];
            int? learnedDid = BuffEffectMatcher.SelectLearnedEffectDid(
                def,
                entry.PreviousEffects,
                currentEffects,
                entry.CastDispatchedAt,
                now,
                EffectLearningWindowSeconds);

            if (learnedDid is int did && did > 0)
            {
                _settings.Buffs[idx] = def.WithLearnedEffectDid(did);
                _savePending = true;
                mutated = true;
                (toRemove ??= new List<string>()).Add(kv.Key);
            }
        }

        if (toRemove is not null)
        {
            for (int i = 0; i < toRemove.Count; i++)
                _pendingLearns.Remove(toRemove[i]);
        }

        return mutated;
    }

    private int FindBuffIndexLocked(string buffId)
    {
        for (int i = 0; i < _settings.Buffs.Length; i++)
        {
            if (string.Equals(_settings.Buffs[i].Id, buffId, StringComparison.OrdinalIgnoreCase))
                return i;
        }
        return -1;
    }

    private string BuildStatusSummary(double? nowOverride)
    {
        var snap = PollOnce(nowOverride);
        string primary = snap.PrimaryItem is not null
            ? $"Next: {snap.PrimaryItem.Status.Definition.DisplayName} ({snap.PrimaryItem.ReasonText})"
            : "Queue empty";
        return $"{snap.StatusLine} | {primary}";
    }

    private static string FormatHelpText() =>
        "/bb status | cast | core | opt | prep [off|cast] | snooze [clear] | town [on|off] | hud [on|off|pill|strip|reset] | theme [eberron|cannith|feywild] | help";

    private void RaiseStatus(string message) => StatusMessageRaised?.Invoke(message);

    private void LogWarning(string key, string message) => WriteLogRateLimited("WARN", key, message);
    private void LogError(string key, string message) => WriteLogRateLimited("ERR", key, message);

    private void WriteLogRateLimited(string level, string key, string message)
    {
        double now = GetMonotonicNow();
        lock (_logLock)
        {
            if (_lastLogByKey.TryGetValue(key, out double last) && (now - last) < LogRateLimitSeconds)
                return;
            _lastLogByKey[key] = now;

            try
            {
                string logPath = Path.Combine(_folder, "buff-bot.log");
                if (File.Exists(logPath) && new FileInfo(logPath).Length > MaxLogFileBytes)
                {
                    string prevPath = Path.Combine(_folder, "buff-bot.prev.log");
                    File.Move(logPath, prevPath, overwrite: true);
                }

                string line = string.Create(
                    CultureInfo.InvariantCulture,
                    $"[{DateTime.UtcNow:yyyy-MM-dd HH:mm:ss}Z] [{level}] [{key}] {message}{Environment.NewLine}");
                File.AppendAllText(logPath, line, Encoding.UTF8);
            }
            catch
            {
                // Last-resort guard so logging I/O failure never crashes the game host.
            }
        }
    }

    private sealed record CachedWeenieInfo(
        string Name,
        bool IsHarmful,
        bool IsGuildBuff,
        uint SpellDid,
        uint SourceDid,
        double? DurationSeconds,
        uint[]? CooldownTimerPropIds,
        double KnownCooldownSeconds);

    private sealed record DurationOverride(
        double RemainingAtSample,
        double? OriginalDuration,
        bool IsPaused,
        double SampledAtMono);

    private sealed record PendingLearnEntry(
        string BuffId,
        double CastDispatchedAt,
        ActiveBuffObservation[] PreviousEffects);
}
