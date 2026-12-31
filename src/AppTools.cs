using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;

namespace M15Control
{
    /// <summary>The newer half of the main window: limits, charge limit, live lights, shortcuts, mini monitor, activity and backups.</summary>
    public sealed partial class MainApp
    {
        // ---------- processor limits ----------

        IMeter _meter; IFrames _frames; volatile bool _wantFrames; int _fps = -1; string _fpsSaid; WattHold _hold; Load _load = new Load(); DispatcherTimer _meterClock; bool _metering, _stopSeen, _tuneFailed; int _tuned = -1; bool _demoStop = false; volatile int _heatNow = -1, _chargeNow = -1; Snapshot _seen;
        const int TopClock = 4700;

        /// <summary>Watts to stay under now, 0 = no limit. A profile wins while it is on.</summary>
        int WattsNow { get { return _does != null && _does.Watts != 0 ? Math.Max(0, _does.Watts) : _set.HoldOn ? _set.HoldWatts : 0; } }

        void LimitsUi()
        {
            _meter = _demo ? (IMeter)new FakeMeter() : new WindowsMeter(); _frames = _demo ? (IFrames)new FakeFrames() : new EtwFrames();
            foreach (string n in new[] { "BoostP", "BoostE" }) { bool fast = n == "BoostP"; string name = n; LimitSlider(n, fast ? _set.BoostP : _set.BoostE, v => { if (fast) _set.BoostP = v; else _set.BoostE = v; F<TextBlock>(name + "Text").Text = BoostMode.Ghz(v); }); }
            var on = F<CheckBox>("HoldOn"); on.IsChecked = _set.HoldOn; on.Click += (s, e) => { _set.HoldOn = on.IsChecked == true; if (_does != null && _does.Watts != 0) Banner(_profile.Name + " sets the watts while it is on. Your choice starts when it ends."); Save(); HoldChanged(); };
            var w = F<Slider>("HoldWatts"); w.Value = _set.HoldWatts; F<TextBlock>("HoldText").Text = _set.HoldWatts + " W"; w.ValueChanged += (s, e) => { _set.HoldWatts = (int)w.Value; F<TextBlock>("HoldText").Text = _set.HoldWatts + " W"; if (!w.IsMouseCaptureWithin) Save(); }; w.LostMouseCapture += (s, e) => Save();
            F<RadioButton>("TabCpu").Click += (s, e) => PowerTab(false); F<RadioButton>("TabCell").Click += (s, e) => PowerTab(true); ChargeUi();
        }

        void PowerTab(bool cell)
        {
            F<RadioButton>(cell ? "TabCell" : "TabCpu").IsChecked = true; F<UIElement>("PowerCpu").Visibility = cell ? Visibility.Collapsed : Visibility.Visible; F<UIElement>("PowerCell").Visibility = cell ? Visibility.Visible : Visibility.Collapsed;
            Motion.Enter(F<FrameworkElement>(cell ? "PowerCell" : "PowerCpu"), 0, 10); if (cell) FindCharge();
        }

        void HoldChanged() { MeterPace(); ShowHold(); SyncPower(); }

        /// <summary>How often the watts and the load are read: every second to hold a limit, every two to show them, and never when nobody needs them.</summary>
        void MeterPace()
        {
            if (_loading || _quitting) return; bool hold = WattsNow > 0, watch = _set.Mini.On || _visible && (_page == "Power" || _page == "Activity" || _page == "Settings");
            if (_meterClock == null) { _meterClock = new DispatcherTimer(); _meterClock.Tick += (s, e) => MeterTick(); }
            if (!hold) { _hold = null; _tuned = -1; } else if (_hold == null) { _hold = new WattHold(TopClock); _tuned = -1; }
            bool frames = _set.Mini.On && _set.Mini.Items.Contains("fps"); if (frames != _wantFrames) { _wantFrames = frames; if (!frames) { _fps = -1; Task.Run(() => { if (!_wantFrames) _frames.Run(false); }); } }
            var every = TimeSpan.FromSeconds(hold || frames ? 1 : 2); if (_meterClock.Interval != every) _meterClock.Interval = every; if (hold || watch) { if (!_meterClock.IsEnabled) _meterClock.Start(); } else _meterClock.Stop();
        }

        async void MeterTick()
        {
            if (_metering || _quitting) return; _metering = true; string bad = null; bool gpu = _visible && _page == "Activity" || (_set.Mini.On || _visible && _page == "Settings") && _set.Mini.Items.Contains("gpu");
            try
            {
                int watts = WattsNow; if (watts > 0 && _hold == null) MeterPace(); var hold = watts > 0 ? _hold : null; var saver = _saver; if (hold != null) hold.Watts = watts;
                _load = await Task.Run(() =>
                {
                    if (_wantFrames) { _frames.Run(true); _fps = _frames.Fps(); } var l = _meter.Read(gpu); if (hold == null) return l; int c = hold.Next(l.Watts);
                    try { if (c != _tuned && saver.Tune(c)) _tuned = c; } catch (HardwareException e) { bad = e.Message; }
                    return l;
                });
                if (_quitting) return; string said = !_wantFrames ? null : _frames.Bad ?? (_fps > 0 ? "ok" : null); if (said != null && said != _fpsSaid) { _fpsSaid = said; Log("frames: " + (said == "ok" ? _fps + " per second" : said)); } if (bad != null && !_tuneFailed) { _tuneFailed = true; Log("watt limit: " + bad); Banner("Windows did not accept the CPU power limit: " + bad); }
                if (_visible && _page == "Power") ShowHold(); if (_visible && _page == "Activity") await _activity.Look(_load, _meter.GpuBy, _seen == null ? -1 : _seen.Temp[0]); ShowMini();
            }
            finally { _metering = false; }
        }

        void ShowHold()
        {
            if (_loading) return; int w = WattsNow; bool theirs = _does != null && _does.Watts != 0; F<CheckBox>("HoldOn").IsChecked = _set.HoldOn;
            F<TextBlock>("WattsNow").Text = _load.Watts < 0 ? "–" : Math.Round(_load.Watts).ToString() + " W"; F<TextBlock>("WattsNow").Foreground = Draw.B(w > 0 && _load.Watts > w * 1.15 ? Kit.Warn : Kit.Text);
            F<TextBlock>("HoldState").Text = Ui.T(w == 0 ? (theirs ? _profile.Name + ": no limit" : "CPU power now") : _hold != null && _hold.Blind ? "No power readings, so it stays at " + BoostMode.Ghz(_tuned > 0 ? _tuned : TopClock) : (theirs ? _profile.Name + ": " : "") + "Up to " + w + " W" + (_hold != null && _tuned > 0 ? ", now at " + BoostMode.Ghz(_tuned) : ""));
            F<TextBlock>("HoldHint").Text = Ui.T(_stopSeen ? "ThrottleStop is open and sets its own limits. The lowest one wins, so use only one of the two." : "Checks every second and lowers the clocks when the CPU goes over. Peaks of a second or two still pass."); F<TextBlock>("HoldHint").Foreground = Draw.B(_stopSeen ? Kit.Warn : Kit.Soft);
        }

        /// <summary>ThrottleStop is never closed or changed, only mentioned.</summary>
        async void FindStop() { bool seen = await Task.Run(() => { if (_demo) return _demoStop; var all = Process.GetProcessesByName("ThrottleStop"); foreach (var p in all) p.Dispose(); return all.Length > 0; }); if (seen != _stopSeen) { _stopSeen = seen; Log("ThrottleStop " + (seen ? "open" : "closed")); } if (!_quitting) ShowHold(); }

        /// <summary>What Activity says about the limits of this app, or null.</summary>
        string LimitsNow() { return LowOn ? "Low Power is on, so the CPU stays under " + BoostMode.Ghz(_set.CpuMax) + "." : WattsNow > 0 && _tuned > 0 ? "Your CPU limit of " + WattsNow + " W is holding it at " + BoostMode.Ghz(_tuned) + "." : BoostNow != BoostMode.Full ? "Processor Boost is on " + BoostMode.Name(BoostNow) + ", so the CPU is not at full speed." : null; }

        // ---------- charge limit ----------

        ICharge _charge; bool _chargeAsked, _chargeBusy, _chargeLoading; ChargeSetting _chargeSet;

        void ChargeUi()
        {
            var on = F<CheckBox>("ChargeOn"); var s = F<Slider>("ChargeStop"); s.Value = _set.ChargeStop; F<TextBlock>("ChargeText").Text = _set.ChargeStop + "%";
            on.Click += (o, e) => SetCharge(on.IsChecked == true); Action drop = () => { if (_chargeLoading) return; Save(); if (on.IsChecked == true && _chargeSet != null && _chargeSet.Stop != _set.ChargeStop) SetCharge(true); };
            s.ValueChanged += (o, e) => { F<TextBlock>("ChargeText").Text = (int)s.Value + "%"; if (_chargeLoading) return; _set.ChargeStop = (int)s.Value; if (!s.IsMouseCaptureWithin) drop(); }; s.LostMouseCapture += (o, e) => drop(); F<UIElement>("ChargeBar").Opacity = 0.45; F<UIElement>("ChargeBar").IsEnabled = false;
        }

        /// <summary>Asked once, the first time the Battery tab is opened. Only reads.</summary>
        async void FindCharge()
        {
            if (_chargeAsked) return; _chargeAsked = true; var lines = new List<string>(); string bad = null;
            try { await Task.Run(() => { _charge = _demo ? DemoCharge : Charging.Find(lines.Add); if (_charge != null) _chargeSet = _charge.Read(); }); } catch (HardwareException e) { bad = e.Message; _charge = null; }
            foreach (string l in lines) Log("charge: " + l); if (bad != null) Log("charge: " + bad); if (!_quitting) ShowCharge();
        }
#if DEMO
        ICharge DemoCharge = new FakeCharge();
#else
        const ICharge DemoCharge = null;
#endif

        void ShowCharge()
        {
            bool can = _charge != null && _chargeSet != null, on = can && _chargeSet.Mode == ChargeSetting.Custom; _chargeLoading = true; F<CheckBox>("ChargeOn").IsEnabled = can && !_chargeBusy; F<CheckBox>("ChargeOn").IsChecked = on; F<UIElement>("ChargeBar").IsEnabled = can && !_chargeBusy; F<UIElement>("ChargeBar").Opacity = can ? 1 : 0.45;
            if (on && _chargeSet.Stop >= 55) { _set.ChargeStop = _chargeSet.Stop; F<Slider>("ChargeStop").Value = _chargeSet.Stop; } _chargeLoading = false; ChargeSays(can, on);
        }

        void ChargeSays(bool can, bool on)
        {
            F<TextBlock>("ChargeHint").Text = Ui.T(!can ? "This laptop does not let Windows set it. You can do it in the BIOS: restart, press F2, and look for Battery Charge Mode under Power." : on ? "Charges up to " + _chargeSet.Stop + "%, and starts again below " + _chargeSet.Start + "%. The laptop remembers it, also with the app closed." + (_chargeNow > _chargeSet.Stop ? " The battery is at " + _chargeNow + "% now. It stays there until you use it unplugged, because the limit only stops new charging." : "") : "Stops before 100% to age the battery less. Good if the laptop is plugged in most of the time. Now: " + ChargeSetting.Name(_chargeSet.Mode) + ".");
        }

        /// <summary>The first change remembers what the BIOS had, and Off puts it back.</summary>
        async void SetCharge(bool on)
        {
            if (_charge == null || _chargeBusy) { ShowCharge(); return; } _chargeBusy = true; string bad = null; int stop = _set.ChargeStop;
            try
            {
                if (on && _chargeSet.Mode != ChargeSetting.Custom) { _set.ChargeWas = _chargeSet; Save(); }
                var was = _set.ChargeWas; var want = on ? ChargeSetting.Limit(stop) : was != null && was.Mode != ChargeSetting.Custom ? was : new ChargeSetting { Mode = ChargeSetting.Adaptive, Start = _chargeSet.Start, Stop = _chargeSet.Stop };
                await Task.Run(() => { try { Charging.Set(_charge, want); } finally { _chargeSet = _charge.Read(); } }); Log("charge: " + _chargeSet); if (!on) { _set.ChargeWas = null; Save(); }
            }
            catch (HardwareException e) { bad = e.Message; Log("charge: " + e.Message); }
            _chargeBusy = false; if (_quitting) return; ShowCharge(); if (bad != null) Banner("The charge limit was not changed. " + bad);
        }

        // ---------- live lights ----------

        /// <summary>What the keys show now: 0, 1 or 2 for the temperature, and whether the top row is the battery.</summary>
        void LiveNow(out int heat, out bool charge)
        {
            string p = _does == null ? "" : _does.Live; heat = p == "" ? _set.HeatKeys : p == Ready.LiveHeat || p == Ready.LiveBoth ? Math.Max(1, _set.HeatKeys) : 0; charge = p == "" ? _set.ChargeKeys : p == Ready.LiveCharge || p == Ready.LiveBoth;
        }

        void ApplyLive()
        {
            foreach (var p in _heatPills) p.Value.IsChecked = p.Key == _set.HeatKeys.ToString(); foreach (var p in _chargePills) p.Value.IsChecked = p.Key == (_set.ChargeKeys ? "1" : "0");
            F<TextBlock>("LiveHint").Text = Ui.T(_does != null && _does.Live != "" ? _profile.Name + " decides this while it is on." : "They go over the style you picked. The halo and the alienhead can show the temperature too, in their own page.");
            if (_show == null) return; int heat; bool charge; LiveNow(out heat, out charge); if (_testing || heat == 0 && !charge) _show.Over = null; else _show.Over = f => LiveInfo.Over(f, heat, _heatNow, charge, _chargeNow); _show.Again();
        }

        void SetLive(Action change) { change(); if ((_set.HeatKeys > 0 || _set.ChargeKeys) && _set.LightMode == "" && _show != null) { _set.LightMode = Off; LightsChanged(); } ApplyLive(); Save(); } // with no style picked yet, the rest of the keys stay dark

        /// <summary>New readings, also while the window is closed.</summary>
        void Warm(int temp)
        {
            int c = _power.Charge; bool news = temp != _heatNow || c != _chargeNow; _heatNow = temp; if (c != _chargeNow) { _chargeNow = c; if (_chargeSet != null) ChargeSays(true, _chargeSet.Mode == ChargeSetting.Custom); } if (_rear != null) _rear.Warm(LiveInfo.HeatColor(temp / 2 * 2)); if (news && _show != null && _show.Over != null) _show.Again(); if (_set.Mini.On) ShowMini();
        }

        // ---------- profiles by hand, and turbo ----------

        bool _dellTurbo; int _turboWas = -1;

        /// <summary>Switches a profile on, or back to automatic with "". "say" shows it on the screen, for the shortcuts.</summary>
        void UseProfile(string id, bool say)
        {
            _set.Using = id; Save(); Log("use profile: " + (id == "" ? "automatic" : id)); WatchApps(); _profiles.Mark(); var p = Ready.Find(_set, id); if (say) _osd.Say("Profile", p == null ? "Automatic" : p.Name); ShowMini();
        }

        /// <summary>Fn+F1 may switch Dell's own turbo without telling anyone. Then the app follows it: its limits step aside and the fans are Dell's. Manual fans light the same signal, so they do not count.</summary>
        void FollowTurbo(Snapshot s)
        {
            if (s.Turbo < 0) return; bool mine = s.Profile == 0 || _fans != null && _fans.CurvesOn && _set.ManualFans; int now = mine ? 0 : s.Turbo == 1 ? 1 : 0; int was = _turboWas; _turboWas = now; if (was < 0 || was == now) return;
            Log("Dell turbo: " + (now == 1 ? "on" : "off")); _dellTurbo = now == 1; if (now == 1 && _set.Using == Ready.Turbo) _set.Using = ""; WatchApps(); _osd.Say("Turbo", now == 1 ? "On" : "Off");
        }

        // ---------- shortcuts ----------

        /// <summary>A shortcut was pressed, in any program.</summary>
        async void Hot(string action)
        {
            if (_quitting) return; Log("shortcut: " + action);
            if (action.StartsWith(Shortcut.Profile))
            {
                string id = action.Substring(Shortcut.Profile.Length); 
                if (_dellTurbo && id == Ready.Turbo) { _osd.Say("Turbo", "On"); return; } // Dell's own one is on, and the same key turns it off
                UseProfile(_set.Using == id ? "" : id, true);
            }
            else if (action == Shortcut.Next) UseProfile(Ready.Next(_set), true);
            else if (action == Shortcut.Low) { SetLow(!LowOn); _osd.Say("Low Power", LowOn ? "On" : "Off"); }
            else if (action == Shortcut.Mini) { _set.Mini.On = !_set.Mini.On; MiniChanged(); }
            else if (action == Shortcut.Theme_) { var t = Theme.All[(_themeAt = (_themeAt + 1) % Theme.All.Length)]; UseTheme(t); _osd.Say("Theme", t.Name); }
            else if (action == Shortcut.Fan)
            {
                var ids = Presets.Fans.Select(p => p.Id).Concat(new[] { Presets.Custom }).ToList(); if (_fans == null || !_fans.Hardware.CanWrite) { _osd.Say("Fans", "Not available"); return; }
                string next = ids[(ids.IndexOf(_activeFan) + 1) % ids.Count]; if (_fanBusy) return; _osd.Say("Fans", (string)_fanPills[next].Content + (await SetFan(next, false) ? "" : ": not changed"));
            }
        }
        int _themeAt = -1;

        void ShortcutsChanged()
        {
            _hot.Set(_set.Shortcuts); foreach (string a in _hot.Taken) Log("shortcut taken by another program: " + a); Listen(); if (_profiles != null) _profiles.Mark(); Save();
        }

        /// <summary>The keys made for the laptop are only listened to while one is a shortcut, or while a new one is being picked.</summary>
        void Listen()
        {
            bool need = _hot.Listens || _settings != null && _settings.Asking; _watch.Typed = _hot.Typed || _settings != null && _settings.Asking; _watch.Laptop = need ? (Action<string>)(code => { if (_settings.Asking) _settings.Take(code); else _hot.Raw(code); }) : null; var now = Effects.Find(_set.LightMode); _watch.Set(_show != null && !_testing && now != null && now.Reactive, _testing);
        }

        // ---------- mini monitor ----------

        void MiniChanged()
        {
            _set.Mini.Fix(); if (_set.Mini.On) { if (_mini == null) _mini = new MiniWindow(_set.Mini, ShowWindow, () => { Save(); _settings.Mini(); ShowMini(); }); else _mini.Build(); } else if (_mini != null) _mini.Hide(); _settings.Mini(); MeterPace(); ShowMini(); Save();
        }

        void ShowMini()
        {
            bool shown = _visible && _page == "Settings"; if (_quitting || !shown && !_set.Mini.On) return; var s = _seen; var p = _profile;
            var d = new MiniData { CpuTemp = s == null ? -1 : s.Temp[0], GpuTemp = s == null ? -1 : s.Temp[1], CpuRpm = s == null ? -1 : s.Rpm[0], GpuRpm = s == null ? -1 : s.Rpm[1], Charge = _power.Charge, Fps = _fps, Load = _load, Profile = p == null ? "Automatic" : p.Name }; if (shown) _settings.Preview.Show(d); if (_mini != null && _set.Mini.On) _mini.Show(d);
        }

        // ---------- the pages made in code ----------

        void ToolsUi()
        {
            foreach (var o in new[] { new[] { "0", "Off" }, new[] { "1", "Number Row" }, new[] { "2", "Whole Keyboard" } }) AddPill(F<Panel>("HeatPills"), _heatPills, o[0], o[1], "live heat", null, v => SetLive(() => _set.HeatKeys = int.Parse(v)));
            foreach (var o in new[] { new[] { "0", "Off" }, new[] { "1", "Top Row" } }) AddPill(F<Panel>("ChargePills"), _chargePills, o[0], o[1], "live charge", null, v => SetLive(() => _set.ChargeKeys = v == "1"));
            F<Button>("LiveSet").Click += (s, e) => { ApplyLive(); F<Popup>("LivePopup").IsOpen = true; };
            _activity = new ActivityPanel(_demo ? (IProcesses)new FakeProcesses() : new WindowsProcesses(), LimitsNow, Log); F<Border>("PageActivity").Child = _activity.View;
            _hot = new HotKeys(Hot); _settings = new SettingsPanel(_set, _hot, MiniChanged, ShortcutsChanged, SaveBackup, RestoreBackup, UndoRestore); _settings.Changed += Listen; F<Border>("SettingsHost").Child = _settings.View; ShortcutsChanged(); _settings.Rows();
            if (!_demo) _settings.Undo(File.Exists(Backup.Before)); FindStop(); TourUi();
        }

        // ---------- backups ----------

        static string Version { get { return System.Reflection.Assembly.GetExecutingAssembly().GetName().Version.ToString(3); } }

        void SaveBackup()
        {
            var d = new Microsoft.Win32.SaveFileDialog { Title = "Save Backup", FileName = Backup.FileName, Filter = "AlienRig settings|*.json", InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments) }; if (d.ShowDialog(_w) != true) return;
            try { Backup.Save(d.FileName, _set, Version); _settings.Say("Saved in " + d.FileName); Log("backup saved"); } catch (IOException e) { _settings.Say("It could not be saved: " + e.Message); } catch (UnauthorizedAccessException e) { _settings.Say("It could not be saved: " + e.Message); }
        }

        async void RestoreBackup()
        {
            var d = new Microsoft.Win32.OpenFileDialog { Title = "Restore Backup", Filter = "AlienRig settings|*.json" }; if (d.ShowDialog(_w) != true) return;
            Backup b; try { b = Backup.Open(d.FileName); } catch (HardwareException e) { _settings.Say(e.Message); return; } catch (UnauthorizedAccessException e) { _settings.Say(e.Message); return; }
            if (!await _settings.Ask.Show("Restore the Backup From " + b.When + "?", "It replaces your fans, lights, profiles, limits and shortcuts, and the app starts again. Undo Last Restore brings back what you have now.", "Restore")) return; Restore(b.Settings, true);
        }

        async void UndoRestore()
        {
            var s = Settings.Read<Settings>(Backup.Before); if (s == null) { _settings.Undo(false); _settings.Say("There is nothing to bring back."); return; }
            if (!await _settings.Ask.Show("Undo the Last Restore?", "The settings from before it come back, and the app starts again.", "Undo")) return; Restore(Settings.Fix(s, true), false);
        }

        void Restore(Settings back, bool keep)
        {
            try { Save(); if (keep) Settings.Write(Backup.Before, _set); Settings.Write(Settings.File_, Backup.Merge(_set, back)); if (!keep) File.Delete(Backup.Before); }
            catch (IOException e) { _settings.Say("It could not be restored: " + e.Message); return; } catch (UnauthorizedAccessException e) { _settings.Say("It could not be restored: " + e.Message); return; }
            _noSave = true; Log("settings restored"); Restart(); // closing must not write the old ones again
        }
    }
}
