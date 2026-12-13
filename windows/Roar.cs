using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;

sealed partial class Roar : ApplicationContext, IMessageFilter {
    const string Shortcut = "Ctrl + Alt + Space";
    const int Toggle = 1, Cancel = 2;
    enum Phase { Idle, Starting, Recording, Finishing }
    readonly Overlay hud = new Overlay();
    readonly NotifyIcon tray = new NotifyIcon();
    readonly ContextMenuStrip menu = new ContextMenuStrip();
    readonly ToolStripMenuItem recent = new ToolStripMenuItem("Recent thoughts");
    readonly Stopwatch watch = new Stopwatch();
    readonly string root = AppDomain.CurrentDomain.BaseDirectory;
    readonly string history = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Roar", "history");
    readonly string recovery = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Roar", "recovery");
    readonly string settings;
    Process worker;
    Phase state;
    Profile profile = Profile.Clean;
    IntPtr target;
    bool autoPaste = true, closing, escape;
    string failure;

    [STAThread]
    public static int Main(string[] args) {
        Native.SetProcessDPIAware();
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        bool first;
        using (var singleton = new System.Threading.Mutex(true, @"Local\Roar.Tray", out first)) {
            if (!first) { MessageBox.Show("Roar is already running. Use " + Shortcut + " to dictate.", "Roar"); return 0; }
            try {
                using (var app = new Roar()) {
                    if (args.Length == 1 && args[0] == "--check") return app.Check();
                    app.StartWorker();
                    app.hud.Display("Roar   /   " + app.profile, Shortcut + " to start and stop dictation", 3500);
                    Application.Run(app);
                }
                return 0;
            } catch (Exception ex) { MessageBox.Show(ex.Message, "Roar"); return 1; }
        }
    }

    Roar() {
        Directory.CreateDirectory(history);
        Directory.CreateDirectory(recovery);
        settings = Path.Combine(Path.GetDirectoryName(history), "settings.txt");
        if (File.Exists(settings)) {
            var values = File.ReadAllLines(settings);
            Profile saved;
            if (Enum.TryParse(values.FirstOrDefault(), out saved) && Enum.IsDefined(typeof(Profile),saved)) profile = saved;
            autoPaste = !values.Contains("copy");
        }
        if (!Native.RegisterHotKey(hud.Handle, Toggle, 0x4003, (uint)Keys.Space))
            throw new Exception(Shortcut + " is already in use. Free the shortcut and reopen Roar.");
        Application.AddMessageFilter(this);
        tray.Icon = Overlay.MakeIcon();
        tray.ContextMenuStrip = menu;
        tray.Text = "Roar   /   " + Shortcut;
        tray.DoubleClick += delegate { ToggleMic(); };
        menu.Items.Add("Dictate     " + Shortcut,null,delegate { ToggleMic(); });
        menu.Items.Add(new ToolStripSeparator());
        foreach (Profile p in Enum.GetValues(typeof(Profile))) {
            var item = new ToolStripMenuItem(p.ToString()) { Checked = profile == p };
            item.Click += delegate {
                profile = p;
                foreach (var other in menu.Items.OfType<ToolStripMenuItem>().Where(m => m.Tag is Profile))
                    other.Checked = (Profile)other.Tag == profile;
                Save();
            };
            item.Tag = p;
            menu.Items.Add(item);
        }
        var paste = new ToolStripMenuItem("Paste automatically") { Checked = autoPaste, CheckOnClick = true };
        paste.Click += delegate { autoPaste = paste.Checked; Save(); };
        menu.Items.Add(paste);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(recent);
        menu.Items.Add("Open recovery folder", null, delegate { Process.Start("explorer.exe", "\"" + recovery + "\""); });
        menu.Items.Add("Quit Roar", null, delegate { ExitThread(); });
        menu.Opening += delegate {
            menu.Items[0].Text = state == Phase.Idle ? "Dictate     " + Shortcut : "Finish dictation";
            foreach (ToolStripItem item in menu.Items) if (item.Tag is Profile) item.Enabled = state == Phase.Idle;
            try { PopulateRecent(); } catch (Exception ex) { Notify(ex.Message); }
        };
        tray.Visible = true;
    }

    void Save() {
        try { File.WriteAllLines(settings,new[] {profile.ToString(), autoPaste ? "paste" : "copy"}); }
        catch (Exception ex) { Notify(ex.Message); }
    }

    void Notify(string message) {
        tray.ShowBalloonTip(5000, "Roar", message, ToolTipIcon.Info);
    }

    string[] Entries() {
        return Directory.GetFiles(history,"*.txt").OrderByDescending(x=>x).ToArray();
    }

    void PopulateRecent() {
        while (recent.DropDownItems.Count > 0) {
            var old = recent.DropDownItems[0];
            recent.DropDownItems.RemoveAt(0);
            old.Dispose();
        }
        foreach (var file in Entries()) {
            string raw = File.ReadAllText(file);
            string text = Profiles.Apply(raw,profile);
            var caption = text.Length > 54 ? text.Substring(0,54) + "…" : text;
            recent.DropDownItems.Add(caption.Replace("&","&&"),null, delegate {
                try { Clipboard.SetText(text); Notify("Copied in " + profile + " mode."); }
                catch (Exception ex) { Notify(ex.Message); }
            });
        }
        recent.Enabled = recent.DropDownItems.Count > 0;
        recent.DropDownItems.Add(new ToolStripSeparator());
        recent.DropDownItems.Add("Clear history",null,delegate {
            if (MessageBox.Show("Delete saved transcripts?", "Roar", MessageBoxButtons.YesNo)==DialogResult.Yes)
                try { foreach (var file in Entries()) File.Delete(file); }
                catch (Exception ex) { Notify(ex.Message); }
        });
    }

    Process NewWorker() {
        var info = new ProcessStartInfo(Path.Combine(root,"roar.exe"),"worker") {
            WorkingDirectory=root, UseShellExecute=false, CreateNoWindow=true,
            RedirectStandardInput=true, RedirectStandardOutput=true, RedirectStandardError=true,
            StandardOutputEncoding=new UTF8Encoding(false), StandardErrorEncoding=new UTF8Encoding(false)
        };
        info.EnvironmentVariables["ROAR_RECOVERY"] = recovery;
        return new Process { StartInfo = info };
    }

    int Check() {
        using (var p = NewWorker()) {
            p.Start();
            p.BeginErrorReadLine();
            var ready = p.StandardOutput.ReadLineAsync();
            if (!ready.Wait(30000) || ready.Result != "ready") { if (!p.HasExited) p.Kill(); return 2; }
            p.StandardInput.WriteLine("quit");
            return p.WaitForExit(5000) ? p.ExitCode : 3;
        }
    }

    void StartWorker() {
        var p = NewWorker();
        worker = p;
        failure = null;
        p.SynchronizingObject = hud;
        p.OutputDataReceived += delegate(object sender, DataReceivedEventArgs e) {
            if (closing || worker != p) return;
            if (e.Data == null) {
                worker = null;
                Reset();
                p.Dispose();
                hud.Display("Speech engine stopped", "Press the shortcut to retry. Check recovery for audio.",6000);
                if (failure != null) Notify(failure);
            } else HandleEvent(e.Data);
        };
        p.ErrorDataReceived += delegate(object sender, DataReceivedEventArgs e) {
            if (e.Data != null && e.Data.StartsWith("Error:")) failure = e.Data;
        };
        p.Start();
        p.BeginErrorReadLine();
        p.BeginOutputReadLine();
    }

    public bool PreFilterMessage(ref Message m) {
        if (m.Msg != 0x0312 || m.HWnd != hud.Handle) return false;
        if (m.WParam.ToInt32() == Toggle) ToggleMic();
        if (m.WParam.ToInt32() == Cancel && state == Phase.Recording) Finish(true);
        return true;
    }

    void Send(string command) {
        try {
            if (worker == null) StartWorker();
            worker.StandardInput.WriteLine(command);
        } catch (Exception ex) {
            Reset();
            Notify(ex.Message);
        }
    }

    void ToggleMic() {
        if (state == Phase.Recording || state == Phase.Starting) { Finish(false); return; }
        if (state != Phase.Idle) return;
        target = Native.Target();
        state = Phase.Starting;
        Send("start");
        if (state == Phase.Starting) hud.Display("Opening microphone",Shortcut + " to finish",0);
    }

    void Finish(bool cancel) {
        state = Phase.Finishing;
        Native.UnregisterHotKey(hud.Handle, Cancel);
        hud.Display(cancel ? "Cancelling" : "Finishing", profile.ToString(),0);
        Send(cancel ? "cancel" : "stop");
    }

    void Reset() {
        state = Phase.Idle;
        Native.UnregisterHotKey(hud.Handle, Cancel);
    }

    void HandleEvent(string line) {
        if (line == "listening" && state == Phase.Starting) {
            state = Phase.Recording;
            watch.Restart();
            escape = Native.RegisterHotKey(hud.Handle,Cancel,0x4000,(uint)Keys.Escape);
            hud.Display("Listening   /   " + profile,Shortcut + " to finish" + (escape ? "     Esc to discard" : ""),0);
        } else if (line.StartsWith("level ") && state == Phase.Recording) {
            if (target != IntPtr.Zero && target != Native.Target()) target = IntPtr.Zero;
            hud.Level(Int32.Parse(line.Substring(6)),watch.Elapsed);
        } else if (line.StartsWith("partial ") && state == Phase.Recording) {
            hud.UpdateText(line.Substring(8));
        } else if (line.StartsWith("final ")) {
            Reset();
            string[] parts = line.Split(new[]{' '},3);
            Deliver(parts[1],parts[2]);
        } else if (line.StartsWith("error ")) {
            Reset(); hud.Display("Could not record",line.Substring(6),6000);
            Notify(line.Substring(6));
        } else if (line=="cancelled") {
            Reset(); hud.Display("Discarded","Recording deleted",1000);
        }
    }

    void Deliver(string name, string raw) {
        var text = Profiles.Apply(raw,profile);
        if (text.Length == 0) {
            hud.Display("No words detected","Audio is in the recovery folder",4000);
            return;
        }
        try {
            string file = Path.Combine(history,Path.GetFileNameWithoutExtension(name)+".txt");
            File.WriteAllText(file,raw);
            File.Delete(Path.Combine(recovery,Path.GetFileName(name)));
            foreach (var old in Entries().Skip(20)) File.Delete(old);
        } catch (Exception ex) { Notify(ex.Message); }
        try {
            Clipboard.SetText(text);
            bool sent = autoPaste && Native.Paste(target);
            hud.Display(sent ? "Paste sent" : "Copied   /   Paste when ready",text,sent ? 1100 : 3200);
        } catch (Exception ex) {
            hud.Display("Check Recent thoughts","Could not paste into this window",4000);
            Notify(ex.Message);
        }
    }

    protected override void ExitThreadCore() {
        closing = true;
        if (worker != null) {
            try { worker.StandardInput.WriteLine("quit"); worker.StandardInput.Close(); }
            catch (IOException) {}
            catch (InvalidOperationException) {}
        }
        base.ExitThreadCore();
    }

    protected override void Dispose(bool disposing) {
        if (disposing) {
            Application.RemoveMessageFilter(this);
            Native.UnregisterHotKey(hud.Handle,Toggle);
            Native.UnregisterHotKey(hud.Handle,Cancel);
            tray.Visible = false;
            tray.Icon.Dispose();
            tray.Dispose();
            menu.Dispose();
            hud.Dispose();
        }
        base.Dispose(disposing);
    }
}
