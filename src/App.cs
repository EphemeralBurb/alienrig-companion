using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

[assembly: AssemblyTitle(M15Control.AppInfo.Name)]
[assembly: AssemblyProduct(M15Control.AppInfo.Name)]
[assembly: AssemblyCompany(M15Control.AppInfo.Author)]
[assembly: AssemblyCopyright(M15Control.AppInfo.Copyright)]
[assembly: AssemblyDescription("Lights, fans, power and Windows cleanup for Alienware laptops")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.0.0.0")]

namespace M15Control
{
    public static class AppInfo
    {
        /// <summary>The only place with the name. build.ps1 reads it from here too.</summary>
        public const string Name = "AlienRig Companion";
        public const string Author = "EBurb", Copyright = "Copyright \u00A9 2026 EBurb";
    }

    public static class Program
    {
        [STAThread]
        public static int Main(string[] args)
        {
            Guard.Start();
            if (args.Length == 2 && args[0] == "--frames") return EtwFrames.Check(args[1]);
#if DEMO
            if (args.Length > 0 && args[0] == "--test") return Tests.Run(args.Length > 1 ? args[1] : null) + RigTrim.Tests.Run(args.Length > 1 ? args[1] + ".optimize" : null);
            if (args.Length > 0 && args[0] == "--test-windows") return RigTrim.Tests.RunWindows(args.Length > 1 ? args[1] : null);
            return new MainApp(true, args).Start();
#else
            if (args.Length == 2 && args[0] == "--watchdog") return Watchdog.Run(args[1]);
            // Both work while the window is open, so they go before the check for a second copy.
            if (args.Contains("--keep")) return RigTrim.Engine.KeepNow();
            if (args.Contains("--undo")) return RigTrim.Engine.UndoNow();
            bool first;
            using (var one = new Mutex(true, "Local\\m15Control", out first))
            {
                if (!first && !(args.Contains("--after") ? Turn.Wait(one) : Turn.Take(one))) return 0;
                return new MainApp(false, args).Start();
            }
#endif
        }
    }

    /// <summary>
    /// Opening the app again shows the window that is already running. A newer build takes its place instead,
    /// because closing the window only hides it, and the old version would keep running without anyone noticing.
    /// </summary>
    static class Turn
    {
        static string File_ { get { return Path.Combine(Settings.Folder, "running.txt"); } }
        public static string Build { get { return File.GetLastWriteTimeUtc(Assembly.GetExecutingAssembly().Location).ToString("yyyyMMddHHmmss"); } }

        /// <summary>False = this copy must close.</summary>
        public static bool Take(Mutex one)
        {
            EventWaitHandle open, quit;
            if (!EventWaitHandle.TryOpenExisting("Local\\RigCompanion.Open", out open) || !EventWaitHandle.TryOpenExisting("Local\\RigCompanion.Quit", out quit))
            {
                MessageBox.Show("An older version is still running. Closing its window only hides it.\n\nPress Quit in its window, or right-click its icon next to the clock and pick Quit. Then open the app again.", AppInfo.Name);
                return false;
            }
            string running = ""; try { running = File.ReadAllText(File_); } catch (IOException) { }
            if (string.CompareOrdinal(Build, running) <= 0) { open.Set(); return false; }
            quit.Set();
            return Wait(one);
        }

        /// <summary>The app restarts itself after another model is picked.</summary>
        public static bool Wait(Mutex one) { try { return one.WaitOne(20000); } catch (AbandonedMutexException) { return true; } }

        public static void Listen(Action open, Action quit)
        {
            try { File.WriteAllText(File_, Build); } catch (IOException) { }
            var o = new EventWaitHandle(false, EventResetMode.AutoReset, "Local\\RigCompanion.Open"); var q = new EventWaitHandle(false, EventResetMode.AutoReset, "Local\\RigCompanion.Quit");
            new Thread(() => { while (true) { if (WaitHandle.WaitAny(new WaitHandle[] { o, q }) == 0) open(); else { quit(); return; } } }) { IsBackground = true, Name = "turn" }.Start();
        }
    }

    /// <summary>Second copy of the app that only waits: if the app dies, it hands the fans back to the BIOS and takes back the limits of the processor.</summary>
    static class Watchdog
    {
        static bool _started;
        public static string Marker { get { return Path.Combine(Settings.Folder, "fans-active"); } }

        public static void Launch()
        {
            if (_started) return;
            var i = new ProcessStartInfo(Assembly.GetExecutingAssembly().Location, "--watchdog " + Process.GetCurrentProcess().Id) { UseShellExecute = false, CreateNoWindow = true };
            using (Process.Start(i)) { }
            _started = true;
        }

        /// <summary>A normal end leaves nothing here to undo.</summary>
        static void Limits()
        {
            var s = Settings.Read<BatteryState>(Settings.BatteryFile); if (s == null || s.CapPlan == null && s.CapGpu == 0) return;
            try { new BatterySaver(new WindowsPower(), s, x => Settings.Write(Settings.BatteryFile, x)).Sync(new BatteryOptions(), false); } catch (HardwareException) { } catch (IOException) { } catch (UnauthorizedAccessException) { } catch (System.ComponentModel.Win32Exception) { }
        }

        public static int Run(string pid)
        {
            int id; if (!int.TryParse(pid, out id)) return 2;
            try { using (var p = Process.GetProcessById(id)) p.WaitForExit(); } catch (ArgumentException) { }
            Limits(); EtwFrames.Drop(); if (!File.Exists(Marker) || FanEngine.FindRival() != null) return 0;
            using (var hw = new WmiThermal(true)) // there is a marker only where the app was allowed to drive the fans
            {
                byte profile;
                if (!byte.TryParse(File.ReadAllText(Marker), out profile) || !hw.Profiles.Contains(profile)) profile = hw.BalancedProfile;
                if (FanEngine.Release(hw, profile)) File.Delete(Marker);
            }
            return 0;
        }
    }

    public sealed partial class MainApp
    {
        readonly bool _demo;
        readonly string[] _args;
        readonly Settings _set;
        Application _app;
        Window _w;
        FanEngine _fans;
        LightShow _show;
        ColorPicker _picker;
        Forms.NotifyIcon _tray;
        CurveEditor _cpu, _gpu;
        KeyboardView _keys;
        readonly Dictionary<string, RadioButton> _fanPills = new Dictionary<string, RadioButton>();
        readonly Dictionary<string, RadioButton> _lightPills = new Dictionary<string, RadioButton>();
        string _activeFan = "";     // what the hardware is really doing, as far as the app knows
        int _brush = 0x00E5FF;
        const string Off = "off";
        bool _loading = true, _quitting, _fanBusy, _orphan, _barBusy, _testing;
        volatile bool _visible;
        volatile int[] _frame;
        int _framePending;
        Action _bannerAction;
        string _demoRival;
        KeyWatch _watch;
        LightKey _lightKey;
        HotKeys _hot; readonly Osd _osd = new Osd(); SettingsPanel _settings; ActivityPanel _activity; MiniWindow _mini; bool _noSave;
        FakeLights _fake;
        RearShow _rear;
        RearPanel _rearPanel;
        NightPanel _nightPanel;
        Func<DateTime> _now = () => DateTime.Now;
        FanGauge _cpuGauge, _gpuGauge;
        readonly Dictionary<string, LightThumb> _thumbs = new Dictionary<string, LightThumb>();
        int _accent = 0x3DDBC1;
        System.Windows.Threading.DispatcherTimer _accentTimer, _clock;
        IPowerSystem _power;
        BatterySaver _saver;
        bool _battery, _syncing, _saving, _syncAgain, _woke, _lowPowerDone, _lowSkip;
        string _syncedAs;
        const string LowPower = "bios:A5";
        readonly Dictionary<string, RadioButton> _boostPills = new Dictionary<string, RadioButton>(), _heatPills = new Dictionary<string, RadioButton>(), _chargePills = new Dictionary<string, RadioButton>(), _homeBoost = new Dictionary<string, RadioButton>();
        RigTrim.TrimPanel _trim; ProfilePanel _profiles; IApps _apps; BatteryHealth _cell; bool _cellBusy; Action _themeBack;

        readonly Model _real, _model;   // the computer, and the laptop picked in the window
        readonly bool _preview, _area51;
        readonly int _keyboard;         // product id of the per-key keyboard, 0 = none
        readonly string _product;
        ModelPanel _modelPanel;
        FanGauge _cpuHome, _gpuHome;
        KeyboardView _glow;
        LightStrip _strip;
        readonly Dictionary<string, RadioButton> _homePills = new Dictionary<string, RadioButton>();
        RearView _back, _sideBack;
        HistoryView _history, _sideHistory;
        int _rearPending;
        string _page = "Home";
        bool _topTest;

        public MainApp(bool demo, string[] args)
        {
            _demo = demo; _args = args; _set = Settings.Load(demo);
            _product = demo ? Arg("--model") ?? "Alienware m15 R7" : Models.Product();
            _real = Models.Detect(_product);
#if DEMO
            _set.Model = Arg("--pick");
#endif
            _model = (_set.Model == null ? null : Models.Find(_set.Model)) ?? _real;
            _preview = Models.Preview(_real, _model);
            _keyboard = demo ? _real.Keyboard : HidLights.Find();
            _area51 = _keyboard == Boards.Area51 || _keyboard != 0 && Boards.Of(_keyboard) == Board.None && _real.New;
            int shown = _preview || _keyboard == 0 ? _model.Keyboard : _area51 ? Boards.Area51 : _keyboard;
            Board board = Boards.Of(shown);
            Layout.Use(board != Board.None ? board : Board.Compact, shown != 0 ? shown : Boards.M15R7);
        }

        T F<T>(string name) where T : class { return (T)_w.FindName(name); }

        public int Start()
        {
            _app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            // Fan and battery changes start before Run(). Without this, what follows each "await" would land on another thread and crash.
            SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext(_app.Dispatcher));
            _app.DispatcherUnhandledException += (s, e) => { e.Handled = true; Log("error: " + e.Exception); if (_trim != null) _trim.Reset(); Banner("Something went wrong: " + e.Exception.Message); };
            AppDomain.CurrentDomain.UnhandledException += (s, e) => { Log("crash: " + e.ExceptionObject); if (_fans != null) _fans.Stop(); };
            _app.SessionEnding += (s, e) => Shutdown();

            using (var x = Assembly.GetExecutingAssembly().GetManifestResourceStream("Window.xaml"))
            using (var text = new StreamReader(x)) _w = (Window)XamlReader.Parse(text.ReadToEnd().Replace("APPNAME", AppInfo.Name));
            F<TextBlock>("Machine").Text = ModelPanel.Name(_model); F<TextBlock>("MachineState").Text = ModelPanel.State(_real, _model);
            Ui.Apply(_w);
#if DEMO
            if (Arg("--saved") != null) _set.FanMode = Arg("--saved");
            if (_args.Contains("--soft")) RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;
#endif
            _w.SourceInitialized += (s, e) => DarkTitle(new WindowInteropHelper(_w).Handle);
            _w.Height = Math.Min(_w.Height, SystemParameters.WorkArea.Height);
            _w.MinWidth = Math.Min(_w.MinWidth, SystemParameters.WorkArea.Width);
#if DEMO
            if (Arg("--shot") != null) Motion.On = false; else
#endif
            Motion.Init();
            BuildUi();
            Connect();
            _loading = false;

#if DEMO
            string shot = Arg("--shot");
            if (shot != null) { Screenshot(shot); return 0; }
            if (Arg("--smoke") != null) { _w.Loaded += async (o, e) => { string r; try { r = await Smoke(); } catch (Exception x) { r = "FAIL " + x; } File.WriteAllText(Arg("--smoke"), r); _tray.Dispose(); Environment.Exit(0); }; _w.WindowStartupLocation = WindowStartupLocation.Manual; _w.Left = -5000; _w.ShowActivated = false; _w.ShowInTaskbar = false; }
#endif

            BuildTray();
            _lightKey = new LightKey(NextBrightness);
            if (!_demo) Turn.Listen(() => _app.Dispatcher.BeginInvoke((Action)ShowWindow), () => _app.Dispatcher.BeginInvoke((Action)Shutdown));
            Log("start: build " + Turn.Build + ", " + _product + (_model != _real ? " shown as " + _model.Name : "") + ", keyboard " + _keyboard.ToString("X4"));
            if (!_lightKey.Backup) Log("Ctrl+Alt+F7: another program already uses this shortcut");
            if (!_lightKey.On) Log("Fn+F7: another program already uses this key");
            SystemEvents.PowerModeChanged += OnPower;
            _clock = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(20) };
            _clock.Tick += (s, e) => { SyncNight(); if (PlanMoved) SyncPower(); if (_visible && _page == "Power") { ReadCell(); FindStop(); } }; _clock.Start(); SyncNight();
            _appClock = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(4) }; _appClock.Tick += (s, e) => CheckApps(); WatchApps();
            SyncPower(); MiniChanged(); MeterPace();
            _w.Closing += (s, e) => { if (_quitting) return; e.Cancel = true; HideWindow(); };
            _w.StateChanged += (s, e) => { if (_w.WindowState == WindowState.Minimized) { HideWindow(); _w.WindowState = WindowState.Normal; } };
            if (_args.Contains("--tray")) { new WindowInteropHelper(_w).EnsureHandle(); HideWindow(); } else ShowWindow();
            _app.Run();
            return 0;
        }

        string Arg(string name) { int i = Array.IndexOf(_args, name); return i >= 0 && i + 1 < _args.Length ? _args[i + 1] : null; }

        // ---------- setup ----------

        /// <summary>The keyboard is lit in four parts, by the controller of the rear lights.</summary>
        bool Zoned { get { return _rear != null && (_model.Zones || _set.RearZones != null && _set.RearZones.Any(RearRole.IsZone)); } }

        void Connect()
        {
            IThermal hw = null;
            try { hw = _demo ? (IThermal)new FakeThermal() : new WmiThermal(_real != Models.Unknown); }
            catch (HardwareException e) { Banner(e.Message); F<TextBlock>("Status").Text = Ui.T("No Fan Access"); }
            foreach (byte id in hw != null ? hw.Profiles : new byte[0])
                AddPill(F<Panel>("BiosPills"), _fanPills, "bios:" + id.ToString("X2"), Presets.ProfileName(id), "fans", Presets.ProfileHint(id), ApplyFan);
            bool drive = hw != null && hw.CanWrite;
            foreach (byte id in hw != null ? hw.Profiles : new byte[0]) AddPill(F<Panel>("HomeBios"), _homePills, "bios:" + id.ToString("X2"), Presets.ProfileName(id), "home fans", Presets.ProfileHint(id), ApplyFan);
            foreach (var p in Presets.Fans) AddPill(F<Panel>("HomeFans"), _homePills, p.Id, p.Name, "home fans", p.Hint, ApplyFan);
            AddPill(F<Panel>("HomeFans"), _homePills, Presets.Custom, "Custom", "home fans", "Your own curve, from the Cooling page.", ApplyFan);
            if (!drive) { foreach (var p in _fanPills.Values.Concat(_homePills.Values)) p.IsEnabled = false; F<UIElement>("FanTest").IsEnabled = F<UIElement>("Compare").IsEnabled = false; }
            if (hw != null && !drive) Banner("The app does not know this laptop, so it only shows its temperatures and fan speeds.");
            if (hw != null)
            {
                if (!_demo) Directory.CreateDirectory(Settings.Folder);
                _fans = new FanEngine(hw, FindRival, _demo ? null : Watchdog.Marker) { Manual = _set.ManualFans, M15R7 = _real.Tested };
                for (int i = 0; i < 2; i++) _fans.TopRpm[i] = Measured ? _set.TopRpm[i] : hw.ListedRpm(i);
                ShowTop();
                _fans.Updated += s => _app.Dispatcher.BeginInvoke((Action)(() => Show(s)));
                try { if (_fans.RecoverIfNeeded()) Banner("The app closed unexpectedly last time, so the BIOS has control of the fans again."); }
                catch (HardwareException e) { Banner(e.Message); }
                string rival = FindRival();
                if (rival != null && drive) RivalBanner(rival, _set.FanMode);
                _fans.Start(1500);
                if (drive && _set.FanMode != "" && _fanPills.ContainsKey(_set.FanMode) && rival == null) ApplyFan(_set.FanMode);
            }

            IRearLights rear = null;
            if ((_model.Rear != null || _model.Find) && (_demo || !_preview)) try { rear = _demo ? new FakeRear() : (IRearLights)(HidRear.Open(_model.RearId) ?? (_model.Rear == null ? HidRear.Open(0x0551) : null)); }
            catch (HardwareException e) { Log("rear lights: " + e.Message); }
            if (rear != null)
            {
                _rear = new RearShow(rear) { Reach = _model.Dell && _model.Rear != null ? _model.Rear.Length : 0 };
                _rear.Failed += m => _app.Dispatcher.BeginInvoke((Action)(() => { Log("rear lights: " + m); Banner(m); }));
                _rearPanel = new RearPanel(F<Panel>("RearBody"), _set, _picker, _rear, () => { OwnRear(); ApplyRear(); Save(); if (_show == null && Zoned && !_demo) Restart(); }, Log, _model.Rear == null || _model.Dell ? rear.Count <= 24 : _model.RearId == 0x0550 && _model.Rear.Length > 2 && _model.Rear.Length < 9 && _model.Rear[2] == RearRole.Power, _keyboard == 0, F<Button>("RearFind"));
                // The numbers of this model are filled in once. After that, what the user found wins.
                if (_model.Rear != null && (!_demo || !_model.Tested) && !_set.RearGuessed)
                {
                    _set.RearGuessed = true;
                    if (_set.RearZones == null || !_set.RearZones.Any(z => z >= RearRole.Halo && z <= RearRole.HaloRight)) { _set.RearZones = (int[])_model.Rear.Clone(); _set.RearMethod = _model.RearId == 0x0550 ? 0 : 1; }
                }
                _rear.Method = _set.RearMethod;
                _rear.Shown += () => { if (_visible && Interlocked.Exchange(ref _rearPending, 1) == 0) Task.Delay(!Motion.Rich ? 125 : _page == "Rear" ? 1 : 60).ContinueWith(t => _app.Dispatcher.BeginInvoke((Action)ShowRear, System.Windows.Threading.DispatcherPriority.Background)); };
                _rear.Start(); _rearPanel.Draw_();
            }
            if (_rear == null || !_model.HasRear) 
            {
                foreach (string n in new[] { "RearOn", "RearSave", "HomeRear", "RearBright", "RearNight" }) F<UIElement>(n).IsEnabled = false;
                if (_rear == null) F<Panel>("RearBody").Children.Add(new TextBlock { Text = Ui.T(_preview ? "This is only a preview, so there are no lights to control." : "The app cannot control the rear lights of this laptop."), TextWrapping = TextWrapping.Wrap, Foreground = Draw.B(0x9A9FA9), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 6, 0, 6) });
            }

            _nightPanel = new NightPanel(F<Popup>("NightPopup"), F<Panel>("NightBody"), _set, _picker, _rear != null && _model.HasRear, NightChanged);

            IKeyboardLights lights = null;
            bool known = Boards.Of(_keyboard) != Board.None, trying = _keyboard != 0 && _set.TryKeyboard == _keyboard;
            try { lights = _demo ? (_fake = new FakeLights()) : _preview || !known && !trying && Zoned ? new NoLights() : known || trying ? (IKeyboardLights)HidLights.Open(_keyboard, _area51) : null; }
            catch (HardwareException e) { Banner(e.Message); }
            if (lights == null)
            {
                foreach (var p in _lightPills.Values) p.IsEnabled = false;
                F<UIElement>("KeyTest").IsEnabled = false;
                if (_keyboard != 0 && !known && _set.TryKeyboard == 0)
                {
                    _set.TryKeyboard = -_keyboard; // offered once; it stays in the model window
                    Banner("This keyboard has a light for each key, but it is not turned on yet. The app can try the commands of its closest relative. They only change colors, and a restart undoes them.", "Try It", TryKeyboard);
                }
            }
            else
            {
                _show = new LightShow(lights);
                _show.LevelChanged += v => _app.Dispatcher.BeginInvoke((Action)(() => FnLevel(v)));
                _show.Failed += m => _app.Dispatcher.BeginInvoke((Action)(() => Banner(m)));
                _show.Frame += f =>
                {
                    _frame = f; if (_rear != null) _rear.Keys(f);
                    if (_visible && Interlocked.Exchange(ref _framePending, 1) == 0)
                        _app.Dispatcher.BeginInvoke((Action)ShowFrame, System.Windows.Threading.DispatcherPriority.Background);
                };
                _show.Start();
            }
            ApplyLight();
        }

        void BuildUi()
        {
            _power = _demo ? (IPowerSystem)new FakePower() : new WindowsPower();
            _saver = new BatterySaver(_power, _demo ? null : Settings.Read<BatteryState>(Settings.BatteryFile), _demo ? null : (Action<BatteryState>)(x => Settings.Write(Settings.BatteryFile, x)));
            if (_set.FanMode != "") _set.FanBefore = null; // the saved fan mode is applied again at start anyway
            BatterySwitch("Hz60", _set.Hz60, v => _set.Hz60 = v);
            BatterySwitch("Saver", _set.Saver, v => _set.Saver = v);
            BatterySwitch("DimKeys", _set.DimKeys, v => _set.DimKeys = v);
            BatterySwitch("RearSave", _set.RearSave, v => _set.RearSave = v);
            BatterySwitch("LowAuto", _set.LowAuto, v => { _set.LowAuto = v; _lowSkip = false; });
            BatterySwitch("LongAuto", _set.LongAuto, v => { _set.LongAuto = v; WatchApps(); });
            foreach (string id in BoostMode.All) { AddPill(F<Panel>("BoostPills"), _boostPills, id, BoostMode.Name(id), "boost", BoostMode.Hint(id), SetBoost); AddPill(F<Panel>("HomeBoost"), _homeBoost, id, BoostMode.Name(id), "home boost", BoostMode.Hint(id), SetBoost); }
            ShowBoost();
            foreach (var t in Theme.All) { var theme = t; var tile = t.Tile(); tile.Click += (s, e) => UseTheme(theme); F<Panel>("ThemeTiles").Children.Add(tile); }
            F<Button>("ThemeBack").Click += (s, e) => { if (_themeBack == null) return; _themeBack(); _themeBack = null; F<Button>("ThemeBack").Visibility = Visibility.Hidden; LightsChanged(); };
            ShowLow(); F<CheckBox>("LowNow").Click += (s, e) => SetLow(F<CheckBox>("LowNow").IsChecked == true);
            int top = Models.CpuTop(_real); F<Slider>("CpuMax").Maximum = top; _set.CpuMax = Math.Min(top, _set.CpuMax);
            LimitSlider("CpuMax", _set.CpuMax, v => { _set.CpuMax = v; F<TextBlock>("CpuMaxText").Text = (v / 1000.0).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " GHz"; });
            LimitsUi();
            LimitSlider("GpuMax", _set.GpuMax, v => { _set.GpuMax = v; F<TextBlock>("GpuMaxText").Text = v + " MHz"; });

            _cpu = new CurveEditor { Color = 0x4FB3FF, Limit = FanEngine.EmergencyAt[0], Title = "CPU Fan" };
            _gpu = new CurveEditor { Color = 0xFFA24F, Limit = FanEngine.EmergencyAt[1], Title = "GPU Fan" };
            _cpu.ToolTip = _gpu.ToolTip = Ui.T("The curve adds speed to a Dell mode: Quiet in its lowest part, Balanced from about 20%. Drag the points. Double-click adds one, right-click removes it.");
            ToolTipService.SetInitialShowDelay(_cpu, 1500); ToolTipService.SetInitialShowDelay(_gpu, 1500);
            _cpu.Edited += CurveEdited; _gpu.Edited += CurveEdited;
            string cpu = _demo ? "Core i7" : Models.Cpu(), gpu = _demo ? "GeForce RTX" : Models.Gpu();
            _cpuGauge = new FanGauge("CPU", cpu, _cpu.Color, _cpu.Limit); _gpuGauge = new FanGauge("GPU", gpu, _gpu.Color, _gpu.Limit);
            _cpuHome = new FanGauge("CPU", cpu, _cpu.Color, _cpu.Limit); _gpuHome = new FanGauge("GPU", gpu, _gpu.Color, _gpu.Limit);
            F<Border>("HomeCpu").Child = _cpuHome; F<Border>("HomeGpu").Child = _gpuHome;
            F<Border>("CpuGauge").Child = _cpuGauge; F<Border>("GpuGauge").Child = _gpuGauge;
            F<Border>("CpuHost").Child = _cpu; F<Border>("GpuHost").Child = _gpu;

            var fans = F<Panel>("FanPills");
            foreach (var p in Presets.Fans) AddPill(fans, _fanPills, p.Id, p.Name, "fans", p.Hint, ApplyFan);
            AddPill(fans, _fanPills, Presets.Custom, "Custom", "fans", "Your own curve.", ApplyFan);
            ShowCurves(_set.FanMode);

            _keys = new KeyboardView();
            _keys.Painted += PaintKey;
            _keys.PaintDone += Save;
            F<Border>("KeyHost").Child = _keys;
            _glow = new KeyboardView { Plain = true, Cursor = Cursors.Hand, ToolTip = Ui.T("Open Lighting") }; F<Border>("GlowHost").Child = _glow;
            _glow.MouseLeftButtonUp += (s, e) => Go("Lights");
            _strip = new LightStrip(); F<Border>("StripHost").Child = _strip;
            _back = new RearView(); F<Border>("RearHost").Child = _back; _back.Picked += head => { if (_rear == null || _set.RearZones == null) return; bool theirs = !RearMine, dark = RearLook(head).Mode == RearLight.Off; OwnRear(); if (theirs && dark != (RearLook(head).Mode == RearLight.Off)) { ApplyRear(); return; } if (!_set.RearOn) SetRear(true); else _rearPanel.Toggle(head); };
            _sideBack = new RearView { Plain = true }; F<Border>("SideRear").Child = _sideBack; F<Border>("SideRear").MouseLeftButtonUp += (s, e) => Go("Rear");
            _history = new HistoryView { Big = true }; F<Border>("HistoryHost").Child = _history; _sideHistory = new HistoryView(); F<Border>("SideHistory").Child = _sideHistory;
            F<Border>("SideStats").MouseLeftButtonUp += (s, e) => Go("Fans");
            _w.SizeChanged += (s, e) => { Zoom(); _app.Dispatcher.BeginInvoke((Action)FitSpare, System.Windows.Threading.DispatcherPriority.Loaded); };
            F<Border>("HistoryCard").SizeChanged += (s, e) => F<Border>("HistoryCard").Opacity = e.NewSize.Height < 130 ? 0 : 1;
            var own = F<Slider>("RearBright"); own.Value = _set.RearLevel;
            own.ValueChanged += (s, e) => { if (_loading || _barBusy) return; _set.RearLevel = (int)own.Value; ApplyRear(); };
            own.LostMouseCapture += (s, e) => Save(); own.LostKeyboardFocus += (s, e) => Save();
            F<Button>("RearNight").Click += (s, e) => _nightPanel.Open(F<Button>("RearNight"));
            foreach (string n in Pages) { string page = n; F<RadioButton>("Nav" + n).Click += (s, e) => Go(page); }
            _trim = new RigTrim.TrimPanel(_demo ? DemoSystem() : new RigTrim.WindowsSystem(), new DiskPanel(_demo ? (IDisk)new FakeDisk() : new WindowsDisk(), Log)); F<Border>("PageOptimize").Child = _trim.View;
            _apps = _demo ? (IApps)new FakeApps() : new WindowsApps();
            var modes = Presets.Fans.Select(p => new[] { p.Id, p.Name }).Concat(new[] { new[] { Presets.Custom, "Custom" } });
            var links = new ProfileLinks { Fans = modes.ToList(), Lights = Effects.All.Select(p => new[] { p.Id, p.Name }).Concat(new[] { new[] { Presets.Custom, "Custom" }, new[] { Off, "Off" } }).ToList(), Now = () => _profile, Use = id => UseProfile(id, false), Go = Go, Mine = OwnSetup, Low = () => LowOn, Picker = _picker, Rear = () => _rear != null && _model.HasRear,
                AskKeys = (id, say) => { if (_settings != null) _settings.Listen(id == null ? null : Shortcut.Profile + id, say); }, Keys = id => { var k = _set.Shortcuts.FirstOrDefault(x => x.Action == Shortcut.Profile + id); return k == null || k.Keys == "" ? "" : Shortcut.Show(k.Keys); }, Changed = () => { Save(); ShowLong(); if (_settings != null && !_settings.Asking) _settings.Rows(); WatchApps(); } };
            _profiles = new ProfilePanel(_set, _apps, links); F<Border>("PageProfiles").Child = _profiles.View; ShowLong();
            _modelPanel = new ModelPanel(F<Popup>("ModelPopup"), F<Panel>("ModelBody"), _real, _model, _keyboard, UseModel, () => _set.TryKeyboard == _keyboard, TryKeyboard);
            F<Button>("ModelButton").Click += (s, e) => _modelPanel.Open();
            F<Button>("FanTest").Click += (s, e) => FindTop();
            F<CheckBox>("HomeRear").Click += (s, e) => SetRear(F<CheckBox>("HomeRear").IsChecked == true);
            F<CheckBox>("HomeLow").Click += (s, e) => SetLow(F<CheckBox>("HomeLow").IsChecked == true);
            F<Slider>("HomeBright").LostMouseCapture += (s, e) => Save(); F<Slider>("HomeBright").LostKeyboardFocus += (s, e) => Save();
            var still = F<Panel>("StillPills");
            foreach (var p in Effects.All) AddTile(p.Reactive ? F<Panel>("ReactivePills") : p.Animated ? F<Panel>("MovingPills") : still, p.Id, p.Name, ReactiveTip(p.Id));
            _watch = new KeyWatch(PressKey, SpecialKey); ToolsUi();
            AddTile(still, Presets.Custom, "Custom", "The colors you paint key by key.");
            AddTile(still, Off, "Off", null);
            if (_lightPills.ContainsKey(_set.LightMode)) _lightPills[_set.LightMode].IsChecked = true;

            foreach (int c in new[] { 0xFFFFFF, 0xFF2010, 0xFF8000, 0xFFD000, 0x20E040, 0x00E5FF, 0x2060FF, 0x8000FF, 0xFF20A0, 0x000000 }) AddSwatch(c);
            _picker = new ColorPicker();
            var any = Dot(0); any.ToolTip = Ui.T("More Colors");
            any.MouseLeftButtonUp += (s, e) => _picker.Open(any, _brush, c => { _brush = c; MarkSwatch(); }, null);
            F<StackPanel>("Swatches").Children.Add(any);
            MarkSwatch();
            F<Button>("FillAll").Click += (s, e) =>
            {
                if (_show == null) return;
                foreach (Key k in Layout.Keys) _set.CustomColors[k.Light] = _brush;
                UseCustom(); Save();
            };

            var speed = F<Slider>("Speed");
            speed.ValueChanged += (s, e) => { if (_barBusy || _loading) return; _set.Light(_set.LightMode).Speed = (int)speed.Value; ApplyLight(); };
            speed.LostMouseCapture += (s, e) => Save();
            speed.LostKeyboardFocus += (s, e) => Save();
            var reverse = F<ToggleButton>("Reverse");
            reverse.Click += (s, e) => { _set.Light(_set.LightMode).Reverse = reverse.IsChecked == true; ApplyLight(); Save(); };
            F<Button>("ResetLight").Click += (s, e) =>
            {
                int at = _set.Lights.FindIndex(x => x.Id == _set.LightMode);
                _set.Lights[at] = Effects.Find(_set.LightMode).Defaults();
                F<StackPanel>("Slots").Tag = null;
                ApplyLight(); Save();
            };

            var bright = F<Slider>("Bright");
            bright.Value = _set.Brightness;
            bright.ValueChanged += (s, e) => { if (_loading) return; _fnLevel = false; _set.Brightness = (int)bright.Value; if (_set.LightMode != "" && !_testing) ApplyLight(); if (_show != null) _show.FullPower(); };
            bright.LostMouseCapture += (s, e) => Save();
            bright.LostKeyboardFocus += (s, e) => Save();

            var test = F<ToggleButton>("KeyTest");
            test.Click += (s, e) => { if (test.IsChecked == true) LightOnly(null); else EndTest(); };
            _w.PreviewKeyDown += (s, e) =>
            {
                if (_settings.Pressed(e)) { e.Handled = true; return; }
                if (test.IsChecked == true) e.Handled = true; // PressKey shows which one it was
            };
            InputLanguageManager.Current.InputLanguageChanged += (s, e) => SyncLanguage();

            foreach (string n in new[] { "ModelPopup", "NightPopup", "LivePopup" }) { var pop = F<Popup>(n); pop.Opened += (s, e) => Motion.Enter((FrameworkElement)pop.Child, 0, 10); }
            _w.Activated += (s, e) => Smooth(); _w.Deactivated += (s, e) => Smooth();
            F<Button>("BannerClose").Click += (s, e) => F<Border>("Banner").Visibility = Visibility.Collapsed;
            F<Button>("BannerAction").Click += (s, e) => { F<Border>("Banner").Visibility = Visibility.Collapsed; if (_bannerAction != null) _bannerAction(); };
            F<CheckBox>("RearOn").IsChecked = _set.RearOn;
            F<CheckBox>("RearOn").Click += (s, e) => SetRear(F<CheckBox>("RearOn").IsChecked == true);
            F<Button>("NightSet").Click += (s, e) => _nightPanel.Open(F<Button>("NightSet"));
            F<Button>("Compare").Click += (s, e) => CompareModes();
            F<Button>("Quit").Click += (s, e) => Shutdown();
            var auto = F<CheckBox>("AutoStart");
            if (_demo) auto.IsChecked = false;
            else Task.Run(() => { AutoStart.Update(); RigTrim.Keeper.Update(); return new[] { AutoStart.Exists(), RigTrim.Keeper.Exists() }; }).ContinueWith(t => { if (t.IsFaulted) { Log("tasks: " + t.Exception.InnerException); return; } _app.Dispatcher.BeginInvoke((Action)(() => { auto.IsChecked = t.Result[0]; _trim.Keep = t.Result[1]; })); });
            auto.Click += async (s, e) =>
            {
                if (_demo) return;
                bool on = auto.IsChecked == true;
                auto.IsEnabled = false;
                string error = await Task.Run(() => AutoStart.Set(on));
                auto.IsEnabled = true;
                if (error != null) { auto.IsChecked = !on; Banner(error); }
            };
        }

#if DEMO
        static RigTrim.FakeSystem Fake;
#endif
        static RigTrim.ISystem DemoSystem()
        {
#if DEMO
            return Fake = new RigTrim.FakeSystem();
#else
            return null;
#endif
        }

        static readonly string[] Pages = { "Home", "Lights", "Rear", "Fans", "Power", "Profiles", "Activity", "Optimize", "Settings" };

        /// <summary>Shows one page. The others stay loaded but are not drawn.</summary>
        void Go(string page)
        {
            if (_testing && page != "Lights") EndTest();
            if (_rearPanel != null && page != "Rear") _rearPanel.Leave();
            string old = _page; _page = page;
            foreach (string n in Pages) F<UIElement>("Page" + n).Visibility = n == page ? Visibility.Visible : Visibility.Collapsed;
            F<RadioButton>("Nav" + page).IsChecked = true;
            if (old != page) Motion.Enter(F<FrameworkElement>("Page" + page), 0, Array.IndexOf(Pages, page) > Array.IndexOf(Pages, old) ? 18 : -18, 280);
            if (page == "Optimize") _trim.Open(); else if (page == "Profiles") _profiles.Open(); else if (page == "Power") { ReadCell(); ShowBoost(); if (F<RadioButton>("TabCell").IsChecked == true) FindCharge(); }
            if (page != "Settings") _settings.Stop(); MeterPace(); if (page == "Activity" || page == "Settings") MeterTick(); if (page == "Settings") ShowMini();
            _cpuGauge.Rest(); _gpuGauge.Rest(); _cpuHome.Rest(); _gpuHome.Rest(); if (_last != null) Gauges(_last);
            Paint(_frame != null && _set.LightMode != "" ? _frame : StillColors(_set.LightMode));
        }

        /// <summary>In a big window everything grows with it, instead of leaving empty parts around the same small controls.</summary>
        void Zoom()
        {
            double z = Math.Floor(Math.Min(_w.ActualWidth / 1200, _w.ActualHeight / 800) * 20 + 0.01) / 20; z = Math.Max(1, Math.Min(2, z));
            if (z == _zoom) return; _zoom = z; ((FrameworkElement)_w.Content).LayoutTransform = z == 1 ? Transform.Identity : new ScaleTransform(z, z);
        }
        double _zoom = 1;

        /// <summary>The empty part of the left side: the back of the laptop, and below it the readings if they fit.</summary>
        void FitSpare()
        {
            var spare = F<Grid>("Spare"); double room = LayoutInformation.GetLayoutSlot(spare).Height - spare.Margin.Top, back = 20 + 164 * RearView.Tall;
            bool drawing = room >= back; // in a low window the readings take its place
            F<UIElement>("SideRear").Visibility = drawing ? Visibility.Visible : Visibility.Collapsed; F<Border>("SideStats").Margin = new Thickness(0, drawing ? 10 : 0, 0, 0);
            double left = drawing ? room - back - 10 : room; // for the readings
            F<UIElement>("SideStats").Visibility = left >= 62 ? Visibility.Visible : Visibility.Hidden;
            F<Border>("SideHistory").Height = Math.Max(0, Math.Min(150, left - 70)); F<UIElement>("SideHistory").Visibility = left >= 110 ? Visibility.Visible : Visibility.Collapsed;
        }

        void ShowRear()
        {
            Interlocked.Exchange(ref _rearPending, 0);
            var z = _set.RearZones; if (_rear == null) return;
            foreach (var v in new[] { _back, _sideBack })
            {
                v.HasHalo = z == null || z.Any(r => r >= RearRole.Halo && r <= RearRole.HaloRight); v.HasHead = z == null || z.Contains(RearRole.Head);
                int whole = _rear.Screen(RearRole.Halo); bool sides = z != null && (z.Contains(RearRole.HaloLeft) || z.Contains(RearRole.HaloRight));
                v.SetColors(sides ? _rear.Screen(RearRole.HaloLeft) : whole, sides ? _rear.Screen(RearRole.HaloRight) : whole, _rear.Screen(RearRole.Head));
            }
        }

        void Paint(int[] colors)
        {
            if (_page == "Lights") _keys.SetColors(colors); else if (_page == "Home") _glow.SetColors(colors);
            _strip.Show(colors, _keys.Shine);
        }

        // ---------- model ----------

        void UseModel(string id)
        {
            if (_demo) { Banner("The app restarts with " + (id == null ? "the detected model" : Models.Find(id).Name) + "."); F<Popup>("ModelPopup").IsOpen = false; return; }
            _set.Model = id; _set.RearZones = null; _set.RearGuessed = false; _set.RearMethod = 0;
            Restart();
        }

        void TryKeyboard() { _set.TryKeyboard = _keyboard; if (!_demo) Restart(); }

        void Restart()
        {
            Save(); Log("restart");
            using (Process.Start(new ProcessStartInfo(Assembly.GetExecutingAssembly().Location, "--after") { UseShellExecute = false })) { }
            Shutdown();
        }

        /// <summary>A light preset with a small picture of itself, which moves under the mouse.</summary>
        void AddTile(Panel host, string id, string name, string tip)
        {
            AddPill(host, _lightPills, id, name, "lights", tip, PickLight);
            var t = _thumbs[id] = new LightThumb(Effects.Find(id), () => _set.Light(id), () => StillColors(id));
            var r = _lightPills[id];
            var box = new StackPanel();
            box.Children.Add(t);
            box.Children.Add(new TextBlock { Text = Ui.T(name), HorizontalAlignment = HorizontalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(-3, 3, -3, 0) });
            r.Content = box;
            System.Windows.Automation.AutomationProperties.SetName(r, name);
            r.SetResourceReference(FrameworkElement.StyleProperty, "Tile");
            r.MouseEnter += (s, e) => t.Play(true);
            r.MouseLeave += (s, e) => t.Play(false);
        }

        /// <summary>The strongest color of the current lights, made light enough to read on the dark window.</summary>
        int AccentNow()
        {
            var p = Effects.Find(_set.LightMode);
            var from = p != null ? _set.Light(p.Id).Colors : _set.LightMode == Presets.Custom ? StillColors(Presets.Custom) : new int[0];
            double best = 0.15, h = 0, s = 0;
            foreach (int c in from) { double hh, ss, vv; Effects.ToHsv(c, out hh, out ss, out vv); if (ss * vv > best) { best = ss * vv; h = hh; s = ss; } }
            return best == 0.15 ? 0x3DDBC1 : Effects.Hsv(h, Math.Min(0.72, s), 1);
        }

        void SetAccent(int c)
        {
            _accent = c;
            _w.Resources["Accent"] = Draw.B(c);
            _w.Resources["AccentSoft"] = Draw.B(c, 0.15);
        }

        void FadeAccent()
        {
            int from = _accent, to = AccentNow(), step = 0;
            if (_accentTimer != null) { _accentTimer.Stop(); _accentTimer = null; }
            if (from == to) return;
            if (!Motion.On || !_visible) { SetAccent(to); return; }
            _accentTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
            _accentTimer.Tick += (s, e) => { SetAccent(Effects.Mix(from, to, ++step / 16.0)); if (step >= 16 && _accentTimer != null) { _accentTimer.Stop(); _accentTimer = null; } };
            _accentTimer.Start();
        }

        static void AddPill(Panel host, Dictionary<string, RadioButton> map, string id, string name, string group, string tip, Action<string> pick)
        {
            var r = new RadioButton { Content = Ui.T(name), GroupName = group, ToolTip = Ui.T(tip) };
            r.SetResourceReference(FrameworkElement.StyleProperty, "Seg");
            r.Click += (s, e) => pick(id);
            host.Children.Add(r);
            map[id] = r;
        }

        // ---------- fans ----------

        void ShowCurves(string id)
        {
            var p = Presets.Fans.FirstOrDefault(x => x.Id == id);
            _cpu.Points = p != null ? p.Cpu.ToList() : _set.CustomCpu;
            _gpu.Points = p != null ? p.Gpu.ToList() : _set.CustomGpu;
            F<TextBlock>("FanHint").Text = Ui.T(p != null ? p.Hint
                : id.StartsWith("bios:") ? Presets.ProfileHint(Convert.ToByte(id.Substring(5), 16))
                : id == Presets.Custom ? "Drag the points to shape your curve. Near 0% it is as quiet as Dell's Quiet mode, the slowest the BIOS allows."
                : "Pick a preset or a Dell mode. Until then, the app only shows readings.");
        }

        void CurveEdited()
        {
            _set.CustomCpu = _cpu.Points.ToList(); _set.CustomGpu = _gpu.Points.ToList();
            // Editing any preset turns it into "Custom". The fans only follow if curves were already on.
            bool live = _fans != null && _fans.CurvesOn;
            Save();
            if (live) { AgainFan(Presets.Custom); return; }
            ShowCurves(Presets.Custom);
            F<TextBlock>("FanHint").Text = Ui.T("Saved. Pick Custom to use it.");
        }

        // ---------- are the Dell modes any good? ----------

        bool _comparing;

        /// <summary>Tries every Dell mode for a while under the load there is now, and says which ones make a difference.</summary>
        async void CompareModes()
        {
            if (_comparing) { _comparing = false; return; }
            if (_fans == null || _topTest || FindRival() != null) return;
            _comparing = true; F<Button>("Compare").Content = Ui.T("Stop");
            string before = _activeFan, trying = null; int wait = _demo ? 100 : 20000, gap = _demo ? 50 : 1000;
            var all = new List<ModeTest>();
            foreach (byte id in _fans.Hardware.Profiles)
            {
                string pill = trying = "bios:" + id.ToString("X2");
                Banner("Comparing Dell modes: " + Presets.ProfileName(id) + ", " + (all.Count + 1) + " of " + _fans.Hardware.Profiles.Length + ". Leave your programs as they are. It takes about two minutes.");
                if (!await SetFan(pill, true)) break;
                for (int i = 0; i < 20 && _comparing; i++) await Task.Delay(wait / 20);
                var test = new ModeTest { Name = Presets.ProfileName(id) };
                for (int i = 0; i < 6 && _comparing && _activeFan == pill; i++) { await Task.Run(() => test.Add(_demo ? new[] { 3500, 4100, 18, 45 } : PowerUse.Read(_fans.Hardware))); await Task.Delay(gap); }
                if (!_comparing || _activeFan != pill || _quitting) break; // stopped, or a mode was picked by hand
                Log("compare: " + test); all.Add(test);
            }
            bool done = all.Count == _fans.Hardware.Profiles.Length; _comparing = false;
            if (_quitting) return;
            F<Button>("Compare").Content = Ui.T("Compare");
            if (before != "" && (done || _activeFan == trying)) await SetFan(before, true);
            Banner(done ? ModeTest.Verdict(all) : "The comparison was stopped.");
            Log("compare: " + (done ? ModeTest.Verdict(all) : "stopped"));
        }

        // ---------- top speed ----------

        bool Measured { get { return _set.TopRpm != null && _set.TopRpm.Length == 2 && _set.TopFor == _product; } }
        static string N(int rpm) { return rpm.ToString("N0", System.Globalization.CultureInfo.InvariantCulture); }

        void ShowTop()
        {
            int c = _fans.TopRpm[0], g = _fans.TopRpm[1];
            F<TextBlock>("FanTop").Text = c == 0 || g == 0 ? "" : Ui.T((Measured ? "Top Speed: CPU " : "Listed by the BIOS: CPU ") + N(c) + " · GPU " + N(g) + " RPM");
        }

        /// <summary>Only when the user asks. The engine puts the fan mode back by itself, also if the app closes.</summary>
        async void FindTop()
        {
            if (_fans == null || _comparing || _fanBusy) return;
            if (_topTest) { await Task.Run(() => _fans.StopTest()); return; }
            string error = FindRival();
            if (error == null)
                try { await Task.Run(() => { if (!_demo) Watchdog.Launch(); _fans.StartTest(); }); _topTest = true; }
                catch (HardwareException e) { error = e.Message; }
                catch (System.ComponentModel.Win32Exception e) { error = "The fan safety process could not start: " + e.Message; }
                catch (IOException e) { error = "The fan state could not be saved: " + e.Message; }
            Log("top speed: " + (error ?? "started"));
            if (error != null) { Banner(error); return; }
            F<Button>("FanTest").Content = Ui.T("Stop"); F<UIElement>("Compare").IsEnabled = false;
            _logReadings = 26;
        }

        void TopDone(int[] best)
        {
            _topTest = false; F<Button>("FanTest").Content = Ui.T("Find Top Speed"); F<UIElement>("Compare").IsEnabled = true;
            Log("top speed: " + (best == null ? "stopped" : best[0] + " / " + best[1]));
            if (best == null) return;
            string found = "CPU fan " + N(best[0]) + " RPM, GPU fan " + N(best[1]) + " RPM";
            // Fans that ignored the command would leave a number that is too low.
            bool good = Enumerable.Range(0, 2).All(i => { int listed = _fans.Hardware.ListedRpm(i); return best[i] >= (_real.Tested ? 4400 : listed > 0 ? listed * 6 / 10 : 1500); });
            if (good) { _set.TopRpm = best; _set.TopFor = _product; _fans.TopRpm[0] = best[0]; _fans.TopRpm[1] = best[1]; Save(); ShowTop(); }
            Banner(good ? "Top speed found: " + found + ". It is saved, and your fan mode is back." : "The fans did not reach full speed (" + found + "), so nothing was saved. Your fan mode is back.");
        }

        async void ApplyFan(string id) { await SetFan(id, false); }

        /// <summary>The same mode again with something new in it. The one of a profile is still not the user's choice.</summary>
        async void AgainFan(string id) { await SetFan(id, id == _profileFan); }

        /// <summary>"auto" is for battery changes: the mode the user picked stays saved.</summary>
        int _fanAt = Environment.TickCount - 1;
        async Task<bool> SetFan(string id, bool auto)
        {
            if (_fans == null || _fanBusy) { MarkFan(); return false; }
            string rival = FindRival();
            if (rival != null) { Log("blocked: " + id + ", " + rival); MarkFan(); if (!auto) RivalBanner(rival, id); return false; }
            _fanBusy = true;
            // Curves return to the mode they started from, and that must not be the battery one.
            bool leaveLowPower = _activeFan == LowPower && (auto || _set.FanBefore != null);
            ShowCurves(id);
            List<CurvePoint> c = _cpu.Points.ToList(), g = _gpu.Points.ToList();
            string error = null;
            try
            {
                await Task.Run(() =>
                {
                    if (id.StartsWith("bios:")) _fans.UseBios(Convert.ToByte(id.Substring(5), 16));
                    else
                    {
                        if (leaveLowPower) _fans.UseBios(_fans.Hardware.BalancedProfile);
                        if (!_demo) Watchdog.Launch();
                        _fans.UseCurves(c, g, id);
                    }
                });
            }
            catch (HardwareException e) { error = e.Message; }
            catch (System.ComponentModel.Win32Exception e) { error = "The fan safety process could not start: " + e.Message; }
            catch (IOException e) { error = "The fan state could not be saved: " + e.Message; }
            _fanBusy = false; _fanAt = Environment.TickCount;
            Log("fans: " + id + (error == null ? " ok" : " failed: " + error));
            _logReadings = 16;
            if (error != null) Banner(error);
            else
            {
                _activeFan = id;
                if (!auto) { _set.FanMode = id; _set.FanBefore = null; Save(); }
                if (_rivalBanner) { _rivalBanner = false; F<Border>("Banner").Visibility = Visibility.Collapsed; }
            }
            MarkFan();
            ShowCurves(_activeFan);
            Pace();
            return error == null;
        }

        void MarkFan()
        {
            foreach (var p in _fanPills.Concat(_homePills)) p.Value.IsChecked = p.Key == _activeFan;
            _cpu.Active = _gpu.Active = _fans != null && _fans.CurvesOn;
        }

        void Show(Snapshot s)
        {
            if (_quitting) return;
            if (_topTest && !s.Testing) TopDone(s.Best);
            if (s.Message != null) { Log("engine: " + s.Message); if (s.Rival) RivalBanner(s.Message, _set.FanMode); else Banner(s.Message); }
            if (s.NoEffect)
            {
                string wanted = s.Tag;
                Log("engine: the fans ignored the curve in Balanced");
                Banner("In Balanced, this laptop does not let the app speed up the fans, so Balanced is back in control. Dell's manual mode can do it, but it also turns on the turbo light on F1.", "Use Manual Mode",
                    () => { _set.ManualFans = _fans.Manual = true; Save(); AgainFan(wanted); });
            }
            if (s.Valid && _logReadings > 0)
            {
                _logReadings--;
                Log("cpu " + s.Temp[0] + " C " + s.Rpm[0] + " rpm " + s.Boost[0] + "%, gpu " + s.Temp[1] + " C " + s.Rpm[1] + " rpm " + s.Boost[1] + "%, profile 0x" + s.Profile.ToString("X") + ", turbo " + s.Turbo);
            }
            if (!s.Valid) { F<TextBlock>("Status").Text = Ui.T("No Readings"); return; }

            // Reflect what the laptop is really doing, even if the change came from outside.
            if (!_fanBusy && !s.Testing && unchecked(s.At - _fanAt) > 0) // not one that was read before the last change
            {
                string real = s.Curves ? s.Tag : s.Profile == 0 ? "" : "bios:" + s.Profile.ToString("X2");
                if (real != _activeFan) { _activeFan = real; MarkFan(); ShowCurves(_activeFan); }
            }
            if (s.Orphan && !_orphan) Banner("The fans were left in manual mode and no program is controlling them. Pick a preset or a Dell mode.");
            _orphan = s.Orphan;
            HistoryView.Add(DateTime.Now, s.Temp[0], s.Temp[1]);
            _seen = s; FollowTurbo(s); Warm(Math.Max(s.Temp[0], s.Temp[1]));
            if (!_w.IsVisible && _tray != null) { _tray.Text = "CPU " + s.Temp[0] + "°  GPU " + s.Temp[1] + "°"; return; }

            SyncLanguage(); // it can also change while another program is in front
            _last = s; Gauges(s);
            F<TextBlock>("SideCpu").Text = s.Temp[0] + "°   " + N(s.Rpm[0]) + " RPM"; F<TextBlock>("SideGpu").Text = s.Temp[1] + "°   " + N(s.Rpm[1]) + " RPM";
            _sideHistory.InvalidateVisual(); if (_page == "Power") _history.InvalidateVisual();
            string name = _fanPills.ContainsKey(_activeFan) ? (string)_fanPills[_activeFan].Content : "";
            F<TextBlock>("Status").Text = Ui.T(s.Testing ? "Finding the Top Speed: " + N(s.Rpm[0]) + " and " + N(s.Rpm[1]) + " RPM" : s.Emergency ? "Heat Protection: Fans at 100%"
                : s.Curves ? "Active Curve: " + name
                : s.Orphan ? "Fans in Manual Mode, Not Controlled"
                : s.Profile == 0 ? "Read Only: Another Program Controls the Fans"
                : "BIOS Control: " + Presets.ProfileName(s.Profile));
            _cpu.Active = _gpu.Active = s.Curves;
            _cpu.LiveTemp = s.Temp[0]; _gpu.LiveTemp = s.Temp[1];
            _cpu.InvalidateVisual(); _gpu.InvalidateVisual();
        }

        Snapshot _last;

        void Gauges(Snapshot s)
        {
            if (_page != "Home" && _page != "Fans") return;
            bool home = _page == "Home";
            for (int i = 0; i < 2; i++)
            {
                string how = s.Testing ? "Finding the top speed" : !s.Curves ? "Set by the BIOS" : s.Profile == 0 ? "Fan at " + s.Boost[i] + "%" : "Dell " + Presets.ProfileName(s.Profile) + " + " + s.Boost[i] + "%";
                if (!s.Testing && Measured) how += " · " + Math.Min(100, s.Rpm[i] * 100 / Math.Max(1, _set.TopRpm[i])) + "% of top speed";
                (home ? i == 0 ? _cpuHome : _gpuHome : i == 0 ? _cpuGauge : _gpuGauge).Show(s.Temp[i], s.Rpm[i], Ui.T(how));
            }
        }

        string FindRival() { return _demo ? _demoRival : FanEngine.FindRival(); }

        /// <summary>One click closes the other fan program and turns on what the user wanted.</summary>
        void RivalBanner(string text, string mode)
        {
            string id = mode != "" && _fanPills.ContainsKey(mode) ? mode : "bios:" + _fans.Hardware.BalancedProfile.ToString("X2");
            Banner(text, "Close It and Use " + (string)_fanPills[id].Content, async () =>
            {
                string error = null;
                try { await Task.Run(() => { if (_demo) _demoRival = null; else FanEngine.CloseRivals(); }); }
                catch (HardwareException e) { error = e.Message; }
                Log("close other fan program: " + (error ?? "ok"));
                if (error != null) Banner(error); else ApplyFan(id);
            });
            _rivalBanner = true;
        }

        int _logReadings;
        bool _rivalBanner;

        /// <summary>Small local log of fan actions, to find out what happened on the real laptop.</summary>
        void Log(string line)
        {
            if (_demo) return;
            try
            {
                string path = Path.Combine(Settings.Folder, "log.txt");
                if (File.Exists(path) && new FileInfo(path).Length > 200000) File.Delete(path);
                File.AppendAllText(path, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss ") + line + "\r\n");
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        // ---------- lights ----------

        void PickLight(string id) { StopTest(); OwnLight(); _set.LightMode = id; ApplyLight(); Save(); }

        /// <summary>Colors for modes that do not move.</summary>
        int[] StillColors(string mode)
        {
            var p = Effects.Find(mode);
            if (p != null) return p.Frame(0, _set.Light(mode));
            return Layout.Keys.Select(k => mode == Presets.Custom ? _set.CustomColors[k.Light] : 0).ToArray();
        }

        /// <summary>Fn+F7, as printed on the keyboard: off, medium, high.</summary>
        bool _fnLevel; // the keyboard itself is doing the dimming, after Fn+F7

        /// <summary>The level to put in the colors. When the keyboard dims them, they go at full strength, or it would count twice.</summary>
        int Sent { get { return !_fnLevel ? Level : _battery && _set.DimKeys ? 25 : 100; } }

        /// <summary>Fn+F7 changed the level inside the keyboard. The slider, the picture and the rear lights follow.</summary>
        void FnLevel(int level)
        {
            if (_quitting || _testing || _set.LightMode == "") return;
            Log("Fn+F7: " + level);
            _fnLevel = true; _set.Brightness = level;
            _loading = true; F<Slider>("Bright").Value = level; _loading = false;
            ApplyLight(); Save();
        }

        void NextBrightness()
        {
            F<Slider>("Bright").Value = LightKey.Next(_set.Brightness);
            Log("Ctrl+Alt+F7: brightness " + _set.Brightness + ", " + _set.LightMode);
            Save();
            if (_show != null) Task.Delay(150).ContinueWith(t => { if (!_quitting) _show.FullPower(); });
        }


        /// <summary>Only while Test Keys is on, and only for keys that do not type anything.</summary>
        void SpecialKey(string code)
        {
            Log("test keys: special " + code);
            Banner("That is a special key (" + code + ").");
        }

        static string ReactiveTip(string id)
        {
            switch (id)
            {
                case "ripple": return "Every key is a drop on a lake. Random drops fall when you are not typing.";
                case "rainbowring": return "Every key sends out a rainbow.";
                case "burst": return "A flash around the key.";
                case "lightning": return "A bolt strikes through the key.";
                case "laser": return "Light shoots along the row.";
                case "afterglow": return "Keys light up and fade.";
                case "meter": return "Fills up the faster you type.";
                case "heatmap": return "Shows the keys you use most. It starts over when you change the preset or quit.";
                default: return null;
            }
        }

        /// <summary>A key went down. It only becomes light; never log or store it.</summary>
        void PressKey(Key k)
        {
            if (_show == null) return;
            if (!_testing) _show.Press(k); else if (_w.IsActive) LightOnly(k);
        }

        static Key Vk(int vk) { return Layout.Keys.First(x => x.Vk == vk); }

        /// <summary>Draws the letters of the language that Windows + Space selected.</summary>
        void SyncLanguage() { if (Arg("--language") == null) _keys.SetLanguage(KeyNames.Current()); }

        void ApplyLight()
        {
            LightBar(); ApplyRear(); ApplyLive();
            _keys.Shine = _glow.Shine = _set.LightMode == "" ? 1 : V5.Look(Level);
            F<TextBlock>("HomeStyle").Text = Ui.T(_show == null ? "Not available on this laptop yet" : _set.LightMode == "" ? "Pick a style in Lighting" : _set.LightMode == Off ? "Off" : _set.LightMode == Presets.Custom ? "Custom" : Effects.Find(_set.LightMode).Name);
            LightThumb thumb; if (_thumbs.TryGetValue(_set.LightMode, out thumb)) thumb.InvalidateVisual();
            FadeAccent();
            var now = Effects.Find(_set.LightMode);
            if (!_watch.Set(_show != null && now != null && now.Reactive)) Banner("Windows did not let the app see key presses, so this preset will not react.");
            if (_show == null || _set.LightMode == "") { _keys.Dim = _glow.Dim = _show == null; Paint(StillColors(_set.LightMode)); return; }
            var p = Effects.Find(_set.LightMode);
            if (p != null) _show.Play(p, _set.Light(p.Id), Sent);
            else _show.Still(StillColors(_set.LightMode), Sent);
        }

        /// <summary>The switch in the window and in the tray menu.</summary>
        void SetRear(bool on)
        {
            if (_rear == null) return;
            if (_set.RearZones == null) { F<CheckBox>("RearOn").IsChecked = _set.RearOn; ShowWindow(); Go("Rear"); return; } // the app does not know yet which lights those are
            _set.RearOn = on; OwnRear(); ApplyRear(); Save();
        }

        // ---------- schedule ----------

        /// <summary>Runs every 20 seconds, at the start and after sleep. Does nothing unless some hours just started or ended.</summary>
        void SyncNight()
        {
            if (_quitting || _loading) return;
            if (_profileLight != null && _set.NightKeys.Before == null && _set.NightKeys.Covers(_now())) DropProfileLight(); // the schedule keeps the user's own style, not the one of a profile
            bool keys = Night.Keys(_set, _now()), rear = Night.Rear(_set, _now());
            if (!keys && !rear) return;
            _themeBack = null; F<Button>("ThemeBack").Visibility = Visibility.Hidden; // it would bring back the lights of the other hours
            if (keys)
            {
                Log("schedule: keyboard " + (_set.NightKeys.Before != null ? "starts, " + _set.NightKeys.Action : "ends"));
                _loading = true; F<Slider>("Bright").Value = _set.Brightness; _loading = false;
                if (_lightPills.ContainsKey(_set.LightMode)) _lightPills[_set.LightMode].IsChecked = true;
                _fnLevel = false; StopTest(); ApplyLight(); if (_show != null) _show.FullPower();
            }
            if (rear) { Log("schedule: rear " + (_set.NightRear.Before != null ? "starts, " + _set.NightRear.Action : "ends")); ApplyRear(); if (_rearPanel != null && !_rearPanel.Searching) _rearPanel.Draw_(); }
            Save();
        }

        /// <summary>A schedule was edited. If its hours are running, it ends and starts again with the new values.</summary>
        void NightChanged(bool rear)
        {
            var n = rear ? _set.NightRear : _set.NightKeys;
            if (n.Before != null) { bool on = n.On; n.On = false; SyncNight(); n.On = on; }
            SyncNight(); Save();
        }

        // The halo and the alienhead of a profile are never written over the user's: they only count while it is on.
        string _rearFree, _rearSeen = "";
        /// <summary>What the active profile asks of them, "" = nothing.</summary>
        string RearAsk { get { return _does == null || _does.Halo == "" && _does.Head == "" ? "" : (_profile.Id ?? _profile.Exe) + " " + _does.Halo + " " + _does.Head; } }
        /// <summary>The user's own lights count: no profile asks for others, something was changed by hand since, or it is the time of the schedule.</summary>
        bool RearMine { get { string ask = RearAsk; return ask == "" || ask == _rearFree || _set.NightRear.Before != null; } }
        /// <summary>The user changed them while a profile is on: from now on theirs count.</summary>
        void OwnRear() { if (!RearMine) _rearFree = RearAsk; }
        RearLight RearLook(bool head) { var theirs = RearMine ? null : RearLight.Read(head ? _does.Head : _does.Halo); if (theirs != null) return theirs; var own = head ? _set.Head : _set.Halo; if (_set.RearOn) return own; own = own.Copy(); own.Mode = RearLight.Off; return own; }
        bool RearLit { get { return RearMine ? _set.RearOn : RearLook(false).Mode != RearLight.Off || RearLook(true).Mode != RearLight.Off; } }

        /// <summary>What the user set by hand in the pages, as a profile.</summary>
        AppProfile OwnSetup()
        {
            var night = _set.NightKeys.Before; bool rear = _rear != null && _model.HasRear && _set.RearZones != null; string fan = OwnFan ?? "";
            var p = new AppProfile { Fan = _fanPills.ContainsKey(fan) ? fan : "", Light = night != null ? night.LightMode : _set.LightBefore ?? _set.LightMode, Boost = _set.Boost, Watts = _set.HoldOn ? _set.HoldWatts : -1, Live = _set.HeatKeys > 0 ? _set.ChargeKeys ? Ready.LiveBoth : Ready.LiveHeat : _set.ChargeKeys ? Ready.LiveCharge : Ready.LiveNone,
                Halo = !rear ? "" : _set.RearOn ? _set.Halo.Word : RearLight.Off, Head = !rear ? "" : _set.RearOn ? _set.Head.Word : RearLight.Off };
            p.Clean(); return p;
        }

        void ApplyRear()
        {
            F<CheckBox>("RearOn").IsChecked = RearLit; F<TextBlock>("RearTip").Text = Ui.T(RearMine ? "Click the halo or the alienhead to turn it on or off." : _profile.Name + " sets these lights while it is on. Change something here and yours come back."); bool busy = _barBusy; _barBusy = true; F<Slider>("RearBright").Value = _set.RearLevel; _barBusy = busy;
            if (_rear == null || _rearPanel.Searching) return;
            if (_set.RearZones == null) { _rear.Rest(); return; }
            _rear.Play(_set.RearZones, RearLook(false), RearLook(true), !(_battery && _set.RearSave) || !RearMine && _set.Using != "", /* on battery a profile picked by hand still counts, as with the fans */ Level * _set.RearLevel / 100, _battery && _set.DimKeys ? (_set.RearLevel + 3) / 4 : _set.RearLevel);
        }

        void PaintKey(Key k)
        {
            if (_show == null) return;
            // Clicking a key tries a reactive preset. Painting over a still one starts from it.
            var p = Effects.Find(_set.LightMode);
            if (p != null && p.Reactive) { _show.Press(k); return; }
            if (p != null && p.Animated) return;
            if (_set.LightMode == Off || p != null)
            {
                int[] c = StillColors(_set.LightMode);
                for (int i = 0; i < c.Length; i++) _set.CustomColors[Layout.Keys[i].Light] = c[i];
            }
            _set.CustomColors[k.Light] = _brush;
            UseCustom();
        }

        void UseCustom()
        {
            StopTest(); OwnLight();
            _set.LightMode = Presets.Custom;
            _lightPills[Presets.Custom].IsChecked = true;
            ApplyLight();
        }

        /// <summary>Shows only the controls that the current preset really has.</summary>
        /// <summary>The extra frames are only for a window in use, with the charger.</summary>
        void Smooth() { Motion.Rich = !_battery && _w.IsActive; }

        string _barFor;
        void LightBar()
        {
            var p = Effects.Find(_set.LightMode);
            Func<bool, Visibility> v = on => on ? Visibility.Visible : Visibility.Collapsed;
            F<UIElement>("PaintBar").Visibility = v(p == null);
            F<UIElement>("EffectBar").Visibility = v(p != null);
            if (_barFor != _set.LightMode) { if (_barFor != null) Motion.Enter(F<FrameworkElement>(p == null ? "PaintBar" : "EffectBar"), 10, 0); _barFor = _set.LightMode; }
            if (p == null) return;
            var q = _set.Light(p.Id);
            F<UIElement>("ColorGroup").Visibility = v(p.MaxColors > 0);
            F<UIElement>("SpeedGroup").Visibility = v(p.Animated);
            F<UIElement>("Reverse").Visibility = v(p.Directional);
            F<UIElement>("TapHint").Visibility = v(p.Reactive);
            _barBusy = true;
            F<Slider>("Speed").Value = q.Speed;
            F<ToggleButton>("Reverse").IsChecked = q.Reverse;
            _barBusy = false;

            var slots = F<StackPanel>("Slots");
            bool same = slots.Tag as string == p.Id && slots.Children.OfType<Border>().Count() == q.Colors.Length;
            if (same) { for (int i = 0; i < q.Colors.Length; i++) ((Border)slots.Children[i]).Background = Draw.B(q.Colors[i]); return; }
            slots.Children.Clear(); slots.Tag = p.Id;
            for (int i = 0; i < q.Colors.Length; i++)
            {
                int at = i;
                var b = Dot(q.Colors[i]);
                b.ToolTip = Ui.T(p.MaxColors > p.MinColors ? "Click to change. Right-click to remove." : "Click to change.");
                b.MouseLeftButtonUp += (s, e) => _picker.Open(b, q.Colors[at], c => { q.Colors[at] = c; ApplyLight(); }, Save);
                b.MouseRightButtonUp += (s, e) =>
                {
                    if (q.Colors.Length <= p.MinColors) return;
                    q.Colors = q.Colors.Where((c, n) => n != at).ToArray(); ApplyLight(); Save();
                };
                slots.Children.Add(b);
            }
            if (q.Colors.Length < p.MaxColors)
            {
                var add = new Button { Content = "+", ToolTip = Ui.T("Add a color") };
                add.SetResourceReference(FrameworkElement.StyleProperty, "Flat");
                add.Click += (s, e) => { q.Colors = q.Colors.Concat(new[] { Effects.Hue(q.Colors.Length * 0.38) }).ToArray(); ApplyLight(); Save(); };
                slots.Children.Add(add);
            }
        }

        static Border Dot(int c)
        {
            return new Border { Width = 26, Height = 26, CornerRadius = new CornerRadius(13), Margin = new Thickness(0, 0, 6, 0), Background = Draw.B(c), BorderBrush = Draw.B(0x4A4E57), BorderThickness = new Thickness(2), Cursor = Cursors.Hand };
        }

        void AddSwatch(int c)
        {
            var b = Dot(c); b.Tag = c;
            if (c == 0) b.ToolTip = Ui.T("No Light");
            b.MouseLeftButtonUp += (s, e) => { _brush = c; MarkSwatch(); };
            F<StackPanel>("Swatches").Children.Add(b);
        }

        void MarkSwatch()
        {
            bool known = false;
            foreach (Border b in F<StackPanel>("Swatches").Children)
            {
                bool on = b.Tag != null ? (int)b.Tag == _brush : !known;
                if (b.Tag == null) { b.Background = on ? (Brush)Draw.B(_brush) : Rainbow; }
                b.BorderBrush = Draw.B(on ? 0xF1F2F4 : 0x4A4E57);
                known |= on;
            }
        }

        static readonly Brush Rainbow = new LinearGradientBrush(new GradientStopCollection {
            new GradientStop(Color.FromRgb(255, 60, 60), 0), new GradientStop(Color.FromRgb(255, 220, 60), 0.35),
            new GradientStop(Color.FromRgb(60, 230, 160), 0.65), new GradientStop(Color.FromRgb(90, 120, 255), 1) }, 45);

        void ShowFrame()
        {
            Interlocked.Exchange(ref _framePending, 0);
            var f = _frame;
            if (f != null && _set.LightMode != "") Paint(f);
        }

        void LightOnly(Key k) { _show.Over = null; if (_fnLevel) { _fnLevel = false; _show.FullPower(); } _show.Still(Layout.Keys.Select(x => x == k ? 0xFFFFFF : 0).ToArray(), 100); _testing = true; _keys.Shine = 1; _watch.Set(false, true); }

        void StopTest() { F<ToggleButton>("KeyTest").IsChecked = false; _testing = false; }
        void EndTest() { StopTest(); _watch.Set(false); if (_set.LightMode == "") _show.Still(StillColors(Presets.Custom), Level); else ApplyLight(); }

        // ---------- battery ----------

        /// <summary>Keyboard brightness to use now. On battery it is a quarter, so the slider still works.</summary>
        int Level { get { return _battery && _set.DimKeys ? (_set.Brightness + 3) / 4 : _set.Brightness; } }

        // ---------- processor boost and battery health ----------

        /// <summary>The one in use: the profile of the open program wins while it is open.</summary>
        string BoostNow { get { return _does != null && _does.Boost != "" ? _does.Boost : _set.Boost; } }

        void SetBoost(string id)
        {
            if (_does != null && _does.Boost != "" && id != _does.Boost) Banner(_profile.Name + " sets the processor while it is on. Your choice starts when it ends.");
            _set.Boost = id; ShowBoost(); Save(); SyncPower();
        }

        void ShowBoost()
        {
            foreach (var p in _boostPills.Concat(_homeBoost)) p.Value.IsChecked = p.Key == BoostNow;
            F<TextBlock>("BoostHint").Text = Ui.T(LowOn ? "Low Power is on, and its lower limit comes first." : (_does != null && _does.Boost != "" ? "Set by " + _profile.Name + ". " : "") + BoostMode.Hint(BoostNow));
            bool own = BoostNow == BoostMode.Custom; F<UIElement>("BoostOwn").IsEnabled = own; F<UIElement>("BoostOwn").Opacity = own ? 1 : 0.45; ShowHold();
        }

        async void ReadCell()
        {
            if (_cellBusy) return; _cellBusy = true; var old = _cell;
            try { _cell = await Task.Run(() => _demo ? BatteryHealth.Demo() : BatteryHealth.Read(old)); } catch (Exception e) { Log("battery health: " + e.Message); }
            _cellBusy = false; if (_quitting || _cell == null) return;
            if (old == null) Log("battery health: " + _cell.Percent + "%, " + _cell.Holds + ", cycles " + _cell.Count + ", " + _cell.Flow + ", charger " + _cell.PluggedIn);
            bool warn; string say = _cell.Advice(_power.Charge, out warn);
            F<TextBlock>("CellHealth").Text = _cell.Percent < 0 ? "–" : _cell.Percent + "%"; F<TextBlock>("CellHolds").Text = _cell.Holds; int full = Math.Max(0, Math.Min(100, _cell.Percent)); ((ColumnDefinition)_w.FindName("CellFull")).Width = new GridLength(full, GridUnitType.Star); ((ColumnDefinition)_w.FindName("CellLost")).Width = new GridLength(100 - full, GridUnitType.Star); F<TextBlock>("CellCycles").Text = _cell.Count; F<TextBlock>("CellFlow").Text = Ui.T(_cell.Flow);
            F<TextBlock>("CellAdvice").Text = Ui.T(say); F<TextBlock>("CellAdvice").Foreground = Draw.B(warn ? 0xFFB454 : 0x9A9FA9);
        }

        // ---------- themes ----------

        void UseTheme(Theme t)
        {
            OwnLight(); OwnRear(); var back = t.Use(_set); var first = _themeBack; _themeBack = first == null ? back : () => { back(); first(); }; // Undo goes back to the start, not one theme
            F<Button>("ThemeBack").Visibility = Visibility.Visible; LightsChanged();
        }

        /// <summary>The style or its colors were changed by the app and not with the tiles.</summary>
        void LightsChanged()
        {
            StopTest(); if (_lightPills.ContainsKey(_set.LightMode)) _lightPills[_set.LightMode].IsChecked = true;
            F<StackPanel>("Slots").Tag = null; if (_rearPanel != null && !_rearPanel.Searching) _rearPanel.Draw_(); ApplyLight(); Save();
        }

        // ---------- profiles ----------

        AppProfile _profile; string _profileLight, _profileFan = "", _fanWas = "", _fanTried = ""; bool _checking; System.Windows.Threading.DispatcherTimer _appClock;

        /// <summary>Looks at the open programs only if there is a profile to follow.</summary>
        void WatchApps()
        {
            if (_appClock != null && Following) _appClock.Start();
            _again = _checking; CheckApps();
        }

        /// <summary>There is a profile to follow, or one that is not undone yet because the fans were busy.</summary>
        bool Following { get { return _set.Using != "" || _set.LongAuto || _dellTurbo || _set.ProfilesOn && _set.Profiles.Any(p => !p.Empty) || _profile != null || _profileFan != "" || _profileLight != null; } }

        /// <summary>The switch in Power that uses Long Battery says what it does now.</summary>
        void ShowLong() { var p = Ready.Find(_set, "battery"); F<TextBlock>("LongName").Text = p.Name + (p.Name.EndsWith("Profile") ? "" : " Profile"); F<TextBlock>("LongHint").Text = _profiles.Describe(p) + "."; }

        async void CheckApps()
        {
            if (_checking || _quitting || _loading) return; _checking = true;
            try
            {
                AppProfile want = _dellTurbo ? Ready.Find(_set, Ready.Turbo) : Ready.Find(_set, _set.Using); var all = _set.Profiles.ToList(); var now = _profile;
                if (want == null && _set.LongAuto && _power.OnBattery) want = Ready.Find(_set, "battery");
                if (want == null && _set.ProfilesOn && all.Any(p => !p.Empty)) want = await Task.Run(() => { bool mine; string front = _apps.Front(out mine); return AppProfile.Pick(all, _apps.Running(), front, mine, now); });
                if (_quitting) return;
                if (want != _set.Mine && _set.Using == "" && _dellTurbo == false && want != null && !all.Contains(want) && !(want.Id == "battery")) want = null;
                bool other = want != _profile; if (other) { _lowOver = false; _rearFree = null; } _profile = want; _does = Ready.Does(_set, want);
                if (other) Log("profile: " + (want == null ? "none" : (want.Id ?? want.Exe) + ", fans " + _does.Fan + ", light " + _does.Light + ", boost " + _does.Boost + ", watts " + _does.Watts + ", live " + _does.Live + ", halo " + _does.Halo + ", alienhead " + _does.Head)); _profiles.Mark();
                string power = PowerNow; if (power != _boostSeen) { _boostSeen = power; ShowLow(); ShowBoost(); MeterPace(); SyncPower(); }
                string live = _does == null ? "" : _does.Live; if (live != _liveSeen) { _liveSeen = live; ApplyLive(); }
                string rear = RearAsk; if (rear != _rearSeen) { _rearSeen = rear; ApplyRear(); }
                ProfileLight(); await ProfileFan();
            }
            finally { _checking = false; if (_appClock != null && !Following) _appClock.Stop(); }
            if (_again) { _again = false; CheckApps(); }
        }
        string PowerNow { get { return BoostNow + " " + WattsNow + " " + LowOn; } }
        string _boostSeen, _liveSeen = ""; bool _again; AppProfile _does; // what the active profile really changes

        /// <summary>The user is about to choose a style while the one of a profile is on: from now on theirs counts, also after a crash.</summary>
        void OwnLight() { if (_set.LightBefore == null) return; if (_set.LightMode == _profileLight) _set.LightMode = _set.LightBefore; _set.LightBefore = null; }

        void DropProfileLight() { if (_set.LightMode == _profileLight && _set.LightBefore != null) _set.LightMode = _set.LightBefore; _set.LightBefore = _profileLight = null; } // a style picked by hand meanwhile stays

        void ProfileLight()
        {
            string want = _does != null && _lightPills.ContainsKey(_does.Light) && _set.NightKeys.Before == null && _set.LightMode != "" ? _does.Light : null;
            if (want == _profileLight) return;
            if (_profileLight != null) DropProfileLight();
            if (want != null) { _set.LightBefore = _set.LightMode; _set.LightMode = _profileLight = want; }
            LightsChanged();
        }

        /// <summary>The mode of the user, whatever a profile set.</summary>
        string OwnFan { get { return _set.FanMode != "" ? _set.FanMode : _profileFan != "" ? _fanWas : _activeFan; } }

        async Task ProfileFan()
        {
            if (_fans == null || !_fans.Hardware.CanWrite || _fanBusy || _topTest || _comparing) return;
            // Without the charger, Battery Mode decides, except over a profile that was picked by hand.
            string want = _does != null && !_dellTurbo && _fanPills.ContainsKey(_does.Fan) && !(_power.OnBattery && _set.Saver && _set.Using == "") ? _does.Fan : "";
            if (want != _fanTried) _fanTried = "";
            if (want == _profileFan || want != "" && want == _fanTried) return;
            if (want == "")
            {
                string mine = _profileFan, back = _power.OnBattery && _set.Saver && _set.FanBefore != null ? LowPower : OwnFan; _profileFan = "";
                if (_activeFan == mine && back != mine && _fanPills.ContainsKey(back)) await SetFan(back, true); // a mode picked by hand meanwhile stays
                return;
            }
            if (_profileFan == "") _fanWas = _set.FanBefore ?? _activeFan;
            if (_activeFan == want || await SetFan(want, true)) _profileFan = want; else _fanTried = want; // once: another fan program may be in charge
        }

        void BatterySwitch(string name, bool on, Action<bool> set)
        {
            var c = F<CheckBox>(name);
            c.IsChecked = on;
            c.Click += (s, e) => { set(c.IsChecked == true); Save(); SyncPower(); };
        }

        /// <summary>Whether the limits apply now: switched on by hand, or by itself on battery.</summary>
        bool LowOn { get { return !TurboOn && (_set.LowNow || _power.OnBattery && _set.LowAuto && !_lowSkip); } }
        /// <summary>Turbo is the one profile that pauses Low Power too.</summary>
        bool TurboOn { get { return _does != null && _does.Id == Ready.Turbo && !_lowOver; } }
        bool _lowOver; // Low Power was switched on by hand while an open program asks for Turbo

        /// <summary>The main switch, in Power, Overview and the tray. Off on battery lasts until the charger is back; the On Battery option is not touched.</summary>
        void SetLow(bool on)
        {
            if (on && TurboOn) { if (_dellTurbo || _set.Using != "") { _dellTurbo = false; UseProfile("", false); _profile = _does = null; } else _lowOver = true; }
            bool auto = _power.OnBattery && _set.LowAuto;
            _lowSkip = auto && !on;
            if (!on || !auto) _set.LowNow = on;
            ShowLow(); Save(); SyncPower();
        }

        /// <summary>The main switch shows what is happening, whoever turned it on. The one in Overview is bound to it.</summary>
        void ShowLow() { F<CheckBox>("LowNow").IsChecked = LowOn; }

        void LimitSlider(string name, int value, Action<int> set)
        {
            var s = F<Slider>(name);
            s.Value = value; set(value);
            s.ValueChanged += (o, e) => { set((int)s.Value); if (!s.IsMouseCaptureWithin) { Save(); SyncPower(); } };
            s.LostMouseCapture += (o, e) => { Save(); SyncPower(); }; // applied once, when the drag ends
        }

        /// <summary>Another power plan was picked in Windows, and the processor limits are still on the old one.</summary>
        bool PlanMoved { get { string p = _saver.State.CapPlan; if (p == null || _saving) return false; try { return _power.GetPlan() != new Guid(p); } catch (HardwareException) { return false; } } }

        /// <summary>Applies or undoes the battery savings. One run at a time; a change in the middle runs it again.</summary>
        async void SyncPower()
        {
            if (_syncing) { _syncAgain = true; return; }
            _syncing = true;
            try { do
            {
                _syncAgain = false; _boostSeen = PowerNow;
                bool battery = _power.OnBattery, woke = _woke;
                _woke = false;
                if (!battery) _lowSkip = false;
                ShowLow();
                var o = new BatteryOptions { Hz60 = _set.Hz60, Saver = _set.Saver && !TurboOn, Limit = !TurboOn && (_set.LowNow || battery && _set.LowAuto && !_lowSkip), Boost = BoostNow, BoostP = _set.BoostP, BoostE = _set.BoostE, Hold = WattsNow > 0, CpuMhz = _set.CpuMax, GpuMhz = _set.GpuMax };
                // Windows also reports every change in charge, so skip the runs with nothing new.
                string state = battery + " " + o.Hz60 + " " + o.Saver + " " + (o.Limit ? o.CpuMhz + "/" + o.GpuMhz : "boost " + o.Boost + (o.Boost == BoostMode.Custom ? " " + o.BoostP + "/" + o.BoostE : "")) + (o.Hold ? " hold" : "") + " " + _set.DimKeys + " " + _set.RearSave;
                int charge = _power.Charge;
                F<TextBlock>("BatteryNow").Text = Ui.T(battery ? "On Battery" : "Plugged In") + (charge >= 0 ? " · " + charge + "%" : "");
                if (state == _syncedAs && !woke && !PlanMoved && (battery || _saver.State.Hz == 0)) continue;
                string error = null;
                _saving = true; if (!_demo && (o.Hold || o.Caps != null)) try { Watchdog.Launch(); } catch (System.ComponentModel.Win32Exception e) { Log("watchdog: " + e.Message); }
                try { await Task.Run(() => _saver.Sync(o, battery, woke)); }
                catch (HardwareException e) { error = e.Message; }
                catch (IOException e) { error = "The battery state could not be saved: " + e.Message; }
                catch (UnauthorizedAccessException e) { error = "The battery state could not be saved: " + e.Message; }
                _saving = false; if (_quitting) return;
                Log("power: " + (battery ? "battery" : "charger") + " " + state + (error == null ? " ok" : " failed: " + error));
                if (error != null) Banner(error);
                else if (o.Limit && _saver.GpuProblem != null) { Log("gpu limit: " + _saver.GpuProblem); Banner("The CPU is limited, but the GPU did not accept its limit: " + _saver.GpuProblem); }
                ShowBoost();
                F<TextBlock>("LowState").Text = Ui.T(!o.Limit ? "No Limits" : _saver.GpuProblem != null ? "Limiting the CPU" : "Limiting the CPU and GPU");
                if (battery != _battery && _set.LongAuto) WatchApps();
                bool redraw = battery != _battery || state != _syncedAs;
                _battery = battery; Smooth(); _syncedAs = state;
                if (redraw && _set.LightMode != "" && !_testing) ApplyLight();
                if (redraw) { ApplyRear(); if (_rear != null) _rear.Reclaim(); }
                await FansForPower(battery && o.Saver);
                if (_quitting) return;
                Pace();
            } while (_syncAgain); }
            catch (Exception e) { Log("power: " + e); if (!_quitting) Banner("The power settings could not be changed: " + e.Message); }
            finally { _syncing = _saving = false; }
        }

        async Task FansForPower(bool low)
        {
            if (_fans == null || !_fans.Hardware.CanWrite || !_fanPills.ContainsKey(LowPower)) return;
            while (_fanBusy) await Task.Delay(100);
            if (_quitting) return;
            if (low && !_lowPowerDone)
            {
                _lowPowerDone = true; // once per unplug: a mode picked by hand on battery stays
                string before = OwnFan;
                if (_set.FanBefore != null || before == "" || before == LowPower || FindRival() != null) return;
                _set.FanBefore = before; Save();
                if (!await SetFan(LowPower, true)) { _set.FanBefore = null; Save(); } else if (_set.Using != "" && _profileFan != "") { _profileFan = ""; WatchApps(); } // the profile picked by hand takes them again
            }
            else if (!low)
            {
                _lowPowerDone = false;
                string back = _set.FanBefore;
                if (back == null) return;
                if (_activeFan == LowPower && _fanPills.ContainsKey(back)) await SetFan(back, true);
                _set.FanBefore = null; Save();
            }
        }

        /// <summary>How often the sensors are read. Slower next to the clock, and slowest on battery when no curve needs them.</summary>
        void Pace() { if (_fans != null) _fans.SetPeriod(_visible ? 1500 : _battery && !_fans.CurvesOn ? 10000 : 2500); }

        // ---------- app ----------

        void OnPower(object sender, PowerModeChangedEventArgs e)
        {
            if (e.Mode == PowerModes.StatusChange)
                _app.Dispatcher.BeginInvoke((Action)(async () => { await Task.Delay(1500); if (!_quitting) SyncPower(); }));
            else if (e.Mode == PowerModes.Suspend) { if (_fans != null) _fans.Stop(); }
            else if (e.Mode == PowerModes.Resume)
                _app.Dispatcher.BeginInvoke((Action)(async () =>
                {
                    await Task.Delay(4000);
                    if (_quitting) return;
                    if (_set.FanMode != "" && !_set.FanMode.StartsWith("bios:") && _set.FanBefore == null) ApplyFan(_set.FanMode);
                    _profileFan = ""; // the next look at the open programs sets it again
                    _fnLevel = false; if (_set.LightMode != "" && !_testing) ApplyLight();
                    if (_show != null) _show.Reclaim();
                    if (_rear != null) _rear.Reclaim();
                    SyncNight();
                    _hold = null; _woke = true; SyncPower();
                }));
        }

        void BuildTray()
        {
            _tray = new Forms.NotifyIcon { Text = AppInfo.Name, Visible = true };
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("app.ico")) _tray.Icon = new System.Drawing.Icon(s, Forms.SystemInformation.SmallIconSize);
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("app.ico")) _w.Icon = BitmapFrame.Create(s, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            var menu = new Forms.ContextMenuStrip();
            menu.Items.Add(Ui.T("Open"), null, (s, e) => ShowWindow());
            menu.Items.Add(new Forms.ToolStripSeparator());
            foreach (var p in _fanPills)
            {
                string id = p.Key;
                if (!p.Value.IsEnabled) continue;
                menu.Items.Add(Ui.T((id.StartsWith("bios:") ? "Dell Mode: " : "Fan Curve: ") + (string)p.Value.Content), null, (s, e) => ApplyFan(id)).Tag = id;
            }
            menu.Items.Add(new Forms.ToolStripSeparator());
            var many = new Forms.ToolStripMenuItem(Ui.T("Profile")); many.DropDownItems.Add(Ui.T("Automatic"), null, (s, e) => UseProfile("", false)).Tag = "";
            many.DropDownOpening += (s, e) => { while (many.DropDownItems.Count > 1) many.DropDownItems.RemoveAt(1); foreach (var p in Ready.Every(_set)) { string id = p.Id; many.DropDownItems.Add(p.Name, null, (o, a) => UseProfile(id, false)).Tag = id; } foreach (var i in many.DropDownItems.OfType<Forms.ToolStripMenuItem>()) i.Checked = (string)i.Tag == _set.Using; }; menu.Items.Add(many);
            var mini = new Forms.ToolStripMenuItem(Ui.T("Mini Monitor"), null, (s, e) => { _set.Mini.On = !_set.Mini.On; MiniChanged(); }); menu.Items.Add(mini);
            var low = new Forms.ToolStripMenuItem(Ui.T("Low Power"), null, (s, e) => SetLow(!LowOn));
            menu.Items.Add(low);
            var back = new Forms.ToolStripMenuItem(Ui.T("Rear Lights"), null, (s, e) => SetRear(!RearLit)) { Enabled = _rear != null && _model.HasRear };
            menu.Items.Add(back);
            menu.Items.Add(new Forms.ToolStripSeparator());
            menu.Items.Add(Ui.T("Quit"), null, (s, e) => Shutdown());
            menu.Opening += (s, e) => { foreach (var i in menu.Items.OfType<Forms.ToolStripMenuItem>()) i.Checked = i == mini ? _set.Mini.On : i == low ? LowOn : i == back ? RearLit : i.Tag != null && (string)i.Tag == _activeFan; };
            _tray.ContextMenuStrip = menu;
            _tray.MouseClick += (s, e) => { if (e.Button == Forms.MouseButtons.Left) ShowWindow(); };
        }

        void ShowWindow()
        {
            _visible = true; Motion.On = Motion.Wanted; ShowFrame(); ShowRear(); _w.Show(); _w.Activate(); Pace(); MeterPace();
            if (!_set.TourSeen && !_demo && !_tour.Open) _app.Dispatcher.BeginInvoke((Action)_tour.Welcome, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        }

        void HideWindow()
        {
            if (_rearPanel != null) _rearPanel.Leave();
            F<Popup>("NightPopup").IsOpen = F<Popup>("ModelPopup").IsOpen = F<Popup>("LivePopup").IsOpen = false; _settings.Stop();
            _w.Hide(); _visible = Motion.On = false; MeterPace(); foreach (var g in new[] { _cpuGauge, _gpuGauge, _cpuHome, _gpuHome }) g.Rest();
            Pace();
            using (var p = Process.GetCurrentProcess()) SetProcessWorkingSetSize(p.Handle, (IntPtr)(-1), (IntPtr)(-1));
        }

        void Banner(string text, string label = null, Action action = null)
        {
            _rivalBanner = false; _bannerAction = action; Sounds.Play(Sounds.Notice);
            F<Button>("BannerAction").Content = Ui.T(label);
            F<Button>("BannerAction").Visibility = action != null ? Visibility.Visible : Visibility.Collapsed;
            F<TextBlock>("BannerText").Text = Ui.T(text);
            F<Border>("Banner").Visibility = Visibility.Visible; Motion.Enter(F<Border>("Banner"), 0, -10);
            if (_tray != null && !_w.IsVisible) _tray.ShowBalloonTip(5000, AppInfo.Name, text, Forms.ToolTipIcon.Warning);
        }

        void Save()
        {
            if (_demo || _loading || _noSave) return;
            try { _set.Save(); } catch (IOException e) { Banner("The settings could not be saved: " + e.Message); }
        }

        void Shutdown()
        {
            if (_quitting) return;
            _quitting = true;
            if (_profileLight != null) DropProfileLight();
            Save();
            SystemEvents.PowerModeChanged -= OnPower;
            string left = null;
            try { _saver.Close(); }
            catch (Exception e) { left = e.Message; } // nothing may stop the way out
            if (_fans != null && _set.FanBefore != null && _activeFan == LowPower && FindRival() == null)
            {
                string b = _set.FanBefore;
                try { _fans.UseBios(b.StartsWith("bios:") ? Convert.ToByte(b.Substring(5), 16) : _fans.Hardware.BalancedProfile); _set.FanBefore = null; Save(); }
                catch (HardwareException e) { left = e.Message; }
            }
            string own = OwnFan; // curves return to the mode they started from, and a profile started them somewhere else
            if (_fans != null && _profileFan != "" && _activeFan == _profileFan && own.StartsWith("bios:")) try { _fans.UseBios(Convert.ToByte(own.Substring(5), 16)); } catch (HardwareException e) { left = e.Message; }
            if (_meterClock != null) _meterClock.Stop(); _osd.Close(); if (_mini != null) _mini.Close(); _trim.Disk.Stop(); _hot.Dispose(); Task.Run(() => _meter.Dispose()); _wantFrames = false; _frames.Dispose();
            _watch.Dispose(); if (_lightKey != null) _lightKey.Dispose();
            Log("quit: " + (left ?? "ok"));
            if (_fans != null) _fans.Dispose();
            if (_show != null) _show.Dispose();
            if (_rear != null) _rear.Dispose();
            if (_tray != null) { _tray.Visible = false; _tray.Dispose(); }
            _app.Shutdown();
        }

#if DEMO
        /// <summary>Uses the real window off screen, with simulated hardware: every control once, then CPU use.</summary>
        async Task<string> Smoke()
        {
            var log = new List<string>(); Action<string, bool> Is = (n, ok) => log.Add((ok ? "ok     " : "FAIL   ") + n);
            Action<ButtonBase> click = b => { var t = b as ToggleButton; if (t != null) t.IsChecked = b is RadioButton || t.IsChecked != true; b.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); };
            Func<StackPanel> slots = () => F<StackPanel>("Slots");
            if (Arg("--saved") != null) { await Task.Delay(2500); Is("starts with the saved fan mode", _activeFan == Arg("--saved") && _fanPills[_activeFan].IsChecked == true && F<Border>("Banner").Visibility != Visibility.Visible); }
            if (Arg("--quick") != null) return string.Join("\r\n", log);
            if (Arg("--part") == "tour") { await SmokeTour(Is, click); return string.Join("\r\n", log); }
            if (Arg("--part") == "new") { await SmokeNew(Is, click); return string.Join("\r\n", log); }
            if (Arg("--part") == "find")
            {
                Go("Rear"); await Task.Delay(400); Func<string, Button> press = t => Under<Button>(F<Panel>("RearBody")).FirstOrDefault(b => b.Content as string == t); var hw = (FakeRear)typeof(RearShow).GetField("_hw", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(_rear);
                Is("an undocumented laptop: nothing is lit before asking", _set.RearZones == null && hw.Calls == 0 && press("Start") != null); click(press("Start")); _w.UpdateLayout();
                foreach (string t in new[] { "Alienhead", "Keys, Left", "Keys, Middle Left", "Keys, Right" }) { await Task.Delay(300); _w.UpdateLayout(); Is("offers " + t, press(t) != null); click(press(t)); }
                await Task.Delay(600); Is("the answers are kept", _set.RearZones != null && _set.RearZones.SequenceEqual(new[] { 4, 6, 0, 7, 9 }) && Zoned && hw.At(2) == -1);
                return string.Join("\r\n", log);
            }
            if (Arg("--part") == "sizes")
            {
                _set.RearZones = new[] { 2, 3, 0, 4, 0 }; _rearPanel.Draw_(); click(_lightPills["wave"]);
                foreach (var size in new[] { new[] { 1040, 700 }, new[] { 1200, 800 }, new[] { 1707, 960 } }) { _w.Width = size[0]; _w.Height = size[1]; foreach (string one in Pages) { Go(one); if (one == "Power") PowerTab(false); foreach (string tab in one == "Power" ? new[] { "cpu", "cell" } : one == "Optimize" ? new[] { "Quick", "Startup", "Services", "Windows", "Disk", "Changes" } : new[] { "" }) { if (one == "Power") PowerTab(tab == "cell"); if (one == "Optimize") click(Under<RadioButton>(F<DependencyObject>("PageOptimize")).First(x => x.Name == "Nav" + tab)); await Task.Delay(350); _w.UpdateLayout(); var cut = CutOff(F<DependencyObject>("Page" + one)); Is("nothing cut off: " + size[0] + " " + one + " " + tab + (cut.Count == 0 ? "" : " | " + string.Join(" | ", cut.Take(8))), cut.Count == 0); } if (one == "Power") PowerTab(false); if (one == "Optimize") click(Under<RadioButton>(F<DependencyObject>("PageOptimize")).First(x => x.Name == "NavQuick")); if (one == "Activity") { MeterTick(); await Task.Delay(400); MeterTick(); } await Task.Delay(one == "Optimize" ? 900 : 300); await Picture(size[0] + "." + one); if (one == "Power") { PowerTab(true); await Task.Delay(400); await Picture(size[0] + ".PowerCell"); } if (one == "Optimize") { click((ButtonBase)_trim.View.FindName("NavDisk")); await Task.Delay(500); if (Under<Button>(_trim.Disk.View).Any(b => (b.Content as string) == "Scan")) click(Under<Button>(_trim.Disk.View).First(b => (b.Content as string) == "Scan")); await Task.Delay(500); await Picture(size[0] + ".Disk"); click((ButtonBase)_trim.View.FindName("NavQuick")); } }
                    _profiles.Show(""); await Task.Delay(300); await Picture(size[0] + ".Profiles1"); _set.Profiles.Add(new AppProfile { Exe = "blender", Name = "Blender", Use = "turbo" }); _set.Profiles.Add(new AppProfile { Exe = "steam", Name = "Steam", Fan = "gaming", Watts = 45 }); foreach (var x in _set.Profiles) x.Clean(); _profiles.Draw_(); Go("Profiles"); await Task.Delay(300); await Picture(size[0] + ".Profiles2"); foreach (string one in new[] { "", "turbo" }) { _profiles.Show(one); await Task.Delay(200); _w.UpdateLayout(); var cut = CutOff(F<DependencyObject>("PageProfiles")); Is("nothing cut off: " + size[0] + " Profiles, " + (one == "" ? "Automatic" : one) + (cut.Count == 0 ? "" : " | " + string.Join(" | ", cut.Take(8))), cut.Count == 0); } await Picture(size[0] + ".Profiles3"); _set.Profiles.Clear(); _profiles.Show("mine"); _profiles.Draw_(); }
                return string.Join("\r\n", log);
            }
            foreach (var p in _lightPills.ToList()) { click(p.Value); await Task.Delay(120); Is("light " + p.Key, _set.LightMode == p.Key && _frame != null); }
            click(_lightPills["wave"]); await Task.Delay(100);
            click(slots().Children.OfType<Button>().First());
            Is("add a color", _set.Light("wave").Colors.Length == 4 && slots().Children.OfType<Border>().Count() == 4);
            slots().Children[0].RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Right) { RoutedEvent = UIElement.MouseRightButtonUpEvent });
            Is("remove a color", _set.Light("wave").Colors.Length == 3 && _set.Light("wave").Colors[0] == 0x8000FF);
            slots().Children[0].RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = UIElement.MouseLeftButtonUpEvent });
            ((TextBox)((StackPanel)((StackPanel)((Border)_picker.Panel).Child).Children[1]).Children[1]).Text = "#123456";
            Is("pick a color", _set.Light("wave").Colors[0] == 0x123456);
            F<Slider>("Speed").Value = 90; Is("speed", _set.Light("wave").Speed == 90);
            click(F<ToggleButton>("Reverse")); Is("reverse", _set.Light("wave").Reverse);
            click(F<Button>("ResetLight")); Is("reset", _set.Light("wave").Speed == 50 && !_set.Light("wave").Reverse && _set.Light("wave").Colors[0] == 0x00E5FF && F<Slider>("Speed").Value == 50);
            click(_lightPills["solid"]); PaintKey(Layout.Keys[5]); await Task.Delay(150);
            Is("painting starts from a still preset", _set.LightMode == "custom" && _frame[5] == _brush && _frame[6] == 0xFFFFFF);
            click(F<ToggleButton>("KeyTest")); await Task.Delay(150); Is("test keys goes dark", _frame.All(c => c == 0));
            click(F<ToggleButton>("KeyTest")); await Task.Delay(150); Is("test keys gives the design back", _frame[6] == 0xFFFFFF);
            foreach (var p in _fanPills.ToList()) { click(p.Value); await Task.Delay(150); await Task.Delay(1600); Is("fans " + p.Key, _activeFan == p.Key && _fans.CurvesOn != p.Key.StartsWith("bios:") && p.Value.IsChecked == true); }
            Is("no warnings", F<Border>("Banner").Visibility != Visibility.Visible);
            _demoRival = "another program is running"; click(_fanPills["gaming"]);
            Is("another fan program: explains and does not touch the fans", F<Border>("Banner").Visibility == Visibility.Visible && !_fans.CurvesOn && _fanPills["gaming"].IsChecked == false && (string)F<Button>("BannerAction").Content == Ui.T("Close It and Use Gaming"));
            click(F<Button>("BannerAction")); await Task.Delay(400);
            Is("one click takes over", _fans.CurvesOn && _activeFan == "gaming" && F<Border>("Banner").Visibility != Visibility.Visible);
            _demoRival = "another program is running"; for (int i = 0; i < 60 && _fans.CurvesOn; i++) await Task.Delay(200);
            await Task.Delay(100);
            Is("steps aside and offers to take over again", !_fans.CurvesOn && F<Button>("BannerAction").Visibility == Visibility.Visible);
            click(F<Button>("BannerAction")); await Task.Delay(400);
            Is("takes over again", _fans.CurvesOn);
            // Reactive lights
            foreach (string id in Effects.All.Where(x => x.Reactive).Select(x => x.Id))
            {
                click(_lightPills[id]); await Task.Delay(150); var before = _frame;
                PressKey(Vk(71)); await Task.Delay(200);
                Is("reacts to a key: " + id, _watch.On && !_frame.SequenceEqual(before));
            }
            foreach (var p in _lightPills.ToList())
            {
                click(p.Value); F<Slider>("Bright").Value = 100; bool good = true;
                foreach (int want in new[] { 0, 50, 100 })
                {
                    NextBrightness(); await Task.Delay(120); int top = _fake.Sent.Where(x => x[1] == 0x8C && x[2] == 2).Max(x => { int m = 0; for (int i = 4; i + 4 <= 64 && x[i] != 0; i += 4) m = Math.Max(m, Math.Max(x[i + 1], Math.Max(x[i + 2], x[i + 3]))); return m; });
                    good &= want == 0 ? top == 0 : top <= (255 * want + 99) / 100 && (top > 0 || StillColors(p.Key).All(c => c == 0) || p.Key == "rainbowring" || p.Key == "afterglow");
                }
                Is("Fn+F7 changes the real keys in " + p.Key, good);
            }
            var rears = (FakeRear)typeof(RearShow).GetField("_hw", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(_rear);
            Func<string, Button> rearButton = n => { Func<DependencyObject, IEnumerable<Button>> walk = null; walk = o => LogicalTreeHelper.GetChildren(o).OfType<DependencyObject>().SelectMany(x => (x is Button ? new[] { (Button)x } : new Button[0]).Concat(walk(x))); return walk(F<Panel>("RearBody")).First(x => (string)x.Content == n); };
            Is("rear lights are left alone at first", rears.Calls == 0);
            _rearPanel.Draw_(); click(rearButton("Start")); await Task.Delay(300);
            Is("lights the first one only", rears.At(0) > 0 && rears.At(1) == -1);
            click(rearButton("Left of Halo")); await Task.Delay(250); click(rearButton("Right of Halo")); await Task.Delay(250);
            Is("switches off the ones already named", rears.At(0) == 0 && rears.At(1) == 0 && rears.At(3) > 0);
            click(rearButton("Alienhead")); await Task.Delay(250); click(rearButton("Nothing")); await Task.Delay(700);
            Is("never touches the likely power button", rears.At(2) == -1 && _set.RearZones.SequenceEqual(new[] { 2, 3, 0, 4, 0 }));
            click(_lightPills["solid"]); F<Slider>("Bright").Value = 100; await Task.Delay(1500);
            Is("halo and alienhead match the keys", rears.At(0) == 0xFFFFFF && rears.At(3) == 0xFFFFFF);
            NextBrightness(); await Task.Delay(500); Is("and follow Fn+F7", rears.At(0) == 0); F<Slider>("Bright").Value = 100;
            _set.Halo.Mode = RearLight.Color_; _set.Halo.Color = 0xFF0000; ApplyRear(); await Task.Delay(400); Is("halo with its own color", rears.At(1) == 0xFF0000 && rears.At(3) == 0xFFFFFF);
            SetRear(false); await Task.Delay(400); Is("one switch turns off the rear", rears.At(0) == 0 && rears.At(3) == 0 && F<CheckBox>("RearOn").IsChecked == false);
            SetRear(true); await Task.Delay(400); Is("and back on", rears.At(0) == 0xFF0000);
            Go("Rear"); await Task.Delay(300); Is("its page: controls for both, and the drawing shows the real colors", F<Panel>("RearBody").Children.OfType<System.Windows.Controls.Primitives.UniformGrid>().Single().Children.Count == 2 && _rear.Screen(RearRole.HaloLeft) == 0xFF0000 && _rear.Screen(RearRole.Head) == 0xFFFFFF);
            _rearPanel.Toggle(false); await Task.Delay(400); Is("a click on the halo turns only the halo off", rears.At(0) == 0 && rears.At(1) == 0 && rears.At(3) == 0xFFFFFF && _rear.Screen(RearRole.HaloLeft) == 0);
            _rearPanel.Toggle(false); await Task.Delay(400); Is("and another one brings back its color", rears.At(0) == 0xFF0000 && _set.Halo.Mode == RearLight.Color_);
            F<Slider>("RearBright").Value = 50; await Task.Delay(400); Is("its own brightness", rears.At(0) == V5.Led(255, 50) << 16 && _set.RearLevel == 50 && _set.Brightness == 100); F<Slider>("RearBright").Value = 100; await Task.Delay(300);
            click(F<Button>("RearFind")); click(rearButton("Start")); await Task.Delay(300); Go("Home"); await Task.Delay(400); Is("leaving the page stops the search and gives the lights back", !_rearPanel.Searching && rears.At(0) == 0xFF0000);
            // Fn+F7, as the keyboard does it
            Func<int> peak = () => _fake.Sent.Where(x => x[1] == 0x8C && x[2] == 2).Max(x => x.Skip(4).Where((v, i) => i % 4 != 0).Max(v => (int)v));
            foreach (string id in new[] { "solid", "rainbow", "ripple" })
            {
                click(_lightPills[id]); F<Slider>("Bright").Value = 60; await Task.Delay(800); bool good = true;
                foreach (int v in new[] { 0, 50, 100, 0, 50 }) { _fake.Level = v; await Task.Delay(700); good &= F<Slider>("Bright").Value == v && _set.Brightness == v && _fake.Level == v; }
                Is("the slider follows Fn+F7 in " + id, good);
                if (id == "solid") Is("and the level is not counted twice", peak() == 255 && Math.Abs(_keys.Shine - V5.Look(50)) < 0.01);
            }
            click(_lightPills["solid"]); F<Slider>("Bright").Value = 40; await Task.Delay(800);
            Is("moving the slider takes over again", _fake.Level == 100 && peak() == V5.Led(255, 40) && F<Slider>("Bright").Value == 40); F<Slider>("Bright").Value = 100; await Task.Delay(400);
            // The keyboard keeps its own Fn+F7 level only while the frames leave out "update"
            click(_lightPills["rainbow"]); await Task.Delay(400); Is("moving styles leave the Fn+F7 level alone", _fake.Sent.All(x => x[1] == 0x8C));
            click(_lightPills["solid"]); await Task.Delay(300); Is("and so does changing the style", _fake.Sent.All(x => x[1] == 0x8C));
            F<Slider>("Bright").Value = 60; await Task.Delay(300); Is("the slider wins over Fn+F7", _fake.Sent.Any(x => x[1] == 0x8B)); F<Slider>("Bright").Value = 100;
            // Schedule
            DateTime at = DateTime.Today.AddHours(21); _now = () => at; F<Slider>("Bright").Value = 100; click(_lightPills["wave"]);
            _set.NightKeys.On = true; NightChanged(false); _set.NightRear.On = true; NightChanged(true);
            Is("schedule waits for its hour", _set.Brightness == 100 && _set.RearOn);
            at = DateTime.Today.AddHours(23); SyncNight(); await Task.Delay(400);
            Is("turns off keys and rear", _set.Brightness == 0 && !_set.RearOn && rears.At(0) == 0 && F<Slider>("Bright").Value == 0);
            NextBrightness(); at = DateTime.Today.AddDays(1).AddHours(2); SyncNight(); Is("a change by hand stays after midnight", _set.Brightness == 50 && _set.LightMode == "wave");
            _set.NightKeys.Action = Schedule.Style; _set.NightKeys.StyleId = "breathing"; NightChanged(false); Is("editing it applies at once", _set.LightMode == "breathing" && _lightPills["breathing"].IsChecked == true && _set.Brightness == 100);
            at = DateTime.Today.AddDays(1).AddHours(6); SyncNight(); await Task.Delay(400);
            Is("everything comes back at the end", _set.LightMode == "wave" && _lightPills["wave"].IsChecked == true && _set.Brightness == 100 && _set.RearOn && rears.At(0) == 0xFF0000);
            _set.NightKeys.On = _set.NightRear.On = false; _now = () => DateTime.Now;
            string fanWas = _activeFan; click(F<Button>("Compare")); await Task.Delay(4500);
            Is("compares the Dell modes and goes back", !_comparing && F<TextBlock>("BannerText").Text.Contains("make no difference") && _activeFan == fanWas); click(F<Button>("BannerClose"));
            Is("the style panel is full", new[] { "ReactivePills", "MovingPills", "StillPills" }.All(x => F<Panel>(x).Children.Count == 8));
            click(_lightPills["wave"]); F<Slider>("Bright").Value = 100;
            foreach (int want in new[] { 0, 50, 100 }) { NextBrightness(); await Task.Delay(300); Is("Fn+F7 sets " + want + "%", _set.Brightness == want && F<Slider>("Bright").Value == want && Math.Abs(_keys.Shine * _keys.Shine * 100 - want) < 0.1); }
            click(F<ToggleButton>("KeyTest")); await Task.Delay(100); keybd_event(135, 0x76, 0, IntPtr.Zero); keybd_event(135, 0x76, 2, IntPtr.Zero); await Task.Delay(200);
            Is("test keys names special keys", F<Border>("Banner").Visibility == Visibility.Visible && F<TextBlock>("BannerText").Text.Contains("0x87"));
            click(F<ToggleButton>("KeyTest")); click(F<Button>("BannerClose"));
            int heard = 0; using (var w2 = new KeyWatch(vk => { heard++; }, null, (vk, make, flags) => vk == 135 ? Layout.Keys[0] : null))
            {
                _watch.Set(false); w2.Set(true); // F24, which does nothing, held with auto-repeat
                keybd_event(135, 0x76, 0, IntPtr.Zero); keybd_event(135, 0x76, 0, IntPtr.Zero); keybd_event(135, 0x76, 2, IntPtr.Zero);
                await Task.Delay(300); Is("hears a real key once (" + heard + ")", heard == 1);
            }
            click(_lightPills["wave"]); Is("stops listening with other presets", !_watch.On);

            // Movement: something is on its way right after the click, and it ends in its place
            Go("Fans"); await Task.Delay(400); click(_fanPills["silent"]); await Task.Delay(500); click(_fanPills["max"]); await Task.Delay(70);
            var mark = (FrameworkElement)_fanPills["max"].Template.FindName("mark", _fanPills["max"]); double way = mark.RenderTransform.Value.OffsetX; await Task.Delay(600);
            Is("the mark slides to the new option (" + way.ToString("0") + ")", way < -1 && Math.Abs(mark.RenderTransform.Value.OffsetX) < 0.01 && mark.Opacity == 1);
            Go("Lights"); await Task.Delay(500); F<Slider>("Bright").Value = 20; await Task.Delay(400); var track = (System.Windows.Controls.Primitives.Track)F<Slider>("Bright").Template.FindName("PART_Track", F<Slider>("Bright"));
            F<Slider>("Bright").Value = 100; double shown_ = track.Value; await Task.Delay(500); Is("a slider moves instead of jumping (" + shown_.ToString("0") + ")", shown_ < 99 && track.Value == 100 && _set.Brightness == 100);
            Go("Power"); await Task.Delay(60); double seen_ = F<UIElement>("PagePower").Opacity; await Task.Delay(500); Is("a page fades in (" + seen_.ToString("0.00") + ")", seen_ < 1 && F<UIElement>("PagePower").Opacity == 1);

            // Pages, model and top speed
            foreach (string page in Pages) { click(F<RadioButton>("Nav" + page)); await Task.Delay(150); Is("page " + page, Pages.All(x => F<UIElement>("Page" + x).IsVisible == (x == page))); }
            Go("Home"); await Task.Delay(300); Is("the overview shows the same", F<Slider>("HomeBright").Value == F<Slider>("Bright").Value && F<TextBlock>("HomeStyle").Text == "Wave" && F<CheckBox>("HomeRear").IsChecked == _set.RearOn);
            F<Slider>("HomeBright").Value = 30; Is("its slider is the real one", _set.Brightness == 30 && F<Slider>("Bright").Value == 30); F<Slider>("Bright").Value = 100; Is("in both directions", F<Slider>("HomeBright").Value == 100);
            click(F<CheckBox>("HomeRear")); Is("its rear switch too", !_set.RearOn && F<CheckBox>("RearOn").IsChecked == false); SetRear(true); Is("and it follows the other one", F<CheckBox>("HomeRear").IsChecked == true);
            click(_homePills["silent"]); await Task.Delay(400); Is("and its fan modes", _activeFan == "silent" && _fanPills["silent"].IsChecked == true && _homePills["silent"].IsChecked == true);
            click(_homePills["bios:A3"]); await Task.Delay(400); Is("and the Dell modes", _activeFan == "bios:A3" && _homePills["bios:A3"].IsChecked == true && _fanPills["bios:A3"].IsChecked == true && !_fans.CurvesOn); click(_homePills["silent"]); await Task.Delay(400);
            _modelPanel.Open(); await Task.Delay(200); Is("model window: every laptop, this one marked", F<Popup>("ModelPopup").IsOpen && Under<RadioButton>(F<Panel>("ModelBody")).Count(x => x.IsChecked == true) == 1 && Under<RadioButton>(F<Panel>("ModelBody")).Count() == Models.All.Count(m => m.Lights)); F<Popup>("ModelPopup").IsOpen = false;
            _fans.SetPeriod(150); click(F<Button>("FanTest")); await Task.Delay(500); Is("top speed: running", _topTest && (string)F<Button>("FanTest").Content == "Stop" && _fans.Hardware.ReadRpm(0) == 5200 && !F<UIElement>("Compare").IsEnabled);
            for (int i = 0; i < 60 && _topTest; i++) await Task.Delay(100); _fans.SetPeriod(60); await Task.Delay(1200); _fans.SetPeriod(150);
            Is("top speed: saved, shown, and the fan mode is back", !_topTest && Measured && F<TextBlock>("FanTop").Text == "Top Speed: CPU 5,200 · GPU 5,200 RPM" && _activeFan == "silent" && _fans.CurvesOn && _fans.Hardware.ReadRpm(0) < 3000 && F<UIElement>("Compare").IsEnabled); click(F<Button>("BannerClose"));
            click(F<Button>("FanTest")); await Task.Delay(200); click(F<Button>("FanTest")); await Task.Delay(300); Is("top speed: the button also stops it", !_topTest && _activeFan == "silent" && (string)F<Button>("FanTest").Content == "Find Top Speed"); Pace();

            // Battery
            var pw = (FakePower)_power; Guid plan = pw.Plan; Func<Task> settle = async () => { SyncPower(); await Task.Delay(900); };
            await settle(); Is("plugged in: changes nothing", pw.Hz == 240 && pw.Plan == plan && Level == 100);
            click(_fanPills["gaming"]); await Task.Delay(400);
            pw.Battery = true; await settle();
            Is("unplugged: 60 Hz, battery plan, Low Power and dim keys", pw.Hz == 60 && pw.Plan == BatterySaver.Balanced && _activeFan == LowPower && !_fans.CurvesOn && Level == 25 && _set.FanMode == "gaming");
            click(F<CheckBox>("Hz60")); await Task.Delay(500); Is("each switch works on its own", pw.Hz == 240 && pw.Plan != plan && !_set.Hz60);
            click(F<CheckBox>("Hz60")); await Task.Delay(500); Is("and back on", pw.Hz == 60);
            Is("unplugged: limits the CPU and GPU", pw.Gpu == 900 && pw.ReadDc(pw.Plan, BatterySaver.CpuGroup, BatterySaver.Caps[2]) == 1800);
            var lowNow = F<CheckBox>("LowNow"); var homeLow = F<CheckBox>("HomeLow");
            Is("unplugged: the main Low Power switch shows it is on", lowNow.IsChecked == true && homeLow.IsChecked == true && !_set.LowNow && F<TextBlock>("LowState").Text == "Limiting the CPU and GPU");
            click(lowNow); await Task.Delay(500); Is("the main switch turns it off on battery", pw.Gpu == 0 && lowNow.IsChecked == false && homeLow.IsChecked == false && _set.LowAuto && F<TextBlock>("LowState").Text == "No Limits");
            await settle(); Is("and it stays off", pw.Gpu == 0 && lowNow.IsChecked == false);
            click(homeLow); await Task.Delay(500); Is("and on again, from Overview", pw.Gpu == 900 && lowNow.IsChecked == true && homeLow.IsChecked == true && !_set.LowNow);
            click(F<CheckBox>("LowAuto")); await Task.Delay(500); Is("the On Battery option moves the main switch", pw.Gpu == 0 && lowNow.IsChecked == false && !_set.LowAuto);
            click(F<CheckBox>("LowAuto")); await Task.Delay(500); Is("in both directions", pw.Gpu == 900 && lowNow.IsChecked == true);
            click(lowNow); await Task.Delay(500); pw.Battery = false; await settle(); Is("plugged in: the main switch is off", lowNow.IsChecked == false && pw.Gpu == 0);
            pw.Battery = true; await settle(); Is("the next unplug turns it on again", lowNow.IsChecked == true && homeLow.IsChecked == true && pw.Gpu == 900);
            pw.Battery = false; await settle();
            Is("plugged in again: no limits", pw.Gpu == 0 && pw.ReadAc(plan, BatterySaver.CpuGroup, BatterySaver.Caps[2]) == 0 && F<TextBlock>("LowState").Text == "No Limits");
            click(F<CheckBox>("LowNow")); await Task.Delay(500);
            Is("Low Power works while plugged in", pw.Gpu == 900 && pw.ReadAc(plan, BatterySaver.CpuGroup, BatterySaver.Caps[2]) == 1800 && pw.Hz == 240 && _activeFan == "gaming");
            F<Slider>("CpuMax").Value = 1200; F<Slider>("GpuMax").Value = 600; await Task.Delay(700);
            Is("the sliders change the limits", pw.Gpu == 600 && pw.ReadAc(plan, BatterySaver.CpuGroup, BatterySaver.Caps[1]) == 1200);
            click(F<CheckBox>("LowNow")); await Task.Delay(500);
            pw.GpuError = "not supported"; click(F<CheckBox>("LowNow")); await Task.Delay(500);
            Is("says so if the GPU refuses", F<Border>("Banner").Visibility == Visibility.Visible && F<TextBlock>("LowState").Text == "Limiting the CPU");
            click(F<CheckBox>("LowNow")); await Task.Delay(500); pw.GpuError = null; click(F<Button>("BannerClose"));
            Is("plugged in again: everything is back", pw.Hz == 240 && pw.Plan == plan && _activeFan == "gaming" && _fans.CurvesOn && Level == 100 && _set.FanBefore == null);
            _fans.Stop(); Is("Low Power does not stick to the curves", _fans.Hardware.ReadProfile() == 0xA0);
            pw.Battery = true; await settle(); click(_fanPills["silent"]); await Task.Delay(400); await settle();
            Is("a fan mode picked on battery stays", _activeFan == "silent" && _fans.CurvesOn);
            pw.Battery = false; await settle(); Is("and is kept when plugged in", _activeFan == "silent" && _set.FanMode == "silent");
            click(_fanPills["bios:A4"]); await Task.Delay(400); pw.Battery = true; await settle();
            Is("Performance also gives way to Low Power", _activeFan == LowPower);
            _saver.Close(); Is("closing restores the screen and the plan", pw.Hz == 240 && pw.Plan == plan);
            Is("no battery warnings", F<Border>("Banner").Visibility != Visibility.Visible);
            pw.Battery = false; _battery = false;
            await SmokeNew(Is, click);
            // A picture of the real window, with its animations finished
            pw.Battery = false; _syncedAs = null; SyncPower(); click(_fanPills["gaming"]); click(_lightPills["ripple"]); PressKey(Vk(71)); await Task.Delay(500); PressKey(Vk(75)); await Task.Delay(700);
            foreach (string one in Pages)
            {
                Go(one); await Picture(one);
            }
            GC.Collect();
            using (var me = Process.GetCurrentProcess())
                foreach (string id in new[] { "rainbow", "ripple" })
                foreach (bool shown in new[] { true, false })
                {
                    if (shown) { ShowWindow(); click(_lightPills[id]); }
                    if (!shown) HideWindow();
                    await Task.Delay(1500); me.Refresh(); double t0 = me.TotalProcessorTime.TotalMilliseconds; var w = Stopwatch.StartNew();
                    await Task.Delay(4000); me.Refresh();
                    log.Add(id + ", " + (shown ? "window open: " : "in the tray: ") + ((me.TotalProcessorTime.TotalMilliseconds - t0) / w.ElapsedMilliseconds * 100 / Environment.ProcessorCount).ToString("0.00") + "% CPU, " + me.WorkingSet64 / 1048576 + " MB in use, " + me.PrivateMemorySize64 / 1048576 + " MB private");
                }
            return string.Join("\r\n", log);
        }
        async Task Picture(string name)
        {
            await Task.Delay(700); FitSpare(); var all_ = (FrameworkElement)_w.Content; var pic = new DrawingVisual(); var size = new Rect(0, 0, all_.ActualWidth * _zoom, all_.ActualHeight * _zoom);
            using (var dc = pic.RenderOpen()) { dc.DrawRectangle(_w.Background, null, size); dc.DrawRectangle(new VisualBrush(all_) { Stretch = Stretch.Fill, ViewboxUnits = BrushMappingMode.Absolute, Viewbox = size }, null, size); }
            var shot = new RenderTargetBitmap((int)size.Width * 3 / 2, (int)size.Height * 3 / 2, 144, 144, PixelFormats.Pbgra32); shot.Render(pic);
            var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(shot)); using (var o = File.Create(Arg("--smoke") + "." + name + ".png")) enc.Save(o);
        }

        /// <summary>The tutorial from start to end in every window size, and the sounds.</summary>
        async Task SmokeTour(Action<string, bool> Is, Action<ButtonBase> click)
        {
            _set.RearZones = new[] { 2, 3, 0, 4, 0 }; _rearPanel.Draw_(); click(_lightPills["wave"]); Func<string, Button> button = t => { _w.UpdateLayout(); return Under<Button>(_tour).First(b => b.IsVisible && b.Content as string == t); };
            int all = _tour.Parts.Sum(p => p.Steps.Count); Is("tutorial: does not open by itself in the tests, " + _tour.Parts.Count() + " parts, " + all + " steps", !_tour.Open); _set.TourSeen = false;
            foreach (var size in new[] { new[] { 1040, 700 }, new[] { 1200, 800 }, new[] { 1707, 960 } })
            {
                _w.Width = size[0]; _w.Height = size[1]; Go("Settings"); click(F<Button>("TourOpen")); await Task.Delay(300); Is("tutorial: starts with the list of parts", _tour.Open && _tour.Now == null && Under<ToggleButton>(_tour).Count(t => !(t is CheckBox)) == _tour.Parts.Count()); if (size[0] != 1040) await Picture(size[0] + ".TourWelcome");
                click(button("Start")); int seen = 0; var bad = new List<string>();
                while (_tour.Now != null && seen < 99)
                {
                    seen++; await Task.Delay(450); _w.UpdateLayout(); var s = _tour.Now; var c = _tour.Card; var lit = _tour.Lit; double w = _tour.ActualWidth, h = _tour.ActualHeight; string name = _tour.Part + " " + s.Title;
                    if (lit.IsEmpty || lit.Width < 40 || lit.Height < 20) bad.Add(name + ": nothing lit"); if (c.X < 0 || c.Y < 0 || c.Right > w || c.Bottom > h) bad.Add(name + ": card outside"); var both = Rect.Intersect(c, lit); if (!both.IsEmpty && both.Width * both.Height > lit.Width * lit.Height * 0.45) bad.Add(name + ": the card covers it"); bad.AddRange(CutOff(_tour).Select(x => name + ": " + x));
                    if (size[0] == 1200 || size[0] == 1040 && seen % 5 == 0) await Picture(size[0] + ".Tour" + seen.ToString("00")); click(button(Under<Button>(_tour).Any(b => b.IsVisible && b.Content as string == "Finish") ? "Finish" : "Next"));
                }
                Is("tutorial at " + size[0] + ": every step shows its part " + string.Join("; ", bad), bad.Count == 0 && seen == all); await Task.Delay(200); Is("tutorial: ends where it started", _tour.Open && _page == "Settings"); click(button("Done")); Is("tutorial: closes, and will not open by itself again", !_tour.Open && _set.TourSeen);
            }
            click(F<Button>("TourOpen")); await Task.Delay(100); foreach (var t in Under<ToggleButton>(_tour).Where(t => !(t is CheckBox)).ToList()) if (t.Content as string != "Cooling" && t.Content as string != "Profiles") click(t);
            click(button("Start")); await Task.Delay(100); Is("tutorial: only the parts that were picked", _tour.Part == "Cooling" && _page == "Fans"); click(button("Next")); click(button("Back")); Is("tutorial: goes back", _tour.Now.Title == "Choose a Fan Mode"); click(button("Skip This Part")); await Task.Delay(100); Is("tutorial: skips a part", _tour.Part == "Profiles" && _page == "Profiles");
            click(button("End")); Is("tutorial: can end at any moment", !_tour.Open); click(F<Button>("TourOpen")); await Task.Delay(50); click(button("Skip Tutorial")); Is("tutorial: can be skipped whole", !_tour.Open);
            Go("Settings"); await Picture("SoundSettings"); Is("settings: author and version", F<TextBlock>("About").Text == Version + " by EBurb");
            var level = Under<RadioButton>(F<Border>("SoundHost")).ToDictionary(r => (string)r.Tag); click(level["faint"]); await Task.Delay(60); int n = Sounds.Count; click(F<RadioButton>("NavFans")); await Task.Delay(60); Is("sounds: opening a page", Sounds.Count == n + 1 && Sounds.Last == Sounds.Page); click(_lightPills["solid"]); await Task.Delay(60); Is("sounds: picking an option", Sounds.Last == Sounds.Pick);
            click(F<CheckBox>("RearOn")); await Task.Delay(60); bool one = Sounds.Last == (_set.RearOn ? Sounds.On : Sounds.Not); click(F<CheckBox>("RearOn")); await Task.Delay(60); Is("sounds: switches sound different on and off", one && Sounds.Last == (_set.RearOn ? Sounds.On : Sounds.Not)); Banner("Test"); Is("sounds: a notice", Sounds.Last == Sounds.Notice); F<Border>("Banner").Visibility = Visibility.Collapsed;
            _visible = false; n = Sounds.Count; click(F<RadioButton>("NavHome")); await Task.Delay(60); Is("sounds: silent while the window is hidden", Sounds.Count == n); _visible = true; click(level["off"]); n = Sounds.Count; await Task.Delay(60); click(F<RadioButton>("NavFans")); await Task.Delay(60); Is("sounds: off is off", Sounds.Count == n && _set.Sound == "off"); click(level["faint"]);
            _w.Width = 1200; _w.Height = 800;
        }

        /// <summary>Processor boost, battery health, themes, profiles and the Optimize page.</summary>
        async Task SmokeNew(Action<string, bool> Is, Action<ButtonBase> click)
        {
            var pw = (FakePower)_power; var apps = (FakeApps)_apps; pw.Battery = false; if (_saver.State.CapPlan == null && _syncedAs == null) { SyncPower(); await Task.Delay(500); }
            _saver = new BatterySaver(_power, null, null); _syncedAs = null; _set.LowNow = false; SyncPower(); await Task.Delay(500); // the checks before closed it
            Guid plan = pw.Plan; Func<int, int> cap = i => pw.ReadAc(plan, BatterySaver.CpuGroup, BatterySaver.Caps[i]); int[] was = { cap(0), cap(1), cap(2) };
            Go("Power"); await Task.Delay(300); Is("battery card", F<TextBlock>("CellHealth").Text == "80%" && F<TextBlock>("CellHolds").Text == "68.9 Wh of 86 Wh" && F<TextBlock>("CellCycles").Text == "312" && F<TextBlock>("CellFlow").Text == "Charging, 41.2 W");
            click(_boostPills["cooler"]); await Task.Delay(500); Is("boost Cooler: 3 GHz, turbo left alone, in both pages", cap(1) == 3000 && cap(2) == 3000 && cap(0) == was[0] && _homeBoost["cooler"].IsChecked == true && _set.Boost == "cooler");
            click(F<CheckBox>("LowNow")); await Task.Delay(500); Is("Low Power comes first", cap(2) == _set.CpuMax && cap(0) == 0 && F<TextBlock>("BoostHint").Text.StartsWith("Low Power is on")); click(F<CheckBox>("LowNow")); await Task.Delay(500); Is("and Cooler comes back", cap(2) == 3000 && cap(0) == was[0]);
            click(_homeBoost["off"]); await Task.Delay(500); Is("boost Off: only turbo changes", cap(0) == 0 && cap(1) == was[1] && cap(2) == was[2] && _boostPills["off"].IsChecked == true);
            click(_boostPills["full"]); await Task.Delay(500); Is("boost Full: everything is back", cap(0) == was[0] && cap(1) == was[1] && cap(2) == was[2]);

            Go("Rear"); click(_lightPills["wave"]); var wave = (int[])_set.Light("wave").Colors.Clone(); string halo = _set.Halo.Mode; int haloColor = _set.Halo.Color; var tiles = F<Panel>("ThemeTiles").Children.OfType<Button>().ToList();
            foreach (var t in tiles) { click(t); await Task.Delay(80); var th = Theme.All[tiles.IndexOf(t)]; Is("theme " + th.Name, _set.LightMode == th.Style && _lightPills[th.Style].IsChecked == true && _set.Halo.Mode == th.HaloMode && _set.Head.Mode == th.HeadMode); }
            click(F<Button>("ThemeBack")); await Task.Delay(100); Is("themes: Undo brings back the lights from before the first one", _set.LightMode == "wave" && _set.Light("wave").Colors.SequenceEqual(wave) && _set.Halo.Mode == halo && _set.Halo.Color == haloColor && F<Button>("ThemeBack").Visibility == Visibility.Hidden);

            // Profiles
            click(_fanPills["daily"]); await Task.Delay(400); Go("Profiles"); _profiles.Show(""); await Task.Delay(400); await Picture("Profiles0"); Is("profiles: the open programs are offered", Under<Button>(_profiles.View).Count(b => (string)(b.Content as string) == "Add") == 8);
            foreach (string name in new[] { "Blender", "Discord" }) { var add = Under<Button>(_profiles.View).First(b => b.Content as string == "Add" && Under<TextBlock>((DependencyObject)b.Parent).Any(x => x.Text == name)); click(add); await Task.Delay(200); }
            Is("profiles: a program starts with My Profile", _set.Profiles.Count == 2 && _set.Profiles[0].Use == "mine" && _set.Profiles[1].Use == "mine" && _appClock.IsEnabled);
            _set.Profiles.RemoveAt(1); _set.Profiles.Add(new AppProfile { Exe = "discord", Name = "Discord" }); foreach (var x in _set.Profiles) x.Clean(); var p0 = _set.Profiles[0]; p0.Use = ""; p0.Fan = "max"; p0.Boost = "cooler"; p0.Light = "fire"; _profiles.Draw_(); await Picture("Profiles2"); Is("profiles: nothing happens while it is closed", _activeFan == "daily" && _set.LightMode == "wave" && _profile == null);
            Func<Task> look = async () => { while (_checking) await Task.Delay(30); CheckApps(); await Task.Delay(700); };
            apps.Open.Add("BLENDER"); await look(); Is("profiles: it opens, and the fans, lights and processor follow", _profile == p0 && _activeFan == "max" && _set.LightMode == "fire" && cap(2) == 3000 && _set.FanMode == "daily" && _set.Boost == "full" && _lightPills["fire"].IsChecked == true && _boostPills["cooler"].IsChecked == true);
            pw.Battery = true; SyncPower(); await Task.Delay(900); await look(); Is("profiles: on battery, Battery Mode decides the fans", _activeFan == LowPower); pw.Battery = false; SyncPower(); await Task.Delay(900); await look(); Is("profiles: and with the charger they come back", _activeFan == "max" && _set.FanMode == "daily");
            DateTime at = DateTime.Today.AddHours(23); _now = () => at; _set.NightKeys.Action = Schedule.Off; _set.NightKeys.On = true; SyncNight(); Is("profiles: the schedule wins over their lights", _set.Brightness == 0 && _set.NightKeys.Before.LightMode == "wave" && _set.LightBefore == null); await look(); Is("profiles: and is left alone", _set.Brightness == 0 && _profileLight == null);
            at = DateTime.Today.AddDays(1).AddHours(7); SyncNight(); Is("profiles: after the schedule, the user's own lights", _set.LightMode == "wave" && _set.Brightness == 100); await look(); Is("profiles: and then those of the profile again", _set.LightMode == "fire" && _set.LightBefore == "wave"); _set.NightKeys.On = false; _now = () => DateTime.Now;
            apps.Open.Remove("BLENDER"); await look(); Is("profiles: it closes, and everything goes back", _profile == null && _activeFan == "daily" && _set.LightMode == "wave" && cap(2) == was[2] && _set.LightBefore == null);
            _set.FanMode = "";
            foreach (bool first in new[] { true, false })
            {
                apps.Open.Add("blender"); await look(); bool on = _activeFan == "max"; Func<bool, Task> plug = async battery => { pw.Battery = battery; if (first) { SyncPower(); await Task.Delay(700); await look(); } else { await look(); SyncPower(); await Task.Delay(700); } };
                await plug(true); bool low = _activeFan == LowPower; await plug(false); await look(); bool again = _activeFan == "max"; await plug(true); apps.Open.Remove("blender"); await look(); await plug(false); bool shut = _activeFan == "daily";
                apps.Open.Add("blender"); await look(); await plug(true); await plug(false); await look(); apps.Open.Remove("blender"); await look();
                Is("profiles: unplugged and back with no mode saved, " + (first ? "power" : "profile") + " first: " + on + low + again + shut + " " + _activeFan, on && low && again && shut && _activeFan == "daily" && _set.FanMode == "" && _set.FanBefore == null);
            }
            _set.FanMode = "daily"; apps.Open.Add("blender"); await look(); AgainFan("max"); await Task.Delay(400); Is("profiles: the same mode again is not a choice by hand", _set.FanMode == "daily");
            click(tiles[0]); await look(); Is("profiles: a theme picked meanwhile stays", _set.LightMode == Theme.All[0].Style && _set.LightBefore == null); click(F<Button>("ThemeBack")); await Task.Delay(100); Is("profiles: and its Undo brings back the user's own style", _set.LightMode == "wave");
            _set.ProfilesOn = false; _fanBusy = true; WatchApps(); await Task.Delay(400); bool waits = _appClock.IsEnabled && _activeFan == "max"; _fanBusy = false; await look(); Is("profiles: switched off while the fans were busy, it still ends", waits && _activeFan == "daily" && !_appClock.IsEnabled); _set.ProfilesOn = true; WatchApps(); apps.Open.Remove("blender"); await look();
            var home = pw.Plan; click(_boostPills["cooler"]); await Task.Delay(400); plan = pw.Plan = Guid.NewGuid(); bool moved = PlanMoved; SyncPower(); await Task.Delay(500); bool follows = cap(2) == 3000; plan = pw.Plan = home; SyncPower(); await Task.Delay(500); click(_boostPills["full"]); await Task.Delay(400); Is("boost follows another power plan", moved && follows && !PlanMoved && cap(2) == was[2]);
            p0.Front = true; apps.Open.Add("blender"); await look(); Is("profiles: In Front waits for its window", _profile == null); apps.InFront = "blender"; await look(); Is("profiles: and starts with it", _profile == p0 && _activeFan == "max"); apps.InFront = "me"; apps.Mine = true; await look(); Is("profiles: opening this app does not end it", _profile == p0); apps.Mine = false;
            click(_fanPills["silent"]); await Task.Delay(400); click(_lightPills["rain"]); await look(); Is("profiles: a choice by hand wins", _activeFan == "silent" && _set.LightMode == "rain"); 
            _profiles.Show(""); await Task.Delay(100); click(Under<Button>(_profiles.View).First(b => b.Content as string == "Remove")); await look(); Is("profiles: removed, and the choice by hand stays", _profile == null && _set.Profiles.Count == 1 && _activeFan == "silent" && _set.LightMode == "rain" && !_appClock.IsEnabled);
            click(Under<Button>(_profiles.View).First(b => b.Content as string == "Remove")); apps.Open.Remove("blender"); await look();

            await SmokeTools(Is, click, look, cap, was);
            Go("Optimize"); await RigTrim.Walk.Run(_trim, Fake, Is, n => Picture("Optimize" + n));
            Is("no warnings from any of it", F<Border>("Banner").Visibility != Visibility.Visible); Go("Home");
        }

        /// <summary>Controls of the open page that do not fit where they are, so a part of them is not drawn.</summary>
        static List<string> CutOff(DependencyObject page)
        {
            var bad = new List<string>(); Action<DependencyObject> go = null;
            go = d =>
            {
                for (int i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++)
                {
                    var c = VisualTreeHelper.GetChild(d, i); var e = c as FrameworkElement; if (e != null && !e.IsVisible) continue; if (e is ScrollContentPresenter || e is Slider || e is TextBox) { if (e is ScrollContentPresenter) go(e); continue; }
                    var clip = e == null || e is TextBlock && ((TextBlock)e).TextTrimming != TextTrimming.None ? null : System.Windows.Controls.Primitives.LayoutInformation.GetLayoutClip(e);
                    if (clip != null && (clip.Bounds.Height < e.RenderSize.Height - 1.1 || clip.Bounds.Width < e.RenderSize.Width - 4.5)) { var t = Under<TextBlock>(e).FirstOrDefault(); bad.Add(e.GetType().Name + " " + e.Name + " " + (e is TextBlock ? ((TextBlock)e).Text : t == null ? "" : t.Text) + " " + e.RenderSize.Width.ToString("0") + "x" + e.RenderSize.Height.ToString("0") + " in " + clip.Bounds.Width.ToString("0") + "x" + clip.Bounds.Height.ToString("0")); }
                    go(c);
                }
            };
            go(page); return bad;
        }

        /// <summary>The halo and the alienhead of a profile, and profiles of the user's own.</summary>
        async Task SmokeRear(Action<string, bool> Is, Action<ButtonBase> click, Func<Task> look, Action<string, string> pick, Func<string, Button> button)
        {
            var rears = (FakeRear)typeof(RearShow).GetField("_hw", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(_rear); var zones = _set.RearZones; string mine = _set.Halo.Word, mineToo = _set.Head.Word; bool on = _set.RearOn; Func<Task> wait = async () => { await look(); await Task.Delay(400); }; Func<bool, int> lit = head => _rear.Screen(head ? RearRole.Head : RearRole.HaloLeft);
            _set.RearZones = new[] { 2, 3, 0, 4, 0 }; _set.RearOn = true; _set.Halo.Mode = _set.Head.Mode = RearLight.Color_; _set.Halo.Color = 0x00FF00; _set.Head.Color = 0x0000FF; ApplyRear(); string halo = _set.Halo.Word, own = _set.Head.Word;
            Go("Profiles"); _profiles.Show("games"); await Task.Delay(200); pick("Halo", "color"); Is("rear: a click on Color keeps the color it shows", Ready.Find(_set, "games").Halo == "color:00E5FF"); var g = Ready.Open(_set, "games"); g.Halo = "color:FF0000"; Ready.Store(_set, g); _profiles.Draw_(); await wait(); Is("rear: nothing changes while the profile is off", lit(false) == 0x00FF00 && lit(true) == 0x0000FF);
            Hot("profile:games"); await wait(); Is("rear: the halo follows the profile, the alienhead stays", lit(false) == 0xFF0000 && lit(true) == 0x0000FF && _set.Halo.Word == halo && _set.Head.Word == own && F<TextBlock>("RearTip").Text.StartsWith("Games sets"));
            pick("Alienhead", "off"); await wait(); Is("rear: a change counts at once", lit(true) == 0 && lit(false) == 0xFF0000 && Ready.Find(_set, "games").Head == "off"); await Picture("ProfilesRear");
            Hot("profile:night"); await wait(); Is("rear: Quiet Night turns both off, and the switch says it", lit(false) == 0 && lit(true) == 0 && F<CheckBox>("RearOn").IsChecked == false && _set.RearOn); SetRear(true); await wait(); Is("rear: the switch brings back the user's own while it is on", lit(false) == 0x00FF00 && lit(true) == 0x0000FF && _profile.Id == "night"); Hot("profile:games"); await wait(); Is("rear: the next profile counts again", lit(false) == 0xFF0000 && lit(true) == 0);
            DateTime at = DateTime.Today.AddHours(23); _now = () => at; _set.NightRear.Action = Schedule.Off; _set.NightRear.On = true; SyncNight(); await wait(); Is("rear: the schedule comes first", lit(false) == 0); at = DateTime.Today.AddDays(1).AddHours(7); SyncNight(); await wait(); Is("rear: and after it, the profile", lit(false) == 0xFF0000 && _set.Halo.Word == halo); _set.NightRear.On = false; _now = () => DateTime.Now;
            click(F<Panel>("ThemeTiles").Children.OfType<Button>().First()); await wait(); Is("rear: a theme picked meanwhile stays", RearMine && RearLook(false) == _set.Halo); click(F<Button>("ThemeBack")); await Task.Delay(100);
            _set.RearOn = false; Hot("profile:turbo"); await wait(); Hot("profile:games"); await wait(); Is("rear: a profile lights them although they are off", lit(false) == 0xFF0000 && lit(true) == 0); Hot("profile:games"); await wait(); Is("rear: and leaves them off again", lit(false) == 0 && !_set.RearOn); _set.RearOn = true; ApplyRear(); await wait(); Is("rear: everything is the user's own again", lit(false) == 0x00FF00 && lit(true) == 0x0000FF); Ready.Reset(_set, "games");

            // Profiles of the user's own
            click(_fanPills["daily"]); await Task.Delay(400); int before = _set.Shortcuts.Count; click(button("New Profile")); await wait(); var p = _set.Made.Single(); Is("own: a new one starts with the setup of now, and stays off (" + Describe(p) + ")", _profiles.Shown == p.Id && p.Fan == "daily" && p.Light == _set.LightMode && p.Halo == halo && p.Watts == -1 && _set.Using == "" && _profile == null && _set.Shortcuts.Count == before + 1);
            pick("CPU Power", "45"); await look(); Is("own: it keeps a change", _set.Made[0].Watts == 45); click(button("Set a Key")); _settings.Take("3:117"); await Task.Delay(100); Hot("profile:" + p.Id); await wait(); Is("own: it takes keys and works", button("Ctrl + Alt + F6") != null && WattsNow == 45 && _profile == p); click(button("Duplicate")); await wait(); Is("own: Duplicate makes another one and leaves the first on", _set.Made.Count == 2 && _set.Made[1].Watts == 45 && _profiles.Shown == _set.Made[1].Id && _set.Using == p.Id && _set.Made[1].Name == p.Name + " Copy"); await Picture("ProfilesOwn");
            click(button("Delete")); Is("own: Delete asks once more", _set.Made.Count == 2); click(button("Really Delete?")); await wait(); Is("own: and is gone", _set.Made.Count == 1 && _set.Shortcuts.Count == before + 1); _profiles.Show(p.Id); _set.Profiles.Add(new AppProfile { Exe = "blender", Name = "Blender", Use = p.Id }); _set.Profiles[0].Clean(); click(button("Delete")); click(button("Really Delete?")); await wait(); Is("own: deleting the one that is on goes back, and its programs keep what it did", _set.Made.Count == 0 && _set.Using == "" && _profile == null && WattsNow == 0 && _set.Profiles[0].Use == "" && _set.Profiles[0].Watts == 45 && _set.Shortcuts.Count == before); _set.Profiles.Clear(); _profiles.Draw_(); await wait();
            _set.RearZones = zones; _set.RearOn = on; _set.Halo.Take(RearLight.Read(mine)); _set.Head.Take(RearLight.Read(mineToo)); ApplyRear();
        }
        string Describe(AppProfile p) { return _profiles.Describe(p); }

        /// <summary>What came with 0.4, in the real window.</summary>
        async Task SmokeTools(Action<string, bool> Is, Action<ButtonBase> click, Func<Task> look, Func<int, int> cap, int[] was)
        {
            var pw = (FakePower)_power; var meter = (FakeMeter)_meter; Func<string, Button> button = t => { _w.UpdateLayout(); foreach (var root in new[] { "PageSettings", "PageActivity", "PageOptimize", "PageProfiles" }) { var b = Under<Button>(F<DependencyObject>(root)).FirstOrDefault(x => x.IsVisible && x.Content as string == t); if (b != null) return b; } return null; };
            Func<int, Task> ticks = async n => { for (int i = 0; i < n; i++) { MeterTick(); while (_metering) await Task.Delay(10); await Task.Delay(10); } };
            meter.Limit = () => pw.ReadAc(pw.Plan, BatterySaver.CpuGroup, BatterySaver.Caps[2]);

            // Watts and own clocks
            Go("Power"); PowerTab(false); meter.Demand = 100; click(F<CheckBox>("HoldOn")); F<Slider>("HoldWatts").Value = 45; await Task.Delay(500); await ticks(30); Is("watt limit: a load of 100 W ends near 45: " + _load.Watts.ToString("0"), _load.Watts < 48 && _load.Watts > 36 && cap(2) > 1000 && cap(2) < 4700 && cap(0) == was[0] && F<TextBlock>("HoldState").Text.StartsWith("Up to 45 W, now at"));
            int at45 = cap(2); F<Slider>("HoldWatts").Value = 25; await ticks(30); Is("watt limit: the slider counts at once", _load.Watts < 27 && cap(2) < at45); await Picture("PowerHold");
            click(_boostPills["cooler"]); await Task.Delay(400); meter.Demand = 10; await ticks(60); Is("watt limit: with little load only the boost limit is left (" + cap(2) + ")", cap(2) == 3000); click(_boostPills["full"]); await Task.Delay(400);
            click(F<CheckBox>("LowNow")); await Task.Delay(500); meter.Demand = 30; await ticks(8); Is("watt limit: Low Power stays on top", cap(2) <= _set.CpuMax && cap(0) == 0); click(F<CheckBox>("LowNow")); await Task.Delay(500);
            click(F<CheckBox>("HoldOn")); await Task.Delay(500); Is("watt limit: off, and Windows has its own values again", cap(0) == was[0] && cap(1) == was[1] && cap(2) == was[2] && _hold == null);
            click(_boostPills["custom"]); F<Slider>("BoostP").Value = 3800; F<Slider>("BoostE").Value = 2400; await Task.Delay(600); Is("boost Custom: each kind of core has its own top", cap(2) == 3800 && cap(1) == 2400 && _set.BoostP == 3800); click(_boostPills["full"]); await Task.Delay(500); Is("and Full gives them back", cap(2) == was[2] && cap(1) == was[1]);
            _demoStop = true; FindStop(); await Task.Delay(200); Is("ThrottleStop open: only a warning", F<TextBlock>("HoldHint").Text.StartsWith("ThrottleStop is open")); _demoStop = false; FindStop(); await Task.Delay(200);

            // Charge limit
            PowerTab(true); await Task.Delay(500); var fc = (FakeCharge)_charge; Is("charge limit: found, and nothing written", fc != null && fc.Steps.Count == 0 && F<CheckBox>("ChargeOn").IsEnabled && F<CheckBox>("ChargeOn").IsChecked == false && F<TextBlock>("ChargeHint").Text.Contains("Adaptive"));
            click(F<CheckBox>("ChargeOn")); await Task.Delay(400); Is("charge limit: on at 80%", fc.Now.Mode == ChargeSetting.Custom && fc.Now.Stop == 80 && fc.Now.Start == 70 && _set.ChargeWas != null && _set.ChargeWas.Mode == ChargeSetting.Adaptive); F<Slider>("ChargeStop").Value = 60; await Task.Delay(400); Is("charge limit: the slider moves it", fc.Now.Stop == 60 && fc.Now.Start == 50); { int c0 = _chargeNow; _chargeNow = 100; ShowCharge(); bool full = F<TextBlock>("ChargeHint").Text.Contains("at 100% now"); _chargeNow = 50; ShowCharge(); Is("charge limit: says why a full battery stays full", full && !F<TextBlock>("ChargeHint").Text.Contains("% now")); _chargeNow = c0; ShowCharge(); }
            fc.Refuse = "The BIOS refused the change."; F<Slider>("ChargeStop").Value = 90; await Task.Delay(400); Is("charge limit: says so when the BIOS refuses, and shows what it has", F<Border>("Banner").Visibility == Visibility.Visible && fc.Now.Stop == 60 && F<TextBlock>("BannerText").Text.Contains("refused")); fc.Refuse = null; click(F<Button>("BannerClose"));
            click(F<CheckBox>("ChargeOn")); await Task.Delay(400); Is("charge limit: off gives back what the BIOS had", fc.Now.Mode == ChargeSetting.Adaptive && F<CheckBox>("ChargeOn").IsChecked == false && _set.ChargeWas == null); PowerTab(false);

            // Profiles by hand and with keys
            click(_fanPills["daily"]); await Task.Delay(400); click(_lightPills["wave"]); Go("Profiles"); await Task.Delay(300); var tile = Under<RadioButton>(_profiles.View).Where(b => b.GroupName == "profile shown").ToList(); Func<int, CheckBox> sw = i => Under<CheckBox>(tile[i]).First(); Is("profiles: seven of the same size, with their keys", tile.Count == 7 && sw(0).IsChecked == true && tile.Select(x => Math.Round(x.ActualHeight)).Distinct().Count() == 1 && Enumerable.Range(1, 6).All(i => Under<TextBlock>(tile[i]).Any(t => t.Text == "Fn + F" + i)));
            Action<int> edit = i => { click(tile[i]); _w.UpdateLayout(); }; Func<TextBox> called = () => Under<TextBox>(_profiles.View).First(); Action<string, string> pick = (what, to) => { _w.UpdateLayout(); var r = Under<RadioButton>(_profiles.View).First(x => x.GroupName == "profile " + what && (string)x.Tag == to); r.IsChecked = true; click(r); };
            edit(2); await look(); Is("edit: Games opens without switching it on", called().Text == "Games" && _set.Using == "" && _profile == null && !button("Reset").IsEnabled && _set.Edited.Count == 0);
            pick("CPU Power", "35"); await look(); Is("edit: a ready one keeps a change, and says it", Ready.Find(_set, "games").Watts == 35 && Ready.All[1].Watts == 55 && Under<TextBlock>(tile[2]).Any(t => t.Text.Contains("35 W")) && button("Reset").IsEnabled); Hot("profile:games"); await look(); Is("edit: its key uses the change", WattsNow == 35 && _activeFan == "gaming"); await Picture("ProfilesEdit");
            pick("CPU Power", "25"); await look(); Is("edit: a change counts at once while it is on", WattsNow == 25 && _profile.Id == "games"); click(button("Reset")); await look(); Is("edit: Reset gives back the original, also while it is on", WattsNow == 55 && _set.Edited.Count == 0 && called().Text == "Games" && button("Reset") == null); click(button("Undo Reset")); await look(); Is("edit: Undo Reset brings the change back", WattsNow == 25 && _set.Edited.Count == 1 && button("Reset").IsEnabled); click(button("Reset")); await look(); Hot("profile:games"); await look();
            edit(3); pick("CPU Power", "20"); await look(); Is("edit: the Long Battery switch in Power says it too", F<TextBlock>("LongHint").Text.Contains("20 W")); pick("CPU Power", "15"); await look(); Is("edit: picking the first value again leaves nothing changed", _set.Edited.Count == 0 && !button("Reset").IsEnabled); Is("edit: nothing was switched on by it", _set.Using == "" && _activeFan == "daily");
            click(button("Fn + F3")); Is("edit: a click on the key waits for a new one, on the same page", _settings.Asking && _page == "Profiles" && button("Press…") != null); _settings.Take("3:118"); await Task.Delay(100); Is("edit: and takes it", !_settings.Asking && button("Ctrl + Alt + F7") != null && Under<TextBlock>(tile[3]).Any(t => t.Text == "Ctrl + Alt + F7")); click(button("Ctrl + Alt + F7")); edit(2); Is("edit: another profile stops waiting", !_settings.Asking); edit(3); click(button("Ctrl + Alt + F7")); _settings.Take("hid:02-52-00"); await Task.Delay(100);
            click(sw(5)); await look(); Is("Quiet Night: silent, no boost, 20 W, dark keys", _profiles.Shown == "night" && sw(5).IsChecked == true && sw(0).IsChecked == false && _activeFan == "silent" && _set.FanMode == "daily" && BoostNow == "off" && WattsNow == 20 && _set.LightMode == Off && _hold != null && cap(0) == 0); await Picture("ProfilesNight");
            Hot("profile:games"); await look(); Is("Fn+F2: Games, in place of the other one", _set.Using == "games" && _activeFan == "gaming" && WattsNow == 55 && _set.LightMode == "wave" && sw(2).IsChecked == true && tile[2].IsChecked == true && _osd.Said == "Profile: Games");
            Hot("profile:turbo"); await look(); Is("Fn+F1: Turbo, max fans and no limits", _activeFan == "max" && WattsNow == 0 && TurboOn && cap(2) == was[2] && cap(0) == was[0]); pw.Battery = true; SyncPower(); await Task.Delay(700); await look(); Is("Turbo: Low Power and Battery Mode wait, also on battery", !LowOn && pw.Gpu == 0 && cap(2) == was[2] && _activeFan == "max" && pw.Plan != BatterySaver.Balanced); Hot("profile:games"); await look(); await Task.Delay(500); await look(); Is("on battery, a profile picked by hand keeps its fans", _activeFan == "gaming" && pw.Plan == BatterySaver.Balanced); Hot("profile:games"); await look(); await Task.Delay(300); Is("and Battery Mode takes them back (" + _activeFan + ", " + _set.FanBefore + ")", _activeFan == LowPower); Hot("profile:turbo"); await look(); await Task.Delay(500); await look(); Is("and Turbo again", _activeFan == "max"); pw.Battery = false; SyncPower(); await Task.Delay(700); await look();
            Hot("profile:turbo"); await look(); Is("Fn+F1 again: everything is back", _set.Using == "" && _profile == null && _activeFan == "daily" && _set.LightMode == "wave" && cap(2) == was[2] && sw(0).IsChecked == true);
            Hot("profile:turbo"); await look(); Hot("low"); await Task.Delay(500); await look(); Is("Low Power by hand ends Turbo", LowOn && !TurboOn && _set.Using == "" && pw.Gpu == _set.GpuMax); Hot("low"); await Task.Delay(500); await look(); Is("and its key turns it off again", !LowOn && pw.Gpu == 0);
            _set.Mine.Fan = "gaming"; _set.Mine.Boost = "mhz:2500"; _set.Mine.Watts = 35; _set.Mine.Live = "both"; _set.Mine.Light = "fire"; Hot("profile:mine"); await look(); Is("Fn+F6: My Profile does all it was told", _activeFan == "gaming" && cap(2) == 2500 && WattsNow == 35 && _set.LightMode == "fire" && _show.Over != null);
            var name = Under<TextBox>(_profiles.View).First(); _set.Mine.Watts = 0; _profiles.Mark(); WatchApps(); await look(); Is("My Profile: a change counts at once", WattsNow == 0 && _hold == null && cap(2) == 2500); _set.Using = ""; WatchApps(); await look(); Is("back to automatic", _activeFan == "daily" && _set.LightMode == "wave" && _show.Over == null && cap(2) == was[2]);
            await SmokeRear(Is, click, look, pick, button); _set.LongAuto = true; pw.Battery = true; SyncPower(); await Task.Delay(500); WatchApps(); await look(); Is("Long Battery comes with the battery", _profile != null && _profile.Id == "battery" && WattsNow == 15); pw.Battery = false; SyncPower(); await Task.Delay(500); WatchApps(); await look(); Is("and goes with the charger", _profile == null && _activeFan == "daily"); _set.LongAuto = false;
            _set.Profiles.Add(new AppProfile { Exe = "game", Name = "Game", Use = "turbo" }); foreach (var x in _set.Profiles) x.Clean(); ((FakeApps)_apps).Open.Add("game"); SetLow(true); WatchApps(); await look(); await Task.Delay(300); Is("a program with Turbo pauses Low Power (" + LowOn + ", " + pw.Gpu + ", " + _activeFan + ")", !LowOn && pw.Gpu == 0 && _activeFan == "max"); SetLow(true); await Task.Delay(500); Is("and the switch still wins", LowOn && pw.Gpu == _set.GpuMax); ((FakeApps)_apps).Open.Remove("game"); await look(); SetLow(false); _set.Profiles.Clear(); WatchApps(); await look(); await Task.Delay(300);
            string fan0 = _activeFan; Hot("fan"); await Task.Delay(600); Is("the fan shortcut takes the next mode", _activeFan == "gaming" && fan0 == "daily" && _osd.Said.StartsWith("Fans: ")); Hot("theme"); await Task.Delay(200); Is("and the theme shortcut the first theme", _osd.Said == "Theme: " + Theme.All[0].Name && _set.LightMode == Theme.All[0].Style); click(F<Button>("ThemeBack"));

            // Live lights
            click(_lightPills["wave"]); click(_lightPills["off"]); await Task.Delay(300); int[] none = (int[])_frame.Clone(); SetLive(() => _set.HeatKeys = 1); await Task.Delay(1500); var lit = Enumerable.Range(0, _frame.Length).Where(i => _frame[i] != none[i]).ToList(); Is("live lights: only the number row shows the temperature (" + lit.Count + " keys)", lit.Count > 3 && lit.All(i => Layout.Keys[i].Y == 1)); Go("Lights"); await Picture("LightsLive"); SetLive(() => { _set.HeatKeys = 0; _set.ChargeKeys = true; }); await Task.Delay(400); Is("live lights: the top row shows the battery", Enumerable.Range(0, _frame.Length).Where(i => _frame[i] != none[i]).All(i => Layout.Keys[i].Y == 0) && !_frame.SequenceEqual(none));
            SetLive(() => _set.ChargeKeys = false); await Task.Delay(300); Is("live lights: off leaves the style as it was", _frame.SequenceEqual(none)); click(_lightPills["wave"]);
            var zones = _set.RearZones; if (zones == null) { _set.RearZones = new[] { 2, 3, 0, 4, 0 }; _set.RearOn = true; } _set.Halo.Mode = "heat"; ApplyRear(); await Task.Delay(1500); Is("the halo can show the temperature", _rear.Screen(RearRole.HaloLeft) != 0); _set.Halo.Mode = RearLight.Match; _set.RearZones = zones; ApplyRear();

            // Activity
            Go("Activity"); await Task.Delay(300); await ticks(3); var fp = (FakeProcesses)typeof(ActivityPanel).GetField("_sys", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(_activity); Is("activity: names the program that uses the most", Under<TextBlock>(_activity.View).Any(t => t.Text == "Blender uses 45% of the CPU.") && _activity.Last.Count > 8);
            Func<string, string, Button> of = (program, label) => { var box = Under<Border>(_activity.View).First(b => b.Child is Grid && Under<TextBlock>(b).Any(t => t.Text == program) && Under<Button>(b).Count() == 1); return Under<Button>(box).FirstOrDefault(b => b.IsVisible && b.Content as string == label); };
            Is("activity: no button for what Windows needs", of("Windows Services", "Close") == null); click(of("Spotify", "Close")); await Task.Delay(100); await Picture("ActivityAsk"); Is("activity: asks first", _activity.Ask.Open && fp.Did.Count == 0); click(button("Cancel")); await Task.Delay(100); Is("activity: Cancel closes nothing", fp.Did.Count == 0);
            click(of("Spotify", "Close")); await Task.Delay(100); click(Under<Button>(_activity.Ask).First(b => b.Content as string == "Close")); await Task.Delay(600); await ticks(1); Is("activity: closed, and gone from the list", fp.Did.SequenceEqual(new[] { "close Spotify" }) && _activity.Last.All(b => b.Exe != "Spotify"));
            click(of("Blender", "Close")); await Task.Delay(100); click(Under<Button>(_activity.Ask).First(b => b.Content as string == "Close")); await Task.Delay(600); await ticks(1); Is("activity: one that stays is only ended with a second yes", fp.Did.Last() == "close blender" && of("Blender", "End It") != null); click(of("Blender", "End It")); await Task.Delay(100); click(Under<Button>(_activity.Ask).First(b => b.Content as string == "End It")); await Task.Delay(400); Is("activity: then it ends", fp.Did.Last() == "end blender");

            // Disk
            Go("Optimize"); click((ButtonBase)_trim.View.FindName("NavDisk")); await Task.Delay(500); var fd = (FakeDisk)typeof(DiskPanel).GetField("_disk", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(_trim.Disk); var dv = _trim.Disk.View; var on = Under<CheckBox>(dv).ToList(); Is("disk: three safe kinds on, the others off", on.Count == 6 && on.Take(3).All(c => c.IsChecked == true) && on.Skip(3).All(c => c.IsChecked == false) && fd.Did.Count == 0);
            click(Under<Button>(dv).First(b => b.Content as string == "See Files")); await Task.Delay(200); await Picture("DiskFiles"); Is("disk: every file can be seen first", _trim.Disk.Ask.Open && Under<ListBox>(_trim.Disk.Ask).First().Items.Count == 214); click(Under<Button>(_trim.Disk.Ask).First(b => b.IsVisible)); await Task.Delay(100);
            click(button("Clean")); await Task.Delay(150); await Picture("DiskAsk"); click(Under<Button>(_trim.Disk.Ask).First(b => b.Content as string == "Cancel")); await Task.Delay(100); Is("disk: Cancel deletes nothing", fd.Did.Count == 0); click(button("Clean")); await Task.Delay(100); click(Under<Button>(_trim.Disk.Ask).First(b => b.Content as string == "Delete")); await Task.Delay(500); Is("disk: deletes only what is on", fd.Did.SequenceEqual(new[] { "delete temp", "delete update", "delete crash" }) && Under<TextBlock>(dv).Any(t => t.Text.Contains("3 files are in use")));
            click(button("Scan")); await Task.Delay(500); click(Under<Button>(dv).First(b => Under<TextBlock>(b).Any(t => t.Text == "Desktop"))); await Task.Delay(100); Is("disk: a click goes into a folder", Under<TextBlock>(dv).Any(t => t.Text == "Exports" || t.Text == "Projects")); click(button("Up")); await Task.Delay(100); Is("disk: and Up comes back", Under<TextBlock>(dv).Any(t => t.Text == "Desktop")); click((ButtonBase)_trim.View.FindName("NavQuick"));

            // Settings: mini monitor and shortcuts
            Go("Settings"); await Task.Delay(300); Hot("mini"); await Task.Delay(300); Is("mini monitor: its key shows it, above everything and without taking the keyboard", _set.Mini.On && _mini.Window.IsVisible && _mini.Window.Topmost && !_mini.Window.IsActive && Under<TextBlock>((DependencyObject)_mini.Window.Content).Any(t => t.Text.Contains("62°")));
            click(Under<ToggleButton>(_settings.View).First(b => b.Content as string == "Memory")); await Task.Delay(200); Is("mini monitor: shows what is picked", Under<TextBlock>((DependencyObject)_mini.Window.Content).Any(t => t.Text == "Memory") && Under<TextBlock>(_settings.Preview).Any(t => t.Text == "Memory")); 
            { var fps = Under<ToggleButton>(_settings.View).First(b => b.Content as string == "FPS"); var ff = (FakeFrames)_frames; bool idle = !ff.On; click(fps); await ticks(2); Is("mini monitor: FPS of the game, and it only listens when it is picked", idle && ff.On && Under<TextBlock>((DependencyObject)_mini.Window.Content).Any(t => t.Text == "144") && _meterClock.Interval.TotalSeconds == 1);
              var spots = Under<RadioButton>(_settings.View).Where(b => b.GroupName == "mini spot").ToList(); var area = SystemParameters.WorkArea; var w = _mini.Window; bool all = spots.Count == 6 && _set.Mini.Spot == "tr" && spots[2].IsChecked == true; string where = "";
              foreach (var s in spots) { click(s); await Task.Delay(120); string id = (string)s.Tag; double x = MiniOptions.Left(id, area.Left, area.Right, w.ActualWidth), y = MiniOptions.Top(id, area.Top, area.Bottom, w.ActualHeight); if (Math.Abs(w.Left - x) > 1 || Math.Abs(w.Top - y) > 1 || _set.Mini.Spot != id || w.Left < area.Left || w.Left + w.ActualWidth > area.Right + 1 || w.Top + w.ActualHeight > area.Bottom + 1) { all = false; where += " " + id + ":" + w.Left + "," + w.Top; } } Is("mini monitor: every corner and edge" + where, all); await Picture("MiniSpot");
              click(Under<ToggleButton>(_settings.View).First(b => b.Content as string == "Time")); await Task.Delay(150); Is("mini monitor: it stays in its corner when it gets wider", Math.Abs(w.Left + w.ActualWidth + 16 - area.Right) < 1.5);
              w.Left = 300; w.Top = 300; _mini.Dropped(); _settings.Mini(); await ticks(1); Is("mini monitor: dragged, it stays there", _set.Mini.Spot == MiniOptions.Free && w.Left == 300 && spots.All(s => s.IsChecked != true)); w.Left = area.Left + 30; w.Top = area.Top + 5; _mini.Dropped(); Is("mini monitor: dropped near a corner, it takes it", _set.Mini.Spot == "tl" && w.Left == area.Left + 16);
              click(Under<ToggleButton>(_settings.View).First(b => b.Content as string == "FPS")); await Task.Delay(300); Is("mini monitor: without FPS nothing listens", !ff.On && _fps == -1); }
            Hot("mini"); await Task.Delay(200); Is("mini monitor: and hides it", !_mini.Window.IsVisible && !_set.Mini.On);
            click(button("Fn + F2")); await Task.Delay(100); Is("shortcuts: waits for keys, and the old ones rest", _settings.Asking && !_hot.Listens); _settings.Take("0:65"); Is("shortcuts: refuses a plain letter", _settings.Asking && _set.Shortcuts[1].Keys == "hid:02-51-00"); _settings.Take("3:112"); await Task.Delay(200); Is("shortcuts: takes the new keys", !_settings.Asking && _set.Shortcuts[1].Keys == "3:112" && button("Ctrl + Alt + F1") != null && _hot.Listens && !_hot.Typed);
            click(button("Ctrl + Alt + F1")); await Task.Delay(100); _watch.Laptop("hid:02-51-00"); await Task.Delay(200); Is("shortcuts: takes a key of the laptop", _set.Shortcuts[1].Keys == "hid:02-51-00"); click(button("Fn + F3")); await Task.Delay(100); _settings.Take("hid:02-51-00"); await Task.Delay(100); Is("shortcuts: keys belong to one action", _set.Shortcuts[2].Keys == "hid:02-51-00" && _set.Shortcuts[1].Keys == ""); click(button("Reset")); await Task.Delay(100); Is("shortcuts: Reset", _set.Shortcuts[1].Keys == "hid:02-51-00" && _set.Shortcuts[2].Keys == "hid:02-52-00");
            click(button("Fn + F3")); Go("Home"); Is("shortcuts: leaving the page stops waiting", !_settings.Asking && _hot.Listens); string used = _set.Using; _watch.Laptop("hid:02-52-00"); await look(); Is("the key of the laptop switches its profile", used == "" && _set.Using == "battery" && _profile.Id == "battery"); await Task.Delay(400); _watch.Laptop("hid:02-52-00"); await look(); Is("and again switches it off", _set.Using == "" && _profile == null);
            meter.Demand = 30; meter.Limit = null; click(_fanPills["daily"]); await Task.Delay(300); Is("limits and charge: nothing left behind", cap(0) == was[0] && cap(1) == was[1] && cap(2) == was[2] && fc.Now.Mode == ChargeSetting.Adaptive);
        }

        static IEnumerable<T> Under<T>(DependencyObject o) where T : DependencyObject { for (int i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++) { var c = VisualTreeHelper.GetChild(o, i); if (c is T) yield return (T)c; foreach (var x in Under<T>(c)) yield return x; } }
        [DllImport("user32.dll")] static extern void keybd_event(byte vk, byte scan, int flags, IntPtr extra);
#endif
        /// <summary>Nothing moves in a window that was never shown, so the marks and switches go to their end state by hand.</summary>
        static void Settle(DependencyObject o)
        {
            var b = o as ToggleButton;
            if (b != null && b.Template != null)
            {
                var mark = b.Template.FindName("mark", b) as UIElement; if (mark != null) { mark.BeginAnimation(UIElement.OpacityProperty, null); mark.Opacity = b.IsChecked == true ? 1 : 0; }
                var m = b.Template.FindName("m", b) as TranslateTransform; if (m != null) { m.BeginAnimation(TranslateTransform.XProperty, null); m.X = b.IsChecked == true ? 17 : 0; }
            }
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++) Settle(VisualTreeHelper.GetChild(o, i));
        }

#if DEMO
        /// <summary>Draws the window to a PNG without showing it. Demo build only uses simulated hardware.</summary>
        void Screenshot(string path)
        {
            if (Arg("--language") != null) _keys.SetLanguage(KeyNames.Installed(Convert.ToInt32(Arg("--language"), 16)));
            string fan = Arg("--fan"), light = Arg("--light"), note = Arg("--note");
            var root = (FrameworkElement)_w.Content;
            double w = 1184, h = 761;
            if (Arg("--page") != null && Arg("--page") != "model") Go(Arg("--page"));
            if (Arg("--page") == "model") { _modelPanel.Draw_(); root = F<Border>("ModelBox"); F<Popup>("ModelPopup").Child = null; w = 560; h = 0; }
            if (Arg("--picker") != null) { int c; ColorPicker.TryHex(Arg("--picker"), out c); _picker.Show(c); root = _picker.Panel; ((Popup)root.Parent).Child = null; w = 252; h = 236; }
            if (Arg("--rear") == "set") { _set.RearZones = new[] { 2, 3, 5, 4, 0 }; _set.Head.Mode = RearLight.Color_; _set.Head.Color = 0x20E040; _rearPanel.Draw_(); }
            if (Arg("--page") == "Optimize" || Arg("--page") == "Profiles" || Arg("--page") == "Power") for (int i = 0; i < 30; i++) { _app.Dispatcher.Invoke((Action)(() => { }), System.Windows.Threading.DispatcherPriority.ApplicationIdle); Thread.Sleep(40); }
            var rnd = new Random(3); double ct = 58, gt = 52; for (int i = 400; i > 0; i--) { ct += rnd.NextDouble() * 3 - 1.5 + (64 - ct) * 0.03; gt += rnd.NextDouble() * 1.4 - 0.7 + (58 - gt) * 0.02; HistoryView.Add(DateTime.Now.AddSeconds(-i * 1.5), (int)ct, (int)gt); }
            if (Arg("--night") != null)
            {
                _set.NightKeys.On = _set.NightRear.On = true; _set.NightKeys.Action = Arg("--night"); _set.NightRear.Action = Schedule.Style;
                _nightPanel.Draw_(); root = F<Border>("NightBox"); F<Popup>("NightPopup").Child = null; w = 500; h = 0;
            }
            if (Arg("--w") != null) { w = double.Parse(Arg("--w")); h = double.Parse(Arg("--h")); }
            if (light != null) { _lightPills[light].IsChecked = true; PickLight(light); }
            if (fan != null)
            {
                _activeFan = fan; ShowCurves(fan);
                if (fan.StartsWith("bios:")) _fans.UseBios(Convert.ToByte(fan.Substring(5), 16)); else _fans.UseCurves(_cpu.Points, _gpu.Points, fan);
                MarkFan();
            }
            if (note != null) RivalBanner(note, "gaming");
            F<TextBlock>("BatteryNow").Text = Ui.T("Plugged In · 82%");
            for (int i = 0; i < 3; i++) _fans.Tick();
            if (Arg("--press") != null) foreach (string v in Arg("--press").Split(',')) { Thread.Sleep(250); PressKey(Vk(int.Parse(v))); }
            Thread.Sleep(Arg("--press") != null ? 350 : 900); ShowFrame(); ShowRear();
            _app.Dispatcher.Invoke((Action)(() => { }), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            _w.Content = null;
            var host = new Border { Background = _w.Background, Child = root, Resources = _w.Resources };
            System.Windows.Documents.TextElement.SetForeground(host, _w.Foreground);
            System.Windows.Documents.TextElement.SetFontFamily(host, _w.FontFamily);
            System.Windows.Documents.TextElement.SetFontSize(host, _w.FontSize);
            if (h == 0) { host.Measure(new Size(w, 2000)); host.Arrange(new Rect(0, 0, w, 2000)); host.UpdateLayout(); host.Measure(new Size(w, 2000)); h = host.DesiredSize.Height; } // a popup is as tall as its content
            host.Measure(new Size(w, h)); host.Arrange(new Rect(0, 0, w, h)); host.UpdateLayout();
            _app.Dispatcher.Invoke((Action)(() => { }), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            Settle(host); host.UpdateLayout();
            var bmp = new RenderTargetBitmap((int)(w * 2), (int)(h * 2), 192, 192, PixelFormats.Pbgra32);
            bmp.Render(host);
            var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(bmp));
            using (var f = File.Create(path)) png.Save(f);
        }
#endif

        static void DarkTitle(IntPtr h)
        {
            int dark = 1, caption = 0x12100F; // 0x0F1012 as BGR, same as the window
            DwmSetWindowAttribute(h, 20, ref dark, 4); DwmSetWindowAttribute(h, 35, ref caption, 4);
        }
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int a, ref int v, int size);
        [DllImport("kernel32.dll")] static extern bool SetProcessWorkingSetSize(IntPtr p, IntPtr min, IntPtr max);
    }

    /// <summary>
    /// "Start With Windows": a logon task with administrator rights, so there is no prompt at every start.
    /// The program is first copied to Program Files, where other programs cannot swap it without permission.
    /// </summary>
    static class AutoStart
    {
        const string Task_ = AppInfo.Name;
        public static readonly string[] Olds = { "m15 Control", "Rig Companion" }; // earlier names of this app
        static string Dir { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Task_); } }

        static bool Has(string task) { string o; return Run("/Query /TN \"" + task + "\"", out o) == 0; }
        public static bool Exists() { return Has(Task_); }

        /// <summary>After an update: the copy that starts with Windows becomes this version, and what the old name left behind goes away.</summary>
        public static void Update()
        {
            string me = Assembly.GetExecutingAssembly().Location, o;
            var old = Olds.Where(Has).ToList(); string here = Path.GetDirectoryName(me);
            if (!string.Equals(here, Dir, StringComparison.OrdinalIgnoreCase) && (old.Count > 0 || Has(Task_)))
            {
                if (Set(true) != null) return;
                foreach (string name in old) Run("/Delete /F /TN \"" + name + "\"", out o);
            }
            foreach (string f in Directory.GetFiles(here, Task_ + ".old*.exe")) Delete(f);
            foreach (string name in Olds)
            {
                Delete(Path.Combine(here, name + ".exe")); foreach (string f in Directory.GetFiles(here, name + ".old*.exe")) Delete(f);
                string was = Path.Combine(Path.GetDirectoryName(Dir), name);
                if (!Directory.Exists(was)) continue;
                Delete(Path.Combine(was, name + ".exe"));
                try { Directory.Delete(was); } catch (IOException) { } catch (UnauthorizedAccessException) { } // only if nothing else is in it
            }
        }

        static void Delete(string file) { try { File.Delete(file); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
        public static string Set(bool on)
        {
            string o;
            if (!on) return Run("/Delete /F /TN \"" + Task_ + "\"", out o) == 0 ? null : "Start With Windows could not be turned off: " + o;
            string bad = Create(Task_, "--tray", "PT10S", "PT0S"); return bad == null ? null : "Start With Windows could not be turned on: " + bad;
        }

        /// <summary>A task at sign-in that runs the copy in Program Files. null = done.</summary>
        public static string Create(string task, string arguments, string delay, string limit)
        {
            string o, xml = Path.Combine(Dir, "task.xml"); // not in the temporary folder, where another program could change it before Windows reads it
            try
            {
                Directory.CreateDirectory(Dir);
                string exe = Path.Combine(Dir, Task_ + ".exe"), me = Assembly.GetExecutingAssembly().Location;
                if (!string.Equals(exe, me, StringComparison.OrdinalIgnoreCase)) File.Copy(me, exe, true);
                string user = System.Security.SecurityElement.Escape(Environment.UserDomainName + "\\" + Environment.UserName);
                File.WriteAllText(xml,
                    "<?xml version=\"1.0\" encoding=\"UTF-16\"?>\r\n<Task version=\"1.2\" xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\">" +
                    "<Triggers><LogonTrigger><Enabled>true</Enabled><UserId>" + user + "</UserId><Delay>" + delay + "</Delay></LogonTrigger></Triggers>" +
                    "<Principals><Principal id=\"A\"><UserId>" + user + "</UserId><LogonType>InteractiveToken</LogonType><RunLevel>HighestAvailable</RunLevel></Principal></Principals>" +
                    "<Settings><MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy><DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>" +
                    "<StopIfGoingOnBatteries>false</StopIfGoingOnBatteries><ExecutionTimeLimit>" + limit + "</ExecutionTimeLimit></Settings>" +
                    "<Actions Context=\"A\"><Exec><Command>" + System.Security.SecurityElement.Escape(exe) + "</Command><Arguments>" + arguments + "</Arguments></Exec></Actions></Task>",
                    System.Text.Encoding.Unicode);
                return Run("/Create /F /TN \"" + task + "\" /XML \"" + xml + "\"", out o) == 0 ? null : o;
            }
            catch (Exception e)
            {
                if (!(e is IOException) && !(e is UnauthorizedAccessException)) throw;
                return e.Message;
            }
            finally { Delete(xml); }
        }

        public static int Run(string args, out string output)
        {
            var i = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "schtasks.exe"), args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true };
            using (var p = Process.Start(i))
            {
                p.OutputDataReceived += (s, e) => { }; p.BeginOutputReadLine();
                output = p.StandardError.ReadToEnd().Trim();
                p.WaitForExit();
                return p.ExitCode;
            }
        }
    }
}
