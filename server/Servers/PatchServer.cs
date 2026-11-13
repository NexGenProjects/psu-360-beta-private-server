using PsuServer.Generated;
using PsuServer.Net;

namespace PsuServer.Servers
{
    /// <summary>The beta's patch check: hello (no encryption), then "nothing to update" and "complete".</summary>
    public sealed class PatchServer : TcpServer
    {
        public PatchServer(int port, bool localOnly = false) : base("patch", port, localOnly) { }

        protected override void OnConnect(Conn c)
        {
            c.Send(PatchHello.Build());
        }

        protected override void OnPacket(Conn c, byte[] p)
        {
            if (p[4] == PatchClientHello.Category)
            {
                Log.Info(c.Name + " patch check from client version " + PatchClientHello.Version(p).ToString("X8") + ": up to date");
                c.Send(PatchUpdateInfo.Build());
                c.Send(PatchComplete.Build());
            }
            else
            {
                Log.Info(c.Name + " patch: unhandled command " + R.Cmd(p));
            }
        }
    }
}
