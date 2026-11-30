using Microsoft.Win32;
using System;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace OrbusRebornManager;

public partial class MainWindow
{
    private void RemoteServer_Click(object sender, RoutedEventArgs e)
    {
        try { ShowRemoteServerWindow(); }
        catch (Exception ex)
        {
            string message = ex.ToString();
            try
            {
                string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OrbusRebornManager");
                Directory.CreateDirectory(dir);
                File.AppendAllText(Path.Combine(dir, "remote-server-errors.log"), DateTime.UtcNow.ToString("O") + Environment.NewLine + message + Environment.NewLine);
            }
            catch { }
            MessageBox.Show(this, message, "Remote server could not open", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void ShowRemoteServerWindow()
    {
        string profilePath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "OrbusRebornManager", "remote-server.json");
        RemoteServerProfile? saved = null;
        try
        {
            if (File.Exists(profilePath))
                saved = JsonSerializer.Deserialize<RemoteServerProfile>(File.ReadAllText(profilePath));
        }
        catch { /* A broken saved profile should not prevent reconnecting. */ }

        var panel = new DockPanel { Margin = new Thickness(18) };
        var window = new Window {
            Owner = this, Title = "Renewed Manager — Remote server", Content = panel,
            Width = 900, Height = 730, MinWidth = 640, MinHeight = 540,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = Background, Foreground = Foreground, FontFamily = FontFamily
        };
        var top = new StackPanel();
        DockPanel.SetDock(top, Dock.Top); panel.Children.Add(top);
        top.Children.Add(new TextBlock { Text = "Remote Orbus server", FontSize = 22, FontWeight = FontWeights.SemiBold });
        top.Children.Add(new TextBlock { Text = "SSH only · Connect using a trusted host already verified in PowerShell. No key contents are uploaded or stored by RM.", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0,6,0,10) });
        var profileFields = new StackPanel();
        top.Children.Add(profileFields);
        TextBox Field(string label, string value)
        {
            profileFields.Children.Add(new TextBlock { Text = label, Margin = new Thickness(0,4,0,2) });
            var box = new TextBox { Text = value };
            profileFields.Children.Add(box);
            return box;
        }
        var host = Field("Public IP / hostname", saved?.Host ?? "");
        var user = Field("SSH username", saved?.User ?? "ubuntu");
        var folder = Field("Remote Orbus checkout", saved?.Folder ?? "~/reborn-server");
        var key = Field("Local SSH private key path", saved?.KeyPath ?? "");
        var browse = new Button { Content = "Browse key…", HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0,5,0,4), Padding = new Thickness(10,4,10,4) };
        profileFields.Children.Add(browse);
        browse.Click += (_, _) => {
            try
            {
                var d = new OpenFileDialog { Title = "Select your local private SSH key", Filter = "All files|*.*" };
                if (d.ShowDialog(window) == true) key.Text = d.FileName;
            }
            catch (Exception ex) { MessageBox.Show(window, ex.Message, "Could not select SSH key"); }
        };

        var buttons = new WrapPanel { Margin = new Thickness(0,8,0,8) };
        top.Children.Add(buttons);
        Button ButtonFor(string title)
        {
            var b = new Button { Content = title, Padding = new Thickness(10,6,10,6), Margin = new Thickness(0,0,6,4) };
            buttons.Children.Add(b);
            return b;
        }
        var connect = ButtonFor("Connect");
        var disconnect = ButtonFor("Disconnect");
        var refresh = ButtonFor("Refresh");
        var start = ButtonFor("Start");
        var stop = ButtonFor("Stop");
        var restart = ButtonFor("Restart game / API");
        var logs = ButtonFor("Latest logs");
        var status = new TextBlock { Text = "Not connected", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0,4,0,8) };
        top.Children.Add(status);

        var body = new Grid();
        body.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        body.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        panel.Children.Add(body);
        var list = new ListBox
        {
            DisplayMemberPath = nameof(ServerComponentRow.DisplayName),
            Background = (System.Windows.Media.Brush)FindResource("CardBrush"),
            Foreground = Foreground
        };
        body.Children.Add(list);
        var modButtons = new WrapPanel { Margin = new Thickness(0,6,0,6) };
        Grid.SetRow(modButtons, 1); body.Children.Add(modButtons);
        var configure = new Button { Content = "Configure selected mod", Padding = new Thickness(10,6,10,6), Margin = new Thickness(0,0,8,0) };
        var toggle = new Button { Content = "Enable / disable selected mod", Padding = new Thickness(10,6,10,6) };
        modButtons.Children.Add(configure); modButtons.Children.Add(toggle);
        var output = new TextBox { IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.NoWrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            FontFamily = new System.Windows.Media.FontFamily("Consolas"), Text = "Connect to view status and logs." };
        Grid.SetRow(output,2); body.Children.Add(output);
        RemoteServerService? remote = null;
        bool busy = false;
        void State()
        {
            bool connected = remote != null;
            profileFields.IsEnabled = !busy && !connected;
            connect.IsEnabled = !busy && !connected;
            disconnect.IsEnabled = !busy && connected;
            foreach (var b in new[] {refresh,start,stop,restart,logs}) b.IsEnabled = !busy && connected;
            list.IsEnabled = !busy && connected;
            configure.IsEnabled = !busy && connected && list.SelectedItem is ServerComponentRow { Enabled:true, HasSettings:true };
            toggle.IsEnabled = !busy && connected && list.SelectedItem is ServerComponentRow;
        }
        async Task Refresh()
        {
            if (remote == null) return;
            output.Text = await remote.StatusAsync();
            list.ItemsSource = await remote.ListAsync();
        }
        async Task Run(Func<Task> action)
        {
            if (busy) return;
            busy = true; State();
            try { await action(); }
            catch (Exception ex) { status.Text = ex.Message; }
            finally { busy = false; State(); }
        }
        list.SelectionChanged += (_, _) => State();
        window.Closing += (_, args) => { if (busy) args.Cancel = true; };
        connect.Click += async (_, _) => await Run(async () => {
            var p = new RemoteServerProfile(host.Text.Trim(), user.Text.Trim(), key.Text.Trim(), folder.Text.Trim());
            var candidate = new RemoteServerService(p);
            string current = await candidate.StatusAsync();
            var mods = await candidate.ListAsync();
            remote = candidate;
            output.Text = current;
            list.ItemsSource = mods;
            status.Text = "Connected · " + p.Host;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(profilePath)!);
                File.WriteAllText(profilePath, JsonSerializer.Serialize(p));
            }
            catch (Exception ex) { status.Text += " · Profile not saved: " + ex.Message; }
        });
        disconnect.Click += (_, _) => { remote = null; list.ItemsSource = null; output.Clear(); status.Text = "Not connected"; State(); };
        refresh.Click += async (_, _) => await Run(async () => { await Refresh(); status.Text = "Refreshed"; });
        start.Click += async (_, _) => await Run(async () => { await remote!.StartAsync(); await Refresh(); status.Text = "Start requested; status refreshed"; });
        stop.Click += async (_, _) => {
            if (MessageBox.Show(window,"Stop this remote server? Connected players will be disconnected.","Stop remote server",MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
            await Run(async () => { await remote!.StopAsync(); await Refresh(); status.Text = "Stopped"; });
        };
        restart.Click += async (_, _) => {
            if (MessageBox.Show(window,"Restart the remote game and API? Connected players will be disconnected.","Restart remote server",MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
            await Run(async () => { await remote!.RestartAsync(); await Refresh(); status.Text = "Restart complete"; });
        };
        logs.Click += async (_, _) => await Run(async () => { output.Text = await remote!.LogsAsync(); output.ScrollToEnd(); status.Text = "Latest game/API logs"; });
        toggle.Click += async (_, _) => {
            if (list.SelectedItem is not ServerComponentRow row) return;
            await Run(async () => { status.Text = await remote!.ToggleAsync(row); await Refresh(); });
        };
        configure.Click += async (_, _) => {
            if (list.SelectedItem is not ServerComponentRow row || !row.Enabled) return;
            await Run(async () => {
                var service = remote!;
                var snapshot = await service.ReadAsync(row.FileName);
                var manifest = ServerModSettings.ParseManifestLine(snapshot.Manifest)
                    ?? throw new InvalidOperationException("No valid component settings manifest.");
                var original = ServerModSettings.ParseSettings(manifest, snapshot.Settings);
                ShowServerSettingsDialog(window, manifest, original, async changes => {
                    // Preserve fields not represented by the manifest, as the local editor does.
                    var merged = new System.Collections.Generic.Dictionary<string,JsonElement>(original);
                    foreach (var entry in changes) merged[entry.Key] = entry.Value.Clone();
                    await service.SaveAsync(row.FileName, snapshot, JsonSerializer.Serialize(merged,
                        new JsonSerializerOptions { WriteIndented = true }));
                });
                status.Text = "Settings editor closed";
            });
        };
        State();
        window.ShowDialog();
    }
}
