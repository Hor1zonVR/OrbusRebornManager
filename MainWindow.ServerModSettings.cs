using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;
using System.Windows;
using System.Threading.Tasks;
using System.Windows.Controls;

namespace OrbusRebornManager;

public partial class MainWindow
{
    private async void ConfigureServerComponent_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: ServerComponentRow row } || !row.Enabled) return;
        if (IsRemoteSelected)
        {
            try
            {
                var service = RemoteService();
                var snapshot = await service.ReadAsync(row.FileName);
                if (!IsRemoteSelected) return;
                var manifest = ServerModSettings.ParseManifestLine(snapshot.Manifest) ?? throw new InvalidOperationException("No valid settings manifest.");
                var original = ServerModSettings.ParseSettings(manifest, snapshot.Settings);
                ShowServerSettingsDialog(this, manifest, original, async changes =>
                {
                    var merged = new Dictionary<string, JsonElement>(original);
                    foreach (var entry in changes) merged[entry.Key] = entry.Value.Clone();
                    await service.SaveAsync(row.FileName, snapshot, JsonSerializer.Serialize(merged, new JsonSerializerOptions { WriteIndented = true }));
                });
            }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, "Remote server mod settings"); }
            return;
        }
        string? folder = ServerFolder();
        if (folder == null) return;
        try
        {
            var manifest = ServerModSettings.ReadManifest(folder, row.FileName);
            if (manifest == null) throw new InvalidOperationException("This component has no configuration manifest.");
            var original = ServerModSettings.Load(folder, manifest);
            ShowServerSettingsDialog(this, manifest, original, changes =>
            {
                ServerModSettings.Save(folder, row.FileName, manifest, original, changes);
                return Task.CompletedTask;
            });
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Server mod settings"); }
    }

    private void ShowServerSettingsDialog(Window owner, ServerModManifest manifest,
        Dictionary<string, JsonElement> original, Func<Dictionary<string, JsonElement>, Task> persist)
    {
            var inputs = new Dictionary<string, Func<JsonElement>>();
            var root = new DockPanel { Margin = new Thickness(20) };
            var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            DockPanel.SetDock(actions, Dock.Bottom);
            root.Children.Add(actions);
            var status = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 12, 0, 8) };
            DockPanel.SetDock(status, Dock.Bottom);
            root.Children.Add(status);
            var content = new StackPanel();
            root.Children.Add(new ScrollViewer { Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
            var dialog = new Window
            {
                Owner = owner, Title = manifest.Name + " — Server settings",
                Width = 560, Height = 610, MinWidth = 420, MinHeight = 340,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Background = Background, Foreground = Foreground, FontFamily = FontFamily,
                Content = root
            };
            content.Children.Add(new TextBlock { Text = manifest.Name, FontSize = 22, FontWeight = FontWeights.SemiBold });
            content.Children.Add(new TextBlock { Text = manifest.Description, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 12) });
            content.Children.Add(new TextBlock { Text = "Administrator settings · applies to the selected private server.", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 12) });
            foreach (var setting in manifest.AdminSettings)
            {
                var section = new StackPanel { Margin = new Thickness(0, 0, 0, 18) };
                content.Children.Add(section);
                section.Children.Add(new TextBlock { Text = setting.Label, FontWeight = FontWeights.SemiBold });
                section.Children.Add(new TextBlock { Text = setting.Description + (setting.RequiresRestart ? " (Restart required.)" : " (Read live by the mod.)"),
                    TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 6) });
                var current = original[setting.Id];
                if (setting.Type == "boolean")
                {
                    var check = new CheckBox { IsChecked = current.GetBoolean(), Content = "Enabled", Foreground = Foreground };
                    section.Children.Add(check);
                    inputs.Add(setting.Id, () => JsonSerializer.SerializeToElement(check.IsChecked == true));
                }
                else if (setting.Type == "enum")
                {
                    var combo = new ComboBox { ItemsSource = setting.Options, SelectedItem = current.GetString(), MaxWidth = 260, HorizontalAlignment = HorizontalAlignment.Left };
                    section.Children.Add(combo);
                    inputs.Add(setting.Id, () => JsonSerializer.SerializeToElement(combo.SelectedItem as string));
                }
                else
                {
                    var box = new TextBox { Text = current.GetRawText(), Width = 160, HorizontalAlignment = HorizontalAlignment.Left };
                    section.Children.Add(box);
                    section.Children.Add(new TextBlock { Text = $"Range: {setting.Min} – {setting.Max}", Margin = new Thickness(0, 4, 0, 0) });
                    inputs.Add(setting.Id, () => setting.Type == "integer"
                        ? JsonSerializer.SerializeToElement(int.Parse(box.Text, NumberStyles.Integer, CultureInfo.InvariantCulture))
                        : JsonSerializer.SerializeToElement(double.Parse(box.Text, NumberStyles.Float, CultureInfo.InvariantCulture)));
                }
            }
            var cancel = new Button { Style = (Style)FindResource("PillButton"), Content = "Cancel", Padding = new Thickness(15, 8, 15, 8), IsCancel = true };
            var save = new Button { Style = (Style)FindResource("PrimaryButton"), Content = "Save settings", Padding = new Thickness(15, 8, 15, 8), Margin = new Thickness(10, 0, 0, 0), IsDefault = true };
            actions.Children.Add(cancel);
            actions.Children.Add(save);
            save.Click += async (_, _) =>
            {
                try
                {
                    var changes = new Dictionary<string, JsonElement>();
                    bool restart = false;
                    foreach (var setting in manifest.AdminSettings)
                    {
                        var value = inputs[setting.Id]();
                        ServerModSettings.Validate(setting, value);
                        changes.Add(setting.Id, value);
                        if (setting.RequiresRestart && value.GetRawText() != original[setting.Id].GetRawText()) restart = true;
                    }
                    save.IsEnabled = false;
                    cancel.IsEnabled = false;
                    await persist(changes);
                    Log(manifest.Name + " settings saved. " + (restart ? "Restart game to apply." : "Runtime application depends on the mod."));
                    dialog.DialogResult = true;
                }
                catch (Exception ex) { status.Text = ex.Message; }
                finally { save.IsEnabled = true; cancel.IsEnabled = true; }
            };
            dialog.Closing += (_, e) => { if (!save.IsEnabled && dialog.DialogResult != true) e.Cancel = true; };
            dialog.ShowDialog();
    }
}
