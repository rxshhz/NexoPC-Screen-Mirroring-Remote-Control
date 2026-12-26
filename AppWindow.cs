using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace NexoPC
{
    // ------------------------------------------------------------------ Idioma
    // Textos em português e inglês. Vale a escolha da pessoa; sem ela, a do instalador; sem ela, o idioma do Windows.
    static class L
    {
        public static volatile bool En = Default() == "en";

        public static string S(string pt, string en) { return En ? en : pt; }

        // Para os registros e avisos enviados ao celular: guarda os dois idiomas no mesmo texto
        // (entre caracteres de uso privado), e T() escolhe um só na hora de mostrar.
        public static string J(string pt, string en) { return "\uE000" + pt + "\uE001" + en + "\uE002"; }

        public static string T(string text)
        {
            if (text == null || text.IndexOf('\uE000') < 0) return text;
            return System.Text.RegularExpressions.Regex.Replace(text, "\uE000([^\uE000-\uE002]*)\uE001([^\uE000-\uE002]*)\uE002", En ? "$2" : "$1");
        }

        public static string Default()
        {
            try
            {
                using (var k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\NexoPC"))
                {
                    string v = k == null ? null : k.GetValue("Language") as string;
                    if (v == "pt" || v == "en") return v;
                }
            }
            catch { }
            return System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "pt" ? "pt" : "en";
        }
    }

    // ------------------------------------------------------------------ Configurações
    // Guardadas em %APPDATA%\NexoPC\config.ini (chave=valor).
    static class Settings
    {
        static readonly string file = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "NexoPC", "config.ini");

        public static int Quality;       // 0 = o celular escolhe; senão qualidade JPEG fixa
        public static int MaxWidth;      // 0 = sem limite extra; senão largura máxima da imagem
        public static int MaxFps = 60;
        public const int MinShutdownSeconds = 5, MaxShutdownSeconds = 3600;
        public static int ShutdownSeconds = 10; // contagem antes de desligar o PC
        public static bool AllowScreen = true, AllowInput = true, AllowShutdown = true, Notify = true;
        public static bool AllowAudio = true; // som do PC junto com a transmissão da tela
        public static bool FirstRun, LoadFailed;
        public static string Language = ""; // "pt" ou "en", só se a pessoa trocou na janela
        public static volatile string PairKey = ""; // chave dos celulares pareados (ver Pairing)

        public static void Load()
        {
            try
            {
                ImportOld();
                if (!File.Exists(file)) { FirstRun = true; return; }
                foreach (var line in ReadFile())
                {
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    string k = line.Substring(0, eq).Trim(), v = line.Substring(eq + 1).Trim();
                    int n;
                    bool isNum = int.TryParse(v, out n);
                    switch (k)
                    {
                        case "quality": if (isNum) Quality = n; break;
                        case "maxWidth": if (isNum) MaxWidth = n; break;
                        case "maxFps": if (isNum && n >= 5 && n <= 60) MaxFps = n; break;
                        case "shutdownSeconds":
                            if (isNum) ShutdownSeconds = Math.Max(MinShutdownSeconds, Math.Min(MaxShutdownSeconds, n));
                            break;
                        case "allowScreen": AllowScreen = v != "0"; break;
                        case "allowInput": AllowInput = v != "0"; break;
                        case "allowAudio": AllowAudio = v != "0"; break;
                        case "allowShutdown": AllowShutdown = v != "0"; break;
                        case "notify": Notify = v != "0"; break;
                        case "pairKey": PairKey = v; break;
                        case "language": if (v == "pt" || v == "en") { Language = v; L.En = v == "en"; } break;
                    }
                }
            }
            catch (Exception ex)
            {
                // Sem saber o que o usuário tinha desligado, nada fica liberado.
                LoadFailed = true;
                AllowScreen = AllowInput = AllowAudio = AllowShutdown = false;
                Journal.Add("erro", L.J("Não foi possível ler as configurações; tela, som, mouse e desligamento ficam bloqueados até reabrir o app: ", "Could not read the settings; screen, sound, mouse and shutdown stay blocked until the app is reopened: ") + ex.Message);
            }
        }

        // Antes de se chamar NexoPC, o app guardava as configurações em outra pasta.
        static void ImportOld()
        {
            string old = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PlayerRemoto", "config.ini");
            if (File.Exists(file) || !File.Exists(old)) return;
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            File.Copy(old, file);
        }

        // Antivírus ou backup podem segurar o arquivo por um instante quando o Windows inicia.
        static string[] ReadFile()
        {
            for (int attempt = 0; ; attempt++)
            {
                try { return File.ReadAllLines(file); }
                catch (IOException) { if (attempt >= 9) throw; }
                System.Threading.Thread.Sleep(200);
            }
        }

        public static void Save()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(file));
                // Grava à parte e troca no fim: uma queda no meio não deixa o arquivo pela metade
                // (o que faltasse voltaria ao padrão, ou seja, permitido).
                string temp = file + ".tmp";
                File.WriteAllLines(temp, new[]
                {
                    "quality=" + Quality, "maxWidth=" + MaxWidth, "maxFps=" + MaxFps,
                    "allowScreen=" + (AllowScreen ? 1 : 0), "allowInput=" + (AllowInput ? 1 : 0),
                    "allowShutdown=" + (AllowShutdown ? 1 : 0), "notify=" + (Notify ? 1 : 0),
                    "allowAudio=" + (AllowAudio ? 1 : 0), "shutdownSeconds=" + ShutdownSeconds,
                    "pairKey=" + PairKey, "language=" + Language,
                });
                if (File.Exists(file)) File.Replace(temp, file, null);
                else File.Move(temp, file);
            }
            catch (Exception ex) { Journal.Add("erro", L.J("Não foi possível salvar as configurações: ", "Could not save the settings: ") + ex.Message); }
        }
    }

    // ------------------------------------------------------------------ Tema
    static class T
    {
        // Conferência de desenvolvimento (--preview-window): lista controles irmãos visíveis que se
        // sobrepõem ou saem do pai, e textos que não cabem no lugar (aparecem com reticências).
        public static string Overlaps(Control root)
        {
            var sb = new System.Text.StringBuilder();
            var box = root as ScrollableControl;
            // Numa página que rola, vale a área rolável inteira.
            Rectangle area = box != null && box.AutoScroll ? box.DisplayRectangle : new Rectangle(Point.Empty, root.ClientSize);
            foreach (Control a in root.Controls)
            {
                if (!a.Visible) continue;
                if (!area.Contains(a.Bounds))
                    sb.AppendLine("FORA: " + a.GetType().Name + " \"" + a.Text + "\" " + a.Bounds + " em " + root.GetType().Name + " " + area);
                foreach (Control b in root.Controls)
                    if (b.Visible && root.Controls.GetChildIndex(b) > root.Controls.GetChildIndex(a) && a.Bounds.IntersectsWith(b.Bounds))
                        sb.AppendLine("SOBRE: " + a.GetType().Name + " \"" + a.Text + "\" " + a.Bounds + " x " + b.GetType().Name + " \"" + b.Text + "\" " + b.Bounds);
                var smooth = a as Smooth;
                bool fits = smooth == null || smooth.TextFits();
                if (a is Label)
                {
                    Size need = TextRenderer.MeasureText(a.Text, a.Font, new Size(a.Width, int.MaxValue), TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
                    fits = need.Width <= a.Width && need.Height <= a.Height;
                }
                if (!fits) sb.AppendLine("CORTADO: " + a.GetType().Name + " \"" + a.Text + "\" " + a.Bounds);
                sb.Append(Overlaps(a));
            }
            return sb.ToString();
        }

        public static bool Contrast; // tema de alto contraste do Windows: usa as cores escolhidas pela pessoa
        public static Color Bg, Side, Card, Card2, Line, Text, Muted, Accent, Accent2, OnAccent, Hover, Good, Warn, Danger;

        static void LoadColors()
        {
            Contrast = SystemInformation.HighContrast || TestContrast;
            if (Contrast)
            {
                Bg = Side = Card = Card2 = Hover = SystemColors.Window;
                Line = Text = Muted = Accent = Good = Warn = Danger = SystemColors.WindowText;
                Accent2 = SystemColors.Highlight;
                OnAccent = SystemColors.HighlightText;
                return;
            }
            Bg = Color.FromArgb(13, 17, 22);
            Side = Color.FromArgb(18, 23, 30);
            Card = Color.FromArgb(24, 30, 38);
            Card2 = Color.FromArgb(33, 41, 52);
            Line = Hover = Color.FromArgb(41, 50, 62);
            Text = Color.FromArgb(241, 244, 248);
            Muted = Color.FromArgb(146, 156, 172);
            Accent = Color.FromArgb(104, 169, 255);
            Accent2 = Color.FromArgb(59, 134, 233);
            OnAccent = Color.White;
            Good = Color.FromArgb(76, 217, 140);
            Warn = Color.FromArgb(255, 196, 84);
            Danger = Color.FromArgb(255, 107, 120);
        }

        public static float Scale = 1f;
        public static int D(float v) { return (int)Math.Round(v * Scale); }

        // Só para as prévias: escala, tamanho de tela e alto contraste simulados.
        public static float TestScale;
        public static Size TestScreen;
        public static bool TestContrast;

        public static float SystemScale()
        {
            using (var g = Graphics.FromHwnd(IntPtr.Zero)) return g.DpiX / 96f;
        }

        // Espaço útil para o conteúdo de uma janela na tela onde ela vai abrir (sem a barra de tarefas e as bordas).
        public static Size Room(Size frame)
        {
            Size area = Screen.FromPoint(Control.MousePosition).WorkingArea.Size;
            if (TestScale > 0)
            {
                float k = TestScale / SystemScale();
                frame = new Size((int)Math.Ceiling(frame.Width * k), (int)Math.Ceiling(frame.Height * k));
                area = TestScreen.IsEmpty ? new Size(9999, 9999) : new Size(TestScreen.Width, TestScreen.Height - (int)(40 * TestScale));
            }
            return new Size(area.Width - frame.Width, area.Height - frame.Height);
        }

        // Escala do Windows; em tela pequena diminui até 15% para a janela caber (o que ainda faltar, rola).
        public static float BestScale(Size design, Size room)
        {
            float dpi = TestScale > 0 ? TestScale : SystemScale();
            return Math.Max(dpi * 0.85f, Math.Min(dpi, Math.Min((float)room.Width / design.Width, (float)room.Height / design.Height)));
        }

        public static Font Title, H2, Body, Small, Bold, Icons;

        // Fontes em pixels, na mesma escala do resto do desenho.
        static Font F(string family, float points) { return new Font(family, points * 96f / 72f * Scale, GraphicsUnit.Pixel); }

        public static void Setup(float scale)
        {
            LoadColors();
            if (Title != null && scale == Scale) return;
            Scale = scale;
            Title = F("Segoe UI Semibold", 17f);
            H2 = F("Segoe UI Semibold", 11.5f);
            Body = F("Segoe UI", 10f);
            Small = F("Segoe UI", 9f);
            Bold = F("Segoe UI Semibold", 10f);
            Icons = F("Segoe MDL2 Assets", 13f);
        }

        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
        static extern int SetWindowTheme(IntPtr hwnd, string app, string ids);
        [DllImport("user32.dll")]
        static extern bool PrintWindow(IntPtr hwnd, IntPtr hdc, int flags);

        // Barra de rolagem escura (Windows 10 1809 ou mais novo; nos outros fica a normal).
        public static void DarkScroll(Control c)
        {
            if (Contrast) return;
            c.HandleCreated += delegate { try { SetWindowTheme(c.Handle, "DarkMode_Explorer", null); } catch { } };
        }

        [DllImport("user32.dll")]
        static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, int flags);

        // Só na prévia: o Windows limita uma janela à tela deste PC; aqui ela pode ser de uma tela maior.
        public static void ForceSize(Form f, Size client, Size frame)
        {
            SetWindowPos(f.Handle, IntPtr.Zero, 0, 0, client.Width + frame.Width, client.Height + frame.Height, 0x0416 /*NOMOVE | NOZORDER | NOACTIVATE | NOSENDCHANGING*/);
        }

        // Imagem da janela como o Windows a mostra (PrintWindow: a mesma ordem de desenho da tela).
        public static void Capture(Form f, string file)
        {
            for (int i = 0; i < 10; i++) { Application.DoEvents(); System.Threading.Thread.Sleep(40); }
            using (var bmp = new Bitmap(f.ClientSize.Width, f.ClientSize.Height))
            {
                using (var g = Graphics.FromImage(bmp))
                {
                    IntPtr dc = g.GetHdc();
                    try { PrintWindow(f.Handle, dc, 1 /*PW_CLIENTONLY*/); }
                    finally { g.ReleaseHdc(dc); }
                }
                bmp.Save(file, System.Drawing.Imaging.ImageFormat.Png);
            }
        }

        public static GraphicsPath Round(RectangleF r, float radius)
        {
            float d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
            var p = new GraphicsPath();
            if (d <= 0) { p.AddRectangle(r); return p; }
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        public static void Fill(Graphics g, RectangleF r, float radius, Color c)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var p = Round(r, radius)) using (var b = new SolidBrush(c)) g.FillPath(b, p);
        }

        // Contorno: no alto contraste as superfícies têm a mesma cor e só ele as separa.
        public static void Edge(Graphics g, RectangleF r, float radius)
        {
            if (Contrast) Outline(g, r, radius, Text, 1);
        }

        public static void Outline(Graphics g, RectangleF r, float radius, Color c, float width)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var p = Round(r, radius)) using (var pen = new Pen(c, width)) g.DrawPath(pen, p);
        }

        public static Label L(Control parent, string text, Font f, Color c, int x, int y, int w, int h, ContentAlignment a = ContentAlignment.TopLeft)
        {
            var l = new Label { Text = text, Font = f, ForeColor = c, BackColor = parent.BackColor, Location = new Point(x, y), Size = new Size(w, h), TextAlign = a, UseMnemonic = false, AutoEllipsis = true };
            parent.Controls.Add(l);
            return l;
        }
    }

    class Smooth : Control
    {
        readonly bool clickable;
        // clickable: recebe foco (Tab), aceita Espaço/Enter e aparece como botão para leitores de tela.
        public Smooth(bool clickable = false)
        {
            this.clickable = clickable;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            SetStyle(ControlStyles.Selectable, clickable);
            TabStop = clickable;
            if (clickable) Cursor = Cursors.Hand;
        }
        protected bool hover;
        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { if (clickable && e.Button == MouseButtons.Left) Focus(); base.OnMouseDown(e); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
        protected override void OnChangeUICues(UICuesEventArgs e) { Invalidate(); base.OnChangeUICues(e); }
        protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }
        protected override void OnClick(EventArgs e) { if (!OtherButton(e)) base.OnClick(e); }

        // O WinForms gera Click também com o botão direito e o do meio.
        protected static bool OtherButton(EventArgs e)
        {
            var m = e as MouseEventArgs;
            return m != null && m.Button != MouseButtons.Left;
        }

        // Tecla segurada (repeat) não aciona de novo.
        protected virtual bool OnKey(Keys key, bool repeat)
        {
            if (!clickable || (key != Keys.Space && key != Keys.Enter)) return false;
            if (!repeat) OnClick(EventArgs.Empty);
            return true;
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (msg.Msg == 0x0100 /*WM_KEYDOWN*/ && Enabled && OnKey(keyData, (msg.LParam.ToInt64() & 0x40000000) != 0)) return true;
            return base.ProcessCmdKey(ref msg, keyData);
        }

        // Só aparece para quem está usando o teclado, como nos botões do Windows.
        protected void FocusRing(Graphics g, float radius)
        {
            if (Focused && ShowFocusCues) T.Outline(g, new RectangleF(T.D(2), T.D(2), Width - 1 - T.D(4), Height - 1 - T.D(4)), radius - T.D(2), T.Text, Math.Max(1.5f, 1.5f * T.Scale));
        }

        public virtual bool TextFits() { return true; }
        protected static int TextWidth(string text, Font f) { return TextRenderer.MeasureText(text, f, Size.Empty, TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding).Width; }

        protected virtual AccessibleStates AccState { get { return AccessibleStates.None; } }
        protected virtual string AccValue { get { return null; } }
        protected override AccessibleObject CreateAccessibilityInstance() { return new Acc(this); }

        sealed class Acc : ControlAccessibleObject
        {
            readonly Smooth o;
            public Acc(Smooth o) : base(o) { this.o = o; }
            public override AccessibleStates State { get { return base.State | o.AccState; } }
            public override string Value { get { return o.AccValue ?? base.Value; } set { } }
            public override string DefaultAction { get { return o.clickable ? L.S("Pressionar", "Press") : base.DefaultAction; } }
            public override void DoDefaultAction() { if (o.clickable && o.Enabled) o.OnClick(EventArgs.Empty); }
        }
    }

    // Cartão arredondado (os filhos usam a cor do cartão como fundo).
    class Card : Panel
    {
        public Color Fill = T.Card;
        public Card()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = T.Card;
        }
        protected override void OnPaintBackground(PaintEventArgs e)
        {
            e.Graphics.Clear(Parent != null ? Parent.BackColor : T.Bg);
            T.Fill(e.Graphics, new RectangleF(0, 0, Width - 1, Height - 1), T.D(16), Fill);
            T.Edge(e.Graphics, new RectangleF(0, 0, Width - 1, Height - 1), T.D(16));
        }
    }

    class Btn : Smooth
    {
        public bool Primary;
        public Btn(string text, bool primary = false) : base(true) { Text = text; Primary = primary; Font = T.Bold; AccessibleRole = AccessibleRole.PushButton; }
        public override bool TextFits() { return TextWidth(Text, Font) + T.D(16) <= Width; }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Parent.BackColor);
            Color c = Primary ? (hover && !T.Contrast ? T.Accent : T.Accent2) : (hover ? T.Hover : T.Card2);
            if (!Enabled) c = T.Card2;
            T.Fill(g, new RectangleF(0, 0, Width - 1, Height - 1), Height / 2f, c);
            T.Edge(g, new RectangleF(0, 0, Width - 1, Height - 1), Height / 2f);
            FocusRing(g, Height / 2f);
            Color t = !Enabled ? (T.Contrast ? SystemColors.GrayText : T.Muted) : Primary ? T.OnAccent : T.Text;
            TextRenderer.DrawText(g, Text, Font, Rectangle.Inflate(ClientRectangle, -T.D(6), 0), t,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
        }
    }

    class Toggle : Smooth
    {
        bool on;
        public event EventHandler Changed;
        public Toggle(bool value) : base(true)
        {
            on = value; Size = new Size(T.D(46), T.D(26));
            SetStyle(ControlStyles.StandardDoubleClick, false); // dois cliques rápidos = liga e desliga
            AccessibleRole = AccessibleRole.CheckButton;
        }
        protected override AccessibleStates AccState { get { return on ? AccessibleStates.Checked : AccessibleStates.None; } }
        public bool Checked
        {
            get { return on; }
            set { if (on == value) return; Sync(value); if (Changed != null) Changed(this, EventArgs.Empty); }
        }
        // Mostra o valor atual sem avisar que mudou.
        public void Sync(bool value)
        {
            if (on == value) return;
            on = value;
            Invalidate();
            AccessibilityNotifyClients(AccessibleEvents.StateChange, -1);
        }
        protected override void OnClick(EventArgs e) { if (OtherButton(e)) return; Checked = !Checked; base.OnClick(e); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Parent.BackColor);
            T.Fill(g, new RectangleF(0, 0, Width - 1, Height - 1), Height / 2f, on ? T.Accent2 : T.Contrast ? T.Card2 : T.Line);
            T.Edge(g, new RectangleF(0, 0, Width - 1, Height - 1), Height / 2f);
            float k = Height - T.D(6);
            float x = on ? Width - k - T.D(3) : T.D(3);
            using (var b = new SolidBrush(on ? T.OnAccent : T.Muted)) g.FillEllipse(b, x, T.D(3), k - 1, k - 1);
            if (Focused && ShowFocusCues) T.Outline(g, new RectangleF(1, 1, Width - 3, Height - 3), Height / 2f - 1, T.Text, Math.Max(1.5f, 1.5f * T.Scale));
        }
    }

    // Controle segmentado: uma opção selecionada entre várias.
    class Seg : Smooth
    {
        readonly string[] labels;
        readonly int[] values;
        int index, hot = -1;
        public event EventHandler Changed;
        public Seg(string[] labels, int[] values, int value) : base(true)
        {
            this.labels = labels; this.values = values;
            index = Math.Max(0, Array.IndexOf(values, value));
            Font = T.Body;
            AccessibleRole = AccessibleRole.ComboBox;
        }
        protected override string AccValue { get { return labels[index]; } }
        public override bool TextFits()
        {
            foreach (var l in labels) if (TextWidth(l, T.Bold) + 6 > Width / labels.Length - 6) return false;
            return true;
        }
        void Pick(int i)
        {
            i = Math.Max(0, Math.Min(labels.Length - 1, i));
            if (i == index) return;
            index = i;
            Invalidate();
            AccessibilityNotifyClients(AccessibleEvents.ValueChange, -1);
            if (Changed != null) Changed(this, EventArgs.Empty);
        }
        protected override bool OnKey(Keys key, bool repeat)
        {
            if (key == Keys.Left || key == Keys.Right) { Pick(index + (key == Keys.Left ? -1 : 1)); return true; }
            return base.OnKey(key, repeat);
        }
        // Espaço, Enter ou leitor de tela: próxima opção (o mouse escolhe direto, em OnMouseDown).
        protected override void OnClick(EventArgs e) { if (!(e is MouseEventArgs)) Pick((index + 1) % labels.Length); base.OnClick(e); }
        public int Value { get { return values[index]; } }
        int At(int x) { return Math.Max(0, Math.Min(labels.Length - 1, x * labels.Length / Math.Max(1, Width))); }
        protected override void OnMouseMove(MouseEventArgs e) { int h = At(e.X); if (h != hot) { hot = h; Invalidate(); } base.OnMouseMove(e); }
        protected override void OnMouseLeave(EventArgs e) { hot = -1; base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left) Pick(At(e.X));
            base.OnMouseDown(e);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Parent.BackColor);
            T.Fill(g, new RectangleF(0, 0, Width - 1, Height - 1), Height / 2f, T.Card2);
            T.Edge(g, new RectangleF(0, 0, Width - 1, Height - 1), Height / 2f);
            float w = (float)Width / labels.Length;
            for (int i = 0; i < labels.Length; i++)
            {
                var r = new RectangleF(i * w + 3, 3, w - 6, Height - 7);
                if (i == index) T.Fill(g, r, r.Height / 2, T.Accent2);
                else if (i == hot) T.Fill(g, r, r.Height / 2, T.Hover);
                TextRenderer.DrawText(g, labels[i], i == index ? T.Bold : Font, Rectangle.Round(r), i == index ? T.OnAccent : T.Muted,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
            }
            FocusRing(g, Height / 2f);
        }
    }

    // Tempo em passos: "−  30 s  +".
    class Stepper : Smooth
    {
        static readonly int[] Steps = { 5, 10, 15, 20, 30, 45, 60, 90, 120, 180, 300, 600, 900, 1800, 3600 };
        int value, hot; // hot: -1 sobre o "−", 1 sobre o "+"
        public event EventHandler Changed;
        public Stepper(int seconds) : base(true)
        {
            value = seconds;
            Font = T.Bold;
            Size = new Size(T.D(156), T.D(38));
            AccessibleRole = AccessibleRole.SpinButton;
        }
        public int Value { get { return value; } }

        public static string Format(int s)
        {
            if (s < 60) return s + " s";
            if (s == 3600) return "1 h";
            return s / 60 + (s % 60 == 0 ? "" : ":" + (s % 60).ToString("00")) + " min";
        }

        // Um valor fora da lista (config.ini editado à mão) vai para o passo vizinho.
        void Step(int dir)
        {
            int next = value;
            if (dir > 0) { foreach (int s in Steps) if (s > value) { next = s; break; } }
            else foreach (int s in Steps) if (s < value) next = s;
            if (next == value) return;
            value = next;
            Invalidate();
            AccessibilityNotifyClients(AccessibleEvents.ValueChange, -1);
            if (Changed != null) Changed(this, EventArgs.Empty);
        }

        int Side(int x) { return x < Height ? -1 : x >= Width - Height ? 1 : 0; }
        protected override string AccValue { get { return Format(value); } }
        public override bool TextFits() { return TextWidth("1:30 min", Font) + 6 <= Width - Height * 2; }
        protected override void OnMouseMove(MouseEventArgs e) { int h = Side(e.X); if (h != hot) { hot = h; Cursor = h == 0 ? Cursors.Default : Cursors.Hand; Invalidate(); } base.OnMouseMove(e); }
        protected override void OnMouseLeave(EventArgs e) { hot = 0; base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { if (e.Button == MouseButtons.Left && Side(e.X) != 0) Step(Side(e.X)); base.OnMouseDown(e); }
        protected override void OnClick(EventArgs e) { if (!(e is MouseEventArgs)) Step(1); base.OnClick(e); }
        protected override bool OnKey(Keys key, bool repeat)
        {
            if (key == Keys.Left || key == Keys.Subtract || key == Keys.OemMinus) { Step(-1); return true; }
            if (key == Keys.Right || key == Keys.Add || key == Keys.Oemplus) { Step(1); return true; }
            return base.OnKey(key, repeat);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Parent.BackColor);
            T.Fill(g, new RectangleF(0, 0, Width - 1, Height - 1), Height / 2f, T.Card2);
            T.Edge(g, new RectangleF(0, 0, Width - 1, Height - 1), Height / 2f);
            Color off = T.Contrast ? SystemColors.GrayText : Color.FromArgb(88, 98, 114);
            for (int dir = -1; dir <= 1; dir += 2)
            {
                bool can = Enabled && (dir < 0 ? value > Steps[0] : value < Steps[Steps.Length - 1]);
                var r = new RectangleF(dir < 0 ? 3 : Width - Height + 3, 3, Height - 7, Height - 7);
                if (can && hot == dir) T.Fill(g, r, r.Height / 2, T.Hover);
                float cx = r.X + r.Width / 2, cy = r.Y + r.Height / 2, k = 5 * T.Scale;
                using (var pen = new Pen(can ? T.Accent : off, 1.8f * T.Scale))
                {
                    g.DrawLine(pen, cx - k, cy, cx + k, cy);
                    if (dir > 0) g.DrawLine(pen, cx, cy - k, cx, cy + k);
                }
            }
            TextRenderer.DrawText(g, Format(value), Font, new Rectangle(Height, 0, Width - Height * 2, Height), Enabled ? T.Text : off,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
            FocusRing(g, Height / 2f);
        }
    }

    class QrBox : Smooth
    {
        string text, message;
        bool[,] matrix;
        public void Set(string value, string fallback)
        {
            if (value == text && fallback == message) return;
            text = value; message = fallback;
            AccessibleName = string.IsNullOrEmpty(value) ? fallback : L.S("QR Code de ", "QR Code for ") + value;
            try { matrix = string.IsNullOrEmpty(value) ? null : QrCode.Encode(value); } catch { matrix = null; }
            Invalidate();
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Parent.BackColor);
            var r = new RectangleF(0, 0, Width - 1, Height - 1);
            if (matrix != null)
            {
                T.Fill(g, r, T.D(14), Color.White);
                int pad = T.D(4);
                QrCode.Draw(g, matrix, new Rectangle(pad, pad, Width - pad * 2, Height - pad * 2), Color.FromArgb(13, 17, 22), Color.White);
            }
            else
            {
                T.Fill(g, r, T.D(14), T.Card2);
                T.Edge(g, r, T.D(14));
                TextRenderer.DrawText(g, message ?? "", T.Small, Rectangle.Inflate(Rectangle.Round(r), -T.D(14), -T.D(14)), T.Muted,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
            }
        }
    }

    class NavItem : Smooth
    {
        public bool Selected;
        readonly string glyph;
        public NavItem(string glyph, string text) : base(true) { this.glyph = glyph; Text = text; Font = T.Body; AccessibleRole = AccessibleRole.PageTab; }
        protected override AccessibleStates AccState { get { return Selected ? AccessibleStates.Selected : AccessibleStates.None; } }
        public override bool TextFits() { return TextWidth(Text, T.Bold) + T.D(8) <= Width - T.D(54); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Parent.BackColor);
            if (Selected || hover) T.Fill(g, new RectangleF(0, 0, Width - 1, Height - 1), T.D(12), Selected ? T.Card2 : T.Card);
            if (Selected) T.Fill(g, new RectangleF(0, Height * 0.28f, T.D(3), Height * 0.44f), T.D(2), T.Accent);
            Color c = Selected ? T.Text : T.Muted;
            TextRenderer.DrawText(g, glyph, T.Icons, new Rectangle(T.D(14), 0, T.D(26), Height), Selected ? T.Accent : c,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            TextRenderer.DrawText(g, Text, Selected ? T.Bold : Font, new Rectangle(T.D(50), 0, Width - T.D(54), Height), c,
                TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
            FocusRing(g, T.D(12));
        }
    }

    class LogoBox : Smooth
    {
        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(Parent.BackColor);
            using (var bmp = Logo.Draw(Math.Min(Width, Height), true)) e.Graphics.DrawImage(bmp, 0, 0);
        }
    }

    // ------------------------------------------------------------------ Janela principal
    class AppWindow : Form
    {
        public const int Connect = 0, Help = 1, Stream = 2, Prefs = 3, Activity = 4;

        readonly NavItem[] nav = new NavItem[5];
        readonly Panel[] pages = new Panel[5];
        readonly Panel content;
        readonly Label serverState;
        readonly Timer timer;
        readonly Action quit;

        // Conectar
        QrBox qrHome, qrRemote;
        Label urlHome, urlRemote, statusLine, statusDetail;
        Btn copyRemote;
        // Transmissão
        Label streamNow;
        // Preferências
        Toggle startupToggle;
        // Atividade
        ListBox logList;
        long logLast;

        // Tamanho de desenho (a 100%). Precisa de 596 de altura; os outros 24 são folga.
        static readonly Size Design = new Size(920, 620), Needed = new Size(920, 596);
        readonly Size full, frame;
        readonly Icon icon;

        public AppWindow(Action quit, Action languageChanged)
        {
            this.quit = quit;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            frame = SizeFromClientSize(Size.Empty);
            Size room = T.Room(frame);
            T.Setup(T.BestScale(Needed, room));
            Text = "NexoPC";
            BackColor = T.Bg;
            ForeColor = T.Text;
            Font = T.Body;
            StartPosition = FormStartPosition.CenterScreen;
            full = new Size(T.D(Design.Width), T.D(Design.Height));
            ClientSize = new Size(Math.Min(full.Width, room.Width), Math.Min(full.Height, room.Height));
            Icon = icon = Logo.AsIcon(64);

            var side = new Panel { BackColor = T.Side, Location = Point.Empty, Size = new Size(T.D(220), ClientSize.Height), Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left };
            Controls.Add(side);
            var logo = new LogoBox { Location = new Point(T.D(22), T.D(24)), Size = new Size(T.D(40), T.D(40)) };
            side.Controls.Add(logo);
            T.L(side, "NexoPC", T.H2, T.Text, T.D(72), T.D(24), T.D(140), T.D(22));
            serverState = T.L(side, L.S("● Ativo", "● Running"), T.Small, T.Good, T.D(72), T.D(46), T.D(140), T.D(18));

            string[] glyphs = { "", "\uE897", "", "", "" };
            string[] names = { L.S("Conectar", "Connect"), L.S("Como usar", "How to use"), L.S("Transmissão", "Streaming"), L.S("Preferências", "Preferences"), L.S("Atividade", "Activity") };
            for (int i = 0; i < pages.Length; i++)
            {
                int index = i;
                nav[i] = new NavItem(glyphs[i], names[i]) { Location = new Point(T.D(12), T.D(96 + i * 50)), Size = new Size(T.D(196), T.D(44)) };
                nav[i].Click += delegate { ShowPage(index); };
                side.Controls.Add(nav[i]);
            }
            var version = T.L(side, L.S("Versão ", "Version ") + Program.Version + L.S("\nPorta ", "\nPort ") + Program.Port, T.Small, T.Muted, T.D(22), ClientSize.Height - T.D(56), T.D(180), T.D(40));
            version.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
            var language = new Btn(L.En ? "Português" : "English") { Size = new Size(T.D(120), T.D(34)), Location = new Point(T.D(20), ClientSize.Height - T.D(102)), Anchor = AnchorStyles.Bottom | AnchorStyles.Left };
            language.Click += delegate
            {
                L.En = !L.En;
                Settings.Language = L.En ? "en" : "pt";
                Settings.Save();
                // Depois do clique terminar: a janela inteira é refeita no outro idioma.
                BeginInvoke(languageChanged);
            };
            side.Controls.Add(language);

            content = new Panel { BackColor = T.Bg, Location = new Point(T.D(220), 0), Size = new Size(ClientSize.Width - T.D(220), ClientSize.Height), Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right };
            Controls.Add(content);
            pages[Connect] = BuildConnect();
            pages[Help] = BuildHelp();
            pages[Stream] = BuildStream();
            pages[Prefs] = BuildPrefs();
            pages[Activity] = BuildActivity();
            // Montadas no tamanho de desenho; numa janela menor, o que não couber rola.
            foreach (var p in pages) p.Dock = DockStyle.Fill;

            timer = new Timer { Interval = 1500 };
            timer.Tick += delegate { Refresh2(); };
            timer.Start();
            ShowPage(Connect);
        }

        Panel NewPage(string title, string subtitle)
        {
            var p = new Panel { BackColor = T.Bg, Location = Point.Empty, Size = new Size(full.Width - T.D(220), full.Height), Visible = false, AutoScroll = true, AutoScrollMargin = new Size(0, T.D(16)) };
            T.DarkScroll(p);
            content.Controls.Add(p);
            T.L(p, title, T.Title, T.Text, T.D(32), T.D(26), T.D(400), T.D(36));
            T.L(p, subtitle, T.Body, T.Muted, T.D(34), T.D(64), T.D(620), T.D(22));
            return p;
        }

        public int Page { get { for (int i = 0; i < pages.Length; i++) if (nav[i].Selected) return i; return Connect; } }

        public void ShowPage(int index)
        {
            for (int i = 0; i < pages.Length; i++)
            {
                nav[i].Selected = i == index;
                nav[i].Invalidate();
                if (i != index) pages[i].Visible = false;
            }
            pages[index].Visible = true;
            Refresh2();
        }

        // ---------------- Conectar
        Panel BuildConnect()
        {
            var p = NewPage(L.S("Conecte seu celular", "Connect your phone"), L.S("Aponte a câmera do celular para um dos códigos e toque no link que aparecer.", "Point your phone camera at one of the codes and tap the link that appears."));
            var help = new Btn(L.S("Primeira vez? Como usar", "First time? How to use")) { Size = new Size(T.D(220), T.D(36)), Location = new Point(p.Width - T.D(32 + 220), T.D(22)) };
            help.Click += delegate { ShowPage(Help); };
            p.Controls.Add(help);
            int x0 = T.D(32), gap = T.D(16), w = (p.Width - x0 * 2 - gap) / 2, y = T.D(106), h = T.D(364);

            Card c1 = ConnectCard(p, x0, y, w, h, "", L.S("No Wi-Fi de casa", "On your home Wi-Fi"), L.S("iPhone ou Android, direto no navegador. Não precisa instalar nada no celular.", "iPhone or Android, right in the browser. Nothing to install on the phone."), out qrHome, out urlHome);
            Card c2 = ConnectCard(p, x0 + w + gap, y, w, h, "", L.S("Fora de casa", "Away from home"), L.S("Pelo 4G ou outra rede, com o Tailscale ligado neste PC e no celular.", "Over 4G or another network, with Tailscale on this PC and on the phone."), out qrRemote, out urlRemote);

            var copyHome = new Btn(L.S("Copiar endereço", "Copy address")) { Size = new Size(T.D(190), T.D(34)), Location = new Point((w - T.D(190)) / 2, h - T.D(46)) };
            copyHome.Click += delegate { Copy(Net.PhoneUrl()); };
            c1.Controls.Add(copyHome);
            copyRemote = new Btn(L.S("Copiar endereço", "Copy address")) { Size = copyHome.Size, Location = copyHome.Location, Enabled = false };
            copyRemote.Click += delegate { string u = Net.TailscaleUrl(); if (u != null) Copy(u); };
            c2.Controls.Add(copyRemote);

            var status = new Card { Location = new Point(x0, y + h + T.D(14)), Size = new Size(p.Width - x0 * 2, T.D(84)) };
            p.Controls.Add(status);
            statusLine = T.L(status, "", T.H2, T.Text, T.D(22), T.D(16), status.Width - T.D(270), T.D(24));
            statusDetail = T.L(status, "", T.Small, T.Muted, T.D(22), T.D(44), status.Width - T.D(270), T.D(22));
            var openLocal = new Btn(L.S("Abrir controle neste PC", "Open control on this PC"), true) { Size = new Size(T.D(210), T.D(40)), Location = new Point(status.Width - T.D(230), T.D(22)) };
            openLocal.Click += delegate { OpenUrl("http://localhost:" + Program.Port + "/"); };
            status.Controls.Add(openLocal);
            return p;
        }

        Card ConnectCard(Panel p, int x, int y, int w, int h, string glyph, string title, string desc, out QrBox qr, out Label url)
        {
            var c = new Card { Location = new Point(x, y), Size = new Size(w, h) };
            p.Controls.Add(c);
            T.L(c, glyph, T.Icons, T.Accent, T.D(18), T.D(18), T.D(28), T.D(26));
            T.L(c, title, T.H2, T.Text, T.D(48), T.D(18), w - T.D(60), T.D(26));
            T.L(c, desc, T.Small, T.Muted, T.D(20), T.D(50), w - T.D(40), T.D(38));
            int q = Math.Min(w - T.D(40), T.D(190));
            qr = new QrBox { Location = new Point((w - q) / 2, T.D(94)), Size = new Size(q, q) };
            c.Controls.Add(qr);
            url = T.L(c, "", T.Small, T.Accent, T.D(10), T.D(94) + q + T.D(7), w - T.D(20), T.D(20), ContentAlignment.TopCenter);
            return c;
        }

        // ---------------- Como usar
        Panel BuildHelp()
        {
            var p = NewPage(L.S("Como usar", "How to use"), L.S("Do zero ao celular controlando este PC, em poucos passos.", "From zero to controlling this PC with your phone, in a few steps."));
            var manual = new Btn(L.S("Abrir manual completo", "Open full manual"), true) { Size = new Size(T.D(220), T.D(40)), Location = new Point(p.Width - T.D(32 + 220), T.D(22)) };
            manual.Click += delegate { OpenUrl("http://localhost:" + Program.Port + "/manual?lang=" + (L.En ? "en" : "pt")); };
            p.Controls.Add(manual);
            int y = T.D(106);

            var code = new Btn(L.S("Ver o código", "Show the code"));
            code.Click += delegate { ShowPage(Connect); };
            HelpStep(p, ref y, "1", L.S("Conecte o celular", "Connect the phone"),
                L.S("Ligue o celular no mesmo Wi-Fi deste PC. Abra a câmera, aponte para o código da aba Conectar e toque no link que aparecer.", "Put the phone on the same Wi-Fi as this PC. Open the camera, point it at the code on the Connect tab and tap the link that appears."), null, code);

            HelpStep(p, ref y, "2", L.S("Deixe na tela inicial, como um app", "Keep it on your home screen, like an app"),
                L.S("iPhone (Safari): toque em Compartilhar e depois em “Adicionar à Tela de Início”.\n", "iPhone (Safari): tap Share, then “Add to Home Screen”.\n") +
                L.S("Android (Chrome): toque no menu ⋮ (três pontinhos) e depois em “Adicionar à tela inicial”.", "Android (Chrome): tap the ⋮ menu (three dots), then “Add to Home screen”."), null);

            string folder = Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), "extensao-ytmusic");
            bool has = File.Exists(Path.Combine(folder, "manifest.json"));
            var copy = new Btn(L.S("1. Copiar endereço", "1. Copy address"));
            copy.Click += delegate { Copy("chrome://extensions"); };
            var copyFolder = new Btn(L.S("2. Copiar pasta da extensão", "2. Copy extension folder")) { Enabled = has };
            copyFolder.Click += delegate { Copy(folder); };
            HelpStep(p, ref y, "3", L.S("YouTube Music no celular (opcional)", "YouTube Music on the phone (optional)"),
                L.S("Para buscar e escolher músicas pelo celular, instale a extensão no Chrome deste PC (no Edge, use edge://extensions):\n", "To search and pick songs from the phone, install the extension in Chrome on this PC (in Edge, use edge://extensions):\n") +
                L.S("1. Clique em “1. Copiar endereço”, cole na barra de endereço do Chrome e aperte Enter.\n", "1. Click “1. Copy address”, paste it in the Chrome address bar and press Enter.\n") +
                L.S("2. Ligue o “Modo do desenvolvedor”, no canto superior direito da página.\n", "2. Turn on “Developer mode”, in the top right corner of the page.\n") +
                L.S("3. Clique em “2. Copiar pasta da extensão”. No Chrome, clique em “Carregar sem compactação”, cole com Ctrl+V e clique em “Selecionar pasta”.\n", "3. Click “2. Copy extension folder”. In Chrome, click “Load unpacked”, paste with Ctrl+V and click “Select Folder”.\n") +
                L.S("4. Abra music.youtube.com no Chrome e entre na sua conta. Se já estava aberto, aperte F5.", "4. Open music.youtube.com in Chrome and sign in. If it was already open, press F5."),
                has ? null : L.S("A pasta da extensão não está junto do app neste PC. Instale o NexoPC de novo pelo instalador para recebê-la.", "The extension folder is not next to the app on this PC. Run the NexoPC installer again to get it."), copy, copyFolder);

            HelpStep(p, ref y, "4", L.S("Use fora de casa (opcional)", "Use it away from home (optional)"),
                L.S("Com o Tailscale, o celular alcança este PC pelo 4G ou por outro Wi-Fi:\n", "With Tailscale, the phone reaches this PC over 4G or another Wi-Fi:\n") +
                L.S("1. Instale o Tailscale neste PC e no celular (tailscale.com) e entre com a mesma conta nos dois.\n", "1. Install Tailscale on this PC and on the phone (tailscale.com) and sign in to the same account on both.\n") +
                L.S("2. Com ele ligado, use o código “Fora de casa” da aba Conectar.", "2. With it on, use the “Away from home” code on the Connect tab."), null);
            return p;
        }

        // Cartão com a altura do próprio texto: nada é cortado em nenhuma escala.
        void HelpStep(Panel p, ref int y, string number, string title, string text, string note, params Btn[] buttons)
        {
            var c = new Card { Location = new Point(T.D(32), y), Size = new Size(p.Width - T.D(64), T.D(40)) };
            p.Controls.Add(c);
            int x = T.D(56), w = c.Width - x - T.D(20), cy = T.D(46);
            T.L(c, number, T.Title, T.Accent, T.D(18), T.D(10), T.D(34), T.D(34));
            T.L(c, title, T.H2, T.Text, x, T.D(16), w, T.D(26));
            cy = Paragraph(c, text, T.Muted, x, cy, w);
            if (note != null) cy = Paragraph(c, note, T.Warn, x, cy + T.D(6), w);
            if (buttons.Length > 0)
            {
                int bx = x;
                foreach (var b in buttons)
                {
                    b.Location = new Point(bx, cy + T.D(10));
                    b.Size = new Size(T.D(buttons.Length > 1 ? 226 : 150), T.D(36));
                    c.Controls.Add(b);
                    bx = b.Right + T.D(10);
                }
                cy += T.D(10 + 36);
            }
            c.Height = cy + T.D(16);
            y = c.Bottom + T.D(12);
        }

        static int Paragraph(Card c, string text, Color color, int x, int y, int w)
        {
            int h = TextRenderer.MeasureText(text, T.Small, new Size(w, int.MaxValue), TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height + T.D(2);
            T.L(c, text, T.Small, color, x, y, w, h);
            return y + h;
        }

        // ---------------- Transmissão
        Panel BuildStream()
        {
            var p = NewPage(L.S("Transmissão da tela", "Screen streaming"), L.S("Ajustes do espelhamento da tela deste PC no celular. Valem na hora, sem reiniciar.", "Settings for mirroring this PC's screen on the phone. They apply right away."));
            var c = new Card { Location = new Point(T.D(32), T.D(106)), Size = new Size(p.Width - T.D(64), T.D(5 * 82 + 12)) };
            p.Controls.Add(c);
            int y = T.D(6);

            var quality = new Seg(new[] { L.S("Automática", "Automatic"), L.S("Econômica", "Saver"), L.S("Equilibrada", "Balanced"), L.S("Alta", "High") }, new[] { 0, 45, 65, 85 }, Settings.Quality);
            quality.Changed += delegate { Settings.Quality = quality.Value; Settings.Save(); };
            Row(c, ref y, L.S("Qualidade da imagem", "Picture quality"), L.S("Automática deixa o celular decidir. Alta usa mais Wi-Fi.", "Automatic lets the phone decide. High uses more Wi-Fi."), quality, T.D(380));

            var res = new Seg(new[] { L.S("Automática", "Automatic"), "720p", "900p", "1080p" }, new[] { 0, 1280, 1600, 1920 }, Settings.MaxWidth);
            res.Changed += delegate { Settings.MaxWidth = res.Value; Settings.Save(); };
            Row(c, ref y, L.S("Resolução máxima", "Maximum resolution"), L.S("Limita o tamanho da imagem enviada ao celular.", "Limits the size of the picture sent."), res, T.D(380));

            var fps = new Seg(new[] { "15", "30", "60" }, new[] { 15, 30, 60 }, Settings.MaxFps);
            fps.Changed += delegate { Settings.MaxFps = fps.Value; Settings.Save(); };
            Row(c, ref y, L.S("Fluidez (quadros por segundo)", "Smoothness (frames per second)"), L.S("Menos quadros alivia o PC e redes Wi-Fi fracas.", "Fewer frames ease the PC and weak Wi-Fi."), fps, T.D(240));

            var allow = new Toggle(Settings.AllowScreen);
            allow.Changed += delegate { Settings.AllowScreen = allow.Checked; Settings.Save(); };
            Row(c, ref y, L.S("Permitir espelhar a tela", "Allow screen mirroring"), L.S("Desligado, nenhum celular consegue ver a tela deste PC.", "When off, no phone can see this PC's screen."), allow, 0);

            var sound = new Toggle(Settings.AllowAudio);
            sound.Changed += delegate { Settings.AllowAudio = sound.Checked; Settings.Save(); };
            Row(c, ref y, L.S("Permitir enviar o áudio do PC", "Allow sending the PC's audio"), L.S("O som do PC toca junto no celular durante a transmissão da tela.", "The PC's sound can also play on the phone."), sound, 0, false);

            streamNow = T.L(p, "", T.Body, T.Muted, T.D(34), c.Bottom + T.D(18), T.D(600), T.D(24));
            return p;
        }

        void Row(Card c, ref int y, string title, string desc, Control control, int width, bool line = true, Control extra = null)
        {
            int h = T.D(82);
            if (width > 0) control.Size = new Size(width, T.D(38));
            // Textos só até o controle: mais largos, ficavam por cima e "comiam" um pedaço dele.
            int textWidth = c.Width - control.Width - T.D(22 + 22 + 16) - (extra != null ? extra.Width + T.D(16) : 0);
            control.AccessibleName = title;
            control.AccessibleDescription = desc;
            T.L(c, title, T.Bold, T.Text, T.D(22), y + T.D(18), textWidth, T.D(22));
            T.L(c, desc, T.Small, T.Muted, T.D(22), y + T.D(41), textWidth, T.D(38));
            control.Location = new Point(c.Width - control.Width - T.D(22), y + (h - control.Height) / 2);
            if (extra != null)
            {
                extra.Location = new Point(control.Left - T.D(16) - extra.Width, y + (h - extra.Height) / 2);
                c.Controls.Add(extra);
            }
            c.Controls.Add(control);
            if (line)
            {
                var sep = new Panel { BackColor = T.Line, Location = new Point(T.D(22), y + h - 1), Size = new Size(c.Width - T.D(44), 1) };
                c.Controls.Add(sep);
            }
            y += h;
        }

        // ---------------- Preferências
        Panel BuildPrefs()
        {
            var p = NewPage(L.S("Preferências", "Preferences"), L.S("Como o NexoPC se comporta neste PC.", "How NexoPC behaves on this PC."));
            var c = new Card { Location = new Point(T.D(32), T.D(106)), Size = new Size(p.Width - T.D(64), T.D(4 * 82 + 12)) };
            p.Controls.Add(c);
            int y = T.D(6);

            var startup = new Toggle(Startup.IsEnabled());
            startup.Changed += delegate
            {
                try { Startup.Set(startup.Checked); }
                catch (Exception ex)
                {
                    Journal.Add("erro", L.J("Não foi possível mudar o início com o Windows: ", "Could not change starting with Windows: ") + ex.Message);
                    startup.Sync(!startup.Checked); // a chave mostra o que vale de verdade
                }
            };
            startupToggle = startup;
            Row(c, ref y, L.S("Iniciar junto com o Windows", "Start with Windows"), L.S("O PC fica pronto para o celular assim que você entra no Windows.", "The PC is ready for the phone as soon as you sign in to Windows."), startup, 0);

            var notify = new Toggle(Settings.Notify);
            notify.Changed += delegate { Settings.Notify = notify.Checked; Settings.Save(); };
            Row(c, ref y, L.S("Mostrar aviso ao iniciar", "Show a notice at startup"), L.S("Notificação com o endereço quando o app abre.", "A notification with the address when the app opens."), notify, 0);

            var input = new Toggle(Settings.AllowInput);
            input.Changed += delegate { Settings.AllowInput = input.Checked; Settings.Save(); };
            Row(c, ref y, L.S("Permitir controlar mouse e teclado", "Allow mouse and keyboard control"), L.S("Touchpad, teclado e cliques pelo celular.", "Touchpad, keyboard and clicks from the phone."), input, 0);

            var shutdown = new Toggle(Settings.AllowShutdown);
            var delay = new Stepper(Settings.ShutdownSeconds) { Enabled = Settings.AllowShutdown, AccessibleName = L.S("Tempo para cancelar antes de o PC desligar", "Time to cancel before the PC shuts down") };
            delay.Changed += delegate { Settings.ShutdownSeconds = delay.Value; Settings.Save(); };
            shutdown.Changed += delegate { Settings.AllowShutdown = delay.Enabled = shutdown.Checked; Settings.Save(); };
            Row(c, ref y, L.S("Permitir desligar o PC pelo celular", "Allow shutting down from the phone"), L.S("Tempo para cancelar antes de o PC desligar.", "Time to cancel before the PC shuts down."), shutdown, 0, false, delay);

            var folder = new Btn(L.S("Abrir pasta do app", "Open app folder")) { Location = new Point(T.D(32), c.Bottom + T.D(20)), Size = new Size(T.D(190), T.D(40)) };
            folder.Click += delegate { try { Process.Start("explorer.exe", "\"" + Path.GetDirectoryName(Application.ExecutablePath) + "\""); } catch { } };
            p.Controls.Add(folder);
            var revoke = new Btn(L.S("Desconectar todos", "Disconnect all")) { AccessibleDescription = L.S("Todos os celulares precisam ser liberados de novo", "Every phone must be allowed again"), Location = new Point(folder.Right + T.D(12), folder.Top), Size = new Size(T.D(180), T.D(40)) };
            revoke.Click += delegate
            {
                if (MessageBox.Show(this, L.S("Todos os celulares perdem o acesso a este PC e precisam ler o novo QR Code ou digitar o código.\n\nDesconectar todos?", "All phones lose access to this PC and must scan the new QR Code or enter the code.\n\nDisconnect all?"),
                    "NexoPC", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
                Pairing.DisconnectAll();
                Refresh2();
            };
            p.Controls.Add(revoke);
            var exit = new Btn(L.S("Sair do NexoPC", "Exit NexoPC")) { Location = new Point(revoke.Right + T.D(12), folder.Top), Size = new Size(T.D(210), T.D(40)) };
            exit.Click += delegate
            {
                if (MessageBox.Show(this, L.S("Fechar o NexoPC? O celular deixa de controlar este PC até você abrir o app de novo.", "Close NexoPC? The phone can no longer control this PC until you open the app again."),
                    "NexoPC", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) == DialogResult.OK) quit();
            };
            p.Controls.Add(exit);
            T.L(p, L.S("Fechar esta janela não encerra o app: ele continua perto do relógio do Windows.", "Closing this window does not exit the app: it stays near the Windows clock."), T.Small, T.Muted, T.D(34), folder.Bottom + T.D(16), T.D(620), T.D(20));
            return p;
        }

        // ---------------- Atividade
        Panel BuildActivity()
        {
            var p = NewPage(L.S("Atividade", "Activity"), L.S("Conexões, avisos e erros recentes.", "Recent connections, warnings and errors."));
            var c = new Card { Location = new Point(T.D(32), T.D(106)), Size = new Size(p.Width - T.D(64), p.Height - T.D(138)), Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left };
            p.AutoScroll = false; // aqui quem rola é a lista
            p.Controls.Add(c);
            logList = new ListBox
            {
                Location = new Point(T.D(14), T.D(14)), Size = new Size(c.Width - T.D(28), c.Height - T.D(28)),
                BorderStyle = BorderStyle.None, BackColor = T.Card, ForeColor = T.Text, DrawMode = DrawMode.OwnerDrawFixed,
                ItemHeight = T.D(30), IntegralHeight = false, Font = T.Body, AccessibleName = L.S("Atividade", "Activity"),
                Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left,
            };
            T.DarkScroll(logList);
            logList.DrawItem += DrawLogItem;
            c.Controls.Add(logList);
            var clear = new Btn(L.S("Limpar", "Clear")) { Size = new Size(T.D(110), T.D(36)), Location = new Point(p.Width - T.D(32) - T.D(110), T.D(24)) };
            clear.Click += delegate { Journal.Clear(); logList.Items.Clear(); };
            p.Controls.Add(clear);
            return p;
        }

        void DrawLogItem(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0) return;
            var item = (Journal.Entry)logList.Items[e.Index];
            var g = e.Graphics;
            bool marked = logList.Focused && (e.State & DrawItemState.Selected) != 0;
            using (var b = new SolidBrush(marked ? (T.Contrast ? T.Accent2 : T.Card2) : T.Card)) g.FillRectangle(b, e.Bounds);
            Color text = marked ? T.OnAccent : T.Text, time = marked && T.Contrast ? T.OnAccent : T.Muted;
            Color dot = item.Level == "erro" ? T.Danger : item.Level == "aviso" ? T.Warn : item.Level == "conexao" ? T.Good : item.Level == "desconexao" ? T.Muted : T.Accent;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            int s = T.D(8);
            using (var b = new SolidBrush(dot)) g.FillEllipse(b, e.Bounds.X + T.D(6), e.Bounds.Y + (e.Bounds.Height - s) / 2, s, s);
            TextRenderer.DrawText(g, item.Time.ToString("HH:mm:ss"), T.Small, new Rectangle(e.Bounds.X + T.D(22), e.Bounds.Y, T.D(70), e.Bounds.Height), time,
                TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            TextRenderer.DrawText(g, L.T(item.Text), T.Body, new Rectangle(e.Bounds.X + T.D(92), e.Bounds.Y, e.Bounds.Width - T.D(96), e.Bounds.Height), text,
                TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }

        // ---------------- Atualização periódica
        void Refresh2()
        {
            if (!Visible && !previewing) return;
            int screen = WebServer.ScreenClients, input = WebServer.InputClients, listening = WebServer.AudioClients;
            string home = Net.PhoneUrl(), remote = Net.TailscaleUrl();

            if (pages[Connect].Visible)
            {
                string typed = L.S("   ·   código ", "   ·   code ") + Pairing.PrettyCode; // para quem digita o endereço em vez de ler o QR Code
                qrHome.Set(Pairing.Link(home), null);
                urlHome.Text = home.Replace("http://", "") + typed;
                qrRemote.Set(Pairing.Link(remote), L.S("Tailscale não está conectado neste PC.\n\nInstale em tailscale.com, entre na sua conta e volte aqui.", "Tailscale is not connected on this PC.\n\nInstall it from tailscale.com, sign in and come back here."));
                urlRemote.Text = remote != null ? remote.Replace("http://", "") + typed : "";
                copyRemote.Enabled = remote != null;
                int phones = Math.Max(listening, Math.Max(screen, input));
                statusLine.Text = phones > 0 ? L.S("● Celular conectado", "● Phone connected") : L.S("● Pronto para conectar", "● Ready to connect");
                statusLine.ForeColor = phones > 0 ? T.Good : T.Accent;
                statusDetail.Text = phones > 0
                    ? (input > 0 ? L.S("Controle ativo", "Control active") : L.S("Conectado", "Connected")) + (screen > 0 ? L.S(" · espelhando a tela", " · mirroring the screen") : "") + (listening > 0 ? L.S(" · ouvindo o áudio", " · playing audio") : "")
                    : L.S("Só entra quem ler o QR Code ou digitar o código.", "Only phones with the QR Code or code can enter.");
            }
            if (pages[Stream].Visible)
                streamNow.Text = !Settings.AllowScreen ? L.S("Espelhamento desligado nas configurações.", "Mirroring is turned off in the settings.")
                    : (screen > 0 ? L.S("Transmitindo agora para ", "Streaming now to ") + screen + (screen == 1 ? L.S(" celular.", " phone.") : L.S(" celulares.", " phones.")) : L.S("Nenhum celular espelhando a tela agora.", "No phone is mirroring the screen now."))
                      + (listening > 0 ? L.S("  Áudio: ", "  Audio: ") + listening + (listening == 1 ? L.S(" celular ouvindo.", " phone listening.") : L.S(" celulares ouvindo.", " phones listening.")) : "");
            // Pode ter mudado no Gerenciador de Tarefas com a janela escondida.
            if (pages[Prefs].Visible) startupToggle.Sync(Startup.IsEnabled());
            if (pages[Activity].Visible)
            {
                var fresh = Journal.Since(logLast);
                if (fresh.Length > 0)
                {
                    int top = logList.TopIndex; // lendo mais abaixo: a linha lida não sai do lugar
                    logList.BeginUpdate();
                    foreach (var e in fresh) { logList.Items.Insert(0, e); logLast = Math.Max(logLast, e.Id); }
                    while (logList.Items.Count > 400) logList.Items.RemoveAt(logList.Items.Count - 1);
                    if (top > 0) logList.TopIndex = Math.Min(top + fresh.Length, logList.Items.Count - 1);
                    logList.EndUpdate();
                }
            }
        }

        bool previewing;

        // Renderiza uma aba em PNG (usado só para conferir o visual durante o desenvolvimento).
        public void Preview(int page, string file)
        {
            previewing = true;
            StartPosition = FormStartPosition.Manual;
            Location = new Point(-20000, -20000);
            ShowInTaskbar = false;
            Show();
            Size room = T.Room(frame);
            T.ForceSize(this, new Size(Math.Min(full.Width, room.Width), Math.Min(full.Height, room.Height)), frame);
            ShowPage(page);
            Application.DoEvents();
            File.WriteAllText(file + ".txt", "Escala " + T.Scale + ", conteúdo " + ClientSize + (pages[page].VerticalScroll.Visible ? ", rola" : "") +
                (pages[page].HorizontalScroll.Visible ? ", ROLA DE LADO" : "") + Environment.NewLine + T.Overlaps(this));
            T.Capture(this, file);
        }

        // A prévia não tira o foco do que a pessoa está usando.
        protected override bool ShowWithoutActivation { get { return previewing; } }

        void Copy(string text)
        {
            // Outro programa pode estar usando a área de transferência.
            try { Clipboard.SetText(text); } catch (Exception ex) { Journal.Add("aviso", L.J("Não foi possível copiar: ", "Could not copy: ") + ex.Message); }
        }

        static void OpenUrl(string url)
        {
            try { Process.Start(url); } catch { }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; Hide(); }
            base.OnFormClosing(e);
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            if (Visible) { Fit(true); Refresh2(); }
        }

        // A tela mudou (resolução, monitor, alto contraste) enquanto a janela estava fechada: melhor montar outra.
        public bool Outdated
        {
            get { return !Visible && (SystemInformation.HighContrast != T.Contrast || T.BestScale(Needed, T.Room(frame)) != T.Scale); }
        }

        // Mantém a janela dentro da área útil do monitor em que está.
        void Fit(bool place)
        {
            if (previewing || IsDisposed || WindowState != FormWindowState.Normal) return;
            Rectangle area = Screen.FromControl(this).WorkingArea;
            var size = new Size(Math.Min(full.Width, area.Width - frame.Width), Math.Min(full.Height, area.Height - frame.Height));
            if (size != ClientSize) { ClientSize = size; place = true; }
            if (place) Location = new Point(Math.Max(area.X, Math.Min(Left, area.Right - Width)), Math.Max(area.Y, Math.Min(Top, area.Bottom - Height)));
        }

        protected override void OnResizeEnd(EventArgs e) { base.OnResizeEnd(e); Fit(false); } // arrastada para outro monitor

        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);
            if (m.Msg == 0x007E /*WM_DISPLAYCHANGE*/ || (m.Msg == 0x001A /*WM_SETTINGCHANGE*/ && m.WParam.ToInt64() == 0x2F /*SPI_SETWORKAREA*/))
            {
                if (Visible && IsHandleCreated) BeginInvoke((Action)delegate { if (!IsDisposed && Visible) Fit(true); });
            }
        }

        protected override bool ProcessDialogKey(Keys keyData)
        {
            if (keyData == Keys.Escape) { Close(); return true; } // só esconde, como o X
            return base.ProcessDialogKey(keyData);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) timer.Dispose();
            base.Dispose(disposing);
            if (disposing) icon.Dispose();
        }
    }
}
