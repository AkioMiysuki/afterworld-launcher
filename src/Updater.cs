using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace GmodLauncher
{

/// <summary>
/// Mise à jour du launcher depuis la dernière release GitHub (UpdateRepo dans launcher.ini).
/// Le fichier n'est installé que si son SHA-256 correspond à celui que GitHub
/// indique pour la release. Windows permet de renommer un EXE en cours
/// d'exécution : l'ancien devient .old, le nouveau prend sa place et redémarre.
/// </summary>
public static class Updater
{
    public const string RestartArgument = "--updated";

    public class Release
    {
        public Version Version;
        public string Url, Sha256;
        public long Size;
    }

    public static Version Current
    {
        get { var v = Assembly.GetExecutingAssembly().GetName().Version; return new Version(v.Major, v.Minor, v.Build); }
    }

    public static string ExePath
    {
        get { return Process.GetCurrentProcess().MainModule.FileName; }
    }

    static WebClient Client()
    {
        var web = new WebClient { Encoding = Encoding.UTF8 };
        web.Headers[HttpRequestHeader.UserAgent] = "AfterWorldLauncher/" + Current; // exigé par GitHub
        return web;
    }

    /// <summary>Renvoie la release si elle est plus récente que ce launcher, sinon null.</summary>
    public static Release FindNewer(string repo)
    {
        string text;
        using (var web = Client())
        {
            web.Headers[HttpRequestHeader.Accept] = "application/vnd.github+json";
            text = web.DownloadString("https://api.github.com/repos/" + repo + "/releases/latest");
        }
        var root = (Dictionary<string, object>)new JavaScriptSerializer().DeserializeObject(text);
        return Parse(root, Current);
    }

    public static Release Parse(Dictionary<string, object> root, Version current)
    {
        var tag = Regex.Match(root["tag_name"] as string ?? "", @"^v?(\d+)\.(\d+)\.(\d+)$");
        if (!tag.Success) return null;
        var version = new Version(int.Parse(tag.Groups[1].Value), int.Parse(tag.Groups[2].Value), int.Parse(tag.Groups[3].Value));
        if (version <= current) return null;

        // GitHub remplace les espaces du nom par des points. Launcher.exe : nom jusqu'à la 1.0.3
        var assets = ((object[])root["assets"]).OfType<Dictionary<string, object>>().ToList();
        var asset = new[] { "AfterWorld.Launcher.exe", "Launcher.exe" }
            .Select(name => assets.FirstOrDefault(a => string.Equals(a["name"] as string, name, StringComparison.OrdinalIgnoreCase)))
            .FirstOrDefault(a => a != null);
        if (asset == null) return null;

        // Sans empreinte publiée par GitHub, impossible de vérifier le fichier : pas de mise à jour
        object digest;
        var hash = asset.TryGetValue("digest", out digest) ? Regex.Match(digest as string ?? "", "^sha256:([0-9a-f]{64})$") : Match.Empty;
        if (!hash.Success) return null;

        var url = asset["browser_download_url"] as string ?? "";
        if (!url.StartsWith("https://github.com/", StringComparison.OrdinalIgnoreCase)) return null;

        return new Release { Version = version, Url = url, Sha256 = hash.Groups[1].Value, Size = Convert.ToInt64(asset["size"]) };
    }

    /// <summary>Télécharge, vérifie et met le nouvel EXE à la place de l'ancien.</summary>
    public static void Install(Release release, Action<int> percent)
    {
        var exe = ExePath;
        var temp = exe + ".new";
        var old = exe + ".old";

        byte[] data = null;
        using (var web = Client())
        {
            Exception error = null;
            var done = new System.Threading.ManualResetEvent(false);
            web.DownloadProgressChanged += (s, e) => percent(e.ProgressPercentage);
            web.DownloadDataCompleted += (s, e) => { if (e.Error != null) error = e.Error; else data = e.Result; done.Set(); };
            web.DownloadDataAsync(new Uri(release.Url));
            done.WaitOne();
            if (error != null) throw error;
        }
        if (data.Length != release.Size || DiscordModules.Hash(data) != release.Sha256)
            throw new LauncherException("Le fichier téléchargé ne correspond pas à la release. Mise à jour annulée.");

        File.WriteAllBytes(temp, data);
        // Un EXE compilé avec un numéro plus ancien que le tag ferait recommencer
        // la mise à jour à chaque démarrage
        var info = FileVersionInfo.GetVersionInfo(temp);
        if (new Version(info.FileMajorPart, info.FileMinorPart, info.FileBuildPart) < release.Version)
        {
            File.Delete(temp);
            throw new LauncherException("Le launcher de la release v" + release.Version.ToString(3)
                + " porte le numéro " + info.FileMajorPart + "." + info.FileMinorPart + "." + info.FileBuildPart + ". Mise à jour annulée.");
        }
        if (File.Exists(old)) File.Delete(old);
        File.Move(exe, old);
        try { File.Move(temp, exe); }
        catch { File.Move(old, exe); throw; } // remet l'ancien en place
    }

    public static void Restart()
    {
        Process.Start(new ProcessStartInfo(ExePath, RestartArgument) { UseShellExecute = false });
    }

    /// <summary>Supprime l'ancien EXE laissé par la mise à jour précédente.</summary>
    public static void CleanUp()
    {
        var exe = ExePath;
        foreach (var file in new[] { exe + ".old", exe + ".new" })
        {
            for (int i = 0; i < 10 && File.Exists(file); i++)
            {
                try { File.Delete(file); }
                catch (IOException) { System.Threading.Thread.Sleep(500); } // l'ancien processus se ferme encore
                catch (UnauthorizedAccessException) { System.Threading.Thread.Sleep(500); }
            }
        }
    }
}
}
