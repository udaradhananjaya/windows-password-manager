using System.IO.Pipes;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using Windows.Security.Credentials.UI;

namespace HelloAutofill;

public partial class MainWindow : Window
{
    private const int ChromeHotkeyId = 20000;
    private string chromeShortcut = "";
    private bool chromeRegistered;
    private readonly string shortcutPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HelloAutofill", "chrome-shortcut.txt");
    private readonly string configPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HelloAutofill", "entries.json");
    private readonly string aboutShownPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HelloAutofill", "about-shown");
    private readonly string developmentPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HelloAutofill", "development-options.json");
    private List<Entry> entries = new();
    private readonly Dictionary<int, DevelopmentOption> developmentHotkeys = new();
    private List<DevelopmentOption> developmentOptions = DevelopmentOption.Defaults();
    private int titleClicks;
    private IntPtr handle;
    private bool busy;
    private Guid? editing;
    private System.Windows.Forms.NotifyIcon? trayIcon;
    private readonly IntPtr initialForeground = Native.GetForegroundWindow();
    private bool exiting;
    private bool startInTray;
    private readonly System.Windows.Threading.DispatcherTimer updateTimer = new() { Interval = TimeSpan.FromHours(12) };
    private string? notifiedUpdate;
    public MainWindow(bool startInTray = false) { this.startInTray = startInTray; InitializeComponent(); if (startInTray) { ShowActivated = false; ShowInTaskbar = false; WindowState = WindowState.Minimized; } SourceInitialized += OnReady; Loaded += OnFirstLoaded; Closed += OnClosed; StateChanged += OnStateChanged; System.Windows.Application.Current.SessionEnding += (_, _) => exiting = true; }
    private void OnFirstLoaded(object sender, RoutedEventArgs e)
    {
        if (startInTray) { HideToTray(); return; }
        ShowAboutOnFirstLaunch();
    }
    private void ShowAboutOnFirstLaunch()
    {
        if (File.Exists(aboutShownPath)) return;
        var about = new AboutWindow { Owner = this };
        about.ShowDialog();
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(aboutShownPath)!);
            File.WriteAllText(aboutShownPath, "shown");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Status.Text = "Could not save the first-launch setting; About may appear again.";
        }
    }
    private void OnReady(object? sender, EventArgs e)
    {
        handle = new WindowInteropHelper(this).Handle;
        PlaceOnActiveMonitor();
        int darkMode = 1; Native.DwmSetWindowAttribute(handle, 20, ref darkMode, sizeof(int));
        HwndSource.FromHwnd(handle).AddHook(Hook);
        var resource = System.Windows.Application.GetResourceStream(new Uri("pack://application:,,,/res/win_hello%20128x128.ico")) ?? throw new InvalidOperationException("App icon missing.");
        using (resource.Stream) { using var icon = new System.Drawing.Icon(resource.Stream); trayIcon = new System.Windows.Forms.NotifyIcon { Icon = (System.Drawing.Icon)icon.Clone(), Text = "Hello Autofill", Visible = true }; }
        var menu = new System.Windows.Forms.ContextMenuStrip();
        menu.Items.Add("Open", null, (_, _) => RestoreWindow());
        menu.Items.Add("Exit", null, (_, _) => { exiting = true; Close(); });
        trayIcon.ContextMenuStrip = menu;
        trayIcon.DoubleClick += (_, _) => RestoreWindow();
        RefreshWindows();
        _ = UpdateChromeHostAsync(false);
        updateTimer.Tick += async (_, _) => await CheckForUpdatesAsync();
        updateTimer.Start();
        _ = CheckForUpdatesAsync();
        try { if (File.Exists(shortcutPath)) chromeShortcut = File.ReadAllText(shortcutPath).Trim().ToUpperInvariant(); if (File.Exists(configPath)) entries = JsonSerializer.Deserialize<List<Entry>>(File.ReadAllText(configPath)) ?? new(); if (File.Exists(developmentPath)) developmentOptions = JsonSerializer.Deserialize<List<DevelopmentOption>>(File.ReadAllText(developmentPath)) ?? DevelopmentOption.Defaults(); Refresh(); RegisterEntries(); }
        catch (Exception ex) { Status.Text = "Could not load entries: " + ex.Message; }
    }
    protected override void OnClosing(CancelEventArgs e)
    {
        if (!exiting) { e.Cancel = true; HideToTray(); }
        base.OnClosing(e);
    }
    private void HideToTray() { Hide(); ShowInTaskbar = false; }
    private void PlaceOnActiveMonitor()
    {
        var screen = initialForeground == IntPtr.Zero ? System.Windows.Forms.Screen.PrimaryScreen : System.Windows.Forms.Screen.FromHandle(initialForeground);
        if (screen == null) return;
        var dpi = VisualTreeHelper.GetDpi(this);
        int width = 486;
        int height = 869;
        var area = screen.WorkingArea;
        int x = Math.Max(area.Left, area.Right - width - (int)Math.Round(16 * dpi.DpiScaleX));
        int y = Math.Max(area.Top, area.Top + (area.Height - height) / 2);
        Native.SetWindowPos(handle, IntPtr.Zero, x, y, width, height, 0x0004 | 0x0010);
    }
    private void About_Click(object sender, RoutedEventArgs e) { var about = new AboutWindow { Owner = this }; about.ShowDialog(); }
    private void Title_Click(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (++titleClicks < 7) return;
        titleClicks = 0;
        var dialog = new DevelopmentWindow(developmentOptions, new[] { chromeShortcut }) { Owner = this };
        if (dialog.ShowDialog() != true) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(developmentPath)!);
            string temp = developmentPath + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(dialog.Options, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(temp, developmentPath, true);
            developmentOptions = dialog.Options;
            RegisterEntries();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Status.Text = "Could not save development options: " + ex.Message; }
    }
    private async Task CheckForUpdatesAsync()
    {
        try
        {
            var update = await UpdateChecker.CheckAsync();
            if (!exiting && update.IsNewer && notifiedUpdate != update.Tag)
            {
                notifiedUpdate = update.Tag;
                Status.Text = $"Update {update.Tag} available. Open About to visit releases.";
                trayIcon?.ShowBalloonTip(5000, "Hello Autofill update", $"Version {update.Tag} is available. Open About to visit releases.", System.Windows.Forms.ToolTipIcon.Info);
            }
        }
        catch (Exception ex) when (UpdateChecker.IsCheckFailure(ex)) { }
    }
    private void Options_Click(object sender, RoutedEventArgs e) { var options = new OptionsWindow(chromeShortcut, SaveChromeShortcut, () => UpdateChromeHostAsync(true), InstallChromeExtensionAsync) { Owner = this }; options.ShowDialog(); }
    private async Task<string> UpdateChromeHostAsync(bool showResult)
    {
        string result;
        try { result = await Task.Run(ChromeHostUpdater.UpdateInstalledHost); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or System.Text.Json.JsonException or ArgumentException or NotSupportedException or System.Security.SecurityException) { result = "Chrome host update failed: " + ex.Message; }
        if (result.StartsWith("Chrome host updated", StringComparison.Ordinal) || result.StartsWith("Chrome host update failed", StringComparison.Ordinal))
        {
            Status.Text = result;
            if (!showResult) trayIcon?.ShowBalloonTip(5000, "Hello Autofill", result, System.Windows.Forms.ToolTipIcon.Info);
        }
        return result;
    }
    private const string ChromeStoreExtensionId = "blhbbmdniohjgbnnjkdhdhkldofajjpb";
    private async Task<string> InstallChromeExtensionAsync()
    {
        try { await Task.Run(() => ChromeHostUpdater.InstallStoreHost(ChromeStoreExtensionId)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or System.Text.Json.JsonException or ArgumentException or NotSupportedException or System.Security.SecurityException) { return "Could not set up the Chrome host: " + ex.Message; }
        try
        {
            var candidates = new List<string?>();
            using (var appPath = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\App Paths\chrome.exe")) candidates.Add(appPath?.GetValue(null) as string);
            using (var appPath = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\App Paths\chrome.exe")) candidates.Add(appPath?.GetValue(null) as string);
            candidates.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Google", "Chrome", "Application", "chrome.exe"));
            candidates.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Google", "Chrome", "Application", "chrome.exe"));
            candidates.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Google", "Chrome", "Application", "chrome.exe"));
            string? chrome = candidates.FirstOrDefault(path => !string.IsNullOrWhiteSpace(path) && File.Exists(path));
            if (chrome == null) throw new InvalidOperationException("Chrome was not found.");
            var start = new ProcessStartInfo(chrome) { UseShellExecute = false };
            start.ArgumentList.Add("https://chromewebstore.google.com/detail/" + ChromeStoreExtensionId);
            Process.Start(start);
            return "Chrome host configured. In Chrome, choose Add to Chrome and approve the requested permissions. Restart Chrome if the shortcut does not connect.";
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or Win32Exception or System.Security.SecurityException or UnauthorizedAccessException)
        {
            return "Chrome host configured, but Chrome could not be opened: " + ex.Message + " Open https://chromewebstore.google.com/detail/" + ChromeStoreExtensionId;
        }
    }
    private void OnClosed(object? sender, EventArgs e) { updateTimer.Stop(); Unregister(); if (trayIcon != null) { trayIcon.Visible = false; trayIcon.Icon?.Dispose(); trayIcon.ContextMenuStrip?.Dispose(); trayIcon.Dispose(); } }
    private void OnStateChanged(object? sender, EventArgs e) { if (WindowState == WindowState.Minimized) HideToTray(); }
    private void RestoreWindow() { startInTray = false; ShowInTaskbar = true; Show(); WindowState = WindowState.Normal; Activate(); ShowAboutOnFirstLaunch(); }
    private void RefreshWindows_Click(object sender, RoutedEventArgs e) => RefreshWindows();
    private void RefreshWindows() { WindowPicker.ItemsSource = Native.OpenWindows(handle); WindowPicker.SelectedIndex = -1; }
    private void WindowPicker_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (WindowPicker.SelectedItem is WindowChoice choice) { Executable.Text = choice.Executable; WindowTitle.Text = choice.Title; }
    }
    private void Unregister() { if (chromeRegistered) { Native.UnregisterHotKey(handle, ChromeHotkeyId); chromeRegistered = false; } foreach (int id in developmentHotkeys.Keys) Native.UnregisterHotKey(handle, id); developmentHotkeys.Clear(); }
    private static bool IsShortcutKey(char key) => key is >= 'A' and <= 'Z' or >= '0' and <= '9';
    private void RegisterEntries()
    {
        Unregister(); var failed = new List<string>(); int id = 10000;
        foreach (var option in developmentOptions.Where(x => x.Enabled))
        {
            if (option.Key.Length != 1 || !IsShortcutKey(option.Key[0]) || !Native.RegisterHotKey(handle, id, 0x0001 | 0x0002 | 0x0004 | 0x4000, option.Key[0])) failed.Add(option.Name);
            else developmentHotkeys[id] = option;
            id++;
        }
        if (chromeShortcut.Length > 0)
        {
            if (chromeShortcut.Length != 1 || !IsShortcutKey(chromeShortcut[0]) || !Native.RegisterHotKey(handle, ChromeHotkeyId, 0x0001 | 0x0002 | 0x0004 | 0x4000, chromeShortcut[0])) failed.Add("Global autofill");
            else chromeRegistered = true;
        }
        Status.Text = failed.Count == 0 ? "Ready. Select New to add a login." : "Shortcut unavailable: " + string.Join(", ", failed);
    }
    private string? SaveChromeShortcut(string key)
    {
        if (key.Length > 1 || (key.Length == 1 && !IsShortcutKey(key[0]))) return "Use one letter A-Z or digit 0-9, or leave blank.";
        if (key == chromeShortcut && (key.Length == 0 || chromeRegistered)) return null;
        if (key.Length != 0 && developmentOptions.Any(x => x.Enabled && string.Equals(x.Key, key, StringComparison.OrdinalIgnoreCase))) return "That shortcut is already assigned in Hello Autofill.";
        string previous = chromeShortcut;
        if (chromeRegistered) { Native.UnregisterHotKey(handle, ChromeHotkeyId); chromeRegistered = false; }
        if (key.Length != 0 && !Native.RegisterHotKey(handle, ChromeHotkeyId, 0x0001 | 0x0002 | 0x0004 | 0x4000, key[0]))
        {
            if (previous.Length == 1) chromeRegistered = Native.RegisterHotKey(handle, ChromeHotkeyId, 0x0001 | 0x0002 | 0x0004 | 0x4000, previous[0]);
            return "Shortcut unavailable. Choose another key.";
        }
        chromeRegistered = key.Length != 0;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(shortcutPath)!);
            File.WriteAllText(shortcutPath + ".tmp", key);
            File.Move(shortcutPath + ".tmp", shortcutPath, true);
            chromeShortcut = key;
            return null;
        }
        catch (Exception ex)
        {
            if (chromeRegistered) Native.UnregisterHotKey(handle, ChromeHotkeyId);
            chromeRegistered = previous.Length == 1 && Native.RegisterHotKey(handle, ChromeHotkeyId, 0x0001 | 0x0002 | 0x0004 | 0x4000, previous[0]);
            return "Could not save shortcut: " + ex.Message;
        }
    }
    private async Task ActivateChromeAsync()
    {
        try
        {
            if (!Native.IsChromeForeground()) throw new InvalidOperationException("Focus a Chrome window before using the shortcut.");
            using var pipe = new NamedPipeClientStream(".", "HelloAutofill.ChromeShortcut", PipeDirection.Out, PipeOptions.Asynchronous);
            await pipe.ConnectAsync(500);
            if (!Native.IsChromeForeground()) throw new InvalidOperationException("Chrome is no longer the active window.");
            await pipe.WriteAsync(new byte[] { 1 });
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or InvalidOperationException)
        {
            Status.Text = "Chrome shortcut: " + ex.Message;
            trayIcon?.ShowBalloonTip(4000, "Hello Autofill", "Chrome shortcut unavailable. Check that Chrome and the updated extension are running.", System.Windows.Forms.ToolTipIcon.Warning);
        }
    }
    private void Refresh() { EntriesList.ItemsSource = null; EntriesList.ItemsSource = entries; }
    private void Persist() { Directory.CreateDirectory(Path.GetDirectoryName(configPath)!); string tmp = configPath + ".tmp"; File.WriteAllText(tmp, JsonSerializer.Serialize(entries, new JsonSerializerOptions { WriteIndented = true })); File.Move(tmp, configPath, true); }
    private void SelectEntry(object sender, SelectionChangedEventArgs e)
    {
        if (EntriesList.SelectedItem is not Entry entry) return;
        editing = entry.Id; LoginType.SelectedIndex = entry.IsWebsite ? 1 : 0; WebsiteOrigin.Text = entry.Origin ?? ""; WebsiteAutoSubmit.IsChecked = entry.AutoSubmit; UseUsername.IsChecked = entry.FillUsername; UsePassword.IsChecked = entry.FillPassword; EntryName.Text = entry.Name; Executable.Text = entry.Executable; WindowTitle.Text = entry.Title; ResetWindowFocus.IsChecked = entry.ResetWindowFocus;
        Username.Clear(); Password.Clear(); Status.Text = "Enter the enabled credentials to update this entry.";
    }
    private void New_Click(object sender, RoutedEventArgs e) { EntriesList.SelectedItem = null; editing = null; LoginType.SelectedIndex = 0; WebsiteOrigin.Clear(); WebsiteAutoSubmit.IsChecked = true; UseUsername.IsChecked = true; UsePassword.IsChecked = true; EntryName.Clear(); Executable.Clear(); WindowTitle.Clear(); ResetWindowFocus.IsChecked = false; Username.Clear(); Password.Clear(); }
    private void LoginType_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (WindowsFields == null || WebsiteFields == null) return;
        bool website = LoginType.SelectedIndex == 1;
        WindowsFields.Visibility = website ? Visibility.Collapsed : Visibility.Visible;
        WebsiteFields.Visibility = website ? Visibility.Visible : Visibility.Collapsed;
    }
    private void Save_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            string name = EntryName.Text.Trim(), exe = Executable.Text.Trim(), title = WindowTitle.Text.Trim(), key = "";
            bool website = LoginType.SelectedIndex == 1;
            bool fillUsername = UseUsername.IsChecked == true, fillPassword = UsePassword.IsChecked == true;
            if (!fillUsername && !fillPassword) throw new InvalidOperationException("Choose at least one field to fill.");
            if (name.Length == 0 || (fillUsername && Username.Text.Length == 0) || (fillPassword && Password.Password.Length == 0)) throw new InvalidOperationException("Enter a name and the enabled credentials.");
            string? origin = null;
            if (website)
            {
                if (!Uri.TryCreate(WebsiteOrigin.Text.Trim(), UriKind.Absolute, out var uri) || (uri.Scheme != "http" && uri.Scheme != "https") || !string.IsNullOrEmpty(uri.UserInfo) || uri.AbsolutePath != "/" || uri.Query.Length != 0 || uri.Fragment.Length != 0) throw new InvalidOperationException("Enter an HTTP or HTTPS origin only, for example http://192.168.1.10:8080.");
                origin = uri.GetLeftPart(UriPartial.Authority).ToLowerInvariant();
                if (entries.Any(x => x.Id != editing && x.IsWebsite && string.Equals(x.Origin, origin, StringComparison.OrdinalIgnoreCase))) throw new InvalidOperationException("A login already exists for this website origin.");
                exe = title = key = "";
            }
            else
            {
                if (exe.Length == 0 || title.Length == 0) throw new InvalidOperationException("Complete the window fields.");
                if (new[] { "chrome.exe", "msedge.exe", "firefox.exe", "brave.exe", "opera.exe", "vivaldi.exe" }.Contains(exe, StringComparer.OrdinalIgnoreCase)) throw new InvalidOperationException("Choose Website for browser logins.");
                if (exe.IndexOfAny(new[] { '/', '\\', ':' }) >= 0 || !exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("Enter only an executable name ending in .exe.");
                if (entries.Any(x => x.Id != editing && !x.IsWebsite && string.Equals(x.Executable, exe, StringComparison.OrdinalIgnoreCase) && string.Equals(x.Title, title, StringComparison.Ordinal))) throw new InvalidOperationException("A login already exists for this executable and window title.");
            }
            if (Username.Text.Any(char.IsControl) || Password.Password.Any(char.IsControl)) throw new InvalidOperationException("Control characters in credentials are not supported.");
            var entry = new Entry(editing ?? Guid.NewGuid(), name, exe, title, key, website ? "website" : "windows", origin, !website || WebsiteAutoSubmit.IsChecked == true, fillUsername, fillPassword, !website && ResetWindowFocus.IsChecked == true);
            CredentialStore.Save(entry.Target, new Login(fillUsername ? Username.Text : "", fillPassword ? Password.Password : ""));
            int index = entries.FindIndex(x => x.Id == entry.Id); if (index < 0) entries.Add(entry); else entries[index] = entry;
            Persist(); Password.Clear(); Refresh(); RegisterEntries();
        }
        catch (Exception ex) { Status.Text = "Could not save: " + ex.Message; }
    }
    private void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (editing is null) { Status.Text = "Select an entry first."; return; }
        if (System.Windows.MessageBox.Show("Delete this saved login?", "Hello Autofill", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
        try { var entry = entries.Single(x => x.Id == editing); CredentialStore.Delete(entry.Target); entries.Remove(entry); Persist(); New_Click(sender, e); Refresh(); RegisterEntries(); }
        catch (Exception ex) { Status.Text = "Could not delete: " + ex.Message; }
    }
    private IntPtr Hook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == 0x0312 && chromeRegistered && wParam.ToInt32() == ChromeHotkeyId) { handled = true; if (!busy) _ = ActivateGlobalAsync(); return IntPtr.Zero; }
        if (msg == 0x0312 && developmentHotkeys.TryGetValue(wParam.ToInt32(), out var option))
        {
            handled = true;
            Status.Text = option.Name + " activated (placeholder).";
            trayIcon?.ShowBalloonTip(3000, "Development option", option.Name + " activated (placeholder).", System.Windows.Forms.ToolTipIcon.Info);
            return IntPtr.Zero;
        }
        return IntPtr.Zero;
    }
    private async Task ActivateGlobalAsync()
    {
        if (Native.IsChromeForeground()) { await ActivateChromeAsync(); return; }
        IntPtr target = Native.GetForegroundWindow();
        var matches = entries.Where(x => !x.IsWebsite && Native.Matches(target, x)).ToList();
        if (target == IntPtr.Zero || target == handle || matches.Count != 1)
        {
            string message = matches.Count > 1
                ? "Multiple logins match this window. Edit or delete duplicates before filling."
                : "No saved login matches the focused window.";
            Status.Text = message;
            trayIcon?.ShowBalloonTip(4000, "Hello Autofill", message, System.Windows.Forms.ToolTipIcon.Warning);
            return;
        }
        await InsertAsync(matches[0], target);
    }
    private async Task InsertAsync(Entry entry, IntPtr target)
    {
        busy = true;
        try
        {
            if (target == IntPtr.Zero || target == handle || Native.GetForegroundWindow() != target || !Native.Matches(target, entry)) throw new InvalidOperationException("The active application or window title does not match this entry.");
            uint targetProcess = Native.WindowProcessId(target);
            if (targetProcess == 0) throw new InvalidOperationException("Could not identify the target application.");
            IntPtr initial = Native.FocusedControl(target);
            if (initial == IntPtr.Zero) throw new InvalidOperationException("Could not identify the focused field.");
            var available = await UserConsentVerifier.CheckAvailabilityAsync();
            if (available != UserConsentVerifierAvailability.Available) throw new InvalidOperationException($"Windows Hello unavailable: {available}.");
            var result = await UserConsentVerifierInterop.RequestVerificationForWindowAsync(target, "Verify to fill " + entry.Name);
            if (result != UserConsentVerificationResult.Verified) throw new InvalidOperationException($"Verification not completed: {result}.");
            if (!Native.IsWindow(target) || Native.WindowProcessId(target) != targetProcess || !Native.Matches(target, entry)) throw new InvalidOperationException("The target window changed during verification.");
            if (Native.GetForegroundWindow() != target)
            {
                Native.SetForegroundWindow(target);
                await Task.Delay(150);
            }
            if (Native.GetForegroundWindow() != target || Native.WindowProcessId(target) != targetProcess || !Native.Matches(target, entry) || !Native.IsWindow(initial))
                throw new InvalidOperationException("Could not restore the original window. Focus the login field and try again.");

            if (entry.ResetWindowFocus)
            {
                // Some applications regain their internal text-field focus only after a full
                // deactivation and reactivation, even when their native focus handle is unchanged.
                Native.SendAltTab();
                await Task.Delay(250);
                IntPtr switchedWindow = Native.GetForegroundWindow();
                if (switchedWindow == IntPtr.Zero || switchedWindow == target || !Native.IsWindow(target) || Native.WindowProcessId(target) != targetProcess || !Native.Matches(target, entry))
                    throw new InvalidOperationException("Could not switch away from the login window. Focus the login field and try again.");
                if (Native.GetForegroundWindow() != switchedWindow) throw new InvalidOperationException("Focus changed; autofill stopped.");
                Native.SendAltTab();
                await Task.Delay(300);
                // The task switcher may activate a different window; explicitly return
                // to the validated target before attempting to restore the saved focus.
                if (Native.GetForegroundWindow() != target && Native.GetForegroundWindow() == switchedWindow && Native.IsWindow(target) && Native.WindowProcessId(target) == targetProcess && Native.Matches(target, entry))
                {
                    Native.SetForegroundWindow(target);
                    await Task.Delay(200);
                }
            }
            if (Native.GetForegroundWindow() != target || Native.WindowProcessId(target) != targetProcess || !Native.Matches(target, entry) || !Native.IsWindow(initial))
                throw new InvalidOperationException("Could not restore the original window. Focus the login field and try again.");
            if (Native.FocusedControl(target) != initial && entry.ResetWindowFocus)
            {
                Native.RestoreFocusedControl(target, initial);
                await Task.Delay(150);
            }
            if (Native.GetForegroundWindow() != target || Native.WindowProcessId(target) != targetProcess || !Native.Matches(target, entry) || Native.FocusedControl(target) != initial || !Native.IsWindow(initial))
                throw new InvalidOperationException("Could not restore the original login field. Click it and try again.");
            var login = CredentialStore.Read(entry.Target) ?? throw new InvalidOperationException("Saved credential not found.");
            if (!entry.FillUsername && !entry.FillPassword) throw new InvalidOperationException("No fields are enabled for this login.");
            IntPtr current = initial;
            if (entry.FillUsername) Native.TypeUnicode(login.Username, target, current);
            if (entry.FillUsername && entry.FillPassword)
            {
                if (!Native.Matches(target, entry)) throw new InvalidOperationException("Target changed; typing stopped.");
                Native.SendTab();
                await Task.Delay(200);
                if (Native.GetForegroundWindow() != target || !Native.Matches(target, entry)) throw new InvalidOperationException("Target changed after Tab; password not typed.");
                current = Native.FocusedControl(target);
                if (current == IntPtr.Zero) throw new InvalidOperationException("Could not identify the field after Tab; password not typed.");
            }
            if (entry.FillPassword) Native.TypeUnicode(login.Password, target, current);
            await Task.Delay(200);
            if (Native.GetForegroundWindow() != target || Native.FocusedControl(target) != current || !Native.Matches(target, entry)) throw new InvalidOperationException("Target or focus changed; Enter not sent.");
            Native.SendEnter();
            Status.Text = "Filled " + entry.Name + ".";
        }
        catch (Exception ex) { Status.Text = "Insertion stopped: " + ex.Message; trayIcon?.ShowBalloonTip(4000, "Hello Autofill", Status.Text, System.Windows.Forms.ToolTipIcon.Warning); }
        finally { busy = false; }
    }
}
record Entry(Guid Id, string Name, string Executable, string Title, string Key, string? Kind = null, string? Origin = null, bool AutoSubmit = true, bool FillUsername = true, bool FillPassword = true, bool ResetWindowFocus = false)
{
    [System.Text.Json.Serialization.JsonIgnore] public string Target => "HelloAutofill/Entry/" + Id.ToString("N");
    [System.Text.Json.Serialization.JsonIgnore] public bool IsWebsite => Kind == "website";
    [System.Text.Json.Serialization.JsonIgnore] public string Display => IsWebsite ? $"{Name} ? Website" : $"{Name} ? Windows app";
}
record WindowChoice(string Executable, string Title)
{
    public string Display => $"{Title} - {Executable}";
}
record Login(string Username, string Password);

static class CredentialStore
{
    public static void Save(string target, Login login)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(login));
        if (bytes.Length > 2560) throw new InvalidOperationException("Login is too long for Credential Manager.");
        IntPtr blob = Marshal.AllocCoTaskMem(bytes.Length);
        try { Marshal.Copy(bytes, 0, blob, bytes.Length); var c = new Native.CREDENTIAL { Type = 1, TargetName = target, CredentialBlobSize = (uint)bytes.Length, CredentialBlob = blob, Persist = 2, UserName = login.Username }; if (!Native.CredWrite(ref c, 0)) throw new Win32Exception(); }
        finally { Array.Clear(bytes); for (int i = 0; i < bytes.Length; i++) Marshal.WriteByte(blob, i, 0); Marshal.FreeCoTaskMem(blob); }
    }
    public static Login? Read(string target)
    {
        if (!Native.CredRead(target, 1, 0, out var ptr)) { int err = Marshal.GetLastWin32Error(); if (err == 1168) return null; throw new Win32Exception(err); }
        try { var c = Marshal.PtrToStructure<Native.CREDENTIAL>(ptr); byte[] bytes = new byte[c.CredentialBlobSize]; try { Marshal.Copy(c.CredentialBlob, bytes, 0, bytes.Length); return JsonSerializer.Deserialize<Login>(bytes); } finally { Array.Clear(bytes); } }
        finally { Native.CredFree(ptr); }
    }
    public static void Delete(string target) { if (!Native.CredDelete(target, 1, 0) && Marshal.GetLastWin32Error() != 1168) throw new Win32Exception(); }
}

static class Native
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] public struct CREDENTIAL { public uint Flags, Type; public string? TargetName, Comment; public System.Runtime.InteropServices.ComTypes.FILETIME LastWritten; public uint CredentialBlobSize; public IntPtr CredentialBlob; public uint Persist, AttributeCount; public IntPtr Attributes; public string? TargetAlias, UserName; }
    [StructLayout(LayoutKind.Sequential)] struct GUITHREADINFO { public uint cbSize, flags; public IntPtr hwndActive, hwndFocus, hwndCapture, hwndMenuOwner, hwndMoveSize, hwndCaret; public int left, top, right, bottom; }
    [StructLayout(LayoutKind.Sequential)] struct INPUT { public uint type; public INPUTUNION data; }
    [StructLayout(LayoutKind.Explicit)] struct INPUTUNION { [FieldOffset(0)] public KEYBDINPUT keyboard; [FieldOffset(0)] public MOUSEINPUT mouse; }
    [StructLayout(LayoutKind.Sequential)] struct KEYBDINPUT { public ushort vk, scan; public uint flags, time; public UIntPtr extra; }
    [StructLayout(LayoutKind.Sequential)] struct MOUSEINPUT { public int dx, dy; public uint mouseData, flags, time; public UIntPtr extra; }
    [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr hWnd, IntPtr insertAfter, int x, int y, int width, int height, uint flags);
    [DllImport("dwmapi.dll")] public static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);
    [DllImport("user32.dll", SetLastError = true)] public static extern bool RegisterHotKey(IntPtr hWnd, int id, uint modifiers, uint key);
    [DllImport("user32.dll")] public static extern bool UnregisterHotKey(IntPtr hWnd, int id);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll")] public static extern bool IsWindow(IntPtr window);
    [DllImport("user32.dll")] static extern bool IsChild(IntPtr parent, IntPtr child);
    [DllImport("user32.dll")] static extern bool AttachThreadInput(uint from, uint to, bool attach);
    [DllImport("user32.dll")] static extern IntPtr SetFocus(IntPtr window);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
    public static uint WindowProcessId(IntPtr window) { GetWindowThreadProcessId(window, out uint processId); return processId; }
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);
    [DllImport("user32.dll")] static extern bool GetGUIThreadInfo(uint threadId, ref GUITHREADINFO info);
    [DllImport("user32.dll", SetLastError = true)] static extern uint SendInput(uint count, INPUT[] inputs, int size);
    [DllImport("advapi32.dll", EntryPoint = "CredWriteW", CharSet = CharSet.Unicode, SetLastError = true)] public static extern bool CredWrite(ref CREDENTIAL credential, uint flags);
    [DllImport("advapi32.dll", EntryPoint = "CredReadW", CharSet = CharSet.Unicode, SetLastError = true)] public static extern bool CredRead(string target, uint type, uint flags, out IntPtr credential);
    [DllImport("advapi32.dll", EntryPoint = "CredDeleteW", CharSet = CharSet.Unicode, SetLastError = true)] public static extern bool CredDelete(string target, uint type, uint flags);
    [DllImport("advapi32.dll")] public static extern void CredFree(IntPtr buffer);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr window, StringBuilder text, int maxCount);
    private delegate bool EnumWindowsProc(IntPtr window, IntPtr data);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr data);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowTextLength(IntPtr window);
    public static List<WindowChoice> OpenWindows(IntPtr ownWindow)
    {
        var windows = new List<WindowChoice>();
        EnumWindows((window, _) =>
        {
            if (window == ownWindow || !IsWindowVisible(window)) return true;
            int length = GetWindowTextLength(window); if (length <= 0) return true;
            var title = new StringBuilder(length + 1); if (GetWindowText(window, title, title.Capacity) == 0) return true;
            try { GetWindowThreadProcessId(window, out uint pid); using var process = Process.GetProcessById((int)pid); string exe = Path.GetFileName(process.MainModule!.FileName); windows.Add(new WindowChoice(exe, title.ToString())); } catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or ArgumentException or NotSupportedException) { }
            return true;
        }, IntPtr.Zero);
        return windows.OrderBy(w => w.Title, StringComparer.CurrentCultureIgnoreCase).ToList();
    }
    public static bool IsChromeForeground()
    {
        try { var window = GetForegroundWindow(); if (window == IntPtr.Zero) return false; GetWindowThreadProcessId(window, out uint pid); using var process = Process.GetProcessById((int)pid); return string.Equals(process.ProcessName, "chrome", StringComparison.OrdinalIgnoreCase); }
        catch { return false; }
    }
    public static bool Matches(IntPtr window, Entry entry)
    {
        try { GetWindowThreadProcessId(window, out uint pid); using var process = Process.GetProcessById((int)pid); string exe = Path.GetFileName(process.MainModule!.FileName); var title = new StringBuilder(1024); GetWindowText(window, title, title.Capacity); return string.Equals(exe, entry.Executable, StringComparison.OrdinalIgnoreCase) && string.Equals(title.ToString(), entry.Title, StringComparison.Ordinal); }
        catch { return false; }
    }
    public static void SendAltTab()
    {
        var inputs = new INPUT[4];
        for (int i = 0; i < inputs.Length; i++) inputs[i].type = 1;
        inputs[0].data.keyboard.vk = inputs[3].data.keyboard.vk = 0x12;
        inputs[1].data.keyboard.vk = inputs[2].data.keyboard.vk = 0x09;
        inputs[2].data.keyboard.flags = inputs[3].data.keyboard.flags = 2;
        if (SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>()) != inputs.Length)
        {
            int error = Marshal.GetLastWin32Error();
            SendInput(2, new[] { inputs[2], inputs[3] }, Marshal.SizeOf<INPUT>());
            throw new Win32Exception(error, "Windows rejected window-switch input.");
        }
    }
    public static void SendTab()
    {
        var inputs = new INPUT[2]; inputs[0].type = inputs[1].type = 1; inputs[0].data.keyboard.vk = inputs[1].data.keyboard.vk = 9; inputs[1].data.keyboard.flags = 2;
        if (SendInput(2, inputs, Marshal.SizeOf<INPUT>()) != 2) throw new Win32Exception(Marshal.GetLastWin32Error(), "Windows rejected Tab input.");
    }
    public static void SendEnter()
    {
        var inputs = new INPUT[2]; inputs[0].type = inputs[1].type = 1; inputs[0].data.keyboard.vk = inputs[1].data.keyboard.vk = 0x0D; inputs[1].data.keyboard.flags = 2;
        if (SendInput(2, inputs, Marshal.SizeOf<INPUT>()) != 2) throw new Win32Exception(Marshal.GetLastWin32Error(), "Windows rejected Enter input.");
    }
    public static void RestoreFocusedControl(IntPtr target, IntPtr originalFocus)
    {
        if (GetForegroundWindow() != target || !IsWindow(target) || !IsWindow(originalFocus) || (originalFocus != target && !IsChild(target, originalFocus))) return;
        uint targetThread = GetWindowThreadProcessId(originalFocus, out _);
        uint currentThread = GetCurrentThreadId();
        if (targetThread == 0) return;
        bool attached = targetThread != currentThread && AttachThreadInput(currentThread, targetThread, true);
        if (targetThread != currentThread && !attached) return;
        try { if (GetForegroundWindow() == target && IsWindow(originalFocus) && (originalFocus == target || IsChild(target, originalFocus))) SetFocus(originalFocus); }
        finally { if (attached) AttachThreadInput(currentThread, targetThread, false); }
    }
    public static IntPtr FocusedControl(IntPtr window) { uint thread = GetWindowThreadProcessId(window, out _); var info = new GUITHREADINFO { cbSize = (uint)Marshal.SizeOf<GUITHREADINFO>() }; return thread != 0 && GetGUIThreadInfo(thread, ref info) ? info.hwndFocus : IntPtr.Zero; }
    public static void TypeUnicode(string value, IntPtr target, IntPtr focus)
    {
        foreach (char ch in value) { if (GetForegroundWindow() != target || FocusedControl(target) != focus) throw new InvalidOperationException("Focus changed; typing stopped."); var inputs = new INPUT[2]; inputs[0].type = inputs[1].type = 1; inputs[0].data.keyboard.scan = inputs[1].data.keyboard.scan = ch; inputs[0].data.keyboard.flags = 4; inputs[1].data.keyboard.flags = 4 | 2; if (SendInput(2, inputs, Marshal.SizeOf<INPUT>()) != 2) throw new Win32Exception(Marshal.GetLastWin32Error(), "Windows rejected simulated input. Check application privilege levels."); }
    }
}

