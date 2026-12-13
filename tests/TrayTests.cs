using System;
using System.Diagnostics;
using System.IO;
using System.Windows.Forms;

sealed partial class Roar {
    static void Expect(bool ok) { if (!ok) throw new Exception("Tray assertion failed"); }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern bool PostMessage(IntPtr handle, int message, IntPtr id, IntPtr value);
    void Hotkey(int id) {
        Expect(PostMessage(hud.Handle,0x0312,(IntPtr)id,IntPtr.Zero));
    }

    void Await(Phase expected) {
        var elapsed = Stopwatch.StartNew();
        while (state != expected && elapsed.ElapsedMilliseconds < 3000) {
            Application.DoEvents();
            System.Threading.Thread.Sleep(5);
        }
        if (state != expected) throw new Exception("Expected " + expected + ", got " + state);
    }

    // The test directory contains a stub worker. No microphone or keyboard simulation.
    [STAThread]
    public static int Test() {
        Expect(Profiles.Apply("um do not edit it",Profile.Clean)=="Do not edit it.");
        Expect(Profiles.Apply("um do not edit it",Profile.Verbatim)=="um do not edit it");
        Expect(Profiles.Apply("check git hub and use effect in type script",Profile.Developer)=="Check GitHub and useEffect in TypeScript.");
        Expect(Profiles.Apply("first\r\nsecond\tline\x1b",Profile.Verbatim)=="first second line");
        Expect(!Native.Paste(IntPtr.Zero));
        using (var app = new Roar()) {
            app.StartWorker();
            try {
                app.Hotkey(Toggle);
                app.Await(Phase.Recording);
                Expect(app.hud.Visible && app.escape);
                app.Hotkey(Cancel);
                app.Await(Phase.Idle);
                app.Hotkey(Toggle);
                app.Await(Phase.Recording);
                app.Hotkey(Toggle);
                app.Await(Phase.Idle);
                Expect(app.worker != null);
            } finally { app.ExitThread(); }
        }
        Console.WriteLine("Profiles, control characters, no-target fallback, start, cancel, restart and stop passed.");
        return 0;
    }
}

class TestEntry {
    [STAThread]
    public static int Main(string[] args) {
        if (args.Length==1 && args[0]=="worker") {
            string command;
            while ((command=Console.ReadLine())!=null) {
                if (command=="start") Console.WriteLine("listening\nlevel 48\npartial Live preview");
                if (command=="cancel") Console.WriteLine("cancelled");
                if (command=="stop") Console.WriteLine("final dummy.wav ");
                if (command=="quit") break;
            }
            return 0;
        }
        return Roar.Test();
    }
}
