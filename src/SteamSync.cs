using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace GmodLauncher
{
    /// <summary>
    /// Abonnement et téléchargement via l'API Steam fournie avec GMod.
    /// Steam considère le jeu comme lancé tant que le processus qui utilise cette API
    /// existe : elle tourne donc dans un second processus (ce même EXE, --steam-sync),
    /// qui se ferme avant le lancement du jeu.
    /// </summary>
    public static class SteamSync
    {
        public const string Argument = "--steam-sync";
        const int StallSeconds = 180;

        // ---- Côté launcher -------------------------------------------------

        static Process child;

        public static void Run(string apiDll, IList<Addon> addons, Action<int, int, long, long> progress)
        {
            var psi = new ProcessStartInfo(Assembly.GetExecutingAssembly().Location, Argument + " \"" + apiDll + "\"")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                StandardOutputEncoding = Encoding.UTF8,
            };
            psi.EnvironmentVariables["SteamAppId"] = SteamInstall.GmodAppId.ToString();
            psi.EnvironmentVariables["SteamGameId"] = SteamInstall.GmodAppId.ToString();

            string error = "Le téléchargement s'est arrêté de façon inattendue.";
            using (var p = Process.Start(psi))
            {
                child = p;
                try
                {
                    foreach (var a in addons) p.StandardInput.WriteLine(a.Id + " " + a.Updated);
                    p.StandardInput.Close();

                    string line;
                    while ((line = p.StandardOutput.ReadLine()) != null)
                    {
                        var parts = line.Split(new[] { ' ' }, 2);
                        if (parts[0] == "OK") error = null;
                        else if (parts[0] == "ERR") error = parts[1];
                        else if (parts[0] == "P")
                        {
                            var n = parts[1].Split(' ').Select(long.Parse).ToArray();
                            progress((int)n[0], (int)n[1], n[2], n[3]);
                        }
                    }
                    p.WaitForExit();
                }
                finally { child = null; }
            }
            if (error != null) throw new LauncherException(error);
        }

        public static void Cancel()
        {
            var p = child;
            try { if (p != null) p.Kill(); }
            catch (Exception) { }
        }

        // ---- Côté second processus -----------------------------------------

        [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern IntPtr LoadLibrary(string path);
        [DllImport("kernel32", CharSet = CharSet.Ansi)]
        static extern IntPtr GetProcAddress(IntPtr module, string name);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        delegate int InitFlat([Out, MarshalAs(UnmanagedType.LPArray, SizeConst = 1024)] byte[] error);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        delegate void Void();
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        delegate IntPtr GetInterface();
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        delegate ulong Subscribe(IntPtr ugc, ulong id);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        delegate uint GetState(IntPtr ugc, ulong id);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        [return: MarshalAs(UnmanagedType.I1)]
        delegate bool Download(IntPtr ugc, ulong id, [MarshalAs(UnmanagedType.I1)] bool highPriority);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        [return: MarshalAs(UnmanagedType.I1)]
        delegate bool DownloadInfo(IntPtr ugc, ulong id, out ulong done, out ulong total);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        [return: MarshalAs(UnmanagedType.I1)]
        delegate bool InstallInfo(IntPtr ugc, ulong id, out ulong size, IntPtr folder, uint folderSize, out uint timestamp);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        delegate ulong CreateQuery(IntPtr ugc, [In] ulong[] ids, uint count);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        delegate ulong SendQuery(IntPtr ugc, ulong query);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        [return: MarshalAs(UnmanagedType.I1)]
        delegate bool ReleaseQuery(IntPtr ugc, ulong query);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        [return: MarshalAs(UnmanagedType.I1)]
        delegate bool QueryResult(IntPtr ugc, ulong query, uint index, IntPtr details);

        static T Get<T>(IntPtr lib, string name) where T : class
        {
            var p = GetProcAddress(lib, name);
            if (p == IntPtr.Zero) throw new LauncherException("Cette version de Garry's Mod n'est pas prise en charge (" + name + ").");
            return (T)(object)Marshal.GetDelegateForFunctionPointer(p, typeof(T));
        }

        const uint Subscribed = 1, Installed = 4, NeedsUpdate = 8, Downloading = 16, Pending = 32;

        public static int ChildMain(string apiDll)
        {
            var output = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true };
            try
            {
                var items = new List<KeyValuePair<ulong, long>>();
                string line;
                var input = new StreamReader(Console.OpenStandardInput());
                while ((line = input.ReadLine()) != null)
                {
                    var parts = line.Trim('﻿', ' ').Split(' ');
                    if (parts.Length == 2) items.Add(new KeyValuePair<ulong, long>(ulong.Parse(parts[0]), long.Parse(parts[1])));
                }
                Sync(apiDll, items, output);
                output.WriteLine("OK");
                return 0;
            }
            catch (IOException) { return 2; } // le launcher a été fermé
            catch (Exception e)
            {
                try { output.WriteLine("ERR " + e.Message.Replace('\r', ' ').Replace('\n', ' ')); }
                catch (IOException) { }
                return 1;
            }
        }

        /// <summary>
        /// Complète la version des addons non répertoriés et retire ceux qui n'existent plus.
        /// Sans réponse de Steam, la version reste inconnue : l'addon doit alors seulement être installé.
        /// </summary>
        static List<KeyValuePair<ulong, long>> ResolveVersions(IntPtr lib, IntPtr ugc, Void runCallbacks, List<KeyValuePair<ulong, long>> items)
        {
            // Positions dans la structure SteamUGCDetails_t du SDK Steam
            const int ResultOffset = 8, UpdatedOffset = 8172, BufferSize = 32768;
            const int PageSize = 50;

            var create = Get<CreateQuery>(lib, "SteamAPI_ISteamUGC_CreateQueryUGCDetailsRequest");
            var send = Get<SendQuery>(lib, "SteamAPI_ISteamUGC_SendQueryUGCRequest");
            var result = Get<QueryResult>(lib, "SteamAPI_ISteamUGC_GetQueryUGCResult");
            var release = Get<ReleaseQuery>(lib, "SteamAPI_ISteamUGC_ReleaseQueryUGCRequest");

            var versions = new Dictionary<ulong, long>(); // -1 = addon supprimé ou privé
            var unknown = items.Where(i => i.Value == 0).Select(i => i.Key).ToList();
            var buffer = Marshal.AllocHGlobal(BufferSize);
            try
            {
                for (int start = 0; start < unknown.Count; start += PageSize)
                {
                    var ids = unknown.Skip(start).Take(PageSize).ToArray();
                    var query = create(ugc, ids, (uint)ids.Length);
                    send(ugc, query);
                    var wait = Stopwatch.StartNew();
                    bool ready;
                    while (!(ready = result(ugc, query, 0, buffer)) && wait.Elapsed.TotalSeconds < 20)
                    {
                        runCallbacks();
                        Thread.Sleep(100);
                    }
                    for (uint n = 0; ready && n < ids.Length && result(ugc, query, n, buffer); n++)
                        versions[(ulong)Marshal.ReadInt64(buffer)] = Marshal.ReadInt32(buffer, ResultOffset) == 1
                            ? (uint)Marshal.ReadInt32(buffer, UpdatedOffset) : -1L;
                    release(ugc, query);
                }
            }
            finally { Marshal.FreeHGlobal(buffer); }

            return items.Select(i =>
            {
                long v;
                return versions.TryGetValue(i.Key, out v) ? new KeyValuePair<ulong, long>(i.Key, v) : i;
            }).Where(i => i.Value >= 0).ToList();
        }

        static void Sync(string apiDll, List<KeyValuePair<ulong, long>> items, TextWriter output)
        {
            var lib = LoadLibrary(apiDll);
            if (lib == IntPtr.Zero) throw new LauncherException("Impossible de charger l'API Steam de Garry's Mod.");

            if (Get<InitFlat>(lib, "SteamAPI_InitFlat")(new byte[1024]) != 0)
                throw new LauncherException("Steam a refusé la connexion. Vérifiez que Steam est ouvert, connecté, et que ce compte possède Garry's Mod.");
            var folder = Marshal.AllocHGlobal(1024);
            try
            {
                // Le numéro de version change avec les mises à jour de GMod
                var accessor = Enumerable.Range(16, 40).Reverse().Select(v => "SteamAPI_SteamUGC_v" + v.ToString("000"))
                    .FirstOrDefault(n => GetProcAddress(lib, n) != IntPtr.Zero);
                var ugc = accessor == null ? IntPtr.Zero : Get<GetInterface>(lib, accessor)();
                if (ugc == IntPtr.Zero) throw new LauncherException("Le Workshop Steam n'est pas disponible.");

                var runCallbacks = Get<Void>(lib, "SteamAPI_RunCallbacks");
                var subscribe = Get<Subscribe>(lib, "SteamAPI_ISteamUGC_SubscribeItem");
                var getState = Get<GetState>(lib, "SteamAPI_ISteamUGC_GetItemState");
                var download = Get<Download>(lib, "SteamAPI_ISteamUGC_DownloadItem");
                var downloadInfo = Get<DownloadInfo>(lib, "SteamAPI_ISteamUGC_GetItemDownloadInfo");
                var installInfo = Get<InstallInfo>(lib, "SteamAPI_ISteamUGC_GetItemInstallInfo");

                items = ResolveVersions(lib, ugc, runCallbacks, items);

                Func<KeyValuePair<ulong, long>, bool> isReady = item =>
                {
                    var s = getState(ugc, item.Key);
                    if ((s & Subscribed) == 0 || (s & Installed) == 0 || (s & (NeedsUpdate | Downloading | Pending)) != 0) return false;
                    ulong size; uint time;
                    return installInfo(ugc, item.Key, out size, folder, 1024, out time) && time >= item.Value;
                };

                var waiting = new Queue<KeyValuePair<ulong, long>>(items.Where(i => !isReady(i)));
                var stall = Stopwatch.StartNew();
                int lastDone = -1; long lastBytes = -1;

                while (true)
                {
                    // Par petits lots, pour ne pas saturer Steam avec une grosse collection
                    for (int n = 0; n < 10 && waiting.Count > 0; n++)
                    {
                        var id = waiting.Dequeue().Key;
                        if ((getState(ugc, id) & Subscribed) == 0) subscribe(ugc, id);
                        download(ugc, id, true);
                    }
                    runCallbacks();

                    int done = 0; long bytes = 0, total = 0;
                    foreach (var item in items)
                    {
                        if (isReady(item)) { done++; continue; }
                        ulong d, t;
                        if (downloadInfo(ugc, item.Key, out d, out t)) { bytes += (long)d; total += (long)t; }
                    }
                    output.WriteLine("P " + done + " " + items.Count + " " + bytes + " " + total);
                    if (done == items.Count) return;

                    if (done != lastDone || bytes != lastBytes || waiting.Count > 0) { lastDone = done; lastBytes = bytes; stall.Restart(); }
                    if (stall.Elapsed.TotalSeconds > StallSeconds)
                        throw new LauncherException("Le téléchargement n'avance plus (" + (items.Count - done) + " addon(s) restant(s)). Vérifiez l'espace disque et les téléchargements Steam, puis réessayez.");
                    Thread.Sleep(500);
                }
            }
            finally
            {
                Marshal.FreeHGlobal(folder);
                Get<Void>(lib, "SteamAPI_Shutdown")();
            }
        }
    }
}
