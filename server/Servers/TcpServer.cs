using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using PsuServer.Net;

namespace PsuServer.Servers
{
    /// <summary>One TCP connection carrying framed PSU packets.</summary>
    public class Conn
    {
        public readonly TcpClient Client;
        public readonly NetworkStream Stream;
        public readonly string Name;
        public readonly IPEndPoint Remote, Local;
        readonly object sendGate = new object();
        const int FragmentBytes = 0x4000, FragmentHead = 0x10;
        public volatile bool Closed;
        /// <summary>One of the launcher's simulated players (GameProtocolServer.GameAuth): its messages aren't written to the log.</summary>
        public volatile bool Quiet;

        public Conn(TcpClient c, string name)
        {
            Client = c;
            Client.NoDelay = true;
            Stream = c.GetStream();
            Remote = (IPEndPoint)c.Client.RemoteEndPoint;
            Local = (IPEndPoint)c.Client.LocalEndPoint;
            Name = name + " " + Remote;
        }

        public void Send(byte[] p)
        {
            if (Closed) return;
            if (!Quiet) Log.Debug(Name + " <- " + R.Cmd(p) + " (" + p.Length + " bytes)\n" + Hex.Dump(p, 192));
            try
            {
                lock (sendGate)
                {
                    if (p.Length <= FragmentBytes) Stream.Write(p, 0, p.Length);
                    else WriteFragments(p);
                }
            }
            catch (Exception e) { Log.Debug(Name + " send failed: " + e.Message); Close(); }
        }

        /// <summary>0B03 frames: size, 0B 03, the whole packet's size, how far this piece starts, then the piece. The game rebuilds the packet (825B2550).</summary>
        void WriteFragments(byte[] p)
        {
            for (int at = 0; at < p.Length; at += FragmentBytes)
            {
                int n = Math.Min(FragmentBytes, p.Length - at);
                var f = W.New(FragmentHead + n, 0x0B, 0x03, 0);
                W.U32(f, 8, (uint)p.Length);
                W.U32(f, 12, (uint)at);
                Buffer.BlockCopy(p, at, f, FragmentHead, n);
                Stream.Write(f, 0, f.Length);
            }
        }

        public void Close()
        {
            if (Closed) return;
            Closed = true;
            try { Client.Close(); } catch { }
        }
    }

    /// <summary>Accepts connections on a port and runs a packet loop for each on its own thread.</summary>
    public abstract class TcpServer
    {
        protected readonly string name;
        readonly int port;
        readonly bool localOnly;
        TcpListener listener;
        Thread thread;
        volatile bool running;
        protected readonly List<Conn> conns = new List<Conn>();

        protected TcpServer(string name, int port, bool localOnly = false) { this.name = name; this.port = port; this.localOnly = localOnly; }

        public void Start()
        {
            listener = new TcpListener(localOnly ? IPAddress.Loopback : IPAddress.Any, port);
            listener.ExclusiveAddressUse = true;
            listener.Start();
            running = true;
            thread = new Thread(AcceptLoop) { IsBackground = true, Name = name + " accept" };
            thread.Start();
            Log.Info(name + " server listening on port " + port);
        }

        public void Stop()
        {
            running = false;
            try { listener?.Stop(); } catch { }
            lock (conns) foreach (var c in conns.ToArray()) c.Close();
        }

        void AcceptLoop()
        {
            while (running)
            {
                TcpClient c;
                try { c = listener.AcceptTcpClient(); }
                catch { if (!running) return; continue; }
                var conn = new Conn(c, name);
                lock (conns) conns.Add(conn);
                new Thread(() => Run(conn)) { IsBackground = true, Name = conn.Name }.Start();
            }
        }

        void Run(Conn conn)
        {
            Log.Info(conn.Name + " connected");
            var framer = new Framer();
            var buf = new byte[0x10000];
            try
            {
                OnConnect(conn);
                while (!conn.Closed)
                {
                    int n = conn.Stream.Read(buf, 0, buf.Length);
                    if (n <= 0) break;
                    foreach (var p in framer.Push(buf, n))
                    {
                        Log.QuietHere = conn.Quiet;
                        Log.Debug(conn.Name + " -> " + R.Cmd(p) + " (" + p.Length + " bytes)\n" + Hex.Dump(p, 256));
                        OnPacket(conn, p);
                    }
                }
            }
            catch (Exception e) when (!(e is ThreadAbortException))
            {
                if (!conn.Closed) Log.Info(conn.Name + " ended: " + e.Message);
            }
            finally
            {
                conn.Close();
                lock (conns) conns.Remove(conn);
                try { OnDisconnect(conn); } catch (Exception e) { Log.Warn(conn.Name + " disconnect handler: " + e); }
                Log.Info(conn.Name + " disconnected");
            }
        }

        protected virtual void OnConnect(Conn c) { }
        protected abstract void OnPacket(Conn c, byte[] p);
        protected virtual void OnDisconnect(Conn c) { }
    }
}
