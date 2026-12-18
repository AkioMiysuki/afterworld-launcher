using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;

[assembly: AssemblyTitle("Launcher AfterWorld TokyoGhoul")]
[assembly: AssemblyVersion("1.0.4.0")]

namespace GmodLauncher
{
    public class LauncherWindow
    {
        public readonly Window Window;
        readonly Config config;
        readonly Settings settings = Settings.Load();
        readonly Button play, update, action, steamChoose, steamAuto;
        readonly CheckBox discord, minimize, medal;
        readonly TextBlock status, detail, percentText;
        readonly ProgressBar progress;
        Func<Task> onAction;

        enum State { Busy, Ok, Action }

        public LauncherWindow(Config config)
        {
            this.config = config;
            using (var s = Resource("Theme.xaml")) Window = (Window)XamlReader.Load(s);

            play = Find<Button>("Play");
            update = Find<Button>("Update");
            action = Find<Button>("StateAction");
            steamChoose = Find<Button>("SteamChoose");
            steamAuto = Find<Button>("SteamAuto");
            discord = Find<CheckBox>("Discord");
            minimize = Find<CheckBox>("Minimize");
            medal = Find<CheckBox>("Medal");
            status = Find<TextBlock>("Status");
            detail = Find<TextBlock>("Detail");
            percentText = Find<TextBlock>("StatePercent");
            progress = Find<ProgressBar>("Progress");

            Window.Title = config.Name;
            Find<Image>("Background").Source = LoadImage("background.jpg");
            Find<TextBlock>("Tagline").Text = string.Join("\u2009\u2009", config.Subtitle.ToUpperInvariant().ToCharArray());
            Find<TextBlock>("Version").Text = "v" + Assembly.GetExecutingAssembly().GetName().Version.ToString(3);
            Find<TextBlock>("AboutName").Text = config.Name;
            Find<TextBlock>("AboutServer").Text = "Serveur : " + config.Server;

            SetUpWindowButtons();
            SetUpPage("NavHome", "HomePage");
            SetUpPage("NavSettings", "SettingsPage");
            SetUpPage("NavAbout", "AboutPage");

            foreach (var name in new[] { "Shop", "NavShop" })
            {
                var shop = Find<Button>(name);
                if (config.ShopUrl == "") shop.Visibility = Visibility.Collapsed;
                shop.Click += (s, e) => Open(config.ShopUrl);
            }
            var discordLink = Find<Button>("NavDiscord");
            if (config.DiscordUrl == "") discordLink.Visibility = Visibility.Collapsed;
            discordLink.Click += (s, e) => Open(config.DiscordUrl);
            Find<Button>("OpenCollection").Click += (s, e) =>
                Open("https://steamcommunity.com/sharedfiles/filedetails/?id=" + config.CollectionId);

            discord.IsChecked = settings.Discord;
            minimize.IsChecked = settings.Minimize;
            discord.Click += (s, e) => { settings.Discord = discord.IsChecked == true; settings.Save(); };
            minimize.Click += (s, e) => { settings.Minimize = minimize.IsChecked == true; settings.Save(); };
            medal.IsChecked = settings.Medal;
            medal.Click += (s, e) => { settings.Medal = medal.IsChecked == true; settings.Save(); };

            play.Click += async (s, e) => await Guard(Play);
            update.Click += async (s, e) =>
            {
                Find<RadioButton>("NavHome").IsChecked = true; // la progression est sur l'accueil
                await Guard(SyncCollection);
            };
            steamChoose.Click += async (s, e) => await Guard(ChooseSteam);
            steamAuto.Click += async (s, e) => await Guard(() => UseSteam(""));
            Find<RadioButton>("NavSettings").Checked += async (s, e) => await ShowSteamPath();
            action.Click += async (s, e) => await Guard(onAction);
            Window.Loaded += async (s, e) => await Guard(Startup);
            Window.Closed += (s, e) => SteamSync.Cancel();

            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
            timer.Tick += async (s, e) => await CheckServer();
            Window.Loaded += async (s, e) => { timer.Start(); await CheckServer(); };
            Window.Closed += (s, e) => timer.Stop();
        }

        T Find<T>(string name) where T : class { return (T)Window.FindName(name); }

        static Stream Resource(string name) { return Assembly.GetExecutingAssembly().GetManifestResourceStream(name); }

        static BitmapSource LoadImage(string name)
        {
            using (var s = Resource(name)) return BitmapFrame.Create(s, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        }

        static void Open(string url) { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }

        void SetUpPage(string nav, string page)
        {
            var button = Find<RadioButton>(nav);
            var content = Find<FrameworkElement>(page);
            button.Checked += (s, e) => content.Visibility = Visibility.Visible;
            button.Unchecked += (s, e) => content.Visibility = Visibility.Collapsed;
        }

        void SetUpWindowButtons()
        {
            var max = Find<Button>("WinMax");
            Find<Button>("WinMin").Click += (s, e) => Window.WindowState = WindowState.Minimized;
            Find<Button>("WinClose").Click += (s, e) => Window.Close();
            max.Click += (s, e) => Window.WindowState = Window.WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
            Window.StateChanged += (s, e) =>
            {
                bool full = Window.WindowState == WindowState.Maximized;
                max.Content = full ? "\uE923" : "\uE922";
                // Windows fait déborder de l'écran le cadre d'une fenêtre agrandie
                Find<Viewbox>("Root").Margin = new Thickness(full ? 7 : 0);
            };
        }

        // percent négatif = durée inconnue
        public void ShowBusy(string text, string more, double percent = -1)
        {
            SetState(State.Busy, text, more);
            progress.IsIndeterminate = percent < 0;
            progress.Value = Math.Max(percent, 0);
            percentText.Text = percent < 0 ? "" : Math.Floor(percent) + " %";
        }

        public void ShowOk(string text, string more) { SetState(State.Ok, text, more); }

        public void ShowAction(string text, string more, string button, Func<Task> run)
        {
            SetState(State.Action, text, more);
            action.Content = button;
            onAction = run;
        }

        void SetState(State state, string text, string more)
        {
            status.Text = text;
            detail.Text = more;
            Find<Border>("StateOk").Visibility = Visible(state == State.Ok);
            action.Visibility = Visible(state == State.Action);
            percentText.Visibility = progress.Visibility = Visible(state == State.Busy);
        }

        static Visibility Visible(bool v) { return v ? Visibility.Visible : Visibility.Collapsed; }

        void EnableControls(bool on)
        {
            play.IsEnabled = update.IsEnabled = action.IsEnabled = discord.IsEnabled = steamChoose.IsEnabled = steamAuto.IsEnabled = on;
        }

        async Task Guard(Func<Task> run)
        {
            EnableControls(false);
            try { await run(); }
            catch (SteamNotFoundException e) { ShowAction("Steam introuvable", e.Message, "Choisir steam.exe", ChooseSteam); }
            catch (LauncherException e) { ShowAction("Action interrompue", e.Message, "Réessayer", CheckStatus); }
            catch (Exception e) { ShowAction("Erreur inattendue", e.Message, "Réessayer", CheckStatus); }
            finally { EnableControls(true); }
        }

        async Task ShowSteamPath()
        {
            var manual = settings.SteamExe;
            var exes = await Task.Run(() => SteamInstall.FindExes(manual));
            bool chosen = SteamInstall.IsSteamExe(manual);
            steamAuto.Visibility = Visible(manual != "");
            Find<TextBlock>("SteamPath").Text = exes.Count == 0 ? "Introuvable : choisissez steam.exe."
                : exes[0] + (chosen ? " (choisi par vous)" : " (détecté)");
        }

        async Task ChooseSteam()
        {
            var manual = settings.SteamExe;
            var exes = await Task.Run(() => SteamInstall.FindExes(manual));
            var dialog = new OpenFileDialog
            {
                Title = "Choisissez steam.exe",
                Filter = "Steam (steam.exe)|steam.exe",
                CheckFileExists = true,
                InitialDirectory = exes.Count > 0 ? Path.GetDirectoryName(exes[0])
                    : Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            };
            if (dialog.ShowDialog(Window) != true) return;
            if (!SteamInstall.IsSteamExe(dialog.FileName))
            {
                Find<RadioButton>("NavHome").IsChecked = true; // le message est sur l'accueil
                throw new SteamNotFoundException("Ce fichier n'est pas le steam.exe du dossier d'installation de Steam. Choisissez-en un autre.");
            }
            await UseSteam(dialog.FileName);
        }

        /// <summary>Enregistre l'emplacement de Steam ("" = automatique) et revérifie tout.</summary>
        async Task UseSteam(string exe)
        {
            settings.SteamExe = exe;
            settings.Save();
            Find<RadioButton>("NavHome").IsChecked = true;
            await CheckStatus();
        }

        async Task CheckServer()
        {
            if (config.Server == "") return;
            ShowServer(await Task.Run(() => ServerStatus.Query(config.Server)));
        }

        public void ShowServer(ServerStatus info)
        {
            var state = Find<System.Windows.Documents.Run>("ServerState");
            var brush = info != null ? (Brush)Window.FindResource("Green") : new SolidColorBrush(Color.FromRgb(0xF8, 0x71, 0x71));
            state.Text = info != null ? "En ligne" : "Hors ligne";
            state.Foreground = brush;
            Find<System.Windows.Shapes.Ellipse>("ServerDot").Fill = brush;
            Find<System.Windows.Documents.Run>("ServerPlayers").Text = info == null ? ""
                : " • " + info.Players + " / " + info.MaxPlayers + (info.MaxPlayers > 1 ? " joueurs" : " joueur");
        }

        static string Size(long bytes)
        {
            return bytes >= 1L << 30
                ? (bytes / (double)(1L << 30)).ToString("0.0") + " Go"
                : (bytes / (double)(1 << 20)).ToString("0.0") + " Mo";
        }

        static string Count(int n) { return n + (n > 1 ? " addons" : " addon"); }

        void RequireCollection()
        {
            if (config.CollectionId == 0) throw new LauncherException("CollectionID n'est pas configuré dans launcher.ini.");
        }

        async Task Startup()
        {
            if (await UpdateLauncher()) return;
            await CheckStatus();
        }

        /// <summary>Installe la dernière release du launcher ; true si le launcher redémarre.</summary>
        async Task<bool> UpdateLauncher()
        {
            if (config.UpdateRepo == "") return false;
            ShowBusy("Recherche de mises à jour du launcher…", "");
            Updater.Release release;
            // Hors ligne ou GitHub indisponible : le launcher actuel reste utilisable
            try { release = await Task.Run(() => Updater.FindNewer(config.UpdateRepo)); }
            catch (Exception) { return false; }
            if (release == null) return false;

            var text = "Mise à jour du launcher…";
            var more = "Version " + Updater.Current.ToString(3) + " → " + release.Version.ToString(3);
            ShowBusy(text, more, 0);
            string failure = null;
            try
            {
                await Task.Run(() => Updater.Install(release, p =>
                    Window.Dispatcher.BeginInvoke(new Action(() => ShowBusy(text, more, p)))));
            }
            catch (Exception e) { failure = e.Message; }
            if (failure != null)
            {
                ShowBusy("Mise à jour du launcher impossible", failure);
                await Task.Delay(4000);
                return false;
            }

            ShowBusy("Redémarrage du launcher…", "Version " + release.Version.ToString(3));
            Program.ReleaseLock(); // la nouvelle version doit pouvoir s'ouvrir
            Updater.Restart();
            Window.Close();
            return true;
        }

        async Task CheckStatus()
        {
            RequireCollection();
            ShowBusy("Vérification de la collection…", "");
            bool onBranch = true;
            var result = await Task.Run(() =>
            {
                var steam = SteamInstall.Find(settings.SteamExe);
                onBranch = OnBranch(steam);
                var all = Workshop.GetCollection(config.CollectionId);
                return Tuple.Create(all.Count, Workshop.GetOutdated(all, steam.Library, SteamInstall.ActiveUser()));
            });
            if (!onBranch)
                ShowAction("Version de Garry's Mod à changer",
                    "Le serveur demande la version " + config.GmodBranch + " (64 bits, Chromium), qui évite les plantages. Steam va redémarrer pour l'installer.",
                    "Installer", SyncCollection);
            else if (result.Item2.Count == 0) ShowOk("Collection à jour", Count(result.Item1) + ", aucune mise à jour nécessaire.");
            else
            {
                // La taille des addons non répertoriés est inconnue
                long size = result.Item2.Sum(a => a.Size);
                var more = result.Item2.Any(a => a.Size == 0) ? " ou plus)" : " maximum)";
                ShowAction("Mise à jour disponible", Count(result.Item2.Count) + " à télécharger" + (size > 0 ? " (" + Size(size) + more : ""),
                    "Mettre à jour", SyncCollection);
            }
        }

        async Task<SteamInstall> Prepare()
        {
            var steam = await Task.Run(() => SteamInstall.Find(settings.SteamExe));
            if (steam.IsGmodRunning()) throw new LauncherException("Garry's Mod est déjà ouvert. Fermez-le, puis réessayez.");
            await EnsureBranch(steam);
            await StartSteam(steam);
            return steam;
        }

        async Task StartSteam(SteamInstall steam)
        {
            if (SteamInstall.ActiveUser() != 0) return;
            ShowBusy("Démarrage de Steam…", "Connectez-vous à Steam si besoin.");
            steam.StartSteam();
            var wait = Stopwatch.StartNew();
            while (SteamInstall.ActiveUser() == 0)
            {
                if (wait.Elapsed.TotalMinutes > 2) throw new LauncherException("Steam n'est pas connecté. Connectez-vous, puis réessayez.");
                await Task.Delay(1000);
            }
            await Task.Delay(5000); // Steam finit de se charger
        }

        bool OnBranch(SteamInstall steam)
        {
            return config.GmodBranch == "" || string.Equals(steam.ReadBranch().Installed, config.GmodBranch, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Passe GMod sur la branche de launcher.ini (GmodBranch, x86-64 : 64 bits et
        /// Chromium, bien moins de plantages). Comme Propriétés > Bêtas dans Steam.
        /// </summary>
        async Task EnsureBranch(SteamInstall steam)
        {
            var branch = config.GmodBranch;
            if (OnBranch(steam)) return;
            var text = "Passage de Garry's Mod en version " + branch + "…";
            Func<string, bool> same = b => string.Equals(b, branch, StringComparison.OrdinalIgnoreCase);

            if (!same(steam.ReadBranch().Chosen))
            {
                if (SteamInstall.IsSteamRunning())
                {
                    ShowBusy(text, "Fermeture de Steam : il doit être fermé pour changer de version.");
                    steam.ShutdownSteam();
                    var wait = Stopwatch.StartNew();
                    while (SteamInstall.IsSteamRunning())
                    {
                        if (wait.Elapsed.TotalSeconds > 90)
                            throw new LauncherException("Steam ne se ferme pas. Quittez Steam (clic droit sur son icône, puis Quitter), puis réessayez.");
                        await Task.Delay(1000);
                    }
                    await Task.Delay(2000); // Steam finit d'écrire ses fichiers
                }
                await Task.Run(() => steam.ChooseBranch(branch));
            }

            await StartSteam(steam);
            ShowBusy(text, "Steam prépare la mise à jour de Garry's Mod.");
            // Steam télécharge la branche tout seul ; sinon, une vérification des fichiers l'y oblige
            var stall = Stopwatch.StartNew();
            bool validated = false;
            string last = null;
            while (true)
            {
                var b = steam.ReadBranch();
                if (same(b.Installed) && b.Ready) break;
                if (!same(b.Chosen))
                    throw new LauncherException("Steam n'a pas gardé la version " + branch + ". Dans Steam : Garry's Mod, Propriétés, Bêtas, choisissez « " + branch + " », puis réessayez.");
                if (b.ToDownload > 0)
                    ShowBusy(text, "Téléchargement par Steam : " + Size(b.Downloaded) + " sur " + Size(b.ToDownload), 100.0 * b.Downloaded / b.ToDownload);

                var now = b.Installed + "|" + b.StateFlags + "|" + b.Downloaded;
                if (now != last) { last = now; stall.Restart(); }
                else if (!validated && stall.Elapsed.TotalSeconds > 45)
                {
                    steam.Validate();
                    validated = true;
                    stall.Restart();
                    ShowBusy(text, "Steam vérifie les fichiers de Garry's Mod.");
                }
                else if (validated && stall.Elapsed.TotalMinutes > 10)
                    throw new LauncherException("Steam ne télécharge pas la version " + branch + ". Ouvrez la page Téléchargements de Steam, puis réessayez.");
                await Task.Delay(1000);
            }
            ShowBusy("Garry's Mod est en version " + branch, "");
            await Task.Delay(3000); // Steam libère les fichiers du jeu
        }

        async Task<SteamInstall> SyncCollection()
        {
            RequireCollection();
            var steam = await Prepare();
            ShowBusy("Vérification de la collection…", "");
            var all = await Task.Run(() => Workshop.GetCollection(config.CollectionId));
            var outdated = await Task.Run(() => Workshop.GetOutdated(all, steam.Library, SteamInstall.ActiveUser()));
            // Seul le client Steam connaît la version des addons non répertoriés
            var toSync = outdated.Union(all.Where(a => a.Updated == 0)).ToList();
            if (toSync.Count > 0)
            {
                await Task.Run(() => SteamSync.Run(steam.SteamApiDll, toSync, (done, total, bytes, bytesTotal) =>
                    Window.Dispatcher.BeginInvoke(new Action(() => ShowDownload(done, total, bytes, bytesTotal)))));
                await Task.Delay(3000); // Steam doit voir que le second processus est fermé
            }
            ShowOk("Collection à jour", Count(all.Count) + ", aucune mise à jour nécessaire.");
            return steam;
        }

        public void ShowDownload(int done, int total, long bytes, long bytesTotal)
        {
            if (done == total) return;
            double current = bytesTotal > 0 ? (double)bytes / bytesTotal : 0;
            ShowBusy("Téléchargement de la collection…",
                done + " sur " + Count(total) + (bytesTotal > 0 ? ", " + Size(bytes) + " sur " + Size(bytesTotal) + " en cours" : ""),
                done == 0 && bytes == 0 ? -1 : 100.0 * (done + current) / total);
        }

        async Task Play()
        {
            if (config.Server == "") throw new LauncherException("Server n'est pas configuré dans launcher.ini.");
            var steam = await SyncCollection();

            string warning = "";
            if (discord.IsChecked == true)
            {
                ShowBusy("Vérification du module Discord…", "");
                // Facultatif : un échec ne doit pas empêcher de jouer
                try { await Task.Run(() => DiscordModules.Install(steam.LuaBin)); }
                catch (Exception e) { warning = " Module Discord non installé : " + e.Message; }
            }

            if (discord.IsChecked == true && medal.IsChecked == true && MedalProcess() != null)
            {
                ShowBusy("Medal est ouvert", "Lisez l'aide affichée pour afficher le serveur sur Discord.");
                await AskMedal();
            }

            steam.Launch(config.Server);
            ShowOk("Lancement de Garry's Mod…", "Connexion au serveur." + warning);
            await Task.Delay(8000); // évite un double lancement
            if (warning == "" && settings.Minimize) Window.WindowState = WindowState.Minimized;
        }

        static Process MedalProcess()
        {
            return Process.GetProcessesByName("Medal").FirstOrDefault();
        }

        static string MedalPath()
        {
            try
            {
                var p = MedalProcess();
                return p == null ? null : p.MainModule.FileName;
            }
            catch (Exception) { return null; } // processus d'un autre niveau de droits
        }

        Task AskMedal()
        {
            var done = new TaskCompletionSource<bool>();
            var dialog = Find<FrameworkElement>("MedalDialog");
            var open = Find<Button>("MedalOpen");
            var ok = Find<Button>("MedalDone");
            var later = Find<Button>("MedalLater");
            var path = MedalPath();
            open.Visibility = path == null ? Visibility.Collapsed : Visibility.Visible;

            RoutedEventHandler onOpen = (s, e) => { try { Process.Start(path); } catch (Exception) { } };
            RoutedEventHandler onOk = null, onLater = null;
            Action close = () =>
            {
                open.Click -= onOpen; ok.Click -= onOk; later.Click -= onLater;
                dialog.Visibility = Visibility.Collapsed;
                done.TrySetResult(true);
            };
            // « C'est fait » : le réglage suit le compte, l'aide ne revient plus
            onOk = (s, e) => { medal.IsChecked = false; settings.Medal = false; settings.Save(); close(); };
            onLater = (s, e) => close();
            open.Click += onOpen; ok.Click += onOk; later.Click += onLater;

            Find<RadioButton>("NavHome").IsChecked = true;
            dialog.Visibility = Visibility.Visible;
            return done.Task;
        }
    }

    // Medal remplace la présence Discord du jeu par la sienne. Son réglage est
    // enregistré sur le compte Medal : le launcher se contente d'expliquer au
    // joueur comment le désactiver, sans rien modifier dans Medal.
    public static class Program
    {
        [STAThread]
        public static int Main(string[] args)
        {
            if (args.Length == 2 && args[0] == SteamSync.Argument) return SteamSync.ChildMain(args[1]);

            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var config = Config.Load();
            bool updated = args.Length == 1 && args[0] == Updater.RestartArgument;
            Task.Run(() => Updater.CleanUp());

            mutex = new Mutex(false, "GmodLauncher-" + config.CollectionId);
            bool owned;
            // Après une mise à jour, l'ancienne version est encore en train de se fermer
            try { owned = mutex.WaitOne(updated ? 15000 : 0); }
            catch (AbandonedMutexException) { owned = true; }
            if (!owned) { mutex.Dispose(); return 0; }
            try { new Application().Run(new LauncherWindow(config).Window); }
            finally { ReleaseLock(); }
            return 0;
        }

        static Mutex mutex;

        public static void ReleaseLock()
        {
            if (mutex == null) return;
            mutex.ReleaseMutex();
            mutex.Dispose();
            mutex = null;
        }
    }
}
