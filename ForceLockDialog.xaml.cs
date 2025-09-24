using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;

namespace StackerUI
{
    public partial class ForceLockDialog : Window
    {
        private readonly IReadOnlyList<DriverConfig> drivers;

        public string? SelectedReason { get; private set; } = "Other";
        public string? SelectedDriverId { get; private set; }

        public ForceLockDialog(IEnumerable<DriverConfig> drivers)
        {
            InitializeComponent();
            this.drivers = (drivers ?? Array.Empty<DriverConfig>()).ToList();
            DriverBox.ItemsSource = this.drivers;
        }

        private void Ok_Click(object sender, RoutedEventArgs e)
        {
            if (ReasonBox.SelectedItem is System.Windows.Controls.ComboBoxItem reasonItem)
                SelectedReason = reasonItem.Content?.ToString() ?? "Other";

            if (DriverBox.SelectedItem is DriverConfig driver)
                SelectedDriverId = string.IsNullOrWhiteSpace(driver.id) ? null : driver.id;
            else
                SelectedDriverId = null;

            DialogResult = true;
        }

        private void Cancel_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
        }
    }
}
