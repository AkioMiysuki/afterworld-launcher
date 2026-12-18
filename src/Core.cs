using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using Microsoft.Win32;

namespace GmodLauncher
{
    /// <summary>Erreur dont le message est destiné au joueur.</summary>
    public class LauncherException : Exception
    {
        public LauncherException(string message) : base(message) { }
    }

    /// <summary>Steam introuvable : le joueur peut indiquer steam.exe lui-même.</summary>
    public class SteamNotFoundException : LauncherException
    {
        public SteamNotFoundException(string message) : base(message) { }
    }

    public class Config
    {
        public string Name = "", Subtitle = "", Server = "", ShopUrl = "", DiscordUrl = "", UpdateRepo = "", GmodBranch = "";
        public ulong CollectionId;

        public static Config Load()
        {
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("launcher.ini"))
            using (var reader = new StreamReader(stream, Encoding.UTF8))
                return Parse(reader.ReadToEnd());
        }

        public static Config Parse(string text)
        {
            var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var raw in text.Split('\n'))
            {
                var line = raw.Trim();
                int eq = line.IndexOf('=');
                if (line.StartsWith(";") || eq < 1) continue;
                values[line.Substring(0, eq).Trim()] = line.Substring(eq + 1).Trim();
            }

            var c = new Config();
            string v;
            if (values.TryGetValue("Name", out v)) c.Name = v;
            if (values.TryGetValue("Subtitle", out v)) c.Subtitle = v;
            // Validé car transmis sur la ligne de commande de Steam
            if (values.TryGetValue("Server", out v) && Regex.IsMatch(v, @"^[A-Za-z0-9][A-Za-z0-9.-]*(:\d{1,5})?$")) c.Server = v;
            if (values.TryGetValue("ShopURL", out v) && Regex.IsMatch(v, "^https?://", RegexOptions.IgnoreCase)) c.ShopUrl = v;
            if (values.TryGetValue("DiscordURL", out v) && Regex.IsMatch(v, "^https://", RegexOptions.IgnoreCase)) c.DiscordUrl = v;
            if (values.TryGetValue("CollectionID", out v)) ulong.TryParse(v, out c.CollectionId);
            if (values.TryGetValue("UpdateRepo", out v) && Regex.IsMatch(v, @"^[A-Za-z0-9-]+/[A-Za-z0-9._-]+$")) c.UpdateRepo = v;
            // Écrit dans le manifeste Steam de GMod : nom de branche simple uniquement
            if (values.TryGetValue("GmodBranch", out v) && Regex.IsMatch(v, @"^[A-Za-z0-9._-]+$")) c.GmodBranch = v;
            return c;
        }
    }

    /// <summary>Lecture du format texte de Valve (.vdf / .acf).</summary>
    public class Vdf
    {
        public string Value = "";
        public readonly Dictionary<string, Vdf> Children = new Dictionary<string, Vdf>(StringComparer.OrdinalIgnoreCase);

        public Vdf this[string key]
        {
            get { Vdf v; return Children.TryGetValue(key, out v) ? v : new Vdf(); }
        }

        public static Vdf Load(string path)
        {
            if (!File.Exists(path)) return new Vdf();
            // Steam peut être en train d'écrire dans le fichier
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var reader = new StreamReader(fs, Encoding.UTF8))
                return Parse(reader.ReadToEnd());
        }

        public static Vdf Parse(string text)
        {
            var root = new Vdf();
            var stack = new Stack<Vdf>();
            stack.Push(root);
            string key = null;
            foreach (Match m in Regex.Matches(text, "\"((?:[^\"\\\\]|\\\\.)*)\"|([{}])"))
            {
                if (m.Value == "{")
                {
                    var child = new Vdf();
                    if (key != null) stack.Peek().Children[key] = child;
                    stack.Push(child);
                    key = null;
                }
                else if (m.Value == "}")
                {
                    if (stack.Count > 1) stack.Pop();
                    key = null;
                }
                else
                {
                    var s = Regex.Replace(m.Groups[1].Value, @"\\(.)", "$1");
                    if (key == null) key = s;
                    else { stack.Peek().Children[key] = new Vdf { Value = s }; key = null; }
                }
            }
            return root;
        }
    }

    /// <summary>Emplacements et état de Steam et de Garry's Mod.</summary>
    public class SteamInstall
    {
        public const int GmodAppId = 4000;
        public string SteamExe, Library, GmodDir;

        public string SteamApiDll { get { return Path.Combine(GmodDir, "bin", "steam_api.dll"); } }
        public string LuaBin { get { return Path.Combine(GmodDir, "garrysmod", "lua", "bin"); } }

        /// <summary>
        /// Steam et GMod. manualExe : steam.exe choisi par le joueur, seul utilisé s'il est
        /// encore valide ; "" = détection automatique.
        /// </summary>
        public static SteamInstall Find(string manualExe)
        {
            var found = FindExes(manualExe);
            if (found.Count == 0)
                throw new SteamNotFoundException("Indiquez où se trouve steam.exe, ou installez Steam puis relancez le launcher.");

            // Une ancienne installation de Steam peut subsister : on garde celle qui contient GMod
            foreach (var exe in found)
            {
                foreach (var lib in Libraries(Path.GetDirectoryName(exe)))
                {
                    try
                    {
                        var state = Vdf.Load(Path.Combine(lib, "steamapps", "appmanifest_4000.acf"))["AppState"];
                        if (state["installdir"].Value == "") continue;
                        var dir = Path.Combine(lib, "steamapps", "common", state["installdir"].Value);
                        if (!File.Exists(Path.Combine(dir, "bin", "steam_api.dll"))) continue;
                        return new SteamInstall { SteamExe = exe, Library = lib, GmodDir = dir };
                    }
                    catch (Exception e) { if (!IsPathError(e)) throw; } // disque débranché ou illisible
                }
            }
            throw new LauncherException("Garry's Mod n'est pas installé dans " + Path.GetDirectoryName(found[0])
                + ". Installez-le depuis Steam, ou changez l'emplacement de Steam dans les paramètres.");
        }

        static bool IsPathError(Exception e)
        {
            return e is IOException || e is UnauthorizedAccessException || e is ArgumentException
                || e is NotSupportedException || e is System.Security.SecurityException;
        }

        static List<string> Libraries(string steam)
        {
            var libraries = new List<string> { steam };
            foreach (var folder in new[] { "steamapps", "config" })
            {
                try
                {
                    var vdf = Vdf.Load(Path.Combine(steam, folder, "libraryfolders.vdf"))["libraryfolders"];
                    foreach (var l in vdf.Children)
                    {
                        int n;
                        if (!int.TryParse(l.Key, out n)) continue;
                        // Ancien format : le chemin est directement la valeur
                        var path = l.Value["path"].Value != "" ? l.Value["path"].Value : l.Value.Value;
                        if (path != "") libraries.Add(path);
                    }
                }
                catch (Exception e) { if (!IsPathError(e)) throw; }
            }
            return libraries.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

        /// <summary>Vrai si le fichier est bien le steam.exe d'une installation de Steam.</summary>
        public static bool IsSteamExe(string path)
        {
            try
            {
                if (string.IsNullOrEmpty(path) || !File.Exists(path)) return false;
                var dir = Path.GetDirectoryName(path);
                return string.Equals(Path.GetFileName(path), "steam.exe", StringComparison.OrdinalIgnoreCase)
                    && (Directory.Exists(Path.Combine(dir, "steamapps")) || File.Exists(Path.Combine(dir, "steamclient.dll")));
            }
            catch (Exception e) { if (!IsPathError(e)) throw; return false; }
        }

        /// <summary>Les steam.exe trouvés, du plus sûr au moins sûr.</summary>
        public static List<string> FindExes(string manualExe)
        {
            if (IsSteamExe(manualExe)) return new List<string> { Path.GetFullPath(manualExe) };

            var found = new List<string>();
            foreach (var path in Candidates())
            {
                if (!IsSteamExe(path)) continue;
                var full = Path.GetFullPath(path);
                if (!found.Contains(full, StringComparer.OrdinalIgnoreCase)) found.Add(full);
            }
            return found;
        }

        static IEnumerable<string> Candidates()
        {
            // 1. Steam déjà ouvert
            foreach (var p in Process.GetProcessesByName("steam")) yield return ProcessPath(p);

            // 2. Registre du joueur, puis de la machine (32 et 64 bits)
            const string key = @"Software\Valve\Steam";
            yield return ReadRegistry(RegistryHive.CurrentUser, RegistryView.Default, key, "SteamExe");
            yield return InFolder(ReadRegistry(RegistryHive.CurrentUser, RegistryView.Default, key, "SteamPath"));
            foreach (var view in new[] { RegistryView.Registry32, RegistryView.Registry64 })
                yield return InFolder(ReadRegistry(RegistryHive.LocalMachine, view, key, "InstallPath"));

            // 3. Programme associé aux liens steam://
            var command = Regex.Match(ReadRegistry(RegistryHive.ClassesRoot, RegistryView.Default, @"steam\Shell\Open\Command", "") ?? "",
                @"^\s*(?:""([^""]+)""|(.+?\.exe))", RegexOptions.IgnoreCase);
            if (command.Success) yield return command.Groups[1].Success ? command.Groups[1].Value : command.Groups[2].Value;

            // 4. Autres comptes Windows : launcher ouvert en administrateur avec un autre compte
            foreach (var sid in UserSids())
                yield return InFolder(ReadRegistry(RegistryHive.Users, RegistryView.Default, sid + "\\" + key, "SteamPath"));

            // 5. Dossiers habituels de chaque disque
            foreach (var drive in DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed))
                foreach (var folder in new[] { @"Program Files (x86)\Steam", @"Program Files\Steam", "Steam", @"Games\Steam", @"Jeux\Steam" })
                    yield return Path.Combine(drive.Name, folder, "steam.exe");
        }

        static string InFolder(string folder)
        {
            try { return string.IsNullOrEmpty(folder) ? null : Path.Combine(folder, "steam.exe"); }
            catch (ArgumentException) { return null; }
        }

        static object ReadValue(RegistryHive hive, RegistryView view, string key, string name)
        {
            try
            {
                using (var root = RegistryKey.OpenBaseKey(hive, view))
                using (var k = root.OpenSubKey(key))
                    return k == null ? null : k.GetValue(name);
            }
            catch (Exception e) { if (!IsPathError(e)) throw; return null; }
        }

        static string ReadRegistry(RegistryHive hive, RegistryView view, string key, string name)
        {
            return ReadValue(hive, view, key, name) as string;
        }

        static string[] UserSids()
        {
            try { return Registry.Users.GetSubKeyNames().Where(n => Regex.IsMatch(n, @"^S-1-(5-21|12-1)-[\d-]+$")).ToArray(); }
            catch (Exception e) { if (!IsPathError(e)) throw; return new string[0]; }
        }

        [DllImport("kernel32", SetLastError = true)]
        static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
        [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool QueryFullProcessImageName(IntPtr process, uint flags, StringBuilder path, ref int size);
        [DllImport("kernel32")]
        static extern bool CloseHandle(IntPtr handle);

        /// <summary>Process.MainModule échoue depuis un launcher 32 bits si Steam est en 64 bits ou administrateur.</summary>
        static string ProcessPath(Process p)
        {
            const uint QueryLimitedInformation = 0x1000;
            var handle = OpenProcess(QueryLimitedInformation, false, p.Id);
            if (handle == IntPtr.Zero) return null;
            try
            {
                var path = new StringBuilder(1024);
                int size = path.Capacity;
                return QueryFullProcessImageName(handle, 0, path, ref size) ? path.ToString() : null;
            }
            finally { CloseHandle(handle); }
        }

        /// <summary>Compte connecté à Steam, 0 si Steam est fermé ou déconnecté.</summary>
        public static uint ActiveUser()
        {
            if (!IsSteamRunning()) return 0;
            const string key = @"Software\Valve\Steam\ActiveProcess";
            var v = ReadValue(RegistryHive.CurrentUser, RegistryView.Default, key, "ActiveUser");
            if (v is int && (int)v != 0) return unchecked((uint)(int)v);
            // Steam ouvert par un autre compte Windows que le launcher
            foreach (var sid in UserSids())
            {
                v = ReadValue(RegistryHive.Users, RegistryView.Default, sid + "\\" + key, "ActiveUser");
                if (v is int && (int)v != 0) return unchecked((uint)(int)v);
            }
            return 0;
        }

        public bool IsGmodRunning()
        {
            if (Process.GetProcessesByName("gmod").Length > 0) return true;
            // hl2.exe est partagé par plusieurs jeux Source : on compare le dossier
            foreach (var p in Process.GetProcessesByName("hl2"))
            {
                try { if (p.MainModule.FileName.StartsWith(GmodDir, StringComparison.OrdinalIgnoreCase)) return true; }
                catch (Exception) { }
            }
            return false;
        }

        public string AppManifest { get { return Path.Combine(Library, "steamapps", "appmanifest_" + GmodAppId + ".acf"); } }

        /// <summary>Branche (bêta) de GMod d'après son manifeste Steam.</summary>
        public class Branch
        {
            /// <summary>Installée, et choisie dans Propriétés > Bêtas ; "" = branche publique.</summary>
            public string Installed, Chosen;
            public long StateFlags, Downloaded, ToDownload;
            /// <summary>Installation complète, sans mise à jour en attente.</summary>
            public bool Ready { get { return StateFlags == 4; } }
        }

        public Branch ReadBranch()
        {
            var s = Vdf.Load(AppManifest)["AppState"];
            var b = new Branch { Installed = s["MountedConfig"]["BetaKey"].Value, Chosen = s["UserConfig"]["BetaKey"].Value };
            long.TryParse(s["StateFlags"].Value, out b.StateFlags);
            long.TryParse(s["BytesDownloaded"].Value, out b.Downloaded);
            long.TryParse(s["BytesToDownload"].Value, out b.ToDownload);
            return b;
        }

        /// <summary>
        /// Choisit la branche comme dans Propriétés > Bêtas. Steam doit être fermé :
        /// il réécrit le manifeste en quittant. À son démarrage suivant, il télécharge la branche.
        /// </summary>
        public void ChooseBranch(string branch)
        {
            var path = AppManifest;
            var text = File.ReadAllText(path, Encoding.UTF8);
            var user = Regex.Match(text, @"(""UserConfig""\s*\{)([^{}]*)\}", RegexOptions.IgnoreCase);
            string updated;
            if (user.Success)
            {
                var body = user.Groups[2];
                var key = new Regex(@"(""BetaKey""\s*"")[^""]*("")", RegexOptions.IgnoreCase);
                var newBody = key.IsMatch(body.Value)
                    ? key.Replace(body.Value, "${1}" + branch + "${2}", 1)
                    : "\n\t\t\"BetaKey\"\t\t\"" + branch + "\"" + body.Value;
                updated = text.Substring(0, body.Index) + newBody + text.Substring(body.Index + body.Length);
            }
            else
            {
                int end = text.LastIndexOf('}');
                if (end < 0) throw new LauncherException("Le manifeste Steam de Garry's Mod est illisible.");
                updated = text.Substring(0, end) + "\t\"UserConfig\"\n\t{\n\t\t\"BetaKey\"\t\t\"" + branch + "\"\n\t}\n" + text.Substring(end);
            }
            File.Copy(path, path + ".bak", true);
            File.WriteAllText(path, updated, new UTF8Encoding(false));
        }

        public static bool IsSteamRunning() { return Process.GetProcessesByName("steam").Length > 0; }

        /// <summary>Fermeture normale de Steam (comme Steam > Quitter).</summary>
        public void ShutdownSteam()
        {
            Process.Start(new ProcessStartInfo(SteamExe, "-shutdown") { UseShellExecute = true });
        }

        /// <summary>Fait vérifier GMod par Steam, ce qui télécharge la branche choisie.</summary>
        public void Validate()
        {
            Process.Start(new ProcessStartInfo(SteamExe, "steam://validate/" + GmodAppId) { UseShellExecute = true });
        }

        public void StartSteam()
        {
            Process.Start(new ProcessStartInfo(SteamExe) { UseShellExecute = true });
        }

        public void Launch(string server)
        {
            Process.Start(new ProcessStartInfo(SteamExe, "-applaunch " + GmodAppId + " +connect " + server) { UseShellExecute = true });
        }
    }

    public class Addon
    {
        public ulong Id;
        public string Title;
        /// <summary>Date Unix et octets, 0 si inconnus (addon non répertorié).</summary>
        public long Updated, Size;
    }

    public static class Workshop
    {
        const string Api = "https://api.steampowered.com/ISteamRemoteStorage/";

        static Dictionary<string, object> Post(string method, string countName, IList<ulong> ids)
        {
            var body = new StringBuilder(countName + "=" + ids.Count);
            for (int i = 0; i < ids.Count; i++) body.Append("&publishedfileids[" + i + "]=" + ids[i]);
            using (var web = new WebClient { Encoding = Encoding.UTF8 })
            {
                web.Headers[HttpRequestHeader.ContentType] = "application/x-www-form-urlencoded";
                var json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
                var root = (Dictionary<string, object>)json.DeserializeObject(web.UploadString(Api + method + "/v1/", body.ToString()));
                return (Dictionary<string, object>)root["response"];
            }
        }

        static IEnumerable<Dictionary<string, object>> Objects(Dictionary<string, object> parent, string key)
        {
            object v;
            return parent.TryGetValue(key, out v) && v is object[]
                ? ((object[])v).OfType<Dictionary<string, object>>()
                : Enumerable.Empty<Dictionary<string, object>>();
        }

        static long Num(Dictionary<string, object> o, string key)
        {
            object v;
            return o.TryGetValue(key, out v) && v != null ? Convert.ToInt64(v, CultureInfo.InvariantCulture) : 0;
        }

        /// <summary>Addons disponibles de la collection, sous-collections comprises.</summary>
        public static List<Addon> GetCollection(ulong collectionId)
        {
            try
            {
                var ids = new List<ulong>();
                var seen = new HashSet<ulong> { collectionId };
                var pending = new Queue<ulong>(seen);
                while (pending.Count > 0)
                {
                    var current = pending.Dequeue();
                    var details = Objects(Post("GetCollectionDetails", "collectioncount", new[] { current }), "collectiondetails").FirstOrDefault();
                    if (details == null || Num(details, "result") != 1)
                    {
                        if (current == collectionId)
                            throw new LauncherException("La collection Workshop est introuvable ou privée.");
                        continue;
                    }
                    foreach (var child in Objects(details, "children"))
                    {
                        var id = (ulong)Num(child, "publishedfileid");
                        if (!seen.Add(id)) continue;
                        if (Num(child, "filetype") == 2) pending.Enqueue(id); else ids.Add(id);
                    }
                }

                var addons = new List<Addon>();
                for (int i = 0; i < ids.Count; i += 100)
                {
                    foreach (var f in Objects(Post("GetPublishedFileDetails", "itemcount", ids.Skip(i).Take(100).ToList()), "publishedfiledetails"))
                    {
                        // L'API web déclare introuvables les addons non répertoriés, pourtant téléchargeables.
                        // Leur version (Updated = 0) est demandée au client Steam par SteamSync.
                        if (Num(f, "result") != 1)
                        {
                            addons.Add(new Addon { Id = (ulong)Num(f, "publishedfileid") });
                            continue;
                        }
                        if (Num(f, "consumer_app_id") != SteamInstall.GmodAppId) continue;
                        addons.Add(new Addon
                        {
                            Id = (ulong)Num(f, "publishedfileid"),
                            Title = Convert.ToString(f["title"]),
                            Updated = Num(f, "time_updated"),
                            Size = Num(f, "file_size"),
                        });
                    }
                }
                return addons;
            }
            catch (WebException)
            {
                throw new LauncherException("Impossible de joindre le Workshop Steam. Vérifiez votre connexion et réessayez.");
            }
        }

        /// <summary>Addons absents, périmés, ou auxquels le compte actif n'est pas abonné.</summary>
        public static List<Addon> GetOutdated(IEnumerable<Addon> addons, string library, uint user)
        {
            var root = Vdf.Load(Path.Combine(library, "steamapps", "workshop", "appworkshop_4000.acf"))["AppWorkshop"];
            var installed = root["WorkshopItemsInstalled"];
            var details = root["WorkshopItemDetails"];
            return addons.Where(a =>
            {
                long local, latest;
                var id = a.Id.ToString();
                if (!long.TryParse(installed[id]["timeupdated"].Value, out local) || local < a.Updated) return true;
                // Dernière version connue de Steam, utile pour les addons non répertoriés
                if (long.TryParse(details[id]["latest_timeupdated"].Value, out latest) && local < latest) return true;
                // GMod ne charge que les addons auxquels le compte est abonné
                return user != 0 && !details[id]["subscribedby"].Value.Split(',').Contains(user.ToString());
            }).ToList();
        }
    }

    /// <summary>Modules Discord. Les versions sont figées : un fichier modifié est refusé.</summary>
    public static class DiscordModules
    {
        public class Module { public string File, Url, Sha256; }

        public static readonly Module[] All =
        {
            new Module { // GMod 64 bits
                File = "gmcl_drpc_win64.dll",
                Url = "https://github.com/shockpast/gmcl_drpc/releases/download/v1.0.0/gmcl_drpc_win64.dll",
                Sha256 = "a7e331ffd140104d98024dd1e443237e0abf8e0345ab978c3e55b413b6571b49" },
            new Module { // GMod 32 bits
                File = "gmcl_gdiscord_win32.dll",
                Url = "https://github.com/fluffy-servers/gmod-discord-rpc/releases/download/1.2.1/gmcl_gdiscord_win32.dll",
                Sha256 = "0350dd11fd876be1b37be067bdeccb56666aec8288907c6f4700477e9b162fa1" },
        };

        public static string Hash(byte[] data)
        {
            using (var sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(data)).Replace("-", "").ToLowerInvariant();
        }

        public static void Install(string luaBin)
        {
            Directory.CreateDirectory(luaBin);
            foreach (var m in All)
            {
                var target = Path.Combine(luaBin, m.File);
                if (File.Exists(target) && Hash(File.ReadAllBytes(target)) == m.Sha256) continue;

                byte[] data;
                using (var web = new WebClient()) data = web.DownloadData(m.Url);
                if (Hash(data) != m.Sha256)
                    throw new LauncherException("Le module " + m.File + " ne correspond pas à la version attendue. Il n'a pas été installé.");

                var temp = target + ".tmp";
                File.WriteAllBytes(temp, data);
                // Une autre version déjà présente est conservée en .bak
                if (File.Exists(target)) File.Replace(temp, target, target + ".bak");
                else File.Move(temp, target);
            }
        }
    }
}
