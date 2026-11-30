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

    private const string RemoteCardKey = "remote:ssh";
    private static string RemoteProfilePath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OrbusRebornManager", "remote-server.json");
    private RemoteServerProfile? ReadRemoteProfile()
    {
        try { return File.Exists(RemoteProfilePath) ? JsonSerializer.Deserialize<RemoteServerProfile>(File.ReadAllText(RemoteProfilePath)) : null; }
        catch { return null; }
    }
    private bool IsRemoteSelected => _selectedServerPath == RemoteCardKey;
    private RemoteServerService RemoteService()
        => new(ReadRemoteProfile() ?? throw new InvalidOperationException("Add your remote server first."));
    private void ShowRemoteServerWindow()
    {
        var saved = ReadRemoteProfile();
        var panel = new DockPanel { Margin = new Thickness(18) };
        var window = new Window {
            Owner = this, Title = "Add / edit remote server", Content = panel,
            Width = 600, Height = 590, MinWidth = 500, MinHeight = 520,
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
        var browse = new Button { Style = (Style)FindResource("PillButton"), Content = "Browse key…", HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0,5,0,4), Padding = new Thickness(10,4,10,4) };
        profileFields.Children.Add(browse);
        browse.Click += (_, _) => {
            try
            {
                var d = new OpenFileDialog { Title = "Select your local private SSH key", Filter = "All files|*.*" };
                if (d.ShowDialog(window) == true) key.Text = d.FileName;
            }
            catch (Exception ex) { MessageBox.Show(window, ex.Message, "Could not select SSH key"); }
        };

        var connect = new Button { Content = "Save and connect", Style = (Style)FindResource("PrimaryButton"), Margin = new Thickness(0,12,0,0) };
        top.Children.Add(connect);
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0,8,0,0) };
        top.Children.Add(status);
        bool busy = false;
        window.Closing += (_, e) => { if (busy) e.Cancel = true; };
        connect.Click += async (_, _) =>
        {
            if (busy) return;
            busy = true; connect.IsEnabled = false; profileFields.IsEnabled = false;
            try
            {
                var p = new RemoteServerProfile(host.Text.Trim(), user.Text.Trim(), key.Text.Trim(), folder.Text.Trim());
                var service = new RemoteServerService(p);
                await service.GetStatusAsync();
                Directory.CreateDirectory(Path.GetDirectoryName(RemoteProfilePath)!);
                string tmp = RemoteProfilePath + ".new";
                File.WriteAllText(tmp, JsonSerializer.Serialize(p));
                File.Move(tmp, RemoteProfilePath, true);
                busy = false;
                window.DialogResult = true;
            }
            catch (Exception ex) { status.Text = ex.Message; }
            finally { busy = false; connect.IsEnabled = true; profileFields.IsEnabled = true; }
        };
        if (window.ShowDialog() == true)
        {
            RefreshServerCards();
            OpenServerDetail(RemoteCardKey, "overview");
        }
    }
}
