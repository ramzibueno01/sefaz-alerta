using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Media;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace SefazAlertaPC
{
    static class Program
    {
        public const string AppName = "Alerta SEFAZ PC";
        public const string PortalUrl =
            "https://www.nfe.fazenda.gov.br/portal/disponibilidade.aspx?AspxAutoDetectCookieSupport=1";

        public const string MutexName = "SefazAlertaPC_Mutex_v1";
        public const string ShowEventName = "SefazAlertaPC_Show_v1";

        public static string DataDir
        {
            get
            {
                string dir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "SefazAlertaPC");
                Directory.CreateDirectory(dir);
                return dir;
            }
        }

        public static void Log(string message)
        {
            try
            {
                string file = Path.Combine(DataDir, "app.log");
                FileInfo fi = new FileInfo(file);
                if (fi.Exists && fi.Length > 1024 * 1024) fi.Delete();
                File.AppendAllText(
                    file,
                    DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + message + Environment.NewLine,
                    Encoding.UTF8);
            }
            catch { }
        }

        [STAThread]
        static int Main(string[] args)
        {
            ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072; // TLS 1.2
            ServicePointManager.Expect100Continue = false;

            if (args.Any(a => string.Equals(a, "--check", StringComparison.OrdinalIgnoreCase)))
                return CheckOnce();

            bool created;
            using (Mutex mutex = new Mutex(true, MutexName, out created))
            {
                if (!created)
                {
                    // Ja existe uma instancia: pede para ela mostrar o gadget.
                    try { EventWaitHandle.OpenExisting(ShowEventName).Set(); }
                    catch { }
                    return 0;
                }

                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                using (App app = new App())
                {
                    Application.Run(app);
                }
            }
            return 0;
        }

        /// <summary>Modo diagnostico: consulta uma vez, grava lastcheck.txt e sai.</summary>
        static int CheckOnce()
        {
            try
            {
                SefazStatus status = Portal.Fetch();
                StringBuilder sb = new StringBuilder();
                sb.AppendLine("ok=true");
                sb.AppendLine("fetchedAt=" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
                sb.AppendLine("updatedAt=" + (status.UpdatedAt ?? "?"));
                sb.AppendLine("providers=" + status.Providers.Count);

                List<string> problems = new List<string>();
                foreach (KeyValuePair<string, Dictionary<string, string>> p in status.Providers)
                {
                    foreach (string svc in Portal.ServiceKeys)
                    {
                        string v;
                        if (p.Value.TryGetValue(svc, out v) && (v == "down" || v == "warn"))
                            problems.Add(p.Key + ":" + svc + "=" + v);
                    }
                }
                sb.AppendLine("problems=" + problems.Count);
                foreach (string p in problems) sb.AppendLine("  " + p);

                File.WriteAllText(Path.Combine(DataDir, "lastcheck.txt"), sb.ToString(), Encoding.UTF8);
                return 0;
            }
            catch (Exception ex)
            {
                File.WriteAllText(
                    Path.Combine(DataDir, "lastcheck.txt"),
                    "ok=false" + Environment.NewLine + "error=" + ex.Message + Environment.NewLine + ex,
                    Encoding.UTF8);
                return 1;
            }
        }
    }

    class SefazStatus
    {
        public Dictionary<string, Dictionary<string, string>> Providers =
            new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);

        /// <summary>Carimbo do portal, no formato dd/MM/yyyy HH:mm:ss.</summary>
        public string UpdatedAt;
    }

    static class Portal
    {
        public static readonly string[] ServiceKeys = new string[]
        {
            "autorizacao",
            "retornoAutorizacao",
            "inutilizacao",
            "consultaProtocolo",
            "statusServico",
            "consultaCadastro",
            "recebimentoEvento"
        };

        static readonly Dictionary<string, string> Labels = new Dictionary<string, string>
        {
            { "autorizacao", "Autorização" },
            { "retornoAutorizacao", "Retorno Autorização" },
            { "inutilizacao", "Inutilização" },
            { "consultaProtocolo", "Consulta Protocolo" },
            { "statusServico", "Status Serviço" },
            { "consultaCadastro", "Consulta Cadastro" },
            { "recebimentoEvento", "Recepção Evento" }
        };

        static readonly Dictionary<string, string> Columns = new Dictionary<string, string>
        {
            { "autorizacao4", "autorizacao" },
            { "retornoautorizacao4", "retornoAutorizacao" },
            { "inutilizacao4", "inutilizacao" },
            { "consultaprotocolo4", "consultaProtocolo" },
            { "statusservico4", "statusServico" },
            { "tempomedio", "tempoMedio" },
            { "consultacadastro4", "consultaCadastro" },
            { "recepcaoevento4", "recebimentoEvento" }
        };

        public static string Label(string key)
        {
            string value;
            return Labels.TryGetValue(key, out value) ? value : key;
        }

        static readonly Regex TableRx = new Regex(
            "id=\"ctl00_ContentPlaceHolder1_gdvDisponibilidade2\"[\\s\\S]*?</table>",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly Regex RowRx = new Regex("<tr[^>]*>([\\s\\S]*?)</tr>", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly Regex HeadRx = new Regex("<th[^>]*>([\\s\\S]*?)</th>", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly Regex CellRx = new Regex("<td[^>]*>([\\s\\S]*?)</td>", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly Regex TagRx = new Regex("<[^>]*>", RegexOptions.Compiled);
        static readonly Regex SpaceRx = new Regex("\\s+", RegexOptions.Compiled);
        static readonly Regex NonAlnumRx = new Regex("[^a-z0-9]", RegexOptions.Compiled);
        static readonly Regex UfRx = new Regex("^[A-Z]{2,6}(-[A-Z]{2})?$", RegexOptions.Compiled);
        static readonly Regex NumberRx = new Regex("^\\d+([.,]\\d+)?$", RegexOptions.Compiled);
        static readonly Regex StampRx = new Regex(
            "ltima\\s+verifica[^:]*:\\s*(\\d{2}/\\d{2}/\\d{4}\\s+\\d{2}:\\d{2}:\\d{2})",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly Regex TimeRx = new Regex("(\\d{2}:\\d{2})", RegexOptions.Compiled);

        public static SefazStatus Fetch()
        {
            HttpWebRequest request = (HttpWebRequest)WebRequest.Create(Program.PortalUrl);
            request.UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) SefazAlertaPC/1.0";
            request.Accept = "text/html,application/xhtml+xml,*/*";
            request.Headers["Cookie"] = "AspxAutoDetectCookieSupport=1";
            request.Timeout = 30000;
            request.ReadWriteTimeout = 30000;
            request.KeepAlive = false;
            request.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;

            using (HttpWebResponse response = (HttpWebResponse)request.GetResponse())
            {
                if ((int)response.StatusCode != 200)
                    throw new Exception("Portal da SEFAZ respondeu HTTP " + (int)response.StatusCode + ".");

                Encoding encoding = Encoding.UTF8;
                if (!string.IsNullOrEmpty(response.CharacterSet))
                {
                    try { encoding = Encoding.GetEncoding(response.CharacterSet); }
                    catch { }
                }

                using (StreamReader reader = new StreamReader(response.GetResponseStream(), encoding))
                {
                    return Parse(reader.ReadToEnd());
                }
            }
        }

        public static SefazStatus Parse(string html)
        {
            Match table = TableRx.Match(html);
            if (!table.Success)
                throw new Exception("Tabela de disponibilidade não encontrada no HTML do portal.");

            MatchCollection rows = RowRx.Matches(table.Value);
            if (rows.Count < 2)
                throw new Exception("Tabela de disponibilidade sem linhas de dados.");

            MatchCollection headers = HeadRx.Matches(rows[0].Groups[1].Value);
            string[] columns = new string[headers.Count];
            bool hasStatusColumn = false;

            for (int i = 0; i < headers.Count; i++)
            {
                string key;
                Columns.TryGetValue(Norm(Clean(headers[i].Groups[1].Value)), out key);
                columns[i] = key;
                if (key == "statusServico") hasStatusColumn = true;
            }
            if (!hasStatusColumn)
                throw new Exception("Coluna \"Status Serviço\" não encontrada.");

            SefazStatus status = new SefazStatus();

            for (int r = 1; r < rows.Count; r++)
            {
                MatchCollection cells = CellRx.Matches(rows[r].Groups[1].Value);
                if (cells.Count < 2) continue;

                string uf = Clean(cells[0].Groups[1].Value).ToUpperInvariant();
                if (!UfRx.IsMatch(uf)) continue;

                Dictionary<string, string> entry = new Dictionary<string, string>();
                for (int c = 0; c < columns.Length && c < cells.Count; c++)
                {
                    string key = columns[c];
                    if (key == null) continue;
                    string raw = cells[c].Groups[1].Value;

                    if (key == "tempoMedio")
                    {
                        string time = Clean(raw);
                        entry[key] = NumberRx.IsMatch(time) ? time.Replace(',', '.') : "";
                        continue;
                    }
                    entry[key] = CellState(raw);
                }
                status.Providers[uf] = entry;
            }

            if (status.Providers.Count == 0)
                throw new Exception("Nenhum autorizador extraído da tabela de disponibilidade.");

            string decoded = SpaceRx.Replace(WebUtility.HtmlDecode(html), " ");
            Match stamp = StampRx.Match(decoded);
            status.UpdatedAt = stamp.Success ? stamp.Groups[1].Value : null;
            return status;
        }

        public static string TimeFromStamp(string stamp)
        {
            if (!string.IsNullOrEmpty(stamp))
            {
                Match m = TimeRx.Match(stamp);
                if (m.Success) return m.Groups[1].Value;
            }
            return DateTime.Now.ToString("HH:mm");
        }

        static string CellState(string cell)
        {
            if (cell.IndexOf("bola_verde", StringComparison.OrdinalIgnoreCase) >= 0) return "ok";
            if (cell.IndexOf("bola_amarela", StringComparison.OrdinalIgnoreCase) >= 0) return "warn";
            if (cell.IndexOf("bola_vermelho", StringComparison.OrdinalIgnoreCase) >= 0) return "down";
            return "na";
        }

        static string Clean(string html)
        {
            string text = TagRx.Replace(html, " ");
            text = WebUtility.HtmlDecode(text);
            return SpaceRx.Replace(text, " ").Trim();
        }

        static string Norm(string text)
        {
            string decomposed = text.Normalize(NormalizationForm.FormD);
            StringBuilder sb = new StringBuilder(decomposed.Length);
            foreach (char ch in decomposed)
                if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark)
                    sb.Append(ch);
            return NonAlnumRx.Replace(sb.ToString().ToLowerInvariant(), "");
        }
    }

    class SvcState
    {
        public string Uf;
        public string Service;
        public string State;
        public DateTime SinceUtc;
        public DateTime? LastAlertUtc;
    }

    class Store
    {
        public Dictionary<string, SvcState> Map = new Dictionary<string, SvcState>(StringComparer.Ordinal);
        public bool Loaded;
        public bool Dirty;

        string path;

        public static Store Load()
        {
            Store store = new Store();
            store.path = Path.Combine(Program.DataDir, "state.txt");
            try
            {
                if (!File.Exists(store.path)) return store;

                DateTime now = DateTime.UtcNow;
                foreach (string line in File.ReadAllLines(store.path, Encoding.UTF8))
                {
                    if (string.IsNullOrWhiteSpace(line) || line.StartsWith("v1")) continue;
                    string[] parts = line.Split('|');
                    if (parts.Length < 5) continue;

                    SvcState state = new SvcState();
                    state.Uf = parts[0];
                    state.Service = parts[1];
                    state.State = parts[2];
                    state.SinceUtc = ParseDate(parts[3], now);
                    if (parts[4].Length > 0) state.LastAlertUtc = ParseDate(parts[4], now);

                    store.Map[state.Uf + "|" + state.Service] = state;
                }
                store.Loaded = true;
            }
            catch (Exception ex)
            {
                Program.Log("Falha ao ler estado: " + ex.Message);
            }
            return store;
        }

        static DateTime ParseDate(string text, DateTime fallback)
        {
            DateTime value;
            if (DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out value))
                return value.ToUniversalTime();
            return fallback;
        }

        public void Save()
        {
            if (!Dirty) return;
            try
            {
                StringBuilder sb = new StringBuilder();
                sb.AppendLine("v1");
                foreach (SvcState state in Map.Values.OrderBy(x => x.Uf).ThenBy(x => x.Service))
                {
                    sb.Append(state.Uf).Append('|')
                      .Append(state.Service).Append('|')
                      .Append(state.State).Append('|')
                      .Append(state.SinceUtc.ToString("o", CultureInfo.InvariantCulture)).Append('|')
                      .Append(state.LastAlertUtc.HasValue
                          ? state.LastAlertUtc.Value.ToString("o", CultureInfo.InvariantCulture)
                          : "")
                      .AppendLine();
                }

                string tmp = path + ".tmp";
                File.WriteAllText(tmp, sb.ToString(), Encoding.UTF8);
                try
                {
                    if (File.Exists(path)) File.Replace(tmp, path, null);
                    else File.Move(tmp, path);
                }
                catch
                {
                    File.Copy(tmp, path, true);
                    File.Delete(tmp);
                }
                Dirty = false;
            }
            catch (Exception ex)
            {
                Program.Log("Falha ao salvar estado: " + ex.Message);
            }
        }
    }

    class Config
    {
        public int IntervalMinutes = 5;
        public string[] Ufs = new string[0];
        public bool NotifyDown = true;
        public bool NotifyUp = true;
        public bool ShowGadget = true;
        public bool ShowOnAlert = true;
        public bool Autostart = true;
        public bool HasPosition = false;
        public int PosX = 0;
        public int PosY = 0;
        public bool IsNew = false;

        static string FilePath { get { return Path.Combine(Program.DataDir, "config.txt"); } }

        public static Config Load()
        {
            Config config = new Config();
            try
            {
                if (!File.Exists(FilePath))
                {
                    config.IsNew = true;
                    return config;
                }

                foreach (string line in File.ReadAllLines(FilePath, Encoding.UTF8))
                {
                    int index = line.IndexOf('=');
                    if (index <= 0) continue;
                    string key = line.Substring(0, index).Trim();
                    string value = line.Substring(index + 1).Trim();

                    switch (key)
                    {
                        case "interval":
                            int minutes;
                            if (int.TryParse(value, out minutes))
                                config.IntervalMinutes = Math.Max(1, Math.Min(120, minutes));
                            break;
                        case "ufs":
                            config.Ufs = ParseUfs(value);
                            break;
                        case "notifyDown": config.NotifyDown = value != "0"; break;
                        case "notifyUp": config.NotifyUp = value != "0"; break;
                        case "showGadget": config.ShowGadget = value != "0"; break;
                        case "showOnAlert": config.ShowOnAlert = value != "0"; break;
                        case "autostart": config.Autostart = value != "0"; break;
                        case "posX":
                            int x;
                            if (int.TryParse(value, out x)) { config.PosX = x; config.HasPosition = true; }
                            break;
                        case "posY":
                            int y;
                            if (int.TryParse(value, out y)) { config.PosY = y; config.HasPosition = true; }
                            break;
                    }
                }
            }
            catch (Exception ex)
            {
                Program.Log("Falha ao ler config: " + ex.Message);
            }
            return config;
        }

        public static string[] ParseUfs(string text)
        {
            if (string.IsNullOrEmpty(text)) return new string[0];

            string[] parts = text.Split(
                new char[] { ',', ';', ' ', '\t' },
                StringSplitOptions.RemoveEmptyEntries);

            List<string> list = new List<string>();
            foreach (string part in parts)
            {
                string uf = part.Trim().ToUpperInvariant();
                if (Regex.IsMatch(uf, "^[A-Z]{2,6}(-[A-Z]{2})?$") && !list.Contains(uf))
                    list.Add(uf);
            }
            return list.ToArray();
        }

        public void Save()
        {
            try
            {
                StringBuilder sb = new StringBuilder();
                sb.AppendLine("interval=" + IntervalMinutes);
                sb.AppendLine("ufs=" + string.Join(",", Ufs));
                sb.AppendLine("notifyDown=" + (NotifyDown ? "1" : "0"));
                sb.AppendLine("notifyUp=" + (NotifyUp ? "1" : "0"));
                sb.AppendLine("showGadget=" + (ShowGadget ? "1" : "0"));
                sb.AppendLine("showOnAlert=" + (ShowOnAlert ? "1" : "0"));
                sb.AppendLine("autostart=" + (Autostart ? "1" : "0"));
                sb.AppendLine("posX=" + PosX);
                sb.AppendLine("posY=" + PosY);
                File.WriteAllText(FilePath, sb.ToString(), Encoding.UTF8);
            }
            catch (Exception ex)
            {
                Program.Log("Falha ao salvar config: " + ex.Message);
            }
        }
    }

    static class Startup
    {
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string ValueName = "SefazAlertaPC";

        public static void Apply(bool enabled)
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunKey, true))
                {
                    if (key == null) return;
                    if (enabled)
                        key.SetValue(ValueName, "\"" + Application.ExecutablePath + "\"");
                    else
                        key.DeleteValue(ValueName, false);
                }
            }
            catch (Exception ex)
            {
                Program.Log("Falha ao configurar início automático: " + ex.Message);
            }
        }
    }

    static class Icons
    {
        static readonly Dictionary<string, Icon> Cache = new Dictionary<string, Icon>();

        public static Icon Get(Color color)
        {
            string key = color.ToArgb().ToString();
            Icon icon;
            if (Cache.TryGetValue(key, out icon)) return icon;

            using (Bitmap bmp = new Bitmap(32, 32))
            {
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.Clear(Color.Transparent);
                    using (SolidBrush brush = new SolidBrush(color))
                        g.FillEllipse(brush, 2, 2, 28, 28);
                    using (Pen pen = new Pen(Color.FromArgb(70, Color.Black), 1f))
                        g.DrawEllipse(pen, 2, 2, 28, 28);
                    using (Font font = new Font("Segoe UI", 17f, FontStyle.Bold, GraphicsUnit.Pixel))
                    {
                        StringFormat format = new StringFormat();
                        format.Alignment = StringAlignment.Center;
                        format.LineAlignment = StringAlignment.Center;
                        g.DrawString("S", font, Brushes.White, new RectangleF(2, 2, 28, 28), format);
                    }
                }
                icon = Icon.FromHandle(bmp.GetHicon());
            }
            Cache[key] = icon;
            return icon;
        }
    }

    class Change
    {
        public string Kind;
        public string Uf;
        public string Service;
        public string From;
        public string To;
        public DateTime SinceUtc;
    }

    class App : ApplicationContext
    {
        readonly Config cfg;
        readonly Store store;

        NotifyIcon tray;
        ContextMenuStrip menu;
        ToolStripMenuItem miStatus;
        ToolStripMenuItem miShow;
        ToolStripMenuItem miAuto;
        ToolStripMenuItem miDown;
        ToolStripMenuItem miUp;
        ToolStripMenuItem miOnAlert;
        readonly Dictionary<int, ToolStripMenuItem> miIntervals = new Dictionary<int, ToolStripMenuItem>();

        System.Windows.Forms.Timer timer;
        GadgetForm gadget;
        EventWaitHandle stopEvent;

        volatile bool checking;
        int errorCount;
        DateTime lastErrorNotifyUtc = DateTime.MinValue;

        string lastSummary = "Consultando o portal...";
        string lastProblems = "";
        string lastTime = "--:--";
        string lastFooter;
        Color lastColor = Color.Gray;

        public App()
        {
            cfg = Config.Load();
            store = Store.Load();

            BuildMenu();
            BuildTray();

            gadget = new GadgetForm(this);
            gadget.CreateControl(); // garante BeginInvoke mesmo com o gadget oculto
            gadget.AttachMenu(menu);

            lastFooter = "Alibem · atualiza a cada " + cfg.IntervalMinutes + " min · duplo clique abre o portal";
            gadget.SetFooter(lastFooter);
            if (cfg.ShowGadget) ShowGadget();

            Startup.Apply(cfg.Autostart);

            timer = new System.Windows.Forms.Timer();
            timer.Interval = cfg.IntervalMinutes * 60000;
            timer.Tick += delegate { CheckNow(false); };
            timer.Start();

            ListenForShow();
            SyncMenu();
            CheckNow(false);
        }

        public void RememberPosition(int x, int y)
        {
            cfg.PosX = x;
            cfg.PosY = y;
            cfg.HasPosition = true;
            cfg.Save();
        }

        public void OpenPortal()
        {
            try { System.Diagnostics.Process.Start(Program.PortalUrl); }
            catch (Exception ex) { Program.Log("Falha ao abrir portal: " + ex.Message); }
        }

        void BuildTray()
        {
            tray = new NotifyIcon();
            tray.Icon = Icons.Get(Color.Gray);
            tray.Text = "SEFAZ NF-e · verificando...";
            tray.Visible = true;
            tray.ContextMenuStrip = menu;
            tray.BalloonTipClicked += delegate { OpenPortal(); };
            tray.DoubleClick += delegate
            {
                cfg.ShowGadget = true;
                ShowGadget();
                SyncMenu();
            };
        }

        void BuildMenu()
        {
            menu = new ContextMenuStrip();
            menu.ShowImageMargin = false;

            miStatus = new ToolStripMenuItem("Consultando...");
            miStatus.Enabled = false;
            menu.Items.Add(miStatus);
            menu.Items.Add(new ToolStripSeparator());

            ToolStripMenuItem miCheck = new ToolStripMenuItem("Verificar agora");
            miCheck.Click += delegate { CheckNow(true); };
            menu.Items.Add(miCheck);

            ToolStripMenuItem miOpen = new ToolStripMenuItem("Abrir portal da SEFAZ");
            miOpen.Click += delegate { OpenPortal(); };
            menu.Items.Add(miOpen);
            menu.Items.Add(new ToolStripSeparator());

            miShow = new ToolStripMenuItem("Mostrar gadget");
            miShow.Click += delegate
            {
                cfg.ShowGadget = !cfg.ShowGadget;
                if (cfg.ShowGadget) ShowGadget(); else gadget.Hide();
                cfg.Save();
                SyncMenu();
            };
            menu.Items.Add(miShow);

            ToolStripMenuItem miInterval = new ToolStripMenuItem("Verificar a cada");
            int[] options = new int[] { 3, 5, 10, 15, 30 };
            foreach (int option in options)
            {
                int minutes = option;
                ToolStripMenuItem item = new ToolStripMenuItem(minutes + " minutos");
                item.Click += delegate { SetInterval(minutes); };
                miIntervals[minutes] = item;
                miInterval.DropDownItems.Add(item);
            }
            menu.Items.Add(miInterval);

            ToolStripMenuItem miUfs = new ToolStripMenuItem("UFs monitoradas...");
            miUfs.Click += delegate { EditUfs(); };
            menu.Items.Add(miUfs);

            miDown = new ToolStripMenuItem("Alertar quedas");
            miDown.Click += delegate { cfg.NotifyDown = !cfg.NotifyDown; cfg.Save(); SyncMenu(); };
            menu.Items.Add(miDown);

            miUp = new ToolStripMenuItem("Alertar normalizações");
            miUp.Click += delegate { cfg.NotifyUp = !cfg.NotifyUp; cfg.Save(); SyncMenu(); };
            menu.Items.Add(miUp);

            miOnAlert = new ToolStripMenuItem("Mostrar gadget ao alertar");
            miOnAlert.Click += delegate { cfg.ShowOnAlert = !cfg.ShowOnAlert; cfg.Save(); SyncMenu(); };
            menu.Items.Add(miOnAlert);
            menu.Items.Add(new ToolStripSeparator());

            miAuto = new ToolStripMenuItem("Iniciar com o Windows");
            miAuto.Click += delegate
            {
                cfg.Autostart = !cfg.Autostart;
                Startup.Apply(cfg.Autostart);
                cfg.Save();
                SyncMenu();
            };
            menu.Items.Add(miAuto);

            ToolStripMenuItem miTest = new ToolStripMenuItem("Testar notificação");
            miTest.Click += delegate
            {
                Notify(
                    "Teste — Alerta SEFAZ PC",
                    "Se você está vendo esta mensagem, as notificações estão funcionando.",
                    ToolTipIcon.Info,
                    true);
            };
            menu.Items.Add(miTest);

            menu.Items.Add(new ToolStripSeparator());
            ToolStripMenuItem miExit = new ToolStripMenuItem("Sair");
            miExit.Click += delegate { ExitApp(); };
            menu.Items.Add(miExit);
        }

        void SyncMenu()
        {
            if (miShow != null) miShow.Checked = cfg.ShowGadget;
            if (miAuto != null) miAuto.Checked = cfg.Autostart;
            if (miDown != null) miDown.Checked = cfg.NotifyDown;
            if (miUp != null) miUp.Checked = cfg.NotifyUp;
            if (miOnAlert != null) miOnAlert.Checked = cfg.ShowOnAlert;
            foreach (KeyValuePair<int, ToolStripMenuItem> pair in miIntervals)
                pair.Value.Checked = pair.Key == cfg.IntervalMinutes;
            if (miStatus != null) miStatus.Text = lastSummary;
        }

        void SetInterval(int minutes)
        {
            cfg.IntervalMinutes = minutes;
            cfg.Save();
            timer.Stop();
            timer.Interval = minutes * 60000;
            timer.Start();

            lastFooter = "Alibem · atualiza a cada " + minutes + " min · duplo clique abre o portal";
            gadget.SetFooter(lastFooter);
            SyncMenu();
        }

        void EditUfs()
        {
            string current = string.Join(", ", cfg.Ufs);
            string text = PromptForm.Ask(
                "UFs monitoradas",
                "Informe as UFs separadas por vírgula.\r\nDeixe vazio para monitorar todas.",
                current);
            if (text == null) return;

            string[] ufs = Config.ParseUfs(text);
            if (text.Trim().Length > 0 && ufs.Length == 0)
            {
                MessageBox.Show(
                    "Não entendi as UFs. Use siglas como BA, SP, RS ou deixe vazio.",
                    Program.AppName,
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
                return;
            }

            cfg.Ufs = ufs;
            cfg.Save();
            SyncMenu();
            Notify(
                "Filtro atualizado",
                ufs.Length == 0 ? "Monitorando todas as UFs." : "Monitorando: " + string.Join(", ", ufs),
                ToolTipIcon.Info,
                false);
            CheckNow(false);
        }

        void CheckNow(bool manual)
        {
            if (checking)
            {
                if (manual)
                    Notify("Verificação em andamento", "Aguarde a consulta atual terminar.", ToolTipIcon.Info, false);
                return;
            }

            checking = true;
            if (manual) gadget.SetChecking();

            ThreadPool.QueueUserWorkItem(delegate
            {
                SefazStatus status = null;
                Exception error = null;
                try { status = Portal.Fetch(); }
                catch (Exception ex) { error = ex; }

                Post(delegate
                {
                    checking = false;
                    if (error != null) HandleError(error, manual);
                    else HandleStatus(status, manual);
                });
            });
        }

        void Post(MethodInvoker action)
        {
            try { gadget.BeginInvoke(action); }
            catch
            {
                try { action(); }
                catch { }
            }
        }

        void HandleStatus(SefazStatus status, bool manual)
        {
            errorCount = 0;
            DateTime now = DateTime.UtcNow;
            List<Change> changes = new List<Change>();
            bool seeded = false;

            if (!store.Loaded)
            {
                Seed(status, now);
                store.Loaded = true;
                store.Dirty = true;
                seeded = true;
            }
            else
            {
                changes = Diff(status, now);
            }
            store.Save();

            UpdateView(status);

            if (seeded)
            {
                Notify(
                    "Monitorando a SEFAZ",
                    "Verificando a cada " + cfg.IntervalMinutes +
                    " min. Você será avisado quando houver queda ou normalização.",
                    ToolTipIcon.Info,
                    false);
            }
            else if (changes.Count > 0)
            {
                string title;
                string message;
                bool anyDown;
                BuildNotification(changes, out title, out message, out anyDown);

                if (cfg.ShowOnAlert && !gadget.Visible)
                {
                    cfg.ShowGadget = true;
                    ShowGadget();
                    SyncMenu();
                }
                Notify(title, message, anyDown ? ToolTipIcon.Warning : ToolTipIcon.Info, true);
                Program.Log(title + " | " + message.Replace(Environment.NewLine, " / "));
            }
            else if (manual)
            {
                Notify(
                    "Status SEFAZ " + lastTime,
                    lastSummary + Environment.NewLine + lastProblems,
                    ToolTipIcon.Info,
                    false);
            }
        }

        void HandleError(Exception error, bool manual)
        {
            errorCount++;
            Program.Log("Erro na consulta: " + error.Message);

            string summary = "Sem conexão com o portal" +
                (lastTime != "--:--" ? " (última leitura " + lastTime + ")" : "");
            gadget.SetError(summary);
            tray.Icon = Icons.Get(Color.Gray);
            tray.Text = "SEFAZ NF-e · sem conexão";
            miStatus.Text = "Status: sem conexão com o portal";
            miStatus.ForeColor = Color.Gray;

            bool due = manual
                || errorCount == 3
                || (errorCount > 3 && (DateTime.UtcNow - lastErrorNotifyUtc).TotalHours >= 1);

            if (due)
            {
                lastErrorNotifyUtc = DateTime.UtcNow;
                Notify(
                    "Sem conexão com o portal da SEFAZ",
                    errorCount == 1
                        ? "A consulta falhou: " + error.Message
                        : "Falha em " + errorCount + " tentativas seguidas. Último erro: " + error.Message,
                    ToolTipIcon.Warning,
                    true);
            }
        }

        void Seed(SefazStatus status, DateTime now)
        {
            store.Map.Clear();
            foreach (KeyValuePair<string, Dictionary<string, string>> provider in status.Providers)
            {
                foreach (string service in Portal.ServiceKeys)
                {
                    string value;
                    if (!provider.Value.TryGetValue(service, out value) || value == "na") continue;
                    SvcState state = new SvcState();
                    state.Uf = provider.Key;
                    state.Service = service;
                    state.State = value;
                    state.SinceUtc = now;
                    store.Map[state.Uf + "|" + state.Service] = state;
                }
            }
        }

        List<Change> Diff(SefazStatus status, DateTime now)
        {
            List<Change> changes = new List<Change>();
            HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);

            foreach (KeyValuePair<string, Dictionary<string, string>> provider in status.Providers)
            {
                bool monitored = cfg.Ufs.Length == 0 || cfg.Ufs.Contains(provider.Key);

                foreach (string service in Portal.ServiceKeys)
                {
                    string to;
                    if (!provider.Value.TryGetValue(service, out to) || to == "na") continue;

                    string key = provider.Key + "|" + service;
                    seen.Add(key);

                    SvcState state;
                    if (!store.Map.TryGetValue(key, out state))
                    {
                        state = new SvcState();
                        state.Uf = provider.Key;
                        state.Service = service;
                        state.State = to;
                        state.SinceUtc = now;
                        store.Map[key] = state;
                        store.Dirty = true;
                        continue;
                    }

                    if (state.State == to) continue;

                    // Só avisa o que interessa: ficou vermelho (queda) ou deixou
                    // de estar vermelho (voltou). Amarelo (instável) não notifica,
                    // para não avisar a cada verificação quando o portal alterna.
                    bool wentDown = to == "down";
                    bool cameBack = state.State == "down";

                    if ((wentDown || cameBack) && monitored)
                    {
                        bool enabled = wentDown ? cfg.NotifyDown : cfg.NotifyUp;
                        bool coolingDown = wentDown
                            && state.LastAlertUtc.HasValue
                            && (now - state.LastAlertUtc.Value).TotalMinutes < 10;

                        if (enabled && !coolingDown)
                        {
                            Change change = new Change();
                            change.Kind = wentDown ? "queda" : "recuperado";
                            change.Uf = provider.Key;
                            change.Service = service;
                            change.From = state.State;
                            change.To = to;
                            change.SinceUtc = state.SinceUtc;
                            changes.Add(change);

                            if (wentDown) state.LastAlertUtc = now;
                        }
                    }

                    state.State = to;
                    state.SinceUtc = now;
                    store.Dirty = true;
                }
            }

            List<string> stale = store.Map.Keys.Where(k => !seen.Contains(k)).ToList();
            foreach (string key in stale)
            {
                store.Map.Remove(key);
                store.Dirty = true;
            }

            return changes;
        }

        static int Rank(string state)
        {
            if (state == "ok") return 0;
            if (state == "warn") return 1;
            if (state == "down") return 2;
            return -1;
        }

        void UpdateView(SefazStatus status)
        {
            List<string> problemLines = new List<string>();
            List<string> downUfs = new List<string>();
            List<string> warnUfs = new List<string>();
            List<string> contUfs = new List<string>();
            int downCount = 0;
            int warnCount = 0;

            foreach (string uf in status.Providers.Keys.OrderBy(x => x))
            {
                Dictionary<string, string> provider = status.Providers[uf];
                List<string> downs = new List<string>();
                List<string> warns = new List<string>();
                bool contingencia = false;

                foreach (string service in Portal.ServiceKeys)
                {
                    string value;
                    if (!provider.TryGetValue(service, out value)) continue;
                    if (value == "down")
                    {
                        downs.Add(Portal.Label(service));
                        downCount++;
                        if (service == "autorizacao") contingencia = true;
                    }
                    else if (value == "warn") { warns.Add(Portal.Label(service)); warnCount++; }
                }

                if (downs.Count > 0)
                {
                    downUfs.Add(uf);
                    if (contingencia) contUfs.Add(uf);
                    problemLines.Add(uf + ": " + string.Join(", ", downs.ToArray()) +
                        (contingencia ? " — contingência" : ""));
                }
                else if (warns.Count > 0)
                {
                    warnUfs.Add(uf);
                    problemLines.Add(uf + ": " + string.Join(", ", warns.ToArray()) + " (instável)");
                }
            }

            Color color;
            string summary;

            if (downCount > 0)
            {
                string ufs = string.Join(", ", downUfs.Take(3).ToArray());
                if (downUfs.Count > 3) ufs += " +" + (downUfs.Count - 3);

                string prefix;
                if (contUfs.Count == 0)
                {
                    prefix = "● " + ufs;
                }
                else
                {
                    prefix = "● Contingência: " + string.Join(", ", contUfs.Take(2).ToArray());
                    if (contUfs.Count > 2) prefix += " +" + (contUfs.Count - 2);
                }

                summary = prefix + " · " + downCount +
                    (downCount == 1 ? " serviço fora do ar" : " serviços fora do ar");
                color = Color.FromArgb(255, 71, 87);
            }
            else if (warnCount > 0)
            {
                string ufs = string.Join(", ", warnUfs.Take(3).ToArray());
                if (warnUfs.Count > 3) ufs += " +" + (warnUfs.Count - 3);
                summary = "● " + ufs + " · " + warnCount +
                    (warnCount == 1 ? " serviço instável" : " serviços instáveis");
                color = Color.FromArgb(255, 193, 72);
            }
            else
            {
                summary = "● Todos os serviços operando";
                color = Color.FromArgb(46, 213, 115);
            }

            string problems = problemLines.Count == 0
                ? status.Providers.Count + " autorizadores verificados. Nenhum ponto de atenção."
                : string.Join(Environment.NewLine, problemLines.ToArray());

            lastSummary = summary;
            lastProblems = problems;
            lastTime = Portal.TimeFromStamp(status.UpdatedAt);
            lastColor = color;

            gadget.SetStatus(summary, color, problems, lastTime, lastFooter);

            tray.Icon = Icons.Get(color);
            string tip = "SEFAZ NF-e · " + summary.Replace("● ", "");
            tray.Text = tip.Length > 63 ? tip.Substring(0, 60) + "..." : tip;

            miStatus.Text = "Status: " + summary.Replace("● ", "");
            miStatus.ForeColor = color;
        }

        void BuildNotification(List<Change> changes, out string title, out string message, out bool anyDown)
        {
            List<Change> downs = changes.Where(c => c.Kind == "queda").ToList();
            List<Change> ups = changes.Where(c => c.Kind == "recuperado").ToList();
            List<Change> contDown = downs.Where(c => c.Service == "autorizacao").ToList();
            List<Change> contUp = ups.Where(c => c.Service == "autorizacao").ToList();

            List<string> lines = new List<string>();
            foreach (Change change in downs)
                lines.Add(change.Uf + " · " + Portal.Label(change.Service) + ": FORA DO AR" +
                    (change.Service == "autorizacao" ? " — em contingência" : ""));
            foreach (Change change in ups)
            {
                string duration = FormatDuration(change.SinceUtc, DateTime.UtcNow);
                lines.Add(change.Uf + " · " + Portal.Label(change.Service) + ": normalizado" +
                    (change.Service == "autorizacao" ? " — saiu da contingência" : "") +
                    (duration != null ? " (ficou " + duration + " fora)" : ""));
            }

            if (contDown.Count > 0)
            {
                List<string> ufs = contDown.Select(c => c.Uf).Distinct().ToList();
                title = ufs.Count == 1
                    ? "SEFAZ " + ufs[0] + " em contingência"
                    : "SEFAZ: contingência em " + JoinUfs(ufs);
            }
            else if (downs.Count > 0)
            {
                List<string> ufs = downs.Select(c => c.Uf).Distinct().ToList();
                if (downs.Count == 1)
                    title = "SEFAZ " + ufs[0] + " fora do ar";
                else
                    title = "SEFAZ: " + downs.Count + " serviços fora do ar (" + JoinUfs(ufs) + ")";
            }
            else if (contUp.Count > 0)
            {
                List<string> ufs = contUp.Select(c => c.Uf).Distinct().ToList();
                title = ufs.Count == 1
                    ? "SEFAZ " + ufs[0] + " saiu da contingência"
                    : "SEFAZ: contingência encerrada em " + JoinUfs(ufs);
            }
            else if (ups.Count > 0)
            {
                title = ups.Count == 1
                    ? "SEFAZ " + ups[0].Uf + " normalizada"
                    : "SEFAZ: " + ups.Count + " serviços normalizados";
            }
            else
            {
                title = "SEFAZ: status atualizado";
            }

            message = string.Join(Environment.NewLine, lines.ToArray());
            anyDown = downs.Count > 0;
        }

        static string JoinUfs(List<string> ufs)
        {
            string text = string.Join(", ", ufs.Take(4).ToArray());
            if (ufs.Count > 4) text += "…";
            return text;
        }

        static string FormatDuration(DateTime sinceUtc, DateTime nowUtc)
        {
            TimeSpan span = nowUtc - sinceUtc;
            if (span.TotalMilliseconds <= 0) return null;
            int minutes = (int)Math.Round(span.TotalMinutes);
            if (minutes < 1) return "1 min";
            if (minutes < 60) return minutes + " min";
            return (minutes / 60) + "h" + (minutes % 60).ToString("00");
        }

        void Notify(string title, string message, ToolTipIcon icon, bool sound)
        {
            try
            {
                if (sound)
                {
                    if (icon == ToolTipIcon.Warning) SystemSounds.Exclamation.Play();
                    else SystemSounds.Asterisk.Play();
                }
                if (title.Length > 63) title = title.Substring(0, 60) + "...";
                if (message.Length > 900) message = message.Substring(0, 897) + "...";
                tray.ShowBalloonTip(10000, title, message, icon);
            }
            catch (Exception ex)
            {
                Program.Log("Falha ao notificar: " + ex.Message);
            }
        }

        void ShowGadget()
        {
            if (!gadget.Visible)
            {
                Rectangle area = Screen.PrimaryScreen.WorkingArea;
                Point target = cfg.HasPosition
                    ? new Point(cfg.PosX, cfg.PosY)
                    : new Point(area.Right - gadget.Width - 24, area.Bottom - gadget.Height - 24);

                gadget.Location = ClampToScreen(target);
                gadget.Show();
                gadget.FitToContent();

                target = cfg.HasPosition
                    ? new Point(cfg.PosX, cfg.PosY)
                    : new Point(area.Right - gadget.Width - 24, area.Bottom - gadget.Height - 24);
                gadget.Location = ClampToScreen(target);

                cfg.PosX = gadget.Left;
                cfg.PosY = gadget.Top;
                cfg.HasPosition = true;
            }
            gadget.BringToFront();
        }

        Point ClampToScreen(Point point)
        {
            Rectangle area = Screen.FromPoint(point).WorkingArea;
            int x = Math.Max(area.Left, Math.Min(point.X, area.Right - gadget.Width));
            int y = Math.Max(area.Top, Math.Min(point.Y, area.Bottom - gadget.Height));
            return new Point(x, y);
        }

        void ListenForShow()
        {
            try
            {
                EventWaitHandle showEvent =
                    new EventWaitHandle(false, EventResetMode.AutoReset, Program.ShowEventName);
                stopEvent = new ManualResetEvent(false);

                Thread thread = new Thread(delegate()
                {
                    WaitHandle[] handles = new WaitHandle[] { showEvent, stopEvent };
                    while (true)
                    {
                        int index = WaitHandle.WaitAny(handles);
                        if (index != 0) break;
                        Post(delegate
                        {
                            cfg.ShowGadget = true;
                            ShowGadget();
                            SyncMenu();
                        });
                    }
                });
                thread.IsBackground = true;
                thread.Name = "mostrar-gadget";
                thread.Start();
            }
            catch (Exception ex)
            {
                Program.Log("Falha ao escutar segunda instância: " + ex.Message);
            }
        }

        void ExitApp()
        {
            try
            {
                cfg.PosX = gadget.Left;
                cfg.PosY = gadget.Top;
                cfg.HasPosition = true;
                cfg.Save();
            }
            catch { }

            if (stopEvent != null) stopEvent.Set();
            if (timer != null) timer.Stop();
            if (tray != null)
            {
                tray.Visible = false;
                tray.Dispose();
            }
            if (gadget != null) gadget.Close();
            ExitThread();
        }
    }

    class StatusDot : Control
    {
        Color statusColor = Color.Gray;

        public Color StatusColor
        {
            get { return statusColor; }
            set { statusColor = value; Invalidate(); }
        }

        public StatusDot()
        {
            SetStyle(
                ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.AllPaintingInWmPaint |
                ControlStyles.SupportsTransparentBackColor,
                true);
            BackColor = Color.Transparent;
            Size = new Size(10, 10);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using (SolidBrush brush = new SolidBrush(statusColor))
                e.Graphics.FillEllipse(brush, 0, 0, Width - 1, Height - 1);
        }
    }

    class GadgetForm : Form
    {
        static readonly Color BgColor = Color.FromArgb(15, 20, 27);
        static readonly Color MutedColor = Color.FromArgb(138, 151, 168);
        static readonly Color BorderColor = Color.FromArgb(42, 51, 65);

        readonly App app;
        TableLayoutPanel content;
        Label lblTitle;
        Label lblTime;
        Label lblSummary;
        Label lblProblems;
        Label lblFooter;
        StatusDot dot;

        bool dragging;
        Point dragStart;
        Point formStart;

        public GadgetForm(App owner)
        {
            app = owner;
            Text = "Alerta SEFAZ";
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            BackColor = BgColor;
            Padding = new Padding(16, 12, 16, 12);
            AutoScaleMode = AutoScaleMode.None;
            Font = new Font("Segoe UI", 9f);
            DoubleBuffered = true;
            Size = new Size(340, 190);
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true);
            BuildContent();
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        void BuildContent()
        {
            content = new TableLayoutPanel();
            content.ColumnCount = 1;
            content.RowCount = 4;
            content.AutoSize = true;
            content.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            content.Dock = DockStyle.Top;
            content.BackColor = BgColor;
            content.Margin = Padding.Empty;
            content.Padding = Padding.Empty;

            TableLayoutPanel header = new TableLayoutPanel();
            header.ColumnCount = 3;
            header.RowCount = 1;
            header.AutoSize = true;
            header.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            header.Dock = DockStyle.Fill;
            header.BackColor = BgColor;
            header.Margin = Padding.Empty;
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 18f));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            dot = new StatusDot();
            dot.Margin = new Padding(0, 5, 8, 0);
            header.Controls.Add(dot, 0, 0);

            lblTitle = new Label();
            lblTitle.AutoSize = true;
            lblTitle.Text = "SEFAZ NF-e";
            lblTitle.ForeColor = Color.White;
            lblTitle.Font = new Font("Segoe UI Semibold", 10.5f);
            lblTitle.BackColor = BgColor;
            lblTitle.Margin = new Padding(0, 0, 0, 0);
            header.Controls.Add(lblTitle, 1, 0);

            lblTime = new Label();
            lblTime.AutoSize = true;
            lblTime.Text = "--:--";
            lblTime.ForeColor = MutedColor;
            lblTime.BackColor = BgColor;
            lblTime.Font = new Font("Segoe UI", 9f);
            lblTime.TextAlign = ContentAlignment.MiddleRight;
            lblTime.Anchor = AnchorStyles.Right;
            lblTime.Margin = new Padding(8, 2, 0, 0);
            header.Controls.Add(lblTime, 2, 0);

            lblSummary = new Label();
            lblSummary.AutoSize = true;
            lblSummary.MaximumSize = new Size(308, 0);
            lblSummary.Text = "Consultando o portal...";
            lblSummary.ForeColor = MutedColor;
            lblSummary.BackColor = BgColor;
            lblSummary.Font = new Font("Segoe UI Semibold", 9.5f);
            lblSummary.Margin = new Padding(0, 8, 0, 0);

            lblProblems = new Label();
            lblProblems.AutoSize = true;
            lblProblems.MaximumSize = new Size(308, 0);
            lblProblems.Text = "";
            lblProblems.ForeColor = Color.FromArgb(200, 210, 222);
            lblProblems.BackColor = BgColor;
            lblProblems.Font = new Font("Segoe UI", 8.5f);
            lblProblems.Margin = new Padding(0, 6, 0, 0);

            lblFooter = new Label();
            lblFooter.AutoSize = true;
            lblFooter.MaximumSize = new Size(308, 0);
            lblFooter.Text = "Alibem · atualiza a cada 5 min";
            lblFooter.ForeColor = Color.FromArgb(110, 122, 138);
            lblFooter.BackColor = BgColor;
            lblFooter.Font = new Font("Segoe UI", 7.5f);
            lblFooter.Margin = new Padding(0, 8, 0, 0);

            content.Controls.Add(header, 0, 0);
            content.Controls.Add(lblSummary, 0, 1);
            content.Controls.Add(lblProblems, 0, 2);
            content.Controls.Add(lblFooter, 0, 3);
            Controls.Add(content);

            Wire(this);
        }

        void Wire(Control control)
        {
            control.MouseDown += OnMouseDownEvent;
            control.MouseMove += OnMouseMoveEvent;
            control.MouseUp += OnMouseUpEvent;
            control.DoubleClick += OnDoubleClickEvent;
            foreach (Control child in control.Controls) Wire(child);
        }

        public void AttachMenu(ContextMenuStrip menu)
        {
            AttachMenu(this, menu);
        }

        static void AttachMenu(Control control, ContextMenuStrip menu)
        {
            control.ContextMenuStrip = menu;
            foreach (Control child in control.Controls) AttachMenu(child, menu);
        }

        public void SetStatus(string summary, Color color, string problems, string time, string footer)
        {
            dot.StatusColor = color;
            lblSummary.Text = summary;
            lblSummary.ForeColor = color;
            lblProblems.Text = problems;
            lblTime.Text = time;
            lblFooter.Text = footer;
            FitToContent();
        }

        public void SetChecking()
        {
            dot.StatusColor = Color.Gray;
            lblSummary.Text = "Consultando o portal...";
            lblSummary.ForeColor = MutedColor;
            FitToContent();
        }

        public void SetError(string message)
        {
            dot.StatusColor = Color.FromArgb(255, 193, 72);
            lblSummary.Text = message;
            lblSummary.ForeColor = Color.FromArgb(255, 193, 72);
            FitToContent();
        }

        public void SetFooter(string text)
        {
            lblFooter.Text = text;
            FitToContent();
        }

        public void FitToContent()
        {
            if (content == null) return;
            int width = Math.Max(240, ClientSize.Width - Padding.Horizontal);
            content.Width = width;
            content.PerformLayout();
            int height = content.GetPreferredSize(new Size(width, 0)).Height;
            height = Math.Max(70, height + Padding.Vertical);
            if (ClientSize.Height != height)
                ClientSize = new Size(ClientSize.Width, height);
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            using (Pen pen = new Pen(BorderColor))
                e.Graphics.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
        }

        void OnMouseDownEvent(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            dragging = true;
            dragStart = Control.MousePosition;
            formStart = Location;
        }

        void OnMouseMoveEvent(object sender, MouseEventArgs e)
        {
            if (!dragging) return;
            Point current = Control.MousePosition;
            Location = new Point(
                formStart.X + (current.X - dragStart.X),
                formStart.Y + (current.Y - dragStart.Y));
        }

        void OnMouseUpEvent(object sender, MouseEventArgs e)
        {
            if (!dragging) return;
            dragging = false;
            app.RememberPosition(Left, Top);
        }

        void OnDoubleClickEvent(object sender, EventArgs e)
        {
            app.OpenPortal();
        }
    }

    class PromptForm : Form
    {
        TextBox box;

        PromptForm(string title, string label, string initial)
        {
            Text = title;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterScreen;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            TopMost = true;
            ClientSize = new Size(420, 160);
            Font = new Font("Segoe UI", 9f);

            Label lbl = new Label();
            lbl.Text = label;
            lbl.AutoSize = false;
            lbl.SetBounds(14, 12, 392, 44);
            Controls.Add(lbl);

            box = new TextBox();
            box.SetBounds(14, 62, 392, 24);
            box.Text = initial ?? "";
            Controls.Add(box);

            Button ok = new Button();
            ok.Text = "OK";
            ok.DialogResult = DialogResult.OK;
            ok.SetBounds(246, 104, 75, 28);
            Controls.Add(ok);

            Button cancel = new Button();
            cancel.Text = "Cancelar";
            cancel.DialogResult = DialogResult.Cancel;
            cancel.SetBounds(331, 104, 75, 28);
            Controls.Add(cancel);

            AcceptButton = ok;
            CancelButton = cancel;
        }

        public static string Ask(string title, string label, string initial)
        {
            using (PromptForm form = new PromptForm(title, label, initial))
            {
                return form.ShowDialog() == DialogResult.OK ? form.box.Text : null;
            }
        }
    }
}
