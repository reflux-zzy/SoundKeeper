using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
using NAudio.CoreAudioApi;
using NAudio.Wave;

// Port of CSoundSession.cpp's alternating Fluctuate samples (see License.md).
sealed class Pulse : ISampleProvider {
    public WaveFormat WaveFormat { get; private set; }
    int frame;
    public Pulse(WaveFormat format) {
        WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(format.SampleRate, format.Channels);
    }
    public int Read(float[] buffer, int offset, int count) {
        int step = WaveFormat.SampleRate / 50;
        for (int i = 0; i < count; i += WaveFormat.Channels) {
            float value = frame == 0 ? 1f/32767 : frame == step ? -1f/32767 : 0;
            for (int j = 0; j < WaveFormat.Channels; j++) buffer[offset+i+j] = value;
            frame = (frame+1) % (2*step);
        }
        return count;
    }
}

sealed class Controller : ApplicationContext {
    readonly MMDeviceEnumerator devices = new MMDeviceEnumerator();
    readonly NotifyIcon tray = new NotifyIcon();
    readonly ContextMenuStrip menu = new ContextMenuStrip();
    readonly Timer clock = new Timer { Interval = 200 };
    readonly Stopwatch idle = new Stopwatch();
    readonly string settings = Path.Combine(Application.StartupPath, "timer.ini");
    string id = "";
    int target = 45, native = 20, retry;
    MMDevice device;
    AudioMeterInformation meter;
    WasapiOut output;

    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string RunName = "SoundKeeperTimer";
    int poll;
    string current = "等待连接";
    static readonly Color Ink = Color.FromArgb(32, 45, 63);
    static readonly Color Accent = Color.FromArgb(0, 116, 108);
    sealed class CleanMenu : ToolStripProfessionalRenderer {
        public CleanMenu() { RoundedEdges = false; }
        protected override void OnRenderImageMargin(ToolStripRenderEventArgs e) {}
        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e) {
            if (e.Item.Selected && e.Item.Enabled)
                using (var fill = new SolidBrush(Color.FromArgb(224,244,241)))
                    e.Graphics.FillRectangle(fill, 3, 1, e.Item.Width-6, e.Item.Height-2);
        }
        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e) {
            if (!e.Item.Enabled && e.Item.Tag as string == "status") {
                TextRenderer.DrawText(e.Graphics, e.Text, e.TextFont, e.TextRectangle, Accent, TextFormatFlags.VerticalCenter | TextFormatFlags.Left);
                return;
            }
            e.TextColor = e.Item.ForeColor;
            base.OnRenderItemText(e);
        }
        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e) {
            var r = e.ImageRectangle;
            using (var pen = new Pen(Accent, 2))
                e.Graphics.DrawLines(pen, new[]{new Point(r.Left+2,r.Top+8),
                    new Point(r.Left+6,r.Top+12),new Point(r.Left+14,r.Top+4)});
        }
    }
    void Style(ToolStrip strip) {
        strip.BackColor = Color.White;
        strip.ForeColor = Ink;
        strip.Renderer = menu.Renderer;
        foreach (ToolStripItem item in strip.Items) {
            if (item is ToolStripSeparator) continue;
            item.Padding = new Padding(5,7,14,7);
            var next = item as ToolStripMenuItem;
            if (next != null && next.HasDropDownItems) Style(next.DropDown);
        }
    }
    void AddStartup() {
        var start = new ToolStripMenuItem("开机自启");
        menu.Items.Add(start);
        string command = "\"" + Application.ExecutablePath + "\"";
        try {
            using (var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(RunKey))
                start.Checked = key != null && (string)key.GetValue(RunName) == command;
        } catch { start.Enabled = false; }
        start.Click += delegate {
            try {
                using (var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(RunKey)) {
                    if (start.Checked) key.DeleteValue(RunName, false);
                    else key.SetValue(RunName, command);
                }
            } catch (Exception ex) { MessageBox.Show(ex.Message, "开机自启"); }
        };
    }
    string SelectedId() {
        if (id != "") return id;
        using (var d = devices.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia))
            return d.ID;
    }
    public Controller() {
        if (File.Exists(settings)) {
            string[] lines = File.ReadAllLines(settings);
            if (lines.Length >= 3) {
                id = lines.Length == 3 ? "" : lines[0];
                target = int.Parse(lines[1]);
                native = int.Parse(lines[2]);
            }
        }
        tray.Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        menu.Font = new Font("Microsoft YaHei UI", 10);
        menu.Renderer = new CleanMenu();
        tray.ContextMenuStrip = menu;
        tray.Visible = true;
        menu.Opening += delegate { Populate(); };
        tray.DoubleClick += delegate { menu.Show(Cursor.Position); };
        clock.Tick += delegate { Tick(); };
        clock.Start();
        Tick();
        Populate();
    }

    void Populate() {
        while (menu.Items.Count > 0) menu.Items[0].Dispose();
        var header = new ToolStripMenuItem(tray.Text.Replace("SoundKeeper · ", "●  ")) { Enabled = false, ForeColor = Accent, Tag = "status" };
        menu.Items.Add(header);
        menu.Items.Add(new ToolStripSeparator());
        var list = new ToolStripMenuItem((id == "" ? "跟随系统  ·  " : "固定  ·  ") + current.Replace("&","&&"));
        var follow = new ToolStripMenuItem("自动跟随系统输出") { Checked = id == "" };
        follow.Click += delegate { id = ""; Save(); };
        list.DropDownItems.Add(follow);
        list.DropDownItems.Add(new ToolStripSeparator());
        menu.Items.Add(list);
        try {
            foreach (var d in devices.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
            using (d) {
                string key = d.ID;
                var item = new ToolStripMenuItem(d.FriendlyName) { Checked = key == id };
                item.Click += delegate { id = key; Save(); };
                list.DropDownItems.Add(item);
            }
        } catch (Exception e) { list.DropDownItems.Add(e.Message); }
        AddTimes("目标休眠时间", new int[]{0,30,45,60,90}, true);
        AddTimes("设备原生休眠", new int[]{5,10,15,20,25,30}, false);
        menu.Items.Add(new ToolStripSeparator());
        AddStartup();
        menu.Items.Add("退出 SoundKeeper", null, delegate { ExitThread(); });
        Style(menu);
    }
    void AddTimes(string title, int[] times, bool goal) {
        var list = new ToolStripMenuItem(title + "  ·  " + (goal && target == 0 ? "关闭" : (goal ? target : native) + " 分钟"));
        menu.Items.Add(list);
        foreach (int value in times) {
            int n = value;
            var item = new ToolStripMenuItem(n == 0 ? "关闭保活" : n + " 分钟");
            item.Checked = (goal ? target : native) == n;
            item.Click += delegate { if (goal) target = n; else native = n; Save(); };
            list.DropDownItems.Add(item);
        }
    }
    void Save() {
        Reset();
        File.WriteAllLines(settings, new[]{id, target.ToString(), native.ToString(), "v2"});
        retry = 0;
        Tick();
    }
    void StopStream() {
        if (output != null) { output.Dispose(); output = null; }
    }
    void Reset() {
        StopStream();
        if (device != null) device.Dispose();
        device = null;
        meter = null;
        idle.Reset();
    }
    public static bool Keep(int goal, int builtIn, double minutes) {
        return minutes < goal - builtIn;
    }
    void Tick() {


        if (retry > 0) { retry--; return; }
        try {
            if (device == null || (id == "" && ++poll >= 5)) {
                poll = 0;
                string selected = SelectedId();
                if (device != null && device.ID != selected) Reset();
                if (device == null) device = devices.GetDevice(selected);
                current = device.FriendlyName;
            }
            if (device.State != DeviceState.Active) throw new InvalidOperationException();
            if (target <= native) { tray.Text = "SoundKeeper · 使用设备自带休眠"; return; }
            if (meter == null) {
                if (device.State != DeviceState.Active) throw new InvalidOperationException();
                meter = device.AudioMeterInformation;
                idle.Restart();
            }
            if (device.State != DeviceState.Active) throw new InvalidOperationException();
            // Ignore our own signal (~ -90 dBFS) and very low background noise.
            if (meter.MasterPeakValue > 0.0002f) idle.Restart();
            if (Keep(target, native, idle.Elapsed.TotalMinutes)) {
                if (output != null && output.PlaybackState != PlaybackState.Playing) StopStream();
                if (output == null) {
                    output = new WasapiOut(device, AudioClientShareMode.Shared, true, 200);
                    using (var client = device.AudioClient)
                        output.Init(new Pulse(client.MixFormat).ToWaveProvider());
                    output.Play();
                }
            } else StopStream();
            string status = output == null ? "等待自然休眠" : "保活中";
            string label = "SoundKeeper · " + status + " · 空闲 " + (int)idle.Elapsed.TotalMinutes + " 分钟";
            if (tray.Text != label) tray.Text = label;
        } catch (Exception) {
            Reset();
            current = "等待连接";
            retry = 24;
            tray.Text = "SoundKeeper · 设备断开或不可用，等待重试";
        }
    }
    protected override void ExitThreadCore() {
        clock.Stop();
        Reset();
        tray.Dispose();
        devices.Dispose();
        base.ExitThreadCore();
    }
    [STAThread]
    static int Main(string[] args) {
        if (args.Length == 1 && args[0] == "--test") {
            if (!Keep(45,20,24.99) || Keep(45,20,25) || Keep(30,30,0) || Keep(60,20,40)) return 1;
            var samples = new float[3840];
            new Pulse(WaveFormat.CreateIeeeFloatWaveFormat(48000,2)).Read(samples,0,samples.Length);
            if (samples[0] <= 0 || samples[1920] != -samples[0] || samples[0] >= 0.0002f) return 2;
            using (var e = new MMDeviceEnumerator())
                foreach (var d in e.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
                    using (d) { var peak = d.AudioMeterInformation.MasterPeakValue; }
            return 0;
        }
        bool first;
        using (var mutex = new System.Threading.Mutex(true, "Local\\SoundKeeperIdleTimer", out first)) {
            if (!first) return 0;
            Application.EnableVisualStyles();
            Application.Run(new Controller());
        }
        return 0;
    }
}
