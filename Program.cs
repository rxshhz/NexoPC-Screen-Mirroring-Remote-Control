using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("NexoPC")]
[assembly: AssemblyProduct("NexoPC")]
[assembly: AssemblyVersion(NexoPC.Program.Version + ".0")]
[assembly: AssemblyFileVersion(NexoPC.Program.Version + ".0")]
[assembly: AssemblyCompany("NexoPC")]
[assembly: AssemblyDescription("Controle o PC pelo celular")]

namespace NexoPC
{
    static class Program
    {
        public const int Port = 8765;
        public const string Version = "1.1.1"; // o único lugar da versão (o build a leva para o instalador)

        [STAThread]
        static void Main(string[] args)
        {
            // Coordenadas e captura em pixels reais mesmo com escala de tela (125%, 150%...).
            SetProcessDPIAware();

            // Ferramentas de build/desenvolvimento (não abrem o servidor).
            if (args.Length >= 2 && args[0] == "--export-icon") { IconFile.Write(args[1]); return; }
            // Grava alguns segundos do áudio do PC, já no formato da qualidade pedida
            // (--audio-test arquivo.wav segundos [std|hq|max]), num WAV + .txt com estatísticas, e sai.
            if (args.Length >= 3 && args[0] == "--audio-test")
            {
                int secs;
                if (!int.TryParse(args[2], out secs)) secs = 3;
                Environment.ExitCode = LoopbackAudio.Test(args[1], secs, args.Length >= 4 ? args[3] : "std");
                return;
            }
            // --preview-window aba arquivo.png [escala] [LARGURAxALTURA da tela] [contraste]
            if (args.Length >= 3 && args[0] == "--preview-window")
            {
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                T.TestContrast = Array.IndexOf(args, "contraste") >= 0;
                if (args.Length >= 4) float.TryParse(args[3], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out T.TestScale);
                if (args.Length >= 5 && args[4].IndexOf('x') > 0)
                {
                    var wh = args[4].Split('x');
                    T.TestScreen = new Size(int.Parse(wh[0]), int.Parse(wh[1]));
                }
                Settings.Load();
                Settings.PairKey = new string('0', 32); // a chave de verdade não sai na imagem
                if (Array.IndexOf(args, "en") >= 0) L.En = true; else if (Array.IndexOf(args, "pt") >= 0) L.En = false;
                using (var w = new AppWindow(delegate { }, delegate { })) w.Preview(int.Parse(args[1]), args[2]);
                return;
            }
            bool showWindow = Array.IndexOf(args, "/show") >= 0;

            bool created;
            using (var mutex = SingleInstance(out created))
            {
                if (!created)
                {
                    // Início automático com outra cópia já aberta (ex.: tarefa agendada): sai sem incomodar.
                    if (Array.IndexOf(args, "/startup") >= 0) return;
                    if (ShowSignal.Send()) return;
                    MessageBox.Show(L.S("O NexoPC já está em execução.\nProcure o ícone perto do relógio do Windows.", "NexoPC is already running.\nLook for the icon near the Windows clock."),
                        "NexoPC", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                ShowSignal.Create();

                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
                Application.ThreadException += (s, e) => Journal.Add("erro", L.J("Erro na interface: ", "Interface error: ") + e.Exception.Message);
                AppDomain.CurrentDomain.UnhandledException += (s, e) => Journal.Add("erro", L.J("Erro fatal: ", "Fatal error: ") + e.ExceptionObject);

                // Se o Windows encerrar o app por travamento, falha ou atualização,
                // ele é reaberto automaticamente (vale após 60 s rodando).
                RegisterApplicationRestart("/startup", 0);

                // Antes de abrir a porta: nenhum celular entra com as permissões ainda no padrão.
                Settings.Load();
                Pairing.EnsureKey();
                Startup.ImportOld();
                YtmBridge.EnsureToken();
                var server = new WebServer(Port);
                try
                {
                    server.Start();
                }
                catch (SocketException ex)
                {
                    Log.Write(L.T(L.J("Porta ", "Port ") + Port + L.J(" indisponível: ", " unavailable: ") + ex.Message));
                    MessageBox.Show(L.S("Não foi possível abrir a porta ", "Could not open port ") + Port + ".\n\n" + ex.Message,
                        "NexoPC", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return;
                }

                if (Settings.FirstRun) { showWindow = true; Settings.Save(); }
                Journal.Add("info", L.J("App iniciado em ", "App started at ") + Net.PhoneUrl());
                Application.Run(new TrayContext(server, showWindow));
                server.Stop();
                Log.Write("Encerrado");
            }
        }

        // Com a outra cópia aberta como administrador, o Windows nega até a consulta: também é "já aberto".
        static Mutex SingleInstance(out bool created)
        {
            try { return new Mutex(true, "NexoPC_SingleInstance", out created); }
            catch (UnauthorizedAccessException) { created = false; return null; }
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        static extern int RegisterApplicationRestart(string commandLine, int flags);

        [DllImport("user32.dll")]
        static extern bool SetProcessDPIAware();
    }

    // Abrir o app com ele já aberto: a segunda cópia pede à primeira que mostre a janela, e sai.
    static class ShowSignal
    {
        const string Name = "NexoPC_ShowWindow";
        static EventWaitHandle signal;

        [DllImport("user32.dll")]
        static extern bool AllowSetForegroundWindow(int processId);

        // Criado logo no início: um pedido feito antes de a bandeja existir fica guardado.
        public static void Create()
        {
            try { signal = new EventWaitHandle(false, EventResetMode.AutoReset, Name); } catch { }
        }

        public static void Listen(Action show)
        {
            if (signal == null) return;
            ThreadPool.RegisterWaitForSingleObject(signal, delegate { show(); }, null, Timeout.Infinite, false);
        }

        // false: a cópia aberta é de outra versão ou está como administrador.
        public static bool Send()
        {
            try
            {
                using (var s = EventWaitHandle.OpenExisting(Name))
                {
                    AllowSetForegroundWindow(-1); // sem isto a janela só piscaria na barra de tarefas
                    return s.Set();
                }
            }
            catch { return false; }
        }
    }

    static class Log
    {
        static readonly object sync = new object();
        static readonly string file = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NexoPC", "log.txt");

        public static void Write(string message)
        {
            try
            {
                lock (sync)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(file));
                    var info = new FileInfo(file);
                    if (info.Exists && info.Length > 512 * 1024) info.Delete();
                    File.AppendAllText(file, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + message + Environment.NewLine);
                }
            }
            catch { }
        }
    }

    // Registro de eventos mostrado na aba "Log" do celular (últimos 400, em memória)
    // e também gravado no arquivo de log.
    //   níveis: erro | aviso | conexao | desconexao | info
    static class Journal
    {
        public class Entry { public long Id; public DateTime Time; public string Level, Text; }

        // Eventos novos (para a janela do PC), do mais antigo para o mais recente.
        public static Entry[] Since(long since)
        {
            lock (entries) return entries.FindAll(e => e.Id > since).ToArray();
        }

        static readonly List<Entry> entries = new List<Entry>();
        static readonly long boot = DateTime.UtcNow.Ticks / 10000; // muda a cada execução: o celular percebe que o app reiniciou
        static long lastId;

        public static void Add(string level, string text)
        {
            // Parte do texto vem da rede (comando inválido, cabeçalhos): não pode encher a memória.
            if (text.Length > 2000) text = text.Substring(0, 2000) + "…";
            lock (entries)
            {
                entries.Add(new Entry { Id = ++lastId, Time = DateTime.Now, Level = level, Text = text });
                if (entries.Count > 400) entries.RemoveRange(0, entries.Count - 400);
            }
            Log.Write("[" + level + "] " + L.T(text));
        }

        public static void Clear()
        {
            lock (entries) entries.Clear();
        }

        // Eventos com id maior que "since" (o celular só busca o que é novo).
        public static string Json(long since)
        {
            var sb = new StringBuilder("{\"last\":");
            lock (entries)
            {
                sb.Append(lastId).Append(",\"boot\":").Append(boot).Append(",\"entries\":[");
                bool first = true;
                foreach (var e in entries)
                {
                    if (e.Id <= since) continue;
                    if (!first) sb.Append(',');
                    first = false;
                    sb.Append("{\"id\":").Append(e.Id)
                      .Append(",\"t\":").Append((long)(e.Time.ToUniversalTime() - new DateTime(1970, 1, 1)).TotalMilliseconds)
                      .Append(",\"l\":\"").Append(e.Level)
                      .Append("\",\"m\":\"").Append(WebServer.JsonEscape(e.Text)).Append("\"}");
                }
            }
            return sb.Append("]}").ToString();
        }
    }

    // Janela invisível que responde aos pedidos do Windows (desligar, logoff,
    // atualizações via Restart Manager). Sem ela, o app não tem janela para
    // responder e o Windows o considera travado e o mata.
    class SystemMessageWindow : NativeWindow
    {
        const int WM_CLOSE = 0x0010, WM_QUERYENDSESSION = 0x0011, WM_ENDSESSION = 0x0016;
        readonly Action exit;

        public SystemMessageWindow(Action exit)
        {
            this.exit = exit;
            CreateHandle(new CreateParams { Caption = "NexoPC" });
        }

        protected override void WndProc(ref Message m)
        {
            switch (m.Msg)
            {
                case WM_QUERYENDSESSION:
                    m.Result = (IntPtr)1;
                    return;
                case WM_ENDSESSION:
                    if (m.WParam != IntPtr.Zero)
                    {
                        Journal.Add("info", L.J("Windows pediu encerramento (lParam=0x", "Windows asked to close (lParam=0x") + m.LParam.ToInt64().ToString("X") + ")");
                        exit();
                    }
                    m.Result = IntPtr.Zero;
                    return;
                case WM_CLOSE:
                    Journal.Add("info", L.J("Recebido pedido para fechar", "Received a request to close"));
                    exit();
                    return;
            }
            base.WndProc(ref m);
        }
    }

    // ---------------------------------------------------------------- Bandeja do sistema

    class TrayContext : ApplicationContext
    {
        readonly NotifyIcon tray;
        ToolStripMenuItem header, remoteHeader, copyRemote;
        readonly SystemMessageWindow systemWindow;

        AppWindow window;

        void ShowWindow(int page)
        {
            if (window != null && !window.IsDisposed && window.Outdated) window.Dispose();
            if (window == null || window.IsDisposed) window = new AppWindow(Quit, LanguageChanged);
            if (page >= 0) window.ShowPage(page);
            if (!window.Visible) window.Show();
            if (window.WindowState == FormWindowState.Minimized) window.WindowState = FormWindowState.Normal;
            window.Activate();
        }

        void LanguageChanged()
        {
            int page = window.Page;
            Point at = window.Location;
            window.Dispose();
            var old = tray.ContextMenuStrip;
            tray.ContextMenuStrip = BuildMenu();
            old.Dispose();
            ShowWindow(page);
            window.Location = at;
        }

        ContextMenuStrip BuildMenu()
        {
            var menu = new ContextMenuStrip();
            header = new ToolStripMenuItem() { Enabled = false };
            remoteHeader = new ToolStripMenuItem() { Enabled = false };
            menu.Items.Add(header);
            menu.Items.Add(remoteHeader);
            menu.Items.Add(new ToolStripSeparator());
            var openItem = new ToolStripMenuItem(L.S("Abrir NexoPC", "Open NexoPC"), null, delegate { ShowWindow(AppWindow.Connect); });
            openItem.Font = new Font(openItem.Font, FontStyle.Bold);
            menu.Items.Add(openItem);
            menu.Items.Add(L.S("Conectar celular (QR Code)", "Connect phone (QR Code)"), null, delegate { ShowWindow(AppWindow.Connect); });
            menu.Items.Add(L.S("Configurar transmissão", "Streaming settings"), null, delegate { ShowWindow(AppWindow.Stream); });
            menu.Items.Add(L.S("Abrir controle neste PC", "Open control on this PC"), null, delegate { Open("http://localhost:" + Program.Port + "/"); });
            menu.Items.Add(L.S("Copiar endereço (Wi-Fi de casa)", "Copy address (home Wi-Fi)"), null, delegate { Copy(Net.PhoneUrl()); });
            copyRemote = new ToolStripMenuItem(L.S("Copiar endereço (fora de casa)", "Copy address (away from home)"), null, delegate
            {
                string url = Net.TailscaleUrl();
                if (url != null) Copy(url);
            });
            menu.Items.Add(copyRemote);
            RefreshAddresses();


            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(L.S("Sair", "Exit"), null, delegate { Quit(); });

            // Os endereços podem mudar (DHCP, Tailscale ligado/desligado); atualiza ao abrir o menu.
            menu.Opening += delegate { RefreshAddresses(); };
            return menu;
        }

        public TrayContext(WebServer server, bool showWindow)
        {
            systemWindow = new SystemMessageWindow(Quit);
            var menu = BuildMenu();
            tray = new NotifyIcon
            {
                Icon = Logo.AsIcon(SystemInformation.SmallIconSize.Width),
                Text = "NexoPC",
                ContextMenuStrip = menu,
                Visible = true
            };
            var ui = SynchronizationContext.Current; // criado junto com o menu, nesta thread
            ShowSignal.Listen(delegate { ui.Post(delegate { if (!quitting) ShowWindow(-1); }, null); });
            tray.DoubleClick += delegate { ShowWindow(AppWindow.Connect); };
            tray.BalloonTipClicked += delegate { ShowWindow(AppWindow.Connect); };
            string remoteUrl = Net.TailscaleUrl();
            if (showWindow) ShowWindow(AppWindow.Connect);
            else if (Settings.Notify) tray.ShowBalloonTip(6000, L.S("NexoPC ativo", "NexoPC is running"),
                L.S("Wi-Fi de casa: ", "Home Wi-Fi: ") + Net.PhoneUrl() +
                (remoteUrl != null ? L.S("\nFora de casa: ", "\nAway from home: ") + remoteUrl : ""), ToolTipIcon.Info);
        }

        void RefreshAddresses()
        {
            header.Text = L.S("Wi-Fi de casa: ", "Home Wi-Fi: ") + Net.PhoneUrl();
            string remoteUrl = Net.TailscaleUrl();
            remoteHeader.Text = remoteUrl != null ? L.S("Fora de casa: ", "Away from home: ") + remoteUrl : L.S("Fora de casa: Tailscale desconectado", "Away from home: Tailscale disconnected");
            copyRemote.Enabled = remoteUrl != null;
        }

        bool quitting;

        void Quit()
        {
            if (quitting) return;
            quitting = true;
            tray.Visible = false;
            if (window != null && !window.IsDisposed) window.Dispose();
            systemWindow.DestroyHandle();
            ExitThread();
        }

        static void Copy(string text)
        {
            // Outro programa pode estar usando a área de transferência.
            try { Clipboard.SetText(text); } catch (Exception ex) { Journal.Add("aviso", L.J("Não foi possível copiar: ", "Could not copy: ") + ex.Message); }
        }

        static void Open(string url)
        {
            try { Process.Start(url); } catch { }
        }
    }

    static class Startup
    {
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string Name = "NexoPC";
        // Onde o Gerenciador de Tarefas guarda "Desabilitado" (1º byte ímpar) sem tirar da lista acima.
        const string ApprovedKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";

        // O início com o Windows ligado antes de o app se chamar NexoPC: troca pelo registro novo.
        public static void ImportOld()
        {
            const string Old = "PlayerRemoto";
            try
            {
                bool on;
                using (var key = Registry.CurrentUser.OpenSubKey(RunKey, true))
                {
                    if (key == null || key.GetValue(Old) == null) return;
                    using (var approved = Registry.CurrentUser.OpenSubKey(ApprovedKey))
                    {
                        var state = approved == null ? null : approved.GetValue(Old) as byte[];
                        on = state == null || state.Length == 0 || (state[0] & 1) == 0;
                    }
                    key.DeleteValue(Old, false);
                }
                if (on && !IsEnabled()) Set(true);
            }
            catch (Exception ex) { Journal.Add("aviso", ex.Message); }
        }

        public static bool IsEnabled()
        {
            using (var key = Registry.CurrentUser.OpenSubKey(RunKey))
                if (key == null || key.GetValue(Name) == null) return false;
            using (var key = Registry.CurrentUser.OpenSubKey(ApprovedKey))
            {
                var state = key == null ? null : key.GetValue(Name) as byte[];
                return state == null || state.Length == 0 || (state[0] & 1) == 0;
            }
        }

        public static void Set(bool enabled)
        {
            using (var key = Registry.CurrentUser.CreateSubKey(RunKey))
            {
                if (enabled) key.SetValue(Name, "\"" + Application.ExecutablePath + "\" /startup");
                else key.DeleteValue(Name, false);
            }
            if (enabled)
                using (var key = Registry.CurrentUser.OpenSubKey(ApprovedKey, true))
                    if (key != null) key.DeleteValue(Name, false);
        }
    }

    static class Net
    {
        sealed class Addresses { public string Lan, Tailscale; public int Tick; }

        static volatile Addresses cache;
        static int refreshing;

        // Endereços deste PC. Listar os adaptadores leva dezenas de ms: a janela (a cada 1,5 s)
        // usa a última leitura enquanto outra é feita em segundo plano.
        static Addresses Current()
        {
            var c = cache;
            int age = c == null ? -1 : unchecked(Environment.TickCount - c.Tick);
            if (age < 0 || age > 10000) return cache = Read();
            if (age > 1000 && Interlocked.CompareExchange(ref refreshing, 1, 0) == 0)
                ThreadPool.QueueUserWorkItem(delegate
                {
                    try { cache = Read(); }
                    finally { Interlocked.Exchange(ref refreshing, 0); }
                });
            return c;
        }

        static Addresses Read()
        {
            var a = new Addresses { Tick = Environment.TickCount };
            string route = RouteIP(), withGateway = null, any = null;
            bool routeIsLan = false;
            try
            {
                foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up || ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                    bool tailscale = Has(ni, "Tailscale"), lan = !tailscale && IsLanAdapter(ni);
                    if (!tailscale && !lan) continue;
                    var props = ni.GetIPProperties();
                    foreach (var ua in props.UnicastAddresses)
                    {
                        if (ua.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                        string ip = ua.Address.ToString();
                        if (tailscale)
                        {
                            if (a.Tailscale == null && IsTailscale(ua.Address)) a.Tailscale = ip;
                            continue;
                        }
                        if (ip == route) routeIsLan = true;
                        if (ip.StartsWith("169.254.") || !IsLocalNetwork(ua.Address)) continue;
                        if (withGateway == null && HasGateway(props)) withGateway = ip;
                        if (any == null && !Has(ni, "Hyper-V", "VirtualBox", "VMware")) any = ip;
                    }
                }
            }
            catch { }
            a.Lan = routeIsLan ? route : withGateway ?? any ?? route ?? "127.0.0.1";
            return a;
        }

        // IP da interface usada para sair para a rede (não envia nenhum pacote).
        static string RouteIP()
        {
            try
            {
                using (var s = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp))
                {
                    s.Connect("8.8.8.8", 53);
                    return ((IPEndPoint)s.LocalEndPoint).Address.ToString();
                }
            }
            catch { return null; }
        }

        static bool Has(NetworkInterface ni, params string[] words)
        {
            foreach (var w in words)
                if (ni.Description.IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0 || ni.Name.IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }

        // Cabo ou Wi-Fi. Com VPN ligada (ou "exit node" do Tailscale) a saída para a internet é o
        // túnel, e o celular no Wi-Fi não alcança o endereço dele.
        static bool IsLanAdapter(NetworkInterface ni)
        {
            switch (ni.NetworkInterfaceType)
            {
                case NetworkInterfaceType.Ethernet:
                case NetworkInterfaceType.GigabitEthernet:
                case NetworkInterfaceType.FastEthernetT:
                case NetworkInterfaceType.FastEthernetFx:
                case NetworkInterfaceType.Wireless80211:
                    return !Has(ni, "VPN", "TAP-", "WireGuard", "Wintun", "ZeroTier", "Hamachi", "Fortinet", "AnyConnect");
            }
            return false;
        }

        static bool HasGateway(IPInterfaceProperties props)
        {
            foreach (var g in props.GatewayAddresses)
                if (g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any)) return true;
            return false;
        }

        public static string LocalIP()
        {
            return Current().Lan;
        }

        public static string PhoneUrl()
        {
            return "http://" + LocalIP() + ":" + Program.Port;
        }

        // IP legível (sem o prefixo ::ffff: dos clientes IPv4 no socket IPv6).
        public static string Show(IPAddress ip)
        {
            return (ip.IsIPv4MappedToIPv6 ? ip.MapToIPv4() : ip).ToString();
        }

        // Faixa 100.64.0.0/10, usada pelo Tailscale (rede privada entre os seus aparelhos).
        public static bool IsTailscale(IPAddress ip)
        {
            if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
            var b = ip.GetAddressBytes();
            return b.Length == 4 && b[0] == 100 && (b[1] & 0xC0) == 64;
        }

        // Endereço deste PC na rede do Tailscale (null se o Tailscale não estiver conectado).
        public static string TailscaleIP()
        {
            return Current().Tailscale;
        }

        public static string TailscaleUrl()
        {
            string ip = TailscaleIP();
            return ip == null ? null : "http://" + ip + ":" + Program.Port;
        }

        public static string Describe(IPAddress ip)
        {
            return Show(ip) + (IsTailscale(ip) ? " via Tailscale" : "");
        }

        // Quem pode usar o app: a rede local (Wi-Fi de casa) ou os aparelhos da sua conta
        // do Tailscale — neste caso o pedido precisa vir de um endereço do Tailscale E ter
        // chegado pelo endereço do Tailscale deste PC (ou seja, pelo túnel criptografado).
        public static bool IsAllowed(IPAddress remote, IPAddress local)
        {
            return IsLocalNetwork(remote) || (IsTailscale(remote) && IsOwnTailscale(local));
        }

        // Confere o adaptador, não só a faixa: operadoras (CGNAT, 4G, PPPoE) também usam 100.64.0.0/10,
        // e sem isso outros clientes da operadora seriam aceitos como se fossem do Tailscale.
        static bool IsOwnTailscale(IPAddress local)
        {
            string ip = Show(local);
            if (ip == Current().Tailscale) return true;
            return ip == (cache = Read()).Tailscale;
        }

        // Endereço usado no navegador (cabeçalho Host): só IP ou nome de rede local/Tailscale. Barra sites
        // da internet que apontam o próprio domínio para o IP deste PC (DNS rebinding) para passar por "mesma origem".
        public static bool IsOwnHost(string host)
        {
            host = host.Trim();
            int end = host.StartsWith("[") ? host.IndexOf(']') : -1;
            int colon = host.LastIndexOf(':');
            string name = end > 0 ? host.Substring(1, end - 1) : colon >= 0 ? host.Substring(0, colon) : host;
            IPAddress ip;
            if (IPAddress.TryParse(name, out ip)) return true;
            name = name.TrimEnd('.').ToLowerInvariant();
            if (name.IndexOf('.') < 0) return true; // localhost, nome do PC
            foreach (var suffix in new[] { ".ts.net", ".local", ".lan", ".home", ".home.arpa", ".localdomain", ".internal", ".localhost" })
                if (name.EndsWith(suffix)) return true;
            return false;
        }

        public static bool IsLocalNetwork(IPAddress ip)
        {
            if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4(); // clientes IPv4 no socket IPv6
            var b = ip.GetAddressBytes();
            if (b.Length == 16)
                return IPAddress.IsLoopback(ip)
                    || ip.IsIPv6LinkLocal                  // fe80::/10
                    || (b[0] & 0xFE) == 0xFC;              // fc00::/7 (rede local)
            return b[0] == 127
                || b[0] == 10
                || (b[0] == 172 && b[1] >= 16 && b[1] <= 31)
                || (b[0] == 192 && b[1] == 168)
                || (b[0] == 169 && b[1] == 254);
        }
    }

    // ---------------------------------------------------------------- Servidor HTTP

    class WebServer
    {
        readonly int port;
        readonly object shutdownLock = new object();
        TcpListener listener;
        Stopwatch shutdownClock;  // desde quando há um desligamento agendado (null = nenhum)
        int shutdownTotal;        // segundos dele; mudar a configuração depois não o altera
        byte[] indexHtml;
        byte[] manualHtml;        // null se o .exe foi compilado sem o manual
        byte[] iconPng;

        public WebServer(int port)
        {
            this.port = port;
        }

        public void Start()
        {
            indexHtml = LoadResource("NexoPC.index.html");
            manualHtml = LoadResource("NexoPC.manual.html");
            using (var bmp = Logo.Draw(180, false))
            using (var ms = new MemoryStream())
            {
                bmp.Save(ms, ImageFormat.Png);
                iconPng = ms.ToArray();
            }

            // O Safari abre conexões antecipadas que ficam ociosas; threads extras
            // evitam que elas atrasem as requisições de verdade.
            // Mais que MaxPerAddress: um aparelho com defeito não atrasa os outros.
            ThreadPool.SetMinThreads(96, 32);

            listener = CreateListener();
            new Thread(AcceptLoop) { IsBackground = true, Name = "http" }.Start();
        }

        // IPv4 e IPv6 no mesmo socket: no próprio PC "localhost" resolve primeiro para ::1,
        // e sem IPv6 o navegador esperava ~300 ms antes de tentar o IPv4 a cada conexão.
        TcpListener CreateListener()
        {
            TcpListener l;
            try
            {
                l = new TcpListener(IPAddress.IPv6Any, port);
                l.Server.DualMode = true;
                l.Start();
            }
            catch (SocketException)
            {
                l = new TcpListener(IPAddress.Any, port); // PC sem IPv6
                l.Start();
            }
            return l;
        }

        volatile bool stopping;

        public void Stop()
        {
            stopping = true;
            try { listener.Stop(); } catch { }
        }

        // Nunca desiste: se o socket falhar (troca de rede, suspensão, etc.),
        // registra no log e reabre a porta.
        void AcceptLoop()
        {
            while (!stopping)
            {
                TcpClient client;
                try
                {
                    client = listener.AcceptTcpClient();
                }
                catch (Exception ex)
                {
                    if (stopping) return;
                    Journal.Add("erro", L.J("Falha ao aceitar conexão, reabrindo a porta: ", "Failed to accept a connection, reopening the port: ") + ex.Message);
                    Thread.Sleep(1000);
                    try { listener.Stop(); } catch { }
                    try { listener = CreateListener(); }
                    catch (Exception ex2) { Journal.Add("erro", L.J("Não foi possível reabrir a porta: ", "Could not reopen the port: ") + ex2.Message); }
                    continue;
                }
                string from = Enter(client);
                if (from == null) { client.Close(); continue; }
                ThreadPool.QueueUserWorkItem(delegate
                {
                    try { Handle(client); }
                    finally { Leave(from); }
                });
            }
        }

        // Cada conexão aberta ocupa uma thread: sem limite, um aparelho abrindo milhares delas
        // esgotaria a memória do PC. Um celular em uso normal não passa de umas 10.
        const int MaxPerAddress = 64, MaxConnections = 256;
        readonly Dictionary<string, int> connections = new Dictionary<string, int>();
        int openConnections, lastLimitLog;
        bool limitLogged;

        // Conta a conexão; devolve o endereço dela, ou null se passou do limite (ou já caiu).
        string Enter(TcpClient client)
        {
            string from;
            try { from = ((IPEndPoint)client.Client.RemoteEndPoint).Address.ToString(); }
            catch { return null; }
            lock (connections)
            {
                int n;
                connections.TryGetValue(from, out n);
                if (n < MaxPerAddress && openConnections < MaxConnections)
                {
                    connections[from] = n + 1;
                    openConnections++;
                    return from;
                }
            }
            int now = Environment.TickCount; // só a thread de aceitação passa por aqui
            if (!limitLogged || unchecked(now - lastLimitLog) > 60000)
            {
                limitLogged = true;
                lastLimitLog = now;
                Journal.Add("aviso", L.J("Conexões demais ao mesmo tempo; as novas de ", "Too many connections at once; new ones from ") + from + L.J(" estão sendo recusadas", " are being refused"));
            }
            return null;
        }

        void Leave(string from)
        {
            lock (connections)
            {
                openConnections--;
                if (--connections[from] == 0) connections.Remove(from);
            }
        }

        void Handle(TcpClient client)
        {
            try
            {
                using (client)
                {
                    client.ReceiveTimeout = 5000;
                    client.SendTimeout = 5000;
                    client.NoDelay = true; // cabeçalho e corpo saem juntos, sem esperar a confirmação do celular
                    var stream = client.GetStream();

                    var remote = ((IPEndPoint)client.Client.RemoteEndPoint).Address;
                    var local = ((IPEndPoint)client.Client.LocalEndPoint).Address;
                    if (!Net.IsAllowed(remote, local))
                    {
                        Journal.Add("aviso", L.J("Acesso recusado de ", "Access refused from ") + Net.Show(remote) + L.J(" (fora da rede local)", " (outside the local network)"));
                        Send(stream, 403, "text/plain; charset=utf-8", L.S("Acesso permitido apenas na rede local.", "Access is only allowed on the local network."));
                        return;
                    }

                    var lines = ReadHead(client, stream);
                    if (lines == null) return;
                    var parts = lines[0].Split(' ');
                    if (parts.Length < 2) return;

                    var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    for (int n = 1; n < lines.Length; n++)
                    {
                        string line = lines[n];
                        int i = line.IndexOf(':');
                        if (i > 0) headers[line.Substring(0, i).Trim()] = line.Substring(i + 1).Trim();
                    }

                    string host;
                    if (headers.TryGetValue("Host", out host) && !Net.IsOwnHost(host))
                    {
                        Journal.Add("aviso", L.J("Acesso recusado (", "Access refused (") + Net.Show(remote) + L.J("): endereço de fora da rede (", "): address from outside the network (") + host + ")");
                        Send(stream, 403, "text/plain; charset=utf-8", L.S("Abra pelo endereço IP mostrado na janela do NexoPC.", "Open it with the IP address shown in the NexoPC window."));
                        return;
                    }

                    string target = parts[1], path = target, query = "";
                    int q = target.IndexOf('?');
                    if (q >= 0) { path = target.Substring(0, q); query = target.Substring(q + 1); }

                    // Públicos: a página (sem dados do PC), o manual e o próprio pareamento. A extensão tem a senha dela.
                    bool thisPc = Pairing.IsThisPc(remote, local, headers);
                    if (path == "/api/pair")
                    {
                        PairRequest(stream, parts[0], headers, remote);
                        return;
                    }
                    if (path == "/qr" && !thisPc)
                    {
                        Send(stream, 403, "text/plain; charset=utf-8", L.S("O QR Code só pode ser aberto no próprio PC.", "The QR Code can only be opened on the PC itself."));
                        return;
                    }
                    if (!thisPc && !IsPublic(path) && !Pairing.HasKey(headers))
                    {
                        Pairing.Refused(remote);
                        Send(stream, 401, "text/plain; charset=utf-8", L.S("Aparelho não pareado: leia o QR Code na janela do NexoPC.", "Device not paired: scan the QR Code in the NexoPC window."));
                        return;
                    }

                    string upgrade;
                    if ((path == "/ws" || path == "/screen" || path == "/ext" || path == "/audio") && headers.TryGetValue("Upgrade", out upgrade)
                        && upgrade.Equals("websocket", StringComparison.OrdinalIgnoreCase))
                    {
                        // Conexões permanentes: /ws = mouse/teclado (o celular manda "p" e o PC
                        // responde "P", para os dois lados perceberem conexão travada),
                        // /screen = espelhamento (separado para o vídeo não atrasar o mouse),
                        // /audio = som do PC (PCM Int16 estéreo) junto com a transmissão da tela,
                        // /ext = extensão do Chrome que controla o YouTube Music deste PC.
                        string kind = path == "/screen" ? "screen" : path == "/ext" ? "ext" : path == "/audio" ? "audio" : "input";
                        if (kind == "ext" && !YtmBridge.Authorized(remote, headers, query))
                        {
                            Journal.Add("aviso", L.J("Conexão de extensão recusada (", "Extension connection refused (") + Net.Show(remote) + L.J("): não é a extensão do NexoPC", "): not the NexoPC extension"));
                            Send(stream, 403, "text/plain", "403");
                            return;
                        }
                        if ((kind == "screen" && !Settings.AllowScreen) || (kind == "input" && !Settings.AllowInput))
                        {
                            Journal.Add("aviso", (kind == "screen" ? L.J("Espelhamento", "Mirroring") : L.J("Controle de mouse e teclado", "Mouse and keyboard control")) +
                                L.J(" recusado (", " refused (") + Net.Show(remote) + L.J("): desligado nas preferências do PC", "): turned off in the PC preferences"));
                            Send(stream, 403, "text/plain", "403");
                            return;
                        }
                        if (kind == "audio" && !Settings.AllowAudio)
                        {
                            Journal.Add("aviso", L.J("Áudio recusado (", "Audio refused (") + Net.Show(remote) + L.J("): desligado nas preferências do PC", "): turned off in the PC preferences"));
                            Send(stream, 403, "text/plain", "403");
                            return;
                        }
                        // O áudio só recebe do PC (o "p" do celular é opcional): sem tempo-limite de
                        // leitura. Conexão morta aparece no envio contínuo (tempo-limite de 15 s).
                        client.ReceiveTimeout = kind == "audio" ? 0 : 60000;
                        client.SendTimeout = 15000;
                        // Sem Nagle: blocos pequenos (áudio de 10/20 ms, quadros da tela) saem na hora.
                        if (kind == "audio" || kind == "screen") client.NoDelay = true;
                        if (thisPc) WebSocketSession(stream, headers, kind, remote, query);
                        else if (Pairing.Enter(stream, headers))
                        {
                            try { WebSocketSession(stream, headers, kind, remote, query); }
                            finally { Pairing.Leave(stream); }
                        }
                        return;
                    }

                    try { Route(stream, parts[0].ToUpperInvariant(), path, query, headers); }
                    catch (IOException) { }             // o celular fechou a conexão
                    catch (ObjectDisposedException) { }
                    catch (Exception ex)
                    {
                        // Falha do app (ex.: PC sem saída de som): registra uma vez e responde, em vez de sumir.
                        string failure = L.J("Falha em ", "Failure in ") + path + ": " + ex.Message;
                        if (failure != lastFailure) Journal.Add("erro", failure);
                        lastFailure = failure;
                        Send(stream, 500, "text/plain", "500");
                    }
                }
            }
            catch { }
        }

        static volatile string lastFailure;

        static bool IsPublic(string path)
        {
            return path == "/" || path == "/index.html" || path == "/manifest.webmanifest" || path == "/icon.png" ||
                   path == "/manual" || path == "/ext"; // /ext só aceita a extensão deste PC (YtmBridge.Authorized)
        }

        // O celular manda a chave do QR Code ou o código de 6 números e recebe o cookie.
        static void PairRequest(Stream stream, string method, Dictionary<string, string> headers, IPAddress remote)
        {
            string secret;
            if (method != "POST" || !headers.ContainsKey("X-Remote") || !headers.TryGetValue("X-Pair", out secret) || !SameOrigin(headers))
            {
                Send(stream, 400, "text/plain", "400");
                return;
            }
            int status = Pairing.Try(secret, remote);
            Send(stream, status, "application/json", Encoding.UTF8.GetBytes(status == 200 ? "{\"ok\":true}" : "{\"ok\":false}"),
                 status == 200 ? Pairing.SetCookie() : "");
        }

        // Lê o pedido e os cabeçalhos, com limite de tamanho (16 KB) e de tempo total (10 s): uma conexão
        // que manda um byte por vez, ou uma linha sem fim, não prende uma thread nem consome memória.
        static string[] ReadHead(TcpClient client, Stream stream)
        {
            var buffer = new byte[16 * 1024];
            int count = 0, start = Environment.TickCount;
            while (count < buffer.Length)
            {
                int left = 10000 - unchecked(Environment.TickCount - start);
                if (left <= 0) return null;
                client.ReceiveTimeout = Math.Min(5000, left);
                int n = stream.Read(buffer, count, buffer.Length - count);
                if (n <= 0) return null;
                int i = count;
                count += n;
                for (; i < count; i++)
                    if (buffer[i] == '\n' && ((i >= 1 && buffer[i - 1] == '\n') || (i >= 2 && buffer[i - 1] == '\r' && buffer[i - 2] == '\n')))
                        return Encoding.ASCII.GetString(buffer, 0, i).Replace("\r", "").Split('\n');
            }
            return null;
        }

        void Route(Stream stream, string method, string path, string query, Dictionary<string, string> headers)
        {
            if (method == "GET")
            {
                switch (path)
                {
                    case "/":
                    case "/index.html":
                        Send(stream, 200, "text/html; charset=utf-8", PageFile("index.html", indexHtml)); return;
                    case "/manifest.webmanifest":
                        Send(stream, 200, "application/manifest+json; charset=utf-8",
                             "{\"name\":\"NexoPC\",\"short_name\":\"NexoPC\",\"start_url\":\"/\",\"scope\":\"/\",\"display\":\"standalone\"," +
                             "\"background_color\":\"#05050a\",\"theme_color\":\"#05050a\",\"icons\":[{\"src\":\"/icon.png\",\"sizes\":\"any\",\"type\":\"image/png\"}]}"); return;
                    case "/icon.png":
                        Send(stream, 200, "image/png", iconPng); return;
                    case "/manual":
                        byte[] manual = PageFile("manual.html", manualHtml);
                        if (manual == null) Send(stream, 404, "text/plain; charset=utf-8", L.S("O manual não veio nesta cópia do NexoPC.", "This copy of NexoPC does not include the manual."));
                        else Send(stream, 200, "text/html; charset=utf-8", manual);
                        return;
                    case "/qr":
                        Send(stream, 200, "text/html; charset=utf-8", QrPage.Html(Net.PhoneUrl(), Net.TailscaleUrl())); return;
                    case "/api/status":
                        Send(stream, 200, "application/json", Status()); return;
                    case "/api/media/art":
                    case "/api/media/icon":
                        string type;
                        byte[] image = path == "/api/media/art" ? NowPlaying.Art(out type) : NowPlaying.Icon(out type);
                        if (image == null) Send(stream, 404, "text/plain", "404");
                        else Send(stream, 200, type, image);
                        return;
                    case "/api/media/hiart":
                        Send(stream, 200, "application/json; charset=utf-8", HiResArt.Json()); return;
                    case "/api/log":
                        long since;
                        long.TryParse(QueryValue(query, "since"), out since);
                        Send(stream, 200, "application/json; charset=utf-8", Journal.Json(since)); return;
                    // YouTube Music (respondido pela extensão do Chrome no PC)
                    case "/api/ytm/status":
                        // 8 s: a extensão "dorme" quando parada e a aba em segundo plano responde devagar.
                        Send(stream, 200, "application/json; charset=utf-8", YtmBridge.Call("ping", "{}", 8000)); return;
                    case "/api/ytm/search":
                        string q = QueryValue(query, "q").Trim();
                        if (q.Length == 0 || q.Length > 200) { Send(stream, 400, "text/plain", "400"); return; }
                        Send(stream, 200, "application/json; charset=utf-8",
                             YtmBridge.Call("search", "{\"q\":\"" + JsonEscape(q) + "\"}", 15000)); return;
                    case "/api/ytm/home":
                        Send(stream, 200, "application/json; charset=utf-8", YtmBridge.Call("home", "{}", 15000)); return;
                    case "/api/ytm/library":
                        Send(stream, 200, "application/json; charset=utf-8", YtmBridge.Call("library", "{}", 15000)); return;
                    case "/api/ytm/browse":
                        string id = QueryValue(query, "id");
                        if (!YtmBridge.ValidId(id)) { Send(stream, 400, "text/plain", "400"); return; }
                        Send(stream, 200, "application/json; charset=utf-8",
                             YtmBridge.Call("browse", "{\"id\":\"" + id + "\"}", 15000)); return;
                    case "/api/ytm/queue":
                        Send(stream, 200, "application/json; charset=utf-8", YtmBridge.Call("queue", "{}", 8000)); return;
                    case "/api/ytm/likestatus":
                        string lv = QueryValue(query, "v");
                        if (!YtmBridge.ValidId(lv)) { Send(stream, 400, "text/plain", "400"); return; }
                        Send(stream, 200, "application/json; charset=utf-8",
                             YtmBridge.Call("likeStatus", "{\"videoId\":\"" + lv + "\"}", 8000)); return;
                }
                Send(stream, 404, "text/plain", "404");
                return;
            }

            if (method != "POST")
            {
                Send(stream, 405, "text/plain", "405");
                return;
            }

            // Cabeçalho customizado força preflight CORS: sites maliciosos abertos
            // no navegador do PC não conseguem disparar comandos.
            if (!headers.ContainsKey("X-Remote"))
            {
                Send(stream, 403, "text/plain", "403");
                return;
            }

            // YouTube Music: tocar algo escolhido no celular / abrir o YouTube Music no PC.
            if (path == "/api/ytm/play")
            {
                string v = QueryValue(query, "v"), list = QueryValue(query, "list");
                if ((v.Length == 0 && list.Length == 0) || (v.Length > 0 && !YtmBridge.ValidId(v)) || (list.Length > 0 && !YtmBridge.ValidId(list)))
                {
                    Send(stream, 400, "text/plain", "400");
                    return;
                }
                Send(stream, 200, "application/json; charset=utf-8",
                     YtmBridge.Act("play", "{\"videoId\":\"" + v + "\",\"playlistId\":\"" + list + "\"}", 10000));
                return;
            }
            // Fila e curtidas: pular para um item, "tocar a seguir", "adicionar à fila", curtir.
            if (path == "/api/ytm/queue/play" || path == "/api/ytm/queue/add" || path == "/api/ytm/like")
            {
                string v = QueryValue(query, "v");
                if (!YtmBridge.ValidId(v)) { Send(stream, 400, "text/plain", "400"); return; }
                string cmd, args;
                if (path == "/api/ytm/queue/play")
                {
                    cmd = "queuePlay";
                    args = "{\"videoId\":\"" + v + "\",\"index\":" + Math.Max(0, ParseInt(query, "i", 0)) +
                           ",\"auto\":" + (QueryValue(query, "auto") == "1" ? "true" : "false") + "}";
                }
                else if (path == "/api/ytm/queue/add")
                {
                    cmd = "queueAdd";
                    args = "{\"videoId\":\"" + v + "\",\"next\":" + (QueryValue(query, "next") == "1" ? "true" : "false") + "}";
                }
                else
                {
                    cmd = "like";
                    args = "{\"videoId\":\"" + v + "\",\"on\":" + (QueryValue(query, "on") == "0" ? "false" : "true") + "}";
                }
                Send(stream, 200, "application/json; charset=utf-8", YtmBridge.Act(cmd, args, 10000));
                return;
            }
            if (path == "/api/ytm/launch")
            {
                Send(stream, 200, "application/json; charset=utf-8", "{\"ok\":true,\"data\":{\"how\":\"" + YtmBridge.Launch() + "\"}}");
                return;
            }

            switch (path)
            {
                case "/api/volume": Audio.SetVolume(ParseInt(query, "level", -1)); break;
                case "/api/volume/up": Audio.Step(+5); break;
                case "/api/volume/down": Audio.Step(-5); break;
                case "/api/mute": Audio.ToggleMute(); break;
                case "/api/media/playpause": MediaKeys.Press(MediaKeys.PlayPause); break;
                case "/api/media/next": MediaKeys.Press(MediaKeys.Next); break;
                case "/api/media/prev": MediaKeys.Press(MediaKeys.Prev); break;
                case "/api/media/seek":
                    double pos;
                    if (!double.TryParse(QueryValue(query, "pos"), System.Globalization.NumberStyles.Float,
                                         System.Globalization.CultureInfo.InvariantCulture, out pos)) pos = -1;
                    NowPlaying.Seek(pos);
                    break;
                case "/api/shutdown":
                    if (!Settings.AllowShutdown)
                    {
                        Journal.Add("aviso", L.J("Pedido de desligamento recusado: desligado nas preferências do PC", "Shutdown request refused: turned off in the PC preferences"));
                        Send(stream, 403, "text/plain", "403");
                        return;
                    }
                    StartShutdown();
                    break;
                case "/api/shutdown/cancel": CancelShutdown(); break;
                case "/api/display/off": Display.Off(); break;
                case "/api/log/clear": Journal.Clear(); break;
                default: Send(stream, 404, "text/plain", "404"); return;
            }
            Send(stream, 200, "application/json", Status());
        }

        // ------------------------------------------------ WebSocket (mouse e teclado)

        void WebSocketSession(Stream stream, Dictionary<string, string> headers, string kind, IPAddress remote, string query)
        {
            bool screen = kind == "screen", ext = kind == "ext", audio = kind == "audio";
            string key;
            // A extensão já foi verificada antes (origem chrome-extension:// + senha); o resto
            // precisa vir da própria página do NexoPC.
            if (!headers.TryGetValue("Sec-WebSocket-Key", out key) || (!ext && !SameOrigin(headers)))
            {
                string origin;
                headers.TryGetValue("Origin", out origin);
                Journal.Add("aviso", L.J("Conexão recusada: origem não autorizada (", "Connection refused: origin not allowed (") + (origin ?? "?") + ")");
                Send(stream, 403, "text/plain", "403");
                return;
            }

            string accept;
            using (var sha = SHA1.Create())
                accept = Convert.ToBase64String(sha.ComputeHash(
                    Encoding.ASCII.GetBytes(key + "258EAFA5-E914-47DA-95CA-C5AB0DC85B11")));
            var h = Encoding.ASCII.GetBytes("HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\n" +
                                            "Connection: Upgrade\r\nSec-WebSocket-Accept: " + accept + "\r\n\r\n");
            stream.Write(h, 0, h.Length);

            string who = (screen ? L.J("Tela", "Screen") : ext ? L.J("Extensão do YouTube Music", "YouTube Music extension") : audio ? L.J("Áudio", "Audio") : L.J("Mouse/teclado", "Mouse/keyboard")) + " (" + Net.Describe(remote) + ")";
            int framesBefore = Thread.VolatileRead(ref framesCaptured);
            var started = DateTime.Now;
            string reason = "?";
            var audioInfo = new string[1]; // resumo do envio do áudio, preenchido ao terminar
            Journal.Add("conexao", who + L.J(" conectado", " connected"));
            if (screen) Interlocked.Increment(ref screenClients);
            else if (audio) Interlocked.Increment(ref audioClients);
            else if (!ext) { Interlocked.Increment(ref inputClients); RemoteInput.Open(stream, remote.ToString()); }
            try
            {
                reason = ReadMessages(stream, kind, query, audioInfo);
            }
            catch (Exception ex)
            {
                reason = DescribeDrop(ex);
            }
            finally
            {
                if (screen) Interlocked.Decrement(ref screenClients);
                else if (audio) Interlocked.Decrement(ref audioClients);
                else if (!ext) { Interlocked.Decrement(ref inputClients); RemoteInput.Close(stream); }
                double secs = (DateTime.Now - started).TotalSeconds;
                string extra = screen ? ", " + (Thread.VolatileRead(ref framesCaptured) - framesBefore) + L.J(" quadros", " frames")
                             : audio && audioInfo[0] != null ? " — " + audioInfo[0] : "";
                Journal.Add(reason == "fechada pelo celular" ? "desconexao" : "aviso",
                    who + L.J(" desconectado após ", " disconnected after ") + Math.Round(secs) + " s" + extra + " — " + (reason == "fechada pelo celular" ? L.J(reason, "closed by the phone") : reason));
            }
        }

        static string DescribeDrop(Exception ex)
        {
            var se = (ex.InnerException as SocketException) ?? (ex as SocketException);
            if (se != null && se.SocketErrorCode == SocketError.TimedOut) return L.J("60 s sem receber nada (tempo esgotado)", "nothing received for 60 s (timed out)");
            if (se != null && (se.SocketErrorCode == SocketError.ConnectionReset || se.SocketErrorCode == SocketError.ConnectionAborted))
                return L.J("conexão perdida (Wi-Fi caiu ou a página foi fechada)", "connection lost (Wi-Fi dropped or the page was closed)");
            if (ex is EndOfStreamException) return L.J("conexão encerrada sem aviso", "connection closed without notice");
            return L.J("erro: ", "error: ") + ex.Message;
        }

        // Conexões abertas e quadros capturados, expostos em /api/status: permitem
        // conferir que nada fica rodando em segundo plano sem ter sido pedido.
        static int inputClients, screenClients, audioClients, framesCaptured;
        public static int InputClients { get { return Thread.VolatileRead(ref inputClients); } }
        public static int ScreenClients { get { return Thread.VolatileRead(ref screenClients); } }
        public static int AudioClients { get { return Thread.VolatileRead(ref audioClients); } }

        // Lê mensagens até a conexão terminar; devolve o motivo do fim.
        string ReadMessages(Stream stream, string kind, string query, string[] audioInfo)
        {
            // A tela e a extensão escrevem de mais de uma thread: as escritas passam por este lock.
            var writeLock = new object();
            Action<int, byte[]> write = (op, data) => { lock (writeLock) WriteFrame(stream, op, data); };
            ScreenStreamer streamer = kind == "screen" ? new ScreenStreamer(write) : null;
            AudioSender sound = null;
            if (kind == "ext") YtmBridge.Attach(write);
            try
            {
                if (kind == "audio")
                {
                    // Abre (ou reaproveita) a captura do som do PC na qualidade pedida (?q=std|hq|max)
                    // e manda o cabeçalho "h <taxa> 2 <s16|f32>".
                    sound = new AudioSender(write, stream, LoopbackAudio.ParseQuality(QueryValue(query, "q")));
                    string err = sound.Begin();
                    if (err != null)
                    {
                        write(0x1, Encoding.UTF8.GetBytes("x " + err));
                        write(0x8, new byte[0]);
                        return L.J("captura do áudio falhou: ", "audio capture failed: ") + err;
                    }
                }
                try
                {
                    string r = ReadLoop(stream, kind, write, streamer);
                    if (sound != null && sound.Failure != null) return sound.Failure;
                    return r;
                }
                catch (Exception)
                {
                    // O envio do áudio fecha a conexão quando falha: o motivo real fica guardado nele.
                    if (sound != null && sound.Failure != null) return sound.Failure;
                    throw;
                }
            }
            finally
            {
                if (streamer != null) streamer.Dispose();
                if (sound != null) { sound.Dispose(); audioInfo[0] = sound.Summary(); }
                if (kind == "ext") YtmBridge.Detach(write);
            }
        }

        // Envio do áudio para uma conexão. A captura (compartilhada) só põe os blocos numa fila;
        // uma thread desta conexão envia. Se o celular ficar lento, os blocos mais antigos são
        // descartados acima de ~600 ms (std) ou ~5 s (hq/max, onde a latência não importa e a
        // prioridade é não cortar): a captura nunca espera por ninguém.
        sealed class AudioSender : IDisposable
        {
            readonly Action<int, byte[]> write;
            readonly Stream stream;
            readonly int quality;
            readonly Queue<byte[]> queue = new Queue<byte[]>();
            readonly AutoResetEvent signal = new AutoResetEvent(false);
            LoopbackAudio.Sink sink;
            Thread sender;
            int maxQueued = 30;
            long dropped, sent;
            long fills0, disc0;
            bool gap;                   // blocos descartados: o próximo não continua o último enviado
            float lastL, lastR;         // última amostra enviada
            volatile bool closed;
            volatile string failText;   // "x motivo" a enviar antes de encerrar
            public volatile string Failure; // motivo do fim (para o registro de atividade)

            public AudioSender(Action<int, byte[]> write, Stream stream, int quality)
            {
                this.write = write;
                this.stream = stream;
                this.quality = quality;
            }

            // Devolve null se deu certo, ou o motivo da falha (em português).
            public string Begin()
            {
                string error;
                fills0 = LoopbackAudio.SilenceFills;
                disc0 = LoopbackAudio.Discontinuities;
                sink = LoopbackAudio.Subscribe(quality, OnBlock, OnFail, out error);
                if (sink == null) return error;
                int limitMs = quality == LoopbackAudio.QStd ? 600 : 5000;
                lock (queue) maxQueued = Math.Max(4, limitMs / Math.Max(1, sink.BlockMs));
                // O cabeçalho sai antes de qualquer bloco binário (a fila só começa a andar depois).
                write(0x1, Encoding.ASCII.GetBytes(sink.Header));
                sender = new Thread(SendLoop) { IsBackground = true, Name = "audio-envio" };
                sender.Start();
                return null;
            }

            // Resumo para o registro de atividade ao desconectar.
            public string Summary()
            {
                string q = LoopbackAudio.QualityName(quality);
                if (sink == null) return L.J("qualidade ", "quality ") + q;
                return L.J("qualidade ", "quality ") + q + " (" + sink.Header.Substring(2) + "), " +
                       Interlocked.Read(ref dropped) + L.J(" blocos descartados, ", " blocks dropped, ") +
                       (LoopbackAudio.SilenceFills - fills0) + L.J(" preenchimentos de silêncio, ", " silence fills, ") +
                       (LoopbackAudio.Discontinuities - disc0) + L.J(" descontinuidades", " discontinuities");
            }

            void OnBlock(byte[] pcm)
            {
                if (closed) return;
                lock (queue)
                {
                    queue.Enqueue(pcm);
                    // Rede lenta: abre espaço de uma vez (um corte só, emendado no envio). Tirar um
                    // bloco a cada bloco novo picotava o som o tempo todo.
                    if (queue.Count > maxQueued)
                    {
                        while (queue.Count > maxQueued / 2) { queue.Dequeue(); dropped++; }
                        gap = true;
                    }
                }
                signal.Set();
            }

            void OnFail(string reason)
            {
                if (reason == null)
                {
                    // Taxa de som do PC mudou: fecha sem "x"; o celular reconecta e recebe a nova.
                    Failure = L.J("a taxa de som do PC mudou (o celular reconecta sozinho)", "the PC sample rate changed (the phone reconnects by itself)");
                    Close();
                    return;
                }
                Failure = L.J("captura do áudio falhou: ", "audio capture failed: ") + reason;
                failText = "x " + reason;
                signal.Set();
            }

            void SendLoop()
            {
                try
                {
                    while (!closed)
                    {
                        signal.WaitOne(500);
                        if (closed) return;
                        string fail = failText;
                        if (fail != null)
                        {
                            write(0x1, Encoding.UTF8.GetBytes(fail));
                            write(0x8, new byte[0]);
                            Thread.Sleep(1500); // dá tempo do celular responder o fechamento
                            Close();
                            return;
                        }
                        while (!closed)
                        {
                            byte[] pcm = null;
                            bool joined = false;
                            lock (queue) { if (queue.Count > 0) { pcm = queue.Dequeue(); joined = gap; gap = false; } }
                            if (pcm == null) break;
                            if (joined && sent > 0) pcm = Join(pcm);
                            int end = pcm.Length;
                            if (sink.Float32) { lastL = BitConverter.ToSingle(pcm, end - 8); lastR = BitConverter.ToSingle(pcm, end - 4); }
                            else { lastL = BitConverter.ToInt16(pcm, end - 4); lastR = BitConverter.ToInt16(pcm, end - 2); }
                            write(0x2, pcm);
                            sent++;
                        }
                    }
                }
                catch (Exception ex)
                {
                    if (!closed)
                    {
                        // Se a captura já encerrou a conexão (troca de taxa), o motivo dela é o que vale.
                        if (Failure == null) Failure = L.J("envio do áudio falhou: ", "sending audio failed: ") + DescribeDrop(ex);
                        Close();
                    }
                }
            }

            // Emenda depois de um corte: a diferença entre a última amostra enviada e a primeira
            // deste bloco some em 5 ms. Trabalha numa cópia (o bloco é dividido entre conexões).
            byte[] Join(byte[] pcm)
            {
                var b = (byte[])pcm.Clone();
                bool f = sink.Float32;
                int bpf = f ? 8 : 4, n = Math.Min(b.Length / bpf, sink.Rate / 200);
                float dl = 0, dr = 0;
                for (int i = 0; i < n; i++)
                {
                    int o = i * bpf;
                    float l = f ? BitConverter.ToSingle(b, o) : BitConverter.ToInt16(b, o);
                    float r = f ? BitConverter.ToSingle(b, o + 4) : BitConverter.ToInt16(b, o + 2);
                    if (i == 0) { dl = lastL - l; dr = lastR - r; }
                    float k = (float)(0.5 + 0.5 * Math.Cos(Math.PI * i / n));
                    l += dl * k; r += dr * k;
                    if (f)
                    {
                        Buffer.BlockCopy(BitConverter.GetBytes(l), 0, b, o, 4);
                        Buffer.BlockCopy(BitConverter.GetBytes(r), 0, b, o + 4, 4);
                    }
                    else
                    {
                        Buffer.BlockCopy(BitConverter.GetBytes((short)Math.Max(-32768f, Math.Min(32767f, l))), 0, b, o, 2);
                        Buffer.BlockCopy(BitConverter.GetBytes((short)Math.Max(-32768f, Math.Min(32767f, r))), 0, b, o + 2, 2);
                    }
                }
                return b;
            }

            // Encerra a conexão (a leitura em ReadLoop termina com exceção).
            void Close()
            {
                try { stream.Close(); } catch { }
            }

            public void Dispose()
            {
                closed = true;
                if (sink != null) LoopbackAudio.Unsubscribe(sink);
                signal.Set();
            }
        }

        string ReadLoop(Stream stream, string kind, Action<int, byte[]> write, ScreenStreamer streamer)
        {
            bool screen = kind == "screen";
            // Respostas da extensão (listas de músicas) podem ser grandes; o resto é pequeno.
            int maxLength = kind == "ext" ? 4 * 1024 * 1024 : 64 * 1024;
            MemoryStream partial = null; // mensagem que chega em pedaços (o Chrome divide as grandes)
            int partialOpcode = 0;
            while (true)
            {
                var head = ReadExact(stream, 2);
                int opcode = head[0] & 0x0F;
                bool final = (head[0] & 0x80) != 0;
                bool masked = (head[1] & 0x80) != 0;
                long length = head[1] & 0x7F;
                if (length == 126)
                {
                    var ext = ReadExact(stream, 2);
                    length = (ext[0] << 8) | ext[1];
                }
                else if (length == 127)
                {
                    var ext = ReadExact(stream, 8);
                    length = 0;
                    for (int i = 0; i < 8; i++) length = (length << 8) | ext[i];
                }
                if (length < 0 || length > maxLength) return L.J("mensagem grande demais (inválida)", "message too large (invalid)");

                var mask = masked ? ReadExact(stream, 4) : null;
                var payload = ReadExact(stream, (int)length);
                if (masked) for (int i = 0; i < payload.Length; i++) payload[i] ^= mask[i % 4];

                if (opcode == 0x0 || (opcode <= 0x2 && !final))
                {
                    if (opcode != 0x0) { partial = new MemoryStream(); partialOpcode = opcode; }
                    if (partial == null) return L.J("mensagem fora de ordem (inválida)", "message out of order (invalid)");
                    if (partial.Length + payload.Length > maxLength) return L.J("mensagem grande demais (inválida)", "message too large (invalid)");
                    partial.Write(payload, 0, payload.Length);
                    if (!final) continue;
                    payload = partial.ToArray();
                    opcode = partialOpcode;
                    partial = null;
                }

                switch (opcode)
                {
                    case 0x1:
                        string text = Encoding.UTF8.GetString(payload);
                        if (screen)
                        {
                            if (text.StartsWith("f ")) streamer.Request(text);
                        }
                        else if (kind == "audio")
                        {
                            // Só o ping importa; o resto que o celular mandar é ignorado.
                            if (text == "p") write(0x1, new byte[] { (byte)'P' });
                        }
                        else if (kind == "ext")
                        {
                            YtmBridge.OnMessage(text);
                        }
                        else
                        {
                            // Desligado nas preferências do PC: vale também para quem já estava conectado.
                            if (!Settings.AllowInput)
                            {
                                write(0x1, Encoding.UTF8.GetBytes("x " + L.J("mouse e teclado desligados nas preferências do PC", "mouse and keyboard turned off in the PC preferences")));
                                write(0x8, new byte[0]);
                                return L.J("mouse e teclado desligados nas preferências do PC", "mouse and keyboard turned off in the PC preferences");
                            }
                            string reply = RemoteInput.Execute(text, stream);
                            if (reply != null) write(0x1, Encoding.UTF8.GetBytes(reply));
                        }
                        break;
                    case 0x8: write(0x8, new byte[0]); return "fechada pelo celular";
                    case 0x9: write(0xA, payload); break;
                }
            }
        }

        // Bloqueia sites abertos no navegador do PC de controlarem o mouse via WebSocket.
        static bool SameOrigin(Dictionary<string, string> headers)
        {
            string origin, host;
            if (!headers.TryGetValue("Origin", out origin)) return true;
            if (!headers.TryGetValue("Host", out host)) return false;
            Uri uri;
            return Uri.TryCreate(origin, UriKind.Absolute, out uri)
                && string.Equals(uri.Authority, host, StringComparison.OrdinalIgnoreCase);
        }

        static byte[] ReadExact(Stream stream, int count)
        {
            var buffer = new byte[count];
            int read = 0;
            while (read < count)
            {
                int n = stream.Read(buffer, read, count - read);
                if (n <= 0) throw new EndOfStreamException();
                read += n;
            }
            return buffer;
        }

        static void WriteFrame(Stream stream, int opcode, byte[] payload)
        {
            byte[] head;
            if (payload.Length < 126)
                head = new byte[] { (byte)(0x80 | opcode), (byte)payload.Length };
            else if (payload.Length <= 0xFFFF)
                head = new byte[] { (byte)(0x80 | opcode), 126, (byte)(payload.Length >> 8), (byte)payload.Length };
            else
            {
                head = new byte[10];
                head[0] = (byte)(0x80 | opcode);
                head[1] = 127;
                for (int i = 0; i < 8; i++) head[9 - i] = (byte)((long)payload.Length >> (8 * i));
            }
            if (payload.Length <= 32 * 1024)
            {
                // Mensagem pequena (áudio, mouse): cabeçalho e dados no mesmo pacote de rede.
                var all = new byte[head.Length + payload.Length];
                Buffer.BlockCopy(head, 0, all, 0, head.Length);
                Buffer.BlockCopy(payload, 0, all, head.Length, payload.Length);
                stream.Write(all, 0, all.Length);
                return;
            }
            stream.Write(head, 0, head.Length);
            stream.Write(payload, 0, payload.Length);
        }

        static volatile bool captureFailing;

        // Transmissão da tela de uma conexão, em duas etapas que rodam ao mesmo tempo:
        // a thread de leitura CAPTURA o quadro pedido e passa para uma thread que COMPRIME
        // e envia. Enquanto um quadro é comprimido, o próximo já está sendo capturado —
        // é isso que permite chegar a 60 quadros/s (captura ~13 ms + compressão ~5 ms).
        // A fila tem só 2 vagas: se o envio atrasa, a captura espera (nunca acumula atraso).
        //   pedido: "f larguraMax qualidade zoom [centroX centroY]"
        //   resposta: quadro binário (cabeçalho + JPEG) ou "x motivo" (tela bloqueada / UAC)
        sealed class ScreenStreamer : IDisposable
        {
            sealed class Job { public ScreenCapture.Shot Shot; public int Quality; }

            readonly Action<int, byte[]> write;
            readonly BlockingCollection<Job> queue = new BlockingCollection<Job>(2);
            readonly Thread encoder;
            volatile bool broken;

            public ScreenStreamer(Action<int, byte[]> write)
            {
                this.write = write;
                encoder = new Thread(EncodeLoop) { IsBackground = true, Name = "tela-jpeg" };
                encoder.Start();
            }

            public void Request(string request)
            {
                if (broken) throw new IOException(L.J("envio da tela falhou", "sending the screen failed"));
                var p = request.Split(' ');
                int width, quality, zoom, cx, cy;
                if (p.Length < 4 || !int.TryParse(p[1], out width) || !int.TryParse(p[2], out quality) || !int.TryParse(p[3], out zoom))
                    return;
                Point? center = null;
                if (p.Length >= 6 && int.TryParse(p[4], out cx) && int.TryParse(p[5], out cy)) center = new Point(cx, cy);

                // Ajustes da janela do PC (aba Transmissão) têm prioridade sobre o pedido do celular.
                if (!Settings.AllowScreen)
                {
                    // Avisa o motivo (o celular para de vez); derrubar a conexão o faria tentar para sempre.
                    if (!refused) Journal.Add("aviso", L.J("Espelhamento interrompido: desligado nas preferências do PC", "Mirroring stopped: turned off in the PC preferences"));
                    refused = true;
                    pendingError = L.J("espelhamento desligado nas preferências do PC", "mirroring turned off in the PC preferences");
                    queue.Add(new Job { Shot = null, Quality = 0 });
                    return;
                }
                refused = false;
                if (Settings.Quality > 0) quality = Settings.Quality;
                if (Settings.MaxWidth > 0) width = Math.Min(width, Settings.MaxWidth);
                int interval = 1000 / Math.Max(5, Settings.MaxFps);
                long now = Environment.TickCount;
                long wait = lastFrame + interval - now;
                if (wait > 0 && wait <= interval) Thread.Sleep((int)wait);
                // Atraso pequeno (o Sleep passa do ponto em até ~15 ms) é compensado no próximo quadro;
                // contando sempre a partir de "agora", o limite de 30 virava ~24 quadros/s.
                lastFrame = Math.Abs(wait) <= interval ? lastFrame + interval : now;

                ScreenCapture.Shot shot;
                try
                {
                    shot = ScreenCapture.Capture(width, zoom, center);
                }
                catch (Exception ex)
                {
                    // Registra só a primeira falha de uma sequência (ex.: PC bloqueado gera uma por quadro).
                    if (!captureFailing) Journal.Add("erro", L.J("Falha ao capturar a tela: ", "Failed to capture the screen: ") + ex.Message);
                    captureFailing = true;
                    pendingError = ex.Message;
                    queue.Add(new Job { Shot = null, Quality = 0 }); // marca a falha na ordem certa
                    return;
                }
                if (captureFailing) Journal.Add("info", L.J("Captura de tela voltou a funcionar", "Screen capture is working again"));
                captureFailing = false;
                queue.Add(new Job { Shot = shot, Quality = quality });
            }

            volatile string pendingError;
            bool refused;
            long lastFrame;

            void EncodeLoop()
            {
                foreach (var job in queue.GetConsumingEnumerable())
                {
                    try
                    {
                        if (broken) continue;
                        if (job.Shot == null) { write(0x1, Encoding.UTF8.GetBytes("x " + (pendingError ?? L.J("tela indisponível", "screen unavailable")))); continue; }
                        byte[] frame = ScreenCapture.Encode(job.Shot, job.Quality);
                        Interlocked.Increment(ref framesCaptured);
                        write(0x2, frame);
                    }
                    catch
                    {
                        broken = true; // celular sumiu; a leitura percebe e encerra a conexão
                    }
                    finally
                    {
                        if (job.Shot != null) job.Shot.Dispose();
                    }
                }
            }

            public void Dispose()
            {
                queue.CompleteAdding();
                encoder.Join(3000);
                Job leftover;
                while (queue.TryTake(out leftover)) if (leftover.Shot != null) leftover.Shot.Dispose();
            }
        }

        // Taxa nativa da saída de som (0 se desconhecida); consulta leve com cache de 10 s.
        static int AudioRateSafe()
        {
            try { return LoopbackAudio.DeviceRate(); } catch { return 0; }
        }

        string Status()
        {
            int volume = -1;
            bool muted = false;
            try { Audio.Get(out volume, out muted); } catch { }

            int shutdownIn = -1, total = Settings.ShutdownSeconds;
            lock (shutdownLock)
            {
                if (shutdownClock != null)
                {
                    double s = shutdownTotal - shutdownClock.Elapsed.TotalSeconds;
                    if (s > 0) { shutdownIn = (int)Math.Ceiling(s); total = shutdownTotal; }
                    else shutdownClock = null;
                }
            }

            return "{\"volume\":" + volume +
                   ",\"muted\":" + (muted ? "true" : "false") +
                   ",\"shutdownIn\":" + shutdownIn +
                   ",\"shutdownTotal\":" + total +
                   ",\"host\":\"" + JsonEscape(Environment.MachineName) + "\"" +
                   ",\"allowInput\":" + (Settings.AllowInput ? "true" : "false") +
                   ",\"inputClients\":" + Thread.VolatileRead(ref inputClients) +
                   ",\"screenClients\":" + Thread.VolatileRead(ref screenClients) +
                   ",\"audioClients\":" + Thread.VolatileRead(ref audioClients) +
                   ",\"audioRate\":" + AudioRateSafe() +
                   ",\"framesCaptured\":" + Thread.VolatileRead(ref framesCaptured) +
                   ",\"media\":" + NowPlaying.Json() + "}";
        }

        void StartShutdown()
        {
            lock (shutdownLock)
            {
                if (shutdownClock != null && shutdownClock.Elapsed.TotalSeconds < shutdownTotal) return;
                int seconds = Settings.ShutdownSeconds;
                // Com tempo acima de 0 o Windows fecha os programas à força no fim da contagem.
                int code = RunHidden("shutdown.exe", "/s /t " + seconds);
                if (code != 0) // o celular mostraria uma contagem que não termina em nada
                    throw new InvalidOperationException(code == 1190 ? L.J("já existe um desligamento agendado no Windows", "a shutdown is already scheduled in Windows")
                                                                     : L.J("o Windows recusou o desligamento (código ", "Windows refused the shutdown (code ") + code + ")");
                shutdownTotal = seconds;
                shutdownClock = Stopwatch.StartNew();
                Journal.Add("info", L.J("Desligamento do PC agendado para daqui a ", "PC shutdown scheduled in ") +
                    (seconds < 60 ? seconds + " s" : seconds / 60 + ":" + (seconds % 60).ToString("00") + " min"));
            }
        }

        void CancelShutdown()
        {
            lock (shutdownLock)
            {
                RunHidden("shutdown.exe", "/a");
                shutdownClock = null;
                Journal.Add("info", L.J("Desligamento do PC cancelado", "PC shutdown canceled"));
            }
        }

        // Devolve o código de saída (0 = deu certo).
        static int RunHidden(string exe, string args)
        {
            var psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, exe), args)
            {
                UseShellExecute = false,
                CreateNoWindow = true
            };
            using (var p = Process.Start(psi)) return p.WaitForExit(5000) ? p.ExitCode : 0;
        }

        static int ParseInt(string query, string name, int fallback)
        {
            foreach (var pair in query.Split('&'))
            {
                var kv = pair.Split('=');
                int v;
                if (kv.Length == 2 && kv[0] == name && int.TryParse(Uri.UnescapeDataString(kv[1]), out v)) return v;
            }
            return fallback;
        }

        // Usa a página (index.html, manual.html) da pasta do app, se existir (ajustes visuais valem só
        // recarregando a página, sem fechar o app); senão, a cópia embutida no .exe.
        static byte[] PageFile(string name, byte[] builtIn)
        {
            try
            {
                string file = Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), name);
                if (File.Exists(file)) return File.ReadAllBytes(file);
            }
            catch { }
            return builtIn;
        }

        static string QueryValue(string query, string name)
        {
            foreach (var pair in query.Split('&'))
            {
                var kv = pair.Split('=');
                if (kv.Length == 2 && kv[0] == name) return Uri.UnescapeDataString(kv[1]);
            }
            return "";
        }

        public static string JsonEscape(string s)
        {
            var sb = new StringBuilder(s.Length + 8);
            foreach (char c in s)
            {
                switch (c)
                {
                    case '\\': sb.Append("\\\\"); break;
                    case '"': sb.Append("\\\""); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4"));
                        else sb.Append(c);
                        break;
                }
            }
            return sb.ToString();
        }

        static byte[] LoadResource(string name)
        {
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
            using (var ms = new MemoryStream())
            {
                if (s == null) return null;
                s.CopyTo(ms);
                return ms.ToArray();
            }
        }

        static void Send(Stream stream, int status, string contentType, string body)
        {
            Send(stream, status, contentType, Encoding.UTF8.GetBytes(body));
        }

        static void Send(Stream stream, int status, string contentType, byte[] body, string extraHeaders = "")
        {
            string reason = status == 200 ? "OK" : status == 400 ? "Bad Request" : status == 500 ? "Internal Server Error" : status == 401 ? "Unauthorized" : status == 403 ? "Forbidden" : status == 429 ? "Too Many Requests" : status == 404 ? "Not Found" : "Method Not Allowed";
            string head = "HTTP/1.1 " + status + " " + reason + "\r\n" +
                          "Content-Type: " + contentType + "\r\n" +
                          "Content-Length: " + body.Length + "\r\n" +
                          "Cache-Control: no-store\r\n" +
                          extraHeaders +
                          "X-Frame-Options: DENY\r\n" + // outro site não pode embutir a página e enganar os toques
                          "Connection: close\r\n\r\n";
            var h = Encoding.ASCII.GetBytes(head);
            stream.Write(h, 0, h.Length);
            stream.Write(body, 0, body.Length);
            stream.Flush();
        }
    }

    // ---------------------------------------------------------------- Pareamento
    // Só controla o PC quem leu o QR Code (que leva a chave) ou digitou o código de 6 números da janela.
    // O celular guarda a chave num cookie; o próprio PC não precisa dela.
    static class Pairing
    {
        public const string Cookie = "prkey";
        const int MaxWrong = 5, LockMs = 60000;
        static readonly object sync = new object();
        static readonly List<Stream> sessions = new List<Stream>(); // conexões permanentes de outros aparelhos
        static readonly HashSet<string> warned = new HashSet<string>();
        static string code;
        static int wrong, lockedAt;
        static bool locked;

        public static void EnsureKey()
        {
            if (Settings.PairKey.Length >= 32) return;
            Settings.PairKey = NewKey();
            // Sem conseguir ler o arquivo, a chave vale só até fechar o app: gravar agora apagaria o que está nele.
            if (!Settings.LoadFailed) Settings.Save();
        }

        static string NewKey()
        {
            return BitConverter.ToString(RandomBytes(16)).Replace("-", "").ToLowerInvariant();
        }

        static byte[] RandomBytes(int count)
        {
            var b = new byte[count];
            using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(b);
            return b;
        }

        static string NewCode()
        {
            return (BitConverter.ToUInt32(RandomBytes(4), 0) % 1000000).ToString("000000");
        }

        // Código da janela; muda depois de usado e depois de tentativas erradas.
        public static string Code
        {
            get { lock (sync) return code ?? (code = NewCode()); }
        }

        public static string PrettyCode
        {
            get { string c = Code; return c.Substring(0, 3) + " " + c.Substring(3); }
        }

        // Endereço para o QR Code. A parte depois de # não é enviada na rede ao abrir a página.
        public static string Link(string url)
        {
            return url == null ? null : url + "/#k=" + Settings.PairKey;
        }

        // O próprio PC. Um repassador (proxy) neste PC não conta: por trás dele há outro aparelho.
        public static bool IsThisPc(IPAddress remote, IPAddress local, Dictionary<string, string> headers)
        {
            if (headers.ContainsKey("X-Forwarded-For") || headers.ContainsKey("Forwarded")) return false;
            return IPAddress.IsLoopback(remote.IsIPv4MappedToIPv6 ? remote.MapToIPv4() : remote) || Net.Show(remote) == Net.Show(local);
        }

        public static bool HasKey(Dictionary<string, string> headers)
        {
            string cookies;
            if (!headers.TryGetValue("Cookie", out cookies)) return false;
            foreach (var part in cookies.Split(';'))
            {
                string p = part.Trim();
                if (p.StartsWith(Cookie + "=", StringComparison.Ordinal) && Same(p.Substring(Cookie.Length + 1), Settings.PairKey)) return true;
            }
            return false;
        }

        // Tempo igual para qualquer erro: a demora da resposta não revela quantas letras acertou.
        static bool Same(string a, string b)
        {
            if (b.Length == 0 || a.Length != b.Length) return false;
            int diff = 0;
            for (int i = 0; i < a.Length; i++) diff |= a[i] ^ b[i];
            return diff == 0;
        }

        // 200 = pareado; 403 = chave ou código errado; 429 = erros demais, esperar 1 minuto.
        public static int Try(string secret, IPAddress remote)
        {
            secret = (secret ?? "").Replace(" ", "");
            bool ok = Same(secret, Settings.PairKey);
            lock (sync)
            {
                if (!ok && secret.Length != 6) return 403; // chave de um QR Code antigo
                if (!ok)
                {
                    if (locked && unchecked(Environment.TickCount - lockedAt) < LockMs) return 429;
                    locked = false;
                    ok = Same(secret, code ?? (code = NewCode()));
                    if (ok) { code = NewCode(); wrong = 0; }
                    else if (++wrong >= MaxWrong)
                    {
                        wrong = 0;
                        code = NewCode();
                        locked = true;
                        lockedAt = Environment.TickCount;
                        Journal.Add("aviso", L.J("Código errado várias vezes (", "Wrong code several times (") + Net.Describe(remote) + L.J("): novas tentativas só daqui a 1 minuto", "): new attempts allowed in 1 minute"));
                        return 429;
                    }
                }
                if (ok) warned.Remove(Net.Show(remote));
            }
            if (ok) Journal.Add("conexao", L.J("Aparelho pareado (", "Device paired (") + Net.Describe(remote) + ")");
            return ok ? 200 : 403;
        }

        public static string SetCookie()
        {
            return "Set-Cookie: " + Cookie + "=" + Settings.PairKey + "; Path=/; Max-Age=34560000; HttpOnly; SameSite=Strict\r\n";
        }

        public static void Refused(IPAddress remote)
        {
            string from = Net.Show(remote);
            lock (sync)
            {
                if (warned.Count >= 200 || !warned.Add(from)) return;
            }
            Journal.Add("aviso", L.J("Aparelho ainda não pareado tentou acessar (", "A device that is not paired tried to connect (") + Net.Describe(remote) + L.J("): leia o QR Code ou digite o código", "): scan the QR Code or enter the code"));
        }

        // false = a chave foi trocada enquanto a conexão abria.
        public static bool Enter(Stream stream, Dictionary<string, string> headers)
        {
            lock (sync)
            {
                if (!HasKey(headers)) return false;
                sessions.Add(stream);
                return true;
            }
        }

        public static void Leave(Stream stream)
        {
            lock (sync) sessions.Remove(stream);
        }

        // Troca a chave: todos os celulares precisam ler o QR Code (ou digitar o código) de novo.
        public static void DisconnectAll()
        {
            Stream[] open;
            lock (sync)
            {
                Settings.PairKey = NewKey();
                code = NewCode();
                warned.Clear();
                open = sessions.ToArray();
            }
            Settings.Save();
            foreach (var s in open) try { s.Close(); } catch { }
            Journal.Add("info", L.J("Todos os celulares foram desconectados; é preciso ler o novo QR Code", "All phones were disconnected; the new QR Code must be scanned"));
        }
    }

    // ---------------------------------------------------------------- Teclas de mídia

    static class MediaKeys
    {
        public const byte Next = 0xB0, Prev = 0xB1, PlayPause = 0xB3;
        const uint KEYEVENTF_EXTENDEDKEY = 0x1, KEYEVENTF_KEYUP = 0x2;

        [DllImport("user32.dll")]
        static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, UIntPtr dwExtraInfo);

        public static void Press(byte vk)
        {
            keybd_event(vk, 0, KEYEVENTF_EXTENDEDKEY, UIntPtr.Zero);
            keybd_event(vk, 0, KEYEVENTF_EXTENDEDKEY | KEYEVENTF_KEYUP, UIntPtr.Zero);
        }
    }

    // ---------------------------------------------------------------- Mouse e teclado

    // Protocolo (texto, um comando por mensagem WebSocket):
    //   m dx dy      move o cursor (relativo)
    //   a x y        move o cursor para a posição da tela (toque direto no espelhamento)
    //   c l|r|m      clique;   d l|r|m / u l|r|m   aperta / solta botão
    //   s v h        rolagem vertical / horizontal (120 = um "dente" da roda)
    //   e n texto    apaga n caracteres e digita o texto (teclado ao vivo)
    //   k combo      tecla especial ou atalho, ex.: enter, esc, ctrl+a
    //   p            keep-alive
    static class RemoteInput
    {
        // Executa um comando; devolve uma resposta para o celular (ou null):
        //   "P" = resposta ao ping "p" (o celular usa para detectar conexão travada)
        //   "w texto" = aviso, ex.: janela de administrador bloqueando o controle
        // session identifica a conexão (dona dos botões que apertar).
        public static string Execute(string message, object session)
        {
            if (message == "p") return "P";
            string warning = ForegroundGuard.Check();
            try
            {
                int sp = message.IndexOf(' ');
                string cmd = sp < 0 ? message : message.Substring(0, sp);
                string arg = sp < 0 ? "" : message.Substring(sp + 1);
                string[] p;

                switch (cmd)
                {
                    case "m":
                        p = arg.Split(' ');
                        Input.Move(Clamp(Int(p[0]), 500), Clamp(Int(p[1]), 500));
                        break;
                    case "a":
                        p = arg.Split(' ');
                        Input.MoveTo(Int(p[0]), Int(p[1]));
                        break;
                    case "c": Input.Click(arg); break;
                    case "d": lock (held) { held[arg] = session; Input.Button(arg, true); } break;
                    // Só solta o que está apertado: se a queda da conexão já soltou, um "soltar" a mais
                    // do botão direito abriria um menu no PC.
                    case "u": lock (held) { if (held.Remove(arg)) Input.Button(arg, false); } break;
                    case "s":
                        p = arg.Split(' ');
                        Input.Scroll(Clamp(Int(p[0]), 2400), p.Length > 1 ? Clamp(Int(p[1]), 2400) : 0);
                        break;
                    case "e":
                        int sp2 = arg.IndexOf(' ');
                        int deletes = Int(sp2 < 0 ? arg : arg.Substring(0, sp2));
                        Input.Repeat("backspace", Math.Min(Math.Max(deletes, 0), 500));
                        if (sp2 >= 0) Input.Type(arg.Substring(sp2 + 1));
                        break;
                    case "k": Input.Combo(arg); break;
                }
            }
            catch (Exception ex)
            {
                Journal.Add("erro", L.J("Comando inválido '", "Invalid command '") + message + "': " + ex.Message);
            }
            return warning;
        }

        // Botões apertados pelo celular; soltos se a conexão cair no meio de um arrasto
        // (iPhone bloqueado, Wi-Fi caiu), para o botão não ficar "preso" no PC.
        // Cada botão guarda a conexão que o apertou: uma conexão morta pode levar até 60 s para
        // terminar e não pode soltar o arraste que a conexão nova já começou.
        static readonly Dictionary<string, object> held = new Dictionary<string, object>();
        static readonly Dictionary<object, string> sessions = new Dictionary<object, string>();

        // O mesmo celular reconectou: solta já o que a conexão anterior dele deixou apertado.
        public static void Open(object session, string address)
        {
            lock (held)
            {
                foreach (var old in new List<object>(sessions.Keys))
                    if (sessions[old] == address) Release(old);
                sessions[session] = address;
            }
        }

        public static void Close(object session)
        {
            lock (held)
            {
                Release(session);
                sessions.Remove(session);
            }
        }

        static void Release(object session)
        {
            foreach (var b in new List<string>(held.Keys))
                if (held[b] == session) { held.Remove(b); Input.Button(b, false); }
        }

        static int Int(string s)
        {
            return int.Parse(s, System.Globalization.CultureInfo.InvariantCulture);
        }

        static int Clamp(int v, int limit)
        {
            return Math.Max(-limit, Math.Min(limit, v));
        }
    }

    // O Windows bloqueia (em silêncio) mouse e teclado simulados em janelas abertas como
    // administrador, se este app não for administrador. Detecta isso para avisar o celular
    // em vez de o controle simplesmente "parar de funcionar" sem explicação.
    static class ForegroundGuard
    {
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
        [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
        [DllImport("advapi32.dll")] static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);
        [DllImport("advapi32.dll")] static extern bool GetTokenInformation(IntPtr token, int cls, out int info, int size, out int ret);

        static readonly object sync = new object();
        static readonly bool selfElevated = IsElevated((uint)Process.GetCurrentProcess().Id) == true;
        static IntPtr lastWindow;
        static int lastCheck = unchecked(Environment.TickCount - 1000);

        // true = administrador, false = normal, null = não foi possível verificar (processo protegido)
        static bool? IsElevated(uint pid)
        {
            IntPtr process = OpenProcess(0x1000 /*QUERY_LIMITED_INFORMATION*/, false, pid);
            if (process == IntPtr.Zero) return null;
            try
            {
                IntPtr token;
                if (!OpenProcessToken(process, 0x0008 /*TOKEN_QUERY*/, out token)) return null;
                try
                {
                    int elevated, size;
                    if (!GetTokenInformation(token, 20 /*TokenElevation*/, out elevated, 4, out size)) return null;
                    return elevated != 0;
                }
                finally { CloseHandle(token); }
            }
            finally { CloseHandle(process); }
        }

        // Verifica no máximo 2x por segundo e só avisa quando a janela em foco muda.
        public static string Check()
        {
            if (selfElevated) return null;
            lock (sync)
            {
                if (unchecked(Environment.TickCount - lastCheck) < 500) return null;
                lastCheck = Environment.TickCount;
                IntPtr window = GetForegroundWindow();
                if (window == IntPtr.Zero || window == lastWindow) return null;
                lastWindow = window;

                uint pid;
                GetWindowThreadProcessId(window, out pid);
                if (IsElevated(pid) == false) return null;

                string name = "?";
                try { name = Process.GetProcessById((int)pid).ProcessName; } catch { }
                string text = L.J("A janela em foco no PC (", "The active window on the PC (") + name + L.J(") é de administrador ou protegida: ", ") is protected or runs as administrator: ") +
                              L.J("o Windows bloqueia mouse e teclado remotos nela. Clique em outra janela no PC.", "Windows blocks remote mouse and keyboard in it. Click another window on the PC.");
                Journal.Add("aviso", text);
                return "w " + text;
            }
        }
    }

    static class Input
    {
        const uint INPUT_MOUSE = 0, INPUT_KEYBOARD = 1;
        const uint MOVE = 0x1, LEFTDOWN = 0x2, LEFTUP = 0x4, RIGHTDOWN = 0x8, RIGHTUP = 0x10,
                   MIDDLEDOWN = 0x20, MIDDLEUP = 0x40, WHEEL = 0x800, HWHEEL = 0x1000;
        const uint KEY_EXTENDED = 0x1, KEY_UP = 0x2, KEY_UNICODE = 0x4;

        [StructLayout(LayoutKind.Sequential)]
        struct INPUT { public uint type; public InputUnion u; }

        [StructLayout(LayoutKind.Explicit)]
        struct InputUnion
        {
            [FieldOffset(0)] public MOUSEINPUT mi;
            [FieldOffset(0)] public KEYBDINPUT ki;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct MOUSEINPUT { public int dx, dy, mouseData; public uint dwFlags, time; public IntPtr dwExtraInfo; }

        [StructLayout(LayoutKind.Sequential)]
        struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public IntPtr dwExtraInfo; }

        [DllImport("user32.dll", SetLastError = true)]
        static extern uint SendInput(uint count, INPUT[] inputs, int size);

        static void Send(params INPUT[] inputs)
        {
            if (inputs.Length > 0) SendInput((uint)inputs.Length, inputs, Marshal.SizeOf(typeof(INPUT)));
        }

        static INPUT Mouse(uint flags, int dx = 0, int dy = 0, int data = 0)
        {
            var i = new INPUT { type = INPUT_MOUSE };
            i.u.mi = new MOUSEINPUT { dx = dx, dy = dy, mouseData = data, dwFlags = flags };
            return i;
        }

        static INPUT Key(ushort vk, ushort scan, uint flags)
        {
            var i = new INPUT { type = INPUT_KEYBOARD };
            i.u.ki = new KEYBDINPUT { wVk = vk, wScan = scan, dwFlags = flags };
            return i;
        }

        public static void Move(int dx, int dy)
        {
            Send(Mouse(MOVE, dx, dy));
        }

        // Posição absoluta na área de trabalho virtual (todas as telas), em pixels.
        public static void MoveTo(int x, int y)
        {
            const uint ABSOLUTE = 0x8000, VIRTUALDESK = 0x4000;
            var vs = SystemInformation.VirtualScreen;
            x = Math.Max(vs.Left, Math.Min(vs.Right - 1, x));
            y = Math.Max(vs.Top, Math.Min(vs.Bottom - 1, y));
            int nx = (int)Math.Round((x - vs.Left) * 65535.0 / Math.Max(1, vs.Width - 1));
            int ny = (int)Math.Round((y - vs.Top) * 65535.0 / Math.Max(1, vs.Height - 1));
            Send(Mouse(MOVE | ABSOLUTE | VIRTUALDESK, nx, ny));
        }

        static uint ButtonFlag(string button, bool down)
        {
            // Mouse para canhotos (botões trocados no Windows): a troca vale também para cliques
            // simulados, e o toque no celular abria o menu do botão direito.
            if (button != "m" && SystemInformation.MouseButtonsSwapped) button = button == "r" ? "l" : "r";
            if (button == "r") return down ? RIGHTDOWN : RIGHTUP;
            if (button == "m") return down ? MIDDLEDOWN : MIDDLEUP;
            return down ? LEFTDOWN : LEFTUP;
        }

        public static void Button(string button, bool down)
        {
            Send(Mouse(ButtonFlag(button, down)));
        }

        public static void Click(string button)
        {
            Send(Mouse(ButtonFlag(button, true)), Mouse(ButtonFlag(button, false)));
        }

        public static void Scroll(int vertical, int horizontal)
        {
            if (vertical != 0) Send(Mouse(WHEEL, 0, 0, vertical));
            if (horizontal != 0) Send(Mouse(HWHEEL, 0, 0, horizontal));
        }

        // Digita qualquer caractere (acentos, ç, emoji) independente do layout do teclado do PC.
        public static void Type(string text)
        {
            var list = new List<INPUT>();
            foreach (char ch in text)
            {
                if (ch == '\n' || ch == '\r')
                {
                    list.Add(Key(0x0D, 0, 0));
                    list.Add(Key(0x0D, 0, KEY_UP));
                    continue;
                }
                list.Add(Key(0, ch, KEY_UNICODE));
                list.Add(Key(0, ch, KEY_UNICODE | KEY_UP));
            }
            Send(list.ToArray());
        }

        static readonly Dictionary<string, ushort> KeyNames = new Dictionary<string, ushort>(StringComparer.OrdinalIgnoreCase)
        {
            { "backspace", 0x08 }, { "tab", 0x09 }, { "enter", 0x0D }, { "esc", 0x1B }, { "space", 0x20 },
            { "pageup", 0x21 }, { "pagedown", 0x22 }, { "end", 0x23 }, { "home", 0x24 },
            { "left", 0x25 }, { "up", 0x26 }, { "right", 0x27 }, { "down", 0x28 },
            { "insert", 0x2D }, { "delete", 0x2E }, { "win", 0x5B },
            { "ctrl", 0x11 }, { "shift", 0x10 }, { "alt", 0x12 }
        };

        static readonly HashSet<ushort> Extended = new HashSet<ushort>
        {
            0x21, 0x22, 0x23, 0x24, 0x25, 0x26, 0x27, 0x28, 0x2D, 0x2E, 0x5B
        };

        static ushort VirtualKey(string name)
        {
            ushort vk;
            if (KeyNames.TryGetValue(name, out vk)) return vk;
            if (name.Length == 1 && char.IsLetterOrDigit(name[0])) return (ushort)char.ToUpperInvariant(name[0]);
            int f;
            if (name.Length > 1 && (name[0] == 'f' || name[0] == 'F') && int.TryParse(name.Substring(1), out f) && f >= 1 && f <= 12)
                return (ushort)(0x6F + f);
            throw new ArgumentException(L.J("tecla desconhecida: ", "unknown key: ") + name);
        }

        static INPUT VkEvent(ushort vk, bool up)
        {
            uint flags = (Extended.Contains(vk) ? KEY_EXTENDED : 0) | (up ? KEY_UP : 0);
            return Key(vk, 0, flags);
        }

        // "ctrl+shift+t" -> aperta ctrl, shift, t e solta na ordem inversa.
        public static void Combo(string combo)
        {
            var vks = new List<ushort>();
            foreach (var part in combo.Split('+')) vks.Add(VirtualKey(part.Trim()));
            var list = new List<INPUT>();
            foreach (var vk in vks) list.Add(VkEvent(vk, false));
            for (int i = vks.Count - 1; i >= 0; i--) list.Add(VkEvent(vks[i], true));
            Send(list.ToArray());
        }

        public static void Repeat(string key, int times)
        {
            if (times <= 0) return;
            ushort vk = VirtualKey(key);
            var list = new List<INPUT>();
            for (int i = 0; i < times; i++) { list.Add(VkEvent(vk, false)); list.Add(VkEvent(vk, true)); }
            Send(list.ToArray());
        }
    }

    // ---------------------------------------------------------------- Espelhamento de tela

    static class ScreenCapture
    {
        [StructLayout(LayoutKind.Sequential)]
        struct POINT { public int X, Y; }

        [StructLayout(LayoutKind.Sequential)]
        struct CURSORINFO { public int cbSize, flags; public IntPtr hCursor; public POINT pt; }

        [StructLayout(LayoutKind.Sequential)]
        struct ICONINFO { public bool fIcon; public int xHotspot, yHotspot; public IntPtr hbmMask, hbmColor; }

        [DllImport("user32.dll")] static extern bool GetCursorInfo(ref CURSORINFO info);
        [DllImport("user32.dll")] static extern bool GetIconInfo(IntPtr icon, out ICONINFO info);
        [DllImport("user32.dll")] static extern bool DrawIconEx(IntPtr hdc, int x, int y, IntPtr icon, int w, int h, int step, IntPtr brush, int flags);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr obj);

        static readonly ImageCodecInfo JpegCodec = FindJpeg();
        static readonly object sync = new object();

        static ImageCodecInfo FindJpeg()
        {
            foreach (var c in ImageCodecInfo.GetImageEncoders())
                if (c.FormatID == ImageFormat.Jpeg.Guid) return c;
            throw new InvalidOperationException(L.J("JPEG indisponível", "JPEG unavailable"));
        }

        // Quadro capturado, ainda sem comprimir (a compressão roda em outra thread).
        public sealed class Shot : IDisposable
        {
            public Bitmap Image;
            public int[] Header; // região x, y, largura, altura | cursor x, y | imagem largura, altura
            public void Dispose() { if (Image != null) Image.Dispose(); Image = null; }
        }

        // Comprime o quadro em JPEG, precedido do cabeçalho (8 inteiros de 32 bits, little-endian).
        public static byte[] Encode(Shot shot, int quality)
        {
            quality = Math.Max(20, Math.Min(90, quality));
            using (var ms = new MemoryStream())
            {
                var w = new BinaryWriter(ms);
                foreach (int v in shot.Header) w.Write(v);
                var ep = new EncoderParameters(1);
                ep.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, (long)quality);
                shot.Image.Save(ms, JpegCodec, ep);
                return ms.ToArray();
            }
        }

        public static byte[] Frame(int maxWidth, int quality, int zoom, Point? center)
        {
            using (var shot = Capture(maxWidth, zoom, center)) return Encode(shot, quality);
        }

        // Captura a tela (região do zoom, redimensionada para maxWidth, com o cursor desenhado).
        public static Shot Capture(int maxWidth, int zoom, Point? center)
        {
            maxWidth = Math.Max(320, Math.Min(2560, maxWidth));
            zoom = Math.Max(1, Math.Min(4, zoom));

            var ci = new CURSORINFO { cbSize = Marshal.SizeOf(typeof(CURSORINFO)) };
            bool hasCursor = GetCursorInfo(ref ci);
            var cursor = new Point(ci.pt.X, ci.pt.Y);
            var focus = center ?? cursor;
            var screen = Screen.FromPoint(focus).Bounds;

            // Com zoom, captura só a região ao redor do cursor (fica nítido e mais leve).
            int rw = screen.Width / zoom, rh = screen.Height / zoom;
            int rx = Math.Max(screen.Left, Math.Min(screen.Right - rw, focus.X - rw / 2));
            int ry = Math.Max(screen.Top, Math.Min(screen.Bottom - rh, focus.Y - rh / 2));
            int ow = Math.Min(maxWidth, rw), oh = (int)Math.Round(rh * (double)ow / rw);

            lock (sync)
            {
                var shot = new Bitmap(rw, rh, PixelFormat.Format24bppRgb);
                Bitmap output = shot;
                try
                {
                    using (var g = Graphics.FromImage(shot))
                        g.CopyFromScreen(rx, ry, 0, 0, new Size(rw, rh), CopyPixelOperation.SourceCopy);

                    if (ow != rw)
                    {
                        output = new Bitmap(ow, oh, PixelFormat.Format24bppRgb);
                        using (var g = Graphics.FromImage(output))
                        {
                            g.InterpolationMode = InterpolationMode.Bilinear;
                            g.PixelOffsetMode = PixelOffsetMode.Half;
                            g.DrawImage(shot, new Rectangle(0, 0, ow, oh));
                        }
                        shot.Dispose();
                    }

                    // Cursor desenhado depois de redimensionar, no tamanho real (continua visível).
                    if (hasCursor && (ci.flags & 1) != 0) DrawCursor(output, ci, rx, ry, ow / (double)rw);

                    return new Shot { Image = output, Header = new[] { rx, ry, rw, rh, cursor.X, cursor.Y, ow, oh } };
                }
                catch
                {
                    output.Dispose();
                    if (output != shot) shot.Dispose();
                    throw;
                }
            }
        }

        static void DrawCursor(Bitmap target, CURSORINFO ci, int rx, int ry, double scale)
        {
            ICONINFO ii;
            if (!GetIconInfo(ci.hCursor, out ii)) return;
            try
            {
                int x = (int)Math.Round((ci.pt.X - rx) * scale) - ii.xHotspot;
                int y = (int)Math.Round((ci.pt.Y - ry) * scale) - ii.yHotspot;
                using (var g = Graphics.FromImage(target))
                {
                    var hdc = g.GetHdc();
                    try { DrawIconEx(hdc, x, y, ci.hCursor, 0, 0, 0, IntPtr.Zero, 3 /*DI_NORMAL*/); }
                    finally { g.ReleaseHdc(hdc); }
                }
            }
            finally
            {
                if (ii.hbmMask != IntPtr.Zero) DeleteObject(ii.hbmMask);
                if (ii.hbmColor != IntPtr.Zero) DeleteObject(ii.hbmColor);
            }
        }
    }

    // ---------------------------------------------------------------- YouTube Music (ponte com a extensão)

    // A extensão do Chrome (pasta "extensao-ytmusic") fica ligada a este app pelo canal /ext.
    // O celular pede (buscar, início, biblioteca, tocar) -> este app repassa à extensão ->
    // a extensão faz o pedido dentro da página do YouTube Music já aberta e logada no PC
    // (o login nunca sai do navegador) -> a resposta volta pelo mesmo caminho, sem mudanças.
    //   pedido:   {"id":N,"cmd":"search","args":{...}}
    //   resposta: {"id":N,"ok":true,"data":{...}}  ou  {"id":N,"ok":false,"error":"..."}
    static class YtmBridge
    {
        sealed class Pending { public readonly ManualResetEventSlim Done = new ManualResetEventSlim(false); public string Json; public Action<int, byte[]> Via; }

        static readonly object sync = new object();
        static readonly Dictionary<int, Pending> pending = new Dictionary<int, Pending>();
        // Extensões ligadas (ex.: dois perfis do Chrome): vale a última; se ela sair, volta a anterior.
        static readonly List<Action<int, byte[]>> writers = new List<Action<int, byte[]>>();
        // Começa em um número qualquer: depois de reiniciar o app, uma resposta atrasada a um pedido
        // antigo não pode ter o mesmo id de um pedido novo.
        static int nextId = new Random().Next(1, 1000000000);
        static readonly object acting = new object();

        // Senha compartilhada com a extensão (gravada em extensao-ytmusic\config.js).
        static string Token()
        {
            try
            {
                string file = Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), "extensao-ytmusic", "config.js");
                var m = System.Text.RegularExpressions.Regex.Match(File.ReadAllText(file), "PR_TOKEN\\s*=\\s*'([A-Za-z0-9]{24,})'");
                return m.Success ? m.Groups[1].Value : null;
            }
            catch { return null; }
        }

        // Cada PC tem a sua senha: se a pasta da extensão está ao lado do .exe e ainda não há senha, cria uma.
        // Em "Program Files" o app não pode gravar: lá quem cria é o instalador (Setup.cs, mesmo formato).
        public static void EnsureToken()
        {
            try
            {
                if (CreateToken(Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), "extensao-ytmusic")))
                    Journal.Add("info", L.J("Senha da extensão do YouTube Music criada para este PC", "YouTube Music extension password created for this PC"));
            }
            catch (Exception)
            {
                Journal.Add("aviso", L.J("Não foi possível preparar a extensão do YouTube Music (arquivo config.js). Instale o NexoPC de novo para corrigir.", "Could not prepare the YouTube Music extension (config.js file). Reinstall NexoPC to fix it."));
            }
        }

        // Nunca troca uma senha que já funciona. Se o arquivo existe mas não pôde ser lido, dá erro e não mexe nele.
        static bool CreateToken(string folder)
        {
            string file = Path.Combine(folder, "config.js");
            if (!File.Exists(Path.Combine(folder, "manifest.json"))) return false;
            if (File.Exists(file) && System.Text.RegularExpressions.Regex.IsMatch(File.ReadAllText(file), "PR_TOKEN\\s*=\\s*'[A-Za-z0-9]{24,}'")) return false;
            var random = new byte[32];
            using (var rng = new RNGCryptoServiceProvider()) rng.GetBytes(random);
            File.WriteAllText(file, "// Gerado pelo NexoPC. A senha liga esta extensão ao app deste PC (não compartilhe).\n" +
                "var PR_PORT = " + Program.Port + ";\nvar PR_TOKEN = '" + BitConverter.ToString(random).Replace("-", "").ToLowerInvariant() + "';\n");
            return true;
        }

        // Só a extensão, rodando NESTE PC, com a senha certa.
        public static bool Authorized(IPAddress remote, Dictionary<string, string> headers, string query)
        {
            if (remote.IsIPv4MappedToIPv6) remote = remote.MapToIPv4();
            if (!IPAddress.IsLoopback(remote)) return false;
            string origin;
            if (!headers.TryGetValue("Origin", out origin) || !origin.StartsWith("chrome-extension://", StringComparison.OrdinalIgnoreCase))
                return false;
            string token = Token(), given = "";
            foreach (var pair in query.Split('&'))
                if (pair.StartsWith("token=")) given = Uri.UnescapeDataString(pair.Substring(6));
            return token != null && given == token;
        }

        // IDs do YouTube só têm letras, números, "_" e "-": nada mais entra nos pedidos.
        public static bool ValidId(string id)
        {
            if (string.IsNullOrEmpty(id) || id.Length > 200) return false;
            foreach (char c in id)
                if (!(char.IsLetterOrDigit(c) && c < 128) && c != '_' && c != '-') return false;
            return true;
        }

        public static void Attach(Action<int, byte[]> write)
        {
            lock (sync) writers.Add(write);
        }

        public static void Detach(Action<int, byte[]> write)
        {
            lock (sync)
            {
                writers.Remove(write);
                foreach (var id in new List<int>(pending.Keys))
                {
                    var p = pending[id];
                    if (p.Via != write) continue;
                    pending.Remove(id);
                    p.Json = Error("EXT_OFF");
                    p.Done.Set();
                }
            }
        }

        static string Error(string code)
        {
            return "{\"ok\":false,\"error\":\"" + code + "\"}";
        }

        // Mensagem da extensão: entrega a resposta a quem está esperando por ela.
        public static void OnMessage(string json)
        {
            var m = System.Text.RegularExpressions.Regex.Match(json, "^\\{\"id\":(\\d+)");
            if (!m.Success) return; // "hello" / "keepalive"
            int id = int.Parse(m.Groups[1].Value);
            lock (sync)
            {
                Pending p;
                if (!pending.TryGetValue(id, out p)) return;
                pending.Remove(id);
                p.Json = json;
                p.Done.Set();
            }
        }

        // Comandos que mudam algo (tocar, fila, curtir): um de cada vez, na ordem. Dois toques seguidos
        // chegavam juntos à página e o primeiro podia recarregá-la por cima do segundo.
        public static string Act(string cmd, string argsJson, int timeoutMs)
        {
            if (!Monitor.TryEnter(acting, 8000)) return Error("TIMEOUT");
            try { return Call(cmd, argsJson, timeoutMs); }
            finally { Monitor.Exit(acting); }
        }

        // Faz um pedido à extensão e espera a resposta (devolve o JSON pronto para o celular).
        public static string Call(string cmd, string argsJson, int timeoutMs)
        {
            Action<int, byte[]> write;
            var p = new Pending();
            int id;
            lock (sync)
            {
                if (writers.Count == 0) return Error("EXT_OFF");
                write = p.Via = writers[writers.Count - 1];
                id = ++nextId;
                pending[id] = p;
            }
            try
            {
                write(0x1, Encoding.UTF8.GetBytes("{\"id\":" + id + ",\"cmd\":\"" + cmd + "\",\"args\":" + argsJson + "}"));
            }
            catch
            {
                lock (sync) pending.Remove(id);
                return Error("EXT_OFF");
            }
            if (!p.Done.Wait(timeoutMs))
            {
                lock (sync) pending.Remove(id);
                return Error("TIMEOUT");
            }
            return p.Json;
        }

        // Abre o YouTube Music no PC: o atalho do app instalado (Chrome), se existir; senão o
        // site no navegador padrão. Abre pelo Explorer para o Chrome NÃO herdar o modo
        // administrador deste app.
        public static string Launch()
        {
            // Já aberto e respondendo: abrir de novo criaria outra aba, e os pedidos poderiam ir para a errada.
            if (Call("ping", "{}", 4000).Contains("\"ok\":true")) return "aberto";
            try
            {
                var folders = new[]
                {
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Microsoft\Windows\Start Menu\Programs"),
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), @"Microsoft\Windows\Start Menu\Programs"),
                    Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)
                };
                foreach (var folder in folders)
                {
                    if (!Directory.Exists(folder)) continue;
                    foreach (var lnk in Directory.GetFiles(folder, "YouTube Music*.lnk", SearchOption.AllDirectories))
                    {
                        Process.Start("explorer.exe", "\"" + lnk + "\"");
                        Journal.Add("info", L.J("YouTube Music aberto no PC (app instalado do Chrome)", "YouTube Music opened on the PC (installed Chrome app)"));
                        return "app";
                    }
                }
            }
            catch { }
            Process.Start("explorer.exe", "\"https://music.youtube.com\"");
            Journal.Add("info", L.J("YouTube Music aberto no PC (navegador)", "YouTube Music opened on the PC (browser)"));
            return "navegador";
        }
    }

    // ---------------------------------------------------------------- Tocando agora

    // Lê o que está tocando pelo controle de mídia do Windows (o mesmo da janelinha de
    // volume do Windows 10): título, artista, capa, posição e o app que está tocando
    // (Spotify, Chrome, Edge...). Só é consultado quando o celular pede (aba Player
    // aberta), com cache curto; a capa e o ícone do app só são relidos quando mudam.
    // Capa em alta resolução para qualquer app (Tidal, Spotify, YouTube...): o Windows só entrega
    // uma miniatura (150 px no Tidal), que fica borrada no celular. Procura a mesma música no
    // catálogo público da Apple (iTunes Search, sem conta) e devolve o endereço da capa em 1200 px.
    // Só aceita resultado com o mesmo título e artista: sem certeza, fica a capa do Windows.
    static class HiResArt
    {
        sealed class Entry { public string Url; public DateTime Until; }
        static readonly object sync = new object();
        static readonly Dictionary<string, Entry> cache = new Dictionary<string, Entry>();

        public static string Json()
        {
            string title, artist;
            double duration;
            if (!NowPlaying.Current(out title, out artist, out duration))
                return "{\"url\":null}";
            // Logo na troca de música a duração ainda não é conhecida e a busca é menos certeira: o resultado
            // dela fica separado, para a tentativa seguinte (já com a duração) procurar de novo.
            string key = (artist ?? "") + "\n" + title + (duration > 0 ? "" : "\n?"), url = null;
            Entry entry;
            bool known;
            lock (sync) known = cache.TryGetValue(key, out entry) && entry.Until > DateTime.UtcNow;
            if (known) url = entry.Url;
            else
            {
                // Fora do lock: a busca de uma música não segura a da próxima. Falha de rede não é
                // guardada; "não encontrada" vale por 10 minutos.
                try
                {
                    url = Search(title, artist, duration);
                    lock (sync)
                    {
                        if (cache.Count > 200) cache.Clear();
                        cache[key] = new Entry { Url = url, Until = url == null ? DateTime.UtcNow.AddMinutes(10) : DateTime.MaxValue };
                    }
                }
                catch { url = null; }
            }
            return "{\"title\":\"" + WebServer.JsonEscape(title) + "\",\"artist\":\"" + WebServer.JsonEscape(artist ?? "") + "\",\"url\":" +
                   (url == null ? "null" : "\"" + WebServer.JsonEscape(url) + "\"") + "}";
        }

        static string Search(string title, string artist, double duration)
        {
            // Site sem informações de mídia: o navegador põe o endereço no lugar do artista.
            if (System.Text.RegularExpressions.Regex.IsMatch(artist ?? "", @"^(\S+\.)+(com|br|net|org|tv)$")) artist = "";
            // Vídeos do YouTube costumam se chamar "Artista - Música".
            int dash = title.IndexOf(" - ");
            string left = dash > 0 ? title.Substring(0, dash) : "", right = dash > 0 ? title.Substring(dash + 3) : "";
            if (Names(artist).Count == 0 && Names(left).Count == 0) return null; // sem artista não há certeza
            string cleanTitle = Clean(title), firstArtist = FirstArtist(artist);
            if (dash > 0 && Version(" - " + right).Length == 0 && Norm(Clean(right)).Length > 0 &&
                (Names(artist).Count == 0 || SameArtist(left, artist)))
            {
                cleanTitle = Clean(right);
                firstArtist = FirstArtist(left);
            }
            if (Norm(cleanTitle).Length == 0) return null;
            ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072; // TLS 1.2
            string term = (firstArtist + " " + cleanTitle).Trim();
            var req = (HttpWebRequest)WebRequest.Create("https://itunes.apple.com/search?media=music&entity=song&limit=25&country=BR&term=" +
                                                        Uri.EscapeDataString(term));
            req.Timeout = 6000;
            req.ReadWriteTimeout = 6000;
            req.UserAgent = "NexoPC/1.0";
            string body;
            using (var resp = req.GetResponse())
            using (var reader = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                body = reader.ReadToEnd();
            return Pick(body, title, artist, duration);
        }

        // Escolhe o resultado que é mesmo a música pedida (null se nenhum).
        internal static string Pick(string body, string title, string artist, double duration)
        {
            var json = new System.Web.Script.Serialization.JavaScriptSerializer().DeserializeObject(body) as Dictionary<string, object>;
            object[] results = json != null && json.ContainsKey("results") ? json["results"] as object[] : null;
            if (results == null) return null;
            int dash = title.IndexOf(" - ");
            string left = dash > 0 ? title.Substring(0, dash) : "", right = dash > 0 ? title.Substring(dash + 3) : "";
            string best = null;
            double bestScore = 0;
            foreach (var o in results)
            {
                var r = o as Dictionary<string, object>;
                if (r == null || !r.ContainsKey("artworkUrl100")) continue;
                string art = r["artworkUrl100"] as string;
                string name = r.ContainsKey("trackName") ? r["trackName"] as string ?? "" : "";
                string by = r.ContainsKey("artistName") ? r["artistName"] as string ?? "" : "";
                if (string.IsNullOrEmpty(art) || Norm(Clean(name)).Length == 0) continue;
                double length = r.ContainsKey("trackTimeMillis") ? Convert.ToDouble(r["trackTimeMillis"]) / 1000 : 0;
                double gap = length > 0 && duration > 0 ? Math.Abs(length - duration) : -1;

                double score = 0;
                if (SameArtist(by, artist)) score = Compare(name, title, gap);
                if (score == 0 && dash > 0 && SameArtist(by, left)) score = Compare(name, right, gap);
                if (score == 0) continue;
                if (gap >= 0) score += gap <= 4 ? 2 : 1 / (1 + gap); // mesma música em vários álbuns: a de duração mais próxima
                if (score > bestScore) { bestScore = score; best = art; }
            }
            return best == null ? null : System.Text.RegularExpressions.Regex.Replace(best, @"/\d+x\d+bb\.", "/1200x1200bb.");
        }

        // 0 = outra música. Título só parecido (encurtado) precisa ter a mesma duração; outra
        // gravação (ao vivo, remix...) não serve, porque costuma ter outra capa.
        static double Compare(string found, string wanted, double gap)
        {
            if (Norm(found) == Norm(wanted)) return 10;
            if (Version(found) != Version(wanted)) return 0;
            string f = Norm(Clean(found)), w = Norm(Clean(wanted));
            if (f == w) return 6;
            string rest = f.Length > w.Length ? f.Substring(w.Length) : w.Substring(f.Length);
            if (System.Text.RegularExpressions.Regex.IsMatch(rest, @"^\d+$")) return 0; // "Música" x "Música 2"
            return Math.Min(f.Length, w.Length) >= 4 && gap >= 0 && gap <= 3 && (f.StartsWith(w, StringComparison.Ordinal) || w.StartsWith(f, StringComparison.Ordinal)) ? 3 : 0;
        }

        // "Música (Ao Vivo) [Remaster]" e "Música - Ao Vivo" -> "Música"
        static string Clean(string s)
        {
            s = (s ?? "").Normalize(NormalizationForm.FormKC);
            string c = System.Text.RegularExpressions.Regex.Replace(s, @"\s*[\(\[][^\)\]]*[\)\]]", " ");
            c = System.Text.RegularExpressions.Regex.Replace(c, @"\s(feat|ft|part)\.\s.*$|\s(feat|ft)\s.*$", "", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            int dash = c.IndexOf(" - ");
            if (dash > 0 && (Version(c).Length > 0 || c.IndexOf("remaster", dash, StringComparison.OrdinalIgnoreCase) > 0)) c = c.Substring(0, dash);
            return c.Trim().Length > 0 ? c.Trim() : s.Trim();
        }

        static readonly string[,] Versions =
        {
            { "remix", @"\b(remix|rmx|mix)\b" }, { "vivo", @"\b(ao vivo|en vivo|live)\b" }, { "acustico", @"\b(acustic[oa]|acoustic)\b" },
            { "karaoke", @"\bkaraoke\b" }, { "instrumental", @"\binstrumental\b" }, { "cover", @"\bcover\b" }, { "demo", @"\bdemo\b" },
            { "rapida", @"\b(sped up|speed up|nightcore)\b" }, { "lenta", @"\bslowed\b" }
        };

        // Que gravação é, pelo que está entre parênteses ou depois do " - ".
        static string Version(string s)
        {
            var extra = new StringBuilder();
            foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches((s ?? "").Normalize(NormalizationForm.FormKC), @"[\(\[][^\)\]]*[\)\]]|\s-\s.*$"))
                foreach (char c in m.Value.Normalize(NormalizationForm.FormD))
                    if (c < 0x300 || c > 0x36F) extra.Append(char.ToLowerInvariant(c));
            string text = extra.ToString(), found = "";
            for (int i = 0; i < Versions.GetLength(0); i++)
                if (System.Text.RegularExpressions.Regex.IsMatch(text, Versions[i, 1])) found += Versions[i, 0] + ",";
            var part = System.Text.RegularExpressions.Regex.Match(text, @"\b(?:part|parte|pt|vol)\.?\s*(\d+|i{1,3}|iv|v)\b");
            return part.Success ? found + "parte" + part.Groups[1].Value : found;
        }

        static readonly string[] ArtistSeparators = { ",", ";", "&", "/", " e ", " and ", " y ", " x ", " feat. ", " feat ", " ft. ", " ft ", " part. " };

        static List<string> Names(string artist)
        {
            artist = System.Text.RegularExpressions.Regex.Replace(artist ?? "", @"\s-\sTopic$|VEVO$", "", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            foreach (var sep in ArtistSeparators)
                artist = System.Text.RegularExpressions.Regex.Replace(artist, System.Text.RegularExpressions.Regex.Escape(sep), "\n", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            var list = new List<string>();
            foreach (var n in artist.Split('\n'))
                if (Norm(n).Length > 0) list.Add(Norm(n));
            return list;
        }

        // Algum artista em comum (nomes curtos precisam ser idênticos).
        static bool SameArtist(string a, string b)
        {
            var other = Names(b);
            foreach (var x in Names(a))
                foreach (var y in other)
                    if (x == y || (Math.Min(x.Length, y.Length) >= 4 && (x.Contains(y) || y.Contains(x)))) return true;
            return false;
        }

        // "Kleo Dibah e Rafael, Fulano feat. X" -> "Kleo Dibah"
        static string FirstArtist(string s)
        {
            s = s ?? "";
            foreach (var sep in new[] { ",", " & ", " e ", " feat", " ft.", " x ", " - " })
            {
                int i = s.IndexOf(sep, StringComparison.OrdinalIgnoreCase);
                if (i > 0) s = s.Substring(0, i);
            }
            return s.Trim();
        }

        // Só letras e números, minúsculas e sem acento (compara "Alô" com "Alo").
        static string Norm(string s)
        {
            var sb = new StringBuilder();
            foreach (char c in (s ?? "").Normalize(NormalizationForm.FormKD))
                if (char.IsLetterOrDigit(c)) sb.Append(char.ToLowerInvariant(c));
            return sb.ToString();
        }
    }

    static class NowPlaying
    {
        sealed class Snapshot
        {
            public string Title, Artist, Album, AppId, AppName, Status, Key;
            public double Position, Duration;
        }

        static readonly object sync = new object();
        static object manager; // GlobalSystemMediaTransportControlsSessionManager (object: Windows sem o recurso não quebra)
        static bool unavailable;
        static Snapshot last;
        // Relógio que só anda para a frente: se o Windows acertar a hora para trás, comparar com a hora
        // do PC congelava o "Tocando agora" até ela alcançar a antiga (horas, com dual boot).
        static readonly Stopwatch clock = Stopwatch.StartNew();
        static long lastRead = -10000;               // ms no relógio acima (idem artNext e timeKeyAt)
        static string artKey, artType, artId, artAlbum, iconAppId, lastError;
        static byte[] artBytes, artBefore, iconBytes;
        static readonly double[] ArtWait = { 1.5, 3, 6, 15, 30 }; // segundos até a próxima leitura da capa
        static int artReads;
        static long artNext;
        static string timeKey;                       // música da última leitura
        static long timeKeyAt;                       // quando ela apareceu
        static DateTimeOffset timeStamp, staleStamp; // carimbo do tempo: último lido / o da música anterior

        // JSON para o /api/status ("null" se nada estiver tocando ou o Windows não suportar).
        public static string Json()
        {
            try
            {
                lock (sync)
                {
                    var s = Read();
                    if (s == null) return "null";
                    Func<string, string> q = v => "\"" + WebServer.JsonEscape(v ?? "") + "\"";
                    var inv = System.Globalization.CultureInfo.InvariantCulture;
                    // "art"/"icon" mudam quando a música/app muda: o celular só baixa a imagem de novo nessa hora.
                    return "{\"title\":" + q(s.Title) + ",\"artist\":" + q(s.Artist) + ",\"album\":" + q(s.Album) +
                           ",\"app\":" + q(s.AppName) + ",\"status\":" + q(s.Status) +
                           ",\"position\":" + s.Position.ToString("0.0", inv) + ",\"duration\":" + s.Duration.ToString("0.0", inv) +
                           ",\"art\":" + (artBytes != null && artKey == s.Key ? q(artId) : "null") +
                           ",\"icon\":" + (iconBytes != null && iconAppId == s.AppId ? q(s.AppId.GetHashCode().ToString("x")) : "null") + "}";
                }
            }
            catch { return "null"; }
        }

        // Pula para um ponto da música (arrastar a barra de progresso no celular).
        static object lastSession; // GlobalSystemMediaTransportControlsSession da última leitura
        public static bool Seek(double seconds)
        {
            lock (sync)
            {
                try
                {
                    Read();
                    var session = lastSession as Windows.Media.Control.GlobalSystemMediaTransportControlsSession;
                    if (session == null || seconds < 0) return false;
                    var start = session.GetTimelineProperties().StartTime;
                    bool ok = Wait(session.TryChangePlaybackPositionAsync(start.Ticks + (long)(seconds * TimeSpan.TicksPerSecond)));
                    lastRead = -10000; // a próxima consulta já mostra a nova posição
                    return ok;
                }
                catch { return false; }
            }
        }

        // Título e artista da mídia atual (para buscar a capa em alta resolução).
        public static bool Current(out string title, out string artist, out double duration)
        {
            lock (sync)
            {
                var s = Read();
                title = s != null ? s.Title : null;
                artist = s != null ? s.Artist : null;
                duration = s != null ? s.Duration : 0;
                return !string.IsNullOrEmpty(title);
            }
        }

        public static byte[] Art(out string type)
        {
            lock (sync) { type = artType; return artBytes; }
        }

        public static byte[] Icon(out string type)
        {
            lock (sync) { type = "image/png"; return iconBytes; }
        }

        // Espera uma operação assíncrona do Windows (no máximo 2 s). O evento não é descartado de
        // propósito: se o Windows responder depois do limite, o aviso dele não pode encontrar
        // um objeto já liberado.
        static T Wait<T>(Windows.Foundation.IAsyncOperation<T> op)
        {
            var done = new ManualResetEventSlim(false);
            op.Completed = (o, status) => done.Set();
            if (!done.Wait(2000))
            {
                try { op.Cancel(); } catch { }
                throw new TimeoutException(L.J("o Windows demorou para responder", "Windows took too long to respond"));
            }
            return op.GetResults();
        }

        // Chamado com o lock tomado. Cache de 0,7 s: várias consultas seguidas não reconsultam o Windows.
        static Snapshot Read()
        {
            if (unavailable) return null;
            if (clock.ElapsedMilliseconds - lastRead < 700) return last;
            try
            {
                last = ReadSession();
                lastError = null;
            }
            catch (Exception ex)
            {
                last = null;
                // Só desliga de vez se o recurso não existir neste Windows (tipo ausente). Erros de
                // um app específico (ex.: Photoshop Express devolve "arquivo não encontrado")
                // não podem desligar o "Tocando agora".
                if (ex is TypeLoadException || ex is TypeInitializationException)
                {
                    unavailable = true; // Windows anterior ao 10 versão 1809: o card simplesmente não aparece
                    Journal.Add("aviso", L.J("Este Windows não informa a mídia em reprodução (recurso do Windows 10 1809 ou mais novo)", "This Windows does not report playing media (needs Windows 10 1809 or newer)"));
                }
                else if (lastError != ex.Message)
                {
                    lastError = ex.Message; // registra uma vez, não a cada consulta
                    Journal.Add("aviso", L.J("Não foi possível ler a mídia em reprodução: ", "Could not read the playing media: ") + ex.Message);
                }
            }
            lastRead = clock.ElapsedMilliseconds;
            return last;
        }

        static byte[] ReadThumbnail(Windows.Media.Control.GlobalSystemMediaTransportControlsSessionMediaProperties props, out string type)
        {
            type = null;
            if (props.Thumbnail == null) return null;
            using (var stream = Wait(props.Thumbnail.OpenReadAsync()))
            {
                ulong size = stream.Size;
                if (size == 0 || size >= 4 * 1024 * 1024) return null;
                using (var reader = new Windows.Storage.Streams.DataReader(stream.GetInputStreamAt(0)))
                {
                    uint loaded = Wait<uint>(reader.LoadAsync((uint)size));
                    if (loaded == 0) return null;
                    var bytes = new byte[loaded];
                    reader.ReadBytes(bytes);
                    type = string.IsNullOrEmpty(stream.ContentType) ? "image/jpeg" : stream.ContentType;
                    return bytes;
                }
            }
        }

        static bool SameBytes(byte[] a, byte[] b)
        {
            if (a == null || b == null || a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
            return true;
        }

        static Snapshot ReadSession()
        {
            if (manager == null)
                manager = Wait(Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager.RequestAsync());
            var mgr = (Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager)manager;

            // Escolhe a mídia: a que está tocando; senão a atual do Windows; senão qualquer uma
            // pausada com título. Sessões que dão erro (apps com controle de mídia quebrado,
            // como o Photoshop Express) são ignoradas em vez de derrubar a leitura.
            var playing = Windows.Media.Control.GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
            Windows.Media.Control.GlobalSystemMediaTransportControlsSession current = null;
            try { current = mgr.GetCurrentSession(); } catch { }
            var candidates = new List<Windows.Media.Control.GlobalSystemMediaTransportControlsSession>();
            try { foreach (var s0 in mgr.GetSessions()) candidates.Add(s0); }
            catch { manager = null; } // o serviço de mídia do Windows reiniciou: pede outro na próxima leitura
            Windows.Media.Control.GlobalSystemMediaTransportControlsSession session = null, fallback = null;
            Windows.Media.Control.GlobalSystemMediaTransportControlsSessionMediaProperties props = null, fallbackProps = null;
            if (current != null) { candidates.Remove(current); candidates.Insert(0, current); }
            foreach (var c in candidates)
            {
                try
                {
                    var p = Wait(c.TryGetMediaPropertiesAsync());
                    if (p == null || (string.IsNullOrEmpty(p.Title) && string.IsNullOrEmpty(p.Artist))) continue;
                    if (c.GetPlaybackInfo().PlaybackStatus == playing) { session = c; props = p; break; }
                    if (fallback == null) { fallback = c; fallbackProps = p; }
                }
                catch { } // sessão com problema: pula
            }
            if (session == null) { session = fallback; props = fallbackProps; }
            lastSession = session;
            if (session == null) return null;

            var info = session.GetPlaybackInfo();
            var timeline = session.GetTimelineProperties();
            var s = new Snapshot
            {
                Title = props.Title,
                Artist = props.Artist,
                Album = props.AlbumTitle ?? "",
                AppId = session.SourceAppUserModelId ?? "",
                Status = info.PlaybackStatus == playing ? "tocando"
                       : info.PlaybackStatus == Windows.Media.Control.GlobalSystemMediaTransportControlsSessionPlaybackStatus.Paused ? "pausado" : "parado"
            };
            s.Key = s.AppId + "|" + s.Title + "|" + s.Artist + "|" + s.Album;

            // Na troca de música o nome chega antes do tempo: até o Windows atualizar a linha do tempo
            // (ou por 4 s), ela ainda é a da música anterior e não é enviada.
            var stamp = timeline.LastUpdatedTime;
            if (timeKey != s.Key)
            {
                staleStamp = timeKey == null ? DateTimeOffset.MinValue : timeStamp;
                timeKey = s.Key;
                timeKeyAt = clock.ElapsedMilliseconds;
            }
            timeStamp = stamp;
            bool stale = stamp == staleStamp && clock.ElapsedMilliseconds - timeKeyAt < 4000;

            double duration = (timeline.EndTime - timeline.StartTime).TotalSeconds;
            if (duration > 0 && !stale)
            {
                double pos = (timeline.Position - timeline.StartTime).TotalSeconds;
                if (s.Status == "tocando") pos += (DateTimeOffset.Now - timeline.LastUpdatedTime).TotalSeconds;
                s.Duration = duration;
                s.Position = Math.Max(0, Math.Min(duration, pos));
            }

            // O Chrome avisa a troca de título ANTES de entregar a capa: lida uma vez só, ela ficava
            // vazia (ou com a da música anterior) até a próxima troca. Relê algumas vezes, espaçadas.
            if (artKey != s.Key)
            {
                artKey = s.Key;
                artBefore = s.Album.Length > 0 && s.Album == artAlbum ? null : artBytes; // mesmo álbum: mesma capa
                artAlbum = s.Album;
                artBytes = null;
                artReads = 0;
                artNext = 0;
            }
            if (artReads < ArtWait.Length && clock.ElapsedMilliseconds >= artNext)
            {
                artNext = clock.ElapsedMilliseconds + (long)(ArtWait[artReads++] * 1000);
                if (artReads <= 3 || artBytes == null)
                {
                    string type;
                    byte[] bytes = null;
                    try { bytes = ReadThumbnail(props, out type); } catch { type = null; }
                    // Igual à da música anterior logo na troca: espera a próxima leitura confirmar.
                    if (bytes != null && !(artReads == 1 && SameBytes(bytes, artBefore)) && !SameBytes(bytes, artBytes))
                    {
                        artBytes = bytes;
                        artType = type;
                        int h = s.Key.GetHashCode();
                        foreach (byte b in bytes) h = unchecked(h * 31 + b);
                        artId = h.ToString("x");
                    }
                }
            }

            string exePath;
            s.AppName = AppName(s.AppId, s.Title, out exePath);
            if (iconAppId != s.AppId)
            {
                iconAppId = s.AppId;
                iconBytes = null;
                try
                {
                    if (exePath != null)
                        using (var icon = System.Drawing.Icon.ExtractAssociatedIcon(exePath))
                        using (var bmp = icon.ToBitmap())
                        using (var ms = new MemoryStream())
                        {
                            bmp.Save(ms, ImageFormat.Png);
                            iconBytes = ms.ToArray();
                        }
                }
                catch { iconBytes = null; }
            }
            return s;
        }

        // Nome amigável do app e onde está o .exe dele (para o ícone). Nos navegadores,
        // tenta achar o site pelo título da janela ("Vídeo - YouTube - Google Chrome").
        static readonly string[,] KnownApps =
        {
            { "spotify", "Spotify", "Spotify" },
            { "chrome", "Google Chrome", "chrome" },
            { "msedge", "Microsoft Edge", "msedge" },
            { "308046b0af4a39cb", "Firefox", "firefox" },
            { "firefox", "Firefox", "firefox" },
            { "brave", "Brave", "brave" },
            { "opera", "Opera", "opera" },
            { "vlc", "VLC", "vlc" },
            { "zunemusic", "Media Player", "Music.UI" },
            { "zunevideo", L.S("Filmes e TV", "Movies & TV"), "Video.UI" },
            { "deezer", "Deezer", "Deezer" },
            { "discord", "Discord", "Discord" },
            { "tidal", "TIDAL", "TIDAL" }
        };

        static string AppName(string appId, string title, out string exePath)
        {
            exePath = null;
            string id = appId.ToLowerInvariant(), name = null, process = null;
            for (int i = 0; i < KnownApps.GetLength(0); i++)
                if (id.Contains(KnownApps[i, 0])) { name = KnownApps[i, 1]; process = KnownApps[i, 2]; break; }
            if (name == null)
            {
                string raw = appId.Contains("!") ? appId.Substring(appId.LastIndexOf('!') + 1) : appId;
                if (raw.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) raw = raw.Substring(0, raw.Length - 4);
                name = raw.Length > 0 ? raw : L.S("App desconhecido", "Unknown app");
                process = raw;
            }

            string site = null;
            try
            {
                foreach (var p in Process.GetProcessesByName(process))
                {
                    try
                    {
                        if (exePath == null) exePath = p.MainModule.FileName;
                        string wt = p.MainWindowTitle;
                        if (site == null && !string.IsNullOrEmpty(title) && !string.IsNullOrEmpty(wt) &&
                            wt.IndexOf(title, StringComparison.OrdinalIgnoreCase) >= 0)
                            site = SiteFromWindowTitle(wt);
                    }
                    catch { }
                    finally { p.Dispose(); }
                }
            }
            catch { }
            if (site == null || site.Length > 40 || site == name) return name;
            // Com o site na frente, o navegador vai abreviado (o ícone ao lado já mostra qual é).
            string shortName = name.Replace("Google ", "").Replace("Microsoft ", "");
            return site + " · " + shortName;
        }

        // Sites conhecidos (o mais específico primeiro: "YouTube Music" antes de "YouTube").
        static readonly string[] KnownSites =
        {
            "YouTube Music", "YouTube", "Spotify", "SoundCloud", "Deezer", "Twitch", "Netflix", "Prime Video",
            "Disney+", "Globoplay", "TikTok", "Apple Music", "Amazon Music", "Vimeo", "Kick", "Crunchyroll"
        };

        static readonly string[] BrowserSuffixes =
        {
            " - Google Chrome", " - Microsoft Edge", " - Microsoft​ Edge", " — Mozilla Firefox", " - Mozilla Firefox", " - Brave", " - Opera"
        };

        // Funciona para aba comum ("Vídeo - YouTube - Google Chrome") e para site instalado
        // como app ("YouTube Music - Música | YouTube Music").
        static string SiteFromWindowTitle(string windowTitle)
        {
            foreach (var known in KnownSites)
                if (windowTitle.IndexOf(known, StringComparison.OrdinalIgnoreCase) >= 0) return known;

            string page = windowTitle;
            foreach (var suffix in BrowserSuffixes)
                if (page.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) { page = page.Substring(0, page.Length - suffix.Length); break; }
            var parts = page.Split(new[] { " - ", " | ", " • " }, StringSplitOptions.RemoveEmptyEntries);
            return parts.Length >= 2 ? parts[parts.Length - 1].Trim() : null;
        }
    }

    // ---------------------------------------------------------------- Volume (Core Audio)

    static class Audio
    {
        static Guid ctx = Guid.Empty;

        static IAudioEndpointVolume Endpoint()
        {
            var enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
            IMMDevice device;
            Marshal.ThrowExceptionForHR(enumerator.GetDefaultAudioEndpoint(0 /*eRender*/, 1 /*eMultimedia*/, out device));
            Guid iid = typeof(IAudioEndpointVolume).GUID;
            object o;
            Marshal.ThrowExceptionForHR(device.Activate(ref iid, 23 /*CLSCTX_ALL*/, IntPtr.Zero, out o));
            Marshal.ReleaseComObject(device);
            Marshal.ReleaseComObject(enumerator);
            return (IAudioEndpointVolume)o;
        }

        public static void Get(out int volume, out bool muted)
        {
            var ep = Endpoint();
            try
            {
                float level;
                Marshal.ThrowExceptionForHR(ep.GetMasterVolumeLevelScalar(out level));
                Marshal.ThrowExceptionForHR(ep.GetMute(out muted));
                volume = (int)Math.Round(level * 100);
            }
            finally { Marshal.ReleaseComObject(ep); }
        }

        public static void SetVolume(int percent)
        {
            if (percent < 0) return;
            percent = Math.Min(100, percent);
            var ep = Endpoint();
            try
            {
                ep.SetMasterVolumeLevelScalar(percent / 100f, ref ctx);
                if (percent > 0) ep.SetMute(false, ref ctx);
            }
            finally { Marshal.ReleaseComObject(ep); }
        }

        public static void Step(int delta)
        {
            int volume; bool muted;
            Get(out volume, out muted);
            SetVolume(Math.Max(0, Math.Min(100, volume + delta)));
        }

        public static void ToggleMute()
        {
            var ep = Endpoint();
            try
            {
                bool muted;
                ep.GetMute(out muted);
                ep.SetMute(!muted, ref ctx);
            }
            finally { Marshal.ReleaseComObject(ep); }
        }

        // (internal: também usados pela captura do áudio, LoopbackAudio)
        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
        internal class MMDeviceEnumeratorComObject { }

        [Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        internal interface IMMDeviceEnumerator
        {
            int EnumAudioEndpoints_Unused();
            [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice device);
        }

        [Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        internal interface IMMDevice
        {
            [PreserveSig] int Activate(ref Guid iid, int clsCtx, IntPtr activationParams,
                [MarshalAs(UnmanagedType.IUnknown)] out object iface);
            [PreserveSig] int OpenPropertyStore_Unused(int access, out IntPtr store);
            [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
        }

        [Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioEndpointVolume
        {
            [PreserveSig] int RegisterControlChangeNotify(IntPtr notify);
            [PreserveSig] int UnregisterControlChangeNotify(IntPtr notify);
            [PreserveSig] int GetChannelCount(out int count);
            [PreserveSig] int SetMasterVolumeLevel(float levelDB, ref Guid eventContext);
            [PreserveSig] int SetMasterVolumeLevelScalar(float level, ref Guid eventContext);
            [PreserveSig] int GetMasterVolumeLevel(out float levelDB);
            [PreserveSig] int GetMasterVolumeLevelScalar(out float level);
            [PreserveSig] int SetChannelVolumeLevel(uint channel, float levelDB, ref Guid eventContext);
            [PreserveSig] int SetChannelVolumeLevelScalar(uint channel, float level, ref Guid eventContext);
            [PreserveSig] int GetChannelVolumeLevel(uint channel, out float levelDB);
            [PreserveSig] int GetChannelVolumeLevelScalar(uint channel, out float level);
            [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid eventContext);
            [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
        }
    }

    // ---------------------------------------------------------------- Som do PC (WASAPI loopback)

    // Captura o que está tocando na saída de som padrão do PC e entrega blocos estéreo
    // intercalados, little-endian, em três qualidades (o celular pede em /audio?q=...):
    //   std (padrão) = 48 kHz (44,1 kHz em placas 88,2/176,4) Int16, blocos de 20 ms (~192 kB/s);
    //   hq           = mesma taxa do std, Float32, blocos de 20 ms (~3 Mbit/s);
    //   max          = taxa NATIVA do dispositivo, Float32, blocos de 10 ms (~12 Mbit/s a 192 kHz).
    // Placas acima de 48 kHz com taxa múltipla exata passam por FIR passa-baixa (sinc com janela
    // de Kaiser, corte em 0,45 × taxa de saída) + decimação em estágios de 2× para std/hq.
    // Um único capturador serve todos os celulares: liga com o 1º e desliga quando sai o último.
    // Cada qualidade tem sua cadeia de conversão, compartilhada pelos celulares da mesma qualidade.
    // Quando nada toca, o Windows não entrega pacotes; o capturador gera silêncio guiado pelo
    // relógio — só quando realmente faltam dados — para o fluxo nunca parar.
    static class LoopbackAudio
    {
        public const int QStd = 0, QHq = 1, QMax = 2;

        public static int ParseQuality(string q)
        {
            if (q == "hq") return QHq;
            if (q == "max") return QMax;
            return QStd;
        }

        public static string QualityName(int q) { return q == QHq ? "hq" : q == QMax ? "max" : "std"; }

        public sealed class Sink
        {
            internal Action<byte[]> Block;
            internal Action<string> Fail;
            internal Chain Chain;
            public int Rate { get { return Chain.Rate; } }
            public bool Float32 { get { return Chain.Float32; } }
            public int BlockMs { get { return Chain.BlockMs; } }
            public string Header { get { return Chain.Header; } }
        }

        // Contadores globais (o envio de cada celular guarda o valor na conexão e mostra a diferença).
        static long silenceFills, silenceFrames, discontinuities, realigns;
        public static long SilenceFills { get { return Interlocked.Read(ref silenceFills); } }
        public static long SilenceFrames { get { return Interlocked.Read(ref silenceFrames); } }
        public static long Discontinuities { get { return Interlocked.Read(ref discontinuities); } }
        public static long Realigns { get { return Interlocked.Read(ref realigns); } }

        static readonly object gate = new object();
        static readonly List<Sink> sinks = new List<Sink>();
        static Capturer current;

        // Inscreve um ouvinte. Devolve null (e o motivo em error) se a captura não abrir.
        public static Sink Subscribe(int quality, Action<byte[]> block, Action<string> fail, out string error)
        {
            // Ao trocar de qualidade, a conexão antiga pode encerrar a captura no mesmo instante
            // em que a nova entra: nesse caso é só tentar de novo com uma captura nova.
            for (int attempt = 0; ; attempt++)
            {
                bool restarted;
                Sink sink = TrySubscribe(quality, block, fail, out error, out restarted);
                if (sink != null || !restarted || attempt >= 4) return sink;
                Thread.Sleep(30);
            }
        }

        static Sink TrySubscribe(int quality, Action<byte[]> block, Action<string> fail, out string error, out bool restarted)
        {
            error = null;
            restarted = false;
            if (!Settings.AllowAudio) { error = L.J("áudio desligado nas preferências do PC", "audio turned off in the PC preferences"); return null; }
            var sink = new Sink { Block = block, Fail = fail };
            Capturer cap;
            lock (gate)
            {
                if (current == null) { current = new Capturer(); current.Start(); }
                cap = current;
            }
            if (!cap.Ready.WaitOne(5000)) { error = L.J("a saída de som do PC não respondeu", "the PC sound output did not respond"); StopIfIdle(cap); return null; }
            if (cap.Error != null) { error = cap.Error; StopIfIdle(cap); return null; }
            lock (gate)
            {
                if (current != cap) { error = L.J("a captura do som foi reiniciada; tente de novo", "sound capture was restarted; try again"); restarted = true; return null; }
                Chain chain = null;
                var key = Chain.KeyFor(quality, cap.NativeRate);
                foreach (var c in cap.Chains) if (c.Key == key) { chain = c; break; }
                if (chain == null)
                {
                    chain = new Chain(quality, cap.NativeRate);
                    var list = new List<Chain>(cap.Chains);
                    list.Add(chain);
                    cap.Chains = list.ToArray();
                }
                sink.Chain = chain;
                sinks.Add(sink);
            }
            return sink;
        }

        public static void Unsubscribe(Sink sink)
        {
            lock (gate)
            {
                if (!sinks.Remove(sink)) return;
                if (sinks.Count == 0 && current != null) { current.Stop(); current = null; return; }
                if (current == null) return;
                bool used = false;
                foreach (var s in sinks) if (s.Chain == sink.Chain) { used = true; break; }
                if (!used)
                {
                    var list = new List<Chain>(current.Chains);
                    list.Remove(sink.Chain);
                    current.Chains = list.ToArray();
                }
            }
        }

        static void StopIfIdle(Capturer cap)
        {
            lock (gate)
            {
                if (current == cap && sinks.Count == 0) { cap.Stop(); current = null; }
            }
        }

        static void Broadcast(Capturer cap, Chain chain, byte[] block)
        {
            var list = new List<Sink>(2);
            lock (gate)
            {
                if (current != cap) return;
                foreach (var s in sinks) if (s.Chain == chain) list.Add(s);
            }
            foreach (var s in list) { try { s.Block(block); } catch { } }
        }

        // Falha definitiva: avisa todos os ouvintes desta captura e solta a captura.
        // reason == null: não é falha; os celulares só precisam reconectar (taxa nova).
        static void FailAll(Capturer cap, string reason)
        {
            Sink[] list;
            lock (gate)
            {
                if (current != cap) return;
                list = sinks.ToArray();
                sinks.Clear();
                current = null;
            }
            if (list.Length > 0) Journal.Add(reason == null ? "info" : "erro", L.J("Áudio do PC: ", "PC audio: ") + (reason ?? L.J("a taxa da saída de som mudou — o celular vai reconectar", "the output sample rate changed — the phone will reconnect")));
            foreach (var s in list) { try { s.Fail(reason); } catch { } }
        }

        // ------------------------------------------------ Taxa nativa (para o /api/status)

        static readonly object rateLock = new object();
        static int cachedRate;
        static int cachedAt;
        static bool cachedValid;

        // Taxa da saída de som padrão (0 se desconhecida). Com a captura aberta, vem dela;
        // senão, uma consulta leve (GetMixFormat, sem abrir a captura) guardada por 10 s.
        public static int DeviceRate()
        {
            lock (gate)
            {
                if (current != null && current.DevRate > 0) return current.DevRate;
            }
            lock (rateLock)
            {
                if (cachedValid && Environment.TickCount - cachedAt < 10000) return cachedRate;
                int r = 0;
                try { r = QueryMixRate(); } catch { r = 0; }
                cachedRate = r;
                cachedAt = Environment.TickCount;
                cachedValid = true;
                return r;
            }
        }

        static int QueryMixRate()
        {
            Audio.IMMDeviceEnumerator enumerator = null;
            Audio.IMMDevice device = null;
            IAudioClient client = null;
            IntPtr format = IntPtr.Zero;
            try
            {
                enumerator = (Audio.IMMDeviceEnumerator)new Audio.MMDeviceEnumeratorComObject();
                if (enumerator.GetDefaultAudioEndpoint(0, 1, out device) != 0 || device == null) return 0;
                Guid iid = new Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2");
                object o;
                if (device.Activate(ref iid, 23, IntPtr.Zero, out o) != 0 || o == null) return 0;
                client = (IAudioClient)o;
                if (client.GetMixFormat(out format) != 0 || format == IntPtr.Zero) return 0;
                return Marshal.ReadInt32(format, 4);
            }
            finally
            {
                if (format != IntPtr.Zero) Marshal.FreeCoTaskMem(format);
                if (client != null) Marshal.ReleaseComObject(client);
                if (device != null) Marshal.ReleaseComObject(device);
                if (enumerator != null) Marshal.ReleaseComObject(enumerator);
            }
        }

        // ------------------------------------------------ Ferramenta de teste (--audio-test)

        // Grava "seconds" segundos na qualidade pedida (WAV PCM16 no std, WAV float no hq/max)
        // e grava ao lado um .txt com taxa, formato, blocos, maior intervalo e contadores.
        public static int Test(string wavPath, int seconds, string qName)
        {
            seconds = Math.Max(1, Math.Min(60, seconds));
            Settings.Load();
            Settings.AllowAudio = true;
            int quality = ParseQuality(qName);
            var data = new MemoryStream();
            var done = new ManualResetEvent(false);
            string failure = null;
            string error;
            long wanted = 0;
            int blocks = 0;
            long lastTick = 0;
            double maxGap = 0;
            long fills0 = SilenceFills, frames0 = SilenceFrames, disc0 = Discontinuities, real0 = Realigns;
            Sink sink = Subscribe(quality, delegate (byte[] pcm)
            {
                lock (data)
                {
                    if (data.Length >= wanted) return;
                    long t = Stopwatch.GetTimestamp();
                    if (lastTick != 0)
                    {
                        double g = (t - lastTick) * 1000.0 / Stopwatch.Frequency;
                        if (g > maxGap) maxGap = g;
                    }
                    lastTick = t;
                    blocks++;
                    data.Write(pcm, 0, (int)Math.Min(pcm.Length, wanted - data.Length));
                    if (data.Length >= wanted) done.Set();
                }
            }, delegate (string reason) { failure = reason; done.Set(); }, out error);
            if (sink == null)
            {
                File.WriteAllText(wavPath + ".erro.txt", error ?? "?", Encoding.UTF8);
                return 1;
            }
            int rate = sink.Rate;
            int bpf = sink.Float32 ? 8 : 4;
            lock (data) wanted = (long)rate * bpf * seconds;
            done.WaitOne(seconds * 1000 + 5000);
            Unsubscribe(sink);
            if (failure != null) { File.WriteAllText(wavPath + ".erro.txt", failure, Encoding.UTF8); return 2; }

            byte[] pcmAll;
            lock (data) pcmAll = data.ToArray();
            using (var f = new FileStream(wavPath, FileMode.Create, FileAccess.Write))
            using (var w = new BinaryWriter(f))
            {
                w.Write(Encoding.ASCII.GetBytes("RIFF"));
                w.Write(36 + pcmAll.Length);
                w.Write(Encoding.ASCII.GetBytes("WAVEfmt "));
                w.Write(16);
                w.Write((short)(sink.Float32 ? 3 : 1)); // 1 = PCM, 3 = IEEE float
                w.Write((short)2);                      // estéreo
                w.Write(rate);
                w.Write(rate * bpf);                    // bytes por segundo
                w.Write((short)bpf);                    // bytes por quadro
                w.Write((short)(sink.Float32 ? 32 : 16));
                w.Write(Encoding.ASCII.GetBytes("data"));
                w.Write(pcmAll.Length);
                w.Write(pcmAll);
            }
            var sb = new StringBuilder();
            sb.Append("qualidade: ").Append(QualityName(quality)).Append("\r\n");
            sb.Append("cabecalho: ").Append(sink.Header).Append("\r\n");
            sb.Append("taxa: ").Append(rate).Append("\r\n");
            sb.Append("formato: ").Append(sink.Float32 ? "f32" : "s16").Append("\r\n");
            sb.Append("bloco_ms: ").Append(sink.BlockMs).Append("\r\n");
            sb.Append("taxa_dispositivo: ").Append(DeviceRate()).Append("\r\n");
            sb.Append("blocos: ").Append(blocks).Append("\r\n");
            sb.Append("maior_intervalo_ms: ").Append(maxGap.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)).Append("\r\n");
            sb.Append("preenchimentos_silencio: ").Append(SilenceFills - fills0).Append("\r\n");
            sb.Append("quadros_silencio: ").Append(SilenceFrames - frames0).Append("\r\n");
            sb.Append("descontinuidades: ").Append(Discontinuities - disc0).Append("\r\n");
            sb.Append("realinhamentos: ").Append(Realigns - real0).Append("\r\n");
            File.WriteAllText(wavPath + ".txt", sb.ToString(), Encoding.UTF8);
            return 0;
        }

        // ------------------------------------------------ Filtro passa-baixa + decimação

        // FIR (sinc com janela de Kaiser, β = 8,6, ~85 dB de rejeição) que entrega 1 quadro a
        // cada "factor" recebidos. O histórico fica no objeto: sem estalos entre pacotes.
        internal sealed class FirDecimator
        {
            readonly int m, n;
            readonly float[] h, hl, hr; // hl/hr: histórico duplicado (2n), evita o módulo no laço
            int pos, phase;

            public FirDecimator(int factor, int taps)
            {
                m = factor;
                n = taps;
                h = Design(taps, 0.45 / factor);
                hl = new float[2 * n];
                hr = new float[2 * n];
            }

            public bool Push(float l, float r, out float ol, out float orr)
            {
                pos--;
                if (pos < 0) pos = n - 1;
                hl[pos] = l; hl[pos + n] = l;
                hr[pos] = r; hr[pos + n] = r;
                if (++phase < m) { ol = 0; orr = 0; return false; }
                phase = 0;
                float sl = 0, sr = 0;
                for (int i = 0, j = pos; i < n; i++, j++)
                {
                    float c = h[i];
                    sl += c * hl[j];
                    sr += c * hr[j];
                }
                ol = sl; orr = sr;
                return true;
            }

            static float[] Design(int taps, double fc) // fc em ciclos por amostra de entrada
            {
                var d = new double[taps];
                double mid = (taps - 1) / 2.0, beta = 8.6, i0b = I0(beta), sum = 0;
                for (int i = 0; i < taps; i++)
                {
                    double x = i - mid;
                    double s = x == 0 ? 2 * fc : Math.Sin(2 * Math.PI * fc * x) / (Math.PI * x);
                    double t = 2.0 * i / (taps - 1) - 1;
                    double w = I0(beta * Math.Sqrt(Math.Max(0, 1 - t * t))) / i0b;
                    d[i] = s * w;
                    sum += d[i];
                }
                var f = new float[taps];
                for (int i = 0; i < taps; i++) f[i] = (float)(d[i] / sum); // ganho 1 em DC
                return f;
            }

            static double I0(double x)
            {
                double s = 1, t = 1;
                for (int k = 1; k < 60; k++)
                {
                    double a = x / (2 * k);
                    t *= a * a;
                    s += t;
                    if (t < 1e-14 * s) break;
                }
                return s;
            }
        }

        // ------------------------------------------------ Limitador (só no PCM de 16 bits)

        // Acima de 1,0 o Int16 cortaria a onda seco (estalo). Olha um bloco de 128 quadros à
        // frente e baixa o volume antes do pico. O que não passa de 0,97 sai idêntico.
        // (hq/max vão em float; o mesmo limitador roda no celular.)
        internal sealed class Limiter
        {
            const int N = 128;
            const float Max = 0.97f;
            readonly float release;
            // ready: já com ganho, saindo; wait: espera saber o pico do seguinte; fill: enchendo.
            float[] ready = new float[N * 2], wait = new float[N * 2], fill = new float[N * 2];
            float gain = 1, waitNeed = 1, peak;
            int n;

            public Limiter(int rate) { release = (float)(1 - Math.Exp(-N / (0.12 * rate))); }

            // Troca o quadro que entra pelo de 256 quadros atrás (~5 ms), já com o ganho.
            public void Push(ref float l, ref float r)
            {
                int k = n * 2;
                fill[k] = l; fill[k + 1] = r;
                peak = Math.Max(peak, Math.Max(Math.Abs(l), Math.Abs(r)));
                l = ready[k]; r = ready[k + 1];
                if (++n < N) return;
                n = 0;
                float need = peak > Max ? Max / peak : 1;
                float to = gain + (1 - gain) * release;
                if (to > 0.9999f) to = 1;
                to = Math.Min(to, Math.Min(waitNeed, need));
                if (gain != 1 || to != 1)
                    for (int i = 0; i < N; i++)
                    {
                        float g = gain + (to - gain) * i / N;
                        wait[i * 2] *= g; wait[i * 2 + 1] *= g;
                    }
                gain = to;
                waitNeed = need;
                peak = 0;
                var t = ready; ready = wait; wait = fill; fill = t;
            }
        }

        // ------------------------------------------------ Cadeia de uma qualidade

        internal sealed class Chain
        {
            public readonly string Key;
            public readonly int Rate, BlockMs, BlockFrames;
            public readonly bool Float32;
            readonly FirDecimator[] stages;
            readonly Limiter limiter; // só no Int16
            readonly float[] fbuf;   // bloco em float (hq/max)
            readonly short[] sbuf;   // bloco em Int16 (std)
            int fill;                // quadros já no bloco

            public static int OutRate(int quality, int nativeRate)
            {
                if (quality == QMax) return nativeRate;
                return nativeRate > 48000 && nativeRate % 48000 == 0 ? 48000
                     : nativeRate > 44100 && nativeRate % 44100 == 0 ? 44100 : nativeRate;
            }

            public static string KeyFor(int quality, int nativeRate)
            {
                int rate = OutRate(quality, nativeRate);
                bool f32 = quality != QStd;
                int ms = quality == QMax && rate > 48000 ? 10 : 20;
                return rate + (f32 ? "f32/" : "s16/") + ms;
            }

            public Chain(int quality, int nativeRate)
            {
                Rate = OutRate(quality, nativeRate);
                Float32 = quality != QStd;
                // max acima de 48 kHz: blocos de 10 ms; em placas ≤ 48 kHz o max é igual ao hq.
                BlockMs = quality == QMax && Rate > 48000 ? 10 : 20;
                Key = KeyFor(quality, nativeRate);
                BlockFrames = Math.Max(1, Rate * BlockMs / 1000);
                int d = Math.Max(1, nativeRate / Rate);
                var list = new List<FirDecimator>();
                while (d > 1 && d % 2 == 0) { list.Add(new FirDecimator(2, 128)); d /= 2; }
                if (d > 1) list.Add(new FirDecimator(d, Math.Min(384, 64 * d)));
                stages = list.ToArray();
                if (Float32) fbuf = new float[BlockFrames * 2];
                else { sbuf = new short[BlockFrames * 2]; limiter = new Limiter(Rate); }
            }

            public string Header { get { return "h " + Rate + " 2 " + (Float32 ? "f32" : "s16"); } }

            // Recebe um quadro na taxa nativa; devolve um bloco pronto ou null.
            public byte[] Feed(float l, float r)
            {
                for (int i = 0; i < stages.Length; i++)
                    if (!stages[i].Push(l, r, out l, out r)) return null;
                int k = fill * 2;
                if (Float32) { fbuf[k] = l; fbuf[k + 1] = r; }
                else { limiter.Push(ref l, ref r); sbuf[k] = ToInt16(l); sbuf[k + 1] = ToInt16(r); }
                if (++fill < BlockFrames) return null;
                fill = 0;
                byte[] b;
                if (Float32) { b = new byte[fbuf.Length * 4]; Buffer.BlockCopy(fbuf, 0, b, 0, b.Length); }
                else { b = new byte[sbuf.Length * 2]; Buffer.BlockCopy(sbuf, 0, b, 0, b.Length); }
                return b;
            }

            static short ToInt16(float v)
            {
                int s = (int)Math.Round(v * 32767f);
                return (short)(s > 32767 ? 32767 : s < -32768 ? -32768 : s);
            }
        }

        // ------------------------------------------------ Capturador (uma thread MTA)

        [DllImport("winmm.dll")] static extern uint timeBeginPeriod(uint period);
        [DllImport("winmm.dll")] static extern uint timeEndPeriod(uint period);

        sealed class Capturer
        {
            public readonly ManualResetEvent Ready = new ManualResetEvent(false);
            public volatile string Error;
            public int NativeRate;              // taxa do dispositivo na 1ª abertura; base fixa das cadeias
            public volatile int DevRate;        // taxa do dispositivo aberto agora
            public volatile Chain[] Chains = new Chain[0];
            volatile bool stop;
            Thread thread;

            // Formato do dispositivo aberto agora
            int devChannels, devBytes, devBlockAlign;
            bool devFloat;
            float[] mixL, mixR; // quanto de cada canal extra (3º em diante) vai para cada lado

            // Bordas do silêncio e da troca de saída: o som real some e volta em 5 ms, sem degrau.
            float lastL, lastR;
            int fadeIn;

            // Relógio do silêncio: quadros emitidos × quadros esperados (= tempo × taxa nativa).
            long refTicks, emitted, lastRealTicks;

            public void Start()
            {
                thread = new Thread(Run) { IsBackground = true, Name = "audio-captura" };
                thread.SetApartmentState(ApartmentState.MTA);
                thread.Start();
            }

            public void Stop() { stop = true; }

            void Run()
            {
                // Timer do Windows em 1 ms enquanto captura: Sleep(5) dura ~5 ms, não 15,6 ms.
                timeBeginPeriod(1);
                try
                {
                    int failures = 0;
                    bool announced = false;
                    while (!stop)
                    {
                        string err = null;
                        int began = Environment.TickCount;
                        try
                        {
                            if (RunDevice(ref announced)) failures = 0; // dispositivo padrão mudou: reabre já
                        }
                        catch (Exception ex) { err = Describe(ex); }
                        if (stop) break;
                        if (err == null) continue;
                        if (!announced)
                        {
                            Error = err;
                            Ready.Set();
                            return;
                        }
                        // Capturou bem antes de cair (ex.: som do monitor HDMI, que some quando ele apaga):
                        // é outra falha. Somadas ao longo de horas, elas desligavam o áudio de vez no celular.
                        if (unchecked(Environment.TickCount - began) > 10000) failures = 0;
                        failures++;
                        if (failures > 5)
                        {
                            FailAll(this, err);
                            return;
                        }
                        if (failures == 1) Journal.Add("aviso", L.J("Áudio do PC: ", "PC audio: ") + err + L.J(" — tentando reabrir", " — trying to reopen"));
                        // Enquanto tenta reabrir, o celular continua recebendo silêncio.
                        for (int i = 0; i < 20 && !stop; i++) { Thread.Sleep(50); FillSilence(); }
                    }
                }
                finally { timeEndPeriod(1); }
            }

            // Abre a saída de som padrão e captura até parar ou o dispositivo padrão mudar
            // (devolve true nesse caso). Erros viram exceção.
            bool RunDevice(ref bool announced)
            {
                Audio.IMMDeviceEnumerator enumerator = null;
                Audio.IMMDevice device = null;
                IAudioClient client = null;
                IAudioCaptureClient capture = null;
                IntPtr format = IntPtr.Zero;
                bool started = false;
                try
                {
                    enumerator = (Audio.IMMDeviceEnumerator)new Audio.MMDeviceEnumeratorComObject();
                    Check(enumerator.GetDefaultAudioEndpoint(0 /*eRender*/, 1 /*eMultimedia*/, out device));
                    string deviceId;
                    if (device.GetId(out deviceId) != 0) deviceId = null;

                    Guid iid = new Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2");
                    object o;
                    Check(device.Activate(ref iid, 23 /*CLSCTX_ALL*/, IntPtr.Zero, out o));
                    client = (IAudioClient)o;

                    Check(client.GetMixFormat(out format));
                    ReadFormat(format);
                    // 200 ms de buffer, em unidades de 100 ns. Compartilhado + loopback.
                    Check(client.Initialize(0 /*SHARED*/, 0x00020000 /*LOOPBACK*/, 2000000, 0, format, IntPtr.Zero));

                    Guid iidCapture = new Guid("C8ADBD64-E71E-48a0-A4DE-185C395CD317");
                    object oc;
                    Check(client.GetService(ref iidCapture, out oc));
                    capture = (IAudioCaptureClient)oc;

                    if (!announced)
                    {
                        NativeRate = DevRate;
                        long now = Stopwatch.GetTimestamp();
                        refTicks = now; emitted = 0; lastRealTicks = now;
                    }
                    else if (DevRate != NativeRate)
                    {
                        // A saída nova tem outra taxa: as cadeias e o cabeçalho enviado não servem
                        // mais (converter aqui sem filtro chiava). O celular reconecta na taxa nova.
                        FailAll(this, null);
                        stop = true;
                        return false;
                    }
                    else
                    {
                        FadeOut();
                        fadeIn = NativeRate / 200;
                    }

                    Check(client.Start());
                    started = true;
                    if (!announced) { announced = true; Ready.Set(); }

                    byte[] raw = new byte[0];
                    int lastIdCheck = Environment.TickCount;
                    while (!stop)
                    {
                        if (!Settings.AllowAudio) { FailAll(this, L.J("áudio desligado nas preferências do PC", "audio turned off in the PC preferences")); stop = true; break; }

                        uint packet;
                        Check(capture.GetNextPacketSize(out packet));
                        if (packet == 0)
                        {
                            FillSilence();
                            // De vez em quando confere se o Windows trocou a saída de som padrão.
                            if (Environment.TickCount - lastIdCheck > 1000)
                            {
                                lastIdCheck = Environment.TickCount;
                                if (deviceId != null && DefaultChanged(enumerator, deviceId)) return true;
                            }
                            Thread.Sleep(5);
                            continue;
                        }
                        while (packet != 0 && !stop)
                        {
                            IntPtr data;
                            uint frames, flags;
                            ulong devPos, qpcPos;
                            Check(capture.GetBuffer(out data, out frames, out flags, out devPos, out qpcPos));
                            int bytes = (int)frames * devBlockAlign;
                            bool silent = (flags & 0x2) != 0; // AUDCLNT_BUFFERFLAGS_SILENT
                            if ((flags & 0x1) != 0) Interlocked.Increment(ref discontinuities); // DATA_DISCONTINUITY (só contagem)
                            if (raw.Length < bytes) raw = new byte[bytes];
                            if (!silent && bytes > 0) Marshal.Copy(data, raw, 0, bytes);
                            Check(capture.ReleaseBuffer(frames));
                            ConvertPacket(raw, (int)frames, silent);
                            Check(capture.GetNextPacketSize(out packet));
                        }
                        RealArrived();
                    }
                    return false;
                }
                finally
                {
                    if (started) try { client.Stop(); } catch { }
                    if (format != IntPtr.Zero) Marshal.FreeCoTaskMem(format);
                    if (capture != null) Marshal.ReleaseComObject(capture);
                    if (client != null) Marshal.ReleaseComObject(client);
                    if (device != null) Marshal.ReleaseComObject(device);
                    if (enumerator != null) Marshal.ReleaseComObject(enumerator);
                }
            }

            static bool DefaultChanged(Audio.IMMDeviceEnumerator enumerator, string openedId)
            {
                Audio.IMMDevice d;
                if (enumerator.GetDefaultAudioEndpoint(0, 1, out d) != 0 || d == null) return false; // erro: deixa a captura decidir
                try
                {
                    string id;
                    return d.GetId(out id) == 0 && id != null && id != openedId;
                }
                finally { Marshal.ReleaseComObject(d); }
            }

            // WAVEFORMATEX / WAVEFORMATEXTENSIBLE: float32 IEEE ou PCM 16/24/32 bits.
            void ReadFormat(IntPtr f)
            {
                int tag = (ushort)Marshal.ReadInt16(f, 0);
                devChannels = (ushort)Marshal.ReadInt16(f, 2);
                int rate = Marshal.ReadInt32(f, 4);
                devBlockAlign = (ushort)Marshal.ReadInt16(f, 12);
                int bits = (ushort)Marshal.ReadInt16(f, 14);
                if (tag == 0xFFFE && (ushort)Marshal.ReadInt16(f, 16) >= 22)
                    tag = Marshal.ReadInt32(f, 24); // 1º campo do GUID SubFormat (1 = PCM, 3 = float)
                devFloat = tag == 3;
                devBytes = bits / 8;
                if (devChannels < 1 || rate < 8000 || devBlockAlign < devChannels * devBytes ||
                    !((devFloat && bits == 32) || (tag == 1 && (bits == 16 || bits == 24 || bits == 32))))
                    throw new IOException(L.J("formato de som do PC não suportado (", "PC sound format not supported (") + tag + ", " + bits + " bits, " + devChannels + L.J(" canais)", " channels)"));
                int mask = (ushort)Marshal.ReadInt16(f, 0) == 0xFFFE ? Marshal.ReadInt32(f, 20) : 0;
                MixGains(devChannels, mask, out mixL, out mixR);
                DevRate = rate;
            }

            // Para que lado vai cada canal extra, pela posição informada pelo Windows (dwChannelMask):
            // centrais nos dois lados, laterais/traseiros no seu lado; o subwoofer (LFE) fica de fora.
            // Sem a posição, vale a ordem do 5.1/7.1 (FL FR FC LFE BL BR SL SR).
            internal static void MixGains(int channels, int mask, out float[] left, out float[] right)
            {
                const int Lfe = 0x8, Center = 0x4 | 0x100 | 0x800 | 0x2000 | 0x10000,
                          Left = 0x1 | 0x10 | 0x40 | 0x200 | 0x1000 | 0x8000;
                left = new float[channels];
                right = new float[channels];
                if (mask == 0) mask = 0x63F;
                for (int ch = 0; ch < channels; ch++)
                {
                    int bit = mask & -mask; // posição deste canal: o próximo bit ligado
                    mask &= mask - 1;
                    if (ch < 2 || bit == Lfe) continue;
                    bool isLeft = bit == 0 ? (ch & 1) == 0 : (bit & Left) != 0;
                    if (isLeft || (bit & Center) != 0) left[ch] = 0.7f;
                    if (!isLeft) right[ch] = 0.7f;
                }
            }

            float Sample(byte[] raw, int offset)
            {
                if (devFloat) return BitConverter.ToSingle(raw, offset);
                switch (devBytes)
                {
                    case 2: return BitConverter.ToInt16(raw, offset) / 32768f;
                    case 3: return ((raw[offset] << 8 | raw[offset + 1] << 16 | raw[offset + 2] << 24) >> 8) / 8388608f;
                    default: return BitConverter.ToInt32(raw, offset) / 2147483648f;
                }
            }

            // Converte um pacote do dispositivo para estéreo e entrega às cadeias de qualidade.
            void ConvertPacket(byte[] raw, int frames, bool silent)
            {
                for (int i = 0; i < frames; i++)
                {
                    float l, r;
                    if (silent) { l = 0; r = 0; }
                    else
                    {
                        int o = i * devBlockAlign;
                        l = Sample(raw, o);
                        if (devChannels == 1) r = l;
                        else
                        {
                            r = Sample(raw, o + devBytes);
                            for (int ch = 2; ch < devChannels; ch++)
                            {
                                float v = Sample(raw, o + ch * devBytes);
                                l += v * mixL[ch]; r += v * mixR[ch];
                            }
                        }
                    }
                    if (fadeIn == NativeRate / 200 && Math.Abs(l) < 0.01f && Math.Abs(r) < 0.01f) fadeIn = 0; // já começa do silêncio
                    if (fadeIn > 0)
                    {
                        float g = 1 - (float)fadeIn-- / (NativeRate / 200);
                        l *= g; r *= g;
                    }
                    lastL = l; lastR = r;
                    Emit(l, r);
                }
            }

            // Um quadro na taxa nativa: passa por todas as cadeias e envia os blocos prontos.
            void Emit(float l, float r)
            {
                emitted++;
                var list = Chains;
                for (int i = 0; i < list.Length; i++)
                {
                    byte[] b = list[i].Feed(l, r);
                    if (b != null) Broadcast(this, list[i], b);
                }
            }

            long Expected(long now)
            {
                return (now - refTicks) * NativeRate / Stopwatch.Frequency;
            }

            // Chegaram dados reais: nunca preenche. Só ajusta a referência do relógio se o
            // dispositivo andar mais de 200 ms à frente (relógio dele mais rápido) ou 150 ms
            // atrás do relógio do PC — nenhum áudio real é descartado.
            void RealArrived()
            {
                long now = Stopwatch.GetTimestamp();
                lastRealTicks = now;
                long diff = emitted - Expected(now);
                if (diff > NativeRate / 5 || -diff > NativeRate * 3 / 20)
                {
                    refTicks = now - emitted * Stopwatch.Frequency / NativeRate;
                    Interlocked.Increment(ref realigns);
                }
            }

            // Leva a última amostra real até zero em 5 ms. Devolve os quadros emitidos.
            int FadeOut()
            {
                if (lastL == 0 && lastR == 0) return 0;
                int n = NativeRate / 200;
                for (int i = 1; i <= n; i++) Emit(lastL * (n - i) / n, lastR * (n - i) / n);
                lastL = lastR = 0;
                return n;
            }

            // Silêncio só quando realmente faltam dados: nenhum pacote real há 80 ms E o fluxo
            // está mais de 60 ms atrás do relógio. Preenche a diferença menos 20 ms.
            void FillSilence()
            {
                if (NativeRate <= 0) return;
                long now = Stopwatch.GetTimestamp();
                long freq = Stopwatch.Frequency;
                if ((now - lastRealTicks) * 1000 < 80 * freq) return;
                long deficit = Expected(now) - emitted;
                if (deficit * 1000 < 60L * NativeRate) return;
                long frames = deficit - NativeRate / 50;
                if (frames > NativeRate / 2)
                {
                    // Atraso grande (reabertura demorada): manda no máximo 0,5 s e realinha o resto.
                    frames = NativeRate / 2;
                    refTicks = now - (emitted + frames + NativeRate / 50) * freq / NativeRate;
                }
                Interlocked.Increment(ref silenceFills);
                Interlocked.Add(ref silenceFrames, frames);
                fadeIn = NativeRate / 200;
                if (frames > fadeIn) frames -= FadeOut();
                for (long i = 0; i < frames && !stop; i++) Emit(0, 0);
            }

            static void Check(int hr) { if (hr < 0) Marshal.ThrowExceptionForHR(hr); }

            static string Describe(Exception ex)
            {
                int hr = Marshal.GetHRForException(ex);
                if (hr == unchecked((int)0x88890004)) return L.J("a saída de som do PC foi desconectada", "the PC sound output was disconnected");
                if (hr == unchecked((int)0x80070490)) return L.J("nenhuma saída de som ativa no PC", "no active sound output on the PC");
                if (hr == unchecked((int)0x8889000A)) return L.J("a saída de som está em uso exclusivo por outro programa", "the sound output is in exclusive use by another program");
                if (hr == unchecked((int)0x88890008)) return L.J("formato de som do PC não suportado", "PC sound format not supported");
                if (ex is IOException) return ex.Message;
                return L.J("erro na captura do som (0x", "sound capture error (0x") + hr.ToString("X8") + ")";
            }
        }

        [Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioClient
        {
            [PreserveSig] int Initialize(int shareMode, int streamFlags, long bufferDuration, long periodicity, IntPtr format, IntPtr sessionGuid);
            [PreserveSig] int GetBufferSize(out uint frames);
            [PreserveSig] int GetStreamLatency(out long latency);
            [PreserveSig] int GetCurrentPadding(out uint frames);
            [PreserveSig] int IsFormatSupported(int shareMode, IntPtr format, out IntPtr closest);
            [PreserveSig] int GetMixFormat(out IntPtr format);
            [PreserveSig] int GetDevicePeriod(out long defaultPeriod, out long minimumPeriod);
            [PreserveSig] int Start();
            [PreserveSig] int Stop();
            [PreserveSig] int Reset();
            [PreserveSig] int SetEventHandle(IntPtr handle);
            [PreserveSig] int GetService(ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object service);
        }

        [Guid("C8ADBD64-E71E-48a0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioCaptureClient
        {
            [PreserveSig] int GetBuffer(out IntPtr data, out uint frames, out uint flags, out ulong devicePosition, out ulong qpcPosition);
            [PreserveSig] int ReleaseBuffer(uint frames);
            [PreserveSig] int GetNextPacketSize(out uint frames);
        }
    }

    // ---------------------------------------------------------------- Ícone e página do QR

    static class Logo
    {
        public static Bitmap Draw(int size, bool rounded)
        {
            var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);
                var rect = new RectangleF(0, 0, size, size);
                using (var brush = new LinearGradientBrush(rect, Color.FromArgb(93, 163, 255), Color.FromArgb(39, 118, 220), 45f))
                {
                    if (rounded)
                    {
                        using (var path = RoundedRect(rect, size * 0.24f)) g.FillPath(brush, path);
                    }
                    else g.FillRectangle(brush, rect);
                }
                float s = size;
                g.FillPolygon(Brushes.White, new[]
                {
                    new PointF(s * 0.37f, s * 0.27f),
                    new PointF(s * 0.37f, s * 0.73f),
                    new PointF(s * 0.76f, s * 0.50f)
                });
            }
            return bmp;
        }

        [DllImport("user32.dll")]
        static extern bool DestroyIcon(IntPtr icon);

        // O ícone de GetHicon não é liberado sozinho: devolve uma cópia que é.
        public static Icon AsIcon(int size)
        {
            using (var bmp = Draw(size, true))
            {
                IntPtr handle = bmp.GetHicon();
                try { using (var icon = Icon.FromHandle(handle)) return (Icon)icon.Clone(); }
                finally { DestroyIcon(handle); }
            }
        }

        static GraphicsPath RoundedRect(RectangleF r, float radius)
        {
            float d = radius * 2;
            var p = new GraphicsPath();
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }
    }

    // Grava o logo como .ico (16 a 256 px, PNG dentro do ICO) para o build usar como ícone do .exe.
    static class IconFile
    {
        public static void Write(string path)
        {
            int[] sizes = { 16, 24, 32, 48, 64, 128, 256 };
            var images = new List<byte[]>();
            foreach (int size in sizes)
                using (var bmp = Logo.Draw(size, true))
                using (var ms = new MemoryStream())
                {
                    bmp.Save(ms, ImageFormat.Png);
                    images.Add(ms.ToArray());
                }
            using (var w = new BinaryWriter(File.Create(path)))
            {
                w.Write((short)0); w.Write((short)1); w.Write((short)sizes.Length);
                int offset = 6 + 16 * sizes.Length;
                for (int i = 0; i < sizes.Length; i++)
                {
                    w.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
                    w.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
                    w.Write((byte)0); w.Write((byte)0);
                    w.Write((short)1); w.Write((short)32);
                    w.Write(images[i].Length); w.Write(offset);
                    offset += images[i].Length;
                }
                foreach (var img in images) w.Write(img);
            }
        }
    }

    // Desliga o(s) monitor(es) (modo de economia de energia do sinal de vídeo). O Windows liga
    // de novo sozinho com qualquer tecla ou movimento do mouse no PC, e também ao reiniciar.
    static class Display
    {
        const int HWND_BROADCAST = 0xFFFF, WM_SYSCOMMAND = 0x0112, SC_MONITORPOWER = 0xF170, MONITOR_OFF = 2;

        [DllImport("user32.dll")]
        static extern bool PostMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        public static void Off()
        {
            Journal.Add("info", L.J("Monitor desligado pelo celular", "Monitor turned off from the phone"));
            // Pequena espera para o toque no celular não coincidir com algum movimento residual do mouse.
            var t = new Thread(delegate ()
            {
                Thread.Sleep(600);
                PostMessage((IntPtr)HWND_BROADCAST, WM_SYSCOMMAND, (IntPtr)SC_MONITORPOWER, (IntPtr)MONITOR_OFF);
            }) { IsBackground = true };
            t.Start();
        }
    }

    static class QrPage
    {
        const string Template = @"<!DOCTYPE html>
<html lang=""pt-BR""><head><meta charset=""utf-8""><meta http-equiv=""refresh"" content=""20""><title>NexoPC - QR Code</title>
<link rel=""icon"" href=""/icon.png"">
<style>
body{margin:0;min-height:100vh;display:flex;align-items:center;justify-content:center;background:#0d0e12;color:#f3f3f6;font-family:'Segoe UI',sans-serif}
.wrap{text-align:center}
h1{margin:0 0 6px;font-size:26px}p.sub{color:#8a8f9c;margin:0 0 28px}
.cards{display:flex;gap:24px;justify-content:center;flex-wrap:wrap}
.box{background:#17191f;padding:28px 32px;border-radius:24px;width:300px}
.box h2{margin:0 0 4px;font-size:18px}.box p{margin:0 0 18px;color:#8a8f9c;font-size:13px;line-height:1.4}
.qr{background:#fff;padding:14px;border-radius:16px;display:inline-block;min-height:220px;min-width:220px}
.url{margin-top:16px;font-size:17px;font-weight:600;color:#65a7ff;user-select:all;word-break:break-all}
.off{padding:30px 10px;color:#8a8f9c;font-size:14px;line-height:1.5}
.code{color:#f3f3f6;font-size:20px;letter-spacing:2px}
small{display:block;margin-top:10px;color:#6c7180;font-size:12px}
</style></head><body><div class=""wrap"">
<h1>NexoPC</h1><p class=""sub"">Aponte a câmera do celular para o código</p>
<p class=""sub"">Digitou o endereço no celular? O código de 6 números é <b class=""code"">{{CODE}}</b></p>
<div class=""cards"">
<div class=""box""><h2>Wi-Fi de casa</h2><p>Com o celular no mesmo Wi-Fi deste PC.</p>
<div class=""qr"">{{QR1}}</div><div class=""url"">{{URL}}</div></div>
{{REMOTE}}
</div></div>
</body></html>";

        const string RemoteOn = @"<div class=""box""><h2>Fora de casa</h2><p>Em qualquer lugar (4G, outro Wi-Fi), com o app Tailscale ligado no celular.</p>
<div class=""qr"">{{QR2}}</div><div class=""url"">{{RURL}}</div>
<small>Se o MagicDNS estiver ativo, também funciona: http://{{NAME}}:{{PORT}}</small></div>";

        const string RemoteOff = @"<div class=""box""><h2>Fora de casa</h2><p>Acesso de qualquer lugar pelo Tailscale.</p>
<div class=""off"">O Tailscale não está conectado neste PC.<br>Instale em tailscale.com/download, entre na sua conta e recarregue esta página.</div></div>";

        static readonly string[][] English =
        {
            new[] { "lang=\"pt-BR\"", "lang=\"en\"" },
            new[] { "Aponte a câmera do celular para o código", "Point your phone camera at the code" },
            new[] { "Digitou o endereço no celular? O código de 6 números é", "Typed the address on the phone? The 6-digit code is" },
            new[] { "Wi-Fi de casa", "Home Wi-Fi" },
            new[] { "Com o celular no mesmo Wi-Fi deste PC.", "With the phone on the same Wi-Fi as this PC." },
            new[] { "Fora de casa", "Away from home" },
            new[] { "Em qualquer lugar (4G, outro Wi-Fi), com o app Tailscale ligado no celular.", "Anywhere (4G, another Wi-Fi), with the Tailscale app on the phone." },
            new[] { "Se o MagicDNS estiver ativo, também funciona:", "If MagicDNS is on, this also works:" },
            new[] { "Acesso de qualquer lugar pelo Tailscale.", "Access from anywhere with Tailscale." },
            new[] { "O Tailscale não está conectado neste PC.<br>Instale em tailscale.com/download, entre na sua conta e recarregue esta página.", "Tailscale is not connected on this PC.<br>Install it from tailscale.com/download, sign in and reload this page." },
        };

        public static string Html(string url, string remoteUrl)
        {
            string remote = remoteUrl != null
                ? RemoteOn.Replace("{{NAME}}", Environment.MachineName.ToLowerInvariant()).Replace("{{PORT}}", Program.Port.ToString())
                : RemoteOff;
            string page = Template;
            if (L.En)
            {
                foreach (var p in English) { page = page.Replace(p[0], p[1]); remote = remote.Replace(p[0], p[1]); }
            }
            return page.Replace("{{REMOTE}}", remote).Replace("{{URL}}", url).Replace("{{RURL}}", remoteUrl ?? "")
                .Replace("{{CODE}}", Pairing.PrettyCode)
                .Replace("{{QR1}}", Svg(Pairing.Link(url))).Replace("{{QR2}}", Svg(Pairing.Link(remoteUrl) ?? ""));
        }

        // Desenhado aqui: a página não depende de internet nem carrega código de outro site.
        static string Svg(string text)
        {
            var m = QrCode.Encode(text);
            int size = m.GetLength(0);
            var d = new StringBuilder();
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                    if (m[y, x]) d.Append('M').Append(x).Append(' ').Append(y).Append("h1v1h-1z");
            return "<svg width=\"220\" height=\"220\" viewBox=\"0 0 " + size + " " + size + "\" shape-rendering=\"crispEdges\"><path d=\"" + d + "\"/></svg>";
        }
    }
}
