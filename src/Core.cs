using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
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

        public static SteamInstall Find()
        {
            var steam = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string;
            if (string.IsNullOrEmpty(steam) || !File.Exists(Path.Combine(steam, "steam.exe")))
                throw new LauncherException("Steam est introuvable. Installez Steam, puis relancez le launcher.");
            steam = Path.GetFullPath(steam);

            var libraries = new List<string> { steam };
            var vdf = Vdf.Load(Path.Combine(steam, "steamapps", "libraryfolders.vdf"))["libraryfolders"];
            libraries.AddRange(vdf.Children.Values.Select(l => l["path"].Value).Where(p => p != ""));

            foreach (var lib in libraries)
            {
                var state = Vdf.Load(Path.Combine(lib, "steamapps", "appmanifest_4000.acf"))["AppState"];
                if (state["installdir"].Value == "") continue;
                var dir = Path.Combine(lib, "steamapps", "common", state["installdir"].Value);
                if (!File.Exists(Path.Combine(dir, "bin", "steam_api.dll"))) continue;
                return new SteamInstall { SteamExe = Path.Combine(steam, "steam.exe"), Library = lib, GmodDir = dir };
            }
            throw new LauncherException("Garry's Mod n'est pas installé. Installez-le depuis Steam, puis réessayez.");
        }

        /// <summary>Compte connecté à Steam, 0 si Steam est fermé ou déconnecté.</summary>
        public static uint ActiveUser()
        {
            if (Process.GetProcessesByName("steam").Length == 0) return 0;
            var v = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam\ActiveProcess", "ActiveUser", 0);
            return v is int ? unchecked((uint)(int)v) : 0;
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
        public static void Validate()
        {
            Process.Start(new ProcessStartInfo("steam://validate/" + GmodAppId) { UseShellExecute = true });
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
