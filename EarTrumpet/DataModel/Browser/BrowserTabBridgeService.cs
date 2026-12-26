using Newtonsoft.Json;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace EarTrumpet.DataModel.Browser
{
    public class BrowserTabBridgeService
    {
        public const int DefaultPort = 47821;
        public const int MinPort = 1024;
        public const int MaxPort = 65535;
        private const int MaxPayloadBytes = 256 * 1024;
        private const int MaxHeaderBytes = 16 * 1024;
        private const int MaxFavIconUrlLength = 64 * 1024;
        private const int MaxTabsPerInstance = 100;
        private const int MaxStringLength = 256;
        private const int MaxUrlLength = 2048;
        private const int MaxInstanceIdLength = 128;
        private const string WebSocketGuid = "258EAFA5-E914-47DA-95CA-C5AB0DC85B11";

        private static readonly HashSet<string> ValidSinkStatuses =
            new HashSet<string>(StringComparer.Ordinal) { "ok", "needs_permission", "partial", "error" };

        public static BrowserTabBridgeService Current { get; } = new BrowserTabBridgeService();

        public event EventHandler TabsChanged;
        public event EventHandler StatusChanged;
        public event EventHandler<BrowserSinkResultEventArgs> SinkResultReceived;

        public int CurrentPort => _currentPort;
        public bool IsListening => _isListening;
        public bool HasError => _hasError;
        public string StatusMessage => _statusMessage;

        private readonly object _lifecycleLock = new object();
        private readonly object _stateLock = new object();
        private readonly ConcurrentDictionary<string, ClientConnection> _clientsByInstance =
            new ConcurrentDictionary<string, ClientConnection>(StringComparer.Ordinal);
        private readonly Dictionary<string, List<BrowserTabInfo>> _tabsByInstance =
            new Dictionary<string, List<BrowserTabInfo>>(StringComparer.Ordinal);

        private Dispatcher _dispatcher;
        private TcpListener _listener;
        private CancellationTokenSource _acceptCts;
        private volatile int _currentPort = DefaultPort;
        private volatile bool _isListening;
        private volatile bool _hasError;
        private volatile string _statusMessage = "Bridge parado.";

        private BrowserTabBridgeService()
        {
        }

        public bool Start(int port)
        {
            _dispatcher = _dispatcher ?? Dispatcher.CurrentDispatcher;
            return TryBindAndSwap(port, out _);
        }

        public bool Restart(int port, out string errorMessage)
        {
            _dispatcher = _dispatcher ?? Dispatcher.CurrentDispatcher;
            return TryBindAndSwap(port, out errorMessage);
        }

        public void Stop()
        {
            TcpListener oldListener;
            CancellationTokenSource oldCts;

            lock (_lifecycleLock)
            {
                oldListener = _listener;
                oldCts = _acceptCts;
                _listener = null;
                _acceptCts = null;
                _isListening = false;
                _hasError = false;
                _statusMessage = "Bridge parado.";
            }

            try { oldCts?.Cancel(); } catch { }
            try { oldListener?.Stop(); } catch { }
            oldCts?.Dispose();

            CloseAllClients();
            ClearAllTabs();
            RaiseStatusChanged();
        }

        private bool TryBindAndSwap(int port, out string errorMessage)
        {
            errorMessage = null;

            if (port < MinPort || port > MaxPort)
            {
                errorMessage = $"Porta inválida ({MinPort}–{MaxPort}).";
                lock (_lifecycleLock)
                {
                    _hasError = true;
                    _statusMessage = _isListening
                        ? $"{errorMessage} Mantendo porta {_currentPort}."
                        : errorMessage;
                }
                RaiseStatusChanged();
                return false;
            }

            TcpListener newListener = null;
            TcpListener oldListener = null;
            CancellationTokenSource oldCts = null;
            bool portChanged;

            lock (_lifecycleLock)
            {
                if (_isListening && _listener != null && _currentPort == port)
                {
                    _hasError = false;
                    UpdateListeningStatusLocked();
                    RaiseStatusChanged();
                    return true;
                }

                try
                {
                    newListener = new TcpListener(IPAddress.Loopback, port);
                    newListener.Start();
                }
                catch (Exception ex)
                {
                    try { newListener?.Stop(); } catch { }
                    Trace.WriteLine($"BrowserTabBridgeService Failed to bind port {port}: {ex}");

                    var reason = ex is SocketException se && se.SocketErrorCode == SocketError.AddressAlreadyInUse
                        ? "porta já está em uso"
                        : ex.Message;

                    errorMessage = _isListening
                        ? $"Não foi possível abrir a porta {port} ({reason}). Mantendo porta {_currentPort}."
                        : $"Não foi possível abrir a porta {port} ({reason}).";

                    _hasError = true;
                    _statusMessage = errorMessage;
                    RaiseStatusChanged();
                    return false;
                }

                portChanged = _isListening && _currentPort != port;
                oldListener = _listener;
                oldCts = _acceptCts;

                _listener = newListener;
                _currentPort = port;
                _isListening = true;
                _hasError = false;
                _acceptCts = new CancellationTokenSource();
                var token = _acceptCts.Token;

                UpdateListeningStatusLocked();

                Task.Run(() => AcceptLoopAsync(newListener, token));
            }

            // Stop previous listener only after the new one is bound and accepting.
            try { oldCts?.Cancel(); } catch { }
            try { oldListener?.Stop(); } catch { }
            oldCts?.Dispose();

            if (portChanged)
            {
                CloseAllClients();
                ClearAllTabs();
            }

            RaiseStatusChanged();
            return true;
        }

        public IReadOnlyList<BrowserTabInfo> GetTabsForExe(string exeName)
        {
            if (string.IsNullOrWhiteSpace(exeName))
            {
                return Array.Empty<BrowserTabInfo>();
            }

            var target = NormalizeBrowserName(exeName);
            lock (_stateLock)
            {
                var result = new List<BrowserTabInfo>();
                foreach (var list in _tabsByInstance.Values)
                {
                    foreach (var tab in list)
                    {
                        if (string.Equals(NormalizeBrowserName(tab.Browser), target, StringComparison.OrdinalIgnoreCase))
                        {
                            result.Add(tab);
                        }
                    }
                }
                return result;
            }
        }

        public void SetTabMuted(string instanceId, int tabId, bool muted)
        {
            if (string.IsNullOrEmpty(instanceId)) return;

            if (_clientsByInstance.TryGetValue(instanceId, out var client))
            {
                var payload = JsonConvert.SerializeObject(new
                {
                    type = "setMuted",
                    instanceId,
                    tabId,
                    muted
                });
                client.SendTextFireAndForget(payload);
            }
        }

        public void SetTabVolume(string instanceId, int tabId, float volume)
        {
            if (string.IsNullOrEmpty(instanceId)) return;

            var clamped = Math.Max(0f, Math.Min(1f, volume));
            if (_clientsByInstance.TryGetValue(instanceId, out var client))
            {
                var payload = JsonConvert.SerializeObject(new
                {
                    type = "setVolume",
                    instanceId,
                    tabId,
                    volume = clamped
                });
                client.SendTextFireAndForget(payload);
            }
        }

        public void SetTabSink(string instanceId, int tabId, string deviceLabel)
        {
            if (string.IsNullOrEmpty(instanceId)) return;

            if (_clientsByInstance.TryGetValue(instanceId, out var client))
            {
                var payload = JsonConvert.SerializeObject(new
                {
                    type = "setSink",
                    instanceId,
                    tabId,
                    deviceLabel = deviceLabel ?? string.Empty
                });
                client.SendTextFireAndForget(payload);
            }
        }

        public static bool IsSupportedBrowserExe(string exeName)
        {
            var normalized = NormalizeBrowserName(exeName);
            return normalized == "vivaldi" ||
                   normalized == "chrome" ||
                   normalized == "msedge" ||
                   normalized == "brave" ||
                   normalized == "opera";
        }

        private static string Truncate(string value, int maxLength)
        {
            if (string.IsNullOrEmpty(value)) return string.Empty;
            return value.Length <= maxLength ? value : value.Substring(0, maxLength);
        }

        private static string SanitizeFavIconUrl(string url)
        {
            if (string.IsNullOrWhiteSpace(url) || url.Length > MaxFavIconUrlLength)
            {
                return string.Empty;
            }

            var trimmed = url.Trim();
            if (trimmed.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
                trimmed.StartsWith("data:image/", StringComparison.OrdinalIgnoreCase))
            {
                return trimmed;
            }

            return string.Empty;
        }

        private static string NormalizeBrowserName(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return string.Empty;
            var trimmed = name.Trim().ToLowerInvariant();
            if (trimmed.EndsWith(".exe", StringComparison.Ordinal))
            {
                trimmed = trimmed.Substring(0, trimmed.Length - 4);
            }
            if (trimmed == "edge")
            {
                return "msedge";
            }
            return trimmed;
        }

        private async Task AcceptLoopAsync(TcpListener listener, CancellationToken token)
        {
            while (!token.IsCancellationRequested)
            {
                TcpClient tcpClient;
                try
                {
                    tcpClient = await listener.AcceptTcpClientAsync().ConfigureAwait(false);
                }
                catch (ObjectDisposedException)
                {
                    break;
                }
                catch (SocketException)
                {
                    if (token.IsCancellationRequested) break;
                    continue;
                }
                catch (Exception ex)
                {
                    Trace.WriteLine($"BrowserTabBridgeService Accept error: {ex}");
                    if (token.IsCancellationRequested) break;
                    continue;
                }

                _ = Task.Run(() => HandleClientAsync(tcpClient, token));
            }
        }

        private async Task HandleClientAsync(TcpClient tcpClient, CancellationToken serverToken)
        {
            ClientConnection registeredConnection = null;

            try
            {
                tcpClient.NoDelay = true;
                var stream = tcpClient.GetStream();

                if (!await PerformWebSocketHandshakeAsync(stream, serverToken).ConfigureAwait(false))
                {
                    tcpClient.Close();
                    return;
                }

                var connection = new ClientConnection(tcpClient, stream);

                while (!serverToken.IsCancellationRequested && tcpClient.Connected)
                {
                    var frame = await ReadFrameAsync(stream, serverToken).ConfigureAwait(false);
                    if (frame == null)
                    {
                        break;
                    }

                    if (frame.Opcode == 0x8) // Close
                    {
                        break;
                    }

                    if (frame.Opcode == 0x9) // Ping
                    {
                        await connection.SendControlFrameAsync(0xA, frame.Payload).ConfigureAwait(false);
                        continue;
                    }

                    if (frame.Opcode == 0xA) // Pong
                    {
                        continue;
                    }

                    if (frame.Opcode != 0x1) // Text
                    {
                        continue;
                    }

                    var json = Encoding.UTF8.GetString(frame.Payload);
                    BrowserBridgeMessage msg;
                    try
                    {
                        msg = JsonConvert.DeserializeObject<BrowserBridgeMessage>(json);
                    }
                    catch (Exception ex)
                    {
                        Trace.WriteLine($"BrowserTabBridgeService Invalid JSON: {ex.Message}");
                        continue;
                    }

                    if (msg == null || string.IsNullOrWhiteSpace(msg.Type))
                    {
                        continue;
                    }

                    if (msg.Type == "hello")
                    {
                        var sanitizedInstanceId = msg.InstanceId?.Trim();
                        if (string.IsNullOrWhiteSpace(sanitizedInstanceId) || sanitizedInstanceId.Length > MaxInstanceIdLength)
                        {
                            continue;
                        }

                        connection.InstanceId = sanitizedInstanceId;
                        connection.Browser = NormalizeBrowserName(string.IsNullOrWhiteSpace(msg.Browser) ? "vivaldi" : msg.Browser);

                        if (_clientsByInstance.TryGetValue(connection.InstanceId, out var existing) && !ReferenceEquals(existing, connection))
                        {
                            existing.Close();
                        }

                        _clientsByInstance[connection.InstanceId] = connection;
                        registeredConnection = connection;
                        UpdateStatusAndNotify();
                    }
                    else if (msg.Type == "ping")
                    {
                        connection.SendTextFireAndForget("{\"type\":\"pong\"}");
                    }
                    else if (msg.Type == "tabs")
                    {
                        var instanceId = !string.IsNullOrWhiteSpace(msg.InstanceId) ? msg.InstanceId.Trim() : connection.InstanceId;
                        if (string.IsNullOrWhiteSpace(instanceId) || instanceId.Length > MaxInstanceIdLength)
                        {
                            continue;
                        }

                        var browser = !string.IsNullOrWhiteSpace(connection.Browser) ? connection.Browser : "vivaldi";
                        var incoming = msg.Tabs ?? new List<BrowserTabInfo>();
                        var sanitizedTabs = new List<BrowserTabInfo>();

                        foreach (var tab in incoming.Take(MaxTabsPerInstance))
                        {
                            if (tab == null || tab.TabId < 0)
                            {
                                continue;
                            }

                            var vol = float.IsNaN(tab.Volume) || float.IsInfinity(tab.Volume)
                                ? 1.0f
                                : Math.Max(0f, Math.Min(1f, tab.Volume));

                            sanitizedTabs.Add(new BrowserTabInfo
                            {
                                TabId = tab.TabId,
                                InstanceId = instanceId,
                                Browser = browser,
                                Title = Truncate(tab.Title, MaxStringLength),
                                Url = Truncate(tab.Url, MaxUrlLength),
                                FavIconUrl = SanitizeFavIconUrl(tab.FavIconUrl),
                                Audible = tab.Audible,
                                Muted = tab.Muted,
                                Volume = vol,
                                SinkLabel = Truncate(tab.SinkLabel, MaxStringLength)
                            });
                        }

                        lock (_stateLock)
                        {
                            _tabsByInstance[instanceId] = sanitizedTabs;
                        }

                        RaiseTabsChanged();
                    }
                    else if (msg.Type == "sinkResult" && msg.TabId.HasValue)
                    {
                        if (msg.TabId.Value < 0)
                        {
                            continue;
                        }

                        var instanceId = !string.IsNullOrWhiteSpace(msg.InstanceId) ? msg.InstanceId.Trim() : connection.InstanceId;
                        if (string.IsNullOrWhiteSpace(instanceId) || instanceId.Length > MaxInstanceIdLength)
                        {
                            continue;
                        }

                        var status = (msg.Status ?? string.Empty).Trim();
                        if (!ValidSinkStatuses.Contains(status))
                        {
                            status = "error";
                        }

                        var args = new BrowserSinkResultEventArgs
                        {
                            InstanceId = instanceId,
                            TabId = msg.TabId.Value,
                            Status = status,
                            DeviceLabel = Truncate(msg.DeviceLabel, MaxStringLength),
                            Message = Truncate(msg.Message, MaxUrlLength)
                        };
                        RaiseSinkResultReceived(args);
                    }
                }
            }
            catch (Exception ex)
            {
                Trace.WriteLine($"BrowserTabBridgeService Client error: {ex.Message}");
            }
            finally
            {
                if (registeredConnection != null && !string.IsNullOrEmpty(registeredConnection.InstanceId))
                {
                    if (_clientsByInstance.TryGetValue(registeredConnection.InstanceId, out var current) && ReferenceEquals(current, registeredConnection))
                    {
                        _clientsByInstance.TryRemove(registeredConnection.InstanceId, out _);
                        lock (_stateLock)
                        {
                            _tabsByInstance.Remove(registeredConnection.InstanceId);
                        }
                        RaiseTabsChanged();
                        UpdateStatusAndNotify();
                    }
                }

                try { tcpClient.Close(); } catch { }
            }
        }

        private static async Task<bool> PerformWebSocketHandshakeAsync(NetworkStream stream, CancellationToken token)
        {
            var buffer = new byte[MaxHeaderBytes];
            int totalRead = 0;
            int headerEnd = -1;

            while (totalRead < buffer.Length)
            {
                var read = await stream.ReadAsync(buffer, totalRead, buffer.Length - totalRead, token).ConfigureAwait(false);
                if (read <= 0) return false;
                totalRead += read;

                var text = Encoding.ASCII.GetString(buffer, 0, totalRead);
                headerEnd = text.IndexOf("\r\n\r\n", StringComparison.Ordinal);
                if (headerEnd >= 0) break;
            }

            if (headerEnd < 0) return false;

            var headerText = Encoding.ASCII.GetString(buffer, 0, headerEnd);
            var lines = headerText.Split(new[] { "\r\n" }, StringSplitOptions.None);
            if (lines.Length == 0 || !lines[0].StartsWith("GET ", StringComparison.Ordinal))
            {
                return false;
            }

            var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 1; i < lines.Length; i++)
            {
                var sep = lines[i].IndexOf(':');
                if (sep > 0)
                {
                    headers[lines[i].Substring(0, sep).Trim()] = lines[i].Substring(sep + 1).Trim();
                }
            }

            if (!headers.TryGetValue("Origin", out var origin) ||
                (!origin.StartsWith("chrome-extension://", StringComparison.OrdinalIgnoreCase) &&
                 !origin.StartsWith("moz-extension://", StringComparison.OrdinalIgnoreCase)))
            {
                var forbidden = Encoding.ASCII.GetBytes("HTTP/1.1 403 Forbidden\r\nConnection: close\r\n\r\n");
                await stream.WriteAsync(forbidden, 0, forbidden.Length, token).ConfigureAwait(false);
                return false;
            }

            if (!headers.TryGetValue("Sec-WebSocket-Key", out var wsKey) || string.IsNullOrWhiteSpace(wsKey))
            {
                return false;
            }

            string acceptKey;
            using (var sha1 = SHA1.Create())
            {
                var combined = Encoding.ASCII.GetBytes(wsKey + WebSocketGuid);
                acceptKey = Convert.ToBase64String(sha1.ComputeHash(combined));
            }

            var response =
                "HTTP/1.1 101 Switching Protocols\r\n" +
                "Upgrade: websocket\r\n" +
                "Connection: Upgrade\r\n" +
                $"Sec-WebSocket-Accept: {acceptKey}\r\n\r\n";

            var responseBytes = Encoding.ASCII.GetBytes(response);
            await stream.WriteAsync(responseBytes, 0, responseBytes.Length, token).ConfigureAwait(false);
            return true;
        }

        private static async Task<WebSocketFrame> ReadFrameAsync(NetworkStream stream, CancellationToken token)
        {
            var header = await ReadExactAsync(stream, 2, token).ConfigureAwait(false);
            if (header == null) return null;

            var opcode = header[0] & 0x0F;
            var masked = (header[1] & 0x80) != 0;
            long payloadLength = header[1] & 0x7F;

            if (payloadLength == 126)
            {
                var ext = await ReadExactAsync(stream, 2, token).ConfigureAwait(false);
                if (ext == null) return null;
                payloadLength = (ext[0] << 8) | ext[1];
            }
            else if (payloadLength == 127)
            {
                var ext = await ReadExactAsync(stream, 8, token).ConfigureAwait(false);
                if (ext == null) return null;
                payloadLength = 0;
                for (int i = 0; i < 8; i++)
                {
                    payloadLength = (payloadLength << 8) | ext[i];
                }
            }

            if (payloadLength < 0 || payloadLength > MaxPayloadBytes)
            {
                return null;
            }

            byte[] maskKey = null;
            if (masked)
            {
                maskKey = await ReadExactAsync(stream, 4, token).ConfigureAwait(false);
                if (maskKey == null) return null;
            }

            var payload = payloadLength > 0
                ? await ReadExactAsync(stream, (int)payloadLength, token).ConfigureAwait(false)
                : new byte[0];

            if (payload == null) return null;

            if (masked)
            {
                for (int i = 0; i < payload.Length; i++)
                {
                    payload[i] ^= maskKey[i % 4];
                }
            }

            return new WebSocketFrame { Opcode = opcode, Payload = payload };
        }

        private static async Task<byte[]> ReadExactAsync(NetworkStream stream, int count, CancellationToken token)
        {
            var buffer = new byte[count];
            int offset = 0;
            while (offset < count)
            {
                var read = await stream.ReadAsync(buffer, offset, count - offset, token).ConfigureAwait(false);
                if (read <= 0) return null;
                offset += read;
            }
            return buffer;
        }

        private void CloseAllClients()
        {
            foreach (var kvp in _clientsByInstance.ToArray())
            {
                if (_clientsByInstance.TryRemove(kvp.Key, out var client))
                {
                    client.Close();
                }
            }
        }

        private void ClearAllTabs()
        {
            bool hadTabs;
            lock (_stateLock)
            {
                hadTabs = _tabsByInstance.Count > 0;
                _tabsByInstance.Clear();
            }
            if (hadTabs)
            {
                RaiseTabsChanged();
            }
        }

        private void UpdateListeningStatusLocked()
        {
            var count = _clientsByInstance.Count;
            var suffix = count == 0
                ? "nenhuma extensão conectada"
                : count == 1
                    ? "1 extensão conectada"
                    : $"{count} extensões conectadas";
            _statusMessage = $"Escutando em 127.0.0.1:{_currentPort} ({suffix}).";
        }

        private void UpdateStatusAndNotify()
        {
            lock (_lifecycleLock)
            {
                if (_isListening && !_hasError)
                {
                    UpdateListeningStatusLocked();
                }
            }
            RaiseStatusChanged();
        }

        private void RaiseTabsChanged()
        {
            var dispatcher = _dispatcher;
            if (dispatcher != null && !dispatcher.CheckAccess())
            {
                dispatcher.BeginInvoke((Action)(() => TabsChanged?.Invoke(this, EventArgs.Empty)));
            }
            else
            {
                TabsChanged?.Invoke(this, EventArgs.Empty);
            }
        }

        private void RaiseStatusChanged()
        {
            var dispatcher = _dispatcher;
            if (dispatcher != null && !dispatcher.CheckAccess())
            {
                dispatcher.BeginInvoke((Action)(() => StatusChanged?.Invoke(this, EventArgs.Empty)));
            }
            else
            {
                StatusChanged?.Invoke(this, EventArgs.Empty);
            }
        }

        private void RaiseSinkResultReceived(BrowserSinkResultEventArgs args)
        {
            var dispatcher = _dispatcher;
            if (dispatcher != null && !dispatcher.CheckAccess())
            {
                dispatcher.BeginInvoke((Action)(() => SinkResultReceived?.Invoke(this, args)));
            }
            else
            {
                SinkResultReceived?.Invoke(this, args);
            }
        }

        private sealed class WebSocketFrame
        {
            public int Opcode { get; set; }
            public byte[] Payload { get; set; }
        }

        private sealed class ClientConnection
        {
            private readonly TcpClient _tcpClient;
            private readonly NetworkStream _stream;
            private readonly SemaphoreSlim _sendLock = new SemaphoreSlim(1, 1);

            public string InstanceId { get; set; }
            public string Browser { get; set; }

            public ClientConnection(TcpClient tcpClient, NetworkStream stream)
            {
                _tcpClient = tcpClient;
                _stream = stream;
            }

            public void SendTextFireAndForget(string text)
            {
                var payload = Encoding.UTF8.GetBytes(text);
                _ = SendFrameAsync(0x1, payload);
            }

            public Task SendControlFrameAsync(int opcode, byte[] payload)
            {
                return SendFrameAsync(opcode, payload ?? new byte[0]);
            }

            private async Task SendFrameAsync(int opcode, byte[] payload)
            {
                if (!_tcpClient.Connected) return;

                await _sendLock.WaitAsync().ConfigureAwait(false);
                try
                {
                    if (!_tcpClient.Connected) return;

                    using (var ms = new MemoryStream())
                    {
                        ms.WriteByte((byte)(0x80 | (opcode & 0x0F)));

                        if (payload.Length <= 125)
                        {
                            ms.WriteByte((byte)payload.Length);
                        }
                        else if (payload.Length <= ushort.MaxValue)
                        {
                            ms.WriteByte(126);
                            ms.WriteByte((byte)((payload.Length >> 8) & 0xFF));
                            ms.WriteByte((byte)(payload.Length & 0xFF));
                        }
                        else
                        {
                            ms.WriteByte(127);
                            long len = payload.Length;
                            for (int i = 7; i >= 0; i--)
                            {
                                ms.WriteByte((byte)((len >> (8 * i)) & 0xFF));
                            }
                        }

                        if (payload.Length > 0)
                        {
                            ms.Write(payload, 0, payload.Length);
                        }

                        var frame = ms.ToArray();
                        await _stream.WriteAsync(frame, 0, frame.Length).ConfigureAwait(false);
                    }
                }
                catch
                {
                    // Client disconnected; cleanup happens in read loop.
                }
                finally
                {
                    _sendLock.Release();
                }
            }

            public void Close()
            {
                try { _tcpClient.Close(); } catch { }
            }
        }
    }
}
