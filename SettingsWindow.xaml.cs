using System;
using System.Linq;
using System.Windows;

#nullable enable

namespace StackerUI
{
    public partial class SettingsWindow : Window
    {
        private readonly Config cfg;

        public SettingsWindow(Config cfg)
        {
            InitializeComponent();
            this.cfg = cfg ?? throw new ArgumentNullException(nameof(cfg));
            LoadConfig();
        }

        private void LoadConfig()
        {
            // poll_seconds lives in cfg.api
            PollInterval.Text    = cfg.api.poll_seconds.ToString();
            GraceWindow.Text     = cfg.stacking.disappearance_grace_seconds.ToString();
            MaxStackSize.Text    = cfg.stacking.max_stack_size.ToString();
            FormingWindow.Text   = cfg.stacking.forming_window_minutes.ToString();
            OldestCap.Text       = cfg.stacking.oldest_cap_minutes_when_multi.ToString();
            PrepMinutes.Text     = cfg.stacking.prep_minutes.ToString();
            DeliveryMinutes.Text = cfg.stacking.delivery_minutes.ToString();

            // Drivers list -> simple string names in the UI listbox
            Drivers.Items.Clear();
            foreach (var d in cfg.drivers)
                Drivers.Items.Add(d.name);

            // Optional label to show API summary if you have such a TextBlock
            if (ApiUrl != null)
                ApiUrl.Text = $"{cfg.api.base_url} | scope={cfg.api.scope} | poll={cfg.api.poll_seconds}s";
        }

        private void Save_Click(object sender, RoutedEventArgs e)
        {
            if (int.TryParse(PollInterval.Text, out var pi)) cfg.api.poll_seconds = pi;
            if (int.TryParse(GraceWindow.Text, out var gw)) cfg.stacking.disappearance_grace_seconds = gw;
            if (int.TryParse(MaxStackSize.Text, out var ms)) cfg.stacking.max_stack_size = ms;
            if (int.TryParse(FormingWindow.Text, out var fw)) cfg.stacking.forming_window_minutes = fw;
            if (int.TryParse(OldestCap.Text, out var oc)) cfg.stacking.oldest_cap_minutes_when_multi = oc;
            if (int.TryParse(PrepMinutes.Text, out var pm)) cfg.stacking.prep_minutes = pm;
            if (int.TryParse(DeliveryMinutes.Text, out var dm)) cfg.stacking.delivery_minutes = dm;

            // Rewrite cfg.drivers from the UI names (preserve ids where possible)
            var existingByName = cfg.drivers.ToDictionary(d => d.name ?? string.Empty, d => d, StringComparer.OrdinalIgnoreCase);
            var newList = Drivers.Items.Cast<object>()
                                       .Select(x => x?.ToString() ?? string.Empty)
                                       .Where(n => !string.IsNullOrWhiteSpace(n))
                                       .Select(n =>
                                       {
                                           if (existingByName.TryGetValue(n, out var d)) return d;
                                           return new DriverConfig { id = Guid.NewGuid().ToString("N"), name = n };
                                       })
                                       .ToList();
            cfg.drivers.Clear();
            cfg.drivers.AddRange(newList);

            DialogResult = true;
            Close();
        }

        private void Cancel_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }

        private void AddDriver_Click(object sender, RoutedEventArgs e)
        {
            var name = (AddDriverName?.Text ?? string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(name)) return;
            if (!Drivers.Items.Cast<object>().Any(x => string.Equals(x?.ToString(), name, StringComparison.OrdinalIgnoreCase)))
                Drivers.Items.Add(name);
            if (AddDriverName != null)
                AddDriverName.Text = string.Empty;
        }

        private void RemoveDriver_Click(object sender, RoutedEventArgs e)
        {
            if (Drivers.SelectedItem != null)
                Drivers.Items.Remove(Drivers.SelectedItem);
        }

        private void TestApi_Click(object sender, RoutedEventArgs e)
        {
            MessageBox.Show("API test not implemented in settings window.\nUse main app for live API checks.",
                            "Info", MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }
}
