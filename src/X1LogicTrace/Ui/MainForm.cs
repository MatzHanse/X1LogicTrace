using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using X1LogicTrace.Core;

namespace X1LogicTrace.Ui
{
    internal enum State { Info, Ok, Warn, Bad }

    /// <summary>
    /// X1 Logik Trace: fragt die Logikübersicht eines Gira X1 zyklisch ab (wie dessen Webseite /logic) und zeigt
    /// alle Ein- und Ausgänge mit Wert – als Tabelle, als Logikblatt (aus dem GPA-Projekt oder automatisch angeordnet)
    /// und als Trace über die Zeit. Nur lesend; das Passwort wird nicht gespeichert.
    /// </summary>
    internal sealed class MainForm : Form
    {
        private readonly Settings _settings = new Settings();
        private readonly TextBox _host, _user, _secret, _search;
        private readonly NumericUpDown _interval;
        private readonly CheckBox _onlyChanged, _inputs, _outputs;
        private readonly ComboBox _sheet;
        private readonly FlatButton _start, _raw, _gpaButton, _gpaClear;
        private readonly Label _status, _summary, _gpaInfo;
        private readonly DataGridView _grid;
        private readonly LogicDiagram _diagram;
        private readonly TraceView _traceView;
        private readonly TraceStore _trace = new TraceStore();
        private readonly ComboBox _traceWindow;
        private readonly FlatButton _traceLive;
        private readonly Label _traceInfo;
        private int _tickCount;
        private readonly FlatButton _viewTable, _viewFup, _fit, _allToTrace, _traceToggle;
        private SplitContainer _split;
        private bool _fup, _traceOn;
        private readonly Dictionary<string, Tuple<string, DateTime>> _runs = new Dictionary<string, Tuple<string, DateTime>>();
        private readonly System.Windows.Forms.Timer _fade = new System.Windows.Forms.Timer { Interval = 500 };
        private CancellationTokenSource _cts;
        private X1LogicSnapshot _last;
        private string _lastRaw;
        private readonly Dictionary<string, DateTime> _changedAt = new Dictionary<string, DateTime>();
        private readonly Dictionary<string, int> _changeCount = new Dictionary<string, int>();

        /// <summary>Zeichnungen aus dem geladenen GPA-Projekt (leer = alles automatisch anordnen).</summary>
        private List<LogicSheetLayout> Gpa = new List<LogicSheetLayout>();
        private readonly Dictionary<string, Tuple<string, LogicSheetLayout>> _auto = new Dictionary<string, Tuple<string, LogicSheetLayout>>();

        private static readonly TimeSpan Highlight = TimeSpan.FromSeconds(6);

        private int TraceHeight { get { return _settings.GetInt("TraceHeight", 0); } }

        public MainForm()
        {
            Text = "X1 Logik Trace";
            BackColor = Pal.Page;
            ForeColor = Pal.Text;
            Font = Pal.Font;
            Size = new Size(1500, 950);
            MinimumSize = new Size(1000, 650);
            StartPosition = FormStartPosition.CenterScreen;
            Padding = new Padding(12);
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch (Exception) { }
            _traceOn = _settings.Get("TraceOn", "1") == "1";

            // --- Kopf
            var head = new Panel { Dock = DockStyle.Top, Height = 46, BackColor = Pal.Page };
            head.Paint += (s, e) =>
            {
                TextRenderer.DrawText(e.Graphics, "X1 Logik Trace", Pal.Big, new Point(0, 0), Pal.Text);
                TextRenderer.DrawText(e.Graphics, L.T("Logikbausteine eines Gira X1 live beobachten – Werte an jedem Anschluss, Logikblatt und Trace (nur lesen)", "Watch the logic blocks of a Gira X1 live – values at every port, logic sheet and trace (read-only)"), Pal.Font, new Point(2, 27), Pal.Muted);
            };

            // Sprachumschalter oben rechts: die aktive Sprache hervorgehoben, Wechsel nach Neustart
            var lang = new FlatButton(L.En ? "DE  ·  EN ✓" : "DE ✓  ·  EN") { Width = 104, Height = 28, Anchor = AnchorStyles.Top | AnchorStyles.Right };
            lang.Location = new Point(head.Width - lang.Width, 6);
            head.Resize += (s, e) => lang.Left = head.Width - lang.Width;
            lang.Click += (s, e) => SwitchLanguage();
            head.Controls.Add(lang);

            // --- Verbindung
            var conn = new Card(L.T("Gira X1 (nur lesen)", "Gira X1 (read-only)")) { Dock = DockStyle.Top, Height = 158 };
            _host = Pal.TextBox(140);
            _user = Pal.TextBox(120);
            _secret = Pal.TextBox(150);
            _secret.UseSystemPasswordChar = true;
            _secret.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter && _cts == null) { e.SuppressKeyPress = true; Start(); } };
            _interval = new NumericUpDown { Minimum = 2, Maximum = 120, Value = 8, Width = 55, Margin = new Padding(3, 5, 4, 3), BackColor = Pal.Input, ForeColor = Pal.Text, BorderStyle = BorderStyle.FixedSingle };
            _interval.ValueChanged += (s, e) => IntervalHint();
            _start = new FlatButton(L.T("▶  Beobachten", "▶  Observe"), true);
            _start.Click += (s, e) => { if (_cts != null) Stop(); else Start(); };
            _raw = new FlatButton(L.T("Rohdaten speichern …", "Save raw data …"));
            _raw.Click += (s, e) => SaveRaw();
            _raw.Enabled = false;
            _status = Pal.Hint("");
            _gpaButton = new FlatButton(L.T("GPA-Projekt laden …", "Load GPA project …"));
            _gpaButton.Click += (s, e) => LoadGpaDialog();
            _gpaClear = new FlatButton(L.T("ohne GPA", "without GPA"));
            _gpaClear.Click += (s, e) => { Gpa = new List<LogicSheetLayout>(); _settings.Set("GpaFile", ""); GpaInfo(null); FillSheets(); if (_fup) ShowSheet(); };
            _gpaInfo = Pal.Hint("");
            conn.Controls.Add(Pal.Row(_gpaButton, _gpaClear, _gpaInfo));
            conn.Controls.Add(Pal.Row(_start, Pal.Caption(L.T("alle", "every")), _interval, Pal.Caption("s"), _raw, _status));
            conn.Controls.Add(Pal.Row(Pal.Caption("Host / IP"), _host, Pal.Caption(L.T("Benutzer", "User")), _user, Pal.Caption(L.T("Passwort", "Password")), _secret,
                Pal.Hint(L.T("wie auf http://<X1>/logic · Passwort wird nicht gespeichert", "as on http://<X1>/logic · password is not saved"))));

            // --- Ansicht
            var view = new Card(L.T("Bausteine und Werte", "Blocks and values")) { Dock = DockStyle.Fill };
            _search = Pal.TextBox(220);
            _search.TextChanged += (s, e) => { if (_fup) FindInDiagram(); else Fill(); };
            _sheet = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 260, Margin = new Padding(3, 5, 10, 3), FlatStyle = FlatStyle.Flat, BackColor = Pal.Input, ForeColor = Pal.Text, MaxDropDownItems = 30 };
            _sheet.Items.Add(L.T("Alle Blätter", "All sheets"));
            _sheet.SelectedIndex = 0;
            _sheet.SelectedIndexChanged += (s, e) => { Fill(); if (_fup) ShowSheet(); };
            // inaktive Blätter / Entwürfe und Blätter, die der X1 nicht meldet, in der Liste kenntlich machen
            _sheet.DrawMode = DrawMode.OwnerDrawFixed;
            _sheet.DrawItem += DrawSheetItem;
            _inputs = Pal.Check(L.T("Eingänge", "Inputs"), true);
            _outputs = Pal.Check(L.T("Ausgänge", "Outputs"), true);
            _onlyChanged = Pal.Check(L.T("nur geänderte", "changed only"), false);
            var reset = new FlatButton(L.T("Markierungen zurücksetzen", "Reset highlights"));
            reset.Click += (s, e) => { _changedAt.Clear(); _changeCount.Clear(); _runs.Clear(); Fill(); _diagram.Invalidate(); };
            _viewTable = new FlatButton(L.T("☰  Tabelle", "☰  Table"), true);
            _viewFup = new FlatButton(L.T("◇  Logikblatt", "◇  Logic sheet"));
            _viewTable.Click += (s, e) => SetMode(false);
            _viewFup.Click += (s, e) => SetMode(true);
            _traceToggle = new FlatButton("📈  Trace", _settings.Get("TraceOn", "1") == "1");
            _traceToggle.Click += (s, e) => ToggleTrace();
            _allToTrace = new FlatButton(L.T("Alle Signale ins Trace", "All signals to trace"));
            _allToTrace.Click += (s, e) => AllToTrace();
            _allToTrace.Visible = false;
            _fit = new FlatButton(L.T("Einpassen", "Fit"));
            _fit.Click += (s, e) => _diagram.Fit();
            _fit.Visible = false;
            var filterRow = Pal.Row(_viewTable, _viewFup, Pal.Caption(L.T("   Blatt", "   Sheet")), _sheet, Pal.Caption(L.T("Suche", "Search")), _search, _inputs, _outputs, _onlyChanged, _fit, _allToTrace, _traceToggle, reset);
            filterRow.Dock = DockStyle.Top;

            _grid = new DataGridView
            {
                Dock = DockStyle.Fill, ReadOnly = true, AllowUserToAddRows = false, AllowUserToDeleteRows = false, AllowUserToResizeRows = false,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect, AutoGenerateColumns = false
            };
            Pal.StyleGrid(_grid);
            // Name = interner Schlüssel (bleibt deutsch), Überschrift in der gewählten Sprache
            foreach (var c in new[] { "Blatt|Sheet|170", "Baustein|Block|190", "Typ|Type|120", "E/A|I/O|36", "Anschluss|Port|120", "Wert|Value|160", "Verbindung|Connection|260", "Letzte Ausführung|Last run|135", "Geändert|Changed|70", "Anz.|Count|42" })
            {
                var p = c.Split('|');
                _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = p[0], HeaderText = L.T(p[0], p[1]), Width = int.Parse(p[2]), SortMode = DataGridViewColumnSortMode.NotSortable });
            }
            _grid.Columns["Verbindung"].AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
            _grid.Columns["Verbindung"].DefaultCellStyle.WrapMode = DataGridViewTriState.False;
            _grid.CellFormatting += FormatCell;
            _grid.CellDoubleClick += (s, e) => { var row = Current(); if (e.RowIndex >= 0 && row != null) ShowInDiagram(row.Node); };

            _diagram = new LogicDiagram { Dock = DockStyle.Fill, Visible = false };
            _diagram.ChangedAt = (x, p) => { DateTime t; return _changedAt.TryGetValue(KeyOf(x, p), out t) ? t : (DateTime?)null; };
            _diagram.RunAt = x => { Tuple<string, DateTime> t; return _runs.TryGetValue(RunKey(x), out t) ? t.Item2 : (DateTime?)null; };
            var dmenu = new ContextMenuStrip();
            dmenu.Opening += (s, e) => BuildDiagramMenu(dmenu, e);
            _diagram.ContextMenuStrip = dmenu;
            _diagram.NodeActivated += (n, x) =>
            {
                if (x == null) return;
                SetMode(false);
                _search.Text = x.Name;
            };
            var menu = new ContextMenuStrip();
            var copy = new ToolStripMenuItem(L.T("Wert kopieren", "Copy value"));
            copy.Click += (s, e) => CopyCell("Wert");
            var onlyNode = new ToolStripMenuItem(L.T("Nur diesen Baustein zeigen", "Show this block only"));
            onlyNode.Click += (s, e) => { var r = Current(); if (r != null) _search.Text = r.Node.Name; };
            var toTrace = new ToolStripMenuItem(L.T("Zum Trace hinzufügen", "Add to trace"));
            toTrace.Click += (s, e) =>
            {
                foreach (DataGridViewRow gr in _grid.SelectedRows) { var r = gr.Tag as Row; if (r != null) _traceView.Add(r.Key); }
            };
            // „Zeile kopieren“ u. Ä. hängt Pal.StyleGrid selbst an
            menu.Items.AddRange(new ToolStripItem[] { toTrace, new ToolStripSeparator(), copy, onlyNode });
            _grid.ContextMenuStrip = menu;
            _grid.CellMouseDown += (s, e) =>
            {
                if (e.Button == MouseButtons.Right && e.RowIndex >= 0) { _grid.ClearSelection(); _grid.Rows[e.RowIndex].Selected = true; _grid.CurrentCell = _grid.Rows[e.RowIndex].Cells[0]; }
            };

            _summary = Pal.Hint(L.T("Noch keine Abfrage. Host, Benutzer und Passwort eintragen, dann „Beobachten“.", "No query yet. Enter host, user and password, then “Observe”."));
            _summary.Dock = DockStyle.Bottom;
            _summary.AutoSize = false;
            _summary.Height = 22;
            // --- Trace (wie im TIA Portal) unter Tabelle/Logikblatt
            _traceView = new TraceView { Dock = DockStyle.Fill, Trace = _trace };
            _traceView.SignalsChanged += (s, e) => { SaveTraceSignals(); TraceInfo(); };
            _traceView.LiveChanged += (s, e) =>
            {
                // läuft mit → „Anhalten“ anbieten; angehalten (auch durch Ziehen) → „Live“ hervorgehoben
                _traceLive.Text = _traceView.Live ? L.T("⏸  Anhalten", "⏸  Pause") : "▶  Live";
                _traceLive.Primary = !(_traceView.Live);
                _traceLive.Invalidate();
            };
            _traceWindow = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 90, Margin = new Padding(3, 5, 6, 3), FlatStyle = FlatStyle.Flat, BackColor = Pal.Input, ForeColor = Pal.Text };
            _traceWindow.Items.AddRange(new object[] { "1 min", "5 min", "15 min", "1 h", "4 h" });
            _traceWindow.SelectedIndex = 1;
            _traceWindow.SelectedIndexChanged += (s, e) =>
                _traceView.Window = new[] { TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(15), TimeSpan.FromHours(1), TimeSpan.FromHours(4) }[_traceWindow.SelectedIndex];
            _traceLive = new FlatButton(L.T("⏸  Anhalten", "⏸  Pause"));
            _traceLive.Click += (s, e) => _traceView.Live = !_traceView.Live;
            var csv = new FlatButton("CSV …");
            csv.Click += (s, e) => SaveTraceCsv();
            var clearRec = new FlatButton(L.T("Aufzeichnung leeren", "Clear recording"));
            clearRec.Click += (s, e) => { _trace.Clear(); _traceView.Invalidate(); TraceInfo(); };
            _traceInfo = Pal.Hint("");
            var traceBar = Pal.Row(Pal.Caption("Trace"), Pal.Caption(L.T("Zeitfenster", "Time window")), _traceWindow, _traceLive, csv, clearRec, _traceInfo);
            traceBar.Dock = DockStyle.Top;
            var split = _split = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Horizontal, SplitterWidth = 6, BackColor = Pal.Page, Panel2MinSize = 90 };
            split.Panel1.BackColor = split.Panel2.BackColor = Pal.CardBack;
            split.Panel2Collapsed = !_traceOn;
            split.Panel1.Controls.Add(_grid);
            split.Panel1.Controls.Add(_diagram);
            split.Panel2.Controls.Add(_traceView);
            split.Panel2.Controls.Add(traceBar);
            HandleCreated += (s, e) => BeginInvoke(new Action(() =>
            {
                FitTraceSplit();
                split.SplitterMoved += (o, a) => { if (!split.Panel2Collapsed) _settings.Set("TraceHeight", (split.Height - split.SplitterDistance).ToString()); };
            }));
            view.Controls.Add(split);
            view.Controls.Add(Pal.Gap(6));
            view.Controls.Add(filterRow);
            view.Controls.Add(_summary);

            // Hervorhebung abklingen lassen (nur neu zeichnen, solange es frische Änderungen gibt)
            _fade.Tick += (s, e) =>
            {
                if (++_tickCount % 8 == 0 && Running) _traceView.Tick();
                if (_fup) { if (_diagram.Animating) _diagram.Invalidate(); return; }
                if (_changedAt.Values.Any(t => DateTime.Now - t < Highlight + TimeSpan.FromSeconds(1))) _grid.Invalidate();
            };
            _fade.Interval = 120;   // weiches Abklingen in der Zeichnung; ohne frische Änderungen wird nichts gezeichnet
            _fade.Start();

            Controls.Add(view);
            Controls.Add(Pal.Gap(10));
            Controls.Add(conn);
            Controls.Add(head);

            _host.Text = _settings.Get("Host");
            _user.Text = _settings.Get("User");
            _interval.Value = Math.Max(2, Math.Min(120, _settings.GetInt("Interval", 8)));
            foreach (var k in _settings.GetList("Signals")) _traceView.Add(k);
            var gpa = _settings.Get("GpaFile");
            if (gpa.Length > 0 && File.Exists(gpa)) LoadGpa(gpa, false);
            else GpaInfo(null);
            Shown += (s, e) => { (_host.Text.Length == 0 ? _host : _user.Text.Length == 0 ? _user : (Control)_secret).Focus(); };
        }

        public bool Running { get { return _cts != null; } }

        // ------------------------------------------------------------ GPA-Projekt (freiwillig)

        private void LoadGpaDialog()
        {
            using (var dlg = new OpenFileDialog { Filter = L.T("GPA-Projektexport (*.gpa)|*.gpa|Alle Dateien (*.*)|*.*", "GPA project export (*.gpa)|*.gpa|All files (*.*)|*.*"), Title = L.T("GPA-Projekt laden (für die Zeichnung der Logikblätter)", "Load GPA project (for drawing the logic sheets)") })
            {
                var last = _settings.Get("GpaFile");
                if (last.Length > 0) try { dlg.InitialDirectory = Path.GetDirectoryName(last); } catch (Exception) { }
                if (dlg.ShowDialog(this) == DialogResult.OK) LoadGpa(dlg.FileName, true);
            }
        }

        private void LoadGpa(string file, bool remember)
        {
            try
            {
                Cursor = Cursors.WaitCursor;
                Gpa = GpaReader.Read(file);
                if (remember) _settings.Set("GpaFile", file);
                GpaInfo(file);
                FillSheets();
                if (_fup) ShowSheet();
            }
            catch (Exception ex)
            {
                Say(L.T("GPA-Projekt nicht lesbar: ", "GPA project not readable: ") + ex.Message, State.Bad);
                GpaInfo(null);
            }
            finally { Cursor = Cursors.Default; }
        }

        private void GpaInfo(string file)
        {
            _gpaClear.Visible = Gpa.Count > 0;
            _gpaInfo.Text = Gpa.Count == 0
                ? L.T("Ohne GPA-Projekt werden die Logikblätter automatisch aus den Verbindungen angeordnet. Mit GPA-Projekt (Export *.gpa) sehen sie aus wie im Logikeditor.", "Without a GPA project the logic sheets are laid out automatically from the connections. With a GPA project (export *.gpa) they look like in the logic editor.")
                : Path.GetFileName(file) + ": " + Gpa.Count + L.T(" Logikblätter – Blätter, die darin fehlen, werden automatisch angeordnet.", " logic sheets – sheets missing there are laid out automatically.");
        }

        /// <summary>Zeichnung für ein Blatt: aus dem GPA, sonst automatisch aus den Live-Daten (bleibt gleich, solange die Struktur gleich ist).</summary>
        private LogicSheetLayout LayoutFor(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            var n = LiveMatch.Norm(name);
            var g = Gpa.FirstOrDefault(l => LiveMatch.Norm(l.Name) == n);
            var live = LiveMatch.FindSheet(_last, name);
            // GPA-Zeichnung, solange sie zum Blatt auf dem X1 passt – sonst (Logik im X1 geändert) aus den Live-Daten anordnen
            if (g != null && (live == null || !LiveMatch.IsStale(g, live))) return g;
            if (live == null) return null;
            var sig = AutoLayout.Signature(live);
            Tuple<string, LogicSheetLayout> cached;
            if (_auto.TryGetValue(n, out cached) && cached.Item1 == sig) return cached.Item2;
            var layout = AutoLayout.Build(live);
            _auto[n] = Tuple.Create(sig, layout);
            return layout;
        }

        // ------------------------------------------------------------ Abfrage

        private void Start()
        {
            if (_host.Text.Trim().Length == 0) { _status.Text = L.T("Host/IP des X1 fehlt.", "Host/IP of the X1 missing."); return; }
            if (_user.Text.Trim().Length == 0 || _secret.Text.Length == 0) { _status.Text = L.T("Benutzer und Passwort fehlen.", "User and password missing."); return; }
            _settings.Set("Host", _host.Text.Trim());
            _settings.Set("User", _user.Text.Trim());
            _settings.Set("Interval", ((int)_interval.Value).ToString());
            _cts = new CancellationTokenSource();
            var ct = _cts.Token;
            var host = _host.Text.Trim();
            var user = _user.Text.Trim();
            var pw = _secret.Text;
            var interval = TimeSpan.FromSeconds((double)_interval.Value);
            _start.Text = L.T("■  Stopp", "■  Stop");
            _start.Invalidate();
            _host.Enabled = _user.Enabled = _secret.Enabled = _gpaButton.Enabled = false;
                        _status.Text = L.T("Melde an bei ", "Signing in to ") + host + " …";
            var ui = SynchronizationContext.Current;
            Task.Run(() => Loop(host, user, pw, interval, ct, ui), ct);
        }

        private void Stop()
        {
            if (_cts != null) _cts.Cancel();
        }

        private async Task Loop(string host, string user, string pw, TimeSpan interval, CancellationToken ct, SynchronizationContext ui)
        {
            Action<Action> post = a => ui.Post(_ => { if (!IsDisposed) a(); }, null);
            using (var client = new X1Client(host))
            {
                try
                {
                    await client.LoginAsync(user, pw, ct).ConfigureAwait(false);
                    post(() => Say(L.T("Angemeldet an ", "Signed in to ") + host + L.T(" – Logik wird alle ", " – logic is queried every ") + interval.TotalSeconds + L.T(" s abgefragt.", " s."), State.Ok));
                    var failing = 0;
                    while (!ct.IsCancellationRequested)
                    {
                        var sw = Stopwatch.StartNew();
                        try
                        {
                            X1LogicSnapshot snap;
                            if (failing > 0) { client.Reset(); await client.LoginAsync(user, pw, ct).ConfigureAwait(false); }   // nach Ausfall neu anmelden
                            try { snap = await client.GetLogicAsync(ct).ConfigureAwait(false); }
                            catch (X1Exception ex) when (ex.SessionExpired)
                            {
                                await client.LoginAsync(user, pw, ct).ConfigureAwait(false);
                                snap = await client.GetLogicAsync(ct).ConfigureAwait(false);
                            }
                            var raw = client.LastRaw;
                            var took = sw.Elapsed;
                            var back = failing > 0;
                            failing = 0;
                            post(() =>
                            {
                                if (back) { _trace.CloseGap(snap.FetchedAt); Say(L.T("X1 wieder erreichbar – Beobachtung läuft weiter.", "X1 reachable again – observation continues."), State.Ok); }
                                Apply(snap, raw, took);
                            });
                        }
                        catch (X1Exception ex) when (ex.Fatal) { throw; }   // falsche Zugangsdaten: aufhören
                        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                        catch (Exception ex)
                        {
                            // z. B. X1 lädt gerade ein neues Projekt aus dem GPA / startet die Logik neu – weiter versuchen statt aufhören
                            failing++;
                            var msg = ex is AggregateException && ex.InnerException != null ? ex.InnerException.Message : ex.Message;
                            var n = failing;
                            post(() =>
                            {
                                if (n == 1 && _trace.LastSample.HasValue) _trace.MarkGap(_trace.LastSample.Value);
                                Say(L.T("X1 antwortet nicht – Versuch ", "X1 not responding – attempt ") + n + " (" + msg + L.T("), z. B. während eine Logikänderung übertragen wird.", "), e.g. while a logic change is being transferred."), State.Warn);
                            });
                        }
                        var wait = interval - sw.Elapsed;
                        if (failing > 0) wait = TimeSpan.FromSeconds(Math.Min(10, Math.Max(interval.TotalSeconds, 2 * failing)));   // nach Fehlern etwas seltener
                        if (wait > TimeSpan.Zero) await Task.Delay(wait, ct).ConfigureAwait(false);
                    }
                }
                catch (OperationCanceledException) { }
                catch (Exception ex)
                {
                    var msg = ex is AggregateException && ex.InnerException != null ? ex.InnerException.Message : ex.Message;
                    post(() => Say(msg, State.Bad));
                }
                finally
                {
                    await client.LogoutAsync().ConfigureAwait(false);
                    post(Stopped);
                }
            }
        }

        private void Stopped()
        {
            if (_trace.LastSample.HasValue) _trace.MarkGap(_trace.LastSample.Value);
            if (_cts != null) { _cts.Dispose(); _cts = null; }
            _start.Text = L.T("▶  Beobachten", "▶  Observe");
            _start.Invalidate();
            _host.Enabled = _user.Enabled = _secret.Enabled = _gpaButton.Enabled = true;
                        if (!_status.Text.StartsWith(L.T("Angemeldet", "Signed in")) && !_status.Text.StartsWith("Gira X1:") && !_status.Text.StartsWith(L.T("Fehler", "Error"))) _status.Text = _last != null ? L.T("gestoppt – letzter Stand ", "stopped – last update ") + _last.FetchedAt.ToString("HH:mm:ss") : L.T("gestoppt", "stopped");
        }

        private void Apply(X1LogicSnapshot snap, string raw, TimeSpan took)
        {
            var changed = X1LogicDiff.Changed(_last, snap);
            var now = DateTime.Now;
            foreach (var k in changed)
            {
                _changedAt[k] = now;
                int n;
                _changeCount.TryGetValue(k, out n);
                _changeCount[k] = n + 1;
            }
            var structureChanged = _last == null || _last.Sheets.Count != snap.Sheets.Count || _last.PortCount != snap.PortCount;
            // Ausführung erkannt: „Letzte Ausführung“ hat sich geändert
            foreach (var x in snap.Nodes)
            {
                var k = RunKey(x);
                Tuple<string, DateTime> old;
                if (!_runs.TryGetValue(k, out old)) _runs[k] = Tuple.Create(x.LastRun, DateTime.MinValue);
                else if (old.Item1 != x.LastRun) _runs[k] = Tuple.Create(x.LastRun, now);
            }
            _last = snap;
            _lastRaw = raw;
            _trace.CloseGap(snap.FetchedAt);
            _trace.Record(snap);
            RebindTrace();
            _traceView.Tick();
            TraceInfo();
            _raw.Enabled = true;
            if (structureChanged) FillSheets();
            Fill();
            if (_fup)
            {
                var layout = LayoutFor(SelectedSheetName());
                if (!ReferenceEquals(layout, _diagram.Sheet)) ShowSheet();   // automatische Anordnung neu (Struktur geändert) oder erstmals
                else
                {
                    _diagram.Banner = _diagram.Sheet != null ? SheetNote(_diagram.Sheet.Name) : null;
                    _diagram.SetLive(LiveMatch.FindSheet(_last, SelectedSheetName()));
                }
            }
            _status.Text = L.T("Abfrage ", "Query ") + snap.FetchedAt.ToString("HH:mm:ss") + " (" + took.TotalSeconds.ToString("0.0") + " s)" + (changed.Count > 0 ? " · " + changed.Count + L.T(" Änderung", " change") + (changed.Count == 1 ? "" : L.T("en", "s")) : "");
        }

        private void FillSheets()
        {
            var sel = _sheet.SelectedItem as string;
            var names = new List<string>();
            if (_last != null) names.AddRange(_last.Sheets.Select(s => s.Name));
            // Blätter aus dem GPA, die der X1 (noch) nicht meldet – z. B. Entwürfe: werden ohne Live-Werte gezeichnet
            foreach (var l in Gpa)
                if (!names.Any(n => LiveMatch.Norm(n) == LiveMatch.Norm(l.Name))) names.Add(l.Name);
            if (names.Count + 1 == _sheet.Items.Count && names.Select((n, k) => (string)_sheet.Items[k + 1] == n).All(b => b)) return;
            _sheet.BeginUpdate();
            _sheet.Items.Clear();
            _sheet.Items.Add(L.T("Alle Blätter", "All sheets"));
            foreach (var n in names) _sheet.Items.Add(n);
            _sheet.EndUpdate();
            var i = sel == null ? 0 : _sheet.Items.IndexOf(sel);
            _sheet.SelectedIndex = i < 0 ? 0 : i;
        }

        // ------------------------------------------------------------ Tabelle

        private sealed class Row
        {
            public X1Node Node;
            public X1Port Port;
            public string Key;
        }

        private readonly List<Row> _rows = new List<Row>();

        private void Fill()
        {
            if (_fup) { DiagramSummary(); return; }
            if (_last == null) return;
            var sheet = _sheet.SelectedIndex > 0 ? _sheet.SelectedItem as string : null;
            var q = _search.Text.Trim();
            var rows = new List<Row>();
            foreach (var sh in _last.Sheets)
            {
                if (sheet != null && sh.Name != sheet) continue;
                for (int i = 0; i < sh.Nodes.Count; i++)
                {
                    var n = sh.Nodes[i];
                    foreach (var p in n.Ports)
                    {
                        if (p.IsInput && !_inputs.Checked || !p.IsInput && !_outputs.Checked) continue;
                        var key = X1LogicDiff.PortKey(n, i, p);
                        if (_onlyChanged.Checked && !_changeCount.ContainsKey(key)) continue;
                        if (q.Length > 0 && !Matches(q, sh.Name, n.Name, n.Type, p.Name, p.Value, p.Connections)) continue;
                        rows.Add(new Row { Node = n, Port = p, Key = key });
                    }
                }
            }
            var first = _grid.FirstDisplayedScrollingRowIndex;
            var selKey = Current() != null ? Current().Key : null;
            // gleiche Zeilen wie vorher → nur Werte erneuern (kein Springen beim Scrollen)
            var same = rows.Count == _rows.Count && rows.Select(r => r.Key).SequenceEqual(_rows.Select(r => r.Key));
            _rows.Clear();
            _rows.AddRange(rows);
            if (same && _grid.Rows.Count == rows.Count)
            {
                for (int i = 0; i < rows.Count; i++) SetCells(_grid.Rows[i], rows[i]);
            }
            else
            {
                _grid.SuspendLayout();
                _grid.Rows.Clear();
                foreach (var r in rows)
                {
                    var gi = _grid.Rows.Add();
                    SetCells(_grid.Rows[gi], r);
                }
                _grid.ResumeLayout();
                if (selKey != null)
                {
                    var idx = rows.FindIndex(r => r.Key == selKey);
                    if (idx >= 0) { _grid.ClearSelection(); _grid.Rows[idx].Selected = true; }
                }
                if (first >= 0 && first < _grid.Rows.Count) _grid.FirstDisplayedScrollingRowIndex = first;
            }
            var nodes = _last.Sheets.Sum(s => s.Nodes.Count);
            _summary.Text = _last.Sheets.Count + L.T(" Blätter · ", " sheets · ") + nodes + L.T(" Bausteine · ", " blocks · ") + _last.PortCount + L.T(" Anschlüsse · ", " ports · ") + rows.Count + L.T(" angezeigt · ", " shown · ")
                            + _changeCount.Count + L.T(" Anschlüsse seit Start geändert", " ports changed since start") + (_last.Alerts.Count > 0 ? L.T(" · Hinweise vom X1: ", " · notes from the X1: ") + string.Join(" | ", _last.Alerts) : "");
        }

        // ------------------------------------------------------------ Logikblatt (FUP)

        // Schlüssel aus dem Baustein selbst (Blatt, Position, Name) – gilt auch für Objekte einer älteren Abfrage
        private static string KeyOf(X1Node x, X1Port p) { return X1LogicDiff.PortKey(x, x.Index, p); }

        private static string RunKey(X1Node x) { return x.Sheet + "\u001f" + x.Index + "\u001f" + x.Name; }

        private string SelectedSheetName()
        {
            return _sheet.SelectedIndex > 0 ? _sheet.SelectedItem as string : null;
        }

        /// <summary>Zustand eines Blatts für die Liste: null = normal, sonst Hinweis („inaktiv“, „nicht auf dem X1“).</summary>
        private string SheetNote(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            var n = LiveMatch.Norm(name);
            var layout = Gpa.FirstOrDefault(l => LiveMatch.Norm(l.Name) == n);
            var onX1 = _last != null && LiveMatch.FindSheet(_last, name) != null;
            if (layout != null && !layout.Active) return _last != null && onX1 ? L.T("im GPA inaktiv", "inactive in GPA") : L.T("inaktiv / Entwurf", "inactive / draft");
            if (layout != null && onX1 && LiveMatch.IsStale(layout, LiveMatch.FindSheet(_last, name))) return L.T("im X1 geändert", "changed on X1");
            if (_last != null && !onX1) return L.T("nicht auf dem X1", "not on the X1");
            return null;
        }

        private void DrawSheetItem(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0) return;
            var name = _sheet.Items[e.Index] as string ?? "";
            var note = e.Index == 0 ? null : SheetNote(name);
            var selected = (e.State & DrawItemState.Selected) != 0 && (e.State & DrawItemState.ComboBoxEdit) == 0;
            using (var b = new SolidBrush(selected ? Pal.Accent : _sheet.BackColor)) e.Graphics.FillRectangle(b, e.Bounds);
            var dim = note != null && note != L.T(L.T("im X1 geändert", "changed on X1"), "changed on X1");   // inaktiv/Entwurf grau-kursiv; geänderte Blätter laufen ja
            var fore = selected ? Color.White : dim ? Pal.Muted : _sheet.ForeColor;
            var font = dim ? new Font(_sheet.Font, FontStyle.Italic) : _sheet.Font;
            try
            {
                var w = TextRenderer.MeasureText(e.Graphics, name, font).Width;
                TextRenderer.DrawText(e.Graphics, name, font, new Rectangle(e.Bounds.X + 2, e.Bounds.Y, e.Bounds.Width - 4, e.Bounds.Height), fore,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
                if (note != null)
                    TextRenderer.DrawText(e.Graphics, "· " + note, _sheet.Font, new Rectangle(e.Bounds.X + 4 + w, e.Bounds.Y, Math.Max(0, e.Bounds.Width - w - 6), e.Bounds.Height),
                        selected ? Color.White : Pal.Warn, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
            }
            finally { if (dim) font.Dispose(); }
        }

        private void SetMode(bool fup)
        {
            _fup = fup;
            _viewTable.Primary = !(fup);
            _viewFup.Primary = fup;
            _viewTable.Invalidate();
            _viewFup.Invalidate();
            _inputs.Visible = _outputs.Visible = _onlyChanged.Visible = !fup;
            _fit.Visible = _allToTrace.Visible = fup;
            _grid.Visible = !fup;
            _diagram.Visible = fup;
            if (fup)
            {
                FillSheets();
                if (_sheet.SelectedIndex <= 0 && _sheet.Items.Count > 1) _sheet.SelectedIndex = 1;   // Zeichnung braucht ein Blatt
                else ShowSheet();
            }
            else Fill();
        }

        private void ShowSheet()
        {
            var name = SelectedSheetName();
            var layout = LayoutFor(name);
            _diagram.Banner = layout != null ? SheetNote(name) : null;
            _diagram.SetSheet(layout, LiveMatch.FindSheet(_last, name));
            DiagramSummary();
        }

        private void DiagramSummary()
        {
            if (_diagram.Sheet == null)
            {
                _summary.Text = SelectedSheetName() == null ? L.T("Blatt wählen.", "Choose a sheet.") : L.T("Noch keine Daten für dieses Blatt – „Beobachten“ starten.", "No data for this sheet yet – start “Observe”.");
                return;
            }
            var live = LiveMatch.FindSheet(_last, _diagram.Sheet.Name);
            var note = SheetNote(_diagram.Sheet.Name);
            var auto = _diagram.Sheet.Id != null && _diagram.Sheet.Id.StartsWith("auto:");
            _summary.Text = _diagram.Sheet.Name + (note != null ? " (" + note + ")" : "") + (auto ? (Gpa.Any(l => LiveMatch.Norm(l.Name) == LiveMatch.Norm(_diagram.Sheet.Name))
                                    ? L.T(" · im X1 geändert – automatisch angeordnet (GPA-Projekt neu laden für die GPA-Zeichnung)", " · changed on X1 – laid out automatically (reload GPA project for the GPA drawing)")
                                    : L.T(" · automatisch angeordnet", " · laid out automatically")) : L.T(" · Zeichnung aus dem GPA", " · drawing from GPA"))
                            + (auto && _diagram.UnreportedCount > 0 ? " · ⋯ = " + _diagram.UnreportedCount + L.T(" Anschl. mit Verbindungen, die der X1 nicht nennt (mehrere an einem Anschluss)", " ports with connections the X1 does not report (several on one port)") : "") + ": " + _diagram.NodeCount + L.T(" Bausteine", " blocks")
                            + (_last == null ? L.T(" · noch keine Live-Werte – „Beobachten“ starten", " · no live values yet – start “Observe”")
                               : live == null ? L.T(" · der X1 meldet dieses Blatt nicht (Entwurf/inaktiv?)", " · the X1 does not report this sheet (draft/inactive?)")
                               : " · " + _diagram.Matched + L.T(" mit Live-Werten", " with live values"))
                            + L.T(" · Mausrad = Zoom, Ziehen = verschieben, Doppelklick = Baustein in der Tabelle", " · wheel = zoom, drag = pan, double-click = block in the table");
        }

        /// <summary>Tabelle → Zeichnung: Blatt wählen und Baustein in die Mitte holen.</summary>
        private void ShowInDiagram(X1Node x)
        {
            var layout = LayoutFor(x.Sheet);
            if (layout == null) return;
            SetMode(true);
            var idx = _sheet.Items.Cast<object>().ToList().FindIndex(o => LiveMatch.Norm(o as string) == LiveMatch.Norm(x.Sheet));
            if (idx > 0 && _sheet.SelectedIndex != idx) _sheet.SelectedIndex = idx;
            else ShowSheet();
            var id = LiveMatch.Match(layout, LiveMatch.FindSheet(_last, x.Sheet)).Where(kv => kv.Value == x).Select(kv => kv.Key).FirstOrDefault();
            BeginInvoke(new Action(() => _diagram.CenterOn(id)));
        }

        private void FindInDiagram()
        {
            var q = _search.Text.Trim();
            if (q.Length < 2 || _diagram.Sheet == null) return;
            var n = _diagram.Sheet.Nodes.FirstOrDefault(x => !x.IsNote && x.Name != null && x.Name.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0);
            if (n != null) _diagram.CenterOn(n.Id);
        }

        private static bool Matches(string q, params string[] fields)
        {
            return fields.Any(f => f != null && f.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0);
        }

        private void SetCells(DataGridViewRow gr, Row r)
        {
            DateTime at;
            int count;
            var hasChange = _changedAt.TryGetValue(r.Key, out at);
            _changeCount.TryGetValue(r.Key, out count);
            var vals = new object[]
            {
                r.Node.Sheet, r.Node.Name, r.Node.ShortType, r.Port.IsInput ? L.T("E", "I") : L.T("A", "O"), r.Port.Name,
                OneLine(r.Port.Value), OneLine(r.Port.Connections), r.Node.LastRun, hasChange ? at.ToString("HH:mm:ss") : "", count > 0 ? count.ToString() : ""
            };
            for (int c = 0; c < vals.Length; c++)
                if (!Equals(gr.Cells[c].Value, vals[c])) gr.Cells[c].Value = vals[c];
            gr.Tag = r;
            gr.Cells["Verbindung"].ToolTipText = r.Port.Connections;
            gr.Cells["Wert"].ToolTipText = r.Port.Value;
        }

        private static string OneLine(string s)
        {
            return string.IsNullOrEmpty(s) ? "" : s.Replace("\r", "").Replace("\n", " · ");
        }

        private void FormatCell(object sender, DataGridViewCellFormattingEventArgs e)
        {
            if (e.RowIndex < 0) return;
            var r = _grid.Rows[e.RowIndex].Tag as Row;
            if (r == null) return;
            var col = _grid.Columns[e.ColumnIndex].Name;
            DateTime at;
            if (_changedAt.TryGetValue(r.Key, out at))
            {
                var age = DateTime.Now - at;
                if (age < Highlight)
                {
                    // frisch geändert: kräftig, dann abklingen
                    var a = (int)(140 * (1 - age.TotalMilliseconds / Highlight.TotalMilliseconds)) + 20;
                    e.CellStyle.BackColor = Blend(_grid.DefaultCellStyle.BackColor, Pal.Warn, a / 255f);
                }
                if (col == "Wert" || col == "Geändert") { e.CellStyle.ForeColor = Pal.Warn; e.CellStyle.Font = Pal.FontBold; }
            }
            if (col == "Wert" && !_changedAt.ContainsKey(r.Key))
            {
                var v = r.Port.Value;
                if (v == "true") e.CellStyle.ForeColor = Pal.Ok;
                else if (v == "false") e.CellStyle.ForeColor = Pal.Muted;
            }
            if (col == "E/A") e.CellStyle.ForeColor = r.Port.IsInput ? Pal.Muted : Pal.Accent;
        }

        private static Color Blend(Color a, Color b, float t)
        {
            t = Math.Max(0, Math.Min(1, t));
            return Color.FromArgb((int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));
        }

        private Row Current()
        {
            return _grid.CurrentRow != null ? _grid.CurrentRow.Tag as Row : null;
        }

        /// <summary>Sprache wechseln: speichern und – nach Rückfrage – neu starten (alle Texte werden beim Aufbau gesetzt).</summary>
        private void SwitchLanguage()
        {
            var en = !L.En;
            var msg = en
                ? "Switch to English? X1 Logik Trace restarts – the password has to be entered again (it is never saved)."
                : "Auf Deutsch umschalten? X1 Logik Trace startet neu – das Passwort muss neu eingegeben werden (es wird nie gespeichert).";
            if (MessageBox.Show(this, msg, "X1 Logik Trace", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
            _settings.Set("Lang", en ? "en" : "de");
            Application.Restart();
        }

        private void CopyCell(string col)
        {
            var r = Current();
            if (r == null) return;
            var v = col == "Wert" ? r.Port.Value : Convert.ToString(_grid.CurrentRow.Cells[col].Value);
            if (!string.IsNullOrEmpty(v)) Clipboard.SetText(v);
        }

        private void CopyRow()
        {
            if (_grid.CurrentRow == null) return;
            Clipboard.SetText(string.Join("\t", _grid.CurrentRow.Cells.Cast<DataGridViewCell>().Select(c => Convert.ToString(c.Value))));
        }

        // ------------------------------------------------------------ Trace

        private void BuildDiagramMenu(ContextMenuStrip menu, System.ComponentModel.CancelEventArgs e)
        {
            menu.Items.Clear();
            LogicNodeLayout node;
            X1Node live;
            X1Port port;
            _diagram.HitTest(_diagram.PointToClient(Cursor.Position), out node, out live, out port);
            if (node == null || live == null) { e.Cancel = true; return; }
            if (port != null)
            {
                var key = KeyOf(live, port);
                var one = new ToolStripMenuItem((_traceView.Contains(key) ? L.T("Aus dem Trace entfernen: „", "Remove from trace: “") : L.T("Zum Trace hinzufügen: „", "Add to trace: “")) + port.Name + "“");
                one.Click += (s, a) => { if (_traceView.Contains(key)) _traceView.Remove(key); else _traceView.Add(key); };
                menu.Items.Add(one);
            }
            var all = new ToolStripMenuItem(L.T("Alle Anschlüsse von „", "All ports of “") + live.Name + L.T("“ zum Trace", "” to trace"));
            all.Click += (s, a) => { foreach (var p in live.Ports) _traceView.Add(KeyOf(live, p)); };
            menu.Items.Add(all);
            var outs = new ToolStripMenuItem(L.T("Nur Ausgänge zum Trace", "Outputs only to trace"));
            outs.Click += (s, a) => { foreach (var p in live.Ports.Where(p => !p.IsInput)) _traceView.Add(KeyOf(live, p)); };
            menu.Items.Add(outs);
            menu.Items.Add(new ToolStripSeparator());
            var table = new ToolStripMenuItem(L.T("In der Tabelle zeigen", "Show in table"));
            table.Click += (s, a) => { SetMode(false); _search.Text = live.Name; };
            menu.Items.Add(table);
            e.Cancel = false;
        }

        /// <summary>Alle Anschlüsse aller Bausteine des gezeigten Blatts in den Trace (Reihenfolge wie auf dem X1).</summary>
        private void AllToTrace()
        {
            var live = _last != null && _diagram.Sheet != null ? LiveMatch.FindSheet(_last, _diagram.Sheet.Name) : null;
            if (live == null) { Say(L.T("Für dieses Blatt gibt es noch keine Live-Werte – erst „Beobachten“.", "No live values for this sheet yet – “Observe” first."), State.Warn); return; }
            var keys = live.Nodes.SelectMany(n => n.Ports.Select(p => KeyOf(n, p))).ToList();
            if (keys.Count > 60 && MessageBox.Show(this, keys.Count + L.T(" Signale in den Trace übernehmen? Das wird sehr lang – übersichtlicher ist Rechtsklick auf einzelne Bausteine.", " signals to the trace? That gets very long – right-clicking single blocks is clearer."),
                    L.T("Alle Signale ins Trace", "All signals to trace"), MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
            _restoringTrace = true;
            try { foreach (var k in keys) _traceView.Add(k); }
            finally { _restoringTrace = false; }
            SaveTraceSignals();
            TraceInfo();
        }

        /// <summary>Trace ein-/ausklappen (Aufzeichnung läuft trotzdem weiter).</summary>
        private void ToggleTrace()
        {
            _traceOn = _split.Panel2Collapsed; _settings.Set("TraceOn", _traceOn ? "1" : "0");
            _split.Panel2Collapsed = !_traceOn;
            _traceToggle.Primary = _traceOn;
            _traceToggle.Invalidate();
            if (_traceOn) { FitTraceSplit(); _traceView.Tick(); }
        }

        private void FitTraceSplit()
        {
            if (_split.Panel2Collapsed || _split.Height < 200) return;
            try { _split.SplitterDistance = Math.Max(150, _split.Height - (TraceHeight > 0 ? Math.Max(120, TraceHeight) : 300)); } catch (Exception) { }
        }

        private void IntervalHint()
        {
            if (_interval.Value < 3) _status.Text = L.T("2 s auf eigene Gefahr: der X1 braucht pro Abfrage 1–2 s und ist dann fast dauernd mit der Logikseite beschäftigt.", "2 s at your own risk: the X1 needs 1–2 s per query and is then almost constantly busy with the logic page.");
        }

        private bool _restoringTrace;

        /// <summary>
        /// Nach einer Änderung der Logik im X1 haben Bausteine neue Nummern: Signale im Trace auf die Spur mit gleichem Blatt,
        /// Baustein und Anschluss umhängen (Verlauf wandert mit), auch gemerkte Signale nach einem Neustart.
        /// </summary>
        private void RebindTrace()
        {
            var moved = 0;
            foreach (var kv in _trace.Renamed)
                if (_traceView.Contains(kv.Key)) { _traceView.RenameSignal(kv.Key, kv.Value); moved++; }
            foreach (var key in _traceView.Keys)
            {
                if (_trace.Get(key) != null) continue;
                var s = _trace.FindMoved(key, _traceView.Keys);
                if (s == null) continue;
                _traceView.RenameSignal(key, s.Key);
                moved++;
            }
            if (moved > 0) Say(moved + L.T(" Signal", " signal") + (moved == 1 ? "" : L.T("e", "s")) + L.T(" im Trace nach Änderung der Logik neu zugeordnet.", " in the trace re-assigned after the logic changed."), State.Ok);
        }

        private void SaveTraceSignals()
        {
            if (_restoringTrace) return;
            _settings.SetList("Signals", _traceView.Keys);
        }

        private void TraceInfo()
        {
            _traceInfo.Text = !_trace.Started.HasValue ? L.T("Aufzeichnung startet mit „Beobachten“", "Recording starts with “Observe”")
                : L.T("aufgezeichnet seit ", "recording since ") + _trace.Started.Value.ToString("HH:mm:ss") + " · " + _trace.Samples + L.T(" Abfragen · ", " queries · ") + _traceView.Count + L.T(" Signale im Trace · Mausrad = Zeit zoomen, Ziehen = zurück, Rechtsklick = Signal", " signals in trace · wheel = zoom time, drag = back, right-click = signal");
        }

        private void SaveTraceCsv()
        {
            if (_traceView.Count == 0 || !_trace.Started.HasValue) { Say(L.T("Trace: erst Signale hinzufügen und aufzeichnen.", "Trace: add signals and record first."), State.Warn); return; }
            using (var dlg = new SaveFileDialog { Filter = "CSV (*.csv)|*.csv", FileName = "x1-trace-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".csv", Title = L.T("Trace als CSV (Excel)", "Trace as CSV (Excel)") })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    File.WriteAllText(dlg.FileName, _trace.ToCsv(_traceView.Keys), new System.Text.UTF8Encoding(true));
                    Say(L.T("Trace gespeichert: ", "Trace saved: ") + dlg.FileName, State.Ok);
                }
                catch (Exception ex) { Say(L.T("Trace nicht gespeichert: ", "Trace not saved: ") + ex.Message, State.Bad); }
            }
        }

        // ------------------------------------------------------------ Rohdaten

        private void SaveRaw()
        {
            if (_lastRaw == null) return;
            using (var dlg = new SaveFileDialog { Filter = "JSON (*.json)|*.json", FileName = "x1-logik-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".json", Title = L.T("Rohdaten der Logikseite (Passwörter maskiert)", "Raw data of the logic page (passwords masked)") })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    File.WriteAllText(dlg.FileName, X1LogicParser.MaskedJson(_lastRaw));
                    Say(L.T("Rohdaten gespeichert (Passwort-Eingänge maskiert): ", "Raw data saved (password inputs masked): ") + dlg.FileName, State.Ok);
                }
                catch (Exception ex) { Say(L.T("Rohdaten nicht gespeichert: ", "Raw data not saved: ") + ex.Message, State.Bad); }
            }
        }

        private void Say(string text, State s)
        {
            _status.Text = text;
            _status.ForeColor = s == State.Bad ? Pal.Bad : s == State.Warn ? Pal.Warn : s == State.Ok ? Pal.Ok : Pal.Muted;
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            Stop();
            base.OnFormClosing(e);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { _fade.Dispose(); if (_cts != null) _cts.Cancel(); }
            base.Dispose(disposing);
        }
    }
}
