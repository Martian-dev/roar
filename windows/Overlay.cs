using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

// A nonactivating surface keeps focus, selection and caret in the destination.
sealed class Overlay : Form {
    static readonly Color Mint = Color.FromArgb(116, 241, 184);
    static readonly Color Muted = Color.FromArgb(179, 189, 195);
    readonly Timer hide = new Timer();
    readonly Font title = new Font("Segoe UI Semibold", 10f);
    readonly Font body = new Font("Segoe UI", 10f);
    readonly Font digits = new Font("Consolas", 10f);
    readonly int[] peaks = new int[28];
    string label = "", detail = "", elapsed = "";
    bool active;
    readonly float scale;

    public Overlay() {
        using (Graphics g = CreateGraphics()) scale = g.DpiX / 96f;
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        TopMost = true;
        DoubleBuffered = true;
        BackColor = Color.FromArgb(22, 26, 32);
        hide.Tick += delegate { hide.Stop(); Hide(); };
    }

    protected override bool ShowWithoutActivation { get { return true; } }
    protected override CreateParams CreateParams {
        get { var cp = base.CreateParams; cp.ExStyle |= 0x08000000 | 0x80; return cp; }
    }
    int Px(int n) { return (int)Math.Round(n * scale); }

    public void Display(string status, string text, int timeout) {
        hide.Stop();
        active = timeout == 0;
        label = status;
        detail = text;
        elapsed = "";
        Array.Clear(peaks, 0, peaks.Length);
        Rectangle screen = Screen.FromHandle(Native.GetForegroundWindow()).WorkingArea;
        int w = Px(442), h = Px(82);
        Bounds = new Rectangle(screen.Left + (screen.Width-w)/2, screen.Bottom-h-Px(32), w, h);
        using (var path = new GraphicsPath()) {
            int d = Px(38);
            path.AddArc(0,0,d,d,180,90); path.AddArc(w-d,0,d,d,270,90);
            path.AddArc(w-d,h-d,d,d,0,90); path.AddArc(0,h-d,d,d,90,90);
            path.CloseFigure();
            Region = new Region(path);
        }
        if (!Visible) Show();
        Invalidate();
        if (!active) { hide.Interval = timeout; hide.Start(); }
    }

    public void UpdateText(string text) {
        detail = text;
        Invalidate();
    }

    public void Level(int peak, TimeSpan time) {
        Array.Copy(peaks,1,peaks,0,peaks.Length-1);
        peaks[peaks.Length-1] = Math.Min(20, (int)(Math.Sqrt(peak) * 3.4));
        elapsed = ((int)time.TotalMinutes).ToString("00") + ":" + time.Seconds.ToString("00");
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e) {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var brush = new SolidBrush(Mint)) {
            g.FillEllipse(brush, Px(21), Px(21), Px(9), Px(9));
            if (active) {
                for (int i=0; i<peaks.Length; ++i) {
                    int h = Math.Max(3, peaks[i]);
                    g.FillRectangle(brush,Px(234+i*4),Px(26)-Px(h)/2,Px(2),Px(h));
                }
            }
        }
        var flags = TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter;
        TextRenderer.DrawText(g,label,title,new Rectangle(Px(39),Px(11),Px(active?188:380),Px(29)),Mint,flags);
        TextRenderer.DrawText(g,elapsed,digits,new Rectangle(Px(351),Px(11),Px(70),Px(29)),Muted,flags|TextFormatFlags.Right);
        string tail = detail;
        if (tail.Length > 100) tail = tail.Substring(tail.Length-100);
        while (tail.Length > 4 && TextRenderer.MeasureText(g,tail,body).Width > Width-Px(55))
            tail = tail.Substring(2);
        if (tail.Length < detail.Length) tail = "…" + tail;
        TextRenderer.DrawText(g,tail,body,new Rectangle(Px(18),Px(39),Width-Px(36),Px(29)),Color.WhiteSmoke,flags);
    }

    public static Icon MakeIcon() {
        using (var bitmap = new Bitmap(32,32))
        using (var g = Graphics.FromImage(bitmap))
        using (var pen = new Pen(Mint,3.2f)) {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.FillEllipse(Brushes.Black,0,0,32,32);
            pen.StartCap = pen.EndCap = LineCap.Round;
            int[] heights = {3,7,10,6,2};
            for (int i=0;i<5;i++) g.DrawLine(pen,6+i*5,16-heights[i],6+i*5,16+heights[i]);
            var handle = bitmap.GetHicon();
            try { return (Icon)Icon.FromHandle(handle).Clone(); }
            finally { Native.DestroyIcon(handle); }
        }
    }

    protected override void Dispose(bool disposing) {
        if (disposing) { hide.Dispose(); title.Dispose(); body.Dispose(); digits.Dispose(); }
        base.Dispose(disposing);
    }
}
