// zAlixoBattery - Windows'ta sanal (simüle) pil.
// Microsoft'un kendi WDTF "SimulatedBatterySystem" eylemini kullanır.
// Kaynak tamamen bu dosyadadır. İnternete yalnızca kullanıcı "Güncellemeleri denetle"ye basınca bağlanır
// (GitHub'daki son sürüm numarasını okur); hiçbir şey indirmez veya kurmaz.
// Derleme: build.cmd  (.NET Framework 4 csc.exe, C# 5)
//
// Güvenlik katmanları (mavi ekran riskini azaltmak için):
//  1. Windows kapanırken / yeniden başlarken otomatik gerçek pile dönüş (WM_QUERYENDSESSION).
//  2. Sanal pil açıkken açılışta SYSTEM olarak çalışan "zAlixoBattery.exe /restore" görevi.
//  3. Sıralı ve doğrulamalı geçiş; WDTF'nin her dönüş değeri kontrol edilir, hata olursa geri alınır.
//  4. WDTF sürümü ile Windows derlemesinin uyumu kontrol edilir.
//  5. Secure Boot, HVCI, bekleyen yeniden başlatma ön kontrolleri.
//  6. WDTF sade kurulur: .mst dönüşümüyle IoSpy/MSDMFilt/button test sürücüleri ve makine ayarları atlanır, loglanır.
//  7. Kurulumdan önce zorunlu sistem geri yükleme noktası.
//  8. WDTF'yi tamamen kaldırma ve kurtarma rehberi.
//  9. WDTF çağrıları ayrı bir STA iş parçacığında; aynı anda iki işlem yapılamaz.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Management;
using System.Net;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;
using WinTimer = System.Windows.Forms.Timer;

[assembly: AssemblyTitle("zAlixoBattery")]
[assembly: AssemblyProduct("zAlixoBattery")]
[assembly: AssemblyVersion("3.5.0.0")]
[assembly: AssemblyFileVersion("3.5.0.0")]

namespace ZAlixoBattery
{
    // ═════════════════════════════ Tema ═════════════════════════════
    static class Theme
    {
        // Tek kaynak: yukarıdaki AssemblyVersion ("3.5.0.0" → "3.5")
        public static readonly string Version = Assembly.GetExecutingAssembly().GetName().Version.ToString(2);
        public static float S = 1f; // DPI ölçeği
        public static bool Motion = true; // Windows animasyon ayarı

        public static readonly Color Bg = Color.FromArgb(12, 14, 19);
        public static readonly Color Card = Color.FromArgb(23, 27, 36);
        public static readonly Color Raised = Color.FromArgb(32, 37, 49);
        public static readonly Color Border = Color.FromArgb(45, 51, 65);
        public static readonly Color Track = Color.FromArgb(50, 57, 73);
        public static readonly Color Text = Color.FromArgb(237, 239, 244);
        public static readonly Color Muted = Color.FromArgb(158, 168, 188);
        public static readonly Color Faint = Color.FromArgb(126, 137, 158);
        public static readonly Color Accent = Color.FromArgb(125, 153, 255);
        public static readonly Color Accent2 = Color.FromArgb(165, 138, 255);
        public static readonly Color AccentFg = Color.FromArgb(14, 20, 38);
        public static readonly Color Focus = Color.FromArgb(166, 187, 255);
        public static readonly Color Green = Color.FromArgb(52, 211, 153);
        public static readonly Color Amber = Color.FromArgb(251, 191, 36);
        public static readonly Color Red = Color.FromArgb(248, 113, 113);

        public static int P(float v) { return (int)Math.Round(v * S); }

        // Gömülü pil ikonu (src\zalixo.ico). size 0 = tüm boyutlar (pencere için).
        public static Icon AppIcon(int size)
        {
            try
            {
                using (var st = Assembly.GetExecutingAssembly().GetManifestResourceStream("zalixo.ico"))
                {
                    if (st == null) return null;
                    return size > 0 ? new Icon(st, size, size) : new Icon(st);
                }
            }
            catch { return null; }
        }
        public static float Pf(float v) { return v * S; }

        private static readonly Dictionary<string, Font> _fonts = new Dictionary<string, Font>();
        public static Font F(float size, FontStyle st = FontStyle.Regular, bool semibold = false)
        {
            string key = size + "|" + st + "|" + semibold;
            Font f;
            if (!_fonts.TryGetValue(key, out f))
            {
                string fam = semibold ? "Segoe UI Semibold" : "Segoe UI";
                try { f = new Font(fam, size, st, GraphicsUnit.Point); } catch { f = new Font("Segoe UI", size, st, GraphicsUnit.Point); }
                _fonts[key] = f;
            }
            return f;
        }

        public static Color LevelColor(float p)
        {
            if (p <= 15) return Red;
            if (p <= 35) return Amber;
            return Green;
        }

        public static Color Mix(Color a, Color b, float t)
        {
            t = Math.Max(0, Math.Min(1, t));
            return Color.FromArgb((int)(a.A + (b.A - a.A) * t), (int)(a.R + (b.R - a.R) * t),
                (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));
        }

        public static Color Dim(Color c, bool enabled) { return enabled ? c : Mix(c, Card, 0.45f); }

        public static GraphicsPath Round(RectangleF r, float rad)
        {
            var p = new GraphicsPath();
            float d = Math.Min(rad * 2, Math.Min(r.Width, r.Height));
            if (d <= 0.5f) { p.AddRectangle(r); return p; }
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        public static void Smooth(Graphics g)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        }

        public static void Text2(Graphics g, string s, Font f, Color c, RectangleF r, StringAlignment h, StringAlignment v)
        {
            using (var b = new SolidBrush(c))
            using (var sf = new StringFormat { Alignment = h, LineAlignment = v, Trimming = StringTrimming.EllipsisCharacter })
            {
                sf.FormatFlags |= StringFormatFlags.NoWrap;
                g.DrawString(s, f, b, r, sf);
            }
        }

        public static void FocusRing(Graphics g, RectangleF r, float rad)
        {
            using (var p = Round(RectangleF.Inflate(r, -Pf(1), -Pf(1)), rad))
            using (var pen = new Pen(Focus, Pf(2f))) g.DrawPath(pen, p);
        }

        // Metnin piksel cinsinden taban çizgisi (ascent)
        public static float Ascent(Graphics g, Font f)
        {
            var fam = f.FontFamily;
            float px = f.SizeInPoints * g.DpiY / 72f;
            return px * fam.GetCellAscent(f.Style) / fam.GetEmHeight(f.Style);
        }

        public static SizeF Measure(Graphics g, string s, Font f)
        {
            return g.MeasureString(s, f, PointF.Empty, StringFormat.GenericTypographic);
        }
    }

    // ═════════════════════════════ Yerel API ═════════════════════════════
    static class Native
    {
        [StructLayout(LayoutKind.Sequential)]
        public struct SYSTEM_POWER_STATUS
        {
            public byte ACLineStatus, BatteryFlag, BatteryLifePercent, SystemStatusFlag;
            public int BatteryLifeTime, BatteryFullLifeTime;
        }

        [DllImport("kernel32.dll")] public static extern bool GetSystemPowerStatus(out SYSTEM_POWER_STATUS s);
        [DllImport("dwmapi.dll")] public static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int v, int size);
        [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern bool ShutdownBlockReasonCreate(IntPtr h, string reason);
        [DllImport("user32.dll")] public static extern bool ShutdownBlockReasonDestroy(IntPtr h);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int RegisterWindowMessage(string name);
        [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
        public static readonly int WM_SHOWME = RegisterWindowMessage("zAlixoBattery.Goster");

        public static void DarkTitleBar(IntPtr h)
        {
            int on = 1;
            if (DwmSetWindowAttribute(h, 20, ref on, 4) != 0) DwmSetWindowAttribute(h, 19, ref on, 4);
            int round = 2; DwmSetWindowAttribute(h, 33, ref round, 4);
            int cap = 0x00130E0C; DwmSetWindowAttribute(h, 35, ref cap, 4);
        }
    }

    // Geç bağlanan COM çağrıları (dynamic, parametreli özelliklerde sorun çıkardığı için)
    static class Com
    {
        public static object Call(object o, string name, params object[] a)
        { return o.GetType().InvokeMember(name, BindingFlags.InvokeMethod, null, o, a); }
        public static object Get(object o, string name, params object[] a)
        { return o.GetType().InvokeMember(name, BindingFlags.GetProperty, null, o, a); }
        public static void Set(object o, string name, object v)
        { o.GetType().InvokeMember(name, BindingFlags.SetProperty, null, o, new object[] { v }); }
    }

    // ═════════════════════════════ Log ═════════════════════════════
    static class Log
    {
        public static readonly string Dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "zAlixoBattery");
        public static string File(string n) { return Path.Combine(Dir, n); }
        public static void W(string msg)
        {
            try
            {
                Directory.CreateDirectory(Dir);
                System.IO.File.AppendAllText(File("zalixo.log"), DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + msg + Environment.NewLine);
            }
            catch { }
        }
    }

    // ═════════════════════════════ Ayarlar ═════════════════════════════
    static class Settings
    {
        public static int Percent = 100;
        public static bool Ac = true, HideReal = true, AutoStart;
        private static string PathF { get { return Log.File("ayarlar.ini"); } }

        public static void Load()
        {
            try
            {
                if (!File.Exists(PathF)) return;
                foreach (var line in File.ReadAllLines(PathF))
                {
                    var kv = line.Split(new[] { '=' }, 2);
                    if (kv.Length < 2) continue;
                    string k = kv[0].Trim(), v = kv[1].Trim(); int i;
                    if (k == "yuzde" && int.TryParse(v, out i)) Percent = Math.Max(1, Math.Min(100, i));
                    else if (k == "ac") Ac = v == "1";
                    else if (k == "gizle") HideReal = v == "1";
                    else if (k == "otomatik") AutoStart = v == "1";
                }
            }
            catch { }
        }

        public static void Save()
        {
            try
            {
                Directory.CreateDirectory(Log.Dir);
                File.WriteAllLines(PathF, new[] { "yuzde=" + Percent, "ac=" + (Ac ? 1 : 0), "gizle=" + (HideReal ? 1 : 0), "otomatik=" + (AutoStart ? 1 : 0) });
            }
            catch { }
        }
    }

    // ═════════════════════════════ WDTF ═════════════════════════════
    // Tüm WDTF çağrıları tek bir STA iş parçacığında yapılır.
    sealed class StaWorker
    {
        private readonly BlockingCollection<System.Action> _q = new BlockingCollection<System.Action>();
        public StaWorker()
        {
            var t = new Thread(delegate ()
            {
                foreach (var a in _q.GetConsumingEnumerable()) { try { a(); } catch { } }
            });
            t.IsBackground = true;
            t.SetApartmentState(ApartmentState.STA);
            t.Name = "WDTF";
            t.Start();
        }
        public void Post(System.Action a) { _q.Add(a); }
        public Exception RunSync(System.Action a, int timeoutMs)
        {
            Exception err = null;
            using (var ev = new ManualResetEvent(false))
            {
                Post(delegate { try { a(); } catch (Exception e) { err = e; } finally { try { ev.Set(); } catch { } } });
                if (!ev.WaitOne(timeoutMs)) return new TimeoutException("İşlem zaman aşımına uğradı.");
            }
            return err;
        }
    }

    sealed class SimBattery
    {
        private object _act;

        public static bool IsInstalled() { return Type.GetTypeFromProgID("WDTF2.WDTF", false) != null; }

        private object Act
        {
            get
            {
                if (_act == null)
                {
                    object wdtf = Activator.CreateInstance(Type.GetTypeFromProgID("WDTF2.WDTF", true));
                    object depot = Com.Get(wdtf, "SystemDepot");
                    object sys = Com.Get(depot, "ThisSystem");
                    _act = Com.Call(sys, "GetInterface", "SimulatedBatterySystem");
                }
                return _act;
            }
        }

        // WDTF metotları VARIANT_BOOL döndürür; false = başarısız.
        private void Do(string method, params object[] args)
        {
            object r = Com.Call(Act, method, args);
            Log.W("WDTF " + method + " -> " + (r == null ? "null" : r.ToString()));
            if (r is bool && !(bool)r) throw new InvalidOperationException("WDTF \"" + method + "\" işlemini yapamadı.");
        }

        private static bool WaitSimulated(bool wanted, int ms)
        {
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < ms)
            {
                bool sim; int real;
                SystemInfo.Batteries(out sim, out real);
                if (sim == wanted) return true;
                Thread.Sleep(300);
            }
            return false;
        }

        // Sıra: sanal pili ekle → gerçekten göründüğünü doğrula → (istenirse) gerçek pili gizle.
        // Herhangi bir adım başarısız olursa her şey geri alınır.
        public void SwitchToVirtual(bool hideReal)
        {
            bool simOn = false, realOff = false;
            try
            {
                Do("EnableSimulatedBattery"); simOn = true;
                if (!WaitSimulated(true, 8000)) throw new InvalidOperationException("Sanal pil Windows'ta görünmedi.");
                if (hideReal) { Do("DisableRealBatteries"); realOff = true; }
                Safety.Arm();
            }
            catch
            {
                Log.W("SwitchToVirtual başarısız, geri alınıyor");
                if (realOff || hideReal) { try { Com.Call(Act, "EnableRealBatteries"); } catch { } }
                if (simOn) { try { Com.Call(Act, "DisableSimulatedBattery"); } catch { } }
                throw;
            }
        }

        // Sıra: önce gerçek pili geri aç, sonra sanal pili kaldır (sistem hiçbir an pilsiz kalmaz).
        public void SwitchToReal()
        {
            Exception first = null;
            try { Do("EnableRealBatteries"); } catch (Exception e) { first = e; }
            try { Do("DisableSimulatedBattery"); }
            catch (Exception e)
            {
                // Win32=1168: pil veri yolu (battbus) zaten kaldırılmış; geriye kalan sanal pil aşağıda temizlenir.
                if (e.ToString().IndexOf("1168", StringComparison.Ordinal) >= 0) Log.W("battbus zaten yok (1168), artıklar temizlenecek");
                else if (first == null) first = e;
            }
            if (first != null) throw first;

            // Windows bazen veri yolu kalkınca sanal pili "sahipsiz" bırakır; pnputil ile kaldır.
            if (!WaitSimulated(false, 5000))
            {
                RemoveOrphans();
                if (!WaitSimulated(false, 8000))
                    throw new InvalidOperationException("Sanal pil kapatıldı ama Windows simgesini hâlâ gösteriyor. Bilgisayarı yeniden başlatın; açılışta tamamen kaldırılır.");
            }
            Safety.Disarm();
        }

        // Kalan SimBatt aygıtlarını kaldırır (Windows 10 2004+ pnputil /remove-device).
        public static void RemoveOrphans()
        {
            try
            {
                using (var q = new ManagementObjectSearcher("SELECT DeviceID FROM Win32_PnPEntity WHERE DeviceID LIKE '%SIMBATT%'"))
                    foreach (ManagementObject o in q.Get())
                    {
                        string id = Convert.ToString(o["DeviceID"]);
                        int rc = Safety.Run("pnputil.exe", "/remove-device \"" + id + "\"");
                        Log.W("Sahipsiz sanal pil kaldırıldı (pnputil " + rc + "): " + id);
                    }
            }
            catch (Exception e) { Log.W("RemoveOrphans hata: " + e.Message); }
        }

        public void SetAC() { Do("SetSimulatedBatteryToAC"); }
        public void SetDC() { Do("SetSimulatedBatteryToDC"); }
        public void SetPercent(int p) { Do("SetSimulatedBatteryChargePercentage", (uint)p); }
        public void Apply(bool ac, int pct) { SetPercent(pct); if (ac) SetAC(); else SetDC(); }
    }

    // ═════════════════════════════ Görev Zamanlayıcı ═════════════════════════════
    // schtasks.exe varsayılanları "pildeyken başlatma" ve "pile geçince durdur" kısıtlarını açık bırakır; sanal pil
    // "Pilde" iken Windows programı durdurabilir. Bu yüzden görevler Task Scheduler API'siyle kurulur.
    static class Tasks
    {
        private const int CreateOrUpdate = 6, Update = 4, InteractiveToken = 3, ServiceAccount = 5;
        private const string SystemSid = "S-1-5-18";
        private const string NoLimit = "PT0S", DefaultLimit = "PT72H";

        private static object Root()
        {
            object s = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service", true));
            Com.Call(s, "Connect");
            return Com.Call(s, "GetFolder", "\\");
        }

        public static string Xml(string trigger, string userSid, bool system, bool noTimeLimit, string exe, string args)
        {
            return "<?xml version=\"1.0\" encoding=\"UTF-16\"?>\n" +
                "<Task version=\"1.2\" xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\">" +
                "<RegistrationInfo><Author>zAlixoBattery</Author></RegistrationInfo>" +
                "<Triggers>" + trigger + "</Triggers>" +
                "<Principals><Principal id=\"Author\"><UserId>" + userSid + "</UserId>" +
                (system ? "" : "<LogonType>InteractiveToken</LogonType>") +
                "<RunLevel>HighestAvailable</RunLevel></Principal></Principals>" +
                "<Settings><MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>" +
                "<DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>" +
                "<StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>" +
                "<ExecutionTimeLimit>" + (noTimeLimit ? NoLimit : DefaultLimit) + "</ExecutionTimeLimit>" +
                "<Enabled>true</Enabled></Settings>" +
                "<Actions Context=\"Author\"><Exec><Command>" + System.Security.SecurityElement.Escape("\"" + exe + "\"") + "</Command>" +
                "<Arguments>" + args + "</Arguments></Exec></Actions></Task>";
        }

        private static bool Register(string path, string xml, int logonType)
        {
            try { Com.Call(Root(), "RegisterTask", path, xml, CreateOrUpdate, null, null, logonType); return true; }
            catch (Exception e) { Log.W("Görev oluşturulamadı (" + path + "): " + (e.InnerException ?? e).Message); return false; }
        }

        // Açılışta, SYSTEM olarak
        public static bool CreateBoot(string path, string exe, string args)
        {
            return Register(path, Xml("<BootTrigger><Enabled>true</Enabled></BootTrigger>", SystemSid, true, false, exe, args), ServiceAccount);
        }

        // Oturum açılışında, 20 sn gecikmeyle, geçerli kullanıcı olarak ve en yüksek yetkiyle
        public static bool CreateLogon(string path, string exe, string args)
        {
            string sid;
            using (var id = System.Security.Principal.WindowsIdentity.GetCurrent()) sid = id.User.Value;
            return Register(path, Xml("<LogonTrigger><Enabled>true</Enabled><Delay>PT20S</Delay></LogonTrigger>", sid, false, true, exe, args), InteractiveToken);
        }

        // Eski sürümün kurduğu görevi yeni ayarlarla yeniden kaydeder. Kullanıcısı, tetikleyicisi ve
        // etkin/devre dışı durumu korunur; görev yoksa oluşturulmaz.
        public static void Upgrade(string path, bool noTimeLimit)
        {
            object root, task;
            try { root = Root(); task = Com.Call(root, "GetTask", path); }
            catch { return; } // görev yok
            try
            {
                object def = Com.Get(task, "Definition"), set = Com.Get(def, "Settings");
                bool ok = !(bool)Com.Get(set, "DisallowStartIfOnBatteries") && !(bool)Com.Get(set, "StopIfGoingOnBatteries") &&
                          (!noTimeLimit || (string)Com.Get(set, "ExecutionTimeLimit") == NoLimit);
                if (ok) return;
                Com.Set(set, "DisallowStartIfOnBatteries", false);
                Com.Set(set, "StopIfGoingOnBatteries", false);
                if (noTimeLimit) Com.Set(set, "ExecutionTimeLimit", NoLimit);
                object logon = Com.Get(Com.Get(def, "Principal"), "LogonType");
                Com.Call(root, "RegisterTaskDefinition", path, def, Update, null, null, logon);
                Log.W("Görev yeni ayarlarla güncellendi: " + path);
            }
            catch (Exception e) { Log.W("Görev güncellenemedi (" + path + "): " + (e.InnerException ?? e).Message); }
        }
    }

    // ═════════════════════════════ Güvenlik ağı ═════════════════════════════
    static class Safety
    {
        private const string TaskName = @"zAlixoBattery\GeriDonus";
        public static string Marker { get { return Log.File("sanal-pil-acik.txt"); } }

        public static bool Armed { get { return File.Exists(Marker); } }

        public static void Arm()
        {
            Directory.CreateDirectory(Log.Dir);
            File.WriteAllText(Marker, "Sanal pil açıldı: " + DateTime.Now.ToString("s"));
            string exe = Application.ExecutablePath;
            if (Tasks.CreateBoot(TaskName, exe, "/restore")) Log.W("Otomatik geri dönüş görevi oluşturuldu");
        }

        public static void Disarm()
        {
            try { File.Delete(Marker); } catch { }
            if (TaskExists()) Run("schtasks.exe", "/Delete /TN \"" + TaskName + "\" /F");
            Log.W("Güvenlik ağı kaldırıldı");
        }

        public static bool TaskExists() { return Run("schtasks.exe", "/Query /TN \"" + TaskName + "\"") == 0; }

        // Oturum açılınca programı bildirim alanında başlatan görev (UAC sormadan, yönetici olarak)
        private const string AutoTask = @"zAlixoBattery\Otomatik";
        public static bool SetAutoStart(bool on) { return SetAutoStart(on, Application.ExecutablePath); }
        public static bool SetAutoStart(bool on, string exe)
        {
            if (!on) { Run("schtasks.exe", "/Delete /TN \"" + AutoTask + "\" /F"); Log.W("Otomatik açılış kapatıldı"); return true; }
            if (!Tasks.CreateLogon(AutoTask, exe, "/tray")) return false;
            Log.W("Otomatik açılış görevi oluşturuldu");
            return true;
        }

        // Eski sürümden kalan görevlerdeki pil ve süre kısıtlarını kaldırır.
        public static void UpgradeTasks() { Tasks.Upgrade(AutoTask, true); Tasks.Upgrade(TaskName, false); }

        public static bool AutoStartExists() { return Run("schtasks.exe", "/Query /TN \"" + AutoTask + "\"") == 0; }

        public static int Run(string exe, string args)
        {
            try
            {
                var psi = new ProcessStartInfo(exe, args) { CreateNoWindow = true, UseShellExecute = false, WindowStyle = ProcessWindowStyle.Hidden };
                using (var p = Process.Start(psi)) { p.WaitForExit(30000); return p.HasExited ? p.ExitCode : -1; }
            }
            catch (Exception e) { Log.W(exe + " hata: " + e.Message); return -1; }
        }

        // Açılışta SYSTEM olarak çalışır: pencere yok.
        public static int RestoreMode()
        {
            Log.W("/restore başladı");
            bool sim; int real;
            SystemInfo.Batteries(out sim, out real);
            if (!sim && !Armed) { Disarm(); return 0; }

            var w = new StaWorker();
            var b = new SimBattery();
            for (int i = 0; i < 6; i++)
            {
                if (!SimBattery.IsInstalled()) { Log.W("WDTF yok, temizleniyor"); Disarm(); return 0; }
                Exception e = w.RunSync(b.SwitchToReal, 30000);
                if (e == null) { Log.W("/restore başarılı"); return 0; }
                Log.W("/restore deneme " + (i + 1) + " başarısız: " + e.Message);
                Thread.Sleep(10000);
            }
            return 1;
        }
    }

    // ═════════════════════════════ Sistem bilgisi ═════════════════════════════
    static class SystemInfo
    {
        private static object Reg(string key, string name)
        {
            try { return Registry.GetValue(@"HKEY_LOCAL_MACHINE\" + key, name, null); } catch { return null; }
        }
        private static bool KeyExists(string key)
        {
            try { using (var k = Registry.LocalMachine.OpenSubKey(key)) return k != null; } catch { return false; }
        }

        // 1 açık, 0 kapalı, -1 bilinmiyor
        public static int SecureBoot()
        {
            object v = Reg(@"SYSTEM\CurrentControlSet\Control\SecureBoot\State", "UEFISecureBootEnabled");
            return v is int ? ((int)v == 1 ? 1 : 0) : -1;
        }

        public static int Hvci()
        {
            object v = Reg(@"SYSTEM\CurrentControlSet\Control\DeviceGuard\Scenarios\HypervisorEnforcedCodeIntegrity", "Enabled");
            return v is int ? ((int)v == 1 ? 1 : 0) : 0;
        }

        public static bool PendingReboot()
        {
            return KeyExists(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Component Based Servicing\RebootPending") ||
                   KeyExists(@"SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate\Auto Update\RebootRequired");
        }

        public static int OsBuild()
        {
            int b;
            object v = Reg(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion", "CurrentBuildNumber");
            return v != null && int.TryParse(v.ToString(), out b) ? b : Environment.OSVersion.Version.Build;
        }

        public static string OsName()
        {
            object v = Reg(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion", "DisplayVersion");
            int b = OsBuild();
            return (b >= 22000 ? "Windows 11" : "Windows 10") + (v != null ? " " + v : "");
        }

        // Aynı WDK tabanını paylaşan derlemeleri tek tabana indirger.
        public static int BaseBuild(int b)
        {
            if (b >= 26100) return 26100;
            if (b >= 22621) return 22621;
            if (b >= 22000) return 22000;
            if (b >= 19041) return 19041;
            return b;
        }

        public static string WdkName(int baseBuild)
        {
            switch (baseBuild)
            {
                case 26100: return "WDK 10.0.26100 (Windows 11 24H2)";
                case 22621: return "WDK 10.0.22621 (Windows 11 22H2)";
                case 22000: return "WDK 10.0.22000 (Windows 11 21H2)";
                case 19041: return "WDK 10.0.19041 (Windows 10 2004–22H2)";
                default: return "WDK 10.0." + baseBuild;
            }
        }

        public static int BuildOf(string version)
        {
            if (string.IsNullOrEmpty(version)) return 0;
            var m = Regex.Match(version, @"10\.\d+\.(\d{5})");
            int b;
            return m.Success && int.TryParse(m.Groups[1].Value, out b) ? b : 0;
        }

        public sealed class Installed { public string Name, Version, Code; }

        public static List<Installed> WdtfProducts()
        {
            var list = new List<Installed>();
            foreach (string root in new[] { @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall", @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall" })
            {
                try
                {
                    using (var k = Registry.LocalMachine.OpenSubKey(root))
                    {
                        if (k == null) continue;
                        foreach (string sub in k.GetSubKeyNames())
                            using (var s = k.OpenSubKey(sub))
                            {
                                string n = s == null ? null : s.GetValue("DisplayName") as string;
                                if (n == null) continue;
                                if (n.IndexOf("WDTF", StringComparison.OrdinalIgnoreCase) < 0 &&
                                    n.IndexOf("Driver Testing Framework", StringComparison.OrdinalIgnoreCase) < 0) continue;
                                list.Add(new Installed { Name = n, Version = s.GetValue("DisplayVersion") as string, Code = sub });
                            }
                    }
                }
                catch { }
            }
            return list;
        }

        public static string MsiVersion(string path)
        {
            try
            {
                object inst = Activator.CreateInstance(Type.GetTypeFromProgID("WindowsInstaller.Installer"));
                object db = Com.Call(inst, "OpenDatabase", path, 0);
                object view = Com.Call(db, "OpenView", "SELECT `Value` FROM `Property` WHERE `Property`='ProductVersion'");
                Com.Call(view, "Execute");
                object rec = Com.Call(view, "Fetch");
                string v = rec == null ? null : Com.Get(rec, "StringData", 1) as string;
                Com.Call(view, "Close");
                return v;
            }
            catch { return null; }
        }

        public static void Batteries(out bool simulated, out int real)
        {
            simulated = false; real = 0;
            try
            {
                using (var q = new ManagementObjectSearcher("SELECT Name, PNPDeviceID FROM Win32_Battery"))
                    foreach (ManagementObject b in q.Get())
                    {
                        string n = Convert.ToString(b["Name"]) + "|" + Convert.ToString(b["PNPDeviceID"]);
                        if (n.IndexOf("Simulated", StringComparison.OrdinalIgnoreCase) >= 0 || n.IndexOf("SimBatt", StringComparison.OrdinalIgnoreCase) >= 0) simulated = true; else real++;
                    }
            }
            catch { }
        }

        // Kasa tipinden masaüstü/dizüstü ayrımı; bilinmiyorsa gerçek pil var mı diye bakar.
        public static bool IsDesktop()
        {
            try
            {
                using (var q = new ManagementObjectSearcher("SELECT ChassisTypes FROM Win32_SystemEnclosure"))
                    foreach (ManagementObject o in q.Get())
                    {
                        var arr = o["ChassisTypes"] as ushort[];
                        if (arr == null) continue;
                        foreach (var t in arr)
                        {
                            if (Array.IndexOf(new ushort[] { 8, 9, 10, 11, 12, 14, 18, 21, 30, 31, 32 }, t) >= 0) return false;
                            if (Array.IndexOf(new ushort[] { 3, 4, 5, 6, 7, 13, 15, 16, 17, 23, 24, 35, 36 }, t) >= 0) return true;
                        }
                    }
            }
            catch { }
            bool sim; int real; Batteries(out sim, out real);
            return real == 0 && !sim;
        }

        public static uint CreateRestorePoint(string desc)
        {
            using (var cls = new ManagementClass(new ManagementScope(@"\\.\root\default"), new ManagementPath("SystemRestore"), null))
            {
                var inp = cls.GetMethodParameters("CreateRestorePoint");
                inp["Description"] = desc; inp["RestorePointType"] = 12; inp["EventType"] = 100;
                return Convert.ToUInt32(cls.InvokeMethod("CreateRestorePoint", inp, null)["ReturnValue"]);
            }
        }
    }

    // ═════════════════════════════ Sade pil kurulumu ═════════════════════════════
    // WDTF MSI'ı pil sürücülerinin (battbus, simbatt — isteğe bağlı başlatma) yanında
    // açılışta yüklenen test sürücüleri de kurar: IoSpy ve MSDMFilt (BOOT_START filtre), button.
    // Bunları kapatan bir MSI ayarı yok. Microsoft'un imzalı MSI'ına dokunmadan bir dönüşüm (.mst)
    // üretip bu adımları devre dışı bırakırız; COM kaydı ve pil sürücüleri aynen kurulur.
    static class SadeKurulum
    {
        // Koşulu "0" yapılacak adımlar (kurma + kaldırma, ve makine ayarları)
        static readonly string[] Kapali = {
            "WDTFInstall_InstallIoSpyFilterDriver", "WDTFInstall_UnInstallIoSpyFilterDriver",
            "WDTFInstall_InstallEdtFilterDriver",   "WDTFInstall_UnInstallEdtFilterDriver",
            "WDTFInstall_InstallButtonDriver",      "WDTFInstall_UnInstallButtonDriver",
            "WDTFInstall_PowerSettings_Enable_AC_RTC_Wake", "WDTFInstall_PowerSettings_Enable_DC_RTC_Wake",
            "WDTFInstall_PowerSettings_Set_RTC_Wake", "WDTFInstall_SetDefaultScriptHostToCscript" };

        // Kurulmaması gereken servisler (kurulum sonrası kontrol)
        public static readonly string[] Istenmeyen = { "IoSpy", "MSDMFilt", "button" };

        static object Call(object o, string name, BindingFlags f, params object[] a)
        { return o.GetType().InvokeMember(name, f, null, o, a); }
        static object M(object o, string name, params object[] a) { return Call(o, name, BindingFlags.InvokeMethod, a); }

        // MSI için dönüşüm üretir; dönüş: .mst yolu. Pil adımı yoksa (beklenmeyen MSI) hata verir.
        public static string Transform(string msi)
        {
            Directory.CreateDirectory(Log.Dir);
            string tmp = Log.File("sade-gecici.msi");
            string mst = Log.File("sade-pil-" + Path.GetFileNameWithoutExtension(msi).GetHashCode().ToString("X8") + ".mst");
            System.IO.File.Copy(msi, tmp, true);
            System.IO.File.SetAttributes(tmp, FileAttributes.Normal);
            object inst = Activator.CreateInstance(Type.GetTypeFromProgID("WindowsInstaller.Installer"));
            object orig = null, db = null;
            try
            {
                orig = M(inst, "OpenDatabase", msi, 0);
                db = M(inst, "OpenDatabase", tmp, 1);
                int kapanan = 0;
                bool pilVar = false;
                object view = M(db, "OpenView", "SELECT `Action` FROM `InstallExecuteSequence`");
                M(view, "Execute");
                var actions = new List<string>();
                object rec;
                while ((rec = M(view, "Fetch")) != null) actions.Add((string)Call(rec, "StringData", BindingFlags.GetProperty, 1));
                M(view, "Close");
                foreach (var a in actions)
                {
                    if (a == "WDTFInstall_InstallSimBattDrivers") pilVar = true;
                    if (Array.IndexOf(Kapali, a) < 0) continue;
                    object v = M(db, "OpenView", "UPDATE `InstallExecuteSequence` SET `Condition`='0' WHERE `Action`='" + a + "'");
                    M(v, "Execute"); M(v, "Close");
                    kapanan++;
                }
                if (!pilVar) throw new Exception("Bu MSI'da sanal pil kurulum adımı yok: " + Path.GetFileName(msi));
                M(db, "Commit");
                if (System.IO.File.Exists(mst)) System.IO.File.Delete(mst);
                M(db, "GenerateTransform", orig, mst);
                M(db, "CreateTransformSummaryInfo", orig, mst, 0, 0);
                Log.W("Sade kurulum dönüşümü: " + mst + " (" + kapanan + " adım kapatıldı)");
                return mst;
            }
            finally
            {
                if (db != null) Marshal.ReleaseComObject(db);
                if (orig != null) Marshal.ReleaseComObject(orig);
                Marshal.ReleaseComObject(inst);
                try { System.IO.File.Delete(tmp); } catch { }
            }
        }

        public static List<string> MevcutIstenmeyen()
        {
            var r = new List<string>();
            foreach (var s in Istenmeyen)
                using (var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\" + s))
                    if (k != null) r.Add(s);
            return r;
        }
    }

    // ═════════════════════════════ Güncelleme denetimi ═════════════════════════════
    // Yalnızca kullanıcı isteyince çalışır. İndirme ve kurma yoktur: yeni sürüm varsa GitHub sayfası açılır.
    static class UpdateCheck
    {
        private const string Repo = "cemmsal/zAlixoBattery";
        public const string Page = "https://github.com/" + Repo + "/releases/latest";

        // GitHub'daki son sürüm; henüz yayımlanmış sürüm yoksa null.
        public static Version Latest()
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var rq = (HttpWebRequest)WebRequest.Create("https://api.github.com/repos/" + Repo + "/releases/latest");
            rq.UserAgent = "zAlixoBattery"; rq.Accept = "application/vnd.github+json"; rq.Timeout = rq.ReadWriteTimeout = 10000;
            try
            {
                using (var rs = rq.GetResponse())
                using (var sr = new StreamReader(rs.GetResponseStream()))
                {
                    Version v = Parse(sr.ReadToEnd());
                    if (v == null) throw new Exception("Sürüm numarası okunamadı.");
                    return v;
                }
            }
            catch (WebException e)
            {
                var r = e.Response as HttpWebResponse;
                if (r != null && r.StatusCode == HttpStatusCode.NotFound) return null;
                throw;
            }
        }

        public static Version Parse(string json)
        {
            var m = Regex.Match(json, "\"tag_name\"\\s*:\\s*\"v?(\\d{1,5})\\.(\\d{1,5})(?:\\.(\\d{1,5}))?\"");
            if (!m.Success) return null;
            return new Version(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value), m.Groups[3].Success ? int.Parse(m.Groups[3].Value) : 0, 0);
        }

        public static string Text(Version v) { return "v" + v.ToString(v.Build > 0 ? 3 : 2); }

        // explorer üzerinden açılır; tarayıcı yönetici yetkisiyle başlamaz.
        public static void OpenPage() { try { Process.Start("explorer.exe", Page); } catch (Exception e) { Log.W("Sayfa açılamadı: " + e.Message); } }
    }

    // ═════════════════════════════ Kurulum / kaldırma ═════════════════════════════
    static class AppInstall
    {
        public static string InstallDir { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "zAlixoBattery"); } }
        public static string InstalledExe { get { return Path.Combine(InstallDir, "zAlixoBattery.exe"); } }
        private const string UninstKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\zAlixoBattery";
        private static string StartLnk { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), "zAlixoBattery.lnk"); } }
        private static string DesktopLnk { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory), "zAlixoBattery.lnk"); } }

        public static bool RunningInstalled
        {
            get
            {
                try { return string.Equals(Path.GetFullPath(Application.ExecutablePath), Path.GetFullPath(InstalledExe), StringComparison.OrdinalIgnoreCase); }
                catch { return false; }
            }
        }

        // İçerik paketi önce kurulur
        public static void SortForInstall(List<string> list)
        {
            list.Sort(delegate (string a, string b)
            {
                int ka = Path.GetFileName(a).IndexOf("Content", StringComparison.OrdinalIgnoreCase) >= 0 ? 0 : 1;
                int kb = Path.GetFileName(b).IndexOf("Content", StringComparison.OrdinalIgnoreCase) >= 0 ? 0 : 1;
                return ka != kb ? ka - kb : string.Compare(a, b, StringComparison.OrdinalIgnoreCase);
            });
        }

        // Kurulum paketi: exe'nin yanındaki WDTF\<derleme>\*.msi (+ .cab). Windows'a uyan klasör seçilir.
        public static List<string> BundleMsis(int osBase, out int build)
        {
            build = 0; var res = new List<string>();
            try
            {
                string root = Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), "WDTF");
                if (!Directory.Exists(root)) return res;
                string pick = null, fallback = null; int fb = 0;
                foreach (var d in Directory.GetDirectories(root))
                {
                    int b;
                    if (!int.TryParse(Path.GetFileName(d), out b)) continue;
                    if (SystemInfo.BaseBuild(b) == osBase) { pick = d; build = b; }
                    else if (fallback == null) { fallback = d; fb = b; }
                }
                if (pick == null && fallback != null) { pick = fallback; build = fb; }
                if (pick == null) pick = root;
                foreach (var f in Directory.GetFiles(pick, "*.msi"))
                    if (Path.GetFileName(f).IndexOf("WDTF", StringComparison.OrdinalIgnoreCase) >= 0) res.Add(f);
                if (build == 0) foreach (var f in res) build = Math.Max(build, SystemInfo.BuildOf(SystemInfo.MsiVersion(f)));
            }
            catch (Exception e) { Log.W("Paket okunamadı: " + e.Message); }
            SortForInstall(res);
            return res;
        }

        // Bu exe kurulu kopyadan yeni mi? (WDTF kuruluyken kurulum ekranı çıkmaz; güncelleme buradan yapılır)
        public static bool UpdateAvailable
        {
            get
            {
                try
                {
                    if (RunningInstalled || !File.Exists(InstalledExe) || !SimBattery.IsInstalled()) return false;
                    return new Version(FileVersionInfo.GetVersionInfo(InstalledExe).FileVersion) < Assembly.GetExecutingAssembly().GetName().Version;
                }
                catch { return false; }
            }
        }

        // Kurulu exe elle değiştirildiyse eski sürümden kalan kısayol açıklamasını ve sürüm kaydını düzeltir.
        public static void UpgradeInstalled()
        {
            if (!RunningInstalled) return;
            foreach (var lnk in new[] { StartLnk, DesktopLnk })
                if (File.Exists(lnk) && ShortcutDescription(lnk) != LnkDescription) Shortcut(lnk, InstalledExe);
            try
            {
                using (var k = Registry.LocalMachine.OpenSubKey(UninstKey, true))
                    if (k != null && (k.GetValue("DisplayVersion") as string) != Theme.Version) k.SetValue("DisplayVersion", Theme.Version);
            }
            catch (Exception e) { Log.W("Sürüm kaydı güncellenemedi: " + e.Message); }
        }

        // Programı Program Files'a kopyalar, kısayolları ve "Uygulamalar" kaydını oluşturur.
        // Güncellemede kullanıcının sildiği kısayollar geri getirilmez.
        public static string InstallSelf(bool update = false)
        {
            Directory.CreateDirectory(InstallDir);
            if (!RunningInstalled) File.Copy(Application.ExecutablePath, InstalledExe, true);
            string exe = InstalledExe;
            foreach (var lnk in new[] { StartLnk, DesktopLnk })
                if (!update || File.Exists(lnk)) Shortcut(lnk, exe);
            using (var k = Registry.LocalMachine.CreateSubKey(UninstKey))
            {
                k.SetValue("DisplayName", "zAlixoBattery");
                k.SetValue("DisplayVersion", Theme.Version);
                k.SetValue("Publisher", "zAlixo");
                k.SetValue("DisplayIcon", exe);
                k.SetValue("InstallLocation", InstallDir);
                k.SetValue("UninstallString", "\"" + exe + "\" /uninstall");
                k.SetValue("NoModify", 1, RegistryValueKind.DWord);
                k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
            }
            if (Settings.AutoStart) Safety.SetAutoStart(true, exe);
            Safety.UpgradeTasks();
            Log.W("Uygulama " + (update ? "güncellendi" : "kuruldu") + " (v" + Theme.Version + "): " + exe);
            return exe;
        }

        private const string LnkDescription = "zAlixoBattery";

        private static string ShortcutDescription(string lnk)
        {
            try
            {
                object sh = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
                return Com.Get(Com.Call(sh, "CreateShortcut", lnk), "Description") as string;
            }
            catch { return null; }
        }

        private static void Shortcut(string lnk, string target)
        {
            try
            {
                object sh = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
                object sc = Com.Call(sh, "CreateShortcut", lnk);
                Type t = sc.GetType();
                t.InvokeMember("TargetPath", BindingFlags.SetProperty, null, sc, new object[] { target });
                t.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, sc, new object[] { Path.GetDirectoryName(target) });
                t.InvokeMember("Description", BindingFlags.SetProperty, null, sc, new object[] { LnkDescription });
                Com.Call(sc, "Save");
            }
            catch (Exception e) { Log.W("Kısayol oluşturulamadı: " + e.Message); }
        }

        public static void UninstallWdtf()
        {
            var prods = SystemInfo.WdtfProducts();
            prods.Sort(delegate (SystemInfo.Installed a, SystemInfo.Installed b)
            {
                int ka = a.Name.IndexOf("Content", StringComparison.OrdinalIgnoreCase) >= 0 ? 1 : 0;
                int kb = b.Name.IndexOf("Content", StringComparison.OrdinalIgnoreCase) >= 0 ? 1 : 0;
                return ka - kb;
            });
            foreach (var p in prods)
            {
                if (!p.Code.StartsWith("{")) continue;
                int rc = Safety.Run("msiexec.exe", "/x " + p.Code + " /passive /norestart /l*v+ \"" + Log.File("wdtf-kaldirma.log") + "\"");
                Log.W("Kaldırma " + p.Name + " -> " + rc);
            }
        }

        // Ayarlar → Uygulamalar → zAlixoBattery → Kaldır
        // WDTF kaldırılınca sürücü deposunda kalan simbatt/battbus paketlerini ve hayalet SimBatt aygıtlarını siler.
        public static void RemoveBatteryDrivers()
        {
            SimBattery.RemoveOrphans();
            try
            {
                var psi = new ProcessStartInfo("pnputil.exe", "/enum-drivers") { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true };
                string outp;
                using (var p = Process.Start(psi)) { outp = p.StandardOutput.ReadToEnd(); p.WaitForExit(30000); }
                string cur = null;
                foreach (var raw in outp.Split('\n'))
                {
                    string line = raw.Trim();
                    int c = line.IndexOf(':');
                    if (c < 0) continue;
                    string val = line.Substring(c + 1).Trim();
                    if (val.StartsWith("oem", StringComparison.OrdinalIgnoreCase) && val.EndsWith(".inf", StringComparison.OrdinalIgnoreCase)) cur = val;
                    else if (cur != null && (val.Equals("simbatt.inf", StringComparison.OrdinalIgnoreCase) || val.Equals("battbus.inf", StringComparison.OrdinalIgnoreCase)))
                    {
                        int rc = Safety.Run("pnputil.exe", "/delete-driver " + cur + " /uninstall /force");
                        Log.W("Sürücü paketi silindi (" + rc + "): " + cur + " = " + val);
                        cur = null;
                    }
                }
            }
            catch (Exception e) { Log.W("RemoveBatteryDrivers hata: " + e.Message); }
        }

        public static int UninstallMode()
        {
            if (!DarkDialog.Ask(null, "zAlixoBattery kaldırılsın mı?",
                "Sanal pil kapatılacak, otomatik açılış ve geri dönüş görevleri silinecek; WDTF bileşenleri ve zAlixoBattery bilgisayardan kaldırılacak.",
                "Kaldır", "Vazgeç", true)) return 1;
            Log.W("/uninstall başladı");
            bool sim; int real;
            SystemInfo.Batteries(out sim, out real);
            if (sim && SimBattery.IsInstalled())
            {
                Exception e = new StaWorker().RunSync(new SimBattery().SwitchToReal, 30000);
                if (e != null) Log.W("Kaldırmada geri dönüş hatası: " + e.Message);
            }
            Safety.Disarm();
            Safety.SetAutoStart(false);
            // arka planda çalışan kopyayı kapat (sanal pil yukarıda zaten kapatıldı)
            foreach (var pr in Process.GetProcessesByName("zAlixoBattery"))
                try { if (pr.Id != Process.GetCurrentProcess().Id) { pr.Kill(); pr.WaitForExit(5000); } } catch { }
            UninstallWdtf();
            RemoveBatteryDrivers();
            try { File.Delete(StartLnk); } catch { }
            try { File.Delete(DesktopLnk); } catch { }
            try { Registry.LocalMachine.DeleteSubKeyTree(UninstKey, false); } catch { }
            try
            {
                // timeout pencere olmadan çalışmaz; ping ile bekle
                Process.Start(new ProcessStartInfo("cmd.exe", "/c ping -n 5 127.0.0.1 >nul & rmdir /s /q \"" + InstallDir + "\"")
                { CreateNoWindow = true, UseShellExecute = false, WorkingDirectory = Path.GetTempPath() });
            }
            catch { }
            DarkDialog.Info(null, "Kaldırıldı", "zAlixoBattery ve WDTF kaldırıldı. Lütfen bilgisayarı yeniden başlatın.");
            return 0;
        }
    }

    // ═════════════════════════════ Kontroller ═════════════════════════════
    class Smooth : Control
    {
        public Smooth()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint |
                     ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Theme.Card; ForeColor = Theme.Text;
        }
        protected Color Under { get { return Parent is Form ? Theme.Bg : Theme.Card; } }
        // Odak çerçevesi yalnızca klavyeyle gezinirken görünür
        protected bool KbFocus { get { return Focused && ShowFocusCues; } }
        protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); Invalidate(); }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
    }

    sealed class Card : Smooth
    {
        public string Title = "", Subtitle = "";
        public int DividerY;
        public Card() { BackColor = Theme.Card; }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; Theme.Smooth(g); g.Clear(Theme.Bg);
            float r = Theme.Pf(16);
            var rc = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            using (var p = Theme.Round(rc, r))
            {
                using (var b = new SolidBrush(Theme.Card)) g.FillPath(b, p);
                using (var pen = new Pen(Theme.Border)) g.DrawPath(pen, p);
            }
            using (var pen = new Pen(Color.FromArgb(12, 255, 255, 255))) g.DrawLine(pen, r, 1.5f, Width - r, 1.5f);
            float x = Theme.Pf(20);
            if (Title.Length > 0)
                Theme.Text2(g, Title, Theme.F(11f, FontStyle.Regular, true), Theme.Text, new RectangleF(x, Theme.Pf(16), Width - 2 * x - Theme.Pf(64), Theme.Pf(24)), StringAlignment.Near, StringAlignment.Center);
            if (Subtitle.Length > 0)
                Theme.Text2(g, Subtitle, Theme.F(9f), Theme.Muted, new RectangleF(x, Theme.Pf(40), Width - 2 * x - Theme.Pf(64), Theme.Pf(20)), StringAlignment.Near, StringAlignment.Center);
            if (DividerY > 0)
                using (var pen = new Pen(Theme.Border)) g.DrawLine(pen, x, DividerY, Width - x, DividerY);
        }
        public void Repaint() { Invalidate(); }
    }

    // Küçük durum etiketleri
    sealed class ChipRow : Smooth
    {
        public sealed class Chip { public string Text, Short, Tip; public Color Dot; public bool Alert; }
        public readonly List<Chip> Chips = new List<Chip>();
        private readonly ToolTip _tip = new ToolTip();
        private string _lastTip;
        public ChipRow() { BackColor = Theme.Bg; Height = Theme.P(26); }
        public void Set(params Chip[] c) { Chips.Clear(); Chips.AddRange(c); Invalidate(); }
        private Font Fnt { get { return Theme.F(9f); } }

        private List<RectangleF> Rects(Graphics g, out bool shortLabels)
        {
            float gap = Theme.Pf(8);
            shortLabels = false;
            for (int pass = 0; pass < 2; pass++)
            {
                var list = new List<RectangleF>(); float total = 0;
                foreach (var c in Chips)
                {
                    string t = pass == 1 && c.Short != null ? c.Short : c.Text;
                    float w = g.MeasureString(t, Fnt).Width + Theme.Pf(30);
                    list.Add(new RectangleF(0, 0, w, Height - 1)); total += w;
                }
                total += gap * Math.Max(0, Chips.Count - 1);
                if (total <= Width || pass == 1)
                {
                    shortLabels = pass == 1;
                    float x = Math.Max(0, (Width - total) / 2f);
                    for (int i = 0; i < list.Count; i++) { var r = list[i]; r.X = x; list[i] = r; x += r.Width + gap; }
                    return list;
                }
            }
            return new List<RectangleF>();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            string tip = null; bool sh;
            using (var g = CreateGraphics())
            {
                var rs = Rects(g, out sh);
                for (int i = 0; i < rs.Count; i++) if (rs[i].Contains(e.Location)) tip = Chips[i].Tip;
            }
            if (tip != _lastTip) { _lastTip = tip; _tip.SetToolTip(this, tip ?? ""); }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; Theme.Smooth(g); g.Clear(Theme.Bg);
            bool sh; var rs = Rects(g, out sh);
            for (int i = 0; i < rs.Count; i++)
            {
                var r = rs[i]; var c = Chips[i];
                using (var p = Theme.Round(r, r.Height / 2))
                {
                    using (var b = new SolidBrush(c.Alert ? Theme.Mix(Theme.Card, c.Dot, 0.14f) : Theme.Card)) g.FillPath(b, p);
                    if (c.Alert) using (var pen = new Pen(Color.FromArgb(110, c.Dot))) g.DrawPath(pen, p);
                }
                float d = Theme.Pf(6);
                using (var b = new SolidBrush(c.Dot)) g.FillEllipse(b, r.X + Theme.Pf(12), r.Y + r.Height / 2 - d / 2, d, d);
                string t = sh && c.Short != null ? c.Short : c.Text;
                Theme.Text2(g, t, Fnt, c.Alert ? Theme.Text : Theme.Mix(Theme.Muted, Theme.Text, 0.4f),
                    new RectangleF(r.X + Theme.Pf(23), r.Y, r.Width - Theme.Pf(27), r.Height), StringAlignment.Near, StringAlignment.Center);
            }
        }
    }

    // Kurulum adımları: numaralı daireler + başlık + açıklama
    sealed class StepList : Smooth
    {
        public sealed class Step { public string Title, Sub; public bool SubAccent; }
        public Step[] Steps = new Step[0];
        public int RightReserve; // ilk satırda sağdaki düğme için boşluk
        public float RowH { get { return Theme.Pf(48); } }
        public StepList() { }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; Theme.Smooth(g); g.Clear(Under);
            float d = Theme.Pf(22);
            for (int i = 0; i < Steps.Length; i++)
            {
                var s = Steps[i];
                float y = i * RowH, right = Width - (i == 0 ? RightReserve : 0);
                var circle = new RectangleF(0, y + Theme.Pf(2), d, d);
                using (var b = new SolidBrush(Theme.Mix(Theme.Card, Theme.Accent, 0.16f))) g.FillEllipse(b, circle);
                using (var pen = new Pen(Color.FromArgb(120, Theme.Accent))) g.DrawEllipse(pen, circle);
                Theme.Text2(g, (i + 1).ToString(), Theme.F(9f, FontStyle.Regular, true), Theme.Focus, circle, StringAlignment.Center, StringAlignment.Center);
                float tx = d + Theme.Pf(12);
                Theme.Text2(g, s.Title, Theme.F(10f, FontStyle.Regular, true), Theme.Text, new RectangleF(tx, y, right - tx, Theme.Pf(24)), StringAlignment.Near, StringAlignment.Center);
                if (!string.IsNullOrEmpty(s.Sub))
                    Theme.Text2(g, s.Sub, Theme.F(9f), s.SubAccent ? Theme.Accent : Theme.Muted, new RectangleF(tx, y + Theme.Pf(22), right - tx, Theme.Pf(20)), StringAlignment.Near, StringAlignment.Center);
            }
        }
    }

    sealed class Toggle : Smooth
    {
        private bool _on; private float _a; private readonly WinTimer _t = new WinTimer { Interval = 15 };
        public event EventHandler UserToggled;
        public Toggle()
        {
            Size = new Size(Theme.P(50), Theme.P(28)); Cursor = Cursors.Hand; TabStop = true;
            SetStyle(ControlStyles.Selectable, true);
            AccessibleRole = AccessibleRole.CheckButton;
            _t.Tick += delegate
            {
                float target = _on ? 1 : 0; _a += (target - _a) * 0.28f;
                if (Math.Abs(target - _a) < 0.01f || !Theme.Motion) { _a = target; _t.Stop(); }
                Invalidate();
            };
        }
        public bool Checked
        {
            get { return _on; }
            set { if (_on != value) { _on = value; AccessibleDescription = value ? "Açık" : "Kapalı"; _t.Start(); } }
        }
        private void Fire() { if (Enabled && UserToggled != null) UserToggled(this, EventArgs.Empty); }
        protected override void OnClick(EventArgs e) { base.OnClick(e); Focus(); Fire(); }
        protected override void OnKeyDown(KeyEventArgs e) { base.OnKeyDown(e); if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter) Fire(); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; Theme.Smooth(g); g.Clear(Under);
            var r = new RectangleF(Theme.Pf(2), Theme.Pf(2), Width - Theme.Pf(4), Height - Theme.Pf(4));
            Color c = Theme.Mix(Theme.Track, Theme.Accent, _a);
            using (var p = Theme.Round(r, r.Height / 2)) using (var b = new SolidBrush(Theme.Dim(c, Enabled))) g.FillPath(b, p);
            float pad = Theme.Pf(3), d = r.Height - 2 * pad, x = r.X + pad + (r.Width - d - 2 * pad) * _a;
            using (var b = new SolidBrush(Color.FromArgb(45, 0, 0, 0))) g.FillEllipse(b, x, r.Y + pad + 1, d, d);
            using (var b = new SolidBrush(Theme.Dim(Color.White, Enabled))) g.FillEllipse(b, x, r.Y + pad, d, d);
            if (KbFocus) Theme.FocusRing(g, new RectangleF(0, 0, Width, Height), Height / 2f);
        }
    }

    sealed class Segmented : Smooth
    {
        public string[] Items = new string[0];
        private int _sel, _hover = -1;
        public event EventHandler<int> UserSelected;
        public Segmented()
        {
            Height = Theme.P(40); Cursor = Cursors.Hand; TabStop = true; SetStyle(ControlStyles.Selectable, true);
            AccessibleRole = AccessibleRole.PageTabList;
        }
        public int Selected
        {
            get { return _sel; }
            set { if (_sel != value) { _sel = value; Invalidate(); } if (_sel < Items.Length) AccessibleDescription = Items[_sel]; }
        }
        private int Hit(int x) { return Items.Length == 0 ? -1 : Math.Min(Items.Length - 1, Math.Max(0, x * Items.Length / Math.Max(1, Width))); }
        private void Pick(int i) { if (Enabled && i >= 0 && i < Items.Length && i != _sel && UserSelected != null) UserSelected(this, i); }
        protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); int h = Hit(e.X); if (h != _hover) { _hover = h; Invalidate(); } }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hover = -1; Invalidate(); }
        protected override void OnMouseClick(MouseEventArgs e) { base.OnMouseClick(e); Focus(); Pick(Hit(e.X)); }
        protected override bool IsInputKey(Keys k) { return k == Keys.Left || k == Keys.Right || base.IsInputKey(k); }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Left) Pick(_sel - 1);
            if (e.KeyCode == Keys.Right) Pick(_sel + 1);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; Theme.Smooth(g); g.Clear(Under);
            var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            using (var p = Theme.Round(r, Theme.Pf(12)))
            {
                using (var b = new SolidBrush(Theme.Bg)) g.FillPath(b, p);
                using (var pen = new Pen(Theme.Mix(Theme.Bg, Theme.Border, 0.6f))) g.DrawPath(pen, p);
            }
            float pad = Theme.Pf(4), w = (r.Width - 2 * pad) / Math.Max(1, Items.Length);
            for (int i = 0; i < Items.Length; i++)
            {
                var cell = new RectangleF(r.X + pad + i * w, r.Y + pad, w, r.Height - 2 * pad);
                if (i == _sel)
                    using (var p = Theme.Round(cell, Theme.Pf(9))) using (var b = new SolidBrush(Theme.Dim(Theme.Accent, Enabled))) g.FillPath(b, p);
                else if (i == _hover && Enabled)
                    using (var p = Theme.Round(cell, Theme.Pf(9))) using (var b = new SolidBrush(Theme.Raised)) g.FillPath(b, p);
                Color tc = i == _sel ? (Enabled ? Theme.AccentFg : Theme.Mix(Theme.AccentFg, Theme.Card, 0.3f)) : Theme.Dim(Theme.Muted, Enabled);
                Theme.Text2(g, Items[i], Theme.F(9.5f, FontStyle.Regular, true), tc, cell, StringAlignment.Center, StringAlignment.Center);
            }
            if (KbFocus) Theme.FocusRing(g, r, Theme.Pf(12));
        }
    }

    sealed class Slider : Smooth
    {
        private int _v = 80; private bool _hover;
        public bool Dragging;
        public int Min = 1, Max = 100;
        public event EventHandler ValueChanged, Committed;
        public Slider()
        {
            Height = Theme.P(32); Cursor = Cursors.Hand; TabStop = true; SetStyle(ControlStyles.Selectable, true);
            AccessibleRole = AccessibleRole.Slider;
        }
        public int Value
        {
            get { return _v; }
            set
            {
                int n = Math.Max(Min, Math.Min(Max, value));
                if (n != _v) { _v = n; AccessibleDescription = "%" + n; Invalidate(); if (ValueChanged != null) ValueChanged(this, EventArgs.Empty); }
            }
        }
        private float X0 { get { return Theme.Pf(15); } }
        private float X1 { get { return Width - Theme.Pf(15); } }
        private void SetFromX(int x) { Value = (int)Math.Round(Min + (x - X0) / (X1 - X0) * (Max - Min)); }
        private void Commit() { if (Committed != null) Committed(this, EventArgs.Empty); }
        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); if (!Enabled) return; Focus(); Dragging = true; SetFromX(e.X); }
        protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); if (Dragging) SetFromX(e.X); if (!_hover) { _hover = true; Invalidate(); } }
        protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); if (Dragging) { Dragging = false; Invalidate(); Commit(); } }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hover = false; Invalidate(); }
        protected override bool IsInputKey(Keys k) { return k == Keys.Left || k == Keys.Right || k == Keys.Home || k == Keys.End || base.IsInputKey(k); }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            int step = e.Shift ? 10 : 1;
            if (e.KeyCode == Keys.Left) Value -= step;
            if (e.KeyCode == Keys.Right) Value += step;
            if (e.KeyCode == Keys.Home) Value = Min;
            if (e.KeyCode == Keys.End) Value = Max;
        }
        protected override void OnKeyUp(KeyEventArgs e)
        {
            base.OnKeyUp(e);
            if (e.KeyCode == Keys.Left || e.KeyCode == Keys.Right || e.KeyCode == Keys.Home || e.KeyCode == Keys.End) Commit();
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; Theme.Smooth(g); g.Clear(Under);
            float cy = Height / 2f, t = (float)(_v - Min) / (Max - Min), xv = X0 + (X1 - X0) * t, th = Theme.Pf(5);
            using (var p = Theme.Round(new RectangleF(X0, cy - th / 2, X1 - X0, th), th / 2)) using (var b = new SolidBrush(Theme.Track)) g.FillPath(b, p);
            if (xv > X0 + 1)
            {
                var fill = new RectangleF(X0, cy - th / 2, xv - X0, th);
                using (var p = Theme.Round(fill, th / 2)) using (var b = new SolidBrush(Theme.Dim(Theme.LevelColor(_v), Enabled))) g.FillPath(b, p);
            }
            float k = Theme.Pf((_hover || Dragging) && Enabled ? 20 : 18);
            if (Enabled && (Dragging || KbFocus))
            {
                float halo = Math.Min(Theme.Pf(15), Height / 2f - 1);
                using (var b = new SolidBrush(Color.FromArgb(KbFocus && !Dragging ? 70 : 45, KbFocus && !Dragging ? Theme.Focus : Theme.LevelColor(_v))))
                    g.FillEllipse(b, xv - halo, cy - halo, 2 * halo, 2 * halo);
            }
            using (var b = new SolidBrush(Color.FromArgb(60, 0, 0, 0))) g.FillEllipse(b, xv - k / 2, cy - k / 2 + Theme.Pf(1.5f), k, k);
            using (var b = new SolidBrush(Theme.Dim(Color.White, Enabled))) g.FillEllipse(b, xv - k / 2, cy - k / 2, k, k);
        }
    }

    enum BtnKind { Primary, Secondary, Ghost, Chip }

    sealed class Btn : Smooth
    {
        public BtnKind Kind = BtnKind.Secondary;
        public bool Active, Danger;
        private bool _hover, _down;
        public Btn()
        {
            Height = Theme.P(36); Cursor = Cursors.Hand; TabStop = true; SetStyle(ControlStyles.Selectable, true);
            Font = Theme.F(9.5f, FontStyle.Regular, true); AccessibleRole = AccessibleRole.PushButton;
        }
        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); _hover = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hover = _down = false; Invalidate(); }
        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); _down = true; Invalidate(); }
        protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); _down = false; Invalidate(); }
        protected override void OnTextChanged(EventArgs e) { base.OnTextChanged(e); AccessibleName = Text; Invalidate(); }
        protected override void OnKeyDown(KeyEventArgs e) { base.OnKeyDown(e); if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter) OnClick(EventArgs.Empty); }
        protected override void OnClick(EventArgs e) { if (Enabled) base.OnClick(e); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; Theme.Smooth(g); g.Clear(Under);
            var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            float rad = Kind == BtnKind.Chip ? Theme.Pf(8) : Height / 2f;
            Color text = Theme.Text;
            using (var p = Theme.Round(r, rad))
            {
                switch (Kind)
                {
                    case BtnKind.Primary:
                        {
                            Color a = Theme.Accent, b2 = Theme.Accent2;
                            if (_hover) { a = Theme.Mix(a, Color.White, 0.1f); b2 = Theme.Mix(b2, Color.White, 0.1f); }
                            if (_down) { a = Theme.Mix(a, Color.Black, 0.12f); b2 = Theme.Mix(b2, Color.Black, 0.12f); }
                            using (var b = new LinearGradientBrush(r, Theme.Dim(a, Enabled), Theme.Dim(b2, Enabled), 0f)) g.FillPath(b, p);
                            text = Enabled ? Theme.AccentFg : Theme.Mix(Theme.AccentFg, Theme.Card, 0.3f);
                            break;
                        }
                    case BtnKind.Ghost:
                        if (_hover && Enabled) using (var b = new SolidBrush(Theme.Raised)) g.FillPath(b, p);
                        text = !Enabled ? Theme.Dim(Theme.Faint, false) : _hover ? (Danger ? Theme.Red : Theme.Accent) : Theme.Faint;
                        break;
                    case BtnKind.Chip:
                        {
                            Color fill = Active ? Theme.Mix(Theme.Card, Theme.Accent, 0.16f) : (_hover && Enabled ? Theme.Raised : Theme.Mix(Theme.Card, Theme.Raised, 0.55f));
                            Color line = Active ? Theme.Accent : Theme.Border;
                            using (var b = new SolidBrush(Theme.Dim(fill, Enabled))) g.FillPath(b, p);
                            using (var pen = new Pen(Theme.Dim(line, Enabled))) g.DrawPath(pen, p);
                            text = Theme.Dim(Theme.Text, Enabled);
                            break;
                        }
                    default:
                        {
                            Color fill = _hover && Enabled ? Theme.Raised : Theme.Mix(Theme.Card, Theme.Raised, 0.55f);
                            using (var b = new SolidBrush(Theme.Dim(fill, Enabled))) g.FillPath(b, p);
                            using (var pen = new Pen(Theme.Dim(Theme.Border, Enabled))) g.DrawPath(pen, p);
                            text = Theme.Dim(Theme.Text, Enabled);
                            break;
                        }
                }
            }
            Theme.Text2(g, Text, Font, text, r, StringAlignment.Center, StringAlignment.Center);
            if (KbFocus && Enabled) Theme.FocusRing(g, r, rad);
        }
    }

    sealed class StatusRow : Smooth
    {
        public string Label = "", Value = "";
        public Color Dot = Theme.Green;
        public StatusRow() { Height = Theme.P(26); }
        public void Set(string value, Color dot) { if (value != Value || dot != Dot) { Value = value; Dot = dot; AccessibleName = Label + ": " + value; Invalidate(); } }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; Theme.Smooth(g); g.Clear(Under);
            var f = Theme.F(9.5f); var fb = Theme.F(9.5f, FontStyle.Regular, true);
            SizeF vs = g.MeasureString(Value, fb);
            float vx = Width - vs.Width, cy = Height / 2f, d = Theme.Pf(6);
            Theme.Text2(g, Label, f, Theme.Muted, new RectangleF(0, 0, vx - Theme.Pf(30), Height), StringAlignment.Near, StringAlignment.Center);
            Theme.Text2(g, Value, fb, Theme.Text, new RectangleF(vx, 0, vs.Width + 2, Height), StringAlignment.Near, StringAlignment.Center);
            using (var b = new SolidBrush(Dot)) g.FillEllipse(b, vx - Theme.Pf(14), cy - d / 2, d, d);
        }
    }

    // Üstteki durum şeridi
    sealed class Banner : Smooth
    {
        public string Message = "", Action = "";
        public Color Tint = Theme.Accent;
        public event EventHandler ActionClick;
        private bool _hoverBtn;
        public Banner()
        {
            Height = Theme.P(44); TabStop = true; SetStyle(ControlStyles.Selectable, true);
            AccessibleRole = AccessibleRole.PushButton;
        }
        private RectangleF BtnRect()
        {
            if (Action.Length == 0) return RectangleF.Empty;
            float w;
            using (var g = CreateGraphics()) w = g.MeasureString(Action, Theme.F(9f, FontStyle.Regular, true)).Width + Theme.Pf(26);
            float h = Theme.Pf(32);
            return new RectangleF(Width - w - Theme.Pf(6), (Height - h) / 2f, w, h);
        }
        private void Fire() { if (Enabled && ActionClick != null) ActionClick(this, EventArgs.Empty); }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            bool h = BtnRect().Contains(e.Location);
            if (h != _hoverBtn) { _hoverBtn = h; Cursor = h && Enabled ? Cursors.Hand : Cursors.Default; Invalidate(); }
        }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hoverBtn = false; Invalidate(); }
        protected override void OnMouseClick(MouseEventArgs e) { base.OnMouseClick(e); if (BtnRect().Contains(e.Location)) Fire(); }
        protected override void OnKeyDown(KeyEventArgs e) { base.OnKeyDown(e); if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter) Fire(); }
        protected override void OnPaint(PaintEventArgs e)
        {
            AccessibleName = Message + " — " + Action;
            var g = e.Graphics; Theme.Smooth(g); g.Clear(Theme.Bg);
            var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            using (var p = Theme.Round(r, Theme.Pf(10)))
            {
                using (var b = new SolidBrush(Theme.Mix(Theme.Bg, Tint, 0.09f))) g.FillPath(b, p);
                using (var pen = new Pen(Color.FromArgb(70, Tint))) g.DrawPath(pen, p);
            }
            float d = Theme.Pf(7), x = Theme.Pf(14);
            using (var b = new SolidBrush(Tint)) g.FillEllipse(b, x, Height / 2f - d / 2, d, d);
            var br = BtnRect();
            float tx = x + d + Theme.Pf(10);
            float tw = (br.IsEmpty ? Width - Theme.Pf(12) : br.X - Theme.Pf(8)) - tx;
            Theme.Text2(g, Message, Theme.F(9.5f, FontStyle.Regular, true), Theme.Text, new RectangleF(tx, 0, tw, Height), StringAlignment.Near, StringAlignment.Center);
            if (!br.IsEmpty)
            {
                Color c = Theme.Dim(Tint, Enabled);
                using (var p = Theme.Round(br, br.Height / 2))
                {
                    if (_hoverBtn && Enabled) using (var b = new SolidBrush(Color.FromArgb(40, Tint))) g.FillPath(b, p);
                    using (var pen = new Pen(c, Theme.Pf(1.2f))) g.DrawPath(pen, p);
                }
                Theme.Text2(g, Action, Theme.F(9f, FontStyle.Regular, true), Enabled ? Theme.Mix(Tint, Color.White, 0.35f) : c, br, StringAlignment.Center, StringAlignment.Center);
                if (KbFocus && Enabled) Theme.FocusRing(g, RectangleF.Inflate(br, Theme.Pf(3), Theme.Pf(3)), br.Height / 2 + Theme.Pf(3));
            }
        }
    }

    // Kısa süreli bildirim
    sealed class Toast : Smooth
    {
        private string _msg = ""; private Color _tint = Theme.Green; private float _a; private int _life;
        private readonly WinTimer _t = new WinTimer { Interval = 16 };
        public Toast()
        {
            Visible = false; Height = Theme.P(38);
            _t.Tick += delegate
            {
                _life -= 16;
                _a = !Theme.Motion ? (_life > 0 ? 1 : 0) : _life > 300 ? Math.Min(1, _a + 0.12f) : Math.Max(0, _life / 300f);
                if (_life <= 0) { _t.Stop(); Visible = false; }
                Invalidate();
            };
        }
        public void Show(string msg, Color tint)
        {
            _msg = msg; _tint = tint; _life = 2800; _a = 0;
            using (var g = CreateGraphics()) Width = (int)(g.MeasureString(msg, Theme.F(9.5f, FontStyle.Regular, true)).Width + Theme.Pf(56));
            if (Parent != null) Left = (Parent.ClientSize.Width - Width) / 2;
            Visible = true; BringToFront(); _t.Start();
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; Theme.Smooth(g); g.Clear(Theme.Bg);
            var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            Color bg = Theme.Mix(Theme.Bg, Theme.Mix(Theme.Raised, _tint, 0.16f), _a);
            using (var p = Theme.Round(r, r.Height / 2))
            {
                using (var b = new SolidBrush(bg)) g.FillPath(b, p);
                using (var pen = new Pen(Theme.Mix(Theme.Bg, _tint, _a * 0.6f))) g.DrawPath(pen, p);
            }
            float d = Theme.Pf(7);
            using (var b = new SolidBrush(Theme.Mix(Theme.Bg, _tint, _a))) g.FillEllipse(b, Theme.Pf(16), Height / 2f - d / 2, d, d);
            Theme.Text2(g, _msg, Theme.F(9.5f, FontStyle.Regular, true), Theme.Mix(Theme.Bg, Theme.Text, _a),
                new RectangleF(Theme.Pf(32), 0, Width - Theme.Pf(44), Height), StringAlignment.Near, StringAlignment.Center);
        }
    }

    // Büyük pil görseli. Zamanlayıcı yalnızca animasyon gerektiğinde çalışır.
    sealed class BatteryView : Smooth
    {
        private float _shown = -1, _target, _pulse, _spin;
        private bool _known = true, _charging, _virtual, _busy;
        private string _line = "";
        private readonly WinTimer _t = new WinTimer { Interval = 16 };
        private const float PulseStep = (float)(Math.PI * 2 / (2500.0 / 16)); // 2.5 sn'lik nefes

        public BatteryView()
        {
            BackColor = Theme.Bg; AccessibleRole = AccessibleRole.StaticText;
            _t.Tick += delegate
            {
                bool settled = true;
                if (Math.Abs(_target - _shown) > 0.05f && Theme.Motion) { _shown += (_target - _shown) * 0.18f; settled = false; }
                else _shown = _target;
                if (_charging && Theme.Motion) { _pulse = (_pulse + PulseStep) % (float)(Math.PI * 2); settled = false; }
                if (_busy) { _spin = (_spin + 7) % 360; settled = false; }
                Invalidate();
                if (settled) _t.Stop();
            };
        }
        private void Wake() { if (!_t.Enabled) _t.Start(); Invalidate(); }

        public float Percent
        {
            set
            {
                float v = Math.Max(0, Math.Min(100, value));
                if (_shown < 0) { _shown = _target = v; Invalidate(); return; }   // ilk değer animasyonsuz
                if (v != _target) { _target = v; Wake(); }
            }
        }
        public bool Known { set { if (_known != value) { _known = value; Invalidate(); } } }
        public bool Charging { set { if (_charging != value) { _charging = value; Wake(); } } }
        public bool Virtual { set { if (_virtual != value) { _virtual = value; Invalidate(); } } }
        public bool Busy { set { if (_busy != value) { _busy = value; Wake(); } } }
        public string Line { set { if (_line != value) { _line = value; Invalidate(); } } }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; Theme.Smooth(g); g.Clear(Theme.Bg);
            float s = Theme.S, shown = Math.Max(0, _shown);
            Color lvl = _known ? Theme.LevelColor(shown) : Theme.Muted;
            AccessibleName = "Pil %" + (int)Math.Round(_target) + ", " + _line;

            // rozet
            string badge = _virtual ? "SANAL PİL" : "GERÇEK PİL";
            var bf = Theme.F(8f, FontStyle.Bold);
            SizeF bs = g.MeasureString(badge, bf);
            var brc = new RectangleF((Width - bs.Width - 22 * s) / 2f, 0, bs.Width + 22 * s, 22 * s);
            using (var p = Theme.Round(brc, brc.Height / 2))
            {
                if (_virtual) using (var b = new LinearGradientBrush(brc, Theme.Accent, Theme.Accent2, 0f)) g.FillPath(b, p);
                else { using (var b = new SolidBrush(Theme.Raised)) g.FillPath(b, p); using (var pen = new Pen(Theme.Border)) g.DrawPath(pen, p); }
            }
            Theme.Text2(g, badge, bf, _virtual ? Theme.AccentFg : Theme.Muted, brc, StringAlignment.Center, StringAlignment.Center);

            // hale (dinlenirken çok hafif, şarjda yavaşça nefes alır)
            float bw = 164 * s, bh = 78 * s, bx = (Width - bw) / 2f - 5 * s, by = 38 * s;
            var glow = new RectangleF(Width / 2f - 150 * s, by - 34 * s, 300 * s, bh + 68 * s);
            using (var gp = new GraphicsPath())
            {
                gp.AddEllipse(glow);
                using (var pb = new PathGradientBrush(gp))
                {
                    int a = _charging ? 22 + (int)(8 * Math.Sin(_pulse)) : 16;
                    pb.CenterColor = Color.FromArgb(a, lvl);
                    pb.SurroundColors = new[] { Color.FromArgb(0, lvl) };
                    g.FillPath(pb, gp);
                }
            }

            // gövde + kutup başı
            var body = new RectangleF(bx, by, bw, bh);
            Color frame = Theme.Mix(Theme.Border, Theme.Text, 0.3f);
            using (var p = Theme.Round(body, 17 * s)) using (var pen = new Pen(frame, 2f * s)) g.DrawPath(pen, p);
            var cap = new RectangleF(body.Right + 4 * s, by + bh / 2 - 13 * s, 7 * s, 26 * s);
            using (var p = Theme.Round(cap, 3.5f * s)) using (var b = new SolidBrush(frame)) g.FillPath(b, p);

            // dolgu: tek, kesintisiz dikey geçiş
            var inner = RectangleF.Inflate(body, -6 * s, -6 * s);
            float fw = inner.Width * (shown / 100f);
            if (fw > 2)
            {
                var fill = new RectangleF(inner.X, inner.Y, fw, inner.Height);
                Color top, bottom;
                if (lvl == Theme.Green) { top = Color.FromArgb(75, 222, 170); bottom = Color.FromArgb(32, 170, 125); }
                else { top = Theme.Mix(lvl, Color.White, 0.15f); bottom = Theme.Mix(lvl, Color.Black, 0.2f); }
                using (var p = Theme.Round(fill, 11 * s))
                using (var b = new LinearGradientBrush(new RectangleF(inner.X, inner.Y - 1, inner.Width, inner.Height + 2), top, bottom, 90f))
                    g.FillPath(b, p);
            }

            if (_charging)
            {
                float cx = body.X + body.Width / 2, cy = body.Y + body.Height / 2;
                var bolt = new[] {
                    new PointF(cx + 4*s, cy - 24*s), new PointF(cx - 11*s, cy + 4*s), new PointF(cx - 1*s, cy + 4*s),
                    new PointF(cx - 4*s, cy + 24*s), new PointF(cx + 11*s, cy - 4*s), new PointF(cx + 1*s, cy - 4*s) };
                using (var b = new SolidBrush(Color.FromArgb(245, 255, 255, 255))) g.FillPolygon(b, bolt);
                using (var pen = new Pen(Color.FromArgb(45, 0, 0, 0), 1f * s) { LineJoin = LineJoin.Round }) g.DrawPolygon(pen, bolt);
            }

            if (_busy)
            {
                float sr = 10 * s;
                var sp = new RectangleF(body.Right + 22 * s, by + bh / 2 - sr, 2 * sr, 2 * sr);
                using (var pen = new Pen(Theme.Track, 2.2f * s)) g.DrawEllipse(pen, sp);
                using (var pen = new Pen(Theme.Accent, 2.2f * s) { StartCap = LineCap.Round, EndCap = LineCap.Round }) g.DrawArc(pen, sp, _spin, 100);
            }

            // yüzde: Türkçe yazım "%64", taban çizgileri hizalı
            string num = _known ? ((int)Math.Round(shown)).ToString() : "--";
            var fNum = Theme.F(30f, FontStyle.Bold); var fPct = Theme.F(15f, FontStyle.Regular, true);
            SizeF sNum = Theme.Measure(g, num, fNum), sPct = Theme.Measure(g, "%", fPct);
            float gap = 3 * s, total = sPct.Width + gap + sNum.Width, x = (Width - total) / 2f, top0 = by + bh + 14 * s;
            float baseLine = top0 + Theme.Ascent(g, fNum);
            using (var sf = new StringFormat(StringFormat.GenericTypographic))
            {
                using (var b = new SolidBrush(Theme.Muted)) g.DrawString("%", fPct, b, x, baseLine - Theme.Ascent(g, fPct), sf);
                using (var b = new SolidBrush(Theme.Text)) g.DrawString(num, fNum, b, x + sPct.Width + gap, top0, sf);
            }
            float lineY = top0 + sNum.Height + 6 * s;
            Theme.Text2(g, _line, Theme.F(9f), Theme.Muted, new RectangleF(0, lineY, Width, 20 * s), StringAlignment.Center, StringAlignment.Center);
        }
    }

    // ═════════════════════════════ Koyu diyalog ═════════════════════════════
    sealed class DarkDialog : Form
    {
        public static bool Ask(IWin32Window o, string title, string msg, string yes, string no, bool danger)
        { using (var d = new DarkDialog(title, msg, yes, no, danger)) return d.ShowDialog(o) == DialogResult.Yes; }
        public static void Info(IWin32Window o, string title, string msg)
        { using (var d = new DarkDialog(title, msg, "Tamam", null, false)) d.ShowDialog(o); }

        private DarkDialog(string title, string msg, string yes, string no, bool danger)
        {
            Text = "zAlixoBattery"; FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = false;
            ShowInTaskbar = false; StartPosition = FormStartPosition.CenterParent; AutoScaleMode = AutoScaleMode.None;
            BackColor = Theme.Card; ForeColor = Theme.Text;
            int w = Theme.P(440), m = Theme.P(26);
            var lt = new Label { Text = title, Font = Theme.F(13f, FontStyle.Regular, true), ForeColor = danger ? Theme.Amber : Theme.Text, AutoSize = false, Location = new Point(m, Theme.P(22)), Size = new Size(w - 2 * m, Theme.P(30)), BackColor = Theme.Card };
            var lm = new Label { Text = msg, Font = Theme.F(9.5f), ForeColor = Theme.Muted, AutoSize = false, Location = new Point(m, Theme.P(60)), BackColor = Theme.Card };
            lm.Size = new Size(w - 2 * m, lm.GetPreferredSize(new Size(w - 2 * m, 0)).Height);
            Controls.Add(lt); Controls.Add(lm);
            int by = lm.Bottom + Theme.P(24), bw = Theme.P(150);
            var ok = new Btn { Text = yes, Kind = BtnKind.Primary, Width = bw, Location = new Point(w - m - bw, by) };
            ok.BackColor = Theme.Card;
            ok.Click += delegate { DialogResult = DialogResult.Yes; };
            Controls.Add(ok);
            if (no != null)
            {
                var c = new Btn { Text = no, Kind = BtnKind.Secondary, Width = Theme.P(120), Location = new Point(w - m - bw - Theme.P(10) - Theme.P(120), by) };
                c.Click += delegate { DialogResult = DialogResult.No; };
                Controls.Add(c);
                CancelButton = null;
            }
            ClientSize = new Size(w, by + ok.Height + Theme.P(24));
            Shown += delegate { ok.Focus(); };
        }
        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Native.DarkTitleBar(Handle); }
        protected override void OnPaintBackground(PaintEventArgs e) { e.Graphics.Clear(Theme.Card); }
    }

    // ═════════════════════════════ Ana pencere ═════════════════════════════
    sealed class MainForm : Form
    {
        private const string Recovery =
            "Bilgisayar mavi ekran verir ya da açılmazsa:\n\n" +
            "1) Windows 2–3 kez açılamazsa \"Otomatik Onarım\" ekranı gelir. Lenovo'da kapalıyken yandaki Novo deliğine iğneyle basarak da açabilirsiniz.\n" +
            "2) Gelişmiş seçenekler → Sorun Gider → Gelişmiş seçenekler → Sistem Geri Yükleme → \"zAlixoBattery\" noktasını seçin.\n" +
            "3) Olmazsa: Başlangıç Ayarları → Güvenli Mod. Orada Ayarlar → Uygulamalar'dan \"WDTF\" bileşenlerini kaldırın.\n\n" +
            "Windows açılabiliyorsa zAlixoBattery'nin açılış görevi sanal pili kendiliğinden kapatır.";

        private readonly StaWorker _worker = new StaWorker();
        private readonly SimBattery _sim = new SimBattery();

        // başlık
        private readonly Label _title = new Label();
        private readonly Label _ver = new Label();
        private readonly Btn _update = new Btn { Text = "Güncellemeleri denetle", Kind = BtnKind.Ghost };
        private bool _checking;
        private readonly Banner _banner = new Banner();
        private readonly BatteryView _battery = new BatteryView();

        // kurulum görünümü
        private readonly Card _setup = new Card { Title = "Kurulum gerekli", Subtitle = "Sanal pil için Microsoft'un WDTF bileşeni gerekiyor" };
        private readonly StepList _steps = new StepList();
        private readonly StatusRow _pOs = new StatusRow { Label = "Windows" };
        private readonly StatusRow _pSecure = new StatusRow { Label = "Secure Boot" };
        private readonly StatusRow _pHvci = new StatusRow { Label = "Bellek bütünlüğü (HVCI)" };
        private readonly StatusRow _pReboot = new StatusRow { Label = "Bekleyen yeniden başlatma" };
        private readonly Btn _install = new Btn { Text = "MSI dosyalarını seç ve kur", Kind = BtnKind.Primary };
        private readonly Btn _wdkLink = new Btn { Text = "WDK sayfasını aç", Kind = BtnKind.Chip };

        // kontrol görünümü
        private readonly ChipRow _chips = new ChipRow();
        private readonly Toggle _toggle = new Toggle();
        private readonly Label _hideLbl = new Label();
        private readonly Toggle _hideReal = new Toggle();
        private readonly Label _autoLbl = new Label();
        private readonly Toggle _auto = new Toggle();
        private readonly NotifyIcon _tray = new NotifyIcon();
        private ToolStripItem _miOff;
        private bool _desktop, _startHidden, _exiting;
        private List<string> _bundle = new List<string>();
        private int _bundleBuild;
        private string OffText { get { return _desktop ? "Sanal pili kapat" : "Gerçek pile dön"; } }
        private readonly Card _cSim = new Card { Title = "Sanal pil", Subtitle = "Windows'a ayarlanabilir bir pil gösterir" };
        private readonly Segmented _power = new Segmented { Items = new[] { "Prizde (AC)", "Pilde (DC)" } };
        private readonly Label _levelLbl = new Label();
        private readonly Label _levelVal = new Label();
        private readonly Slider _slider = new Slider();
        private readonly Btn[] _presets = new Btn[5];
        private static readonly int[] PresetValues = { 5, 25, 50, 75, 100 };
        // alt bilgi
        private readonly Btn _restore = new Btn { Text = "Geri yükleme noktası", Kind = BtnKind.Ghost };
        private readonly Btn _uninstall = new Btn { Text = "WDTF'yi kaldır", Kind = BtnKind.Ghost, Danger = true };
        private readonly Btn _guide = new Btn { Text = "Kurtarma rehberi", Kind = BtnKind.Ghost };
        private readonly Btn _logs = new Btn { Text = "Loglar", Kind = BtnKind.Ghost };
        private readonly Toast _toast = new Toast();

        private readonly WinTimer _timer = new WinTimer { Interval = 2000 };
        private readonly WinTimer _debounce = new WinTimer { Interval = 350 };

        private bool _simActive, _onAC, _wdtf, _busy, _known, _setupMode = true, _firstLayout = true;
        private int _pct, _realCount, _osBuild;
        private string _busyText = "";

        public MainForm(bool tray)
        {
            Settings.Load();
            _startHidden = tray;
            Text = "zAlixoBattery";
            FormBorderStyle = FormBorderStyle.FixedSingle; MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen; AutoScaleMode = AutoScaleMode.None;
            BackColor = Theme.Bg; ForeColor = Theme.Text; DoubleBuffered = true; KeyPreview = true;
            Icon = Theme.AppIcon(0);
            _osBuild = SystemInfo.OsBuild();
            _desktop = SystemInfo.IsDesktop();
            _bundle = AppInstall.BundleMsis(SystemInfo.BaseBuild(_osBuild), out _bundleBuild);
#if PREVIEW
            if (Program.Demo) _desktop = true;
#endif

            Lbl(_title, "zAlixoBattery", Theme.F(16f, FontStyle.Bold), Theme.Text, Theme.Bg);
            Lbl(_ver, "v" + Theme.Version, Theme.F(8.5f), Theme.Faint, Theme.Bg);
            Controls.Add(_title); Controls.Add(_ver);
            _update.Font = Theme.F(8.5f, FontStyle.Regular, true);
            _update.Click += delegate { CheckUpdate(); };
            Controls.Add(_update);
            _banner.ActionClick += delegate { DoSwitchToReal(); };
            Controls.Add(_banner);
            Controls.Add(_battery);

            // kurulum kartı
            _setup.Controls.Add(_steps);
            foreach (var r in new[] { _pOs, _pSecure, _pHvci, _pReboot }) _setup.Controls.Add(r);
            _install.Click += delegate { OnInstall(); };
            _wdkLink.Click += delegate { try { Process.Start("https://learn.microsoft.com/windows-hardware/drivers/download-the-wdk"); } catch { } };
            _setup.Controls.Add(_install); _setup.Controls.Add(_wdkLink);
            Controls.Add(_setup);

            Controls.Add(_chips);

            // sanal pil kartı
            _toggle.UserToggled += delegate { OnToggle(); };
            _cSim.Controls.Add(_toggle);
            Lbl(_hideLbl, "Gerçek pili gizle (önerilir)", Theme.F(9f), Theme.Muted, Theme.Card);
            _cSim.Controls.Add(_hideLbl);
            _hideReal.Checked = Settings.HideReal;
            _hideReal.UserToggled += delegate { _hideReal.Checked = !_hideReal.Checked; Settings.HideReal = _hideReal.Checked; Settings.Save(); };
            _cSim.Controls.Add(_hideReal);
            Lbl(_autoLbl, "Windows açılınca otomatik aç", Theme.F(9f), Theme.Muted, Theme.Card);
            _cSim.Controls.Add(_autoLbl);
            _auto.Checked = Settings.AutoStart && Safety.AutoStartExists();
            _auto.UserToggled += delegate { OnAutoStart(); };
            _cSim.Controls.Add(_auto);
            _slider.Value = Settings.Percent;
            _power.UserSelected += delegate (object s, int i) { OnPower(i); };
            _cSim.Controls.Add(_power);
            Lbl(_levelLbl, "Şarj seviyesi", Theme.F(9.5f), Theme.Muted, Theme.Card);
            Lbl(_levelVal, "%80", Theme.F(12f, FontStyle.Bold), Theme.Text, Theme.Card);
            _levelVal.TextAlign = ContentAlignment.MiddleRight;
            _cSim.Controls.Add(_levelLbl); _cSim.Controls.Add(_levelVal);
            _slider.ValueChanged += delegate { SliderUi(); };
            _slider.Committed += delegate { _debounce.Stop(); _debounce.Start(); };
            _cSim.Controls.Add(_slider);
            for (int i = 0; i < 5; i++)
            {
                int v = PresetValues[i];
                var b = new Btn { Text = "%" + v, Kind = BtnKind.Chip, Font = Theme.F(9f, FontStyle.Regular, true) };
                b.Click += delegate { _slider.Value = v; _debounce.Stop(); ApplyPercent(); };
                _presets[i] = b; _cSim.Controls.Add(b);
            }
            Controls.Add(_cSim);
            _debounce.Tick += delegate { _debounce.Stop(); ApplyPercent(); };

            // alt bilgi
            _restore.Click += delegate { MakeRestorePoint(false, null); };
            _uninstall.Click += delegate { OnUninstall(); };
            _guide.Click += delegate { DarkDialog.Info(this, "Kurtarma rehberi", Recovery); };
            _logs.Click += delegate { try { Directory.CreateDirectory(Log.Dir); Process.Start("explorer.exe", "\"" + Log.Dir + "\""); } catch { } };
            foreach (var b in new[] { _restore, _uninstall, _guide, _logs })
            {
                b.Font = Theme.F(8.5f, FontStyle.Regular, true);
                Controls.Add(b);
            }
            Lbl(_ver, "v" + Theme.Version, Theme.F(9f), Theme.Faint, Theme.Bg);
            _ver.TextAlign = ContentAlignment.MiddleRight;
            Controls.Add(_toast);

            // bildirim alanı simgesi
            _tray.Icon = Theme.AppIcon(SystemInformation.SmallIconSize.Width) ?? Icon ?? SystemIcons.Application;
            _tray.Text = "zAlixoBattery";
            var menu = new ContextMenuStrip();
            menu.Items.Add("zAlixoBattery'yi aç", null, delegate { ShowFromTray(); });
            _miOff = menu.Items.Add(OffText, null, delegate { DoSwitchToReal(); });
            menu.Items.Add("Güncellemeleri denetle", null, delegate { ShowFromTray(); CheckUpdate(); });
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Çıkış", null, delegate { ExitApp(); });
            menu.Opening += delegate { _miOff.Text = OffText; _miOff.Enabled = _simActive && !_busy; };
            _tray.ContextMenuStrip = menu;
            _tray.DoubleClick += delegate { ShowFromTray(); };
            _tray.Visible = true;

            _timer.Tick += delegate { if (!_busy) RefreshStatus(); };
            _timer.Start();
            RefreshStatus();

            if (tray)
            {
                var t = new WinTimer { Interval = 1500 };
                t.Tick += delegate { t.Stop(); t.Dispose(); AutoApply(); };
                t.Start();
            }
        }

        // ─────────── bildirim alanı ───────────
        protected override void SetVisibleCore(bool value)
        {
            if (_startHidden) { _startHidden = false; if (!IsHandleCreated) CreateHandle(); value = false; }
            base.SetVisibleCore(value);
        }

        private void ShowFromTray()
        {
            Show(); WindowState = FormWindowState.Normal; Activate(); RefreshStatus();
        }

        private void HideToTray()
        {
            Hide();
            _tray.ShowBalloonTip(3000, "zAlixoBattery arka planda", "Sanal pil açık kalıyor. Açmak için saatin yanındaki simgeye çift tıklayın.", ToolTipIcon.Info);
        }

        private void ExitApp()
        {
            if (_busy) return;
            if (_simActive && _wdtf)
            {
                Exception err = _worker.RunSync(_sim.SwitchToReal, 30000);
                if (err != null) Log.W("Çıkışta geri dönüş başarısız: " + Unwrap(err));
            }
            _exiting = true; _tray.Visible = false;
            Application.Exit();
        }

        // Oturum açılışında (/tray) sanal pili kayıtlı ayarlarla aç
        private void AutoApply()
        {
            RefreshStatus();
            if (!_wdtf || _simActive) return;
            bool hide = !_desktop && Settings.HideReal;
            int pct = Settings.Percent; bool ac = Settings.Ac;
            Log.W("Otomatik açılış: %" + pct + (ac ? " AC" : " DC"));
            RunWdtf("Sanal pil açılıyor", null, delegate { _sim.SwitchToVirtual(hide); _sim.Apply(ac, pct); },
                delegate { _tray.ShowBalloonTip(2500, "zAlixoBattery", "Sanal pil açıldı (%" + pct + ")", ToolTipIcon.Info); });
        }

        private void OnAutoStart()
        {
            bool on = !_auto.Checked;
            if (!Safety.SetAutoStart(on))
            {
                DarkDialog.Info(this, "Ayarlanamadı", "Görev Zamanlayıcı'ya kayıt eklenemedi. Ayrıntılar loglarda.");
                return;
            }
            _auto.Checked = on; Settings.AutoStart = on; Settings.Save();
            Toast(on ? "Oturum açılınca sanal pil otomatik açılacak" : "Otomatik açılış kapatıldı", Theme.Green);
        }

        private static void Lbl(Label l, string text, Font f, Color fg, Color bg)
        {
            l.Text = text; l.Font = f; l.ForeColor = fg; l.BackColor = bg; l.AutoSize = false;
        }

        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Native.DarkTitleBar(Handle); }

        // ─────────── yerleşim ───────────
        private void DoLayout()
        {
            SuspendLayout();
            int W = Theme.P(452), M = Theme.P(20), CW = W - 2 * M, G = Theme.P(12), I = Theme.P(20);
            int y = Theme.P(16);
            _title.SetBounds(M - Theme.P(2), y, Theme.P(200), Theme.P(36));
            int uw;
            using (var g = CreateGraphics()) uw = (int)g.MeasureString(_update.Text, _update.Font).Width + Theme.P(22);
            _update.SetBounds(W - M - uw + Theme.P(8), y + Theme.P(4), uw, Theme.P(30));
            _ver.SetBounds(_update.Left - Theme.P(60), y + Theme.P(8), Theme.P(60), Theme.P(22));
            y += Theme.P(44);

            bool banner = _simActive;
            _banner.Visible = banner;
            if (banner) { _banner.SetBounds(M, y, CW, Theme.P(44)); y += Theme.P(44) + G; }

            _battery.SetBounds(M, y, CW, Theme.P(206)); y += Theme.P(206) + Theme.P(6);

            _setup.Visible = _setupMode;
            _cSim.Visible = _chips.Visible = !_setupMode;
            _restore.Visible = _uninstall.Visible = !_setupMode;

            if (_setupMode)
            {
                int sy = Theme.P(76);
                int linkW;
                using (var g = CreateGraphics()) linkW = (int)g.MeasureString(_wdkLink.Text, _wdkLink.Font).Width + Theme.P(24);
                _steps.RightReserve = _bundle.Count == 0 ? linkW + Theme.P(8) : 0;
                int stepsH = (int)Math.Ceiling(_steps.RowH * _steps.Steps.Length);
                _steps.SetBounds(I, sy, CW - 2 * I, stepsH);
                _wdkLink.SetBounds(CW - I - linkW + Theme.P(8), sy + Theme.P(6), linkW, Theme.P(30));
                _wdkLink.BringToFront();
                sy += stepsH + Theme.P(4);
                _setup.DividerY = sy; sy += Theme.P(12);
                foreach (var r in new[] { _pOs, _pSecure, _pHvci, _pReboot }) { r.SetBounds(I, sy, CW - 2 * I, Theme.P(26)); sy += Theme.P(28); }
                sy += Theme.P(12);
                _install.SetBounds(I, sy, CW - 2 * I, Theme.P(42)); sy += Theme.P(42) + Theme.P(20);
                _setup.SetBounds(M, y, CW, sy); y += sy + G;
            }
            else
            {
                _chips.SetBounds(M, y, CW, Theme.P(26)); y += Theme.P(26) + Theme.P(16);

                // sanal pil + simülasyon tek kartta
                _toggle.Location = new Point(CW - I - _toggle.Width, Theme.P(38) - _toggle.Height / 2);
                int ry = Theme.P(70);
                if (!_desktop)
                {
                    _hideLbl.SetBounds(I, ry, CW - 2 * I - Theme.P(60), Theme.P(26));
                    _hideLbl.TextAlign = ContentAlignment.MiddleLeft;
                    _hideReal.Size = new Size(Theme.P(40), Theme.P(22));
                    _hideReal.Location = new Point(CW - I - _hideReal.Width, ry + Theme.P(13) - _hideReal.Height / 2);
                    ry += Theme.P(34);
                }
                _autoLbl.SetBounds(I, ry, CW - 2 * I - Theme.P(60), Theme.P(26));
                _autoLbl.TextAlign = ContentAlignment.MiddleLeft;
                _auto.Size = new Size(Theme.P(40), Theme.P(22));
                _auto.Location = new Point(CW - I - _auto.Width, ry + Theme.P(13) - _auto.Height / 2);
                ry += Theme.P(34);
                _cSim.DividerY = ry;

                int sy = ry + Theme.P(16);
                _power.SetBounds(I, sy, CW - 2 * I, Theme.P(40)); sy += Theme.P(40) + Theme.P(16);
                _levelLbl.SetBounds(I, sy, Theme.P(200), Theme.P(26)); _levelLbl.TextAlign = ContentAlignment.MiddleLeft;
                _levelVal.SetBounds(CW - I - Theme.P(80), sy - Theme.P(2), Theme.P(80), Theme.P(28)); sy += Theme.P(28);
                _slider.SetBounds(I - Theme.P(15), sy, CW - 2 * I + Theme.P(30), Theme.P(32)); sy += Theme.P(32) + Theme.P(8);
                int gap = Theme.P(8), avail = CW - 2 * I - 4 * gap, pw = avail / 5;
                for (int i = 0; i < 5; i++)
                {
                    int w = i == 4 ? avail - 4 * pw : pw; // kalan pikseller son düğmeye
                    _presets[i].SetBounds(I + i * (pw + gap), sy, w, Theme.P(34));
                }
                sy += Theme.P(34) + Theme.P(20);
                _cSim.SetBounds(M, y, CW, sy); y += sy + G;
            }

            // alt bilgi: görünür ghost düğmeleri metin genişliğine göre ortala
            var foot = new List<Btn>();
            if (!_setupMode) { foot.Add(_restore); foot.Add(_uninstall); }
            foot.Add(_guide); foot.Add(_logs);
            int total = 0, fgap = Theme.P(2);
            using (var g = CreateGraphics())
                foreach (var b in foot) { b.Width = (int)g.MeasureString(b.Text, b.Font).Width + Theme.P(22); b.Height = Theme.P(30); total += b.Width; }
            total += fgap * (foot.Count - 1);
            int fx = (W - total) / 2;
            foreach (var b in foot) { b.Location = new Point(fx, y); fx += b.Width + fgap; }
            _toast.Top = y - _toast.Height - Theme.P(10);
            y += Theme.P(30) + Theme.P(14);
            var size = new Size(W, y);
            if (ClientSize != size)
            {
                ClientSize = size;
                if (_firstLayout) CenterToScreen();
            }
            _firstLayout = false;
            ResumeLayout();
        }

        // ─────────── durum ───────────
        private void RefreshStatus()
        {
            Native.SYSTEM_POWER_STATUS s;
            if (Native.GetSystemPowerStatus(out s))
            {
                _onAC = s.ACLineStatus == 1;
                _known = s.BatteryLifePercent != 255;
                _pct = _known ? s.BatteryLifePercent : 0;
            }
            SystemInfo.Batteries(out _simActive, out _realCount);
            _wdtf = SimBattery.IsInstalled();
#if PREVIEW
            if (Program.Demo) { _wdtf = true; _simActive = true; _realCount = 0; _onAC = false; _known = true; _pct = 64; }
#endif

            // önceki oturumdan kalan işaret: sanal pil artık yoksa temizle
            if (!_simActive && Safety.Armed && !_busy) { try { Safety.Disarm(); } catch { } }

            bool wasSetup = _setupMode;
            _setupMode = !_wdtf;

            int sb = SystemInfo.SecureBoot(), hv = SystemInfo.Hvci();
            int baseOs = SystemInfo.BaseBuild(_osBuild);

            _battery.Known = _known; _battery.Percent = _pct; _battery.Charging = _onAC; _battery.Virtual = _simActive; _battery.Busy = _busy;
            if (_busy) _battery.Line = _busyText + "…";
            else if (_desktop && !_simActive) _battery.Line = "Masaüstü bilgisayar · pil yok";
            else _battery.Line = (_onAC ? "Prize takılı" : "Pille çalışıyor") + (_desktop ? " · masaüstü" : (!_simActive && _realCount == 0 ? " · pil bulunamadı" : ""));

            if (_simActive)
            {
                _banner.Tint = Theme.Accent;
                _banner.Message = "Sanal pil etkin";
                _banner.Action = OffText;
            }
            _banner.Enabled = !_busy;

            if (_setupMode)
            {
                bool bundleOk = _bundle.Count > 0 && SystemInfo.BaseBuild(_bundleBuild) == baseOs;
                if (_bundle.Count > 0)
                    _steps.Steps = new[] {
                        new StepList.Step { Title = "Tek tıkla kur", Sub = bundleOk ? "Kurulum paketi hazır · WDTF 10.0." + _bundleBuild : "Paket WDTF 10.0." + _bundleBuild + " · Windows'unuzla uyumsuz", SubAccent = bundleOk },
                        new StepList.Step { Title = "Bilgisayarı yeniden başlatın", Sub = "Kurulum sonunda sorulur" },
                        new StepList.Step { Title = "Sanal pili açın", Sub = "Başlat menüsü veya masaüstü → zAlixoBattery" } };
                else
                    _steps.Steps = new[] {
                        new StepList.Step { Title = "Microsoft'tan WDK'yı kurun", Sub = "Önerilen sürüm: 10.0." + baseOs, SubAccent = true },
                        new StepList.Step { Title = "WDTF MSI dosyalarını seçin", Sub = @"Windows Kits\10\Testing\Runtimes" },
                        new StepList.Step { Title = "Bilgisayarı yeniden başlatın", Sub = "Sonra sanal pil kullanıma hazır" } };
                _install.Text = _bundle.Count > 0 ? "Tek tıkla kur" : "MSI dosyalarını seç ve kur";
                _wdkLink.Visible = _bundle.Count == 0;
                _steps.Invalidate();
                _pOs.Set(SystemInfo.OsName() + " · " + _osBuild, Theme.Green);
                _pSecure.Set(sb == 1 ? "Açık · önerilmez" : sb == 0 ? "Kapalı" : "Bilinmiyor", sb == 1 ? Theme.Amber : sb == 0 ? Theme.Green : Theme.Muted);
                _pHvci.Set(hv == 1 ? "Açık · önerilmez" : "Kapalı", hv == 1 ? Theme.Amber : Theme.Green);
                bool pend = SystemInfo.PendingReboot();
                _pReboot.Set(pend ? "Var · önce yeniden başlatın" : "Yok", pend ? Theme.Red : Theme.Green);
                _install.Enabled = !_busy;
            }
            else
            {
                bool ready = !_busy;
                _toggle.Checked = _simActive; _toggle.Enabled = ready;
                _hideReal.Enabled = ready;
                _hideReal.Visible = !_desktop && !_simActive;   // açıkken değiştirilemez; yerine okunur bir durum yazısı
                _hideLbl.Visible = !_desktop;
                _auto.Enabled = ready;
                _autoLbl.ForeColor = Theme.Dim(Theme.Muted, ready);
                _hideLbl.ForeColor = _simActive ? Theme.Muted : Theme.Dim(Theme.Muted, ready);
                _hideLbl.Text = _simActive ? "Gerçek pil: " + (_realCount > 0 ? "görünür" : "gizlendi") : "Gerçek pili gizle (önerilir)";

                // Kapalıyken de ayarlanabilir: değerler kaydedilir, açılınca uygulanır
                bool simOn = ready;
                if (_desktop)
                    _cSim.Subtitle = _simActive ? "Açık · görev çubuğunda pil simgesi görünür" : "Masaüstünde laptop gibi pil simgesi gösterir";
                else
                    _cSim.Subtitle = _simActive ? "Açık · güç ve şarj aşağıdan ayarlanır" : "Kapalı · aşağıdaki ayarlar açılınca uygulanır";
                _cSim.Repaint();
                _power.Selected = _simActive ? (_onAC ? 0 : 1) : (Settings.Ac ? 0 : 1); _power.Enabled = simOn;
                _slider.Enabled = simOn;
                foreach (var b in _presets) b.Enabled = simOn;
                if (_simActive && !_slider.Dragging && !_debounce.Enabled && _known) _slider.Value = Math.Max(1, _pct);
                _levelLbl.ForeColor = Theme.Dim(Theme.Muted, simOn);
                SliderUi();

                var cSecure = new ChipRow.Chip
                {
                    Text = "Secure Boot " + (sb == 1 ? "açık" : sb == 0 ? "kapalı" : "?"),
                    Short = "SB " + (sb == 1 ? "açık" : sb == 0 ? "kapalı" : "?"),
                    Alert = sb == 1 || hv == 1,
                    Dot = sb == 1 || hv == 1 ? Theme.Amber : sb == 0 ? Theme.Green : Theme.Muted,
                    Tip = "Secure Boot: " + (sb == 1 ? "açık" : sb == 0 ? "kapalı" : "bilinmiyor") + "\nBellek bütünlüğü (HVCI): " + (hv == 1 ? "açık" : "kapalı") +
                          (sb == 1 || hv == 1 ? "\nAçıkken bazı sistemlerde mavi ekran bildirildi." : "")
                };
                var prods = SystemInfo.WdtfProducts();
                int kit = 0; foreach (var p in prods) kit = Math.Max(kit, SystemInfo.BuildOf(p.Version));
#if PREVIEW
                if (Program.Demo) kit = baseOs;
#endif
                bool match = kit > 0 && SystemInfo.BaseBuild(kit) == baseOs;
                var cKit = new ChipRow.Chip
                {
                    Text = kit == 0 ? "WDTF ?" : "WDTF " + kit + (match ? "" : " uyumsuz"),
                    Short = kit == 0 ? "WDTF ?" : "WDTF " + kit,
                    Alert = kit > 0 && !match,
                    Dot = kit == 0 ? Theme.Muted : match ? Theme.Green : Theme.Red,
                    Tip = kit == 0 ? "WDTF sürümü okunamadı." : match ? "WDTF sürümü Windows'unuzla uyumlu." :
                          "WDTF 10.0." + kit + " Windows " + _osBuild + " ile uyumsuz.\nÖnerilen: " + SystemInfo.WdkName(baseOs)
                };
                bool guard = Safety.Armed && Safety.TaskExists();
#if PREVIEW
                if (Program.Demo) guard = true;
#endif
                var cGuard = new ChipRow.Chip
                {
                    Text = "Güvenlik ağı " + (_simActive ? (guard ? "hazır" : "eksik") : "beklemede"),
                    Short = "Ağ " + (_simActive ? (guard ? "hazır" : "eksik") : "beklemede"),
                    Alert = _simActive && !guard,
                    Dot = _simActive ? (guard ? Theme.Green : Theme.Red) : Theme.Faint,
                    Tip = "Sanal pil açıkken: Windows kapanırken otomatik geri dönüş ve açılışta çalışan geri dönüş görevi."
                };
                _chips.Set(cSecure, cKit, cGuard);
                _restore.Enabled = _uninstall.Enabled = ready;
            }

            if (wasSetup != _setupMode || _firstLayout || _banner.Visible != (_simActive)) DoLayout();
            _banner.Invalidate();
        }

        private void SliderUi()
        {
            int v = _slider.Value;
            _levelVal.Text = "%" + v;
            _levelVal.ForeColor = _slider.Enabled ? Theme.LevelColor(v) : Theme.Faint;
            for (int i = 0; i < 5; i++) { _presets[i].Active = PresetValues[i] == v && _slider.Enabled; _presets[i].Invalidate(); }
        }

        private void Toast(string msg, Color c) { _toast.Show(msg, c); }

        // ─────────── işlemler ───────────
        private void SetBusy(bool on, string text)
        {
            _busy = on; _busyText = text ?? "";
            UseWaitCursor = on;
            RefreshStatus();
        }

        // WDTF işlemi: ayrı STA iş parçacığında
        private void RunWdtf(string busyText, string okText, System.Action work, System.Action after)
        {
            if (_busy) return;
            SetBusy(true, busyText);
            _worker.Post(delegate
            {
                Exception err = null;
                try { work(); } catch (Exception e) { err = e; Log.W(busyText + " HATA: " + e); }
                BeginInvoke((System.Action)delegate
                {
                    SetBusy(false, null);
                    if (err == null) { if (okText != null) Toast(okText, Theme.Green); if (after != null) after(); }
                    else DarkDialog.Info(this, "İşlem başarısız", Unwrap(err) + "\n\nWDTF yeni kurulduysa bilgisayarı yeniden başlatıp tekrar deneyin.");
                });
            });
        }

        // Genel arka plan işi
        private void RunBg(string busyText, Func<object> work, Action<object, Exception> done)
        {
            if (_busy) return;
            SetBusy(true, busyText);
            var t = new Thread(delegate ()
            {
                object r = null; Exception err = null;
                try { r = work(); } catch (Exception e) { err = e; Log.W(busyText + " HATA: " + e); }
                BeginInvoke((System.Action)delegate { SetBusy(false, null); done(r, err); });
            });
            t.IsBackground = true; t.SetApartmentState(ApartmentState.STA); t.Start();
        }

        // Pil işlemlerini kilitlememek için RunBg/_busy kullanılmaz.
        private void CheckUpdate()
        {
            if (_checking) return;
            _checking = true; _update.Enabled = false;
            Toast("Güncellemeler denetleniyor…", Theme.Accent);
            var t = new Thread(delegate ()
            {
                Version v = null; Exception err = null;
                try { v = UpdateCheck.Latest(); } catch (Exception e) { err = e; Log.W("Güncelleme denetimi: " + e.Message); }
                try { BeginInvoke((System.Action)delegate { _checking = false; _update.Enabled = true; ShowUpdate(v, err); }); } catch { }
            });
            t.IsBackground = true; t.Start();
        }

        private void ShowUpdate(Version v, Exception err)
        {
            if (err != null) { DarkDialog.Info(this, "Denetlenemedi", "GitHub'a ulaşılamadı. İnternet bağlantınızı kontrol edip yeniden deneyin.\n\nAyrıntı: " + err.Message); return; }
            if (v == null) { Toast("Henüz yayımlanmış sürüm yok", Theme.Amber); return; }
            if (v <= Assembly.GetExecutingAssembly().GetName().Version) { Toast("En güncel sürümü kullanıyorsunuz", Theme.Green); return; }
            if (DarkDialog.Ask(this, "Yeni sürüm var: " + UpdateCheck.Text(v),
                "Sizdeki sürüm v" + Theme.Version + ". İndirme sayfasından yeni zAlixoBattery.exe'yi indirin, bu programı saatin yanındaki simgeden \"Çıkış\" ile kapatın, sonra indirdiğiniz dosyayı açıp \"Güncelle\"ye basın.",
                "İndirme sayfasını aç", "Sonra", false)) UpdateCheck.OpenPage();
        }

        private static string Unwrap(Exception e)
        {
            while (e is TargetInvocationException && e.InnerException != null) e = e.InnerException;
            return e.Message;
        }

        private void DoSwitchToReal()
        {
            RunWdtf("Gerçek pile dönülüyor", "Gerçek pile dönüldü", _sim.SwitchToReal, null);
        }

        private void OnToggle()
        {
            if (_simActive) { DoSwitchToReal(); return; }

            int sb = SystemInfo.SecureBoot(), hv = SystemInfo.Hvci();
            bool risky = sb == 1 || hv == 1;
            bool hide = !_desktop && _hideReal.Checked;
            string msg = (_desktop ? "Windows'a laptop gibi bir pil eklenecek; görev çubuğunda pil simgesi görünecek (%" + Settings.Percent + ", " + (Settings.Ac ? "prizde" : "pilde") + ")."
                                   : "Windows'a ayarlanabilir bir sanal pil eklenecek" + (hide ? " ve gerçek pil geçici olarak gizlenecek." : ".")) +
                         "\n\nGüvenlik için: Windows kapanırken veya yeniden başlarken otomatik olarak gerçek pile dönülür; ayrıca açılışta çalışan bir geri dönüş görevi kurulur.";
            if (risky) msg += "\n\n" + (sb == 1 ? "Secure Boot" : "Bellek bütünlüğü (HVCI)") + " açık. Bu durumda bazı sistemlerde mavi ekran bildirildi; önce bir geri yükleme noktası oluşturulacak.";
            if (!DarkDialog.Ask(this, "Sanal pil açılsın mı?", msg, "Sanal pili aç", "Vazgeç", risky)) return;

            int pct = Settings.Percent; bool ac = Settings.Ac;
            System.Action go = delegate { RunWdtf("Sanal pil açılıyor", "Sanal pil açıldı", delegate { _sim.SwitchToVirtual(hide); _sim.Apply(ac, pct); }, null); };
            if (risky) MakeRestorePoint(true, go); else go();
        }

        private void OnPower(int idx)
        {
            if (!_simActive)
            {
                Settings.Ac = idx == 0; Settings.Save(); _power.Selected = idx;
                Toast("Kaydedildi · sanal pil açılınca uygulanır", Theme.Accent);
                return;
            }
            if (idx == 0) RunWdtf("Priz moduna geçiliyor", "Prizde (AC)", _sim.SetAC, delegate { Settings.Ac = true; Settings.Save(); });
            else
            {
                if (_pct < 10 && !DarkDialog.Ask(this, "Düşük pil seviyesi", "Şarj %10'un altında. Pil moduna geçince Windows bilgisayarı uykuya alabilir veya kapatabilir.", "Yine de geç", "Vazgeç", true)) return;
                RunWdtf("Pil moduna geçiliyor", "Pilde (DC)", _sim.SetDC, delegate { Settings.Ac = false; Settings.Save(); });
            }
        }

        private void ApplyPercent()
        {
            int p = _slider.Value;
            if (_busy) return;
            if (!_simActive)
            {
                if (p != Settings.Percent) { Settings.Percent = p; Settings.Save(); Toast("Kaydedildi · %" + p + " açılınca uygulanır", Theme.Accent); }
                return;
            }
            if (p == _pct && _known) return;
            if (p < 10 && !_onAC &&
                !DarkDialog.Ask(this, "Düşük pil seviyesi", "Pil modundayken şarj %10'un altına inerse Windows bilgisayarı uykuya alabilir veya kapatabilir.", "Yine de uygula", "Vazgeç", true))
            { _slider.Value = Math.Max(1, _pct); return; }
            RunWdtf("Şarj %" + p + " yapılıyor", "Şarj %" + p, delegate { _sim.SetPercent(p); }, delegate { Settings.Percent = p; Settings.Save(); });
        }

        private void MakeRestorePoint(bool beforeAction, System.Action then)
        {
            RunBg("Geri yükleme noktası oluşturuluyor", delegate { return (object)SystemInfo.CreateRestorePoint("zAlixoBattery - " + DateTime.Now.ToString("g")); },
                delegate (object r, Exception err)
                {
                    bool ok = err == null && r is uint && (uint)r == 0;
                    if (ok)
                    {
                        Toast("Geri yükleme noktası oluşturuldu", Theme.Green);
                        if (then != null) then();
                        return;
                    }
                    string m = "Geri yükleme noktası oluşturulamadı" + (err != null ? ": " + Unwrap(err) : " (kod " + r + ").") +
                               "\n\nSistem Koruması kapalı olabilir ya da Windows son 24 saatte zaten bir nokta oluşturduğu için yenisine izin vermiyor olabilir. " +
                               "Denetim Masası → Sistem → Sistem Koruması'ndan kontrol edebilirsiniz.";
                    if (!beforeAction) { DarkDialog.Info(this, "Oluşturulamadı", m); return; }
                    if (DarkDialog.Ask(this, "Geri yükleme noktası yok", m + "\n\nYine de devam edilsin mi?", "Yine de devam et", "Vazgeç", true) && then != null) then();
                });
        }

        private void OnInstall()
        {
            if (SystemInfo.PendingReboot())
            {
                DarkDialog.Info(this, "Önce yeniden başlatın", "Windows bekleyen bir güncelleme veya kurulum nedeniyle yeniden başlatma bekliyor. Sürücü kurmadan önce bilgisayarı yeniden başlatın.");
                return;
            }
            int sb = SystemInfo.SecureBoot(), hv = SystemInfo.Hvci();
            if ((sb == 1 || hv == 1) && !DarkDialog.Ask(this, "Önerilmez",
                (sb == 1 ? "Secure Boot" : "Bellek bütünlüğü (HVCI)") + " açık. Orijinal programın kullanıcılarında mavi ekranlar en çok bu durumda ve WDTF kurulumundan sonraki ilk yeniden başlatmada görüldü.\n\nDevam ederseniz önce bir geri yükleme noktası oluşturulacak.",
                "Anladım, devam et", "Vazgeç", true)) return;

            var list = new List<string>(_bundle);
            if (list.Count == 0)
            {
                string[] files;
                using (var dlg = new OpenFileDialog { Multiselect = true, Filter = "WDTF MSI (*.msi)|*.msi", Title = "WDTF MSI dosyalarını seçin" })
                {
                    string def = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), @"Windows Kits\10\Testing\Runtimes");
                    if (Directory.Exists(def)) dlg.InitialDirectory = def;
                    if (dlg.ShowDialog(this) != DialogResult.OK) return;
                    files = dlg.FileNames;
                }
                foreach (var f in files) if (Path.GetFileName(f).IndexOf("WDTF", StringComparison.OrdinalIgnoreCase) >= 0) list.Add(f);
                if (list.Count == 0) { DarkDialog.Info(this, "Kurulmadı", "Seçilen dosyalar WDTF MSI'ı gibi görünmüyor."); return; }
                AppInstall.SortForInstall(list);
            }

            // sürüm uyumu
            int baseOs = SystemInfo.BaseBuild(_osBuild), kit = 0;
            foreach (var f in list) kit = Math.Max(kit, SystemInfo.BuildOf(SystemInfo.MsiVersion(f)));
            if (kit > 0 && SystemInfo.BaseBuild(kit) != baseOs &&
                !DarkDialog.Ask(this, "Sürüm uyumsuz",
                    "Seçilen WDTF sürümü 10.0." + kit + ", Windows'unuz ise " + _osBuild + ". Uyumsuz sürüm, mavi ekranın en olası sebeplerinden biri.\n\nÖnerilen: " + SystemInfo.WdkName(baseOs),
                    "Yine de kur", "Vazgeç", true)) return;

            MakeRestorePoint(true, delegate { RunInstall(list); });
        }

        private void RunInstall(List<string> list)
        {
            RunBg("WDTF kuruluyor", delegate
            {
                Directory.CreateDirectory(Log.Dir);
                var codes = new List<string>();
                var onceden = SadeKurulum.MevcutIstenmeyen();
                // Dönüşümler kurulumdan ÖNCE üretilir; biri bile üretilemezse hiçbir şey kurulmaz.
                var mst = new Dictionary<string, string>();
                foreach (var f in list) mst[f] = SadeKurulum.Transform(f);
                foreach (var f in list)
                {
                    string log = Log.File("wdtf-kurulum-" + Path.GetFileNameWithoutExtension(f) + ".log");
                    string args = "/i \"" + f + "\" TRANSFORMS=\"" + mst[f] + "\" WDTF_SKIP_MACHINE_CONFIG=1 /passive /norestart /l*v \"" + log + "\"";
                    Log.W("msiexec " + args);
                    using (var p = Process.Start(new ProcessStartInfo("msiexec.exe", args) { UseShellExecute = false }))
                    {
                        p.WaitForExit();
                        codes.Add(Path.GetFileName(f) + ": " + p.ExitCode);
                        Log.W("msiexec çıkış " + p.ExitCode);
                        if (p.ExitCode != 0 && p.ExitCode != 3010 && p.ExitCode != 1641) throw new Exception("Kurulum hata koduyla bitti: " + p.ExitCode + "\nAyrıntı: " + log);
                    }
                }
                var yeni = new List<string>();
                foreach (var s in SadeKurulum.MevcutIstenmeyen()) if (!onceden.Contains(s)) yeni.Add(s);
                if (yeni.Count > 0)
                {
                    Log.W("UYARI: istenmeyen sürücü servisleri kuruldu: " + string.Join(", ", yeni));
                    throw new Exception("Kurulum, kurulmaması gereken test sürücülerini de kurdu: " + string.Join(", ", yeni) +
                        ".\n\nBİLGİSAYARI YENİDEN BAŞLATMAYIN. Önce \"WDTF'yi kaldır\" düğmesiyle kaldırın; sorun sürerse geri yükleme noktasına dönün.");
                }
                Log.W("Sade kurulum doğrulandı: IoSpy, MSDMFilt, button kurulmadı.");
                return (object)AppInstall.InstallSelf();
            },
            delegate (object r, Exception err)
            {
                if (err != null) { DarkDialog.Info(this, "Kurulum başarısız", Unwrap(err)); RefreshStatus(); return; }
                if (DarkDialog.Ask(this, "Kurulum tamamlandı",
                    "WDTF ve zAlixoBattery kuruldu. Başlat menüsünde ve masaüstünde kısayol var; Ayarlar → Uygulamalar'dan kaldırılabilir.\n\n" +
                    "Sanal pili kullanmadan önce bilgisayarı yeniden başlatmanız gerekiyor. Sorun olursa \"Kurtarma rehberi\"ne bakın.",
                    "Şimdi yeniden başlat", "Sonra", false))
                {
                    _exiting = true; _tray.Visible = false;
                    Safety.Run("shutdown.exe", "/r /t 5 /c \"zAlixoBattery kurulumu tamamlandı\"");
                    Application.Exit();
                    return;
                }
                RefreshStatus();
            });
        }

        private void OnUninstall()
        {
            var prods = SystemInfo.WdtfProducts();
            if (!DarkDialog.Ask(this, "WDTF kaldırılsın mı?",
                "Sanal pil kapatılacak, açılış görevi silinecek ve " + prods.Count + " WDTF bileşeni Windows'tan kaldırılacak. Ardından bilgisayarı yeniden başlatmanız gerekecek.",
                "Kaldır", "Vazgeç", true)) return;
            bool sim = _simActive;
            // içerik paketi en son
            prods.Sort(delegate (SystemInfo.Installed a, SystemInfo.Installed b)
            {
                int ka = a.Name.IndexOf("Content", StringComparison.OrdinalIgnoreCase) >= 0 ? 1 : 0;
                int kb = b.Name.IndexOf("Content", StringComparison.OrdinalIgnoreCase) >= 0 ? 1 : 0;
                return ka - kb;
            });
            RunBg("WDTF kaldırılıyor", delegate
            {
                if (sim)
                {
                    Exception e = _worker.RunSync(_sim.SwitchToReal, 30000);
                    if (e != null) throw new Exception("Önce gerçek pile dönülemedi: " + Unwrap(e));
                }
                Safety.Disarm();
                AppInstall.UninstallWdtf(); AppInstall.RemoveBatteryDrivers();
                return null;
            },
            delegate (object r, Exception err)
            {
                if (err != null) DarkDialog.Info(this, "Kaldırılamadı", Unwrap(err));
                else DarkDialog.Info(this, "Kaldırıldı", "WDTF kaldırıldı. Lütfen bilgisayarı yeniden başlatın.");
                RefreshStatus();
            });
        }

        // ─────────── kapanış güvenliği ───────────
        private const int WM_QUERYENDSESSION = 0x11;

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == Native.WM_SHOWME && Native.WM_SHOWME != 0) { ShowFromTray(); return; }
            if (m.Msg == WM_QUERYENDSESSION && _wdtf)
            {
                bool sim; int real;
                SystemInfo.Batteries(out sim, out real);
                if (sim)
                {
                    Native.ShutdownBlockReasonCreate(Handle, "zAlixoBattery gerçek pile dönüyor…");
                    Exception e = _worker.RunSync(_sim.SwitchToReal, 15000);
                    Log.W("Kapanışta geri dönüş: " + (e == null ? "tamam" : e.Message));
                    Native.ShutdownBlockReasonDestroy(Handle);
                    _simActive = false;
                }
            }
            base.WndProc(ref m);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            base.OnFormClosing(e);
            if (e.CloseReason == CloseReason.WindowsShutDown || _exiting) { _tray.Visible = false; return; } // WndProc halletti
            if (_busy) { e.Cancel = true; Toast("Bir işlem sürüyor, lütfen bekleyin", Theme.Amber); return; }
            if (_simActive && _wdtf)
            {
                if (DarkDialog.Ask(this, "Sanal pil açık kalsın mı?",
                    "zAlixoBattery saatin yanındaki bildirim alanında çalışmaya devam edebilir. Pil simgesi görünmeye devam eder ve Windows kapanırken güvenle geri dönülür.\n\n\"Tamamen kapat\" derseniz sanal pil kapatılır.",
                    "Arka planda çalış", "Tamamen kapat", false)) { e.Cancel = true; HideToTray(); return; }
                UseWaitCursor = true;
                Exception err = _worker.RunSync(_sim.SwitchToReal, 30000);
                UseWaitCursor = false;
                if (err != null)
                {
                    DarkDialog.Info(this, "Geri dönülemedi", Unwrap(err) + "\n\nAçılış görevi, bir sonraki açılışta gerçek pile dönmeyi tekrar deneyecek.");
                }
            }
            _tray.Visible = false;
        }
    }

    static class Program
    {
#if PREVIEW
        public static bool Demo = Environment.GetCommandLineArgs().Length > 1 && Environment.GetCommandLineArgs()[1] == "/demo";
#endif
        [STAThread]
        static int Main(string[] args)
        {
            try { Directory.CreateDirectory(Log.Dir); Environment.CurrentDirectory = Log.Dir; } catch { } // WDTF logları buraya

            if (args.Length > 0 && args[0].Equals("/restore", StringComparison.OrdinalIgnoreCase))
                return Safety.RestoreMode();

            bool tray = args.Length > 0 && args[0].Equals("/tray", StringComparison.OrdinalIgnoreCase);

            Native.SetProcessDPIAware();
            using (var g = Graphics.FromHwnd(IntPtr.Zero)) Theme.S = g.DpiX / 96f;
            try { Theme.Motion = SystemInformation.UIEffectsEnabled; } catch { }

            if (args.Length > 0 && args[0].Equals("/uninstall", StringComparison.OrdinalIgnoreCase))
            {
                Application.EnableVisualStyles();
                return AppInstall.UninstallMode();
            }

            bool created;
            var single = new Mutex(true, @"Local\zAlixoBattery.Tek", out created);
            bool update = !tray && AppInstall.UpdateAvailable;
            if (!created)
            {
                if (update)
                {
                    Application.EnableVisualStyles();
                    DarkDialog.Info(null, "Önce açık kopyayı kapatın",
                        "zAlixoBattery'nin eski sürümü şu anda çalışıyor. Saatin yanındaki simgesine sağ tıklayıp \"Çıkış\"ı seçin, ardından v" + Theme.Version + " kurulumu için bu dosyayı yeniden açın.");
                    return 0;
                }
                // zaten çalışıyor: o pencereyi öne getir
                if (!tray) Native.PostMessage((IntPtr)0xffff, Native.WM_SHOWME, IntPtr.Zero, IntPtr.Zero);
                return 0;
            }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            if (update && DarkDialog.Ask(null, "zAlixoBattery güncellensin mi?",
                "Bilgisayardaki eski sürüm v" + Theme.Version + " ile değiştirilecek. Ayarlarınız korunur, WDTF yeniden kurulmaz.",
                "Güncelle", "Şimdi değil", false))
            {
                try
                {
                    Settings.Load();
                    string exe = AppInstall.InstallSelf(true);
                    single.ReleaseMutex(); single.Dispose(); // kurulu kopya tek kopya denetimine takılmasın
                    Process.Start(new ProcessStartInfo(exe) { UseShellExecute = false });
                    return 0;
                }
                catch (Exception e)
                {
                    Log.W("Güncelleme hatası: " + e);
                    DarkDialog.Info(null, "Güncellenemedi", e.Message);
                    return 1;
                }
            }
            Safety.UpgradeTasks();
            AppInstall.UpgradeInstalled();
            Application.Run(new MainForm(tray));
            GC.KeepAlive(single);
            return 0;
        }
    }
}
