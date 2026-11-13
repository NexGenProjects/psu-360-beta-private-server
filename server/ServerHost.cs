using System;
using PsuServer.Data;
using PsuServer.Servers;

namespace PsuServer
{
    /// <summary>Starts and stops every server part on this PC (systems.json rows).</summary>
    public sealed class ServerHost
    {
        public readonly Settings Settings;
        public readonly Storage Storage;
        XeniaApiServer api;
        PatchServer patch;
        GameProtocolServer login, game;

        public ServerHost(Settings s)
        {
            Settings = s;
            Storage = new Storage(s);
        }

        public void Start()
        {
            api = new XeniaApiServer(Settings.ApiPort);
            patch = new PatchServer(Settings.PatchPort);
            login = new GameProtocolServer(true, Settings, Storage);
            game = new GameProtocolServer(false, Settings, Storage);
            api.InLobby = ip => game.HasPlayerFrom(ip);
            api.Start();
            patch.Start();
            login.Start();
            game.Start();
            Melty.Pass("server-up");
        }

        public void Stop()
        {
            try { api?.Stop(); } catch { }
            try { patch?.Stop(); } catch { }
            try { login?.Stop(); } catch { }
            try { game?.Stop(); } catch { }
            Log.Info("server stopped");
        }
    }
}
