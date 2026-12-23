using PsuServer.Generated;
using PsuServer.Net;

namespace PsuServer.Servers
{
    /// <summary>
    /// The beta's patch check: hello (no encryption), then "nothing to update" and "complete".
    /// Reject malformed or unsupported commands instead of treating any 0x02 packet as a patch hello.
    /// </summary>
    public sealed class PatchServer : TcpServer
    {
        public PatchServer(int port, bool localOnly = false) : base("patch", port, localOnly) { }

        protected override void OnConnect(Conn c)
        {
            c.Send(PatchHello.Build());
        }

        protected override void OnPacket(Conn c, byte[] p)
        {
            if (!IsClientHello(p))
            {
                string command = p == null ? "????" : R.Cmd(p);
                int length = p == null ? 0 : p.Length;
                Log.Info(c.Name + " patch: expected 0200 client hello (" + PatchClientHello.Size + " bytes); got " + command + " (" + length + " bytes), closing");
                c.Close();
                return;
            }

            uint version = PatchClientHello.Version(p);
            Log.Info(c.Name + " patch check from client version " + version.ToString("X8") + ": up to date");
            c.Send(PatchUpdateInfo.Build());
            c.Send(PatchComplete.Build());
        }

        /// <summary>
        /// The patch-client-hello is exactly 0x20 bytes: category 0x02,
        /// subcommand 0x00, channel 0. Validate its header before reading +0x08.
        /// </summary>
        static bool IsClientHello(byte[] p)
        {
            return p != null
                && p.Length == PatchClientHello.Size
                && p[4] == PatchClientHello.Category
                && p[5] == PatchClientHello.Sub
                && p[6] == PatchClientHello.Channel;
        }
    }
}
