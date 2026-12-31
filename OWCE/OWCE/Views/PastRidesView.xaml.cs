using CommunityToolkit.Mvvm.Input;
using OWCE.Extensions;
using OWCE.Protobuf;
using System.IO;
using System.Linq;
using System.Globalization;
using Microsoft.Maui.Graphics;
using Microsoft.Maui.Devices.Sensors;
using Microsoft.Maui.Storage;
using Microsoft.Maui.ApplicationModel;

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
            if (Content is Grid grid)
            {
                var gps = new Button { Text = RideGpsRecorder.Enabled ? "GPS recording: ON" : "GPS recording: OFF" };
                gps.Clicked += async (_, _) =>
                {
                    if (RideGpsRecorder.Enabled) RideGpsRecorder.Enabled = false;
                    else if (await CurrentPage.DisplayAlertAsync("Record GPS?", "Location is stored locally during new rides while the app is open.", "Enable", "Cancel"))
                    {
                        try { RideGpsRecorder.Enabled = await Permissions.RequestAsync<Permissions.LocationWhenInUse>() == PermissionStatus.Granted; }
                        catch { RideGpsRecorder.Enabled = false; }
                    }
                    gps.Text = RideGpsRecorder.Enabled ? "GPS recording: ON" : "GPS recording: OFF";
                };
                grid.RowDefinitions.Insert(1, new RowDefinition(GridLength.Auto));
                foreach (var child in grid.Children.OfType<CollectionView>()) Grid.SetRow(child, 2);
                grid.Add(gps, 0, 1);
            }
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
            public int? FirstUsed, LastUsed, FirstRegen, LastRegen;
            public bool UsedReset, RegenReset;
            public int UsedSamples, RegenSamples;
            public List<(long Time,string Uuid,int Value)> Timeline = new();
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
                var timestamp=e.Timestamp;
                if(timestamp>100000000000000L && timestamp<=DateTime.MaxValue.Ticks) timestamp=(timestamp-DateTime.UnixEpoch.Ticks)/TimeSpan.TicksPerMillisecond;
                if(timestamp<start-5000L || timestamp>DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()+1000) continue;
                timestamp=Math.Max(start,timestamp);
                s.Samples++;
                if(e.Data.Length==0 || e.Data.Length>2) continue;
                var value=e.Data[0] | (e.Data.Length==2 ? e.Data[1]<<8 : 0);
                var uuid=e.Uuid.Trim().Trim('{','}');
                s.Timeline.Add((timestamp,uuid,value));
                if (string.Equals(uuid, OWBoard.RpmUUID, StringComparison.OrdinalIgnoreCase))
                {
                    s.SpeedSamples++;
                    s.MaxRpm = Math.Max(s.MaxRpm, value);
                }
                else if (string.Equals(uuid, OWBoard.TripOdometerUUID, StringComparison.OrdinalIgnoreCase))
                {
                    if (s.LastOdometer.HasValue && value < s.LastOdometer.Value) s.Reset = true;
                    s.FirstOdometer ??= value;
                    s.LastOdometer = value;
                    s.OdometerSamples++;
                }
                else if (string.Equals(uuid, OWBoard.TripAmpHoursUUID, StringComparison.OrdinalIgnoreCase))
                {
                    if(s.LastUsed.HasValue && value<s.LastUsed.Value)s.UsedReset=true;
                    s.FirstUsed??=value;s.LastUsed=value;s.UsedSamples++;
                }
                else if (string.Equals(uuid, OWBoard.TripRegenAmpHoursUUID, StringComparison.OrdinalIgnoreCase))
                {
                    if(s.LastRegen.HasValue && value<s.LastRegen.Value)s.RegenReset=true;
                    s.FirstRegen??=value;s.LastRegen=value;s.RegenSamples++;
                }
                else if (string.Equals(uuid, OWBoard.BatteryPercentUUID, StringComparison.OrdinalIgnoreCase))
                {
                    var percent = e.Data[0] > 0 || e.Data.Length == 1 ? e.Data[0] : e.Data[1];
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
                AddLabel(elapsed > TimeSpan.Zero ? "Duration: " + elapsed.ToString(@"hh\:mm\:ss") : "Duration: not available");
                var metric = App.Current.MetricDisplay;
                var unit = metric ? "km" : "mi";
                var speedUnit = metric ? "km/h" : "mph";
                // Same nominal wheel circumference used by OWCE's existing converters.
                double? distance = summary.OdometerSamples >= 2 && !summary.Reset ? (summary.LastOdometer.Value - summary.FirstOdometer.Value) * 0.00091766 * (metric ? 1 : 0.621371) : null;
                AddLabel(distance.HasValue ? $"Recorded distance: {distance:F2} {unit}" : "Recorded distance: not available");
                AddLabel(summary.SpeedSamples > 0 ? $"Peak sampled speed: {summary.MaxRpm * 0.91766 * 0.06 * (metric ? 1 : 0.621371):F1} {speedUnit}" : "Peak sampled speed: not available");
                AddLabel(distance.HasValue && elapsed.TotalHours > 0 ? $"Average over elapsed time: {distance.Value / elapsed.TotalHours:F1} {speedUnit}" : "Average speed: not available");
                AddLabel(summary.FirstBattery.HasValue ? $"Battery: {summary.FirstBattery}% → {summary.LastBattery}% (net {summary.FirstBattery - summary.LastBattery} percentage points)" : "Battery: not available");
                AddLabel(summary.UsedSamples>=2&&!summary.UsedReset?$"Used charge (XR): {(summary.LastUsed.Value-summary.FirstUsed.Value)*0.00018:F3} Ah":"Used charge: not available");
                AddLabel(summary.RegenSamples>=2&&!summary.RegenReset?$"Regen charge (XR): {(summary.LastRegen.Value-summary.FirstRegen.Value)*0.00018:F3} Ah":"Regen charge: not available");
                AddLabel($"Recorded events: {summary.Samples:N0}", 15);
                if (summary.Incomplete) AddLabel("This log has incomplete data. Only readable samples are shown.", 14);
                AddLabel("GPS replay beta · Missing samples cannot be recovered.", 14);
                AddReplay(page,layout,ride,path,summary,metric);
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

        static void AddReplay(ContentPage page, VerticalStackLayout layout, Ride ride,string path,Summary summary,bool metric)
        {
            var start=ride.StartTimestamp*1000L;
            var gps=RideGpsRecorder.Read(path).Where(p=>p.Time>=start).OrderBy(p=>p.Time).ToList();
            var events=summary.Timeline.OrderBy(p=>p.Time).ToList();
            Label Add(string text,int size=16){var l=new Label{Text=text,FontSize=size};l.SetDynamicResource(Label.TextColorProperty,"OnBackgroundColor");layout.Children.Add(l);return l;}
            Add("Ride replay",24);
            Add(gps.Count==0?"No GPS samples. Enable GPS in Past rides and keep the app open during recording.":$"GPS samples: {gps.Count}");
            double end=Math.Max(events.Count==0?0:(events.Last().Time-start)/1000.0,gps.Count==0?0:(gps.Last().Time-start)/1000.0);
            if(end<=0)return;
            var route=new RoutePlot(gps,false);var elevation=new RoutePlot(gps,true);
            var routeView=new GraphicsView{Drawable=route,HeightRequest=220};var elevationView=new GraphicsView{Drawable=elevation,HeightRequest=120};
            if(gps.Count>0){Add("GPS route trace (no map tiles)");layout.Children.Add(routeView);Add("GPS elevation profile");layout.Children.Add(elevationView);}
            var label=Add("");var slider=new Slider{Minimum=0,Maximum=end};layout.Children.Add(slider);
            var play=new Button{Text="Play (10×)"};layout.Children.Add(play);
            var timer=page.Dispatcher.CreateTimer();timer.Interval=TimeSpan.FromMilliseconds(200);
            void Update(){var t=start+(long)(slider.Value*1000);
                int? Last(string uuid){for(int i=events.Count-1;i>=0;i--)if(events[i].Time<=t&&events[i].Uuid.Equals(uuid,StringComparison.OrdinalIgnoreCase))return events[i].Value;return null;}
                var rpm=Last(OWBoard.RpmUUID);var bat=Last(OWBoard.BatteryPercentUUID);var regen=Last(OWBoard.TripRegenAmpHoursUUID);var odo=Last(OWBoard.TripOdometerUUID);
                var point=gps.LastOrDefault(p=>p.Time<=t);
                var speed=rpm.HasValue?$"{rpm.Value*0.91766*0.06*(metric?1:0.621371):F1} {(metric?"km/h":"mph")}":"—";
                var distance=odo.HasValue&&summary.FirstOdometer.HasValue&&!summary.Reset?$"{(odo.Value-summary.FirstOdometer.Value)*0.00091766*(metric?1:0.621371):F2} {(metric?"km":"mi")}":"—";
                var charge=regen.HasValue&&summary.FirstRegen.HasValue&&!summary.RegenReset?$"{(regen.Value-summary.FirstRegen.Value)*0.00018:F3} Ah (XR)":"—";
                var battery=bat.HasValue?((bat.Value&255)!=0?bat.Value&255:bat.Value>>8).ToString()+"%":"—";
                var alt=point?.Altitude!=null?$"{point.Altitude.Value*(metric?1:3.28084):F0} {(metric?"m":"ft")}":"—";
                label.Text=$"{TimeSpan.FromSeconds(slider.Value):c} / {TimeSpan.FromSeconds(end):c}\nLast sampled speed: {speed} · Distance: {distance}\nBattery: {battery} · Regen: {charge}\nElevation: {alt}";
                route.Time=elevation.Time=t;routeView.Invalidate();elevationView.Invalidate();}
            slider.ValueChanged+=(_,_)=>Update();timer.Tick+=(_,_)=>{slider.Value=Math.Min(end,slider.Value+2);if(slider.Value>=end){timer.Stop();play.Text="Play (10×)";}};
            play.Clicked+=(_,_)=>{if(timer.IsRunning){timer.Stop();play.Text="Play (10×)";}else{if(slider.Value>=end)slider.Value=0;timer.Start();play.Text="Pause";}};
            page.Disappearing+=(_,_)=>timer.Stop();Update();
        }
        sealed class RoutePlot:IDrawable
        {
            readonly List<RideGpsRecorder.Point> points;readonly bool altitude;public long Time;
            public RoutePlot(List<RideGpsRecorder.Point> p,bool a){points=p;altitude=a;}
            public void Draw(ICanvas c,RectF r){c.FillColor=Colors.Black;c.FillRectangle(r);var p=altitude?points.Where(x=>x.Altitude.HasValue).ToList():points;if(p.Count==0)return;
                double X(RideGpsRecorder.Point x)=>altitude?x.Time:x.Longitude;double Y(RideGpsRecorder.Point x)=>altitude?x.Altitude.Value:x.Latitude;
                var minX=p.Min(X);var maxX=p.Max(X);var minY=p.Min(Y);var maxY=p.Max(Y);
                PointF P(RideGpsRecorder.Point x)=>new((float)(12+(X(x)-minX)/Math.Max(maxX-minX,0.000001)*(r.Width-24)),(float)(r.Height-12-(Y(x)-minY)/Math.Max(maxY-minY,0.000001)*(r.Height-24)));
                c.StrokeSize=3;for(int i=1;i<p.Count;i++)if(p[i].Time-p[i-1].Time<=30000){c.StrokeColor=p[i].Time<=Time?Colors.Yellow:Colors.Gray;var a=P(p[i-1]);var b=P(p[i]);c.DrawLine(a.X,a.Y,b.X,b.Y);}
                var last=p.LastOrDefault(x=>x.Time<=Time);if(last!=null){var a=P(last);c.FillColor=Colors.Yellow;c.FillCircle(a.X,a.Y,5);}}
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
    // AI-assisted, opt-in GPS; local files only.
    internal sealed class RideGpsRecorder
    {
        internal sealed record Point(long Time,double Latitude,double Longitude,double? Altitude);
        internal static bool Enabled {get=>Preferences.Default.Get("ride_gps_enabled",false);set=>Preferences.Default.Set("ride_gps_enabled",value);}
        readonly CancellationTokenSource stop=new();internal void Stop()=>stop.Cancel();
        internal void Start(Ride ride){if(!Enabled||string.IsNullOrWhiteSpace(ride.DataFileName))return;_=Record(Path.Combine(App.Current.LogsDirectory,Path.GetFileName(ride.DataFileName)+".gps.csv"),stop.Token);}
        static async Task Record(string path,CancellationToken token){try{
            if(await MainThread.InvokeOnMainThreadAsync(()=>Permissions.CheckStatusAsync<Permissions.LocationWhenInUse>())!=PermissionStatus.Granted)return;
            long last=0;while(!token.IsCancellationRequested&&Enabled){try{
                var loc=await MainThread.InvokeOnMainThreadAsync(()=>Geolocation.Default.GetLocationAsync(new GeolocationRequest(GeolocationAccuracy.Best,TimeSpan.FromSeconds(8)),token));
                if(loc!=null&&loc.Accuracy.HasValue&&loc.Accuracy.Value>=0&&loc.Accuracy.Value<=50){long t=loc.Timestamp.ToUnixTimeMilliseconds();if(t>last&&Math.Abs(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()-t)<15000){last=t;
                    var line=string.Join(",",t.ToString(CultureInfo.InvariantCulture),loc.Latitude.ToString("R",CultureInfo.InvariantCulture),loc.Longitude.ToString("R",CultureInfo.InvariantCulture),loc.Altitude?.ToString("R",CultureInfo.InvariantCulture)??"");await File.AppendAllTextAsync(path,line+Environment.NewLine,token);}}
            }catch(OperationCanceledException){if(token.IsCancellationRequested)break;}catch(Exception){}await Task.Delay(2000,token);}
        }catch(Exception){}}
        internal static List<Point> Read(string path){var result=new List<Point>();try{using var stream=new FileStream(path+".gps.csv",FileMode.Open,FileAccess.Read,FileShare.ReadWrite);using var reader=new StreamReader(stream);string line;
            while((line=reader.ReadLine())!=null){var a=line.Split(',');if(a.Length!=4||!long.TryParse(a[0],out var t)||!double.TryParse(a[1],NumberStyles.Float,CultureInfo.InvariantCulture,out var lat)||!double.TryParse(a[2],NumberStyles.Float,CultureInfo.InvariantCulture,out var lon))continue;result.Add(new Point(t,lat,lon,double.TryParse(a[3],NumberStyles.Float,CultureInfo.InvariantCulture,out var alt)?alt:null));}}
            catch(Exception){}return result;}
    }
}
