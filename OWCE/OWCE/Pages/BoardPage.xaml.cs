using CommunityToolkit.Mvvm.Messaging;
using System;
using System.Collections.Generic;
using System.Net;
using System.IO;
using System.Threading.Tasks;
using OWCE.Pages.Popup;
using Mopups.Services;
using System.Linq;
using OWCE.Views;
using OWCE.DependencyInterfaces;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace OWCE.Pages
{
    public partial class BoardPage : BaseContentPage
    {
        ConnectingAlert _reconnectingAlert;


        public OWBoard Board { get; private set; }
        /*
        public string SpeedHeader
        {
            get
            {
                var unit = App.Current.MetricDisplay ? "km/h" : "mph";
                return unit; // return $"Speed ({unit})";
            }
        }*/

        private bool _initialSubscirbe = false;

        IAsyncRelayCommand _startRecordRideCommand = null;
        public IAsyncRelayCommand StartRecordRideCommand => _startRecordRideCommand ??= new AsyncRelayCommand(StartRecordingAsync);

        IAsyncRelayCommand _editPanelsCommand = null;
        public IAsyncRelayCommand EditPanelsCommand => _editPanelsCommand ??= new AsyncRelayCommand(EditPanelsAsync);

        IAsyncRelayCommand _stopRecordRideCommand = null;
        public IAsyncRelayCommand StopRecordRideCommand => _stopRecordRideCommand ??= new AsyncRelayCommand(StopRecordingAsync);



        public BoardPage(OWBoard board) : base()
        {
            Board = board;

            InitializeComponent();
            BindingContext = board;
            RemoveBinding(TitleProperty);
            Title = BoardNicknames.DisplayName(Board);
            var nicknameButton = new Button { Text = "Board nickname" };
            nicknameButton.Clicked += async (_, _) => await RenameBoardAsync();
            ActionsStack.Children.Insert(0, nicknameButton);

            SetupPanels();

            AppVersionLabel.Text = $"{AppInfo.Current.VersionString} (build {AppInfo.Current.BuildString})";

            // TODO: Fix ImperialSwitch.IsToggled = !App.Current.MetricDisplay;


            Board.Init();
            // I really don't like this.
            _ = Board.SubscribeToBLE();

            App.Current.OWBLE.BoardDisconnected += OWBLE_BoardDisconnected;
            App.Current.OWBLE.BoardReconnecting += OWBLE_BoardReconnecting;
            App.Current.OWBLE.BoardReconnected += OWBLE_BoardReconnected;

            // Shift title to the right.
            var titleLabel = GetTitleLabel();
            titleLabel.HorizontalOptions = LayoutOptions.Start;
            titleLabel.Margin = new Thickness(48, 0, 0, 0);
            titleLabel.MaximumWidthRequest = 110;
            titleLabel.LineBreakMode = LineBreakMode.TailTruncation;
            SetupStatusBadge();


            // The bottom bar switches between the dashboard, the actions and the settings.
            Nav.AddItem("Actions", Icons.Bolt, NavPopStyle.Wiggle);
            Nav.AddItem("Dashboard", Icons.Dashboard);
            Nav.AddItem("Settings", Icons.Settings, NavPopStyle.Spin);
            Nav.Attach(Pager);
            Pager.Select(1);
            _tab = 1;
            Pager.TabSelected += (index, fromDrag) =>
            {
                _tab = index;
                if (index == 2)
                {
                    EnsureSettings();
                }

                // Tapping a tab makes its contents spring in as the screen slides across. (A drag has already
                // shown the page, so it is left alone.)
                if (fromDrag == false)
                {
                    if (index == 0)
                    {
                        Motion.StaggerIn(new VisualElement[] { ActionsTitle }.Concat(ActionsStack.Children.OfType<VisualElement>()).Append(DisconnectButton), 60, 32);
                    }
                    else if (index == 1)
                    {
                        Panels.PlayEntrance();
                    }
                    else
                    {
                        EnsureSettings().PlayEntrance();
                    }
                }
            };
            ActionsView.BindingContext = this;

        }

        // AI-assisted Beta 5: display-only diagnostic badge and observed charge-rate ETA.
        Button _statusBadge;
        Microsoft.Maui.Dispatching.IDispatcherTimer _statusTimer;
        volatile bool _diagnosticConnected = true;
        int? _chargeStartPercent;
        int? _chargeLastPercent;
        long _chargeStartTick;
        long _chargeLastIncreaseTick;
        double? _chargeMinutes;
        long _lastCacheTick;
        int? _lastCachedBattery;
        string _statusDetails = "Waiting for board telemetry.";

        void SetupStatusBadge()
        {
            _statusBadge = new Button { Text = "Awaiting data", FontSize = 11, CornerRadius = 16,
                HeightRequest = 34, Padding = new Thickness(10, 0), TextColor = Microsoft.Maui.Graphics.Colors.White,
                BackgroundColor = Microsoft.Maui.Graphics.Color.FromArgb("#454545") };
            _statusBadge.Clicked += async (_, _) => await ShowDiagnosticsAsync();
            SetCenterContent(_statusBadge);
            _statusBadge.HorizontalOptions = LayoutOptions.End;
            _statusBadge.Margin = new Thickness(0, 0, 10, 0);
            _statusTimer = Dispatcher.CreateTimer();
            _statusTimer.Interval = TimeSpan.FromMilliseconds(500);
            _statusTimer.Tick += (_, _) => RefreshStatusBadge();
        }

        void ResetChargeEstimate()
        {
            _chargeStartPercent = null;
            _chargeLastPercent = null;
            _chargeMinutes = null;
            _chargeStartTick = 0;
            _chargeLastIncreaseTick = 0;
        }

        string EstimateCharge(bool charging, int? percent, long now)
        {
            if (!charging || !percent.HasValue) { ResetChargeEstimate(); return "Unavailable"; }
            int value = percent.Value;
            if (value == 100) { ResetChargeEstimate(); return "Board reports 100%; charger/balancing may continue"; }
            if (!_chargeStartPercent.HasValue || value < _chargeLastPercent.GetValueOrDefault())
            {
                ResetChargeEstimate();
                _chargeStartPercent = _chargeLastPercent = value;
                _chargeStartTick = _chargeLastIncreaseTick = now;
            }
            if (value > _chargeLastPercent.GetValueOrDefault())
            {
                _chargeLastPercent = value;
                _chargeLastIncreaseTick = now;
                double elapsed = (now - _chargeStartTick) / 60000.0;
                int gain = value - _chargeStartPercent.Value;
                if (elapsed >= 2 && gain >= 2)
                    {
                    double estimate = (100 - value) * elapsed / gain;
                    _chargeMinutes = estimate <= 1440 ? estimate : null;
                }
            }
            if (now - _chargeLastIncreaseTick > 600000)
            {
                ResetChargeEstimate();
                return "Calculating… (waiting for battery percentage changes)";
            }
            if (!_chargeMinutes.HasValue) return "Calculating…";
            int minutes = Math.Max(1, (int)Math.Ceiling(_chargeMinutes.Value - (now - _chargeLastIncreaseTick) / 60000.0));
            return $"About {minutes} min; around {DateTime.Now.AddMinutes(minutes):h:mm tt} (estimated battery 100%)";
        }

        static string FaultMeaning(int code) => code switch
        {
            0 => "No numeric fault reported",
            1 or 2 => "Low battery",
            3 => "Overcharge warning",
            4 => "Startup orientation",
            6 => "Motor stall",
            7 => "Controller temperature",
            9 => "Accelerometer",
            10 => "Controller fault",
            11 => "Hall sensor fault",
            13 or 14 => "Overcurrent",
            15 => "Footpad at startup",
            16 => "Hardware check",
            17 => "Battery temperature",
            18 => "Motor temperature",
            21 => "Charger connected",
            _ => "Unknown controller code; check the board's blink code and manual"
        };

        void RefreshStatusBadge()
        {
            if (_statusBadge == null) return;
            var snapshot = Board.GetDiagnostics();
            var samples = snapshot.Samples;
            long now = Environment.TickCount64;
            var status = samples.GetValueOrDefault(OWBoard.StatusErrorUUID);
            var rpm = samples.GetValueOrDefault(OWBoard.RpmUUID);
            var battery = samples.GetValueOrDefault(OWBoard.BatteryPercentUUID);
            bool linkFresh = _diagnosticConnected && samples.Values.Any(x => now - x.Tick <= 15000);
            bool supported = Board.HardwareRevision == 4209 && Board.FirmwareRevision == 4134;
            bool known = linkFresh && supported && status != null;
            bool recentStatus = known && now - status.Tick <= 30000;
            int flags = known ? status.Raw >> 8 : 0;
            int code = known ? status.Raw & 255 : 0;
            bool charging = known && (code == 21 || (flags & 32) != 0) && (code == 0 || code == 21);
            bool fault = known && code != 0 && code != 21;
            int? signedRpm = rpm == null || !linkFresh || now - rpm.Tick > 15000 ? null : (short)rpm.Raw;
            int? percent = battery == null || !linkFresh ? null : (battery.Raw & 255) != 0 ? battery.Raw & 255 : battery.Raw >> 8;
            if (percent > 100) percent = null;
            string eta = EstimateCharge(charging && recentStatus && battery != null && now - battery.Tick <= 600000, percent, now);
            // Use movement magnitude only; direction and individual pad flags are unverified on this XR.
            bool rpmFresh = signedRpm.HasValue && now - rpm.Tick <= 2000 && Math.Abs(signedRpm.Value) <= 2000;
            bool riderDetected = known && (flags & 1) != 0;
            string label;
            if (!_diagnosticConnected) label = "Disconnected";
            else if (!linkFresh) label = "Awaiting data";
            else if (!supported) label = "Status unsupported";
            else if (!known) label = "Awaiting status";
            else if (fault) label = $"Fault {code}";
            else if (charging && recentStatus) label = percent == 100 ? "Charging · 100%" : _chargeMinutes.HasValue ? $"Charging · {Math.Max(1, (int)Math.Ceiling(_chargeMinutes.Value - (now - _chargeLastIncreaseTick) / 60000.0))}m" : "Charging · ETA…";
            else if (!recentStatus) label = "Status not recent";
            else if (!rpmFresh) label = riderDetected ? "Rider detected" : "Standby";
            else if (signedRpm.Value != 0) label = "Sending it!";
            else if (riderDetected) label = "Ready for dismount";
            else label = "Ready to Send🤙🏻";
            _statusBadge.Text = label;
            _statusBadge.BackgroundColor = Microsoft.Maui.Graphics.Color.FromArgb(fault ? "#AA3030" : charging && recentStatus ? "#216EAB" : label == "Ready to Send🤙🏻" || label == "Sending it!" ? "#237646" : "#505050");
            var lines = new List<string> { $"Status: {label}", $"Board: {BoardNicknames.DisplayName(Board)}", $"Hardware {Board.HardwareRevision} / firmware {Board.FirmwareRevision}",
                "Experimental, read-only community protocol. Not a ride-safety indicator. Individual pad indicators and direction have been removed; the raw status remains for troubleshooting. Ready for dismount means the latest RPM is zero and the rider flag is set, not that dismounting is safe.",
                known ? $"Last reported status: {status.At.ToLocalTime():g} | raw 0x{status.Raw:X4}; flags 0x{flags:X2}" : "Status: no supported current sample",
                known ? $"Reported code {code}: {FaultMeaning(code)}" : "Numeric fault code: unknown",
                known ? $"Rider: {((flags & 1) != 0 ? "detected" : "not detected")}" : "Rider status: unavailable",
                $"Signed RPM (unverified): {signedRpm?.ToString() ?? "unavailable"}", $"Battery: {(percent.HasValue ? percent.Value + "%" : "unavailable")}", $"Charge ETA: {eta}" };
            if (samples.TryGetValue(OWBoard.CurrentAmpsUUID, out var amps) && linkFresh && now - amps.Tick <= 15000 && supported)
                lines.Add($"Reported board current: {(short)amps.Raw * 0.002:F2} A (sign/charging semantics unverified)");
            if (samples.TryGetValue(OWBoard.TemperatureUUID, out var temp) && linkFresh)
                lines.Add($"Last temperatures: motor {temp.Raw & 255} °C, controller {temp.Raw >> 8} °C");
            if (samples.TryGetValue(OWBoard.BatteryTemperatureUUID, out var bt) && linkFresh)
                lines.Add($"Last battery temperature: {bt.Raw & 255} °C");
            if (samples.TryGetValue(OWBoard.LastErrorCodeUUID, out var last)) lines.Add($"Historical last-error characteristic (raw): 0x{last.Raw:X4}; not an active fault");
            if (supported && linkFresh && snapshot.Cells.Count > 0)
            {
                lines.Add($"Last sampled cells ({snapshot.Cells.Count}/15): " + string.Join(", ", snapshot.Cells.OrderBy(x => x.Key).Select(x => $"{x.Key + 1}: {(x.Value.Raw & 255) * 0.02:F2} V")));
            }
            else lines.Add("Cell voltages: unavailable");
            lines.Add("Session fault history (last 50 transitions; not a controller log):");
            if (snapshot.Faults.Length == 0) lines.Add("No numeric fault transitions captured.");
            foreach (var f in snapshot.Faults.Reverse()) lines.Add($"{f.At.ToLocalTime():g}: code {f.Raw & 255}, {FaultMeaning(f.Raw & 255)}");
            lines.Add("If the board indicates a fault, stop safely and consult the board's own indicators and manual. A 100% estimate is not a charger shutoff or balance indication.");
            _statusDetails = string.Join("\n\n", lines);
            // AI-assisted: keep a timestamped, local offline snapshot, never a live safety state.
            if (linkFresh && battery != null && percent.HasValue && now - battery.Tick <= 600000 &&
                (_lastCachedBattery != percent || now - _lastCacheTick >= 10000))
            {
                _lastCacheTick = now;
                _lastCachedBattery = percent;
                string Sample(string uuid, Func<ushort, string> format) => samples.TryGetValue(uuid, out var v) ? $"{format(v.Raw)} (sampled {v.At.ToLocalTime():g})" : "Unavailable";
                var saved = new List<string> {
                    $"{BoardNicknames.DisplayName(Board)} — {percent}% battery",
                    $"Offline snapshot saved {DateTime.Now:g}. Battery sampled {battery.At.ToLocalTime():g}.",
                    $"Battery: {percent}% (last reported, not current)",
                    $"Pack voltage: {Sample(OWBoard.BatteryVoltageUUID, v => (v * 0.1).ToString("F1") + " V")}",
                    $"Board current: {Sample(OWBoard.CurrentAmpsUUID, v => ((short)v * 0.002).ToString("F2") + " A")}",
                    $"Motor temperature: {Sample(OWBoard.TemperatureUUID, v => (v & 255) + " °C")}",
                    $"Controller temperature: {Sample(OWBoard.TemperatureUUID, v => (v >> 8) + " °C")}",
                    $"Battery temperature: {Sample(OWBoard.BatteryTemperatureUUID, v => (v & 255) + " °C")}",
                    $"Trip energy used: {Sample(OWBoard.TripAmpHoursUUID, v => (v * 0.00018).ToString("F3") + " Ah")}",
                    $"Trip regeneration: {Sample(OWBoard.TripRegenAmpHoursUUID, v => (v * 0.00018).ToString("F3") + " Ah")}",
                    $"Hardware {Board.HardwareRevision} / Firmware {Board.FirmwareRevision}",
                    "These are cached measurements. Connect to see live values; charging ETA and readiness are never inferred while offline."
                };
                if (supported) Preferences.Default.Set("last_board_snapshot", string.Join("\n", saved));
            }

        }

        async Task ShowDiagnosticsAsync()
        {
            RefreshStatusBadge();
            string report = _statusDetails;
            var body = new Label { Text = report, FontSize = 15 };
            var close = new Button { Text = "Close" };
            var export = new Button { Text = "Share diagnostic snapshot" };
            var page = new ContentPage { Content = new ScrollView { Content = new VerticalStackLayout { Padding = new Thickness(20, 28), Spacing = 16, Children = { new Label { Text = "Board diagnostics", FontSize = 26, FontAttributes = FontAttributes.Bold }, body, export, close } } } };
            close.Clicked += async (_, _) => await Navigation.PopModalAsync();
            export.Clicked += async (_, _) => await Microsoft.Maui.ApplicationModel.DataTransfer.Share.Default.RequestAsync(new Microsoft.Maui.ApplicationModel.DataTransfer.ShareTextRequest { Title = "OWCE XR diagnostics", Text = report });
            await Navigation.PushModalAsync(page);
        }

        async Task RenameBoardAsync()
        {
            if (string.IsNullOrWhiteSpace(Board.ID)) return;
            var nickname = await DisplayPromptAsync("Board nickname", "Choose a name for this board on this iPhone. Leave blank to reset. The Bluetooth name stays unchanged.", "Save", "Cancel", maxLength: 32, initialValue: BoardNicknames.Get(Board));
            if (nickname == null) return;
            BoardNicknames.Set(Board, nickname);
            Title = BoardNicknames.DisplayName(Board);
        }

        private void OWBLE_BoardDisconnected()
        {
            _diagnosticConnected = false;
            Board.ResetDiagnostics();
            System.Diagnostics.Debug.WriteLine("OWBLE_BoardDisconnected");
        }

        private void OWBLE_BoardReconnecting()
        {
            _diagnosticConnected = false;
            Board.ResetDiagnostics();
            System.Diagnostics.Debug.WriteLine("OWBLE_BoardReconnecting");
            
            _reconnectingAlert = new ConnectingAlert(Board.Name, new Command(() =>
            {
                // TODO Disconnect.
                MopupService.Instance.RemovePageAsync(_reconnectingAlert);
                _reconnectingAlert = null;
            }), "Reconnecting...");
            

            if (MopupService.Instance.PopupStack.Contains(_reconnectingAlert) == false)
            {
                MopupService.Instance.PushAsync(_reconnectingAlert, true);
            }

        }


        private void OWBLE_BoardReconnected()
        {
            _diagnosticConnected = true;
            System.Diagnostics.Debug.WriteLine("OWBLE_BoardReconnected");

            if (MopupService.Instance.PopupStack.Contains(_reconnectingAlert))
            {
                MopupService.Instance.RemovePageAsync(_reconnectingAlert);
                _reconnectingAlert = null;
            }
        }

        SettingsView _settings;

        SettingsView EnsureSettings()
        {
            if (_settings == null)
            {
                _settings = new SettingsView();
                SettingsHost.Content = _settings;
            }

            return _settings;
        }

        bool _hasAppeared = false;

        protected override void OnAppearing()
        {
            base.OnAppearing();
            RefreshStatusBadge();
            _statusTimer?.Start();

            if (_hasAppeared == false)
            {
                _hasAppeared = true;
                Nav.PlayEntrance();
                Panels.PlayEntrance();

                // Build the settings in a quiet moment so the first visit to that tab does not stutter.
                Dispatcher.DispatchDelayed(TimeSpan.FromSeconds(2), () => EnsureSettings());
            }
        }

        protected override void OnDisappearing()
        {
            _statusTimer?.Stop();
            base.OnDisappearing();
        }

        protected override void OnSizeAllocated(double width, double height)
        {
            base.OnSizeAllocated(width, height);

            /*
            if (GaugeAbsolueLayout.WidthRequest.AlmostEqualTo(width) == false)
            {
                GaugeAbsolueLayout.WidthRequest = width;
                GaugeAbsolueLayout.HeightRequest = width;
                GaugeAbsolueLayout.MinimumWidthRequest = width;
                GaugeAbsolueLayout.MinimumHeightRequest = width;
            }
            */
        }

        protected override bool OnBackButtonPressed()
        {
            // Back from the actions or the settings goes to the dashboard first.
            if (_tab != 1)
            {
                ShowTab(1);
                return true;
            }

            Disconnect_Tapped(null, EventArgs.Empty);
            //DisconnectAndPop();
            return true;
        }

        async void Disconnect_Tapped(System.Object sender, System.EventArgs e)
        {
            var result = await DisplayActionSheetAsync("Are you sure you want to disconnect?", "Cancel", "Disconnect");

            if (result == "Disconnect")
            {
                if (MopupService.Instance.PopupStack.Any())
                {
                    await MopupService.Instance.PopAllAsync();
                }
                await DisconnectAndPop();
            }
        }

        public async Task DisconnectAndPop()
        {
            _lastCacheTick = 0;
            RefreshStatusBadge();
            _statusTimer?.Stop();
            await App.Current.OWBLE.Disconnect();
            App.Current.OWBLE.BoardDisconnected -= OWBLE_BoardDisconnected;
            App.Current.OWBLE.BoardReconnecting -= OWBLE_BoardReconnecting;
            App.Current.OWBLE.BoardReconnected -= OWBLE_BoardReconnected;

            Board.StopLogging();

            await Navigation.PopModalAsync();

            IWatch watchService = App.GetService<IWatch>();

            watchService.StopListeningForWatchMessages();
        }


        void ImperialSwitch_IsToggledChanged(object sender, bool isToggled)
        {
            App.Current.MetricDisplay = !isToggled;
            Preferences.Set("metric_display", !isToggled);

            WeakReferenceMessenger.Default.Send(new UnitDisplayUpdatedMessage());
        }

        // Hands the panels declared in the XAML to the PanelBoard, which arranges them and saves how the user arranged them.
        void SetupPanels()
        {
            var panels = new (string Id, string Title, View Panel)[]
            {
                ("speed", "Speed", SpeedRangeDistanceView),
                ("battery", "Battery and current", BatteryPowerPanel),
                ("temperature", "Temperatures", TemperatureView),
                ("ride-mode", "Ride mode", RideModePanel),
                ("lights", "Lights", LightsPanel),
            };

            foreach (var panel in panels)
            {
                PanelSource.Children.Remove(panel.Panel);
            }

            Panels.Configure(panels.Select(x => new PanelDefinition(x.Id, x.Title, x.Panel)));
        }

        int _tab = -1;

        // 0 = actions, 1 = dashboard, 2 = settings.
        void ShowTab(int tab)
        {
            _ = Pager.SelectAsync(tab);
        }

        Task EditPanelsAsync()
        {
            ShowTab(1);
            Panels.StartEditing();
            return Task.CompletedTask;
        }

        // Recording keeps going if you go back to the dashboard, so these stay on the actions tab: the button just swaps.
        Task StartRecordingAsync()
        {
            Board.StartLogging();
            return Task.CompletedTask;
        }

        Task StopRecordingAsync()
        {
            Board.StopLogging();
            return Task.CompletedTask;
        }
    }
    // AI-assisted local display alias; no Bluetooth writes, and never modify Name or ID.
    internal static class BoardNicknames
    {
        static string Key(OWBaseBoard board) => "board_nickname_" + board.ID.ToUpperInvariant();
        internal static string Get(OWBaseBoard board) => string.IsNullOrWhiteSpace(board?.ID) ? string.Empty : Preferences.Default.Get(Key(board), string.Empty);
        internal static string DisplayName(OWBaseBoard board) => string.IsNullOrWhiteSpace(Get(board)) ? board.Name : Get(board);
        internal static void Set(OWBaseBoard board, string value)
        {
            if (string.IsNullOrWhiteSpace(board?.ID)) return;
            var name = value.Trim();
            if (name.Length == 0) Preferences.Default.Remove(Key(board));
            else Preferences.Default.Set(Key(board), name);
        }
    }
}
