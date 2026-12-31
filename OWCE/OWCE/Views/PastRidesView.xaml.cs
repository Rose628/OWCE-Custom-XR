using CommunityToolkit.Mvvm.Input;
using OWCE.Extensions;
using OWCE.Protobuf;
using System.IO;
using System.Linq;

namespace OWCE.Views
{
    // AI-assisted enhancement for OWCE Custom XR; upstream license and credits retained.
    public partial class PastRidesView : ContentView
    {
        public ObservableRangeCollection<Ride> Rides { get; } = new ObservableRangeCollection<Ride>();
        AsyncRelayCommand<Ride> _rideSelectedCommand;
        public AsyncRelayCommand<Ride> RideSelectedCommand => _rideSelectedCommand ??= new AsyncRelayCommand<Ride>(RideSelected);
        AsyncRelayCommand<Ride> _deleteRideCommand;
        public AsyncRelayCommand<Ride> DeleteRideCommand => _deleteRideCommand ??= new AsyncRelayCommand<Ride>(DeleteRide);
        AsyncRelayCommand<Ride> _renameRideCommand;
        public AsyncRelayCommand<Ride> RenameRideCommand => _renameRideCommand ??= new AsyncRelayCommand<Ride>(RenameRide);

        public PastRidesView()
        {
            InitializeComponent();
            BindingContext = this;
            Refresh();
        }

        public void Refresh()
        {
            var rides = Database.Connection.Table<Ride>().OrderByDescending(r => r.StartTime).ToList();
            Rides.Clear();
            Rides.AddRange(rides);
        }

        static Page CurrentPage => App.Current.RootPage;
        sealed class Summary
        {
            public int Samples, SpeedSamples, OdometerSamples;
            public int? FirstBattery, LastBattery, FirstOdometer, LastOdometer;
            public int MaxRpm;
            public bool Incomplete, Reset;
        }

        static Summary ReadSummary(Ride ride, string file)
        {
            var s = new Summary();
            // Initial snapshots use DateTime ticks in legacy OWCE; ongoing samples use Unix milliseconds.
            var start = ride.StartTimestamp * 1000L;
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            var limit = stream.Length;
            while (stream.Position < limit)
            {
                OWBoardEvent e;
                try { e = OWBoardEvent.Parser.ParseDelimitedFrom(stream); }
                catch (Exception) { s.Incomplete = true; break; }
                if (e == null) break;
                if (e.Timestamp > 100000000000000L || e.Timestamp < start) continue;
                s.Samples++;
                if (e.Data.Length != 2) continue;
                var value = e.Data[0] | (e.Data[1] << 8);
                if (string.Equals(e.Uuid, OWBoard.RpmUUID, StringComparison.OrdinalIgnoreCase))
                {
                    s.SpeedSamples++;
                    s.MaxRpm = Math.Max(s.MaxRpm, value);
                }
                else if (string.Equals(e.Uuid, OWBoard.TripOdometerUUID, StringComparison.OrdinalIgnoreCase))
                {
                    if (s.LastOdometer.HasValue && value < s.LastOdometer.Value) s.Reset = true;
                    s.FirstOdometer ??= value;
                    s.LastOdometer = value;
                    s.OdometerSamples++;
                }
                else if (string.Equals(e.Uuid, OWBoard.BatteryPercentUUID, StringComparison.OrdinalIgnoreCase))
                {
                    var percent = e.Data[0] > 0 ? e.Data[0] : e.Data[1];
                    if (percent <= 100) { s.FirstBattery ??= percent; s.LastBattery = percent; }
                }
            }
            return s;
        }

        async Task RideSelected(Ride ride)
        {
            if (ride == null) return;
            try
            {
                var path = Path.Combine(App.Current.LogsDirectory, Path.GetFileName(ride.DataFileName ?? string.Empty));
                if (string.IsNullOrEmpty(ride.DataFileName) || !File.Exists(path))
                {
                    await CurrentPage.DisplayAlertAsync("No recorded samples", "This ride has no saved log yet. Finish recording first.", "OK");
                    return;
                }
                var summary = await Task.Run(() => ReadSummary(ride, path));
                var page = new ContentPage();
                page.SetDynamicResource(VisualElement.BackgroundColorProperty, "BackgroundColor");
                var layout = new VerticalStackLayout { Padding = new Thickness(24, 32), Spacing = 14 };
                void AddLabel(string value, int size = 18, bool bold = false)
                {
                    var label = new Label { Text = value, FontSize = size, FontAttributes = bold ? FontAttributes.Bold : FontAttributes.None };
                    label.SetDynamicResource(Label.TextColorProperty, "OnBackgroundColor");
                    layout.Children.Add(label);
                }
                AddLabel(ride.Name ?? "Recorded ride", 30, true);
                AddLabel(ride.StartTime.ToString("g"), 15);
                var elapsed = ride.EndTime != DateTime.MaxValue && ride.EndTime >= ride.StartTime ? ride.EndTime - ride.StartTime : TimeSpan.Zero;
                AddLabel(elapsed > TimeSpan.Zero ? "Duration: " + elapsed.ToString("g") : "Duration: not available");
                var metric = App.Current.MetricDisplay;
                var unit = metric ? "km" : "mi";
                var speedUnit = metric ? "km/h" : "mph";
                // Same nominal wheel circumference used by OWCE's existing converters.
                double? distance = summary.OdometerSamples >= 2 && !summary.Reset ? (summary.LastOdometer.Value - summary.FirstOdometer.Value) * 0.00091766 * (metric ? 1 : 0.621371) : null;
                AddLabel(distance.HasValue ? $"Recorded distance: {distance:F2} {unit}" : "Recorded distance: not available");
                AddLabel(summary.SpeedSamples > 0 ? $"Peak sampled speed: {summary.MaxRpm * 0.91766 * 0.06 * (metric ? 1 : 0.621371):F1} {speedUnit}" : "Peak sampled speed: not available");
                AddLabel(distance.HasValue && elapsed.TotalHours > 0 ? $"Average over elapsed time: {distance.Value / elapsed.TotalHours:F1} {speedUnit}" : "Average speed: not available");
                AddLabel(summary.FirstBattery.HasValue ? $"Battery: {summary.FirstBattery}% → {summary.LastBattery}% (net {summary.FirstBattery - summary.LastBattery} percentage points)" : "Battery: not available");
                AddLabel($"Recorded events: {summary.Samples:N0}", 15);
                if (summary.Incomplete) AddLabel("This log has incomplete data. Only readable samples are shown.", 14);
                AddLabel("GPS route recording is not implemented in this build. Distance and speed are board estimates; missing samples cannot be recovered.", 14);
                var export = new Button { Text = "Export original ride log" };
                export.Clicked += async (_, _) => await Share.RequestAsync(new ShareFileRequest { Title = "Recorded ride", File = new ShareFile(path) });
                layout.Children.Add(export);
                var close = new Button { Text = "Close" };
                close.Clicked += async (_, _) => await page.Navigation.PopModalAsync();
                layout.Children.Add(close);
                page.Content = new ScrollView { Content = layout };
                await CurrentPage.Navigation.PushModalAsync(page);
            }
            catch (Exception)
            {
                await CurrentPage.DisplayAlertAsync("Unable to read ride", "The saved ride file could not be opened. Your original data has not been changed.", "OK");
            }
        }

        async Task DeleteRide(Ride ride)
        {
            if (await CurrentPage.DisplayAlertAsync("Delete Ride", $"Are you sure you want to delete the ride \"{ride.Name}\"?", "Delete", "Cancel"))
            {
                Database.Connection.Delete(ride);
                Rides.Remove(ride);
            }
        }
        async Task RenameRide(Ride ride)
        {
            var name = await CurrentPage.DisplayPromptAsync("Rename Ride", "What would you like to rename this ride to?", "Save", initialValue: ride.Name);
            if (!string.IsNullOrWhiteSpace(name)) { ride.Name = name; ride.Save(); }
            else if (name != null) await CurrentPage.DisplayAlertAsync("Error", "Invalid ride name.", "OK");
        }
    }
}
