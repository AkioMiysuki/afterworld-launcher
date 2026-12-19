using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace GmodLauncher
{
    /// <summary>
    /// Medal remplace la présence Discord du jeu par la sienne. Son réglage « Discord Rich
    /// Presence » est dans sa base locale (SQLite), une par compte Medal. Medal la relit à
    /// chaque changement de jeu : inutile de le fermer. Seul ce réglage est modifié.
    /// </summary>
    public static class Medal
    {
        public static string DataFolder
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Medal"); }
        }

        /// <summary>Désactive la présence Discord de Medal pour chaque compte. Sans effet si Medal n'est pas installé.</summary>
        public static void DisableDiscordPresence(string folder)
        {
            if (!Directory.Exists(folder)) return;
            foreach (var db in Directory.GetFiles(folder, "medal-*.db").Where(f => Regex.IsMatch(Path.GetFileName(f), @"^medal-\d+\.db$")))
                Execute(db, Sql);
        }

        // X'02' = false au format JSONB de SQLite, celui qu'utilise Medal.
        // Réglage absent = activé. Rien n'est écrit s'il est déjà désactivé.
        const string Sql = "INSERT OR REPLACE INTO key_values (key, value) SELECT 'DiscordRpcEnabled', X'02' "
            + "WHERE NOT EXISTS (SELECT 1 FROM key_values WHERE key = 'DiscordRpcEnabled' AND value = X'02')";

        // ---- SQLite fourni avec Windows 10 et 11 ------------------------------

        const int ReadWrite = 2; // sans création : la base de Medal doit déjà exister

        [DllImport("winsqlite3")]
        static extern int sqlite3_open_v2(byte[] path, out IntPtr db, int flags, IntPtr vfs);
        [DllImport("winsqlite3")]
        static extern int sqlite3_busy_timeout(IntPtr db, int ms);
        [DllImport("winsqlite3")]
        static extern int sqlite3_exec(IntPtr db, byte[] sql, IntPtr callback, IntPtr arg, IntPtr error);
        [DllImport("winsqlite3")]
        static extern int sqlite3_close_v2(IntPtr db);

        static byte[] Utf8(string s) { return Encoding.UTF8.GetBytes(s + "\0"); }

        static void Execute(string path, string sql)
        {
            IntPtr db;
            int code = sqlite3_open_v2(Utf8(path), out db, ReadWrite, IntPtr.Zero);
            try
            {
                if (code == 0)
                {
                    sqlite3_busy_timeout(db, 3000); // Medal peut être en train d'écrire
                    code = sqlite3_exec(db, Utf8(sql), IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
                }
                if (code != 0) throw new LauncherException("réglage de Medal inaccessible (code " + code + ").");
            }
            finally { sqlite3_close_v2(db); }
        }
    }
}
