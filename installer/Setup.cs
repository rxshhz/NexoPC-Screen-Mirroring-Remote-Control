using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("NexoPC Setup")]
[assembly: AssemblyProduct("NexoPC")]
[assembly: AssemblyCompany("NexoPC")]
[assembly: AssemblyVersion(NexoPCSetup.App.Version + ".0")]
[assembly: AssemblyFileVersion(NexoPCSetup.App.Version + ".0")]

namespace NexoPCSetup
{
    // ------------------------------------------------------------------ Idioma
    // Textos em português e inglês. Vale a escolha da pessoa; sem ela, a do instalador; sem ela, o idioma do Windows.
    static class L
    {
        public static volatile bool En = Default() == "en";

        public static string S(string pt, string en) { return En ? en : pt; }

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

    static class App
    {
        public const string Name = "NexoPC";
        public const string Version = Build.Version; // gerado pelo build-installer.ps1 a partir de Program.cs
        public const string Exe = "NexoPC.exe";
        public const string Uninstaller = "Uninstall.exe";
        public const string RegKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\NexoPC";
        public const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        // Onde o Gerenciador de Tarefas guarda "Desabilitado" para os itens de RunKey.
        public const string ApprovedKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
        public const string FirewallRule = "NexoPC";
        public const int Port = 8765;

        [STAThread]
        static int Main(string[] args)
        {
            SetProcessDPIAware();
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            if (args.Length >= 1 && args[0] == "/uninstall") return Uninstall.Run(args.Length >= 2 ? args[1] : null);
            // --preview etapa arquivo.png [escala] [LARGURAxALTURA da tela] [contraste]
            if (args.Length >= 3 && args[0] == "--preview")
            {
                T.TestContrast = Array.IndexOf(args, "contraste") >= 0;
                if (args.Length >= 4) float.TryParse(args[3], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out T.TestScale);
                if (args.Length >= 5 && args[4].IndexOf('x') > 0)
                {
                    var wh = args[4].Split('x');
                    T.TestScreen = new Size(int.Parse(wh[0]), int.Parse(wh[1]));
                }
                L.En = Array.IndexOf(args, "en") >= 0;
                using (var w = new Wizard()) w.Preview(int.Parse(args[1]), args[2]);
                return 0;
            }
            // Dois cliques em Uninstall.exe na pasta do app: desinstala (sem isto, abria o instalador).
            if (string.Equals(Path.GetFileName(Application.ExecutablePath), Uninstaller, StringComparison.OrdinalIgnoreCase)) return Uninstall.Run(null);
            // Trocar o idioma na primeira tela refaz o assistente no mesmo lugar.
            Point? at = null;
            for (bool again = true; again; )
                using (var w = new Wizard())
                {
                    if (at.HasValue) { w.StartPosition = FormStartPosition.Manual; w.Location = at.Value; }
                    Application.Run(w);
                    again = w.LanguageChanged;
                    at = w.Location;
                }
            return 0;
        }

        [DllImport("user32.dll")]
        static extern bool SetProcessDPIAware();

        public static string InstalledLocation()
        {
            try
            {
                using (var k = Registry.LocalMachine.OpenSubKey(RegKey))
                    if (k != null) return k.GetValue("InstallLocation") as string;
            }
            catch { }
            return null;
        }

        // Última escolha da pessoa (instalações antigas não gravaram: vale o recomendado).
        public static bool FirewallWanted()
        {
            try
            {
                using (var k = Registry.LocalMachine.OpenSubKey(RegKey))
                    return k == null || !(k.GetValue("Firewall") is int) || (int)k.GetValue("Firewall") != 0;
            }
            catch { return true; }
        }

        public static bool SameFolder(string a, string b)
        {
            try { return string.Equals(Path.GetFullPath(a.Trim('"', ' ')).TrimEnd('\\'), Path.GetFullPath(b.Trim('"', ' ')).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase); }
            catch { return false; }
        }

        // Tudo o que o instalador já colocou na pasta do app, nesta versão e nas anteriores.
        static readonly string[] Files =
        {
            Exe, "PlayerRemoto.apk", Uninstaller, @"extensao-ytmusic\config.js", @"extensao-ytmusic\manifest.json", @"extensao-ytmusic\background.js",
            @"extensao-ytmusic\content.js", @"extensao-ytmusic\page.js", @"extensao-ytmusic\pasta-errada.html", @"extensao-ytmusic\COMO INSTALAR.txt",
            @"extensao-ytmusic\icons\icon16.png", @"extensao-ytmusic\icons\icon48.png", @"extensao-ytmusic\icons\icon128.png",
        };

        // Atualização em outra pasta: apaga a cópia antiga (só os arquivos do app; as pastas só saem vazias).
        // Devolve o que não deu para apagar.
        public static string RemoveOldCopy(string old)
        {
            old = old.Trim('"', ' ');
            string left = "";
            foreach (var name in Files)
            {
                string path = Path.Combine(old, name);
                if (!File.Exists(path)) continue;
                try { Retry(delegate { File.Delete(path); }); } catch { left += "\n" + path; }
            }
            foreach (var folder in new[] { @"extensao-ytmusic\icons", "extensao-ytmusic", "" })
                try { Directory.Delete(Path.Combine(old, folder)); } catch { }
            return left;
        }

        // Devolve se o programa terminou com sucesso.
        public static bool RunHidden(string exe, string args)
        {
            try
            {
                var psi = new ProcessStartInfo(exe, args) { UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden };
                using (var p = Process.Start(psi)) return p.WaitForExit(20000) && p.ExitCode == 0;
            }
            catch { return false; }
        }

        public static string Netsh { get { return Path.Combine(Environment.SystemDirectory, "netsh.exe"); } }

        public static void RemoveFirewall()
        {
            RunHidden(Netsh, "advfirewall firewall delete rule name=\"" + FirewallRule + "\"");
        }

        // Libera só a rede local e o Tailscale (100.64.0.0/10), só TCP na porta do app.
        public static bool AddFirewall(string exe)
        {
            RemoveFirewall();
            // Se alguém clicou em "Cancelar" no aviso do Windows, ficou uma regra de BLOQUEIO para este
            // programa, que vale mais que a de permissão: o celular nunca conectaria.
            RunHidden(Netsh, "advfirewall firewall delete rule name=all dir=in program=\"" + exe + "\"");
            return RunHidden(Netsh, "advfirewall firewall add rule name=\"" + FirewallRule + "\" dir=in action=allow enable=yes profile=any " +
                "program=\"" + exe + "\" protocol=TCP localport=" + Port + " remoteip=LocalSubnet,100.64.0.0/10 " +
                "description=\"" + L.S("Permite que o celular conecte ao NexoPC (rede local e Tailscale).", "Lets the phone connect to NexoPC (local network and Tailscale).") + "\"");
        }

        public static void StopRunning()
        {
            foreach (var name in new[] { "NexoPC", "PlayerRemoto" }) // o nome antigo do app
            foreach (var p in Process.GetProcessesByName(name))
            {
                try { p.Kill(); p.WaitForExit(5000); } catch { }
                p.Dispose();
            }
        }

        // Antivírus ou o próprio app ainda fechando podem segurar o arquivo por um instante.
        public static void Retry(Action action)
        {
            for (int i = 0; ; i++)
            {
                try { action(); return; }
                catch (Exception) { if (i >= 9) throw; }
                Thread.Sleep(300);
                StopRunning();
            }
        }

        // Abre pelo Explorer, para o app NÃO herdar o modo administrador do instalador. O atalho leva o "/show".
        public static void Launch(string exe)
        {
            string target = File.Exists(StartMenuLink) ? StartMenuLink : exe;
            Process.Start(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), "\"" + target + "\"");
        }

        public static void Shortcut(string lnk, string target, string workDir)
        {
            Type t = Type.GetTypeFromProgID("WScript.Shell");
            object shell = Activator.CreateInstance(t);
            try
            {
                object s = t.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { lnk });
                Type st = s.GetType();
                st.InvokeMember("TargetPath", BindingFlags.SetProperty, null, s, new object[] { target });
                st.InvokeMember("Arguments", BindingFlags.SetProperty, null, s, new object[] { "/show" });
                st.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, s, new object[] { workDir });
                st.InvokeMember("Description", BindingFlags.SetProperty, null, s, new object[] { L.S("Controle o PC pelo celular", "Control the PC from your phone") });
                st.InvokeMember("IconLocation", BindingFlags.SetProperty, null, s, new object[] { target + ",0" });
                st.InvokeMember("Save", BindingFlags.InvokeMethod, null, s, null);
                Marshal.FinalReleaseComObject(s);
            }
            finally { Marshal.FinalReleaseComObject(shell); }
        }

        public static string StartMenuLink { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), Name + ".lnk"); } }
        public static string DesktopLink { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), Name + ".lnk"); } }

        public static byte[] Payload(string name)
        {
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
            {
                if (s == null) return null;
                var ms = new MemoryStream();
                s.CopyTo(ms);
                return ms.ToArray();
            }
        }

        // Extensão do YouTube Music (para Chrome e Edge): vai na pasta do app, e a pessoa a carrega no navegador.
        // Os arquivos ficam no instalador com o caminho no nome, ex.: "extensao-ytmusic/icons/icon16.png".
        const string ExtPrefix = "extensao-ytmusic/";

        public static void InstallExtension(string dir)
        {
            foreach (var name in Assembly.GetExecutingAssembly().GetManifestResourceNames())
            {
                if (!name.StartsWith(ExtPrefix)) continue;
                string file = Path.Combine(dir, name.Replace('/', '\\'));
                byte[] data = Payload(name);
                Directory.CreateDirectory(Path.GetDirectoryName(file));
                Retry(delegate { File.WriteAllBytes(file, data); });
            }
            // Senha só deste PC, que liga a extensão ao app (o app a lê, mas não pode gravar em Program Files).
            // A que já existe nunca é trocada: a extensão carregada no navegador deixaria de conectar.
            string config = Path.Combine(dir, "extensao-ytmusic", "config.js");
            if (File.Exists(config) && System.Text.RegularExpressions.Regex.IsMatch(File.ReadAllText(config), "PR_TOKEN\\s*=\\s*'[A-Za-z0-9]{24,}'")) return;
            var random = new byte[32];
            using (var rng = new System.Security.Cryptography.RNGCryptoServiceProvider()) rng.GetBytes(random);
            File.WriteAllText(config, "// Gerado pelo NexoPC. A senha liga esta extensão ao app deste PC (não compartilhe).\n" +
                "var PR_PORT = " + Port + ";\nvar PR_TOKEN = '" + BitConverter.ToString(random).Replace("-", "").ToLowerInvariant() + "';\n");
        }

        // Apaga só os arquivos que o instalador criou; as pastas só saem se ficarem vazias. Devolve o que sobrou.
        public static string RemoveExtension(string dir)
        {
            string root = Path.Combine(dir, "extensao-ytmusic"), left = "";
            if (!Directory.Exists(root)) return left;
            var files = new System.Collections.Generic.List<string> { Path.Combine(root, "config.js") };
            foreach (var name in Assembly.GetExecutingAssembly().GetManifestResourceNames())
                if (name.StartsWith(ExtPrefix)) files.Add(Path.Combine(dir, name.Replace('/', '\\')));
            foreach (var path in files)
                try { if (File.Exists(path)) Retry(delegate { File.Delete(path); }); }
                catch { left += "\n" + path; }
            try { Directory.Delete(Path.Combine(root, "icons")); } catch { }
            try { Directory.Delete(root); } catch { }
            return left;
        }
    }

    // ------------------------------------------------------------------ Desinstalação
    static class Uninstall
    {
        public static int Run(string dir)
        {
            // Instalações antigas em "D:\Pasta\" gravaram o comando com \" no fim: sobra uma aspa no caminho.
            if (dir != null) dir = dir.Trim('"', ' ');
            if (string.IsNullOrEmpty(dir)) dir = Path.GetDirectoryName(Application.ExecutablePath);
            dir = dir.TrimEnd('\\');
            if (MessageBox.Show(L.S("Remover o NexoPC deste PC?\n\nO celular deixa de controlar este computador.", "Remove NexoPC from this PC?\n\nThe phone will no longer control this computer."),
                    L.S("Desinstalar NexoPC", "Uninstall NexoPC"), MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return 1;

            App.StopRunning();
            App.RemoveFirewall();
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(App.RunKey, true))
                    if (k != null) k.DeleteValue("NexoPC", false);
            }
            catch { }
            try { File.Delete(App.StartMenuLink); } catch { }
            try { File.Delete(App.DesktopLink); } catch { }
            try { Registry.LocalMachine.DeleteSubKeyTree(App.RegKey, false); } catch { }
            string left = "";
            foreach (var f in new[] { App.Exe, "PlayerRemoto.apk" })
            {
                string path = Path.Combine(dir, f);
                try { App.Retry(delegate { File.Delete(path); }); } catch { if (File.Exists(path)) left += "\n" + path; }
            }

            left += App.RemoveExtension(dir);
            if (left.Length == 0)
                MessageBox.Show(L.S("O NexoPC foi removido.\n\nSe você usava a extensão do YouTube Music, remova-a também no navegador (chrome://extensions ou edge://extensions).", "NexoPC was removed.\n\nIf you used the YouTube Music extension, remove it from the browser too (chrome://extensions or edge://extensions)."), L.S("Desinstalar NexoPC", "Uninstall NexoPC"), MessageBoxButtons.OK, MessageBoxIcon.Information);
            else
                MessageBox.Show(L.S("O NexoPC foi removido, mas estes arquivos não puderam ser apagados:\n", "NexoPC was removed, but these files could not be deleted:\n") + left, L.S("Desinstalar NexoPC", "Uninstall NexoPC"), MessageBoxButtons.OK, MessageBoxIcon.Warning);

            // O próprio desinstalador está em uso: um cmd oculto apaga ele e a pasta logo depois.
            // Só depois do aviso acima: enquanto ele está aberto, o arquivo não pode ser apagado.
            try { Process.Start(CleanupCommand(dir)); } catch { }
            return 0;
        }

        // "rmdir" sem /s: a pasta só sai se estiver vazia (nunca apaga arquivos de outros).
        static ProcessStartInfo CleanupCommand(string dir)
        {
            return new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"),
                "/c ping 127.0.0.1 -n 3 > nul & del /f /q \"" + Path.Combine(dir, App.Uninstaller) + "\" & rmdir /q \"" + dir + "\"")
            { UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden, WorkingDirectory = Environment.SystemDirectory };
        }
    }

    // ------------------------------------------------------------------ Visual
    static class T
    {
        // Conferência de desenvolvimento (--preview): lista controles irmãos visíveis que se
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
        public static Color Bg, Bar, Card, Card2, Line, Text, Muted, Accent, Accent2, OnAccent, Hover, Good;

        static void LoadColors()
        {
            Contrast = SystemInformation.HighContrast || TestContrast;
            if (Contrast)
            {
                Bg = Bar = Card = Card2 = Hover = SystemColors.Window;
                Line = Text = Muted = Accent = Good = SystemColors.WindowText;
                Accent2 = SystemColors.Highlight;
                OnAccent = SystemColors.HighlightText;
                return;
            }
            Bg = Color.FromArgb(13, 17, 22);
            Bar = Color.FromArgb(18, 23, 30);
            Card = Color.FromArgb(24, 30, 38);
            Card2 = Color.FromArgb(33, 41, 52);
            Line = Hover = Color.FromArgb(41, 50, 62);
            Text = Color.FromArgb(241, 244, 248);
            Muted = Color.FromArgb(146, 156, 172);
            Accent = Color.FromArgb(104, 169, 255);
            Accent2 = Color.FromArgb(59, 134, 233);
            OnAccent = Color.White;
            Good = Color.FromArgb(76, 217, 140);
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

        public static Font Big, Title, Body, Small, Bold;

        // Fontes em pixels, na mesma escala do resto do desenho.
        static Font F(string family, float points) { return new Font(family, points * 96f / 72f * Scale, GraphicsUnit.Pixel); }

        public static void Setup(float scale)
        {
            LoadColors();
            Scale = scale;
            Big = F("Segoe UI Semibold", 19f);
            Title = F("Segoe UI Semibold", 15f);
            Body = F("Segoe UI", 10f);
            Small = F("Segoe UI", 9f);
            Bold = F("Segoe UI Semibold", 10f);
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

        public static Label L(Control parent, string text, Font f, Color c, int x, int y, int w, int h)
        {
            var l = new Label { Text = text, Font = f, ForeColor = c, BackColor = parent.BackColor, Location = new Point(x, y), Size = new Size(w, h), UseMnemonic = false, AutoEllipsis = true };
            parent.Controls.Add(l);
            return l;
        }

        public static Bitmap Logo(int size)
        {
            var bmp = new Bitmap(size, size);
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                var rect = new RectangleF(0, 0, size, size);
                using (var brush = new LinearGradientBrush(rect, Color.FromArgb(93, 163, 255), Color.FromArgb(39, 118, 220), 45f))
                using (var path = Round(rect, size * 0.24f)) g.FillPath(brush, path);
                float s = size;
                g.FillPolygon(Brushes.White, new[] { new PointF(s * 0.37f, s * 0.27f), new PointF(s * 0.37f, s * 0.73f), new PointF(s * 0.76f, s * 0.50f) });
            }
            return bmp;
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

    class Card : Panel
    {
        public Card()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = T.Card;
        }
        protected override void OnPaintBackground(PaintEventArgs e)
        {
            e.Graphics.Clear(Parent != null ? Parent.BackColor : T.Bg);
            T.Fill(e.Graphics, new RectangleF(0, 0, Width - 1, Height - 1), T.D(14), T.Card);
            T.Edge(e.Graphics, new RectangleF(0, 0, Width - 1, Height - 1), T.D(14));
        }
    }

    class Btn : Smooth
    {
        public bool Primary;
        public Btn(string text, bool primary) : base(true) { Text = text; Primary = primary; Font = T.Bold; AccessibleRole = AccessibleRole.PushButton; }
        public override bool TextFits() { return TextWidth(Text, Font) + T.D(16) <= Width; }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Parent.BackColor);
            Color c = Primary ? (hover && !T.Contrast ? T.Accent : T.Accent2) : (hover ? T.Hover : T.Card2);
            if (!Enabled) c = T.Card;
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
            set { if (on == value) return; Sync(value); }
        }
        void Sync(bool value)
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

    class Progress : Smooth
    {
        float value;
        public float Value { get { return value; } set { this.value = Math.Max(0, Math.Min(1, value)); Invalidate(); } }
        public Progress() { AccessibleRole = AccessibleRole.ProgressBar; }
        protected override string AccValue { get { return (int)(value * 100) + "%"; } }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Parent.BackColor);
            T.Fill(g, new RectangleF(0, 0, Width - 1, Height - 1), Height / 2f, T.Card2);
            T.Edge(g, new RectangleF(0, 0, Width - 1, Height - 1), Height / 2f);
            if (value > 0) T.Fill(g, new RectangleF(0, 0, Math.Max(Height, (Width - 1) * value), Height - 1), Height / 2f, T.Accent2);
        }
    }

    class Steps : Smooth
    {
        public int Current;
        readonly string[] names = { L.S("Boas-vindas", "Welcome"), L.S("Local", "Location"), L.S("Opções", "Options"), L.S("Instalação", "Installation") };
        public override bool TextFits()
        {
            foreach (var n in names) if (TextWidth(n, T.Bold) + 8 > Width / names.Length) return false;
            return true;
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Parent.BackColor);
            float w = (float)Width / names.Length;
            for (int i = 0; i < names.Length; i++)
            {
                bool done = i < Current, cur = i == Current || (Current >= names.Length && i == names.Length - 1);
                var bar = new RectangleF(i * w + T.D(3), 0, w - T.D(6), T.D(4));
                if (T.Contrast && !done && !cur) T.Outline(g, new RectangleF(bar.X, bar.Y, bar.Width, bar.Height - 1), T.D(2), T.Line, 1);
                else T.Fill(g, bar, T.D(2), done || cur ? T.Accent : T.Line);
                TextRenderer.DrawText(g, names[i], cur ? T.Bold : T.Small, new Rectangle((int)(i * w), T.D(8), (int)w, T.D(22)),
                    done || cur ? T.Text : T.Muted, TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
            }
        }
    }

    // ------------------------------------------------------------------ Assistente
    class Wizard : Form
    {
        const int Welcome = 0, Location2 = 1, Options = 2, Installing = 3, Done = 4;

        readonly Panel[] pages = new Panel[5];
        readonly Steps steps;
        readonly Btn back, next, cancel, portuguese, english;
        int page;
        public bool LanguageChanged;

        TextBox pathBox;
        Toggle desktop, startup, firewall, launch;
        Progress progress;
        Label progressText, doneText;
        bool installOk;
        string installDir, oldLeft = "";
        bool extensionMoved;

        // Tamanho de desenho (a 100%); em tela pequena as etapas rolam e os botões ficam sempre à vista.
        static readonly Size Design = new Size(680, 540), Needed = new Size(680, 526);

        public Wizard()
        {
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            Size room = T.Room(SizeFromClientSize(Size.Empty));
            T.Setup(T.BestScale(Needed, room));
            Text = L.S("Instalar ", "Install ") + App.Name;
            BackColor = T.Bg;
            ForeColor = T.Text;
            Font = T.Body;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(Math.Min(T.D(Design.Width), room.Width), Math.Min(T.D(Design.Height), room.Height));
            using (var bmp = T.Logo(64)) Icon = Icon.FromHandle(bmp.GetHicon());

            steps = new Steps { Location = new Point(T.D(32), T.D(24)), Size = new Size(ClientSize.Width - T.D(64), T.D(34)) };
            Controls.Add(steps);

            var bar = new Panel { BackColor = T.Bar, Location = new Point(0, ClientSize.Height - T.D(76)), Size = new Size(ClientSize.Width, T.D(76)), TabIndex = 10, Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right };
            Controls.Add(bar);
            int bh = T.D(42), by = (bar.Height - bh) / 2;
            next = new Btn(L.S("Próximo", "Next"), true) { Size = new Size(T.D(140), bh), Location = new Point(bar.Width - T.D(32) - T.D(140), by) };
            back = new Btn(L.S("Voltar", "Back"), false) { Size = new Size(T.D(110), bh), Location = new Point(next.Left - T.D(12) - T.D(110), by) };
            cancel = new Btn(L.S("Cancelar", "Cancel"), false) { Size = new Size(T.D(110), bh), Location = new Point(T.D(32), by) };
            next.Click += delegate { Next(); };
            back.Click += delegate { Go(page - 1); };
            cancel.Click += delegate { Close(); };
            english = new Btn("English", L.En) { Size = new Size(T.D(100), bh), Location = new Point(next.Left - T.D(12) - T.D(100), by) };
            portuguese = new Btn("Português", !L.En) { Size = new Size(T.D(110), bh), Location = new Point(english.Left - T.D(8) - T.D(110), by) };
            english.Click += delegate { SetLanguage(true); };
            portuguese.Click += delegate { SetLanguage(false); };
            bar.Controls.AddRange(new Control[] { next, back, cancel, portuguese, english });

            for (int i = 0; i < pages.Length; i++)
            {
                pages[i] = new Panel { BackColor = T.Bg, Location = new Point(0, T.D(70)), Size = new Size(T.D(Design.Width), bar.Top - T.D(70)), Visible = false, AutoScroll = true, AutoScrollMargin = new Size(0, T.D(12)) };
                T.DarkScroll(pages[i]);
                Controls.Add(pages[i]);
            }
            BuildWelcome(pages[Welcome]);
            BuildLocation(pages[Location2]);
            BuildOptions(pages[Options]);
            BuildInstalling(pages[Installing]);
            BuildDone(pages[Done]);
            foreach (var p in pages)
            {
                p.Width = ClientSize.Width;
                p.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            }
            Go(Welcome);
        }

        void SetLanguage(bool en)
        {
            if (L.En == en) return;
            L.En = en;
            LanguageChanged = true;
            Close();
        }

        void BuildWelcome(Panel p)
        {
            var logo = new PictureBox { Image = T.Logo(T.D(72)), Size = new Size(T.D(72), T.D(72)), Location = new Point(T.D(40), T.D(30)), BackColor = T.Bg };
            p.Controls.Add(logo);
            bool update = App.InstalledLocation() != null;
            T.L(p, update ? L.S("Atualizar o NexoPC", "Update NexoPC") : L.S("Bem-vindo ao NexoPC", "Welcome to NexoPC"), T.Big, T.Text, T.D(130), T.D(34), T.D(500), T.D(40));
            T.L(p, L.S("Espelhamento e controle remoto", "Screen Mirroring & Remote Control") + "  ·  " + L.S("versão ", "version ") + App.Version, T.Body, T.Muted, T.D(132), T.D(76), T.D(400), T.D(22));
            var c = new Card { Location = new Point(T.D(40), T.D(128)), Size = new Size(p.Width - T.D(80), T.D(200)) };
            p.Controls.Add(c);
            string[] lines =
            {
                L.S("Controle música, volume, mouse e teclado deste PC pelo celular", "Control this PC's music, volume, mouse and keyboard from your phone"),
                L.S("Veja e use a tela do PC no celular (espelhamento)", "See and use the PC screen on your phone (mirroring)"),
                L.S("Funciona no Wi-Fi de casa, sem cadastro e sem internet", "Works on your home Wi-Fi, with no account and no internet"),
                L.S("Abre no navegador do iPhone ou do Android, sem instalar nada no celular", "Opens in the iPhone or Android browser, nothing to install on it"),
            };
            for (int i = 0; i < lines.Length; i++)
            {
                T.L(c, "✓", T.Bold, T.Good, T.D(22), T.D(22 + i * 42), T.D(20), T.D(24));
                T.L(c, lines[i], T.Body, T.Text, T.D(48), T.D(22 + i * 42), c.Width - T.D(70), T.D(24));
            }
            T.L(p, update ? L.S("Clique em Próximo. Suas configurações serão mantidas.", "Click Next. Your settings will be kept.") : L.S("Clique em Próximo para continuar.", "Click Next to continue."), T.Small, T.Muted, T.D(42), c.Bottom + T.D(16), T.D(560), T.D(20));
        }

        void BuildLocation(Panel p)
        {
            T.L(p, L.S("Onde instalar?", "Where to install?"), T.Title, T.Text, T.D(40), T.D(24), T.D(500), T.D(34));
            T.L(p, L.S("A pasta sugerida serve para a maioria das pessoas. Se não souber, só clique em Próximo.", "The suggested folder suits most people. If unsure, just click Next."), T.Body, T.Muted, T.D(42), T.D(62), T.D(600), T.D(22));
            var c = new Card { Location = new Point(T.D(40), T.D(110)), Size = new Size(p.Width - T.D(80), T.D(120)) };
            p.Controls.Add(c);
            T.L(c, L.S("Pasta de instalação", "Installation folder"), T.Bold, T.Text, T.D(22), T.D(18), T.D(300), T.D(22));
            string def = App.InstalledLocation() ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), App.Name);
            pathBox = new TextBox
            {
                Text = def, Font = T.Body, BackColor = T.Card2, ForeColor = T.Text, BorderStyle = BorderStyle.FixedSingle,
                Location = new Point(T.D(22), T.D(56)), Size = new Size(c.Width - T.D(22) - T.D(150), T.D(30)), AccessibleName = L.S("Pasta de instalação", "Installation folder"),
            };
            c.Controls.Add(pathBox);
            var browse = new Btn(L.S("Procurar…", "Browse…"), false) { Size = new Size(T.D(112), T.D(36)), Location = new Point(c.Width - T.D(22) - T.D(112), T.D(52)) };
            browse.Click += delegate
            {
                using (var d = new FolderBrowserDialog { Description = L.S("Escolha a pasta onde o NexoPC será instalado", "Choose the folder where NexoPC will be installed"), SelectedPath = Directory.Exists(pathBox.Text) ? pathBox.Text : "" })
                    if (d.ShowDialog(this) == DialogResult.OK)
                        pathBox.Text = d.SelectedPath.TrimEnd('\\').EndsWith(App.Name) ? d.SelectedPath : Path.Combine(d.SelectedPath, App.Name);
            };
            c.Controls.Add(browse);
            long size = 0;
            var payload = App.Payload(App.Exe);
            if (payload != null) size += payload.Length;
            T.L(p, L.S("Espaço necessário: ", "Space required: ") + Math.Max(1, (size * 2 + 524288) / 1048576) + " MB", T.Small, T.Muted, T.D(42), c.Bottom + T.D(14), T.D(400), T.D(20));
        }

        void BuildOptions(Panel p)
        {
            T.L(p, L.S("Opções", "Options"), T.Title, T.Text, T.D(40), T.D(24), T.D(500), T.D(34));
            T.L(p, L.S("Já deixamos marcado o recomendado. Você pode mudar depois no próprio app.", "The recommended options are already on. You can change them later."), T.Body, T.Muted, T.D(42), T.D(62), T.D(600), T.D(22));
            var c = new Card { Location = new Point(T.D(40), T.D(104)), Size = new Size(p.Width - T.D(80), T.D(3 * 76 + 8)) };
            p.Controls.Add(c);
            int y = T.D(4);
            // Atualização: mantém o que a pessoa já tinha escolhido.
            bool update = App.InstalledLocation() != null;
            firewall = Row(c, ref y, L.S("Permitir conexão do celular (Firewall do Windows)", "Allow phone connections (Windows Firewall)"), L.S("Recomendado. Libera só a sua rede de casa e o Tailscale, mais nada.", "Recommended. Opens only your home network and Tailscale, nothing else."), !update || App.FirewallWanted());
            startup = Row(c, ref y, L.S("Iniciar junto com o Windows", "Start with Windows"), L.S("O PC fica pronto para o celular assim que você entra.", "The PC is ready for the phone as soon as you sign in."), !update || StartupOn());
            desktop = Row(c, ref y, L.S("Criar atalho na área de trabalho", "Create a desktop shortcut"), L.S("Atalho no Menu Iniciar é criado sempre.", "A Start Menu shortcut is always created."), !update || File.Exists(App.DesktopLink), false);
        }

        static bool StartupOn()
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(App.RunKey))
                    if (k == null || k.GetValue("NexoPC") == null) return false;
                using (var k = Registry.CurrentUser.OpenSubKey(App.ApprovedKey))
                {
                    var state = k == null ? null : k.GetValue("NexoPC") as byte[];
                    return state == null || state.Length == 0 || (state[0] & 1) == 0;
                }
            }
            catch { return true; }
        }

        Toggle Row(Card c, ref int y, string title, string desc, bool value, bool line = true)
        {
            int h = T.D(76);
            T.L(c, title, T.Bold, T.Text, T.D(22), y + T.D(15), c.Width - T.D(22 + 16 + 46 + 22), T.D(22));
            T.L(c, desc, T.Small, T.Muted, T.D(22), y + T.D(39), c.Width - T.D(22 + 16 + 46 + 22), T.D(22));
            var t = new Toggle(value) { AccessibleName = title, AccessibleDescription = desc };
            t.Location = new Point(c.Width - t.Width - T.D(22), y + (h - t.Height) / 2);
            c.Controls.Add(t);
            if (line) c.Controls.Add(new Panel { BackColor = T.Line, Location = new Point(T.D(22), y + h - 1), Size = new Size(c.Width - T.D(44), 1) });
            y += h;
            return t;
        }

        void BuildInstalling(Panel p)
        {
            T.L(p, L.S("Instalando…", "Installing…"), T.Title, T.Text, T.D(40), T.D(24), T.D(500), T.D(34));
            T.L(p, L.S("Isso leva só alguns segundos.", "This takes just a few seconds."), T.Body, T.Muted, T.D(42), T.D(62), T.D(600), T.D(22));
            progress = new Progress { Location = new Point(T.D(40), T.D(140)), Size = new Size(p.Width - T.D(80), T.D(12)) };
            p.Controls.Add(progress);
            progressText = T.L(p, "", T.Body, T.Muted, T.D(40), T.D(166), p.Width - T.D(80), T.D(110)); // cabe uma mensagem de erro longa
        }

        void BuildDone(Panel p)
        {
            var logo = new PictureBox { Image = T.Logo(T.D(72)), Size = new Size(T.D(72), T.D(72)), Location = new Point(T.D(40), T.D(30)), BackColor = T.Bg };
            p.Controls.Add(logo);
            T.L(p, L.S("Tudo pronto!", "All set!"), T.Big, T.Text, T.D(130), T.D(34), T.D(500), T.D(40));
            doneText = T.L(p, L.S("O NexoPC foi instalado.", "NexoPC has been installed."), T.Body, T.Muted, T.D(132), T.D(76), T.D(500), T.D(22));
            var c = new Card { Location = new Point(T.D(40), T.D(128)), Size = new Size(p.Width - T.D(80), T.D(76 + 8)) };
            p.Controls.Add(c);
            int y = T.D(4);
            launch = Row(c, ref y, L.S("Abrir o NexoPC agora", "Open NexoPC now"), L.S("Ele mostra o QR Code para conectar o seu celular.", "It shows the QR Code to connect your phone."), true, false);
            T.L(p, L.S("Próximos passos: abra o app, aponte a câmera do celular para o QR Code e pronto.\nO app fica perto do relógio do Windows.\n\n", "Next steps: open the app and point your phone camera at the QR Code. That's it.\nThe app stays near the Windows clock.\n\n") +
                L.S("A aba “Como usar” ensina o resto: ícone na tela inicial do celular, YouTube Music e acesso fora de casa.", "The “How to use” tab covers the rest: home screen icon, YouTube Music and access away from home."),
                T.Small, T.Muted, T.D(42), c.Bottom + T.D(18), p.Width - T.D(84), T.D(90));
        }

        void Go(int index)
        {
            if (index < 0) return;
            page = index;
            for (int i = 0; i < pages.Length; i++) if (i != index) pages[i].Visible = false;
            pages[index].Visible = true;
            steps.Current = index;
            steps.Invalidate();
            back.Visible = index == Location2 || index == Options;
            cancel.Visible = index < Installing;
            portuguese.Visible = english.Visible = index == Welcome;
            next.Text = index == Options ? L.S("Instalar", "Install") : index == Done ? L.S("Concluir", "Finish") : L.S("Próximo", "Next");
            next.Enabled = index != Installing;
            next.Invalidate();
            if (next.Enabled) next.Focus();
            if (index == Installing) StartInstall();
        }

        void Next()
        {
            if (page == Location2)
            {
                string dir = pathBox.Text.Trim();
                bool valid = false;
                try { valid = Path.IsPathRooted(dir) && Path.GetFullPath(dir).Length > 3; } catch { }
                if (!valid)
                {
                    MessageBox.Show(this, L.S("Escolha uma pasta válida, por exemplo C:\\Program Files\\NexoPC.", "Choose a valid folder, for example C:\\Program Files\\NexoPC."), Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                installDir = Path.GetFullPath(dir).TrimEnd('\\');
            }
            if (page == Done)
            {
                if (installOk && launch.Checked)
                    try { App.Launch(Path.Combine(installDir, App.Exe)); } catch { }
                Close();
                return;
            }
            Go(page + 1);
        }

        void StartInstall()
        {
            if (installDir == null) installDir = Path.GetFullPath(pathBox.Text.Trim());
            bool doFirewall = firewall.Checked, doStartup = startup.Checked, doDesktop = desktop.Checked;
            string dir = installDir;
            var worker = new Thread(delegate ()
            {
                string error = null;
                bool firewallOk = true;
                try { firewallOk = Install(dir, doFirewall, doStartup, doDesktop); }
                catch (Exception ex) { error = ex.Message; }
                BeginInvoke((Action)delegate { Finished(error, firewallOk); });
            }) { IsBackground = true };
            worker.Start();
        }

        void Step(float value, string text)
        {
            BeginInvoke((Action)delegate { progress.Value = value; progressText.Text = text; });
            Thread.Sleep(250); // dá tempo de a pessoa ver o que está acontecendo
        }

        // Devolve false se tudo foi instalado, mas o Windows não aceitou a regra do firewall.
        bool Install(string dir, bool doFirewall, bool doStartup, bool doDesktop)
        {
            Step(0.08f, L.S("Fechando versões abertas do NexoPC…", "Closing running copies of NexoPC…"));
            App.StopRunning();

            Step(0.25f, L.S("Copiando arquivos…", "Copying files…"));
            Directory.CreateDirectory(dir);
            string old = App.InstalledLocation();
            bool moved = !string.IsNullOrEmpty(old) && !App.SameFolder(old, dir);
            if (moved)
            {
                // Mesma senha da extensão do YouTube Music na pasta nova: basta carregá-la de novo no navegador.
                string from = Path.Combine(old.Trim('"', ' '), @"extensao-ytmusic\config.js"), to = Path.Combine(dir, @"extensao-ytmusic\config.js");
                try
                {
                    if (File.Exists(from))
                    {
                        extensionMoved = true;
                        Directory.CreateDirectory(Path.GetDirectoryName(to));
                        if (!File.Exists(to)) File.Copy(from, to);
                    }
                }
                catch { }
            }
            string exe = Path.Combine(dir, App.Exe);
            App.Retry(delegate { File.WriteAllBytes(exe, App.Payload(App.Exe)); });
            // O app Android vinha nas versões anteriores.
            try { File.Delete(Path.Combine(dir, "PlayerRemoto.apk")); } catch { }
            string self = Application.ExecutablePath, uninstaller = Path.Combine(dir, App.Uninstaller);
            if (!string.Equals(Path.GetFullPath(self), Path.GetFullPath(uninstaller), StringComparison.OrdinalIgnoreCase))
                File.Copy(self, uninstaller, true);
            App.InstallExtension(dir);

            Step(0.5f, L.S("Criando atalhos…", "Creating shortcuts…"));
            try { App.Shortcut(App.StartMenuLink, exe, dir); } catch { }
            if (doDesktop) { try { App.Shortcut(App.DesktopLink, exe, dir); } catch { } }
            else { try { File.Delete(App.DesktopLink); } catch { } }

            Step(0.65f, doStartup ? L.S("Configurando para iniciar com o Windows…", "Setting up start with Windows…") : L.S("Ajustando inicialização…", "Adjusting startup…"));
            using (var k = Registry.CurrentUser.CreateSubKey(App.RunKey))
            {
                if (doStartup) k.SetValue("NexoPC", "\"" + exe + "\" /startup");
                else k.DeleteValue("NexoPC", false);
            }
            if (doStartup)
                using (var k = Registry.CurrentUser.OpenSubKey(App.ApprovedKey, true))
                    if (k != null) k.DeleteValue("NexoPC", false);

            Step(0.8f, doFirewall ? L.S("Liberando o NexoPC no Firewall do Windows…", "Allowing NexoPC in the Windows Firewall…") : L.S("Ajustando o firewall…", "Adjusting the firewall…"));
            if (!doFirewall) App.RemoveFirewall(); // desmarcado numa atualização: tira a regra antiga
            bool firewallOk = !doFirewall || App.AddFirewall(exe);

            Step(0.92f, L.S("Registrando em Aplicativos instalados…", "Registering in Installed apps…"));
            using (var k = Registry.LocalMachine.CreateSubKey(App.RegKey))
            {
                k.SetValue("DisplayName", App.Name);
                k.SetValue("DisplayVersion", App.Version);
                k.SetValue("Publisher", App.Name);
                k.SetValue("DisplayIcon", exe + ",0");
                k.SetValue("InstallLocation", dir);
                k.SetValue("UninstallString", "\"" + uninstaller + "\" /uninstall \"" + dir + "\"");
                k.SetValue("NoModify", 1, RegistryValueKind.DWord);
                k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
                k.SetValue("Language", L.En ? "en" : "pt");
                k.SetValue("Firewall", doFirewall ? 1 : 0, RegistryValueKind.DWord);
                long size = new FileInfo(exe).Length + new FileInfo(uninstaller).Length;
                k.SetValue("EstimatedSize", (int)(size / 1024), RegistryValueKind.DWord);
            }
            if (moved)
            {
                Step(0.96f, L.S("Removendo a cópia da pasta antiga…", "Removing the copy in the old folder…"));
                oldLeft = App.RemoveOldCopy(old);
            }
            Step(1f, L.S("Concluído.", "Done."));
            return firewallOk;
        }

        void Finished(string error, bool firewallOk)
        {
            installOk = error == null;
            if (!installOk)
            {
                MessageBox.Show(this, L.S("Não foi possível concluir a instalação:\n\n", "Could not complete the installation:\n\n") + error, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
                progressText.Text = L.S("Falhou: ", "Failed: ") + error;
                next.Text = L.S("Fechar", "Close");
                next.Enabled = true;
                next.Invalidate();
                next.Focus();
                page = Done;
                return;
            }
            if (!firewallOk)
                MessageBox.Show(this, L.S("O NexoPC foi instalado, mas não foi possível liberá-lo no Firewall do Windows. O celular pode não conseguir conectar.\n\n", "NexoPC was installed, but it could not be allowed in the Windows Firewall. The phone may not be able to connect.\n\n") +
                    L.S("Se isso acontecer, abra o Firewall do Windows, em \"Permitir um aplicativo\", e marque o NexoPC.", "If that happens, open Windows Firewall, go to \"Allow an app\" and check NexoPC."), Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            if (oldLeft.Length > 0)
                MessageBox.Show(this, L.S("O NexoPC foi instalado na pasta nova, mas estes arquivos da pasta antiga não puderam ser apagados:\n", "NexoPC was installed in the new folder, but these files in the old folder could not be deleted:\n") + oldLeft, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            if (extensionMoved)
                MessageBox.Show(this, L.S("A extensão do YouTube Music também mudou de pasta. No Chrome, abra chrome://extensions, remova a antiga e carregue de novo a pasta:\n\n", "The YouTube Music extension also moved to a new folder. In Chrome, open chrome://extensions, remove the old one and load this folder again:\n\n") +
                    Path.Combine(installDir, "extensao-ytmusic"), Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
            doneText.Text = L.S("Instalado em ", "Installed in ") + installDir;
            Go(Done);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (page == Installing && !installOk && e.CloseReason == CloseReason.UserClosing && progress.Value < 1f) { e.Cancel = true; return; }
            base.OnFormClosing(e);
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            // Enter no campo da pasta (ou sem foco) = Próximo; segurar a tecla não pula etapas.
            if (keyData == Keys.Enter && msg.Msg == 0x0100 && !(ActiveControl is Smooth))
            {
                if (next.Enabled && (msg.LParam.ToInt64() & 0x40000000) == 0) Next();
                return true;
            }
            if (keyData == Keys.Escape && cancel.Visible) { Close(); return true; }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        bool previewing;

        // A prévia não tira o foco do que a pessoa está usando.
        protected override bool ShowWithoutActivation { get { return previewing; } }

        // Renderiza uma etapa em PNG (só para conferir o visual durante o desenvolvimento).
        public void Preview(int index, string file)
        {
            previewing = true;
            StartPosition = FormStartPosition.Manual;
            Location = new Point(-20000, -20000);
            ShowInTaskbar = false;
            Show();
            Size room = T.Room(SizeFromClientSize(Size.Empty));
            T.ForceSize(this, new Size(Math.Min(T.D(Design.Width), room.Width), Math.Min(T.D(Design.Height), room.Height)), SizeFromClientSize(Size.Empty));
            page = index;
            for (int i = 0; i < pages.Length; i++) pages[i].Visible = i == index;
            steps.Current = index;
            back.Visible = index == Location2 || index == Options;
            cancel.Visible = index < Installing;
            portuguese.Visible = english.Visible = index == Welcome;
            next.Text = index == Options ? L.S("Instalar", "Install") : index == Done ? L.S("Concluir", "Finish") : L.S("Próximo", "Next");
            if (index == Installing) { progress.Value = 0.55f; progressText.Text = L.S("Criando atalhos…", "Creating shortcuts…"); next.Enabled = false; }
            Application.DoEvents();
            File.WriteAllText(file + ".txt", "Escala " + T.Scale + ", conteúdo " + ClientSize + (pages[page].VerticalScroll.Visible ? ", rola" : "") +
                (pages[page].HorizontalScroll.Visible ? ", ROLA DE LADO" : "") + Environment.NewLine + T.Overlaps(this));
            T.Capture(this, file);
        }
    }
}
