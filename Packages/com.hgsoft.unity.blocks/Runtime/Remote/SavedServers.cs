using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace UniBlocks.Remote
{
    /// <summary>Servers the app has connected to, kept in PlayerPrefs so they can be opened with one tap.</summary>
    public static class SavedServers
    {
        [Serializable]
        public class Server
        {
            public string name;      // project name the server reported
            public string address;
            public string token;
            public long lastUsed;    // unix seconds
        }

        [Serializable]
        class Store { public List<Server> servers = new List<Server>(); }

        const string Pref = "uniblocks.servers";
        const string OldAddress = "bc.address", OldToken = "bc.token";
        public const int Max = 20;

        /// <summary>Most recently used first.</summary>
        public static List<Server> All()
        {
            Store s = null;
            try { s = JsonUtility.FromJson<Store>(PlayerPrefs.GetString(Pref, "")); } catch (Exception) { }
            s ??= new Store();
            s.servers ??= new List<Server>();
            // the single address/token kept before v0.8.0
            if (!PlayerPrefs.HasKey(Pref) && PlayerPrefs.HasKey(OldAddress) && PlayerPrefs.HasKey(OldToken))
            {
                s.servers.Add(new Server { name = "", address = PlayerPrefs.GetString(OldAddress), token = PlayerPrefs.GetString(OldToken), lastUsed = Now });
                Write(s.servers);
            }
            return s.servers.Where(x => !string.IsNullOrEmpty(x.address)).OrderByDescending(x => x.lastUsed).ToList();
        }

        public static Server Last => All().FirstOrDefault();

        /// <summary>Remember a server after a successful connection (same address = same server).</summary>
        public static void Remember(string name, string address, string token)
        {
            var list = All();
            var key = Normalize(address);
            list.RemoveAll(x => Normalize(x.address) == key);
            list.Insert(0, new Server { name = name ?? "", address = address.Trim(), token = token.Trim(), lastUsed = Now });
            if (list.Count > Max) list.RemoveRange(Max, list.Count - Max);
            Write(list);
        }

        public static void Forget(string address)
        {
            var key = Normalize(address);
            var list = All();
            list.RemoveAll(x => Normalize(x.address) == key);
            Write(list);
        }

        static void Write(List<Server> list)
        {
            PlayerPrefs.SetString(Pref, JsonUtility.ToJson(new Store { servers = list }));
            PlayerPrefs.DeleteKey(OldAddress);
            PlayerPrefs.DeleteKey(OldToken);
            PlayerPrefs.Save();
        }

        // "100.1.2.3" and "http://100.1.2.3:7878/" are the same server
        static string Normalize(string a) => new BridgeClient(a, "").BaseUrl.ToLowerInvariant();

        static long Now => DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    }
}
