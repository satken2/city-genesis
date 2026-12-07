#if !UNITY_WEBGL && !(UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN)
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using UnityEngine;

/// <summary>
/// IPC transport outside Windows. Mono's named Mutex/EventWaitHandle do not work across processes there, so instead of
/// MMF this connects to Tauri's loopback socket (tauri src-tauri/src/ipc.rs `socket`). Each message is a little-endian
/// int32 length followed by the Envelope JSON. As with MMF, messages sent before the connection wait (up to CAPACITY).
/// When launched by Tauri (--ipc-port given), a lost connection means Tauri is gone, so Unity quits; the Editor reconnects.
/// </summary>
internal sealed class SocketIpcTransport : IIpcTransport
{
    // Must match DEFAULT_PORT in tauri src-tauri/src/ipc.rs. A Unity Editor started separately connects here.
    private const int DEFAULT_PORT = 45710;
    // Must match CAPACITY in tauri src-tauri/src/ipc.rs.
    private const int CAPACITY = 1024 * 1024;
    private const int RETRY_MS = 500;

    private readonly int _port;
    private readonly bool _launchedByTauri;
    private readonly object _sendLock = new object();
    private readonly Queue<byte[]> _pending = new Queue<byte[]>();
    private int _pendingBytes;
    private NetworkStream _stream;
    private TcpClient _client;
    private readonly ConcurrentQueue<string> _receiveQueue = new ConcurrentQueue<string>();
    private readonly Thread _thread;
    private volatile bool _running = true;
    private volatile bool _tauriLost;

    public event Action<string> OnMessageReceived;

    public SocketIpcTransport()
    {
        string[] args = Environment.GetCommandLineArgs();
        int index = Array.IndexOf(args, "--ipc-port");
        _launchedByTauri = index >= 0 && index + 1 < args.Length && int.TryParse(args[index + 1], out _port);
        if (!_launchedByTauri) _port = DEFAULT_PORT;

        _thread = new Thread(ConnectLoop) { Name = "IPC-SocketThread", IsBackground = true };
        _thread.Start();
    }

    public void Send(string json)
    {
        byte[] data = Encoding.UTF8.GetBytes(json);
        if (data.Length > CAPACITY)
            throw new ArgumentException($"Message too large: {data.Length} bytes");
        byte[] frame = new byte[4 + data.Length];
        frame[0] = (byte)data.Length;
        frame[1] = (byte)(data.Length >> 8);
        frame[2] = (byte)(data.Length >> 16);
        frame[3] = (byte)(data.Length >> 24);
        Buffer.BlockCopy(data, 0, frame, 4, data.Length);

        lock (_sendLock)
        {
            if (_stream != null)
            {
                try
                {
                    _stream.Write(frame, 0, frame.Length);
                    return;
                }
                catch (Exception)
                {
                    _stream = null;
                }
            }
            if (_pendingBytes + frame.Length > CAPACITY)
                throw new InvalidOperationException("IPC buffer full");
            _pending.Enqueue(frame);
            _pendingBytes += frame.Length;
        }
    }

    public void ProcessReceivedMessages()
    {
        while (_receiveQueue.TryDequeue(out string message))
        {
            try
            {
                OnMessageReceived?.Invoke(message);
            }
            catch (Exception e)
            {
                Debug.LogError($"SocketIpcTransport: message handling error: {e.Message}");
            }
        }
        if (_tauriLost)
        {
            _tauriLost = false;
            Debug.Log("SocketIpcTransport: connection to Tauri closed; quitting");
            Application.Quit();
        }
    }

    private void ConnectLoop()
    {
        while (_running)
        {
            var client = new TcpClient { NoDelay = true };
            try
            {
                client.Connect(IPAddress.Loopback, _port);
            }
            catch (Exception)
            {
                client.Close();
                Thread.Sleep(RETRY_MS);
                continue;
            }

            _client = client;
            NetworkStream stream = client.GetStream();
            lock (_sendLock)
            {
                try
                {
                    while (_pending.Count > 0)
                    {
                        byte[] frame = _pending.Dequeue();
                        _pendingBytes -= frame.Length;
                        stream.Write(frame, 0, frame.Length);
                    }
                    _stream = stream;
                }
                catch (Exception)
                {
                }
            }

            ReadLoop(stream);

            lock (_sendLock)
            {
                _stream = null;
            }
            client.Close();
            if (_launchedByTauri && _running)
            {
                _tauriLost = true;
                return;
            }
        }
    }

    private void ReadLoop(NetworkStream stream)
    {
        byte[] header = new byte[4];
        while (_running)
        {
            if (!ReadExactly(stream, header, 4))
                return;
            int length = header[0] | (header[1] << 8) | (header[2] << 16) | (header[3] << 24);
            if (length < 0 || length > CAPACITY)
                return;
            byte[] data = new byte[length];
            if (!ReadExactly(stream, data, length))
                return;
            _receiveQueue.Enqueue(Encoding.UTF8.GetString(data));
        }
    }

    private static bool ReadExactly(Stream stream, byte[] buffer, int count)
    {
        int offset = 0;
        while (offset < count)
        {
            int read;
            try
            {
                read = stream.Read(buffer, offset, count - offset);
            }
            catch (Exception)
            {
                return false;
            }
            if (read <= 0)
                return false;
            offset += read;
        }
        return true;
    }

    public void Dispose()
    {
        _running = false;
        lock (_sendLock)
        {
            _stream = null;
        }
        _client?.Close();
        if (_thread.IsAlive)
            _thread.Join(2000);
    }
}
#endif
