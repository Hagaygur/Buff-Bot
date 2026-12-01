using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Threading;
using System.Windows.Forms;
using VoK.Sdk;
using VoK.Sdk.Ddo;
using VoK.Sdk.Plugins;

namespace VoK.BuffBot;

public sealed class BuffBotPlugin : IDdoPlugin
{
    private static readonly Guid Id = new("2b33003c-5e26-40b2-9097-b14c2e7c66ca");

    private Dh4BuffEngine? _engine;
    private BuffOverlayForm? _overlayForm;
    private BuffConfigControl? _configControl;
    private Form? _configHostForm;
    private Image? _toolbarImage;
    private BuffBotPluginUi? _pluginUi;
    private SynchronizationContext? _uiSyncContext;
    private int _uiThreadId;
    private volatile bool _terminated;

    public Guid PluginId => Id;
    public GameId Game => GameId.DDO;
    public string PluginKey => "ddo-buff-bot";
    public string Name => "Buff Bot";
    public string Description => "Prioritized self-buff tracker, calm peripheral HUD, and single-button recast queue";
    public string Author => "Warned";
    public Version Version => typeof(BuffBotPlugin).Assembly.GetName().Version ?? new Version(1, 0, 0, 0);

    public Dh4BuffEngine? Engine => _engine;
    public BuffOverlayForm? OverlayForm => _overlayForm;
    public BuffConfigControl? ConfigControl => _configControl;

    public IPluginUI GetPluginUI()
    {
        if (_pluginUi is not null)
            return _pluginUi;

        _toolbarImage ??= LoadOrCreateToolbarIcon();
        _configHostForm ??= CreateHostForm(_configControl);
        _pluginUi = new BuffBotPluginUi(_toolbarImage, _configHostForm);
        return _pluginUi;
    }

    public void Initialize(IDdoGameDataProvider gameDataProvider, string folder)
    {
        ArgumentNullException.ThrowIfNull(gameDataProvider);
        _terminated = false;
        _uiThreadId = Environment.CurrentManagedThreadId;
        _uiSyncContext = SynchronizationContext.Current;

        _engine = new Dh4BuffEngine(gameDataProvider, folder, startPolling: true);

        _overlayForm = new BuffOverlayForm(
            onCastPrimary: () =>
            {
                if (_engine is null)
                    return;
                if (_engine.GetSettingsSnapshot().SingleButtonCastAll)
                    _engine.StartOrToggleCastAll(categoryFilter: null, respectUnifiedScopeSettings: true);
                else
                    _engine.TryCastNext();
            },
            onSnoozePrimary: () => _engine?.SnoozePrimary(),
            onTogglePreFight: () => _engine?.TogglePreFight(),
            onPositionCommitted: (nx, ny) => _engine?.SaveHudPosition(nx, ny),
            onCancelCastAll: () => _engine?.CancelCastAll("Cancelled from overlay"));

        _configControl = new BuffConfigControl(
            _engine,
            setOverlayDemoMode: demo =>
            {
                if (_overlayForm is not null && !_overlayForm.IsDisposed)
                    _overlayForm.DemoMode = demo;
            },
            setOverlayEditMode: editing =>
            {
                if (_overlayForm is not null && !_overlayForm.IsDisposed)
                    _overlayForm.EditingPosition = editing;
            });

        // Create WinForms HWNDs on the STA UI thread during Initialize so background poll ticks
        // never materialize an HWND on a ThreadPool thread without a message loop.
        if (Thread.CurrentThread.GetApartmentState() == ApartmentState.STA)
        {
            _ = _overlayForm.Handle;
            _ = _configControl.Handle;
            _uiSyncContext ??= SynchronizationContext.Current;
        }

        _engine.SnapshotUpdated += OnSnapshotUpdated;
        _engine.SettingsChanged += OnSettingsChanged;
        _engine.StatusMessageRaised += OnStatusMessageRaised;

        if (_configHostForm is not null && !_configHostForm.IsDisposed)
        {
            _configHostForm.Controls.Clear();
            _configHostForm.Controls.Add(_configControl);
        }

        _engine.PollOnce();
    }

    public string ExecuteCommand(string commandLine, double? monotonicNowOverride = null) =>
        _engine?.ExecuteCommand(commandLine, monotonicNowOverride) ?? "Buff Bot is not initialized.";

    public void Terminate()
    {
        if (_terminated)
            return;
        _terminated = true;

        if (_engine is not null)
        {
            _engine.SnapshotUpdated -= OnSnapshotUpdated;
            _engine.SettingsChanged -= OnSettingsChanged;
            _engine.StatusMessageRaised -= OnStatusMessageRaised;
            _engine.Dispose();
            _engine = null;
        }

        DisposeControlSafely(_overlayForm);
        _overlayForm = null;

        DisposeControlSafely(_configControl);
        _configControl = null;

        DisposeControlSafely(_configHostForm);
        _configHostForm = null;

        if (_toolbarImage is not null)
        {
            try { _toolbarImage.Dispose(); } catch { }
            _toolbarImage = null;
        }

        _pluginUi = null;
    }

    private void OnSnapshotUpdated(BuffHudSnapshot snapshot, Settings settings)
    {
        PostToUi(() =>
        {
            _overlayForm?.ApplySnapshot(snapshot, settings);
            _configControl?.ApplySnapshot(snapshot, settings);
        });
    }

    private void OnSettingsChanged(Settings settings)
    {
        PostToUi(() => _configControl?.ApplySettings(settings));
    }

    private void OnStatusMessageRaised(string message)
    {
        PostToUi(() => _configControl?.ShowStatusMessage(message));
    }

    private void PostToUi(Action action)
    {
        if (_terminated)
            return;

        if (Environment.CurrentManagedThreadId == _uiThreadId)
        {
            action();
            return;
        }

        SynchronizationContext? sync = _uiSyncContext;
        if (sync is not null)
        {
            try
            {
                sync.Post(_ =>
                {
                    if (!_terminated)
                        action();
                }, null);
            }
            catch
            {
                // Ignore teardown race.
            }
            return;
        }

        Control? marshaller = (_overlayForm is { IsDisposed: false, IsHandleCreated: true })
            ? _overlayForm
            : (_configControl is { IsDisposed: false, IsHandleCreated: true } ? _configControl : null);
        if (marshaller is not null)
        {
            try
            {
                marshaller.BeginInvoke(new Action(() =>
                {
                    if (!_terminated)
                        action();
                }));
            }
            catch (ObjectDisposedException)
            {
            }
            catch (InvalidOperationException)
            {
            }
        }
    }

    private static Form CreateHostForm(Control? content)
    {
        var form = new Form
        {
            Text = "Buff Bot",
            Size = new Size(640, 520),
            MinimumSize = new Size(560, 440),
            BackColor = Color.FromArgb(UiThemePalette.EberronGold.SurfaceBaseArgb),
            ForeColor = Color.FromArgb(UiThemePalette.EberronGold.TextPrimaryArgb)
        };

        if (content is not null)
            form.Controls.Add(content);

        return form;
    }

    private static Image LoadOrCreateToolbarIcon()
    {
        try
        {
            string? dir = Path.GetDirectoryName(typeof(BuffBotPlugin).Assembly.Location);
            if (!string.IsNullOrEmpty(dir))
            {
                string iconPath = Path.Combine(dir, "Icon.png");
                if (File.Exists(iconPath))
                {
                    using var stream = File.OpenRead(iconPath);
                    using var loaded = Image.FromStream(stream);
                    return new Bitmap(loaded);
                }
            }
        }
        catch
        {
            // Fall through to generated toolbar glyph.
        }

        var bmp = new Bitmap(36, 36);
        using (Graphics g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.FromArgb(UiThemePalette.EberronGold.SurfaceBaseArgb));
            using var ringPen = new Pen(Color.FromArgb(UiThemePalette.EberronGold.PrimaryArgb), 2.5f);
            g.DrawEllipse(ringPen, 4, 4, 28, 28);
            using var font = new Font("Segoe UI", 13f, FontStyle.Bold, GraphicsUnit.Pixel);
            using var brush = new SolidBrush(Color.FromArgb(UiThemePalette.EberronGold.PrimaryArgb));
            using var fmt = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            g.DrawString("BB", font, brush, new RectangleF(0, 0, 36, 36), fmt);
        }
        return bmp;
    }

    private void DisposeControlSafely(Control? control)
    {
        if (control is null || control.IsDisposed)
            return;

        try
        {
            if (control.IsHandleCreated && control.InvokeRequired)
            {
                // Never block Terminate() with synchronous control.Invoke onto a non-UI thread.
                SynchronizationContext? sync = _uiSyncContext;
                if (sync is not null && Environment.CurrentManagedThreadId != _uiThreadId)
                {
                    sync.Post(_ =>
                    {
                        try
                        {
                            if (!control.IsDisposed)
                                control.Dispose();
                        }
                        catch
                        {
                        }
                    }, null);
                }
                else
                {
                    control.BeginInvoke(new Action(() =>
                    {
                        try
                        {
                            if (!control.IsDisposed)
                                control.Dispose();
                        }
                        catch
                        {
                        }
                    }));
                }
            }
            else
            {
                control.Dispose();
            }
        }
        catch
        {
            // Ignore teardown race during host shutdown.
        }
    }

    private sealed class BuffBotPluginUi : IPluginUI
    {
        public BuffBotPluginUi(Image toolbarImage, Form form)
        {
            ToolbarImage = toolbarImage;
            UserInterfaceForm = form;
        }

        public float? FocusedOpacity => 1.0f;
        public bool EnabledInCharacterSelection => true;
        public Image ToolbarImage { get; }
        public object UserInterfaceForm { get; }
        public Tuple<int, int> MinSize => Tuple.Create(560, 440);
    }
}
