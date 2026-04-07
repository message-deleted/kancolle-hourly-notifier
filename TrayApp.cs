using Microsoft.Win32;

namespace KanColleHourlyNotifier;

/// <summary>
/// ApplicationContext that owns the tray icon, context menu, and all timers.
/// </summary>
public sealed class TrayApp : ApplicationContext, IDisposable
{
    private const string AppName = "KanColleHourlyNotifier";
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";

    private static readonly int[] IdleIntervalOptions = [5, 10, 15, 30, 60, 120]; // minutes; 0 = off
    private static readonly int[] VolumeOptions = [5, 10, 15, 20, 30, 40, 50, 60, 70, 80, 90, 100];

    private readonly List<ToolStripMenuItem> _volumeMenuItems = new();

    private readonly NotifyIcon _trayIcon;
    private readonly AudioPlayer _audioPlayer = new();
    private readonly SettingsManager _settings;
    private readonly Random _random = new();

    private System.Threading.Timer? _hourlyTimer;
    private System.Threading.Timer? _idleTimer;

    private readonly List<ToolStripMenuItem> _shipMenuItems = new();
    private readonly List<ToolStripMenuItem> _idleIntervalItems = new();
    private ToolStripMenuItem? _startWithWindowsItem;
    private ToolStripMenuItem? _muteItem;

    public TrayApp()
    {
        _settings = SettingsManager.Load();
        _audioPlayer.IsMuted = _settings.IsMuted;
        _audioPlayer.Volume = _settings.Volume;

        _trayIcon = new NotifyIcon
        {
            Icon = LoadIcon(),
            Text = AppName,
            Visible = true,
            ContextMenuStrip = BuildContextMenu(),
        };

        _trayIcon.DoubleClick += (_, _) => ShowContextMenu();

        var intros = ShipManager.GetIntroductionPaths(_settings.SelectedShip);
        if (intros.Length > 0)
            _audioPlayer.Play(intros[_random.Next(intros.Length)]);
        else
            PlayCurrentHour();

        ScheduleNextHour();
        ScheduleIdleTimer();
    }

    // -------------------------------------------------------------------------
    // Icon
    // -------------------------------------------------------------------------

    private static Icon LoadIcon()
    {
        var iconPath = Path.Combine(AppContext.BaseDirectory, "assets", "tray_icon.ico");
        if (File.Exists(iconPath))
        {
            try { return new Icon(iconPath); }
            catch { }
        }
        return GenerateFallbackIcon();
    }

    private static Icon GenerateFallbackIcon()
    {
        using var bmp = new Bitmap(16, 16);
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(Color.FromArgb(0x2a, 0x5a, 0xa8));
            using var font = new Font("Arial", 9f, FontStyle.Bold, GraphicsUnit.Pixel);
            g.DrawString("K", font, Brushes.White, 2f, 1f);
        }
        var handle = bmp.GetHicon();
        return Icon.FromHandle(handle);
    }

    // -------------------------------------------------------------------------
    // Context menu
    // -------------------------------------------------------------------------

    private ContextMenuStrip BuildContextMenu()
    {
        var menu = new ContextMenuStrip();

        // --- Select Ship ---
        var selectShipItem = new ToolStripMenuItem("Select Ship");
        RefreshShipSubmenu(selectShipItem);
        menu.Items.Add(selectShipItem);

        menu.Items.Add(new ToolStripSeparator());

        // --- Test Current Ship ---
        var testItem = new ToolStripMenuItem("Test Current Ship");
        testItem.Click += (_, _) => PlayTestLine();
        menu.Items.Add(testItem);

        // --- Idle Interval ---
        var idleItem = new ToolStripMenuItem("Idle Voice Lines");
        BuildIdleIntervalSubmenu(idleItem);
        menu.Items.Add(idleItem);

        // --- Volume ---
        var volumeItem = new ToolStripMenuItem("Volume");
        BuildVolumeSubmenu(volumeItem);
        menu.Items.Add(volumeItem);

        menu.Items.Add(new ToolStripSeparator());

        // --- Mute ---
        _muteItem = new ToolStripMenuItem("Mute")
        {
            Checked = _settings.IsMuted,
            CheckOnClick = true,
        };
        _muteItem.CheckedChanged += OnMuteChanged;
        menu.Items.Add(_muteItem);

        menu.Items.Add(new ToolStripSeparator());

        // --- Start with Windows ---
        _startWithWindowsItem = new ToolStripMenuItem("Start with Windows")
        {
            Checked = IsStartupEnabled(),
            CheckOnClick = true,
        };
        _startWithWindowsItem.CheckedChanged += OnStartWithWindowsChanged;
        menu.Items.Add(_startWithWindowsItem);

        menu.Items.Add(new ToolStripSeparator());

        // --- Exit ---
        var exitItem = new ToolStripMenuItem("Exit");
        exitItem.Click += (_, _) => ExitApplication();
        menu.Items.Add(exitItem);

        return menu;
    }

    private void BuildIdleIntervalSubmenu(ToolStripMenuItem parent)
    {
        _idleIntervalItems.Clear();

        var offItem = new ToolStripMenuItem("Off")
        {
            Checked = _settings.IdleIntervalMinutes == 0,
        };
        offItem.Click += (_, _) => SetIdleInterval(0);
        parent.DropDownItems.Add(offItem);
        _idleIntervalItems.Add(offItem);

        parent.DropDownItems.Add(new ToolStripSeparator());

        foreach (var minutes in IdleIntervalOptions)
        {
            var label = minutes < 60 ? $"Every {minutes} min" : $"Every {minutes / 60} h";
            var item = new ToolStripMenuItem(label)
            {
                Checked = _settings.IdleIntervalMinutes == minutes,
            };
            var captured = minutes;
            item.Click += (_, _) => SetIdleInterval(captured);
            parent.DropDownItems.Add(item);
            _idleIntervalItems.Add(item);
        }
    }

    private void BuildVolumeSubmenu(ToolStripMenuItem parent)
    {
        _volumeMenuItems.Clear();

        foreach (var vol in VolumeOptions)
        {
            var item = new ToolStripMenuItem($"{vol}%")
            {
                Checked = _settings.Volume == vol,
            };
            var captured = vol;
            item.Click += (_, _) => SetVolume(captured);
            parent.DropDownItems.Add(item);
            _volumeMenuItems.Add(item);
        }
    }

    private void SetVolume(int volume)
    {
        _settings.Volume = volume;
        _audioPlayer.Volume = volume;
        _settings.Save();

        foreach (var item in _volumeMenuItems)
            item.Checked = item.Text == $"{volume}%";
    }

    private void SetIdleInterval(int minutes)
    {
        _settings.IdleIntervalMinutes = minutes;
        _settings.Save();

        // Update checkmarks (first item is "Off" = 0)
        _idleIntervalItems[0].Checked = (minutes == 0);
        for (int i = 0; i < IdleIntervalOptions.Length; i++)
            _idleIntervalItems[i + 1].Checked = (IdleIntervalOptions[i] == minutes);

        ScheduleIdleTimer();
    }

    private void RefreshShipSubmenu(ToolStripMenuItem parent)
    {
        parent.DropDownItems.Clear();
        _shipMenuItems.Clear();

        var ships = ShipManager.GetAvailableShips();

        if (ships.Length == 0)
        {
            parent.DropDownItems.Add(new ToolStripMenuItem("(No ships found)") { Enabled = false });
            return;
        }

        if (!ships.Contains(_settings.SelectedShip, StringComparer.OrdinalIgnoreCase))
        {
            _settings.SelectedShip = ships[0];
            _settings.Save();
        }

        foreach (var ship in ships)
        {
            var item = new ToolStripMenuItem(ship)
            {
                Checked = string.Equals(ship, _settings.SelectedShip, StringComparison.OrdinalIgnoreCase),
            };
            var capturedShip = ship;
            item.Click += (_, _) => OnShipSelected(capturedShip);
            parent.DropDownItems.Add(item);
            _shipMenuItems.Add(item);
        }
    }

    private void OnShipSelected(string ship)
    {
        if (string.Equals(ship, _settings.SelectedShip, StringComparison.OrdinalIgnoreCase))
            return;

        _settings.SelectedShip = ship;
        _settings.Save();

        foreach (var item in _shipMenuItems)
            item.Checked = string.Equals(item.Text, ship, StringComparison.OrdinalIgnoreCase);

        // Play a random introduction for the newly selected ship.
        var intros = ShipManager.GetIntroductionPaths(ship);
        if (intros.Length > 0)
            _audioPlayer.Play(intros[_random.Next(intros.Length)]);
        else
            PlayCurrentHour(); // fallback to current hour if no introduction file
    }

    private void ShowContextMenu()
    {
        if (_trayIcon.ContextMenuStrip?.Items[0] is ToolStripMenuItem selectShipItem)
            RefreshShipSubmenu(selectShipItem);

        _trayIcon.ContextMenuStrip?.Show(Cursor.Position);
    }

    // -------------------------------------------------------------------------
    // Mute
    // -------------------------------------------------------------------------

    private void OnMuteChanged(object? sender, EventArgs e)
    {
        _settings.IsMuted = _muteItem!.Checked;
        _audioPlayer.IsMuted = _settings.IsMuted;
        _settings.Save();
    }

    // -------------------------------------------------------------------------
    // Startup registry
    // -------------------------------------------------------------------------

    private static bool IsStartupEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
            return key?.GetValue(AppName) is not null;
        }
        catch { return false; }
    }

    private void OnStartWithWindowsChanged(object? sender, EventArgs e)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true);
            if (key is null) return;

            if (_startWithWindowsItem!.Checked)
                key.SetValue(AppName, $"\"{Application.ExecutablePath}\"");
            else
                key.DeleteValue(AppName, throwOnMissingValue: false);
        }
        catch
        {
            _startWithWindowsItem!.CheckedChanged -= OnStartWithWindowsChanged;
            _startWithWindowsItem.Checked = IsStartupEnabled();
            _startWithWindowsItem.CheckedChanged += OnStartWithWindowsChanged;
        }
    }

    // -------------------------------------------------------------------------
    // Audio — hourly
    // -------------------------------------------------------------------------

    private void PlayCurrentHour()
    {
        var paths = ShipManager.GetAudioPaths(_settings.SelectedShip, DateTime.Now.Hour);
        if (paths.Length == 0) return;
        _audioPlayer.Play(paths[_random.Next(paths.Length)]);
    }

    private void PlayTestLine()
    {
        var secretary    = ShipManager.GetIdlePaths(_settings.SelectedShip);
        var introduction = ShipManager.GetIntroductionPaths(_settings.SelectedShip);

        // Pool secretary + introduction lines, pick one randomly.
        var pool = secretary.Concat(introduction).ToArray();
        if (pool.Length == 0)
        {
            // Nothing available — fall back to the current hourly line.
            PlayCurrentHour();
            return;
        }

        _audioPlayer.Play(pool[_random.Next(pool.Length)]);
    }

    private void ScheduleNextHour()
    {
        var now = DateTime.Now;
        var nextHour = now.Date.AddHours(now.Hour + 1);
        var delay = nextHour - now;

        _hourlyTimer?.Dispose();
        _hourlyTimer = new System.Threading.Timer(OnHourTick, null,
            dueTime: (long)delay.TotalMilliseconds,
            period: Timeout.Infinite);
    }

    private void OnHourTick(object? state)
    {
        PlayCurrentHour();
        ScheduleNextHour();
    }

    // -------------------------------------------------------------------------
    // Audio — idle
    // -------------------------------------------------------------------------

    private void ScheduleIdleTimer()
    {
        _idleTimer?.Dispose();
        _idleTimer = null;

        if (_settings.IdleIntervalMinutes <= 0)
            return;

        var intervalMs = (long)TimeSpan.FromMinutes(_settings.IdleIntervalMinutes).TotalMilliseconds;
        _idleTimer = new System.Threading.Timer(OnIdleTick, null,
            dueTime: intervalMs,
            period: intervalMs);
    }

    private void OnIdleTick(object? state)
    {
        var paths = ShipManager.GetIdlePaths(_settings.SelectedShip);
        if (paths.Length == 0)
            return;

        var path = paths[_random.Next(paths.Length)];
        _audioPlayer.Play(path);
    }

    // -------------------------------------------------------------------------
    // Cleanup
    // -------------------------------------------------------------------------

    private void ExitApplication()
    {
        _trayIcon.Visible = false;
        Application.Exit();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _hourlyTimer?.Dispose();
            _idleTimer?.Dispose();
            _audioPlayer.Dispose();
            _trayIcon.Dispose();
        }
        base.Dispose(disposing);
    }
}
