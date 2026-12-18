using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace GmodLauncher
{
    /// <summary>État du serveur, par le protocole A2S_INFO des serveurs Source.</summary>
    public class ServerStatus
    {
        public int Players, MaxPlayers;

        /// <summary>Null si le serveur ne répond pas.</summary>
        public static ServerStatus Query(string address)
        {
            for (int attempt = 0; attempt < 2; attempt++) // UDP : un paquet peut se perdre
            {
                try { return QueryOnce(address); }
                catch (SocketException) { }
                catch (IOException) { return null; } // réponse illisible
            }
            return null;
        }

        static ServerStatus QueryOnce(string address)
        {
            var parts = address.Split(':');
            using (var udp = new UdpClient())
            {
                udp.Client.ReceiveTimeout = 3000;
                udp.Connect(parts[0], parts.Length > 1 ? int.Parse(parts[1]) : 27015);
                var request = new byte[] { 255, 255, 255, 255, (byte)'T' }
                    .Concat(Encoding.ASCII.GetBytes("Source Engine Query\0")).ToArray();
                var from = new IPEndPoint(IPAddress.Any, 0);

                udp.Send(request, request.Length);
                var reply = udp.Receive(ref from);
                if (reply.Length >= 9 && reply[4] == 'A') // le serveur demande de renvoyer son code
                {
                    var again = request.Concat(reply.Skip(5).Take(4)).ToArray();
                    udp.Send(again, again.Length);
                    reply = udp.Receive(ref from);
                }
                return Parse(reply);
            }
        }

        public static ServerStatus Parse(byte[] reply)
        {
            using (var r = new BinaryReader(new MemoryStream(reply)))
            {
                r.ReadInt32();
                if (r.ReadByte() != 'I') throw new InvalidDataException();
                r.ReadByte(); // protocole
                for (int i = 0; i < 4; i++) while (r.ReadByte() != 0) { } // nom, map, dossier, mode
                r.ReadInt16();
                int players = r.ReadByte(), max = r.ReadByte(), bots = r.ReadByte();
                return new ServerStatus { Players = Math.Max(players - bots, 0), MaxPlayers = max };
            }
        }
    }

    /// <summary>Préférences du joueur, dans %APPDATA%.</summary>
    public class Settings
    {
        public bool Discord = true, Minimize = true, Medal = true;
        /// <summary>steam.exe choisi par le joueur, "" = détection automatique.</summary>
        public string SteamExe = "";
        static string FilePath
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AfterWorldLauncher", "settings.txt"); }
        }

        public static Settings Load()
        {
            var s = new Settings();
            try
            {
                var lines = File.ReadAllLines(FilePath);
                s.Discord = !lines.Contains("discord=0");
                s.Minimize = !lines.Contains("minimize=0");
                s.Medal = !lines.Contains("medal=0");
                var steam = lines.FirstOrDefault(l => l.StartsWith("steam="));
                if (steam != null) s.SteamExe = steam.Substring("steam=".Length).Trim();
            }
            catch (IOException) { } // premier lancement
            catch (UnauthorizedAccessException) { }
            return s;
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                File.WriteAllLines(FilePath, new[] { "discord=" + (Discord ? 1 : 0), "minimize=" + (Minimize ? 1 : 0), "medal=" + (Medal ? 1 : 0), "steam=" + SteamExe });
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
