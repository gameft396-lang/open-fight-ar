using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using UnityEngine;

namespace OpenFight
{
    /// <summary>
    /// v20: raw RFC6455 WebSocket client over TcpClient+SslStream.
    /// System.Net.WebSockets.ClientWebSocket is NOT supported on
    /// Android IL2CPP (v19 server never connected on phone) — this
    /// implementation works there. Server: free Cloudflare Worker,
    /// live-verified create/join/ready/start/fire 2026-12-25.
    /// </summary>
    public class MultiplayerClient : MonoBehaviour
    {
        public const string Host = "open-fight-server.gameft396.workers.dev";
        public static MultiplayerClient Instance { get; private set; }

        [Serializable] public class PlayerInfo
        {
            public string id, name, team, weaponId;
            public int health, maxHealth, kills, deaths, score;
            public bool alive, ready, isHost;
        }
        [Serializable] private class RoomSnap
        {
            public string code, mode, status;
            public int remainingSec;
            public List<PlayerInfo> players;
        }
        [Serializable] private class Msg
        {
            public string type, code, message, player_id, attacker_id,
                target_id, shooter_id, weapon_id, data;
            public int damage, target_health, players_found, countdown_sec;
            public RoomSnap room;
        }

        public event Action<string> OnStatus;
        public event Action<string> OnRoomCode;
        public event Action<List<PlayerInfo>> OnPlayers;
        public event Action OnMatchStarted;
        public event Action<string, string, int, int> OnPlayerHit; // attacker,target,dmg,hp
        public event Action<string, string> OnPlayerDown;
        public event Action<string, string> OnVoice;
        public event Action<int, int> OnQueue; // players found, countdown sec
        public bool InPublicQueue { get; private set; } // fromId, base64 pcm16 8k
        public string RoomCode { get; private set; }
        public string MyId { get; private set; }
        public bool IsHost { get; private set; }
        public List<PlayerInfo> Players { get; private set; } = new List<PlayerInfo>();
        public bool Connected => _stream != null && _tcp != null && _tcp.Connected;

        private TcpClient _tcp;
        private SslStream _stream;
        private Thread _thread;
        private volatile bool _running;
        private readonly ConcurrentQueue<string> _inbox = new ConcurrentQueue<string>();
        private readonly Queue<string> _pending = new Queue<string>();
        private readonly object _sendLock = new object();
        private int _seq;

        private void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(gameObject); return; }
            Instance = this;
            DontDestroyOnLoad(gameObject);
        }
        public static MultiplayerClient Ensure()
        {
            if (Instance != null) return Instance;
            return new GameObject("MultiplayerClient").AddComponent<MultiplayerClient>();
        }

        private static string Esc(string s) =>
            (s ?? "").Replace("\\", "").Replace("\"", "").Trim();

        public void CreateRoom(string mode, string playerName)
        {
            string weapon = PlayerPrefs.GetString("of_weapon", "rifle_vanguard");
            string cat = weapon.Contains("pistol") ? "pistol" :
                weapon.Contains("smg") ? "smg" :
                weapon.Contains("shotgun") ? "shotgun" :
                weapon.Contains("sniper") || weapon.Contains("dmr") ? "sniper" :
                weapon.Contains("heavy") ? "heavy" : "rifle";
            Queue("{\"type\":\"create_room\",\"mode\":\"" + (mode == "teams" ? "teams" : "ffa") +
                "\",\"player_name\":\"" + Esc(playerName) + "\",\"weapon_id\":\"" + cat + "\"}");
        }
        public void JoinRoom(string code, string playerName) =>
            Queue("{\"type\":\"join_room\",\"code\":\"" + Esc(code.ToUpperInvariant()) +
                "\",\"player_name\":\"" + Esc(playerName) + "\",\"weapon_id\":\"rifle\"}");
        public void SetReady(bool ready) =>
            Queue("{\"type\":\"ready\",\"ready\":" + (ready ? "true" : "false") + "}");
        public void StartMatch() => Queue("{\"type\":\"start_match\"}");
        public void SendFire(string targetId) =>
            Queue("{\"type\":\"fire\",\"seq\":" + (++_seq) +
                ",\"target_player_id\":\"" + Esc(targetId) + "\"}");
        public void SendState(float yaw) =>
            Queue("{\"type\":\"state\",\"rot\":{\"yaw\":" +
                yaw.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + "}}");
        public void SendVoice(string base64Pcm) =>
            Queue("{\"type\":\"voice\",\"data\":\"" + base64Pcm + "\"}");
        public void QuickPlay(string playerName)
        {
            InPublicQueue = true;
            string weapon = PlayerPrefs.GetString("of_weapon", "rifle_vanguard");
            string cat = weapon.Contains("pistol") ? "pistol" :
                weapon.Contains("smg") ? "smg" :
                weapon.Contains("shotgun") ? "shotgun" :
                weapon.Contains("sniper") || weapon.Contains("dmr") ? "sniper" :
                weapon.Contains("heavy") ? "heavy" : "rifle";
            Queue("{\"type\":\"quick_play\",\"player_name\":\"" + Esc(playerName) +
                "\",\"weapon_id\":\"" + cat + "\"}");
        }
        public void CancelQuick() { InPublicQueue = false; Queue("{\"type\":\"cancel_quick\"}"); RoomCode = null; }
        public void Leave() { InPublicQueue = false; Queue("{\"type\":\"leave_room\"}"); RoomCode = null; }

        private void Queue(string json)
        {
            lock (_pending) _pending.Enqueue(json);
            if (!Connected && !_running) Connect();
            else Flush();
        }
        private void Flush()
        {
            if (!Connected) return;
            lock (_pending)
                while (_pending.Count > 0) SendFrame(_pending.Dequeue());
        }

        private int _retries;
        private void Connect()
        {
            _running = true;
            OnStatus?.Invoke("CONNECTING TO SERVER…");
            _thread = new Thread(ConnectLoop) { IsBackground = true };
            _thread.Start();
        }

        private void ConnectLoop()
        {
            try
            {
                _tcp = new TcpClient();
                _tcp.Connect(Host, 443);
                _stream = new SslStream(_tcp.GetStream(), false,
                    (s, c, ch, e) => true);
                _stream.AuthenticateAsClient(Host);
                // RFC6455 upgrade handshake
                byte[] keyBytes = new byte[16];
                using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(keyBytes);
                string key = Convert.ToBase64String(keyBytes);
                string req = "GET /ws HTTP/1.1\r\nHost: " + Host +
                    "\r\nUpgrade: websocket\r\nConnection: Upgrade" +
                    "\r\nSec-WebSocket-Key: " + key +
                    "\r\nSec-WebSocket-Version: 13\r\n\r\n";
                byte[] rb = Encoding.ASCII.GetBytes(req);
                _stream.Write(rb, 0, rb.Length);
                _stream.Flush();
                // read headers until \r\n\r\n
                var head = new StringBuilder();
                var one = new byte[1];
                while (!head.ToString().EndsWith("\r\n\r\n"))
                {
                    int n = _stream.Read(one, 0, 1);
                    if (n <= 0) throw new IOException("handshake closed");
                    head.Append((char)one[0]);
                    if (head.Length > 8192) throw new IOException("handshake too big");
                }
                if (!head.ToString().Contains("101"))
                    throw new IOException("handshake rejected: " + head.ToString().Split('\n')[0]);
                _inbox.Enqueue("{\"type\":\"_connected\"}");
                ReadLoop();
            }
            catch (Exception e)
            {
                Debug.LogError("[OpenFight] MP connect failed: " + e.Message);
                if (_retries < 2) { _retries++;
                    _inbox.Enqueue("{\"type\":\"_status\",\"message\":\"RECONNECTING… ("+_retries+"/2)\"}");
                    System.Threading.Thread.Sleep(1500); ConnectLoop(); return; }
                _inbox.Enqueue("{\"type\":\"_failed\",\"message\":\"" +
                    Esc(e.Message) + "\"}");
            }
            finally { _running = false; Cleanup(); }
        }

        private void Cleanup()
        {
            try { _stream?.Dispose(); } catch { }
            try { _tcp?.Close(); } catch { }
            _stream = null; _tcp = null;
        }

        private bool ReadExact(byte[] buf, int count)
        {
            int got = 0;
            while (got < count)
            {
                int n = _stream.Read(buf, got, count - got);
                if (n <= 0) return false;
                got += n;
            }
            return true;
        }

        private void ReadLoop()
        {
            var frag = new MemoryStream();
            while (true)
            {
                var h = new byte[2];
                if (!ReadExact(h, 2)) return;
                bool fin = (h[0] & 0x80) != 0;
                int opcode = h[0] & 0x0F;
                bool masked = (h[1] & 0x80) != 0;
                long len = h[1] & 0x7F;
                if (len == 126)
                {
                    var b = new byte[2]; if (!ReadExact(b, 2)) return;
                    len = (b[0] << 8) | b[1];
                }
                else if (len == 127)
                {
                    var b = new byte[8]; if (!ReadExact(b, 8)) return;
                    len = 0; foreach (byte x in b) len = (len << 8) | x;
                }
                byte[] mask = null;
                if (masked) { mask = new byte[4]; if (!ReadExact(mask, 4)) return; }
                if (len > 4 * 1024 * 1024) return;
                var payload = new byte[len];
                if (len > 0 && !ReadExact(payload, (int)len)) return;
                if (masked)
                    for (int i = 0; i < payload.Length; i++)
                        payload[i] ^= mask[i % 4];
                if (opcode == 8) return;               // close
                if (opcode == 9) { SendRaw(0x8A, payload); continue; } // ping->pong
                if (opcode == 10) continue;
                frag.Write(payload, 0, payload.Length);
                if (fin)
                {
                    _inbox.Enqueue(Encoding.UTF8.GetString(frag.ToArray()));
                    frag.SetLength(0);
                }
            }
        }

        private void SendFrame(string text) =>
            SendRaw(0x81, Encoding.UTF8.GetBytes(text));

        private void SendRaw(byte firstByte, byte[] payload)
        {
            if (_stream == null) return;
            lock (_sendLock)
            {
                try
                {
                    using (var ms = new MemoryStream())
                    {
                        ms.WriteByte(firstByte);
                        if (payload.Length < 126)
                            ms.WriteByte((byte)(0x80 | payload.Length));
                        else if (payload.Length < 65536)
                        {
                            ms.WriteByte(0x80 | 126);
                            ms.WriteByte((byte)(payload.Length >> 8));
                            ms.WriteByte((byte)payload.Length);
                        }
                        else
                        {
                            ms.WriteByte(0x80 | 127);
                            for (int i = 7; i >= 0; i--)
                                ms.WriteByte((byte)((long)payload.Length >> (8 * i)));
                        }
                        byte[] mask = new byte[4];
                        using (var rng = RandomNumberGenerator.Create())
                            rng.GetBytes(mask);
                        ms.Write(mask, 0, 4);
                        for (int i = 0; i < payload.Length; i++)
                            ms.WriteByte((byte)(payload[i] ^ mask[i % 4]));
                        byte[] frame = ms.ToArray();
                        _stream.Write(frame, 0, frame.Length);
                        _stream.Flush();
                    }
                }
                catch (Exception e)
                { Debug.LogWarning("[OpenFight] MP send failed: " + e.Message); }
            }
        }

        private void Update()
        {
            while (_inbox.TryDequeue(out string json))
            {
                Msg msg = null;
                try { msg = JsonUtility.FromJson<Msg>(json); } catch { }
                if (msg == null || string.IsNullOrEmpty(msg.type)) continue;
                switch (msg.type)
                {
                    case "_connected":
                        _retries=0; OnStatus?.Invoke("SERVER CONNECTED");
                        Flush();
                        break;
                    case "_status": OnStatus?.Invoke(msg.message); break;
                    case "_failed":
                        OnStatus?.Invoke("SERVER CONNECT FAILED — CHECK INTERNET");
                        break;
                    case "welcome":
                        MyId = msg.player_id;
                        ApplyRoom(msg.room);
                        OnStatus?.Invoke("IN ROOM " + RoomCode + " — SHARE THE CODE");
                        break;
                    case "room_state":
                    case "player_left":
                    case "player_respawned":
                        ApplyRoom(msg.room);
                        break;
                    case "queue_state":
                        ApplyRoom(msg.room);
                        OnQueue?.Invoke(msg.players_found, msg.countdown_sec);
                        OnStatus?.Invoke(msg.countdown_sec > 0
                            ? "MATCH FOUND — STARTING IN " + msg.countdown_sec + "s (" + msg.players_found + " PLAYERS)"
                            : "SEARCHING… " + msg.players_found + " PLAYER(S) FOUND");
                        break;
                    case "match_started":
                        InPublicQueue = false;
                        ApplyRoom(msg.room);
                        OnStatus?.Invoke("MATCH STARTED!");
                        OnMatchStarted?.Invoke();
                        break;
                    case "match_ended": OnStatus?.Invoke("MATCH ENDED"); break;
                    case "player_hit":
                        OnPlayerHit?.Invoke(msg.attacker_id, msg.target_id,
                            msg.damage, msg.target_health);
                        break;
                    case "player_down":
                        ApplyRoom(msg.room);
                        OnPlayerDown?.Invoke(msg.attacker_id, msg.target_id);
                        break;
                    case "voice":
                        OnVoice?.Invoke(msg.player_id, msg.data);
                        break;
                    case "error":
                        OnStatus?.Invoke("SERVER: " + (msg.message ?? msg.code));
                        break;
                }
            }
        }

        private void ApplyRoom(RoomSnap room)
        {
            if (room == null) return;
            RoomCode = room.code;
            Players = room.players ?? new List<PlayerInfo>();
            foreach (var p in Players)
                if (p.id == MyId) IsHost = p.isHost;
            PlayerPrefs.SetString("of_room", RoomCode ?? "");
            PlayerPrefs.Save();
            OnRoomCode?.Invoke(RoomCode);
            OnPlayers?.Invoke(Players);
        }

        private void OnDestroy()
        {
            _running = false;
            Cleanup();
            if (Instance == this) Instance = null;
        }
    }
}
