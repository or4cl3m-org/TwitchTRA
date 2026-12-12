using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web;
using System.Windows.Forms;

namespace TwitchTRA
{
    static class Program
    {
        [STAThread]
        static void Main()
        {
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new Dashboard());
        }
    }

    class Dashboard : Form
    {
        const string Redirect = "http://localhost:17563/callback";
        readonly Button login = new Button();
        readonly Button logout = new Button();
        readonly Button refresh = new Button();
        readonly Button updates = new Button();
        readonly CheckBox hideLiveViewers = new CheckBox();
        readonly Label status = new Label();
        readonly Label modStatus = new Label();
        readonly Label followersValue = new Label();
        readonly Label viewersValue = new Label();
        readonly Label peakValue = new Label();
        readonly Label changesValue = new Label();
        readonly DataGridView games = new DataGridView();
        readonly DataGridView changes = new DataGridView();
        readonly DataGridView moderation = new DataGridView();
        readonly DataGridView events = new DataGridView();
        readonly DataGridView support = new DataGridView();
        readonly DataGridView statisticsDays = new DataGridView();
        readonly DataGridView statisticsGames = new DataGridView();
        readonly DataGridView clipsGrid = new DataGridView();
        readonly Label statisticsSummary = new Label();
        readonly Label statisticsInfo = new Label();
        readonly Label clipsStatus = new Label();
        readonly Label supportSummary = new Label();
        readonly Label supportStatus = new Label();
        readonly ToolTip statusTip = new ToolTip();
        readonly Button week = new Button();
        readonly Button month = new Button();
        readonly Label period = new Label();
        readonly Label eventInfo = new Label();
        readonly Panel chart = new Panel();
        readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
        readonly Color surface = Color.FromArgb(29, 32, 46);
        readonly Color muted = Color.FromArgb(160, 165, 184);
        CancellationTokenSource moderationCancel;
        TwitchApi api;
        History history;
        List<TwitchClip> clips = new List<TwitchClip>();
        string clipsError;
        bool busy;
        bool weekly = true;
        DateTime eventDate = DateTime.Today;
        int? activeSubscriptions;
        bool loadingPreferences;
        Sample lastStream;
        LastBroadcast lastBroadcast;
        string lastBroadcastError;
        DateTime lastUpdate;
        string renderedLiveStatus;

        public Dashboard()
        {
            Text = "TwitchTRA – Creator Dashboard";
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            MinimumSize = new Size(900, 680);
            Size = new Size(1200, 820);
            StartPosition = FormStartPosition.CenterScreen;
            Font = new Font("Segoe UI", 9);
            BackColor = Color.FromArgb(20, 22, 32);
            ForeColor = Color.FromArgb(235, 236, 243);

            var root = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(24, 16, 24, 18), ColumnCount = 1, RowCount = 6 };
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 72));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 52));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 98));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 42));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 58));
            Controls.Add(root);

            var header = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1 };
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            var brand = new Label { Text = "TWITCH  /  TRA", Font = new Font("Segoe UI", 17, FontStyle.Bold), ForeColor = Color.White, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft };
            header.Controls.Add(brand, 0, 0);
            var controls = new FlowLayoutPanel { AutoSize = true, Anchor = AnchorStyles.Right, WrapContents = false };
            ConfigureButton(login, "Mit Twitch verbinden");
            ConfigureButton(logout, "Abmelden");
            ConfigureButton(refresh, "Aktualisieren");
            ConfigureButton(updates, "Updates");
            login.BackColor = Color.FromArgb(116, 72, 218);
            controls.Controls.Add(login);
            controls.Controls.Add(refresh);
            controls.Controls.Add(updates);
            controls.Controls.Add(logout);
            header.Controls.Add(controls, 1, 0);
            root.Controls.Add(header, 0, 0);

            var statusBox = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 2 };
            statusBox.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            statusBox.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            statusBox.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
            statusBox.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
            status.Dock = DockStyle.Fill;
            status.ForeColor = muted;
            status.AutoEllipsis = true;
            status.Text = "Verbinde deinen Twitch-Kanal, um Statistiken zu erfassen.";
            modStatus.Dock = DockStyle.Fill;
            modStatus.ForeColor = muted;
            modStatus.AutoEllipsis = true;
            modStatus.Text = "EventSub: nicht verbunden";
            statusBox.Controls.Add(status, 0, 0);
            statusBox.Controls.Add(modStatus, 0, 1);
            hideLiveViewers.Text = "Live-Zuschauer verbergen";
            hideLiveViewers.AutoSize = true;
            hideLiveViewers.ForeColor = Color.White;
            hideLiveViewers.Anchor = AnchorStyles.Right;
            statusTip.SetToolTip(hideLiveViewers, "Verbirgt nur die aktuelle Live-Zahl. Verlauf und Statistiken bleiben sichtbar.");
            statusBox.Controls.Add(hideLiveViewers, 1, 0);
            statusBox.SetRowSpan(hideLiveViewers, 2);
            root.Controls.Add(statusBox, 0, 1);

            var cards = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 4, RowCount = 1 };
            for (int i = 0; i < 4; i++) cards.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25));
            cards.Controls.Add(StatCard("FOLLOWER", followersValue), 0, 0);
            cards.Controls.Add(StatCard("Ø ZUSCHAUER", viewersValue), 1, 0);
            cards.Controls.Add(StatCard("MAX. ZUSCHAUER", peakValue), 2, 0);
            cards.Controls.Add(StatCard("FOLLOW-ÄNDERUNGEN", changesValue), 3, 0);
            root.Controls.Add(cards, 0, 2);
            root.Controls.Add(new Label { Text = "ÜBERSICHT  /  ZUSCHAUERVERLAUF", Font = new Font("Segoe UI", 10, FontStyle.Bold), ForeColor = muted, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft }, 0, 3);

            var chartBox = new Panel { Dock = DockStyle.Fill, Padding = new Padding(14), BackColor = surface, Margin = new Padding(0, 0, 0, 12) };
            chart.Dock = DockStyle.Fill;
            chart.BackColor = surface;
            chart.Paint += DrawChart;
            chartBox.Controls.Add(chart);
            root.Controls.Add(chartBox, 0, 4);

            var tabs = new TabControl { Dock = DockStyle.Fill, DrawMode = TabDrawMode.OwnerDrawFixed, SizeMode = TabSizeMode.Fixed, ItemSize = new Size(155, 34) };
            tabs.DrawItem += (s, e) => {
                bool selected = e.Index == tabs.SelectedIndex;
                using (var background = new SolidBrush(selected ? surface : BackColor))
                using (var text = new SolidBrush(selected ? Color.White : muted))
                {
                    e.Graphics.FillRectangle(background, e.Bounds);
                    var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
                    e.Graphics.DrawString(tabs.TabPages[e.Index].Text, Font, text, e.Bounds, format);
                    format.Dispose();
                    if (selected) e.Graphics.FillRectangle(Brushes.MediumPurple, e.Bounds.Left, e.Bounds.Bottom - 3, e.Bounds.Width, 3);
                }
            };
            var gamesTab = new TabPage("Kategorien") { BackColor = surface, Padding = new Padding(3) };
            var followsTab = new TabPage("Follower-Änderungen") { BackColor = surface, Padding = new Padding(3) };
            var moderationTab = new TabPage("Moderation") { BackColor = surface, Padding = new Padding(3) };
            var eventsTab = new TabPage("Ereignisse") { BackColor = surface, Padding = new Padding(3) };
            var supportTab = new TabPage("Abos & Bits") { BackColor = surface, Padding = new Padding(3) };
            var statisticsTab = new TabPage("Statistik") { BackColor = surface, Padding = new Padding(3) };
            var clipsTab = new TabPage("Clips (24h)") { BackColor = surface, Padding = new Padding(3) };
            ConfigureGrid(games);
            ConfigureGrid(changes);
            ConfigureGrid(moderation);
            ConfigureGrid(events);
            ConfigureGrid(support);
            games.Columns.Add("game", "Kategorie");
            games.Columns.Add("average", "Ø Zuschauer");
            games.Columns.Add("peak", "Maximum");
            games.Columns.Add("samples", "Stichproben");
            changes.Columns.Add("time", "Erkannt am");
            changes.Columns.Add("kind", "Änderung");
            changes.Columns.Add("name", "Name");
            moderation.Columns.Add("time", "Erfasst am");
            moderation.Columns.Add("moderator", "Moderator");
            moderation.Columns.Add("action", "Aktion");
            moderation.Columns.Add("target", "Betroffen");
            moderation.Columns.Add("details", "Grund");
            moderation.Columns.Add("source", "Shared-Chat-Kanal");
            events.Columns.Add("time", "Erfasst am");
            events.Columns.Add("category", "Bereich");
            events.Columns.Add("action", "Ereignis");
            events.Columns.Add("person", "Betroffen");
            events.Columns.Add("moderator", "Moderator");
            events.Columns.Add("details", "Details");
            foreach (DataGridViewColumn column in events.Columns) column.SortMode = DataGridViewColumnSortMode.NotSortable;
            support.Columns.Add("time", "Erfasst am");
            support.Columns.Add("kind", "Ereignis");
            support.Columns.Add("user", "Nutzer");
            support.Columns.Add("details", "Details");
            gamesTab.Controls.Add(games);
            followsTab.Controls.Add(changes);
            moderationTab.Controls.Add(moderation);
            eventsTab.Controls.Add(CreateEventsView());
            supportTab.Controls.Add(CreateSupportView());
            statisticsTab.Controls.Add(CreateStatisticsView());
            clipsTab.Controls.Add(CreateClipsView());
            tabs.TabPages.Add(gamesTab);
            tabs.TabPages.Add(followsTab);
            tabs.TabPages.Add(moderationTab);
            tabs.TabPages.Add(eventsTab);
            tabs.TabPages.Add(supportTab);
            tabs.TabPages.Add(statisticsTab);
            tabs.TabPages.Add(clipsTab);
            root.Controls.Add(tabs, 0, 5);

            login.Click += async (s, e) => await Run(Login);
            refresh.Click += async (s, e) => await Run(async () => { StartModeration(); await UpdateData(); });
            logout.Click += (s, e) => Logout();
            updates.Click += async (s, e) => await Run(CheckForUpdates);
            hideLiveViewers.CheckedChanged += (s, e) => SaveViewerPreference();
            timer.Interval = 60000;
            timer.Tick += async (s, e) => { if (!busy && api != null) await Run(UpdateData); };
            Shown += async (s, e) => await Run(async () => { LoadViewerPreference(); await Restore(); });
            FormClosed += (s, e) => { timer.Stop(); StopModeration(); };
            Render();
            SetButtons();
        }

        async Task CheckForUpdates()
        {
            try
            {
                var updater = new GitHubUpdates();
                var release = await updater.Check();
                if (release == null)
                {
                    MessageBox.Show(this, "TwitchTRA ist auf dem neuesten Stand (Version " + GitHubUpdates.CurrentVersion + ").", "Updates", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                string executable = GitHubUpdates.InstalledExecutable();
                if (MessageBox.Show(this, "Version " + release.Version + " ist verfügbar. Das Update herunterladen, installieren und TwitchTRA neu starten?", "Update verfügbar", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
                string candidate = await updater.Download(release, Path.GetDirectoryName(executable));
                try { GitHubUpdates.InstallAfterExit(executable, candidate, release); }
                catch { File.Delete(candidate); throw; }
                Close();
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Updateprüfung oder Installation fehlgeschlagen: " + ex.Message, "Updates", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        void LoadViewerPreference()
        {
            var preferences = Store.LoadPreferences();
            loadingPreferences = true;
            try { hideLiveViewers.Checked = preferences.HideLiveViewers; }
            finally { loadingPreferences = false; }
        }
        void SaveViewerPreference()
        {
            if (loadingPreferences) return;
            try { Store.SavePreferences(new Preferences { HideLiveViewers = hideLiveViewers.Checked }); }
            catch (Exception ex)
            {
                loadingPreferences = true;
                try { hideLiveViewers.Checked = !hideLiveViewers.Checked; }
                finally { loadingPreferences = false; }
                status.Text = "Einstellung konnte nicht gespeichert werden: " + ex.Message;
                return;
            }
            if (renderedLiveStatus != null && status.Text == renderedLiveStatus) RenderLiveStatus();
        }
        void RenderLiveStatus()
        {
            string live = lastStream == null ? "Offline" : hideLiveViewers.Checked
                ? "Live: Zuschauerzahl ausgeblendet · " + lastStream.Game
                : "Live: " + lastStream.Viewers + " Zuschauer · " + lastStream.Game;
            string last = lastBroadcast == null
                ? "Letzter Stream: " + (lastBroadcastError == null ? "keine Aufzeichnung" : "nicht abrufbar")
                : "Letzter Stream (" + lastBroadcast.CreatedAtUtc.ToLocalTime().ToString("dd.MM.yyyy") + "): "
                    + lastBroadcast.Views.ToString("N0") + " Aufrufe · " + lastBroadcast.DurationText;
            renderedLiveStatus = "Angemeldet als " + api.Login + " · " + live + " · " + last + " · Aktualisiert: " + lastUpdate.ToString("HH:mm:ss");
            status.Text = renderedLiveStatus;
            string tip = renderedLiveStatus;
            if (lastBroadcast != null) tip += "\nLetzter Stream: " + lastBroadcast.Title;
            if (lastBroadcastError != null) tip += "\nLetzter Stream nicht abrufbar: " + lastBroadcastError;
            statusTip.SetToolTip(status, tip);
        }

        Control CreateStatisticsView()
        {
            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, BackColor = surface };
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            statisticsSummary.Dock = DockStyle.Fill;
            statisticsSummary.ForeColor = Color.White;
            statisticsSummary.AutoEllipsis = true;
            statisticsSummary.Font = new Font("Segoe UI", 9, FontStyle.Bold);
            statisticsInfo.Dock = DockStyle.Fill;
            statisticsInfo.ForeColor = muted;
            ConfigureGrid(statisticsDays);
            ConfigureGrid(statisticsGames);
            statisticsDays.Columns.Add("date", "Tag");
            statisticsDays.Columns.Add("average", "Ø Zuschauer");
            statisticsDays.Columns.Add("peak", "Maximum");
            statisticsDays.Columns.Add("samples", "Stichproben");
            statisticsDays.Columns.Add("games", "Spiele / Kategorien");
            statisticsGames.Columns.Add("game", "Spiel / Kategorie");
            statisticsGames.Columns.Add("average", "Ø Zuschauer");
            statisticsGames.Columns.Add("peak", "Maximum");
            statisticsGames.Columns.Add("samples", "Stichproben");
            foreach (DataGridViewColumn column in statisticsDays.Columns) column.SortMode = DataGridViewColumnSortMode.NotSortable;
            var detailTabs = new TabControl { Dock = DockStyle.Fill };
            var dailyTab = new TabPage("Tagesverlauf") { BackColor = surface };
            var gameTab = new TabPage("Spiele") { BackColor = surface };
            dailyTab.Controls.Add(statisticsDays);
            gameTab.Controls.Add(statisticsGames);
            detailTabs.TabPages.Add(dailyTab);
            detailTabs.TabPages.Add(gameTab);
            layout.Controls.Add(statisticsSummary, 0, 0);
            layout.Controls.Add(statisticsInfo, 0, 1);
            layout.Controls.Add(detailTabs, 0, 2);
            return layout;
        }

        void RenderStatistics()
        {
            statisticsDays.Rows.Clear();
            statisticsGames.Rows.Clear();
            if (history == null)
            {
                statisticsSummary.Text = "Letzte 30 Tage · Zuschauer und Spiele";
                statisticsInfo.Text = "Verbinde deinen Kanal, um gespeicherte Live-Stichproben anzuzeigen.";
                return;
            }
            var report = new ThirtyDayStatistics(history, DateTime.Today);
            statisticsSummary.Text = report.Start.ToString("dd.MM.yyyy") + " – " + report.End.AddDays(-1).ToString("dd.MM.yyyy")
                + "    |    Ø Zuschauer: " + (report.Total.Average.HasValue ? report.Total.Average.Value.ToString("N1") : "–")
                + "    |    Maximum: " + (report.Total.Peak.HasValue ? report.Total.Peak.Value.ToString("N0") : "–")
                + "    |    Spiele: " + report.Games.Count.ToString("N0");
            statisticsInfo.Text = (report.Total.Count == 0 ? "Keine Live-Stichproben im Zeitraum." : report.Total.Count.ToString("N0") + " Live-Stichproben.")
                + " Letzte 30 Kalendertage inkl. heute · Lokalzeit.\nNur lokale Erfassung; Ø aus Stichproben. Fehlende Tage sind keine null Zuschauer.";
            foreach (var day in report.Days.AsEnumerable().Reverse())
                statisticsDays.Rows.Add(day.Date.ToString("dd.MM.yyyy"),
                    day.Average.HasValue ? day.Average.Value.ToString("N1") : "–",
                    day.Peak.HasValue ? day.Peak.Value.ToString("N0") : "–", day.Count,
                    day.Count == 0 ? "Keine Erfassung" : day.Games);
            foreach (var game in report.Games)
                statisticsGames.Rows.Add(game.Game, game.Average.Value.ToString("N1"), game.Peak.Value, game.Count);
            statusTip.SetToolTip(statisticsSummary, statisticsSummary.Text);
        }

        Control CreateClipsView()
        {
            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, BackColor = surface };
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            clipsStatus.Dock = DockStyle.Fill;
            clipsStatus.ForeColor = muted;
            clipsStatus.AutoEllipsis = true;
            ConfigureGrid(clipsGrid);
            clipsGrid.Columns.Add("created", "Erstellt am");
            clipsGrid.Columns.Add("title", "Clip");
            clipsGrid.Columns.Add(new DataGridViewLinkColumn {
                Name = "url", HeaderText = "Twitch-Link", TrackVisitedState = false,
                LinkColor = Color.FromArgb(190, 160, 255), ActiveLinkColor = Color.White
            });
            clipsGrid.CellContentClick += (s, e) => {
                if (e.RowIndex < 0 || e.ColumnIndex != clipsGrid.Columns["url"].Index) return;
                string url = Convert.ToString(clipsGrid.Rows[e.RowIndex].Cells["url"].Value);
                try { Process.Start(url); }
                catch (Exception ex) { status.Text = "Twitch-Link konnte nicht geöffnet werden: " + ex.Message; }
            };
            layout.Controls.Add(clipsStatus, 0, 0);
            layout.Controls.Add(clipsGrid, 0, 1);
            return layout;
        }

        void RenderClips()
        {
            clipsGrid.Rows.Clear();
            if (api == null)
            {
                clipsStatus.Text = "Verbinde deinen Kanal, um Clips der letzten 24 Stunden abzurufen.";
                return;
            }
            DateTime end = DateTime.UtcNow;
            DateTime start = end.AddHours(-24);
            var recent = clips.Where(x => x.CreatedAt >= start && x.CreatedAt <= end)
                .OrderByDescending(x => x.CreatedAt).ToList();
            clipsStatus.Text = recent.Count == 0
                ? "Keine Clips in den letzten 24 Stunden. Es werden ausschließlich Twitch-Links angezeigt."
                : recent.Count + " Clip(s) der letzten 24 Stunden · ausschließlich Links zu Twitch.";
            if (clipsError != null)
                clipsStatus.Text = "Clips konnten nicht aktualisiert werden: " + clipsError
                    + (recent.Count == 0 ? "" : " · " + recent.Count + " aktuelle Clip(s) aus dem letzten Abruf.");
            foreach (var clip in recent)
                clipsGrid.Rows.Add(clip.CreatedAt.ToLocalTime().ToString("g"), clip.Title, clip.Url);
        }

        Control CreateSupportView()
        {
            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, BackColor = surface };
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 28));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            supportSummary.Dock = DockStyle.Fill;
            supportSummary.ForeColor = Color.White;
            supportSummary.Font = new Font("Segoe UI", 9, FontStyle.Bold);
            supportStatus.Dock = DockStyle.Fill;
            supportStatus.ForeColor = muted;
            supportStatus.AutoEllipsis = true;
            supportStatus.Text = "Abo-Zahl nicht abgerufen. Ereignisse nur bei aktiver Verbindung.";
            layout.Controls.Add(supportSummary, 0, 0);
            layout.Controls.Add(supportStatus, 0, 1);
            layout.Controls.Add(support, 0, 2);
            return layout;
        }

        Control CreateEventsView()
        {
            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, BackColor = surface };
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 25));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            var controls = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false };
            var previous = new Button();
            var next = new Button();
            var today = new Button();
            ConfigureButton(week, "Woche");
            ConfigureButton(month, "Monat");
            ConfigureButton(previous, "‹");
            ConfigureButton(next, "›");
            ConfigureButton(today, "Heute");
            period.AutoSize = false;
            period.Width = 220;
            period.Height = 40;
            period.TextAlign = ContentAlignment.MiddleCenter;
            period.ForeColor = Color.White;
            controls.Controls.Add(week);
            controls.Controls.Add(month);
            controls.Controls.Add(previous);
            controls.Controls.Add(period);
            controls.Controls.Add(next);
            controls.Controls.Add(today);
            week.Click += (s, e) => { weekly = true; RenderEvents(); };
            month.Click += (s, e) => { weekly = false; RenderEvents(); };
            previous.Click += (s, e) => {
                DateTime start = EventTimeline.PeriodStart(eventDate, weekly);
                eventDate = weekly ? start.AddDays(-7) : start.AddMonths(-1);
                RenderEvents();
            };
            next.Click += (s, e) => { eventDate = EventTimeline.NextPeriod(EventTimeline.PeriodStart(eventDate, weekly), weekly); RenderEvents(); };
            today.Click += (s, e) => { eventDate = DateTime.Today; RenderEvents(); };
            eventInfo.Dock = DockStyle.Fill;
            eventInfo.ForeColor = muted;
            layout.Controls.Add(controls, 0, 0);
            layout.Controls.Add(eventInfo, 0, 1);
            layout.Controls.Add(events, 0, 2);
            return layout;
        }

        Panel StatCard(string title, Label value)
        {
            var card = new Panel { Dock = DockStyle.Fill, BackColor = surface, Margin = new Padding(0, 0, 10, 0), Padding = new Padding(15, 10, 15, 8) };
            var caption = new Label { Text = title, ForeColor = muted, Font = new Font("Segoe UI", 8, FontStyle.Bold), Dock = DockStyle.Top, Height = 22 };
            value.Text = "–";
            value.ForeColor = Color.White;
            value.Font = new Font("Segoe UI", 20, FontStyle.Bold);
            value.Dock = DockStyle.Fill;
            card.Controls.Add(value);
            card.Controls.Add(caption);
            return card;
        }
        static void ConfigureButton(Button button, string text)
        {
            button.Text = text;
            button.AutoSize = true;
            button.Padding = new Padding(12, 6, 12, 6);
            button.FlatStyle = FlatStyle.Flat;
            button.FlatAppearance.BorderSize = 0;
            button.BackColor = Color.FromArgb(43, 46, 63);
            button.ForeColor = Color.White;
            button.Cursor = Cursors.Hand;
        }
        static void ConfigureGrid(DataGridView grid)
        {
            grid.Dock = DockStyle.Fill;
            grid.ReadOnly = true;
            grid.AllowUserToAddRows = false;
            grid.AllowUserToDeleteRows = false;
            grid.RowHeadersVisible = false;
            grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
            grid.BackgroundColor = Color.FromArgb(29, 32, 46);
            grid.BorderStyle = BorderStyle.None;
            grid.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
            grid.GridColor = Color.FromArgb(50, 53, 68);
            grid.EnableHeadersVisualStyles = false;
            grid.ColumnHeadersDefaultCellStyle.BackColor = Color.FromArgb(38, 41, 58);
            grid.ColumnHeadersDefaultCellStyle.ForeColor = Color.FromArgb(191, 194, 210);
            grid.ColumnHeadersHeight = 38;
            grid.DefaultCellStyle.BackColor = Color.FromArgb(29, 32, 46);
            grid.DefaultCellStyle.ForeColor = Color.FromArgb(235, 236, 243);
            grid.DefaultCellStyle.SelectionBackColor = Color.FromArgb(82, 60, 130);
            grid.DefaultCellStyle.SelectionForeColor = Color.White;
            grid.RowTemplate.Height = 34;
        }
        void SetButtons()
        {
            login.Enabled = !busy && api == null;
            logout.Enabled = !busy && api != null;
            refresh.Enabled = !busy && api != null;
            updates.Enabled = !busy;
        }
        async Task Run(Func<Task> action)
        {
            if (busy) return;
            busy = true;
            SetButtons();
            try { await action(); }
            catch (SessionExpiredException ex)
            {
                timer.Stop();
                StopModeration();
                api = null;
                history = null;
                activeSubscriptions = null;
                clips.Clear();
                lastStream = null;
                lastBroadcast = null;
                lastBroadcastError = null;
                supportStatus.Text = "Abo-Zahl nicht abgerufen. Ereignisse nur bei aktiver Verbindung.";
                if (!IsDisposed) Render();
                try { Store.DeleteTokens(); }
                catch (Exception deletionError)
                {
                    if (!IsDisposed) status.Text = ex.Message + " Lokale Sitzung konnte nicht entfernt werden: " + deletionError.Message;
                    return;
                }
                if (!IsDisposed) status.Text = ex.Message;
            }
            catch (Exception ex)
            {
                if (!IsDisposed) status.Text = "Fehler: " + ex.Message;
            }
            finally { busy = false; if (!IsDisposed) SetButtons(); }
        }
        async Task Restore()
        {
            Tokens tokens = Store.LoadTokens();
            if (tokens == null) return;
            if (String.IsNullOrWhiteSpace(AppConfig.ClientId) || tokens.ClientId != AppConfig.ClientId.Trim())
            {
                status.Text = "Die konfigurierte Client-ID fehlt oder wurde geändert. Bitte neu verbinden.";
                return;
            }
            var candidate = new TwitchApi(tokens);
            status.Text = "Twitch-Sitzung wird geprüft …";
            await candidate.Validate();
            api = candidate;
            history = Store.LoadHistory(api.UserId);
            Render();
            timer.Start();
            StartModeration();
            await UpdateData();
        }
        async Task Login()
        {
            string id = AppConfig.ClientId.Trim();
            if (id.Length == 0) throw new InvalidOperationException("Die Twitch Client-ID wurde vom Entwickler noch nicht in AppConfig.cs eingerichtet.");
            var candidate = new TwitchApi(new Tokens { ClientId = id });
            string verifier = TwitchApi.RandomString();
            string state = TwitchApi.RandomString();
            string url = "https://id.twitch.tv/oauth2/authorize?response_type=code&client_id=" + Uri.EscapeDataString(id)
                + "&redirect_uri=" + Uri.EscapeDataString(Redirect)
                + "&scope=" + Uri.EscapeDataString(String.Join(" ", TwitchApi.RequiredScopes))
                + "&state=" + Uri.EscapeDataString(state)
                + "&code_challenge=" + Uri.EscapeDataString(TwitchApi.Challenge(verifier))
                + "&code_challenge_method=S256";
            status.Text = "Twitch-Anmeldung im Browser abschließen …";
            string code = await ReceiveCode(url, state);
            await candidate.Exchange(code, verifier, Redirect);
            await candidate.Validate();
            History loaded = Store.LoadHistory(candidate.UserId);
            Store.SaveTokens(candidate.Tokens);
            api = candidate;
            history = loaded;
            Render();
            timer.Start();
            StartModeration();
            await UpdateData();
        }
        async void StartModeration()
        {
            StopModeration();
            var source = new CancellationTokenSource();
            moderationCancel = source;
            var activeApi = api;
            modStatus.Text = "EventSub: Verbindung wird hergestellt …";
            var listener = new ModerationListener(activeApi,
                action => {
                    if (source.IsCancellationRequested || api != activeApi || history == null) return;
                    if (String.IsNullOrEmpty(action.MessageId)) throw new InvalidDataException("EventSub-Nachricht ohne ID.");
                    if (history.Moderation.Any(x => x.MessageId == action.MessageId)) return;
                    history.Moderation.Add(action);
                    try { Store.SaveHistory(api.UserId, history); }
                    catch { history.Moderation.RemoveAt(history.Moderation.Count - 1); throw; }
                    Render();
                },
                action => {
                    if (source.IsCancellationRequested || api != activeApi || history == null) return;
                    if (String.IsNullOrEmpty(action.MessageId)) throw new InvalidDataException("EventSub-Nachricht ohne ID.");
                    if (history.SupportEvents.Any(x => x.MessageId == action.MessageId)) return;
                    history.SupportEvents.Add(action);
                    try { Store.SaveHistory(api.UserId, history); }
                    catch { history.SupportEvents.RemoveAt(history.SupportEvents.Count - 1); throw; }
                    Render();
                },
                text => { if (!IsDisposed && !source.IsCancellationRequested) { modStatus.Text = text; statusTip.SetToolTip(modStatus, text); } });
            try { await listener.Run(source.Token); }
            finally { if (moderationCancel == source) moderationCancel = null; source.Dispose(); }
        }
        void StopModeration()
        {
            if (moderationCancel != null) { moderationCancel.Cancel(); moderationCancel = null; }
            if (!IsDisposed) { modStatus.Text = "EventSub: nicht verbunden"; statusTip.SetToolTip(modStatus, modStatus.Text); }
        }
        static async Task<string> ReceiveCode(string url, string state)
        {
            var listener = new TcpListener(IPAddress.Loopback, 17563);
            listener.Start();
            try
            {
                Process.Start(url);
                DateTime until = DateTime.UtcNow.AddMinutes(5);
                while (DateTime.UtcNow < until)
                {
                    Task<TcpClient> accept = listener.AcceptTcpClientAsync();
                    if (await Task.WhenAny(accept, Task.Delay(until - DateTime.UtcNow)) != accept)
                        throw new TimeoutException("Anmeldung hat zu lange gedauert. Bitte erneut versuchen.");
                    using (TcpClient client = await accept)
                    using (NetworkStream stream = client.GetStream())
                    {
                        var reader = new StreamReader(stream, Encoding.ASCII);
                        Task<string> read = reader.ReadLineAsync();
                        if (await Task.WhenAny(read, Task.Delay(5000)) != read) continue;
                        string line = await read;
                        string[] parts = (line ?? "").Split(' ');
                        Uri uri;
                        if (parts.Length < 2 || parts[0] != "GET" || !Uri.TryCreate("http://localhost:17563" + parts[1], UriKind.Absolute, out uri) || uri.AbsolutePath != "/callback")
                        {
                            await Reply(stream, "Ungueltige Anfrage.");
                            continue;
                        }
                        var query = HttpUtility.ParseQueryString(uri.Query);
                        if (query["state"] != state)
                        {
                            await Reply(stream, "Anmeldung ungueltig. Bitte zum Dashboard zurueckkehren.");
                            continue;
                        }
                        if (!String.IsNullOrEmpty(query["error"]))
                        {
                            await Reply(stream, "Anmeldung abgebrochen. Sie koennen dieses Fenster schliessen.");
                            throw new InvalidOperationException("Twitch-Anmeldung abgelehnt: " + query["error"]);
                        }
                        if (String.IsNullOrEmpty(query["code"]))
                        {
                            await Reply(stream, "Anmeldung unvollstaendig.");
                            continue;
                        }
                        await Reply(stream, "Anmeldung empfangen. Sie koennen dieses Fenster schliessen und zum Dashboard zurueckkehren.");
                        return query["code"];
                    }
                }
                throw new TimeoutException("Anmeldung hat zu lange gedauert. Bitte erneut versuchen.");
            }
            finally { listener.Stop(); }
        }
        static async Task Reply(NetworkStream stream, string message)
        {
            byte[] body = Encoding.UTF8.GetBytes(message);
            byte[] headers = Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: text/plain; charset=utf-8\r\nCache-Control: no-store\r\nContent-Length: " + body.Length + "\r\nConnection: close\r\n\r\n");
            await stream.WriteAsync(headers, 0, headers.Length);
            await stream.WriteAsync(body, 0, body.Length);
        }
        async Task UpdateData()
        {
            if (api == null) return;
            status.Text = "Aktualisiere Twitch-Daten …";
            await api.Validate();
            try
            {
                clips = await api.GetClips(DateTime.UtcNow);
                clipsError = null;
            }
            catch (HttpRequestException ex)
            {
                clipsError = ex.Message;
            }
            catch (TaskCanceledException ex)
            {
                clipsError = ex.Message;
            }
            catch (InvalidDataException ex)
            {
                clipsError = ex.Message;
            }
            try
            {
                lastBroadcast = await api.GetLastBroadcast();
                lastBroadcastError = null;
            }
            catch (HttpRequestException ex)
            {
                lastBroadcastError = ex.Message;
            }
            catch (TaskCanceledException ex)
            {
                lastBroadcastError = ex.Message;
            }
            catch (InvalidDataException ex)
            {
                lastBroadcastError = ex.Message;
            }
            var stream = await api.GetStream();
            if (stream != null)
            {
                history.Samples.Add(stream);
                try { Store.SaveHistory(api.UserId, history); }
                catch { history.Samples.RemoveAt(history.Samples.Count - 1); throw; }
            }
            Render();
            try
            {
                activeSubscriptions = await api.GetSubscriptionCount();
                supportStatus.Text = "Aktive Abo-Zahl von Twitch · Ereignisse nur bei aktiver Verbindung";
            }
            catch (HttpRequestException ex)
            {
                activeSubscriptions = null;
                supportStatus.Text = "Abo-Zahl nicht verfügbar: " + ex.Message;
            }
            catch (TaskCanceledException ex)
            {
                activeSubscriptions = null;
                supportStatus.Text = "Abo-Zahl nicht verfügbar: " + ex.Message;
            }
            statusTip.SetToolTip(supportStatus, supportStatus.Text);
            Render();
            var followers = await api.GetFollowers();
            var updated = new History {
                Samples = history.Samples, Followers = history.Followers,
                Changes = new List<FollowChange>(history.Changes), Moderation = history.Moderation,
                SupportEvents = history.SupportEvents, HasBaseline = history.HasBaseline
            };
            updated.CompareFollowers(followers, DateTime.UtcNow);
            Store.SaveHistory(api.UserId, updated);
            history = updated;
            Render();
            lastStream = stream;
            lastUpdate = DateTime.Now;
            RenderLiveStatus();
        }
        void Logout()
        {
            try
            {
                Store.DeleteTokens();
                timer.Stop();
                StopModeration();
                api = null;
                history = null;
                activeSubscriptions = null;
                clips.Clear();
                lastStream = null;
                lastBroadcast = null;
                lastBroadcastError = null;
                supportStatus.Text = "Abo-Zahl nicht abgerufen. Ereignisse nur bei aktiver Verbindung.";
                Render();
                status.Text = "Abgemeldet. Lokale Statistiken bleiben erhalten.";
                SetButtons();
            }
            catch (Exception ex) { status.Text = "Abmelden fehlgeschlagen: " + ex.Message; }
        }
        void Render()
        {
            games.Rows.Clear();
            changes.Rows.Clear();
            moderation.Rows.Clear();
            support.Rows.Clear();
            RenderEvents();
            RenderStatistics();
            RenderClips();
            if (history == null)
            {
                followersValue.Text = viewersValue.Text = peakValue.Text = changesValue.Text = "–";
                supportSummary.Text = "Aktive Abos: –    |    Erfasste Abo-Ereignisse und Bits: –";
                chart.Invalidate();
                return;
            }
            followersValue.Text = history.HasBaseline ? history.Followers.Count.ToString("N0") : "–";
            viewersValue.Text = history.Samples.Count == 0 ? "–" : history.Samples.Average(x => x.Viewers).ToString("N1");
            peakValue.Text = history.Samples.Count == 0 ? "–" : history.Samples.Max(x => x.Viewers).ToString("N0");
            changesValue.Text = history.Changes.Count.ToString("N0");
            foreach (var group in history.Samples.GroupBy(x => String.IsNullOrEmpty(x.GameId) ? "none" : x.GameId)
                .OrderByDescending(g => g.Average(x => x.Viewers)))
                games.Rows.Add(group.Last().Game, group.Average(x => x.Viewers).ToString("N1"), group.Max(x => x.Viewers), group.Count());
            foreach (var change in history.Changes.AsEnumerable().Reverse())
                changes.Rows.Add(change.AtUtc.ToLocalTime().ToString("g"), change.Kind, change.Name);
            foreach (var item in history.Moderation.AsEnumerable().Reverse())
                moderation.Rows.Add(item.AtUtc.ToLocalTime().ToString("g"), item.Moderator, item.Action, item.Target, item.Details, item.SourceChannel);
            supportSummary.Text = "Aktive Abos: " + (activeSubscriptions.HasValue ? activeSubscriptions.Value.ToString("N0") : "–")
                + "    |    Erfasste Abo-Eingänge: " + history.SupportEvents.Count(x => x.Kind == "Abo eingegangen").ToString("N0")
                + "    |    Abo-Enden: " + history.SupportEvents.Count(x => x.Kind == "Abo beendet").ToString("N0")
                + "    |    Erfasste Bits: " + history.SupportEvents.Sum(x => (long)x.Bits).ToString("N0");
            foreach (var entry in history.SupportEvents.AsEnumerable().Reverse())
                support.Rows.Add(entry.AtUtc.ToLocalTime().ToString("g"), entry.Kind, entry.User, EventTimeline.SupportDetails(entry));
            chart.Invalidate();
        }
        void RenderEvents()
        {
            DateTime start = EventTimeline.PeriodStart(eventDate, weekly);
            DateTime end = EventTimeline.NextPeriod(start, weekly);
            period.Text = weekly ? start.ToString("dd.MM.yyyy") + " – " + end.AddDays(-1).ToString("dd.MM.yyyy") : start.ToString("MMMM yyyy");
            week.BackColor = weekly ? Color.FromArgb(116, 72, 218) : Color.FromArgb(43, 46, 63);
            month.BackColor = weekly ? Color.FromArgb(43, 46, 63) : Color.FromArgb(116, 72, 218);
            events.Rows.Clear();
            if (history == null)
            {
                eventInfo.Text = "Verbinde deinen Kanal, um gespeicherte Ereignisse anzuzeigen.";
                return;
            }
            var entries = EventTimeline.InPeriod(history, eventDate, weekly);
            eventInfo.Text = entries.Count == 0 ? "Keine erfassten Ereignisse in diesem Zeitraum · Lokalzeit" : entries.Count + " Ereignis(se) · Erfassungszeit in Lokalzeit";
            foreach (var entry in entries)
                events.Rows.Add(entry.AtUtc.ToLocalTime().ToString("g"), entry.Category, entry.Action, entry.Person, entry.Moderator, entry.Details);
        }
        void DrawChart(object sender, PaintEventArgs e)
        {
            if (history == null || history.Samples.Count == 0)
            {
                e.Graphics.DrawString("Noch keine Live-Stichproben. Starte einen Stream, während TwitchTRA geöffnet ist.", Font, Brushes.Gray, 12, 12);
                return;
            }
            var samples = history.Samples.Skip(Math.Max(0, history.Samples.Count - 100)).ToList();
            float left = 45, right = Math.Max(left + 1, chart.ClientSize.Width - 15);
            float top = 15, bottom = Math.Max(top + 1, chart.ClientSize.Height - 30);
            int max = Math.Max(1, samples.Max(x => x.Viewers));
            e.Graphics.DrawString(max.ToString(), Font, Brushes.Gray, 0, top);
            e.Graphics.DrawString("0", Font, Brushes.Gray, 15, bottom - 10);
            using (var gridPen = new Pen(Color.FromArgb(65, 68, 84)))
                e.Graphics.DrawLine(gridPen, left, bottom, right, bottom);
            e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            PointF? previous = null;
            for (int i = 0; i < samples.Count; i++)
            {
                float x = samples.Count == 1 ? left : left + (right - left) * i / (samples.Count - 1);
                float y = bottom - (bottom - top) * samples[i].Viewers / max;
                var point = new PointF(x, y);
                if (previous.HasValue && samples[i].AtUtc - samples[i - 1].AtUtc <= TimeSpan.FromMinutes(3))
                    using (var line = new Pen(Color.FromArgb(166, 120, 255), 2))
                        e.Graphics.DrawLine(line, previous.Value, point);
                e.Graphics.FillEllipse(Brushes.MediumPurple, x - 2, y - 2, 4, 4);
                previous = point;
            }
        }
    }
}
