using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace McHost;

/// <summary>
/// A real button on the Windows desktop that starts one server with a single click: a round, glowing "game button"
/// with the server's icon. It spins while the server starts, glows green and shows the player count once it's online,
/// and throws a little confetti. Drag it to move it, drag its edge to resize it, right-click for more.
/// The buttons live in their own small process ("--buttons"), so they stay on the desktop when the app is closed.
/// </summary>
public sealed class QuickButtonForm : Form
{
    const int W = 176, H = 190;                    // canvas at 96 dpi: room around the button for confetti and glow
    const float CX = 88, CY = 74, R = 46;          // the button
    public readonly string ServerId;
    readonly System.Windows.Forms.Timer timer = new();
    readonly ContextMenuStrip menu = new();
    readonly ToolTip tip = new() { InitialDelay = 700, ReshowDelay = 300 };
    readonly List<Bit> bits = new();
    readonly Random rnd = new();
    float dpi = 1, userScale = 1;
    float scale => dpi * userScale;
    Bitmap icon;
    string iconKey, name = "", flash;
    DateTime flashUntil;
    ServerStatus status = ServerStatus.Stopped;
    ServerStatus? seen;
    int players;
    Color tint = Color.FromArgb(94, 196, 74);
    bool hover, rim, pressed, dragging, resizing, onTop, dirty = true;
    Point downAt, startPos;
    DateTime menuClosedAt;
    bool ignoreClick;
    PointF center;
    float startDist, startScale;
    float hoverT, pressT, spin, pulse, pop, shake;
    long lastTicks;

    struct Bit { public float X, Y, VX, VY, Life, Max, Size, Rot, VR; public Color C; }

    public QuickButtonForm(QuickButtonHost.Entry e)
    {
        ServerId = e.ServerId;
        onTop = e.OnTop;
        userScale = Math.Clamp(e.Size <= 0 ? 1 : e.Size, 0.6f, 2.2f);
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        TopMost = onTop;
        Text = "Quick start";
        Cursor = Cursors.Hand;
        AccessibleRole = AccessibleRole.PushButton;
        dpi = DeviceDpi / 96f;
        Size = new Size((int)Math.Ceiling(W * scale), (int)Math.Ceiling(H * scale));
        Location = e.Pos is { Length: 2 } && OnSomeScreen(new Point(e.Pos[0], e.Pos[1])) ? new Point(e.Pos[0], e.Pos[1]) : QuickButtonHost.DefaultSpot(Size);
        timer.Interval = 16;
        timer.Tick += (_, _) => Tick();
        menu.Opening += (_, e) => { BuildMenu(); e.Cancel = false; };   // it's empty until now, which would cancel the first opening
        menu.Closed += (_, _) => menuClosedAt = DateTime.Now;
        tip.SetToolTip(this, "Click to start · Drag to move · Drag the edge to resize · Right-click for more");
    }

    static bool OnSomeScreen(Point p) => Screen.AllScreens.Any(s => s.WorkingArea.Contains(new Point(p.X + 40, p.Y + 40)));

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= 0x80000 /* layered */ | 0x80 /* tool window: no taskbar button */ | 0x08000000 /* never takes focus */;
            return cp;
        }
    }

    protected override bool ShowWithoutActivation => true;

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        dpi = DeviceDpi / 96f;
        Size = new Size((int)Math.Ceiling(W * scale), (int)Math.Ceiling(H * scale));
        ApplyLayer();
        Tick();
        timer.Start();
    }

    /// <summary>On the desktop (owned by it, so "Show desktop" leaves it alone) or above every window.</summary>
    void ApplyLayer()
    {
        if (!IsHandleCreated) return;
        TopMost = onTop;
        var desktop = onTop ? IntPtr.Zero : QuickNative.FindWindow("Progman", null);
        QuickNative.SetWindowLongPtr(Handle, -8 /* GWLP_HWNDPARENT */, desktop);
        if (!onTop) QuickNative.SetWindowPos(Handle, (IntPtr)1 /* bottom */, 0, 0, 0, 0, 0x0013 /* no size, move, activate */);
    }

    /// <summary>Settings changed in the app (keep on top).</summary>
    public void Apply(QuickButtonHost.Entry e)
    {
        if (e.OnTop != onTop) { onTop = e.OnTop; ApplyLayer(); }
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x0021) { m.Result = (IntPtr)3; return; }           // WM_MOUSEACTIVATE: click without stealing focus
        if (m.Msg == 0x02E0)                                             // WM_DPICHANGED
        {
            dpi = (m.WParam.ToInt64() & 0xFFFF) / 96f;
            var r = Marshal.PtrToStructure<QuickNative.RECT>(m.LParam);
            Bounds = new Rectangle(r.Left, r.Top, (int)Math.Ceiling(W * scale), (int)Math.Ceiling(H * scale));
            dirty = true;
            Render();
            return;
        }
        base.WndProc(ref m);
    }

    // ------------------------------------------------------------------ input: click, drag to move, drag the edge to resize

    PointF CenterOnScreen => new(Left + CX * scale, Top + CY * scale);

    /// <summary>Is the mouse on the button's colored edge (where dragging resizes it)?</summary>
    bool OnRim(Point client)
    {
        float dx = client.X - CX * scale, dy = client.Y - CY * scale, d = MathF.Sqrt(dx * dx + dy * dy), r = R * scale;
        return d >= r * 0.8f && d <= r * 1.18f;
    }

    protected override void OnMouseEnter(EventArgs e) { hover = true; Wake(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { hover = false; if (!resizing) { pressed = false; rim = false; Cursor = Cursors.Hand; } Wake(); base.OnMouseLeave(e); }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        ignoreClick = menu.Visible || (DateTime.Now - menuClosedAt).TotalMilliseconds < 400;   // this click just closes the menu
        if (menu.Visible) menu.Close();
        if (e.Button == MouseButtons.Left && !ignoreClick)
        {
            pressed = true;
            dragging = resizing = false;
            downAt = Cursor.Position;
            startPos = Location;
            if (OnRim(e.Location))
            {
                center = CenterOnScreen;
                startDist = Math.Max(10, Dist(Cursor.Position, center));
                startScale = userScale;
                resizing = true;
            }
            Wake();
        }
        base.OnMouseDown(e);
    }

    static float Dist(Point p, PointF c) => MathF.Sqrt((p.X - c.X) * (p.X - c.X) + (p.Y - c.Y) * (p.Y - c.Y));

    protected override void OnMouseMove(MouseEventArgs e)
    {
        bool moved = Math.Abs(Cursor.Position.X - downAt.X) + Math.Abs(Cursor.Position.Y - downAt.Y) > 6;
        if (pressed && resizing && (dragging || moved))
        {
            dragging = true;
            SetUserScale(Math.Clamp(startScale * Dist(Cursor.Position, center) / startDist, 0.6f, 2.2f));
        }
        else if (pressed && !resizing && (dragging || moved))
        {
            dragging = true;
            Location = new Point(startPos.X + Cursor.Position.X - downAt.X, startPos.Y + Cursor.Position.Y - downAt.Y);
        }
        else if (!pressed)
        {
            bool r = OnRim(e.Location);
            if (r != rim) { rim = r; Cursor = r ? Cursors.SizeNWSE : Cursors.Hand; Wake(); }
        }
        base.OnMouseMove(e);
    }

    /// <summary>A new size, keeping the button's middle where it is.</summary>
    void SetUserScale(float s)
    {
        if (Math.Abs(s - userScale) < 0.005f) return;
        userScale = s;
        int w = (int)Math.Ceiling(W * scale), h = (int)Math.Ceiling(H * scale);
        Bounds = new Rectangle((int)(center.X - CX * scale), (int)(center.Y - CY * scale), w, h);
        dirty = true;
        Render();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left && pressed)
        {
            pressed = false;
            if (dragging) QuickButtonHost.Save(ServerId, Location, resizing ? userScale : null, null);
            else Press();
            dragging = resizing = false;
            Wake();
        }
        else if (e.Button == MouseButtons.Right && !ignoreClick)
        {
            menu.Show(Cursor.Position);
            // a menu of a window that never takes focus would stay open forever: let it take focus, so clicking anywhere else closes it
            QuickNative.SetForegroundWindow(menu.Handle);
        }
        ignoreClick = false;
        base.OnMouseUp(e);
    }

    /// <summary>The click: start a stopped server; otherwise open it in the app.</summary>
    void Press()
    {
        if (QuickButtonHost.Info(ServerId) is not ButtonInfo s) return;
        if (s.Status is ServerStatus.Stopped or ServerStatus.Crashed)
        {
            if (!s.Ready) { Flash("It isn't installed yet"); return; }
            Burst(26, 1f);
            pop = 1;
            QuickButtonHost.Start(ServerId, this);
        }
        else if (s.Status == ServerStatus.Installing) Flash("Still installing...");
        else QuickButtonHost.Open(ServerId);
    }

    public void Flash(string text)
    {
        if (IsDisposed) return;
        flash = text.Length > 60 ? text[..57] + "..." : text;
        flashUntil = DateTime.Now.AddSeconds(5);
        shake = 1;
        Wake();
    }

    void BuildMenu()
    {
        menu.Items.Clear();
        if (QuickButtonHost.Info(ServerId) is not ButtonInfo s) return;
        if (s.Status is ServerStatus.Stopped or ServerStatus.Crashed)
            menu.Items.Add("Start " + s.Name, null, (_, _) => Press()).Font = new Font(menu.Font, FontStyle.Bold);
        if (s.Status is ServerStatus.Running or ServerStatus.Starting)
        {
            menu.Items.Add("Stop the server", null, (_, _) => QuickButtonHost.Post(ServerId, "stop", this));
            if (s.Status == ServerStatus.Running) menu.Items.Add("Restart the server", null, (_, _) => QuickButtonHost.Post(ServerId, "restart", this));
        }
        menu.Items.Add("Open in Ferrite Hosting", null, (_, _) => QuickButtonHost.Open(ServerId));
        menu.Items.Add(new ToolStripSeparator());
        var top = new ToolStripMenuItem("Keep on top of other windows") { Checked = onTop };
        top.Click += (_, _) => { onTop = !onTop; ApplyLayer(); QuickButtonHost.Save(ServerId, null, null, onTop); };
        menu.Items.Add(top);
        menu.Items.Add("Normal size", null, (_, _) => { center = CenterOnScreen; SetUserScale(1); QuickButtonHost.Save(ServerId, Location, 1, null); });
        menu.Items.Add("Remove this button", null, (_, _) => QuickButtonHost.Remove(ServerId));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Close this menu", null, (_, _) => menu.Close());
    }

    // ------------------------------------------------------------------ animation

    void Wake() { dirty = true; if (timer.Interval != 16) timer.Interval = 16; }

    void Burst(int n, float power)
    {
        if (!QuickButtonHost.Animations) return;
        Color[] pal = { Color.FromArgb(94, 214, 96), Color.FromArgb(255, 205, 64), Color.FromArgb(90, 169, 255), Color.FromArgb(255, 122, 217), Color.White, tint };
        for (int i = 0; i < n; i++)
        {
            double a = rnd.NextDouble() * Math.PI * 2;
            float sp = (110 + (float)rnd.NextDouble() * 170) * power, life = 0.8f + (float)rnd.NextDouble() * 0.6f;
            bits.Add(new Bit
            {
                X = CX + (float)Math.Cos(a) * R * 0.7f, Y = CY + (float)Math.Sin(a) * R * 0.7f,
                VX = (float)Math.Cos(a) * sp, VY = (float)Math.Sin(a) * sp - 140 * power,
                Life = life, Max = life, Size = 3 + (float)rnd.NextDouble() * 3.5f,
                Rot = (float)rnd.NextDouble() * 90, VR = (float)(rnd.NextDouble() - 0.5) * 720, C = pal[rnd.Next(pal.Length)],
            });
        }
    }

    static float Approach(float v, float target, float speed, float dt) =>
        v < target ? Math.Min(target, v + speed * dt) : Math.Max(target, v - speed * dt);

    void Tick()
    {
        long now = Stopwatch.GetTimestamp();
        float dt = lastTicks == 0 ? 0.016f : Math.Min(0.1f, (now - lastTicks) / (float)Stopwatch.Frequency);
        lastTicks = now;
        if (QuickButtonHost.Info(ServerId) is not ButtonInfo s) return;

        status = s.Status;
        players = s.Players;
        if (name != s.Name) { name = s.Name ?? ""; AccessibleName = "Start " + name; dirty = true; }
        var c = QuickStart.ParseColor(s.Color);
        if (c != tint) { tint = c; dirty = true; }
        var key = QuickStart.IconKey(s.Folder, s.Icon);
        if (key != iconKey) { icon?.Dispose(); icon = QuickStart.ServerIcon(s.Folder, s.Icon); iconKey = key; dirty = true; }
        if (seen != status)
        {
            if (seen == ServerStatus.Starting && status == ServerStatus.Running) { Burst(44, 1.25f); pop = 1; }
            if (status == ServerStatus.Crashed && seen != null) shake = 1;
            seen = status;
            tip.SetToolTip(this, status switch
            {
                ServerStatus.Running => "Online! Click to open it in Ferrite Hosting · Right-click for more",
                ServerStatus.Starting => "Starting... · Right-click for more",
                _ => "Click to start " + name + " · Drag to move · Drag the edge to resize · Right-click for more",
            });
            dirty = true;
        }
        if (flash != null && DateTime.Now > flashUntil) { flash = null; dirty = true; }

        bool anim = QuickButtonHost.Animations;
        float hT = hover ? 1 : 0, pT = pressed && !dragging && !resizing ? 1 : 0;
        bool moving = hoverT != hT || pressT != pT || pop > 0 || shake > 0 || bits.Count > 0
                      || status is ServerStatus.Starting or ServerStatus.Stopping || (status == ServerStatus.Running && anim);
        hoverT = Approach(hoverT, hT, 7, dt);
        pressT = Approach(pressT, pT, 14, dt);
        pop = Math.Max(0, pop - dt * 2.2f);
        shake = Math.Max(0, shake - dt * 2.5f);
        spin = (spin + dt * 420) % 360;
        pulse = (pulse + dt * 0.7f) % 1;
        for (int i = bits.Count - 1; i >= 0; i--)
        {
            var b = bits[i];
            b.VY += 520 * dt; b.VX *= 1 - 0.9f * dt;
            b.X += b.VX * dt; b.Y += b.VY * dt; b.Rot += b.VR * dt; b.Life -= dt;
            if (b.Life <= 0) bits.RemoveAt(i); else bits[i] = b;
        }
        if (moving || dirty) Render();
        timer.Interval = moving ? 16 : 300;
    }

    // ------------------------------------------------------------------ drawing

    void Render()
    {
        if (!IsHandleCreated || IsDisposed) return;
        dirty = false;
        using var bmp = new Bitmap(Width, Height, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(Color.Transparent);
            g.ScaleTransform(scale, scale);
            Draw(g);
            if (rim || resizing)
            {
                // the "drag me to resize" hint: a dashed ring with small arrows
                using var pen = new Pen(Color.FromArgb(220, 255, 255, 255), 2f) { DashStyle = DashStyle.Dash };
                float rr = R + 9;
                g.DrawEllipse(pen, CX - rr, CY - rr, 2 * rr, 2 * rr);
                using var f = new Font("Segoe UI", 11f, FontStyle.Bold, GraphicsUnit.Pixel);
                g.DrawString(resizing ? $"{Math.Round(userScale * 100)}%" : "↔", f, Brushes.White, CX + rr * 0.62f, CY - rr * 0.98f);
            }
        }
        QuickNative.Present(this, bmp);
    }

    /// <summary>Draws the whole button into a 96-dpi canvas (also used to make the app's preview pictures).</summary>
    public void Draw(Graphics g)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        Color ring = status switch
        {
            ServerStatus.Running => Color.FromArgb(70, 214, 96),
            ServerStatus.Starting => Color.FromArgb(255, 196, 61),
            ServerStatus.Stopping => Color.FromArgb(255, 138, 61),
            ServerStatus.Crashed => Color.FromArgb(255, 93, 108),
            ServerStatus.Installing => Color.FromArgb(150, 156, 190),
            _ => tint,
        };
        float ease = pop > 0 ? (float)Math.Sin(pop * Math.PI) * pop : 0;
        float grow = 1 + 0.06f * hoverT - 0.05f * pressT + 0.12f * ease;
        float sx = shake > 0 ? (float)Math.Sin(shake * 40) * 5 * shake : 0;
        float cx = CX + sx, cy = CY + 2.5f * pressT, r = R * grow, depth = 6 * (1 - pressT);

        // glow (online: slow breathing, hover: soft light)
        float glow = status == ServerStatus.Running ? 0.45f + 0.25f * (float)Math.Sin(pulse * Math.PI * 2) : 0;
        glow = Math.Max(glow, 0.32f * hoverT);
        if (glow > 0) Glow(g, cx, cy, r + 18, ring, glow);

        // shadow on the "ground"
        using (var sh = new GraphicsPath())
        {
            sh.AddEllipse(cx - r * 0.85f, CY + R + 4, r * 1.7f, 12);
            using var pb = new PathGradientBrush(sh) { CenterColor = Color.FromArgb(110, 0, 0, 0), SurroundColors = new[] { Color.FromArgb(0, 0, 0, 0) } };
            g.FillPath(pb, sh);
        }

        // the 3D side, the rim and the face
        using (var side = new SolidBrush(Mix(ring, Color.Black, 0.5f))) g.FillEllipse(side, cx - r, cy - r + depth, 2 * r, 2 * r);
        using (var lg = new LinearGradientBrush(new RectangleF(cx - r, cy - r, 2 * r, 2 * r), Mix(ring, Color.White, 0.3f), Mix(ring, Color.Black, 0.18f), 90f))
            g.FillEllipse(lg, cx - r, cy - r, 2 * r, 2 * r);
        float fr = r - 7;
        var face = Mix(Color.FromArgb(24, 27, 56), tint, 0.16f);
        using (var fp = new GraphicsPath())
        {
            fp.AddEllipse(cx - fr, cy - fr, 2 * fr, 2 * fr);
            using var pg = new PathGradientBrush(fp) { CenterPoint = new PointF(cx, cy - fr * 0.35f), CenterColor = Mix(face, Color.White, 0.18f), SurroundColors = new[] { Mix(face, Color.Black, 0.3f) } };
            g.FillPath(pg, fp);
        }

        // the server's icon
        if (icon != null)
        {
            float sz = 52 * grow;
            var old = g.InterpolationMode;
            g.InterpolationMode = icon.Width <= 64 ? InterpolationMode.NearestNeighbor : InterpolationMode.HighQualityBicubic;
            var pom = g.PixelOffsetMode;
            if (icon.Width <= 64) g.PixelOffsetMode = PixelOffsetMode.Half;
            using (var ia = new System.Drawing.Imaging.ImageAttributes())
            {
                var cm = new System.Drawing.Imaging.ColorMatrix { Matrix00 = 0, Matrix11 = 0, Matrix22 = 0, Matrix33 = 0.35f };
                ia.SetColorMatrix(cm);
                g.DrawImage(icon, new[] { new PointF(cx - sz / 2 + 1.5f, cy - sz / 2 + 3), new PointF(cx + sz / 2 + 1.5f, cy - sz / 2 + 3), new PointF(cx - sz / 2 + 1.5f, cy + sz / 2 + 3) },
                    new RectangleF(0, 0, icon.Width, icon.Height), GraphicsUnit.Pixel, ia);
            }
            g.DrawImage(icon, new RectangleF(cx - sz / 2, cy - sz / 2, sz, sz), new RectangleF(0, 0, icon.Width, icon.Height), GraphicsUnit.Pixel);
            g.InterpolationMode = old;
            g.PixelOffsetMode = pom;
        }

        // glossy shine
        using (var gp = new GraphicsPath())
        {
            gp.AddEllipse(cx - fr * 0.8f, cy - fr * 0.94f, fr * 1.6f, fr * 0.92f);
            using var gb = new LinearGradientBrush(new RectangleF(cx - fr, cy - fr * 0.95f, 2 * fr, fr * 0.95f), Color.FromArgb(95, 255, 255, 255), Color.FromArgb(0, 255, 255, 255), 90f);
            g.FillPath(gb, gp);
        }

        // spinner while it starts or stops
        if (status is ServerStatus.Starting or ServerStatus.Stopping)
        {
            using var p1 = new Pen(Color.FromArgb(240, 255, 255, 255), 4.5f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            using var p2 = new Pen(Color.FromArgb(120, 255, 255, 255), 4.5f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            float rr = r + 6;
            g.DrawArc(p1, cx - rr, cy - rr, 2 * rr, 2 * rr, spin, 85);
            g.DrawArc(p2, cx - rr, cy - rr, 2 * rr, 2 * rr, spin + 180, 45);
        }

        // badges: play when it's off, the player count when it's on
        if (status is ServerStatus.Stopped or ServerStatus.Crashed) PlayBadge(g, cx + r * 0.7f, cy + r * 0.7f, 14);
        if (status == ServerStatus.Running) PlayersBadge(g, cx + r * 0.62f, cy - r * 0.8f, players);

        // confetti
        foreach (var b in bits)
        {
            int a = (int)(255 * Math.Clamp(b.Life / b.Max * 1.6f, 0, 1));
            using var br = new SolidBrush(Color.FromArgb(a, b.C));
            var st = g.Save();
            g.TranslateTransform(b.X, b.Y);
            g.RotateTransform(b.Rot);
            g.FillRectangle(br, -b.Size / 2, -b.Size / 2, b.Size, b.Size);
            g.Restore(st);
        }

        Label(g, ring);
    }

    void Label(Graphics g, Color ring)
    {
        string line2 = flash ?? status switch
        {
            ServerStatus.Running => players switch { 0 => "Online · waiting for players", 1 => "Online · 1 player", _ => $"Online · {players} players" },
            ServerStatus.Starting => "Starting...",
            ServerStatus.Stopping => "Stopping...",
            ServerStatus.Crashed => "Crashed · click to start",
            ServerStatus.Installing => "Installing...",
            _ => "Click to start",
        };
        using var f1 = new Font("Segoe UI", 13.5f, FontStyle.Bold, GraphicsUnit.Pixel);
        using var f2 = new Font("Segoe UI", 12f, FontStyle.Regular, GraphicsUnit.Pixel);
        string n = Fit(g, name, f1, 150);
        var s1 = g.MeasureString(n, f1);
        var s2 = g.MeasureString(line2, f2);
        float w = Math.Min(170, Math.Max(s1.Width, s2.Width) + 22), h = 42, x = CX - w / 2, y = CY + R + 18;
        using (var path = Round(new RectangleF(x, y, w, h), 12))
        {
            using var bg = new SolidBrush(Color.FromArgb(232, 17, 19, 40));
            g.FillPath(bg, path);
            using var border = new Pen(Color.FromArgb((int)(130 + 100 * hoverT), ring), 1.6f);
            g.DrawPath(border, path);
        }
        using var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Near, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };
        g.DrawString(n, f1, Brushes.White, new RectangleF(x + 4, y + 4, w - 8, 20), sf);
        using var c2 = new SolidBrush(flash != null ? Color.FromArgb(255, 140, 150) : Mix(ring, Color.White, 0.35f));
        g.DrawString(line2, f2, c2, new RectangleF(x + 4, y + 22, w - 8, 18), sf);
    }

    static string Fit(Graphics g, string s, Font f, float max)
    {
        if (g.MeasureString(s, f).Width <= max) return s;
        while (s.Length > 1 && g.MeasureString(s + "...", f).Width > max) s = s[..^1];
        return s.TrimEnd() + "...";
    }

    static void PlayBadge(Graphics g, float x, float y, float r)
    {
        using (var sh = new SolidBrush(Color.FromArgb(90, 0, 0, 0))) g.FillEllipse(sh, x - r, y - r + 2, 2 * r, 2 * r);
        using (var b = new LinearGradientBrush(new RectangleF(x - r, y - r, 2 * r, 2 * r), Color.FromArgb(120, 230, 110), Color.FromArgb(46, 160, 67), 90f))
            g.FillEllipse(b, x - r, y - r, 2 * r, 2 * r);
        using (var p = new Pen(Color.FromArgb(220, 255, 255, 255), 2f)) g.DrawEllipse(p, x - r, y - r, 2 * r, 2 * r);
        float t = r * 0.5f;
        g.FillPolygon(Brushes.White, new[] { new PointF(x - t * 0.6f, y - t), new PointF(x - t * 0.6f, y + t), new PointF(x + t, y) });
    }

    static void PlayersBadge(Graphics g, float x, float y, int n)
    {
        string text = n.ToString();
        using var f = new Font("Segoe UI", 12f, FontStyle.Bold, GraphicsUnit.Pixel);
        float tw = g.MeasureString(text, f).Width, w = tw + 26, h = 22;
        var rect = new RectangleF(x - w / 2, y - h / 2, w, h);
        using (var path = Round(rect, 11))
        {
            using var b = new LinearGradientBrush(rect, Color.FromArgb(110, 225, 120), Color.FromArgb(40, 150, 60), 90f);
            g.FillPath(b, path);
            using var p = new Pen(Color.FromArgb(220, 255, 255, 255), 1.6f);
            g.DrawPath(p, path);
        }
        // a tiny person
        float px = rect.X + 9, py = y;
        g.FillEllipse(Brushes.White, px - 3, py - 6, 6, 6);
        g.FillPie(Brushes.White, px - 5, py, 10, 10, 180, 180);
        g.DrawString(text, f, Brushes.White, rect.X + 15, y - 8.5f);
    }

    static void Glow(Graphics g, float x, float y, float r, Color c, float strength)
    {
        using var path = new GraphicsPath();
        path.AddEllipse(x - r, y - r, 2 * r, 2 * r);
        using var pb = new PathGradientBrush(path)
        {
            CenterColor = Color.FromArgb((int)(200 * Math.Clamp(strength, 0, 1)), c),
            SurroundColors = new[] { Color.FromArgb(0, c) },
        };
        pb.SetBlendTriangularShape(0.5f);
        g.FillPath(pb, path);
    }

    static GraphicsPath Round(RectangleF r, float rad)
    {
        var p = new GraphicsPath();
        float d = rad * 2;
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    public static Color Mix(Color a, Color b, float t) =>
        Color.FromArgb(a.A, (int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));

    protected override void Dispose(bool disposing)
    {
        if (disposing) { timer.Dispose(); menu.Dispose(); tip.Dispose(); icon?.Dispose(); }
        base.Dispose(disposing);
    }
}

/// <summary>What a desktop button shows about its server.</summary>
public sealed class ButtonInfo
{
    public string Name = "", Color, Icon, Folder;
    public ServerStatus Status;
    public int Players;
    public bool Ready = true;
}

/// <summary>
/// The desktop buttons' own little process ("Ferrite Hosting.exe --buttons"). It keeps the buttons on the desktop
/// even when the app is closed: while the app runs it shows the servers' live state (through the app's local API),
/// and when the app is closed a click starts it quietly in the tray with that server.
/// The buttons and their places are kept in data\desktop-buttons.json (the app adds and removes them there).
/// </summary>
public static class QuickButtonHost
{
    public sealed class Entry
    {
        public string ServerId { get; set; }
        public int[] Pos { get; set; }              // x, y on the screen
        public float Size { get; set; } = 1;        // 1 = normal size
        public bool OnTop { get; set; }
    }

    static readonly object gate = new();
    static string FilePath => Path.Combine(Paths.Data, "desktop-buttons.json");
    static string EndpointPath => Path.Combine(Paths.Data, "app.endpoint");

    public static List<Entry> Load()
    {
        lock (gate) { try { return Json.ReadFile<List<Entry>>(FilePath) ?? new(); } catch { return new(); } }
    }

    public static void Update(Action<List<Entry>> change)
    {
        lock (gate)
        {
            var list = Load();
            change(list);
            try { Json.WriteFile(FilePath, list); } catch (Exception ex) { Log.Warn("Desktop buttons: " + ex.Message); }
        }
    }

    public static void Save(string id, Point? pos, float? size, bool? onTop) => Update(list =>
    {
        var e = list.FirstOrDefault(x => x.ServerId == id);
        if (e == null) return;
        if (pos is Point p) e.Pos = new[] { p.X, p.Y };
        if (size is float s) e.Size = (float)Math.Round(s, 2);
        if (onTop is bool t) e.OnTop = t;
    });

    public static void Remove(string id) => Update(list => list.RemoveAll(x => x.ServerId == id));

    /// <summary>" --root ..." when the app's folder isn't next to the exe (for commands the app starts or saves).</summary>
    public static string RootArg(string exe)
    {
        string r = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Paths.Root));
        string d = Path.TrimEndingDirectorySeparator(Path.GetDirectoryName(exe) ?? "");
        return r.Equals(d, StringComparison.OrdinalIgnoreCase) ? "" : $" --root \"{r}\"";
    }

    /// <summary>Starts the app itself (from the buttons' process: the real app exe, not the buttons' copy).</summary>
    static void Spawn(string args, string exe = null)
    {
        try
        {
            exe ??= App.Options.AppExe ?? Environment.ProcessPath;
            Process.Start(new ProcessStartInfo(exe, args + RootArg(exe)) { UseShellExecute = false });
        }
        catch (Exception ex) { Log.Warn("Desktop buttons: " + ex.Message); }
    }

    // ------------------------------------------------------------------ called by the app

    /// <summary>The app is up: tell the buttons how to reach it, and make sure they're showing.</summary>
    public static void AppStarted()
    {
        var old = SettingsStore.Current.QuickButtons;   // buttons from the first version lived in settings.json
        if (old.Count > 0)
        {
            Update(list => { foreach (var b in old) if (!list.Any(e => e.ServerId == b.ServerId)) list.Add(new Entry { ServerId = b.ServerId, Pos = b.Pos, OnTop = b.OnTop }); });
            SettingsStore.Update(s => s.QuickButtons.Clear());
        }
        try { File.WriteAllText(EndpointPath, App.Web.BaseUrl + "\n" + App.Web.Token); } catch { }
        WatchFile();
        EnsureRunning();
    }

    public static void AppStopped() => Util.TryDelete(EndpointPath);

    static FileSystemWatcher watcher;
    static System.Threading.Timer notify;

    /// <summary>In the app: when the buttons file changes (from the button's own menu too), the screens get the new state.</summary>
    static void WatchFile()
    {
        try
        {
            Directory.CreateDirectory(Paths.Data);
            notify = new System.Threading.Timer(_ => { try { App.Events.Broadcast("quickstart", QuickStart.State()); } catch { } }, null, Timeout.Infinite, Timeout.Infinite);
            watcher = new FileSystemWatcher(Paths.Data, Path.GetFileName(FilePath))
            {
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size | NotifyFilters.CreationTime,
            };
            void Changed() => notify.Change(250, Timeout.Infinite);   // a short pause: one notice per save
            watcher.Changed += (_, _) => Changed();
            watcher.Created += (_, _) => Changed();
            watcher.Deleted += (_, _) => Changed();
            watcher.Renamed += (_, _) => Changed();
            watcher.EnableRaisingEvents = true;
        }
        catch (Exception ex) { Log.Warn("Desktop buttons: " + ex.Message); }
    }

    static string RestartFlag => Path.Combine(Paths.Data, "buttons.restart");
    static System.Threading.Timer retry;
    static int retries;

    public static void EnsureRunning()
    {
        if (Load().Count == 0) return;
        // the buttons keep running after the app closes, so they run from their own copy of the exe:
        // otherwise they'd lock "Ferrite Hosting.exe" and updating the app would fail ("file in use")
        string exe = Environment.ProcessPath, copy = Path.Combine(Paths.Data, "bin", "Ferrite Hosting Buttons.exe");
        if (!string.IsNullOrEmpty(typeof(QuickButtonHost).Assembly.Location)) copy = exe;   // not one single file (a dev build): can't run from a copy
        else try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(copy));
            var src = new FileInfo(exe);
            var dst = new FileInfo(copy);
            if (!dst.Exists || dst.Length != src.Length || dst.LastWriteTimeUtc != src.LastWriteTimeUtc)
            {
                File.Copy(exe, copy, true);
                File.SetLastWriteTimeUtc(copy, src.LastWriteTimeUtc);
            }
        }
        catch
        {
            // an older button process still runs from the copy: ask it to step aside, then start the new version
            if (File.Exists(copy) && ++retries <= 5)
            {
                try { File.WriteAllText(RestartFlag, "1"); } catch { }
                retry ??= new System.Threading.Timer(_ => { retry = null; EnsureRunning(); }, null, 3000, Timeout.Infinite);
                return;
            }
            if (!File.Exists(copy)) copy = exe;
        }
        retries = 0;
        Spawn($"--buttons --app \"{exe}\"", copy);       // only one runs; a second one quits right away
    }

    // ------------------------------------------------------------------ the buttons' process

    static readonly Dictionary<string, QuickButtonForm> open = new();
    static readonly Dictionary<string, ButtonInfo> infos = new();
    static readonly Dictionary<string, DateTime> starting = new();
    static readonly HttpClient http = new() { Timeout = TimeSpan.FromSeconds(60) };
    static Dictionary<string, (ServerConfig cfg, string folder)> configs = new();
    static DateTime configsAt;
    static (string url, string token)? api;
    static bool syncing;
    public static bool Animations = true;

    public static int Run()
    {
        string name = "FerriteButtons_" + Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(Paths.Root.ToLowerInvariant())))[..12];
        using var mutex = new Mutex(true, name, out bool first);
        if (!first) return 0;
        ApplicationConfiguration.Initialize();
        // so everything after an "await" comes back to this thread (windows must live on the thread that runs the message loop)
        SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
        var t = new System.Windows.Forms.Timer { Interval = 1000 };
        t.Tick += async (_, _) => await SyncAsync();
        t.Start();
        _ = SyncAsync();
        Application.Run();
        return 0;
    }

    public static ButtonInfo Info(string id) => infos.TryGetValue(id, out var i) ? i : null;

    static async Task SyncAsync()
    {
        if (syncing) return;
        syncing = true;
        try
        {
            var list = Load();
            bool restart = File.Exists(RestartFlag);   // the app was updated: it starts the new version of the buttons
            if (restart) Util.TryDelete(RestartFlag);
            if (list.Count == 0 || restart) { foreach (var f in open.Values.ToList()) f.Close(); open.Clear(); Application.Exit(); return; }
            await RefreshAsync(list);
            foreach (var id in open.Keys.Where(k => !list.Any(e => e.ServerId == k) || !infos.ContainsKey(k)).ToList()) { open[id].Close(); open.Remove(id); }
            foreach (var e in list)
            {
                if (!infos.ContainsKey(e.ServerId)) continue;
                if (open.TryGetValue(e.ServerId, out var f)) { f.Apply(e); continue; }
                var form = new QuickButtonForm(e);
                open[e.ServerId] = form;
                form.Show();
                if (e.Pos == null) Save(e.ServerId, form.Location, null, null);
            }
        }
        catch (Exception ex) { Log.Warn("Desktop buttons: " + ex.Message); }
        finally { syncing = false; }
    }

    /// <summary>The servers' state: live from the app while it runs, otherwise from their files.</summary>
    static async Task RefreshAsync(List<Entry> list)
    {
        if (DateTime.Now - configsAt > TimeSpan.FromSeconds(20)) LoadConfigs();
        JsonArray snaps = null;
        (string url, string token)? ep = null;
        try
        {
            var lines = File.Exists(EndpointPath) ? File.ReadAllLines(EndpointPath) : null;
            if (lines is { Length: >= 2 }) ep = (lines[0].Trim(), lines[1].Trim());
        }
        catch { }
        if (ep is { } e0)
        {
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Get, e0.url + "/api/servers");
                req.Headers.Add("X-Token", e0.token);
                using var cts = new CancellationTokenSource(2500);
                using var res = await http.SendAsync(req, cts.Token);
                if (res.IsSuccessStatusCode) snaps = JsonNode.Parse(await res.Content.ReadAsStringAsync()) as JsonArray;
            }
            catch { }
        }
        api = snaps != null ? ep : null;
        foreach (var e in list)
        {
            var snap = snaps?.FirstOrDefault(x => x?["id"]?.ToString() == e.ServerId);
            configs.TryGetValue(e.ServerId, out var c);
            if (snap == null && (snaps != null || c.cfg == null)) { infos.Remove(e.ServerId); continue; }
            var info = Info(e.ServerId) ?? new ButtonInfo();
            if (snap != null)
            {
                info.Name = snap.Str("name"); info.Color = snap.Str("color"); info.Icon = snap.Str("icon"); info.Folder = snap.Str("folder");
                info.Status = Enum.TryParse<ServerStatus>(snap.Str("status"), true, out var st) ? st : ServerStatus.Stopped;
                info.Players = (snap["players"] as JsonArray)?.Count ?? 0;
                info.Ready = snap.Str("installState") == "ready";
                if (info.Status != ServerStatus.Stopped) starting.Remove(e.ServerId);
            }
            else
            {
                info.Name = c.cfg.Name; info.Color = c.cfg.Color; info.Icon = c.cfg.Icon; info.Folder = c.folder;
                info.Ready = c.cfg.InstallState == "ready";
                info.Status = PidAlive(c.folder) ? ServerStatus.Running : ServerStatus.Stopped;   // still running in the background?
                info.Players = 0;
            }
            if (starting.TryGetValue(e.ServerId, out var until))
            {
                if (DateTime.Now < until && info.Status == ServerStatus.Stopped && (snap == null || DateTime.Now < until.AddSeconds(-50))) info.Status = ServerStatus.Starting;
                else if (DateTime.Now >= until) starting.Remove(e.ServerId);
            }
            infos[e.ServerId] = info;
        }
    }

    static void LoadConfigs()
    {
        configsAt = DateTime.Now;
        var st = Json.ReadFile<AppSettings>(Paths.SettingsFile);
        Animations = st?.Animations ?? true;
        var folders = new List<string>();
        try
        {
            string root = string.IsNullOrWhiteSpace(st?.ServersFolder) ? Paths.DefaultServers : st.ServersFolder;
            if (Directory.Exists(root)) folders.AddRange(Directory.GetDirectories(root));
        }
        catch { }
        if (st?.ExtraServers != null) folders.AddRange(st.ExtraServers);
        var d = new Dictionary<string, (ServerConfig, string)>();
        foreach (var f in folders.Distinct(StringComparer.OrdinalIgnoreCase))
            try
            {
                var c = Json.ReadFile<ServerConfig>(Path.Combine(f, ServerInstance.ConfigFileName));
                if (c?.Id != null) d[c.Id] = (c, f);
            }
            catch { }
        configs = d;
    }

    static bool PidAlive(string folder)
    {
        try
        {
            var f = Path.Combine(folder, "mcsh-server.pid");
            if (!File.Exists(f)) return false;
            var j = JsonNode.Parse(File.ReadAllText(f));
            using var p = Process.GetProcessById((int)j["pid"]);
            return !p.HasExited && p.StartTime.ToUniversalTime().Ticks == (long)j["start"];
        }
        catch { return false; }
    }

    // ------------------------------------------------------------------ what the buttons do

    /// <summary>Starts the server: through the app if it's open, otherwise by starting the app quietly in the tray.</summary>
    public static void Start(string id, QuickButtonForm f)
    {
        starting[id] = DateTime.Now.AddSeconds(60);
        if (api == null) { Spawn($"--start {id} --tray"); return; }
        Post(id, "start", f);
    }

    public static async void Post(string id, string action, QuickButtonForm f)
    {
        if (api is not { } a) { f.Flash("Open Ferrite Hosting first"); return; }
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, $"{a.url}/api/servers/{id}/{action}") { Content = new StringContent("{}", Encoding.UTF8, "application/json") };
            req.Headers.Add("X-Token", a.token);
            using var res = await http.SendAsync(req);
            if (res.IsSuccessStatusCode) return;
            string msg = "That didn't work";
            try { msg = JsonNode.Parse(await res.Content.ReadAsStringAsync())?["error"]?.ToString() ?? msg; } catch { }
            starting.Remove(id);
            f.Flash(msg);
        }
        catch (Exception ex) { starting.Remove(id); f.Flash(ex.Message); }
    }

    /// <summary>Shows the server's page in the app (and opens the app if it's closed).</summary>
    public static void Open(string id) => Spawn($"--open {id}");

    /// <summary>Top-right corner of the main screen, next to the buttons already there.</summary>
    public static Point DefaultSpot(Size size)
    {
        var wa = Screen.PrimaryScreen!.WorkingArea;
        int x = wa.Right - size.Width - 24, y = wa.Top + 24;
        while (open.Values.Any(f => Math.Abs(f.Left - x) < size.Width / 2 && Math.Abs(f.Top - y) < size.Height / 2) && x > wa.Left + size.Width)
            x -= size.Width + 8;
        return new Point(x, y);
    }
}

/// <summary>The app's side: which servers have a desktop button (kept in data\desktop-buttons.json).</summary>
public static class QuickButtons
{
    public static bool IsOn(string id) => QuickButtonHost.Load().Any(e => e.ServerId == id);
    public static bool OnTop(string id) => QuickButtonHost.Load().FirstOrDefault(e => e.ServerId == id)?.OnTop == true;

    public static void Set(string id, bool on, bool? onTop)
    {
        QuickButtonHost.Update(list =>
        {
            var e = list.FirstOrDefault(x => x.ServerId == id);
            if (!on) list.RemoveAll(x => x.ServerId == id);
            else if (e == null) list.Add(new QuickButtonHost.Entry { ServerId = id, OnTop = onTop == true });
            else if (onTop != null) e.OnTop = onTop.Value;
        });
        if (on) QuickButtonHost.EnsureRunning();
    }
}

static class QuickNative
{
    [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] public struct SIZE { public int CX, CY; }
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential, Pack = 1)] public struct BLENDFUNCTION { public byte BlendOp, BlendFlags, SourceConstantAlpha, AlphaFormat; }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindow(string cls, string title);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] public static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int index, IntPtr value);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr hdcDst, ref POINT pptDst, ref SIZE psize, IntPtr hdcSrc, ref POINT pptSrc, int crKey, ref BLENDFUNCTION pblend, int dwFlags);
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr hWnd);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr hDC);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr hdc);
    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr hDC, IntPtr h);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr h);

    /// <summary>Puts a 32-bit picture with real transparency on a layered window.</summary>
    public static void Present(Form f, Bitmap bmp)
    {
        IntPtr screen = GetDC(IntPtr.Zero), mem = CreateCompatibleDC(screen), hbmp = IntPtr.Zero, old = IntPtr.Zero;
        try
        {
            hbmp = bmp.GetHbitmap(Color.FromArgb(0));
            old = SelectObject(mem, hbmp);
            var size = new SIZE { CX = bmp.Width, CY = bmp.Height };
            var src = new POINT();
            var dst = new POINT { X = f.Left, Y = f.Top };
            var blend = new BLENDFUNCTION { BlendOp = 0, BlendFlags = 0, SourceConstantAlpha = 255, AlphaFormat = 1 };
            UpdateLayeredWindow(f.Handle, screen, ref dst, ref size, mem, ref src, 0, ref blend, 2);
        }
        finally
        {
            if (old != IntPtr.Zero) SelectObject(mem, old);
            if (hbmp != IntPtr.Zero) DeleteObject(hbmp);
            DeleteDC(mem);
            ReleaseDC(IntPtr.Zero, screen);
        }
    }
}
