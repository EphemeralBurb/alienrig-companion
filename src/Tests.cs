#if DEMO
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace M15Control
{
    /// <summary>Runs against simulated hardware only.</summary>
    static class Tests
    {
        static readonly List<string> Log = new List<string>();
        static int _bad;

        static void Is(string what, bool ok) { Log.Add((ok ? "ok     " : "FAIL   ") + what); if (!ok) _bad++; }
        static void Ticks(FanEngine e, int n) { for (int i = 0; i < n; i++) e.Tick(); }
        static CurvePoint[] Line() { return new[] { new CurvePoint(40, 0), new CurvePoint(90, 100) }; }

        public static int Run(string output)
        {
            string marker = Path.Combine(Path.GetTempPath(), "m15-test-" + Guid.NewGuid().ToString("N"));
            try { All(marker); }
            catch (Exception e) { Is("no exceptions: " + e, false); }
            finally { File.Delete(marker); }
            Log.Add(_bad == 0 ? "ALL GOOD (" + Log.Count + " tests)" : _bad + " FAILED");
            if (output != null) File.WriteAllLines(output, Log); else Log.ForEach(Console.WriteLine);
            return _bad;
        }

        static void All(string marker)
        {
            // Curves
            var c = Curve.Clean(new[] { new CurvePoint(80, 20), new CurvePoint(50, 60), new CurvePoint(300, 900) });
            Is("curve is sorted, in range and never falls", c[0].T == 50 && c[1].B == 60 && c[2].T == 100 && c[2].B == 100);
            Is("empty curve = 100%", Curve.Eval(Curve.Clean(null), 50) == 100);
            Is("interpolation", Curve.Eval(Line(), 65) == 50 && Curve.Eval(Line(), 20) == 0 && Curve.Eval(Line(), 99) == 100);
            foreach (var p in Presets.Fans)
                Is("preset " + p.Id + " reaches 100% before heat protection", Curve.Eval(p.Cpu, FanEngine.EmergencyAt[0]) == 100 && Curve.Eval(p.Gpu, FanEngine.EmergencyAt[1]) == 100);
            var old = Settings.ParseAlienfan(new byte[] { 0, 0, 0x28, 0x29, 0x47, 0x5A, 0x50, 0x64, 0x57, 0x64, 0x64, 0x64 });
            Is("imports the alienfan curve", old.Any(p => p.T == 71 && p.B == 90) && Curve.Eval(old, 80) == 100);

            var kept = new Settings { CustomCpu = Line().ToList(), CustomGpu = Line().ToList() }; Settings.StartOver(kept, old, old);
            var copied = new Settings { CustomCpu = old.ToList(), CustomGpu = old.ToList() }; Settings.StartOver(copied, old, old);
            Is("custom: an edited curve stays, the alienfan copy is replaced", Curve.Eval(kept.CustomCpu, 65) == 50 && Curve.Eval(copied.CustomCpu, 83) == 55 && Curve.Eval(copied.CustomGpu, 78) == 60);
            Is("custom: full speed before heat protection", Curve.Eval(Presets.StartCpu, FanEngine.EmergencyAt[0]) == 100 && Curve.Eval(Presets.StartGpu, FanEngine.EmergencyAt[1]) == 100);

            // Reading only
            var hw = new FakeThermal(); string rival = null;
            var e = new FanEngine(hw, () => rival, marker);
            Ticks(e, 5);
            Is("writes nothing until something is picked", hw.Writes == 0);

            // Curve on
            hw.Profile = 0xA4;
            e.UseCurves(Line(), Line()); Ticks(e, 1);
            Is("a curve runs on Balanced, not on manual mode, and leaves a marker", hw.Profile == 0xA0 && hw.ReadTurbo() == 0 && File.Exists(marker));
            Is("applies each curve to its sensor", hw.Boost[0] == Curve.Eval(Line(), 62) && hw.Boost[1] == Curve.Eval(Line(), 55));
            hw.Temps[0] = 80; Ticks(e, 1);
            Is("speeds up at once", hw.Boost[0] == 80);
            hw.Temps[0] = 78; Ticks(e, 3);
            Is("ignores small drops", hw.Boost[0] == 80);
            hw.Temps[0] = 50; Ticks(e, 1);
            Is("slows down gradually", hw.Boost[0] == 76);
            Ticks(e, 40);
            Is("ends at the curve speed", hw.Boost[0] == Curve.Eval(Line(), 53));

            // The low part of a curve runs on Quiet, the rest on Balanced
            var qh = new FakeThermal { Profile = 0xA4 }; var qe = new FanEngine(qh, () => null, null); var said = new List<string>(); qe.Updated += x => { if (x.Message != null) said.Add(x.Message); };
            var silent = Presets.Fans[0]; var daily = Presets.Fans[1]; var top100 = Presets.Fans[3];
            qe.UseCurves(silent.Cpu, silent.Gpu, "silent"); Ticks(qe, 1); Is("Silent runs on Dell's Quiet mode", qh.Profile == 0xA3 && qh.Boost[0] == Curve.Eval(silent.Cpu, 62));
            qh.Temps[0] = 70; qh.Temps[1] = 68; Ticks(qe, 8); Is("and is exactly Quiet at 70 and 68 degrees", qh.Profile == 0xA3 && qh.Boost[0] == 0 && qh.Boost[1] == 0); qh.Temps[1] = 55;
            qh.Temps[0] = 84; Ticks(qe, 1); Is("and moves to Balanced at once when it gets hot", qh.Profile == 0xA0 && qh.Boost[0] == Curve.Eval(silent.Cpu, 84));
            qh.Temps[0] = 60; Ticks(qe, 5); Is("without flipping back right away", qh.Profile == 0xA0); Ticks(qe, 30); Is("and returns to Quiet when it stays cool", qh.Profile == 0xA3 && qe.CurvesOn && said.Count == 0);
            qe.UseCurves(top100.Cpu, top100.Gpu, "max"); Ticks(qe, 1); Is("Max is at full speed at once, on Balanced", qh.Profile == 0xA0 && qh.Boost[0] == 100 && qh.Boost[1] == 100);
            qh.Temps[0] = 63; qh.Temps[1] = 60; qe.UseCurves(daily.Cpu, daily.Gpu, "daily"); Ticks(qe, 1); Is("from Max to Daily in one step", qh.Profile == 0xA0 && qh.Boost[0] == Curve.Eval(daily.Cpu, 63) && qh.Boost[1] == Curve.Eval(daily.Gpu, 60));
            qe.UseCurves(silent.Cpu, silent.Gpu, "silent"); Ticks(qe, 1); Is("and from Daily to Silent", qh.Profile == 0xA3 && qh.Boost[0] == Curve.Eval(silent.Cpu, 63));
            qh.Temps[1] = 86; Ticks(qe, 1); Is("heat protection leaves Quiet", qh.Profile == 0xA0 && qh.Boost[0] == 100 && qh.Boost[1] == 100);
            qh.Temps[1] = 60; qe.UseCurves(silent.Cpu, silent.Gpu, "silent"); Ticks(qe, 1); qh.Profile = 0xA0; Ticks(qe, 3); Is("a slow answer from the BIOS is not taken for a change, but a real one is", !qe.CurvesOn && qh.Profile == 0xA0 && qh.Boost[0] == 0);
            qh.Profile = 0xA4; qe.UseCurves(silent.Cpu, silent.Gpu, "silent"); Ticks(qe, 2); qe.Dispose(); Is("and closing gives back the mode there was", qh.Profile == 0xA4 && qh.Boost[0] == 0);

            // Heat protection
            e.UseCurves(new[] { new CurvePoint(30, 0), new CurvePoint(100, 0) }, Line());
            hw.Temps[0] = 95; Ticks(e, 1);
            Is("heat protection: both at 100%", hw.Boost[0] == 100 && hw.Boost[1] == 100);
            hw.Temps[0] = 92; Ticks(e, 1);
            Is("heat protection holds for a while", hw.Boost[0] == 100);
            hw.Temps[0] = 60; Ticks(e, 60);
            Is("heat protection ends when cool", hw.Boost[0] == 0);

            hw.Temps[1] = 85; Ticks(e, 1); hw.Temps[1] = 80; Ticks(e, 40);
            Is("heat protection lets go of a GPU that stays warm", hw.Boost[1] == Curve.Eval(Line(), 83) || hw.Boost[1] == 80);
            hw.Temps[1] = 85; Ticks(e, 1); hw.Temps[1] = 83; e.UseCurves(Line(), Line()); Ticks(e, 40);
            Is("picking a preset ends heat protection if it is no longer too hot", hw.Boost[1] < 100);
            hw.Temps[1] = 85; e.UseCurves(Line(), Line()); Ticks(e, 1);
            Is("and keeps it if it is", hw.Boost[0] == 100 && hw.Boost[1] == 100);
            hw.Temps[1] = 55; Ticks(e, 40);

            var last = new Snapshot(); e.Updated += s => last = s;
            e.UseCurves(Line(), Line(), "gaming"); Ticks(e, 1);
            Is("status says which preset is active", last.Curves && last.Tag == "gaming");
            e.Stop(); hw.Profile = 0; Ticks(e, 1);
            Is("warns when manual mode is left uncontrolled", last.Orphan);
            hw.Profile = 0xA4; e.UseCurves(Line(), Line());

            // A laptop whose fans only listen in manual mode
            e.Stop(); hw.BoostNeedsManual = true; hw.Temps[0] = 85; hw.Profile = 0xA4;
            e.UseCurves(Line(), Line(), "gaming"); int told = 0; Action<Snapshot> hear = x => { if (x.NoEffect) told++; }; e.Updated += hear; Ticks(e, 10);
            Is("gives the fans time to speed up", e.CurvesOn && told == 0);
            Ticks(e, 10);
            Is("fans that ignore the curve: says so once and leaves Balanced", !e.CurvesOn && told == 1 && hw.Profile == 0xA0 && hw.Boost[0] == 0 && !File.Exists(marker));
            e.Manual = true; e.UseCurves(Line(), Line(), "gaming"); Ticks(e, 40);
            Is("manual mode only if accepted", e.CurvesOn && hw.Profile == 0 && hw.Boost[0] == Curve.Eval(Line(), 85) && told == 1);
            e.Stop(); e.Manual = false; e.Updated -= hear; hw.BoostNeedsManual = false; hw.Temps[0] = 62; hw.Profile = 0xA4; e.UseCurves(Line(), Line());

            // Giving control back
            e.Stop();
            Is("stopping restores the previous mode and clears the marker", hw.Profile == 0xA4 && hw.Boost[0] == 0 && !File.Exists(marker));

            e.UseCurves(Line(), Line()); Ticks(e, 1);
            hw.FailReads = true; Ticks(e, 2);
            Is("two failed reads: keeps going", e.CurvesOn);
            Ticks(e, 1);
            Is("three failed reads: gives control back", !e.CurvesOn && hw.Profile == 0xA4);
            hw.FailReads = false;

            e.UseCurves(Line(), Line()); Ticks(e, 1);
            hw.Profile = 0xA3; int w = hw.Writes; Ticks(e, 3);
            Is("respects a mode changed outside the app and removes the extra speed", !e.CurvesOn && hw.Profile == 0xA3 && hw.Writes == w + 2 && hw.Boost[0] == 0 && hw.Boost[1] == 0);
            w = hw.Writes;

            rival = "another program"; bool refused = false;
            try { e.UseCurves(Line(), Line()); } catch (HardwareException) { refused = true; }
            Is("refuses to start next to another fan program", refused && !e.CurvesOn && hw.Writes == w);
            rival = null;
            e.UseCurves(Line(), Line()); Ticks(e, 1); rival = "another program"; w = hw.Writes; Ticks(e, 6);
            Is("steps aside if another fan program opens", !e.CurvesOn);
            rival = null;

            File.WriteAllText(marker, "164"); hw.Profile = 0; hw.Boost[0] = 10;
            Is("recovers from an unexpected close", e.RecoverIfNeeded() && hw.Profile == 0xA0 && hw.Boost[0] == 0 && !File.Exists(marker));

            hw.Profile = 0xA4; e.UseCurves(Line(), Line()); Ticks(e, 1); e.Dispose();
            Is("gives control back on exit", hw.Profile == 0xA4);

            // Keyboard
            int n = Layout.Keys.Count;
            Is("every key has its own light", Layout.Keys.Select(k => k.Light).Distinct().Count() == n);
            for (int row = 0; row < 6; row++)
                Is("row " + (row + 1) + " is complete", Math.Abs(Layout.Keys.Where(k => k.Y == row).Sum(k => k.W) - 16) < 0.001);
            var packets = V5.Keys(Enumerable.Repeat(0x112233, n).ToArray());
            Is("packets are 64 bytes with id 0xCC", packets.All(p => p.Length == 64 && p[0] == 0xCC));
            var colorPackets = packets.Where(p => p[1] == 0x8C && p[2] == 0x02).ToList();
            var esc = colorPackets[0];
            Is("color block is light+1, R, G, B", esc[4] == 1 && esc[5] == V5.Led(0x11) && esc[6] == V5.Led(0x22) && esc[7] == V5.Led(0x33));
            Is("LED colors: pure ones stay, middle ones get darker, none disappears", V5.Led(0) == 0 && V5.Led(255) == 255 && V5.Led(128) == 65 && V5.Led(1) == 1 && V5.Led(0xFF8000 >> 8) == 65);
            Is("every key is sent once", colorPackets.SelectMany(p => Enumerable.Range(1, 15).Select(i => p[i * 4])).Where(x => x != 0).OrderBy(x => x)
                .SequenceEqual(Layout.Keys.Select(k => (byte)(k.Light + 1)).OrderBy(x => x)));
            Is("ends with apply", packets.Last()[1] == 0x8B && packets.Last()[3] == 0xFF);
            Is("brightness 100% = 255", V5.Brightness(100).Last()[4] == 255 && V5.Brightness(0).Last()[4] == 0);

            // Effects
            foreach (var p in Effects.All)
            {
                bool inRange = true, moves = false;
                foreach (int count in new[] { p.MinColors, p.Colors.Length, p.MaxColors }.Distinct())
                    foreach (bool reverse in new[] { false, true })
                    {
                        var q = p.Defaults(); q.Reverse = reverse;
                        q.Colors = Enumerable.Range(0, count).Select(i => i < p.Colors.Length ? p.Colors[i] : 0x336699).ToArray();
                        int[] first = p.Frame(0, q);
                        for (double t = 0; t < 40; t += 0.04)
                        {
                            var f = p.Frame(t, q);
                            inRange &= f.Length == n && f.All(x => x >= 0 && x <= 0xFFFFFF);
                            moves |= !f.SequenceEqual(first);
                        }
                    }
                Is(p.Id + ": valid colors with any setting", inRange);
                if (!p.Reactive) Is(p.Id + (p.Animated ? ": moves" : ": stays still"), moves == p.Animated);
            }
            Is("speed grows", Effects.Rate(1) < Effects.Rate(50) && Effects.Rate(50) < Effects.Rate(100));
            var wave = Effects.Find("wave");
            Is("bad saved colors go back to the preset", Effects.Clean(wave, new LightParams { Id = "wave", Colors = new int[0], Speed = 900 }).Colors.Length == 3 && Effects.Clean(wave, new LightParams { Speed = 900 }).Speed == 50);
            bool same = true;
            foreach (int c0 in new[] { 0, 0xFFFFFF, 0xFF2010, 0x20E040, 0x8000FF, 0x123456 }) { double hh, ss, vv; Effects.ToHsv(c0, out hh, out ss, out vv); same &= Effects.Hsv(hh, ss, vv) == c0; }
            Is("color picker keeps the exact color", same);
            int hex; Is("hex box", ColorPicker.TryHex("#00E5ff", out hex) && hex == 0x00E5FF && !ColorPicker.TryHex("#12", out hex) && !ColorPicker.TryHex("zzzzzz", out hex));

            // Light engine
            var kb = new FakeLights(); var show = new LightShow(kb);
            Is("sends nothing before the user picks a light", !show.Step(0.05) && kb.Calls == 0);
            show.Still(new int[n], 80); show.Step(0.05); int calls = kb.Calls;
            Is("a still design is sent once", calls == 3 && V5.Led(255, 80) == 204 && V5.Led(255, 0) == 0 && !show.Step(0.05) && kb.Calls == calls);
            show.Play(wave, wave.Defaults(), 80);
            Is("an animation keeps sending", show.Step(0.05) && show.Step(0.05) && kb.Calls == calls + 2);
            show.Still(new int[n], 40); show.Step(0.05);
            Is("a new brightness goes out with the next frame", kb.Calls == calls + 3);
            show.Reclaim(); show.Step(0.05);
            Is("after sleep everything is sent again", kb.Calls == calls + 6);
            string failure = null; show.Failed += m => failure = m; kb.Fail = true; show.Start(); show.Play(wave, wave.Defaults(), 80);
            System.Threading.Thread.Sleep(300);
            Is("reports a keyboard failure and stops", failure != null);
            show.Dispose();

            // Reactive lights
            foreach (var p in Effects.All.Where(x => x.Reactive))
            {
                var rk = new FakeLights(); var rs = new LightShow(rk); int[] now = null; rs.Frame += x => now = x;
                bool good = true;
                foreach (int count in new[] { p.MinColors, p.MaxColors }.Distinct())
                {
                    var q = p.Defaults(); q.Colors = Enumerable.Range(0, count).Select(i => 0x102030 * (i + 1)).ToArray();
                    rs.Play(p, q, 80);
                    for (int i = 0; i < 400; i++) { if (i < 200) rs.Press(Layout.Keys[i * 7 % n]); rs.Step(0.05); good &= now.All(x => x >= 0 && x <= 0xFFFFFF); }
                }
                Is(p.Id + ": valid colors with heavy typing", good);
                rs.Play(p, p.Defaults(), 80); for (int i = 0; i < 400; i++) rs.Step(0.05);
                Is(p.Id + (p.IdleDrops ? ": keeps dropping when idle" : ": rests when idle"), rs.Step(0.05) == p.IdleDrops);
            }
            var hk = new FakeLights(); var hs = new LightShow(hk); int[] hf = null; hs.Frame += x => hf = x;
            var hm = Effects.Find("heatmap"); hs.Play(hm, hm.Defaults(), 80);
            int g = Layout.Keys.FindIndex(k => k.Label == "G");
            for (int i = 0; i < 30; i++) { hs.Press(Layout.Keys[g]); hs.Step(0.05); }
            Is("heat map: the most used key is the hottest", hf[g] == 0xFF2010 && hf[0] == 0x000830);
            hs.Play(wave, wave.Defaults(), 80); hs.Press(Layout.Keys[g]); hs.Step(0.05); hs.Play(hm, hm.Defaults(), 80); hs.Step(0.05);
            Is("heat map: forgotten when the preset changes", hf.All(x => x == 0x000830));
            Func<int, int, int, int> found = (vk, make, flags) => { Key k = KeyWatch.Find(vk, make, flags); return k == null ? 0 : k.Vk; };
            Is("tells left and right keys apart", found(0x10, 0x36, 0) == 161 && found(0x10, 0x2A, 0) == 160 && found(0x11, 0x1D, 2) == 163 && found(0x12, 0x38, 0) == 164 && found(255, 0x2A, 2) == 0 && found(0x13, 0x1D, 4) == 0 && found(173, 0, 0) == 173);
            // In Latin American Spanish the key next to L reports the code that ` has in the US layout.
            Is("finds the physical key in any language", found(0xC0, 0x27, 0) == 186 && found(0xDC, 0x29, 0) == 192 && found(0xDE, 0x1A, 0) == 219);
            Is("every key has its own scan code", Layout.Keys.Count(k => k.Scan == 0) == 2 && Layout.Keys.Where(k => k.Scan != 0).Select(k => k.Scan).Distinct().Count() == Layout.Keys.Count - 2);
            // MapVirtualKey knows the US layout, so it can check the table.
            IntPtr us = KeyNames.Installed(0x0409), latam = KeyNames.Installed(0x080A);
            Func<IntPtr, int, string> name = (lang, vk) => KeyNames.Of(Layout.Keys.First(k => k.Vk == vk), lang);
            if (us != IntPtr.Zero) Is("US letters match the keyboard", Layout.Keys.All(k => KeyNames.Of(k, us) == k.Label));
            if (latam != IntPtr.Zero) Is("shows the Latin American letters", name(latam, 186) == "\u00D1" && name(latam, 81) == "Q" && name(latam, 13) == "Enter" && name(latam, 219) == "\u00B4");

            foreach (string id in new[] { "zones", "rows", "groups" }) Is("still preset " + id, Effects.Find(id).Frame(0, Effects.Find(id).Defaults()).Distinct().Count() >= 4);
            Is("Fn+F7 goes off, medium, high", LightKey.Next(100) == 0 && LightKey.Next(0) == 50 && LightKey.Next(50) == 100 && LightKey.Next(70) == 0);

            Func<string, int, int, int, int, ModeTest> mode = (id, a, b, cw, gw) => { var m = new ModeTest { Name = id }; m.Add(new[] { a, b, cw, gw }); m.Add(new[] { a + 40, b - 40, -1, gw }); return m; };
            string verdict = ModeTest.Verdict(new[] { mode("Balanced", 3560, 4180, 18, 45), mode("Performance", 3600, 4200, 19, 47), mode("Quiet", 3330, 3600, 18, 45) });
            Is("compares modes: " + verdict, verdict.Contains("Performance makes no difference") && verdict.Contains("Quiet 3350/3580 RPM"));

            // Answers recorded from the m15 R7 while pressing Fn+F7
            Func<string, byte[]> bytes = x => { var b = new byte[64]; for (int i = 0; i * 2 < x.Length; i++) b[i] = Convert.ToByte(x.Substring(i * 2, 2), 16); return b; };
            Is("reads the Fn+F7 level", V5.Level(bytes("CC948C7B0087FFFFFFFF7C557BAA8800000077008B00")) == 0 && V5.Level(bytes("CC948C7B0087FFFFFFFF7C557BAA8800000077008B80")) == 50 && V5.Level(bytes("CC948C7B0087FFFFFFFF7C557BAA8800000077008BFF")) == 100 && V5.Level(bytes("CC9317112100")) == -1);
            var lk = new FakeLights(); var ls = new LightShow(lk); var heard = new List<int>(); ls.LevelChanged += heard.Add; ls.Still(new int[Layout.Keys.Count], 100); ls.Step(0.1);
            ls.AskLevel(); lk.Level = 0; ls.AskLevel(); ls.AskLevel(); lk.Level = -1; ls.AskLevel(); lk.Level = 50; ls.AskLevel(); ls.FullPower(); ls.Step(0.1); ls.AskLevel();
            Is("tells each press once, and not its own changes", heard.SequenceEqual(new[] { 0, 50 }));

            // Halo and alienhead
            Is("rear color packet", BitConverter.ToString(Elc.Color(new byte[] { 0, 3 }, 1, 2, 3), 0, 11) == "00-03-27-01-02-03-00-02-00-03-00" && Elc.Color(new byte[] { 0 }, 1, 2, 3).Length == 34);
            Is("rear brightness packet", BitConverter.ToString(Elc.Bright(new byte[] { 1 }).Single(), 0, 8) == "00-03-26-00-00-01-01-00");
            Is("tries the likely power button last, and only if it is another light", RearRole.ToTry(5, new int[5]).SequenceEqual(new byte[] { 0, 1, 3, 4 }) && RearRole.ToTry(5, new[] { 0, 5, 0, 0, 0 }).Last() == 2);
            var two = new Dictionary<byte, int> { { 0, 0x010203 }, { 3, 0x010203 } }; Func<int, string> pic = me => string.Join(" ", Elc.Picture(two, me).Select(x => BitConverter.ToString(x, 1, 11).Replace("-", "")));
            Is("rear picture, first way", pic(0) == "0321000400FF0000000000 0321000100FF0000000000 0327010203000200030000 0321000300FF0000000000");
            Is("rear picture, second way", pic(1) == "03210004FFFF0000000000 03210001FFFF0000000000 0323010002000300000000 03240007D000FA01020300 03210003FFFF0000000000");
            var rh = new FakeRear(); var rr = new RearShow(rh);
            Is("nothing is sent before the lights are known", !rr.Step(0.1) && rh.Calls == 0);
            rr.Play(new[] { 2, 3, 5, 4, 0 }, new RearLight { Mode = RearLight.Color_, Color = 0x00FF00 }, new RearLight { Mode = RearLight.Cycle }, true, 100, 100);
            Is("effects keep moving and the power button is left alone", rr.Step(0.1) && rh.At(0) == 0x00FF00 && rh.At(1) == 0x00FF00 && rh.At(3) > 0 && rh.At(2) == -1 && rh.At(4) == -1);
            rr.Play(new[] { 2, 3, 5, 4, 0 }, new RearLight { Mode = RearLight.Color_, Color = 0x00FF00 }, new RearLight(), true, 100, 100); int rc = rh.Calls;
            Is("a still color is not sent again", !rr.Step(0.1) && rh.Calls == rc);
            rr.Play(new[] { 2, 3, 5, 4, 0 }, new RearLight(), new RearLight(), true, 50, 100); rr.Keys(Layout.Keys.Select(k => k.X < 4 ? 0xFF0000 : k.X > 11 ? 0x0000FF : 0).ToArray()); rr.Step(0.2);
            Is("each side of the halo takes the keys next to it, at their brightness", rh.At(0) == 0x800000 && rh.At(1) == 0x000080 && rh.At(3) == 0);
            rr.Play(new[] { 2, 3, 5, 4, 0 }, new RearLight(), new RearLight(), false, 100, 100);
            Is("the switch turns everything off once", !rr.Step(0.1) && rh.At(0) == 0 && rh.At(1) == 0);
            rc = rh.Calls; rr.Reclaim(); rr.Step(0.1); Is("after sleep the rear is sent again", rh.Calls == rc + 1);

            // Top speed of the fans
            foreach (bool curveOn in new[] { true, false })
            {
                var fh = new FakeThermal { Profile = 0xA4 }; var fe = new FanEngine(fh, () => rival, marker); int[] best = null; bool testing = false, curves = false; int readings = 0;
                fe.Updated += x => { if (x.Best != null) best = x.Best; testing = x.Testing; curves = x.Curves; };
                if (curveOn) { fe.UseCurves(Line(), Line(), "gaming"); Ticks(fe, 3); }
                fe.StartTest(); Ticks(fe, 1); bool full = fh.Boost[0] == 100 && fh.Boost[1] == 100 && testing && curves == curveOn && File.Exists(marker);
                while (best == null && ++readings < 60) Ticks(fe, 1);
                Is("top speed: both fans at 100%, then the real numbers" + (curveOn ? " (from a curve)" : " (from a Dell mode)"), full && best != null && best[0] == 5200 && best[1] == 5200 && readings < 24);
                Ticks(fe, 40); Is("top speed: goes back to what there was", curveOn ? fe.CurvesOn && fh.Boost[0] == Curve.Eval(Line(), 62) : !fe.CurvesOn && fh.Profile == 0xA4 && fh.Boost[0] == 0 && !File.Exists(marker));
                fe.StartTest(); Ticks(fe, 2); fe.StopTest(); Ticks(fe, 40);
                Is("top speed: can be stopped", !testing && (curveOn ? fh.Boost[0] == Curve.Eval(Line(), 62) : fh.Profile == 0xA4 && fh.Boost[0] == 0));
                fe.StartTest(); Ticks(fe, 2); fe.UseBios(0xA3); Ticks(fe, 3); Is("top speed: picking a mode wins", !testing && fh.Profile == 0xA3 && fh.Boost[0] == 0);
                fe.StartTest(); Ticks(fe, 2); fh.Profile = 0xA1; Ticks(fe, 2); Is("top speed: a mode changed outside the app wins", !testing && !fe.CurvesOn && fh.Profile == 0xA1 && fh.Boost[0] == 0);
                fh.Profile = 0xA4; fe.StartTest(); Ticks(fe, 2); fe.Dispose(); Is("top speed: closing the app puts everything back", fh.Profile == 0xA4 && fh.Boost[0] == 0 && !File.Exists(marker));
            }
            var oh = new FakeThermal { BoostNeedsManual = true }; var oe = new FanEngine(oh, () => rival, null) { M15R7 = false }; oh.Temps[0] = 90; oe.UseCurves(Line(), Line()); Ticks(oe, 30);
            Is("another model without a known top speed: the curve is not judged", oe.CurvesOn); oe.TopRpm[0] = oe.TopRpm[1] = 5200; Ticks(oe, 30); Is("and with one, fans that ignore it are noticed", !oe.CurvesOn); oe.Dispose();

            // Models
            Func<string, string> det = x => { var m = Models.Detect(x); return m == Models.Unknown ? "?" : m.Id != "" ? m.Id : "new " + m.Name; };
            Is("finds the model", det("Alienware m15 R7") == "m15r7" && det("Alienware m15") == "m15r1" && det("Alienware m15 Ryzen Ed. R5") == "m15r5" && det("Alienware m17 R5 AMD") == "m17r5" && det("Alienware x15 R2") == "x15" && det("Alienware x17 R1") == "x17r1" && det("Alienware x17 R2") == "x17r2"
                && det("Alienware m18 R1 AMD") == "m18r1" && det("Alienware 16 Area-51 AA16250") == "16a51" && det("Alienware 16X Aurora") == "16xaurora" && det("Alienware Area-51m R2") == "51mr2" && det("Alienware Area-51m") == "51mr1");
            Is("a newer revision is not taken for an old one", det("Alienware m18 R3") == "new m18 R3" && Models.Detect("Alienware m18 R3").Rear == null && Models.Detect("Alienware m18 R3").Keyboard == 0 && Models.Detect("Alienware m18 R3").Find);
            Is("other computers are not Alienware laptops", det("Dell G5 5000") == "?" && det("G5 5090") == "?" && det("Dell Pro 16") == "?" && det("XPS 15") == "?" && det("Alienware 17 R4") == "?" && det("") == "?" && det("Alienware Aurora R12") == "?");
            Is("finds the Dell G laptops", det("Dell G15 5511") == "dellg15-5511" && det("Dell G15 Special Edition 5521") == "dellg15-5521" && det("Dell G5 SE 5505") == "dellg5-5505" && det("G5 5590") == "dellg5-5590" && det("G3 3590") == "dellg3-3590" && det("Dell G16 7630") == "dellg16-7630" && det("Dell G16 7620") == "dellg16" && det("G3 3500") == "dellg3" && Models.Detect("Dell G16 7620").Find && !Models.Detect("Dell G16 7620").Lights);
            Is("a Dell G keyboard in four zones", Models.Find("dellg15-5530").Rear.Skip(16).SequenceEqual(new[] { 6, 7, 8, 9 }) && Models.Find("dellg15-5530").Rear.Take(16).All(x => x == 0) && Models.Find("dellg5-5500").Rear.SequenceEqual(new[] { 6, 7, 8, 9 }.Concat(Enumerable.Repeat(1, 12))) && Models.Find("dellg15-5521").Rear.Length == 20 && Models.Find("dellg15-5511").KeyText == "Four zones" && !Models.Find("dellg15-5511").HasRear && Models.Find("dellg7-7500").RearText == "Light bar");
            Is("the selector offers only models with keyboard lights", Models.All.Count(m => m.Lights && !m.Dell) == 20 && Models.All.Count(m => m.Lights && m.Dell) == 15 && !new[] { "16xaurora", "16aurora", "x16", "x14", "m17", "m15r5" }.Any(x => Models.Find(x) != null && Models.Find(x).Lights));
            Is("only the m15 R7 counts as tested", Models.All.Single(m => m.Tested).Id == "m15r7" && Models.All.Select(m => m.Id).Distinct().Count() == Models.All.Length);
            Is("another model on a known laptop is only a preview", Models.Preview(Models.Find("m15r7"), Models.Find("16a51")) && !Models.Preview(Models.Find("m15r5"), Models.Find("m15r3")) && !Models.Preview(Models.Find("m15r7"), Models.Find("m15r7")));
            Is("short names of the parts", Models.ShortCpu("12th Gen Intel(R) Core(TM) i7-12700H") == "Core i7-12700H" && Models.ShortCpu("AMD Ryzen 9 6900HX with Radeon Graphics") == "Ryzen 9 6900HX" && Models.ShortCpu("Intel(R) Core(TM) Ultra 9 275HX") == "Core Ultra 9 275HX" && Models.ShortGpu("NVIDIA GeForce RTX 3070 Ti Laptop GPU") == "RTX 3070 Ti" && Models.ShortGpu("AMD Radeon RX 6850M XT") == "Radeon RX 6850M XT");
            foreach (var m in Models.All.Where(m => m.Keyboard != 0).GroupBy(m => m.Keyboard).Select(m => m.First()))
            {
                Layout.Use(Boards.Of(m.Keyboard), m.Keyboard); var all_ = Layout.Keys; bool apart = true;
                for (int i = 0; i < all_.Count; i++) for (int j = i + 1; j < all_.Count; j++) { Key a = all_[i], b = all_[j]; apart &= a.X + a.W <= b.X + 0.001 || b.X + b.W <= a.X + 0.001 || a.Y + a.H <= b.Y + 0.001 || b.Y + b.H <= a.Y + 0.001; }
                double area = all_.Sum(k => k.W * k.H); var lights = all_.SelectMany(k => k.Lights).ToList(); var scans = all_.Where(k => k.Scan != 0).Select(k => k.Scan).ToList();
                Is("keyboard of the " + m.Name + ": " + all_.Count + " keys, complete, each with its own lights", apart && Math.Abs(area - Layout.Width * 6) < 0.01 && lights.Distinct().Count() == lights.Count && lights.All(x => x < 140) && scans.Distinct().Count() == scans.Count);
                Is("and every preset fits it", Effects.All.All(p => p.Frame(1, p.Defaults(), new Reaction()).Length == all_.Count) && V5.Keys(new int[all_.Count]).Where(x => x[1] == 0x8C && x[2] == 2).Sum(x => Enumerable.Range(1, 15).Count(i => x[i * 4] != 0)) == lights.Count);
            }
            Layout.Use(Board.Compact, Boards.Area51); var fresh = V5Area51.Keys(Layout.Keys.Select(k => 0xFF0000).ToArray(), 100, true); Func<int, int, string> part = (i, count) => BitConverter.ToString(fresh[i], 0, count).Replace("-", "");
            Is("18 Area-51: the power button is left alone", Boards.Of(0x6ABC) == Board.NumPad && Models.Find("18a51").Rear.Length == 45 && !Models.Find("18a51").Rear.Contains(RearRole.Power)); Layout.Use(Board.NumPad, Boards.Area51Big); Is("and also on its keyboard", Layout.Keys.Single(k => k.Label == "Power").Lights.Length == 0 && Layout.Keys.Count == 102 && Layout.Keys.SelectMany(k => k.Lights).Count() == 102); Layout.Use(Board.Compact, Boards.Area51);
            Is("16 Area-51 sequence", part(0, 3) == "CC8C10" && part(6, 4) == "CC8C010E" && part(7, 2) == "CC93" && part(8, 6) == "CC8C05000101" && part(11, 18) == "CC8C0101010000010101" + "00FF0000FF000001" && part(fresh.Count - 3, 3) == "CC8C13" && part(fresh.Count - 2, 8) == "CC8B01FF00FF0000" && part(fresh.Count - 1, 5) == "CC83389CFE");
            Is("16 Area-51: only its own lights", Layout.Keys.SelectMany(k => k.Lights).All(x => fresh[8 + x / 60][4 + x % 60] == 1) && fresh.Skip(8).Take(3).Sum(x => x.Skip(4).Sum(v => v)) == Layout.Keys.Sum(k => k.Lights.Length));
            Layout.Use(Board.Compact, Boards.M15R7);
            var a51 = Models.Find("16a51").Rear; Is("16 Area-51: 41 lights, and the power button is number 27", a51.Length == 41 && a51[27] == RearRole.Power && a51.Count(x => x == RearRole.Power) == 1);
            var lots = Enumerable.Range(0, 30).ToDictionary(i => (byte)i, i => 0x112233); Is("many lights are split in packets", Elc.Picture(lots, 1).Count(x => x[2] == 0x23) == 2 && Elc.Bright(lots.Keys.ToArray()).Count() == 2);
            var zh = new FakeRear(); var zr = new RearShow(zh); zr.Play(new[] { 4, 5, 6, 7, 8 }, new RearLight { Mode = RearLight.Off }, new RearLight { Mode = RearLight.Off }, false, 100, 100); zr.Keys(Layout.Keys.Select(k => k.X < 4 ? 0xFF0000 : k.X < 8 ? 0x00FF00 : 0x0000FF).ToArray()); zr.Step(0.2);
            Is("four zones follow the keys next to them, also with the rear lights off", zh.At(0) == 0 && zh.At(1) == -1 && zh.At(2) >> 16 > 200 && (zh.At(3) >> 8 & 255) > 200 && (zh.At(4) & 255) > 200);

            var dh = new FakeRear(); var far = Models.Find("dellg15-5520").Rear; var dr = new RearShow(dh); dr.Play(far, new RearLight(), new RearLight(), true, 100, 100); dr.Keys(Layout.Keys.Select(k => 0xFF0000).ToArray()); dr.Step(0.2); bool still = dh.Now.Count == 0;
            dr.Reach = far.Length; dr.Step(0.2); Is("zones numbered after the count are reached, and only those", still && dh.Now.Keys.OrderBy(x => x).SequenceEqual(new byte[] { 16, 17, 18, 19 }));

            // Schedule
            Func<string, int> time = x => { int m; return Schedule.TryTime(x, out m) ? m : -1; };
            Is("reads times", time("22") == 1320 && time("22:30") == 1350 && time("10pm") == 1320 && time("10:30 p. m.") == 1350 && time("12 am") == 0 && time("12pm") == 720 && time("25") == -1 && time("13pm") == -1 && time("x") == -1 && Schedule.Show(1350) == "10:30 PM" && time(Schedule.Show(5)) == 5);
            var ns = new Schedule { On = true }; DateTime day = new DateTime(2026, 12, 28); Func<int, int, bool> cov = (hh, mm) => ns.Covers(day.AddHours(hh).AddMinutes(mm));
            Is("hours across midnight", !cov(21, 59) && cov(22, 0) && cov(23, 59) && cov(0, 0) && cov(5, 59) && !cov(6, 0));
            ns.From = 60; ns.To = 120; Is("hours in one day", cov(1, 0) && !cov(2, 0) && !cov(0, 59)); ns.To = 60; Is("equal times never run", !cov(1, 0));
            var st = Settings.Load(true); st.LightMode = "wave"; st.NightKeys.On = st.NightRear.On = true; st.NightKeys.Action = Schedule.Dim; st.RearZones = new[] { 1, 4 };
            Is("dims and turns off at night", Night.Keys(st, day.AddHours(23)) && Night.Rear(st, day.AddHours(23)) && st.Brightness == 20 && !st.RearOn && !Night.Keys(st, day.AddHours(23.5)));
            st.LightMode = "fire"; Is("back after sleeping past the end", Night.Keys(st, day.AddHours(34)) && Night.Rear(st, day.AddHours(34)) && st.Brightness == 100 && st.LightMode == "wave" && st.RearOn);

            // Battery savings
            var pw = new FakePower(); Guid plan = pw.Plan; int saves = 0; bool savedFirst = true;
            var sv = new BatterySaver(pw, null, s => { saves++; if (saves == 1) savedFirst = pw.Hz == 240 && s.Hz == 240; });
            var all = new BatteryOptions { Hz60 = true, Saver = true, Limit = true }; var none = new BatteryOptions { Hz60 = true, Saver = true };
            sv.Sync(none, false);
            Is("battery: nothing changes while plugged in", saves == 0 && pw.Hz == 240 && pw.Plan == plan && pw.Dc.Count == 0);
            sv.Sync(all, true);
            Is("battery: applies everything", pw.Hz == 60 && pw.Plan == BatterySaver.Balanced && pw.ReadDc(BatterySaver.Balanced, BatterySaver.CpuGroup, BatterySaver.TurboMode) == 0 && pw.ReadAc(BatterySaver.Balanced, BatterySaver.CpuGroup, BatterySaver.Caps[2]) == 1800 && pw.Gpu == 900 && pw.ReadDc(BatterySaver.Balanced, BatterySaver.SaverGroup, BatterySaver.SaverLevel) == 100);
            Is("battery: saves the old value before changing it", savedFirst);
            int was = saves; sv.Sync(all, true); Is("battery: a repeated event does nothing", saves == was);
            string file = Path.Combine(Path.GetTempPath(), "m15-battery-" + Guid.NewGuid() + ".json");
            Settings.Write(file, sv.State); var crashed = new BatterySaver(pw, Settings.Read<BatteryState>(file), null); File.Delete(file);
            crashed.Sync(none, false);
            Is("battery: restores after a crash", pw.Gpu == 0 && pw.ReadAc(BatterySaver.Balanced, BatterySaver.CpuGroup, BatterySaver.Caps[2]) == 0 && pw.Hz == 240 && pw.Plan == plan && pw.ReadDc(BatterySaver.Balanced, BatterySaver.CpuGroup, BatterySaver.TurboMode) == 3 && pw.ReadDc(BatterySaver.Balanced, BatterySaver.SaverGroup, BatterySaver.SaverLevel) == 20);
            var hand = new BatterySaver(pw, null, null); hand.Sync(all, true);
            pw.Hz = 120; pw.Plan = Guid.Empty; hand.Sync(none, false);
            Is("battery: respects changes made by hand", pw.Hz == 120 && pw.Plan == Guid.Empty);
            pw.Hz = 240; pw.Plan = plan; var lid = new BatterySaver(pw, null, null); lid.Sync(all, true);
            pw.Hz = 0; lid.Sync(none, false); pw.Hz = 60; lid.Sync(none, false);
            Is("battery: waits for the screen if the lid is closed", pw.Hz == 240);
            lid.Sync(all, true); pw.Hz = 240; lid.Sync(all, true, true); Is("battery: 60 Hz again after sleep", pw.Hz == 60);
            lid.Sync(new BatteryOptions { Hz60 = true, Limit = true, CpuMhz = 1200 }, true);
            Is("battery: limits follow the plan", pw.ReadDc(plan, BatterySaver.CpuGroup, BatterySaver.Caps[1]) == 1200 && pw.Plan == plan && pw.ReadDc(plan, BatterySaver.CpuGroup, BatterySaver.TurboMode) == 0 && pw.ReadDc(BatterySaver.Balanced, BatterySaver.CpuGroup, BatterySaver.TurboMode) == 3);
            lid.Close(); lid.Sync(all, true); Is("battery: closing restores and stays restored", pw.Hz == 240 && pw.ReadDc(plan, BatterySaver.CpuGroup, BatterySaver.TurboMode) == 3);
            // Processor boost, health and profiles
            pw = new FakePower(); plan = pw.Plan; Func<int, bool, int> cap = (i, dc) => dc ? pw.ReadDc(plan, BatterySaver.CpuGroup, BatterySaver.Caps[i]) : pw.ReadAc(plan, BatterySaver.CpuGroup, BatterySaver.Caps[i]); var usual = new[] { 0, 1, 2 }.SelectMany(i => new[] { cap(i, false), cap(i, true) }).ToArray(); Func<bool> asWas = () => new[] { 0, 1, 2 }.SelectMany(i => new[] { cap(i, false), cap(i, true) }).SequenceEqual(usual);
            var bs = new BatterySaver(pw, null, null); bs.Sync(new BatteryOptions { Boost = BoostMode.Cooler }, false); Is("boost: Cooler caps the clock and leaves turbo", cap(1, false) == 3000 && cap(2, true) == 3000 && cap(0, true) == usual[1]);
            bs.Sync(new BatteryOptions { Boost = BoostMode.Off }, false); Is("boost: Off leaves the clock", cap(0, false) == 0 && cap(0, true) == 0 && cap(2, false) == usual[4] && cap(2, true) == usual[5]);
            string bf = Path.GetTempFileName(); Settings.Write(bf, bs.State); bs = new BatterySaver(pw, Settings.Read<BatteryState>(bf), null); File.Delete(bf); bs.Sync(new BatteryOptions(), false); Is("boost: Full after a crash puts everything back", asWas());
            bs.Sync(new BatteryOptions { Boost = BoostMode.Cooler, Limit = true, CpuMhz = 1200 }, false); Is("boost: Low Power is stronger", cap(0, false) == 0 && cap(2, false) == 1200); bs.Close(); Is("boost: closing restores", asWas());
            var before3 = new BatteryState { CapPlan = plan.ToString(), CapWas = usual, CapCpu = 1800 }; for (int i = 0; i < 3; i++) { pw.WriteAc(plan, BatterySaver.CpuGroup, BatterySaver.Caps[i], i == 0 ? 0 : 1800); pw.WriteDc(plan, BatterySaver.CpuGroup, BatterySaver.Caps[i], i == 0 ? 0 : 1800); }
            new BatterySaver(pw, before3, null).Sync(new BatteryOptions(), false); Is("boost: undoes the limits left by an older version", asWas());
            var cell = new BatteryHealth(); BatteryHealth.Parse(cell, "<?xml version=\"1.0\"?><BatteryReport xmlns=\"http://schemas.microsoft.com/battery/2012\"><Batteries><Battery><Id>DELL</Id><DesignCapacity>86000</DesignCapacity><FullChargeCapacity>47300</FullChargeCapacity><CycleCount>512</CycleCount></Battery></Batteries></BatteryReport>");
            bool warn; Is("health: reads Windows' report", cell.Percent == 55 && cell.Cycles == 512 && cell.Holds == "47.3 Wh of 86 Wh" && cell.Advice(80, out warn).StartsWith("It is worn out") && warn);
            cell = new BatteryHealth { Design = 100, Full = 90, Known = true, PluggedIn = true }; Is("health: plugged in and not charging is a warning", cell.Advice(5, out warn).Contains("not charging") && warn); Is("health: but not when it is almost full", cell.Advice(95, out warn).Contains("good shape") && !warn);
            cell.Watts = -9000; Is("health: draining with the charger", cell.Advice(33, out warn).Contains("still draining") && warn && cell.Flow == "Using 9.0 W"); Is("health: says so when it does not know", new BatteryHealth().Percent == -1 && new BatteryHealth().Flow == "–" && !new BatteryHealth().Advice(5, out warn).Contains("charger"));
            var a1 = new AppProfile { Exe = "blender", Fan = "max" }; var a2 = new AppProfile { Exe = "game", Boost = "off", Front = true }; var a3 = new AppProfile { Exe = "chrome" }; foreach (var x in new[] { a1, a2, a3 }) x.Clean(); var list = new List<AppProfile> { a3, a2, a1 }; var run = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Blender", "Game", "chrome" };
            Is("profiles: an empty one never wins, and In Front needs its window", AppProfile.Pick(list, run, "chrome", false, null) == a1 && AppProfile.Pick(list, run, "GAME", false, null) == a2 && AppProfile.Pick(list, run, "x", true, a2) == a2 && AppProfile.Pick(list, run, "x", false, a2) == a1 && AppProfile.Pick(list, new HashSet<string>(), "", false, a1) == null);
            var older = Path.GetTempFileName(); File.WriteAllText(older, "{\"Brightness\":70,\"FanMode\":\"silent\"}"); var os = Settings.Read<Settings>(older); File.Delete(older); Is("profiles: older settings start without any", os.Boost == BoostMode.Full && os.ProfilesOn && os.Profiles.Count == 0 && os.Brightness == 70);
            var old1 = new System.Runtime.Serialization.Json.DataContractJsonSerializer(typeof(Settings)).ReadObject(new MemoryStream(System.Text.Encoding.UTF8.GetBytes("{\"FanMode\":\"bios:A4\",\"Brightness\":70}"))) as Settings;
            Is("battery: older settings get the default switches", old1.Hz60 && old1.Saver && old1.DimKeys && old1.LowAuto && !old1.LowNow && old1.CpuMax == 1800 && old1.GpuMax == 900 && old1.Brightness == 70 && old1.FanMode == "bios:A4");
            New4();
        }

        /// <summary>What came with 0.4: charge limit, watts, live lights, shortcuts, ready profiles, disk, activity and backups.</summary>
        /// <summary>Changing the ready profiles, and settings from 0.4.0, which still had Rendering.</summary>
        static void NewReady()
        {
            Func<string, Settings> load = json => { string f = Path.GetTempFileName(); File.WriteAllText(f, json); var r = Settings.Fix(Settings.Read<Settings>(f), true); File.Delete(f); return r; }; Func<Settings, string, string> keys = (x, id) => { var k = x.Shortcuts.FirstOrDefault(y => y.Action == Shortcut.Profile + id); return k == null ? null : k.Keys; };
            string all = "{\"Action\":\"profile:turbo\",\"Keys\":\"0:128\"},{\"Action\":\"profile:games\",\"Keys\":\"hid:02-51-00\"},{\"Action\":\"profile:render\",\"Keys\":\"hid:02-52-00\"},{\"Action\":\"profile:battery\",\"Keys\":\"";
            var a = load("{\"Using\":\"render\",\"Shortcuts\":[" + all + "\"}],\"Profiles\":[{\"Exe\":\"blender\",\"Use\":\"render\"}]}"); Is("0.4.0: Long Battery takes the key of Rendering", keys(a, "battery") == "hid:02-52-00" && keys(a, "render") == null && keys(a, "turbo") == "0:128" && a.Using == "");
            Is("0.4.0: a program with Rendering keeps what it did", a.Profiles[0].Use == "" && a.Profiles[0].Fan == "max" && a.Profiles[0].Boost == BoostMode.Cooler && a.Profiles[0].Watts == 65);
            var b = load("{\"Shortcuts\":[" + all + "3:112\"}]}"); Is("0.4.0: a key picked for Long Battery stays", keys(b, "battery") == "3:112" && b.Shortcuts.Count(x => x.Action.StartsWith(Shortcut.Profile)) == 6);
            Is("a new start has Fn+F1 to F6", string.Join(" ", load("{}").Shortcuts.Take(6).Select(x => Shortcut.Show(x.Keys).Replace(" ", ""))) == "Fn+F1 Fn+F2 Fn+F3 Fn+F4 Fn+F5 Fn+F6");
            // 0.4.2 did not know the rear lights of a profile
            { var o = load("{\"Using\":\"\",\"Edited\":[{\"Id\":\"turbo\",\"Name\":\"Turbo\",\"Fan\":\"max\",\"Boost\":\"full\",\"Watts\":35,\"Live\":\"\",\"Light\":\"\"},{\"Id\":\"games\",\"Name\":\"Render\",\"Fan\":\"gaming\",\"Boost\":\"cooler\",\"Watts\":35,\"Live\":\"\",\"Light\":\"\"},{\"Id\":\"night\",\"Name\":\"Quiet Night\",\"Fan\":\"silent\",\"Boost\":\"off\",\"Watts\":15,\"Live\":\"none\",\"Light\":\"off\"}],\"Mine\":{\"Id\":\"mine\",\"Name\":\"Custom\",\"Fan\":\"daily\",\"Boost\":\"custom\",\"Watts\":35,\"Live\":\"\",\"Light\":\"wave\"}}");
              Is("0.4.2: every edit is still there", o.Edited.Count == 3 && Ready.Find(o, "games").Name == "Render" && Ready.Find(o, "games").Watts == 35 && Ready.Find(o, "turbo").Watts == 35 && Ready.Find(o, "turbo").Halo == "" && Ready.Find(o, "night").Watts == 15 && o.Mine.Name == "Custom" && o.Mine.Watts == 35 && o.Mine.Light == "wave" && o.Mine.Halo == "" && o.Mine.Head == ""); Is("0.4.2: and an edited night gets the dark rear of the new one", Ready.Find(o, "night").Halo == "off" && Ready.Find(o, "night").Head == "off"); }
            foreach (string w in new[] { "match", "off", "heat", "cycle:70", "color:FF2010", "breathing:00E5FF:30" }) Is("rear word: " + w, RearLight.Read(w).Word == w); Is("rear word: junk is nothing", RearLight.Read("junk") == null && RearLight.Read("") == null && RearLight.Read(null) == null && RearLight.Read("color:zz").Word == "color:00E5FF" && RearLight.Read("cycle:999").Speed == 100);
            { var o = load("{}"); var first = Ready.Add(o, "New", o.Mine); first.Halo = "color:FF0000"; for (int i = 0; i < 9; i++) Ready.Add(o, "New", first); Is("own: up to " + Ready.Most + ", each with its name, its keys and its values", o.Made.Count == Ready.Most && o.Made.Select(x => x.Name).Distinct().Count() == Ready.Most && o.Made[2].Halo == "color:FF0000" && o.Shortcuts.Count(x => x.Action.StartsWith("profile:own") && x.Keys == "") == Ready.Most); o.Shortcuts.First(x => x.Action == "profile:own1").Keys = "3:117"; o.Using = "own1"; var back = Settings.Fix(o, true); Is("own: they survive a restart", back.Made.Count == Ready.Most && back.Using == "own1" && back.Shortcuts.First(x => x.Action == "profile:own1").Keys == "3:117"); Ready.Delete(o, "own1"); Is("own: Delete", o.Made.Count == Ready.Most - 1 && o.Using == "" && Ready.Find(o, "own1") == null && !o.Shortcuts.Any(x => x.Action == "profile:own1")); }
            var s = load("{}"); var g = Ready.Open(s, "games"); g.Watts = 35; Is("edit: nothing counts before Store", Ready.Find(s, "games").Watts == 55 && Ready.All[1].Watts == 55); Ready.Store(s, g); g.Name = "Shooters"; Ready.Store(s, g);
            Is("edit: name and values count, once, and the original is whole", s.Edited.Count == 1 && Ready.Find(s, "games").Watts == 35 && Ready.Find(s, "games").Name == "Shooters" && Shortcut.Name("profile:games", s) == "Shooters" && Ready.All[1].Name == "Games" && Ready.Changed(g)); Is("edit: it says what it does now", Ready.Describe(Ready.Find(s, "games"), f => "Gaming", l => l) == "Gaming fans, full speed, 35 W");
            Ready.Reset(s, "games"); Is("edit: Reset", s.Edited.Count == 0 && Ready.Find(s, "games") == Ready.All[1]); s.Mine.Name = "X"; s.Mine.Watts = 20; Ready.Reset(s, Ready.Mine); Is("edit: Reset of My Profile", s.Mine.Name == "My Profile" && s.Mine.Watts == 45 && !Ready.Changed(s.Mine));
            var j = load("{\"Edited\":[{\"Id\":\"night\",\"Name\":\"\",\"Watts\":9999,\"Fan\":\"silent\",\"Boost\":\"junk\"},{\"Id\":\"nobody\"},null,{\"Id\":\"turbo\",\"Name\":\"Turbo\",\"Fan\":\"max\",\"Boost\":\"full\",\"Watts\":-1}]}"); Is("edit: damaged changes are repaired, and equal ones dropped", j.Edited.Count == 1 && j.Edited[0].Name == "Quiet Night" && j.Edited[0].Watts == 150 && j.Edited[0].Boost == "");
        }

        static void NewFrames()
        {
            var c = new FrameCount(); long s = 10000000, t0 = 100 * s; for (int i = 0; i < 240; i++) { c.Add(false, 7, 0x1000, t0 + i * s / 120); c.Add(true, 7, 0, t0 + i * s / 120 + 100); } for (int i = 0; i < 60; i++) c.Add(false, 7, 0x2000, t0 + i * s / 30); for (int i = 0; i < 180; i++) c.Add(true, 8, 0, t0 + i * s / 90);
            Is("fps: the fastest surface, each frame once", c.Of(7, t0 + s * 3 / 2) == 120); Is("fps: Vulkan and OpenGL by the core", c.Of(8, t0 + s * 3 / 2) == 90); Is("fps: nothing from a program that draws nothing", c.Of(9, t0 + s) == -1 && c.Of(7, t0 + 20 * s) == -1); c.Clean(t0 + 20 * s); Is("fps: forgotten later", c.Of(7, t0 + s * 3 / 2) == -1);
            var o = new MiniOptions { X = 5, Y = 5, Placed = true }; o.Fix(); var p = new MiniOptions(); p.Fix(); var q = new MiniOptions { Spot = "junk" }; q.Fix(); Is("mini monitor: a place from before is kept, and a new one starts at the top right", o.Spot == MiniOptions.Free && p.Spot == "tr" && q.Spot == "tr"); Is("mini monitor: FPS", MiniView.Value("fps", new MiniData { Fps = 1240 }) == "1,240" && MiniView.Value("fps", new MiniData()) == "–");
        }

        static void New4()
        {
            // Charge limit
            Func<int, int, int, byte[]> token = (id, where, value) => BitConverter.GetBytes((ushort)id).Concat(BitConverter.GetBytes((ushort)where)).Concat(BitConverter.GetBytes((ushort)value)).ToArray();
            Func<int, byte[], string, byte[]> table = (type, body, text) => new[] { (byte)type, (byte)(body.Length + 4), (byte)0, (byte)0 }.Concat(body).Concat(System.Text.Encoding.ASCII.GetBytes(text + "\0")).Concat(new byte[] { 0 }).ToArray();
            var da = new byte[7].Concat(token(0x343, 5, 1)).Concat(token(0x349, 9, 0)).Concat(token(0xFFFF, 0, 0)).ToArray(); var raw = new byte[8].Concat(table(1, new byte[20], "Alienware\0m15 R7")).Concat(table(0xDA, da, "")).Concat(table(0xDA, new byte[7].Concat(token(0x34A, 10, 7)).ToArray(), "")).Concat(table(127, new byte[0], "")).ToArray();
            var ts = SmbiosCharge.Parse(raw); Is("charge: finds Dell's settings in the BIOS table", ts.Count == 3 && ts[0x343].Where == 5 && ts[0x343].Value == 1 && ts[0x34A].Where == 10 && ts[0x34A].Value == 7); Is("charge: a cut table is no problem", SmbiosCharge.Parse(raw.Take(60).ToArray()).Count == 0 && SmbiosCharge.Parse(new byte[3]).Count == 0);
            foreach (var from in new[] { new[] { 50, 55 }, new[] { 50, 70 }, new[] { 95, 100 }, new[] { 70, 90 } }) foreach (int stop in new[] { 55, 60, 80, 100 })
            {
                var fc = new FakeCharge { Now = new ChargeSetting { Mode = ChargeSetting.Standard, Start = from[0], Stop = from[1] } }; var want = ChargeSetting.Limit(stop); Charging.Set(fc, want); var got = fc.Read();
                Is("charge: " + from[0] + "-" + from[1] + " to " + stop + "%, " + string.Join(", ", fc.Steps), got.Mode == ChargeSetting.Custom && got.Stop == stop && got.Start == Math.Max(50, stop - 10));
            }
            string said = null; try { Charging.Set(new FakeCharge { Drops = true }, ChargeSetting.Limit(80)); } catch (HardwareException e) { said = e.Message; } Is("charge: notices a BIOS that forgets the change", said != null && said.Contains("did not keep"));

            // Watts
            Func<double, int, int, double> hold = (demand, limit, start) => { var h = new WattHold(4700) { Watts = limit }; int c = start; double w = 0; for (int i = 0; i < 40; i++) { w = FakeMeter.At(demand, c); c = h.Next(w); } return w; };
            foreach (int limit in new[] { 20, 45, 65 }) { double w = hold(110, limit, 0); Is("watts: a load of 110 W settles under " + limit + " W: " + w.ToString("0.0"), w <= limit * 1.05 && w >= limit * 0.8); }
            var wh = new WattHold(4700) { Watts = 45 }; for (int i = 0; i < 10; i++) wh.Next(20 + i % 2); Is("watts: no limit while the CPU uses less", wh.Clock == 0);
            wh = new WattHold(4700) { Watts = 45 }; int first = wh.Next(115), third = 0; for (int i = 0; i < 3; i++) third = wh.Next(FakeMeter.At(115, wh.Clock)); Is("watts: close after four readings (" + first + ", " + third + ")", first < 3000 || FakeMeter.At(115, third) < 45 * 1.1);
            wh = new WattHold(4700) { Watts = 45 }; int once = wh.Next(100); Is("watts: an old reading counts once", wh.Next(100) == once && wh.Next(100) == once && wh.Next(100) == once && wh.Next(100) < once);
            for (int i = 0; i < 60; i++) wh.Next(15 + i % 3); Is("watts: full speed again when the load ends", wh.Clock == 0);
            wh = new WattHold(4700) { Watts = 45 }; for (int i = 0; i < 4; i++) wh.Next(-1); Is("watts: without readings it uses a fixed clock (" + wh.Clock + ")", wh.Blind && wh.Clock > 2800 && wh.Clock < 3600 && WattHold.Guess(200) == 4700 && WattHold.Guess(15) >= 1000); wh.Next(30); Is("watts: and measures again when they come back", !wh.Blind);
            wh = new WattHold(4700) { Watts = 10 }; for (int i = 0; i < 80; i++) wh.Next(100 + i % 2); Is("watts: never below 1 GHz", wh.Clock == 1000);

            var pw = new FakePower(); var plan = pw.Plan; Func<int, bool, int> cap = (i, dc) => dc ? pw.ReadDc(plan, BatterySaver.CpuGroup, BatterySaver.Caps[i]) : pw.ReadAc(plan, BatterySaver.CpuGroup, BatterySaver.Caps[i]); Func<string> all_ = () => string.Join(",", new[] { 0, 1, 2 }.SelectMany(i => new[] { cap(i, false), cap(i, true) })); string usual = all_();
            var bs = new BatterySaver(pw, null, null); Is("limits: nothing moves before it is on", !bs.Tune(3000) && all_() == usual); bs.Sync(new BatteryOptions { Hold = true }, false); Is("limits: it starts at full speed", cap(2, false) == 3000 && cap(1, false) == 2200);
            bs.Tune(2400); Is("limits: the clocks follow, with the efficient cores lower", cap(2, false) == 2400 && cap(2, true) == 2400 && cap(1, false) == 1800 && cap(0, false) == int.Parse(usual.Split(',')[0])); bs.Tune(0); Is("limits: 0 = no limit", cap(2, false) == 0 && cap(1, true) == 0);
            bs.Sync(new BatteryOptions { Hold = true, Boost = BoostMode.Custom, BoostP = 3500, BoostE = 2000 }, false); Is("limits: with a top speed of its own", cap(2, false) == 3500 && cap(1, false) == 2000); bs.Tune(4000); Is("limits: the lower one counts", cap(2, false) == 3500 && cap(1, false) == 2000); bs.Tune(2000); Is("limits: in both directions", cap(2, false) == 2000 && cap(1, false) == 1500);
            string bf = Path.GetTempFileName(); Settings.Write(bf, bs.State); bs = new BatterySaver(pw, Settings.Read<BatteryState>(bf), null); File.Delete(bf); bs.Sync(new BatteryOptions(), false); Is("limits: after a crash everything goes back", all_() == usual);
            bs.Sync(new BatteryOptions { Hold = true, Limit = true, CpuMhz = 1800 }, false); bs.Tune(3000); Is("limits: Low Power is stronger", cap(2, false) == 1800 && cap(0, false) == 0); bs.Tune(1200); Is("limits: unless the watts ask for less", cap(2, false) == 1200);
            var other = Guid.NewGuid(); pw.Plan = other; Is("limits: a plan picked meanwhile is not touched", !bs.Tune(2000) && pw.Plan == other); pw.Plan = plan; bs.Close(); Is("limits: closing restores", all_() == usual && !bs.Tune(2000));
            Is("boost: a speed in its name", BoostMode.Mhz("mhz:3500") == 3500 && BoostMode.Mhz("mhz:99") == 0 && BoostMode.Mhz("mhz:x") == 0 && BoostMode.Valid("mhz:2500") && !BoostMode.Valid("x") && BoostMode.Name("mhz:3500") == "Up to 3.5 GHz");

            // Readings on the keys
            var dark = new int[Layout.Keys.Count]; Func<int, int[], int> lit = (y, f) => Enumerable.Range(0, f.Length).Count(i => Layout.Keys[i].Y == y && f[i] != 0 && f[i] != 0x050506); Func<int, int> row = y => Layout.Keys.Count(k => k.Y == y);
            var hot = LiveInfo.Over(dark, 1, 95, true, 100); Is("lights: 95 degrees and a full battery fill their rows, and only them", lit(1, hot) == row(1) && lit(0, hot) == row(0) && Enumerable.Range(2, 4).All(y => lit(y, hot) == 0) && dark.All(v => v == 0));
            var half = LiveInfo.Over(dark, 1, 67, true, 50); Is("lights: half of each at the middle", Math.Abs(lit(1, half) * 2 - row(1)) <= 3 && Math.Abs(lit(0, half) * 2 - row(0)) <= 3); var whole = LiveInfo.Over(dark, 2, 95, true, 10); Is("lights: the whole keyboard takes the color, and the battery keeps its row", lit(3, whole) == row(3) && lit(0, whole) <= 3);
            Is("lights: nothing without readings", ReferenceEquals(LiveInfo.Over(dark, 1, -1, true, -1), dark) && ReferenceEquals(LiveInfo.Over(dark, 0, 90, false, 90), dark)); Is("lights: cold is blue and hot is red", (LiveInfo.HeatColor(30) & 255) == 255 && LiveInfo.HeatColor(120) >> 16 == 255 && LiveInfo.ChargeColor(15) >> 16 == 255);

            // Shortcuts
            var keys = Shortcut.Fix(null); Is("shortcuts: Fn+F1 is Turbo, and F2 to F6 are profiles", keys.Count == 11 && Shortcut.Show(keys[0].Keys) == "Fn + F1" && keys[0].Action == "profile:turbo" && string.Join(" ", keys.Take(6).Select(k => Shortcut.Show(k.Keys))) == "Fn + F1 Fn + F2 Fn + F3 Fn + F4 Fn + F5 Fn + F6" && keys[5].Action == "profile:mine");
            Is("shortcuts: every one that comes set is allowed and used once", keys.All(k => Shortcut.Good(k.Keys)) && keys.Where(k => k.Keys != "").GroupBy(k => k.Keys).All(g => g.Count() == 1)); Is("shortcuts: names", Shortcut.Show("3:119") == "Ctrl + Alt + F8" && Shortcut.Show("") == "None" && Shortcut.Show("2:49") == "Ctrl + 1");
            Is("shortcuts: a plain letter or Shift alone is refused", !Shortcut.Good("0:65") && !Shortcut.Good("4:65") && !Shortcut.Good("0:112") && Shortcut.Good("6:65") && !Shortcut.Good("2:67") && !Shortcut.Good("3:81") && !Shortcut.Good("1:115") && !Shortcut.Good("1:9") && Shortcut.Good("7:81") && Shortcut.Good("2:112") && Shortcut.Good("0:128") && Shortcut.Good("raw:255:18:2") && !Shortcut.Good("rubbish") && !Shortcut.Good("99:65"));
            var mixed = Shortcut.Fix(new List<Shortcut> { null, new Shortcut { Action = "mini", Keys = "0:128" }, new Shortcut { Action = "fan", Keys = "" }, new Shortcut { Action = "gone", Keys = "2:66" }, new Shortcut { Action = "low", Keys = "0:65" } }); Is("shortcuts: saved ones stay, a new one never takes their keys, and bad ones go", mixed.Count == 11 && mixed.Single(k => k.Action == "mini").Keys == "0:128" && mixed[0].Keys == "" && mixed.Single(k => k.Action == "fan").Keys == "" && mixed.Single(k => k.Action == "low").Keys == "");
            var gotten = new List<string>(); using (var hk = new HotKeys(gotten.Add)) { hk.Set(keys); Is("shortcuts: the laptop keys work, once per press", hk.Listens && hk.Raw("hid:02-51-00") && hk.Raw("hid:02-51-00") && !hk.Raw("hid:02-99-00") && gotten.SequenceEqual(new[] { "profile:games" })); }

            // Ready profiles
            var set = Settings.Fix(new Settings(), true); var order = new List<string>(); for (int i = 0; i < 8; i++) { set.Using = Ready.Next(set); order.Add(set.Using); } Is("profiles: Next goes through all and back to automatic", string.Join(" ", order) == "turbo games battery browse night mine  turbo");
            NewReady(); NewFrames();
            foreach (var p in Ready.All) Is("profiles: " + p.Name + " is made of things that exist", (Presets.Fans.Any(f => f.Id == p.Fan)) && BoostMode.Valid(p.Boost) && Ready.Watts.Concat(new[] { new[] { p.Watts.ToString() } }).Any(w => w[0] == p.Watts.ToString()) && Ready.Live.Any(l => l[0] == p.Live) && !p.Empty);
            var linked = new AppProfile { Exe = "blender", Use = "battery" }; linked.Clean(); var gone_ = new AppProfile { Exe = "x", Use = "nothing" }; gone_.Clean(); Is("profiles: a program can point to one of them", Ready.Does(set, linked).Id == "battery" && !linked.Empty && Ready.Does(set, gone_) == gone_ && Ready.Does(set, null) == null);
            Is("profiles: My Profile says what it does", Ready.Describe(set.Mine, f => "Daily", l => l) == "Daily fans, 3.5 GHz, 45 W, live keys"); set.Mine.Watts = 7000; set.Mine.Boost = "junk"; set.Mine.Fan = "junk"; Settings.Fix(set, true); Is("profiles: damaged values are repaired (" + set.Mine.Watts + ", " + set.Mine.Boost + ", " + set.Mine.Fan + ")", set.Mine.Watts <= 200 && (set.Mine.Boost == "" || BoostMode.Valid(set.Mine.Boost)));

            // Disk
            string dir = Path.Combine(Path.GetTempPath(), "rig-" + Guid.NewGuid().ToString("N")), outside = dir + "-out"; Directory.CreateDirectory(dir); Directory.CreateDirectory(outside);
            try
            {
                var now = DateTime.Now; Action<string, int> put = (name, days) => { string f = Path.Combine(dir, name); Directory.CreateDirectory(Path.GetDirectoryName(f)); File.WriteAllBytes(f, new byte[1000]); File.SetCreationTime(f, now.AddDays(-days)); File.SetLastWriteTime(f, now.AddDays(-days)); };
                foreach (string f in new[] { "a.tmp", "in\\b.log", "scene.blend", "scene.blend1", "quit.blend", "blender_a01\\cache.bin", "report.docx", "clip.mp4", "render0001.png", "Autosave\\x.dat", "notes.txt" }) put(f, 30); put("new.tmp", 1);
                Func<JunkKind> kind = () => new JunkKind { Id = "temp", Temp = true, Days = 7, Roots = new[] { dir } }; var k = kind(); Cleaner.Find(k, now, () => false); var names = k.Found.Select(f => Path.GetFileName(f.File_)).OrderBy(n => n).ToList(); Is("disk: only old files that are nobody's work: " + string.Join(", ", names), names.SequenceEqual(new[] { "a.tmp", "b.log" }));
                File.WriteAllBytes(Path.Combine(outside, "mine.tmp"), new byte[10]); k.Found.Add(new Junk { File_ = Path.Combine(outside, "mine.tmp"), Size = 10 }); k.Found.Add(new Junk { File_ = Path.Combine(dir, "..", Path.GetFileName(outside), "mine.tmp"), Size = 10 }); k.Found.Add(new Junk { File_ = Path.Combine(dir, "scene.blend"), Size = 10 }); k.Found.Add(new Junk { File_ = Path.Combine(dir, "new.tmp"), Size = 10 });
                using (File.Open(Path.Combine(dir, "a.tmp"), FileMode.Open, FileAccess.Read, FileShare.None)) { var r1 = Cleaner.Delete(k, now, () => false); Is("disk: files in use, new, of work or elsewhere stay (" + r1.Files + ", " + r1.Left + ")", r1.Files == 1 && r1.Left == 5 && File.Exists(Path.Combine(outside, "mine.tmp")) && File.Exists(Path.Combine(dir, "scene.blend")) && File.Exists(Path.Combine(dir, "new.tmp"))); }
                k = kind(); Cleaner.Find(k, now, () => false); var r2 = Cleaner.Delete(k, now, () => false); Is("disk: then it is freed", r2.Freed == 1000 && r2.Left == 0 && !File.Exists(Path.Combine(dir, "a.tmp"))); k = kind(); k.Roots = new[] { dir + "-none" }; Cleaner.Find(k, now, () => false); Is("disk: a missing folder is empty", k.Found.Count == 0);
                put("thumbcache_96.db", 0); put("thumbs.db", 0); k = new JunkKind { Id = "thumbs", Roots = new[] { dir }, Names = new[] { "thumbcache_*.db" } }; Cleaner.Find(k, now, () => false); Is("disk: only the names in the list", k.Found.Count == 1);
                File.WriteAllBytes(Path.Combine(dir, "big.bin"), new byte[3 << 20]); Directory.CreateDirectory(Path.Combine(dir, "sub")); File.WriteAllBytes(Path.Combine(dir, "sub", "two.bin"), new byte[2 << 20]); var tree = Folder.Scan(dir, () => false, n => { }); Is("disk: adds up folders", tree.Size > 5 << 20 && tree.In.Count == 1 && tree.In[0].Name == "sub" && tree.In[0].Size == 2 << 20 && tree.In[0].Up == tree);
                Is("disk: what counts as work", Cleaner.IsWork("C:\\T\\x.BLEND2") && Cleaner.IsWork("C:\\T\\a.psd") && !Cleaner.IsWork("C:\\T\\setup.msi") && Cleaner.Kinds().Where(x => x.On).All(x => x.Days > 0));

                // What other programs can change
                foreach (string bad in new[] { new string('[', 200000), "{\"Lights\":" + new string('[', 5000), "{\"CpuMax\":\"x\"}", "{\"CpuMax\":99999999999999}", "{\"FanMode\":\"" + new string('a', 5 << 20) + "\"}" }) { File.WriteAllText(Path.Combine(dir, "s.json"), bad); Is("settings: a broken or huge file is ignored (" + bad.Length + ")", Settings.Read<Settings>(Path.Combine(dir, "s.json")) == null); }
                var odd = new BatteryState { Hz = -4, SaverAt = 900, Plan = "x", CapPlan = "nonsense", CapGpu = 1 << 30 }.Fix(); Is("battery file: nonsense never reaches Windows", odd.Hz == 0 && odd.SaverAt == -1 && odd.Plan == null && odd.CapPlan == null && odd.CapGpu == 0);
                odd = new BatteryState { CapPlan = Guid.NewGuid().ToString(), CapWas = new[] { 1 }, CapSet = new[] { 1, 2, 3 } }.Fix(); Is("battery file: a short list is dropped", odd.CapPlan == null && odd.CapWas == null);
                var loose = Settings.Fix(new Settings { Sound = "loud", CpuMax = -5, Brightness = 900 }, true); Is("settings: values out of range come back in", loose.Sound == Sounds.Faint && loose.CpuMax == 800 && loose.Brightness == 100);
                Is("files on other computers are never opened", !Guard.Here("\\\\server\\share\\a.exe") && !Guard.Here("//server/share/a.exe") && !Guard.Here("\\\\?\\UNC\\server\\a.exe") && !Guard.Here("a.exe") && !Guard.Here("http://x/a.exe") && !Guard.Here(null) && !Guard.Here("C:a.exe") && Guard.Here("C:\\Windows\\explorer.exe"));
                Is("a startup entry on another computer is only text", RigTrim.WindowsSystem.Exe("\\\\server\\share\\a b.exe /x") == "\\\\server\\share\\a b.exe");
                string own = System.Text.Encoding.ASCII.GetString(File.ReadAllBytes(System.Reflection.Assembly.GetExecutingAssembly().Location)); var net = new[] { "Http|Client", "Web|Client", "Web|Request", "Tcp|Client", "Udp|Client", "Ftp|WebRequest", "Smtp|Client", "Web|Socket", "Socket|Type", "System.Net.|Sockets", "win|http", "win|inet", "ws2|_32", "url|mon", "dns|api", "Assembly|LoadFrom", "Binary|Formatter" }.Select(x => x.Replace("|", "")).Where(x => own.IndexOf(x, StringComparison.OrdinalIgnoreCase) >= 0).ToList();
                Is("the program has nothing that connects to a network " + string.Join(", ", net), net.Count == 0);

                // Sounds
                foreach (string snd in Sounds.Kinds) { var v = Sounds.Wave(snd, Sounds.Loud(Sounds.Soft)); int top = 0; for (int i = 44; i + 1 < v.Length; i += 2) top = Math.Max(top, Math.Abs((int)BitConverter.ToInt16(v, i))); double ms = (v.Length - 44) / 2 * 1000.0 / Sounds.Rate; Is("sound " + snd + ": short and faint (" + ms.ToString("0") + " ms, " + (top / 327.67).ToString("0.0") + "%)", BitConverter.ToInt32(v, 4) == v.Length - 8 && BitConverter.ToInt32(v, 40) == v.Length - 44 && top > 1500 && top < 5000 && ms < 1700 && BitConverter.ToInt16(v, 44) == 0 && Math.Abs((int)BitConverter.ToInt16(v, v.Length - 2)) < 20); }

                // Tutorial
                var room = new System.Windows.Size(1200, 760); var cd = new System.Windows.Size(400, 220); Func<double, double, double, double, bool> fits = (x, y, w, h) => { var on = new System.Windows.Rect(x, y, w, h); var at = Tour.Spot(room, on, cd); var r = new System.Windows.Rect(at, cd); return r.X >= 10 && r.Y >= 10 && r.Right <= 1190 && r.Bottom <= 750 && !r.IntersectsWith(on); };
                Is("tutorial: its card stays in the window and beside what it explains", fits(10, 700, 180, 40) && fits(10, 150, 190, 330) && fits(240, 60, 940, 160) && fits(240, 500, 940, 240) && fits(700, 60, 480, 680));
                var over = Tour.Spot(room, new System.Windows.Rect(230, 20, 950, 720), cd); Is("tutorial: over a whole page it stays inside", over.X + 400 <= 1190 && over.Y + 220 <= 750 && over.Y >= 10 && over.X >= 10);

                // Backups
                string file = Path.Combine(dir, "backup.json"); var mine = Settings.Fix(new Settings(), true); mine.Brightness = 40; mine.Mine.Name = "Studio"; mine.HoldOn = true; mine.HoldWatts = 35; mine.LightMode = "fire"; mine.LightBefore = "wave"; mine.ChargeWas = new ChargeSetting { Mode = ChargeSetting.Standard, Start = 50, Stop = 70 }; mine.Shortcuts[0].Keys = "6:65"; mine.Profiles.Add(new AppProfile { Exe = "blender", Name = "Blender", Use = "battery" }); { var g = Ready.Open(mine, "games"); g.Watts = 35; Ready.Store(mine, g); }
                Backup.Save(file, mine, "0.4.0"); var back = Backup.Open(file).Settings; Is("backup: brings everything back", back.Brightness == 40 && back.Mine.Name == "Studio" && back.HoldOn && back.HoldWatts == 35 && back.Shortcuts[0].Keys == "6:65" && back.Profiles.Count == 1 && back.Profiles[0].Use == "battery" && Ready.Find(back, "games").Watts == 35); Is("backup: without what a program had changed for now", back.LightMode == "wave" && back.LightBefore == null && mine.LightMode == "fire" && back.ChargeWas == null);
                Is("backup: what the BIOS had stays with the laptop", Backup.Merge(mine, back).ChargeWas.Stop == 70); int refused = 0; foreach (string junk in new[] { "", "not json", "{}", "{\"Kind\":\"other\",\"Settings\":{}}", "[1,2]" }) { File.WriteAllText(file, junk); try { Backup.Open(file); } catch (HardwareException) { refused++; } } Is("backup: other files are refused (" + refused + " of 5)", refused == 5);
            }
            finally { Directory.Delete(dir, true); Directory.Delete(outside, true); }

            // Activity
            var sys = new FakeProcesses(); var use = new Usage(); use.Look(sys, null, 20000000); var busy = use.Look(sys, new Dictionary<int, double> { { 11, 60 }, { 12, 5 }, { 13, 4 } }, 40000000); var bl = busy.Single(b => b.Exe == "blender"); var ch = busy.Single(b => b.Exe == "chrome");
            Is("activity: one line per program, in percent of the whole CPU", Math.Abs(bl.Cpu - 45) < 0.5 && ch.Ids.Count == 2 && Math.Abs(ch.Cpu - 7.5) < 0.2 && ch.Gpu == 9 && ch.Memory == 4300L << 20 && ch.Window); Is("activity: Windows and services cannot be closed", new[] { "svchost", "MsMpEng", "explorer", "dwm" }.All(n => busy.Single(b => b.Exe == n).System_) && !bl.System_ && Usage.Locked("anything", 0, 4) && !Usage.Locked("blender", 1, 999999));
            string more; foreach (var b in busy) b.Name = FakeProcesses.Friendly(b.Exe); Is("activity: says what is slowing it down", Usage.Verdict(busy, new Load { Cpu = 60, MemoryUsed = 60L << 30, MemoryAll = 64L << 30 }, 97, "limit", out more).StartsWith("Memory is almost full, and Blender") && more.Contains("97°") && more.Contains("Blender uses 45%") && more.Contains("limit")); Is("activity: and when nothing is", Usage.Verdict(new List<Busy>(), new Load(), 50, null, out more) == "Nothing is slowing the laptop down.");
            Dictionary<int, double> gb; double gt = WindowsMeter.Sum(new[] { new KeyValuePair<string, double>("pid_4_luid_0x0_0x1_phys_0_eng_0_engtype_3D", 30), new KeyValuePair<string, double>("pid_5_luid_0x0_0x1_phys_0_eng_0_engtype_3D", 25), new KeyValuePair<string, double>("pid_5_luid_0x0_0x1_phys_0_eng_3_engtype_Copy", 40), new KeyValuePair<string, double>("odd", 99) }, out gb); Is("activity: the busiest part of the graphics card", gt == 55 && gb[4] == 30 && gb[5] == 40);
            Is("mini monitor: its texts", MiniView.Value("cpu", new MiniData { CpuTemp = 62, Load = new Load { Cpu = 41.6, Watts = 30.2 } }) == "62°  42%  30 W" && MiniView.Value("gpu", new MiniData()) == "–" && MiniView.Value("fans", new MiniData { CpuRpm = 2400, GpuRpm = 2500 }) == "2,400 / 2,500");
        }
    }
}
#endif
