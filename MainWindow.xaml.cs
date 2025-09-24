using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Windows;
using System.Windows.Threading;
using System.Windows.Media.Imaging;

#nullable enable

namespace StackerUI
{
    public partial class MainWindow : Window
    {
        private readonly Config _cfg;
        private readonly StackingEngine _engine;
        private readonly ApiClient _api;
        private readonly DispatcherTimer _uiTimer = new() { Interval = TimeSpan.FromSeconds(1) };
        private readonly DispatcherTimer _pollTimer;
        private DateTime? _lastInboxUpdateLocal;
        private string _statusMessage = "Initializing...";

        public MainWindow()
        {
            InitializeComponent();

            var cfgPath = Path.Combine(AppContext.BaseDirectory, "config.json");
            if (!File.Exists(cfgPath))
            {
                MessageBox.Show($"Missing config.json at {cfgPath}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
                Application.Current.Shutdown();
                return;
            }

            _cfg = JsonSerializer.Deserialize<Config>(File.ReadAllText(cfgPath), new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true
            }) ?? new Config();

            HeaderTitle.Text = string.IsNullOrWhiteSpace(_cfg.restaurant.name)
                ? "StackerUI - PitMaster"
                : $"{_cfg.restaurant.name} - PitMaster";
            ClockText.Text = DateTime.Now.ToString("HH:mm:ss");
            _statusMessage = "Connecting...";
            StatusText.Text = _statusMessage;

            _engine = new StackingEngine(_cfg);
            _engine.Changed += Engine_Changed;

            _api = new ApiClient(_cfg);

            LoadWatermark();

            _uiTimer.Tick += (_, __) =>
            {
                var scheduledForUi = _engine.GetScheduledForUi();
                foreach (var entry in scheduledForUi)
                {
                    entry.Order.PromoteAtUtc = entry.Order.PromoteAtUtc;
                }

                ActiveStacksItems.ItemsSource = _engine.GetActiveStacksForUi();
                ScheduledItems.ItemsSource = scheduledForUi;

                ClockText.Text = DateTime.Now.ToString("HH:mm:ss");
                StatusText.Text = _statusMessage;
            };
            _uiTimer.Start();

            _pollTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(Math.Max(2, _cfg.api.poll_seconds))
            };
            _pollTimer.Tick += async (_, __) =>
            {
                try
                {
                    var deliveries = await _api.GetRecentCourierDeliveriesAsync();
                    _engine.Ingest(deliveries ?? Array.Empty<DeliveryRaw>());

                    _lastInboxUpdateLocal = DateTime.Now;
                    _statusMessage = $"Connected - inbox updated {_lastInboxUpdateLocal.Value:HH:mm:ss}";
                    StatusText.Text = _statusMessage;
                }
                catch (Exception ex)
                {
                    Console.WriteLine(ex);
                    _statusMessage = $"Error - {ex.Message}";
                    StatusText.Text = _statusMessage;
                }
            };
            _pollTimer.Start();

            ActiveStacksItems.ItemsSource = _engine.GetActiveStacksForUi();
            ScheduledItems.ItemsSource = _engine.GetScheduledForUi();
        }

        private void Engine_Changed()
        {
            // The timer tick will refresh the UI shortly.
        }

        private async void RefreshBtn_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var deliveries = await _api.GetRecentCourierDeliveriesAsync();
                _engine.Ingest(deliveries ?? Array.Empty<DeliveryRaw>());

                _lastInboxUpdateLocal = DateTime.Now;
                _statusMessage = $"Connected - inbox updated {_lastInboxUpdateLocal.Value:HH:mm:ss}";
                StatusText.Text = _statusMessage;
            }
            catch (Exception ex)
            {
                _statusMessage = $"Error - {ex.Message}";
                StatusText.Text = _statusMessage;
                MessageBox.Show(ex.Message, "Refresh failed", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void SettingsBtn_Click(object sender, RoutedEventArgs e)
        {
            var w = new SettingsWindow(_cfg);
            if (w.ShowDialog() == true)
            {
                _pollTimer.Interval = TimeSpan.FromSeconds(Math.Max(2, _cfg.api.poll_seconds));

                HeaderTitle.Text = string.IsNullOrWhiteSpace(_cfg.restaurant.name)
                    ? "StackerUI - PitMaster"
                    : $"{_cfg.restaurant.name} - PitMaster";

                var cfgPath = Path.Combine(AppContext.BaseDirectory, "config.json");
                File.WriteAllText(cfgPath, JsonSerializer.Serialize(_cfg, new JsonSerializerOptions { WriteIndented = true }));
            }
        }
        private void LoadWatermark()
        {
            try
            {
                var searchPaths = new[]
                {
                    Path.Combine(AppContext.BaseDirectory, "assets", "PitStopLogo.png"),
                    Path.Combine(AppContext.BaseDirectory, "assets", "pit_stop_logo.png"),
                    Path.Combine(AppContext.BaseDirectory, "assets", "pit-stop-logo.png"),
                    Path.Combine(AppContext.BaseDirectory, "PitStopLogo.png"),
                    Path.Combine(AppContext.BaseDirectory, "pit_stop_logo.png"),
                    Path.Combine(AppContext.BaseDirectory, "pit-stop-logo.png")
                };

                foreach (var path in searchPaths)
                {
                    if (!File.Exists(path))
                        continue;

                    var bitmap = new BitmapImage();
                    bitmap.BeginInit();
                    bitmap.UriSource = new Uri(path, UriKind.Absolute);
                    bitmap.CacheOption = BitmapCacheOption.OnLoad;
                    bitmap.EndInit();
                    bitmap.Freeze();

                    WatermarkImage.Source = bitmap;
                    WatermarkImage.Visibility = Visibility.Visible;
                    return;
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Failed to load watermark: {ex.Message}");
            }
        }
        private void ForceLock_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not System.Windows.Controls.Button btn) return;
            var stackId = btn.Tag as string;
            if (string.IsNullOrWhiteSpace(stackId)) return;

            var wasPollRunning = _pollTimer.IsEnabled;
            var wasUiTimerRunning = _uiTimer.IsEnabled;
            if (wasPollRunning) _pollTimer.Stop();
            if (wasUiTimerRunning) _uiTimer.Stop();

            try
            {
                var dialog = new ForceLockDialog(_cfg.drivers);
                if (dialog.ShowDialog() == true)
                {
                    var chosenDriverId = dialog.SelectedDriverId;
                    var reason = dialog.SelectedReason ?? "forced";
                    _engine.ForceLock(stackId, chosenDriverId, reason);

                    ActiveStacksItems.ItemsSource = _engine.GetActiveStacksForUi();
                    ScheduledItems.ItemsSource = _engine.GetScheduledForUi();
                }
            }
            finally
            {
                if (wasUiTimerRunning) _uiTimer.Start();
                if (wasPollRunning) _pollTimer.Start();
            }
        }
    }
}





