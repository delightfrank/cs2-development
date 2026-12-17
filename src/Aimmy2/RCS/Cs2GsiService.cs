using System.Buffers;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using Newtonsoft.Json.Linq;
using Other;

namespace Aimmy2.RCS;

internal readonly record struct GsiState(
    bool Connected,
    bool IsAlive,
    string? RawWeapon,
    string? MappedWeapon,
    int AmmoClip);

internal sealed class Cs2GsiService : IDisposable
{
    internal const int DefaultPort = 59873;
    private const int ClientIoTimeoutMs = 2000;
    private const string ConfigFileName = "gamestate_integration_rcs.cfg";
    private static readonly byte[] OkResponse =
        "HTTP/1.1 200 OK\r\nContent-Type: text/plain\r\nContent-Length: 2\r\nConnection: close\r\n\r\nOK"u8.ToArray();

    private readonly int _port;
    private readonly SemaphoreSlim _clientSlots = new(8, 8);
    private TcpListener? _listener;
    private CancellationTokenSource? _cts;
    private Task? _acceptTask;
    private bool _disposed;

    internal GsiState CurrentState { get; private set; }
    internal bool IsListening { get; private set; }

    internal event Action<GsiState>? StateChanged;

    internal Cs2GsiService(int port = DefaultPort)
    {
        _port = port;
    }

    internal bool Start()
    {
        if (IsListening)
            return true;

        GenerateCs2GsiConfig(_port);

        try
        {
            _cts = new CancellationTokenSource();
            _listener = new TcpListener(IPAddress.Loopback, _port);
            _listener.Start();
            IsListening = true;
            _acceptTask = Task.Run(() => AcceptLoopAsync(_cts.Token));
            LogManager.Log(LogManager.LogLevel.Info, $"[RCS] GSI 监听已启动: http://127.0.0.1:{_port}");
            return true;
        }
        catch (SocketException ex)
        {
            LogManager.Log(LogManager.LogLevel.Warning,
                $"[RCS] GSI 端口 {_port} 占用或启动失败（若同时开了原版 Artanis-RCS 请先关闭）: {ex.Message}", true, 5000);
            Stop();
        _clientSlots.Dispose();
            return false;
        }
        catch (Exception ex)
        {
            LogManager.Log(LogManager.LogLevel.Warning, $"[RCS] GSI 启动失败: {ex.Message}");
            Stop();
        _clientSlots.Dispose();
            return false;
        }
    }

    internal void Stop()
    {
        IsListening = false;
        try { _cts?.Cancel(); } catch { }
        try { _listener?.Stop(); } catch { }

        try
        {
            if (_acceptTask != null && !_acceptTask.IsCompleted)
                _acceptTask.Wait(TimeSpan.FromSeconds(1));
        }
        catch { }

        _cts?.Dispose();
        _cts = null;
        _listener = null;
        _acceptTask = null;
        CurrentState = default;
    }

    private async Task AcceptLoopAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested && _listener != null)
        {
            try
            {
                TcpClient client = await _listener.AcceptTcpClientAsync(token).ConfigureAwait(false);
                if (!_clientSlots.Wait(0))
                {
                    client.Dispose();
                    continue;
                }
                _ = Task.Run(() => HandleClientAsync(client, token), token);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }
            catch (SocketException) when (token.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                LogManager.Log(LogManager.LogLevel.Warning, $"[RCS] GSI Accept 异常: {ex.Message}");
                await Task.Delay(50, token).ConfigureAwait(false);
            }
        }
    }

    private async Task HandleClientAsync(TcpClient client, CancellationToken token)
    {
        byte[] buf = ArrayPool<byte>.Shared.Rent(4096);
        using (client)
        {
            try
            {
                using var ioCts = CancellationTokenSource.CreateLinkedTokenSource(token);
                ioCts.CancelAfter(ClientIoTimeoutMs);
                CancellationToken ioToken = ioCts.Token;

                await using NetworkStream stream = client.GetStream();

                using var headerBytes = new MemoryStream(1024);
                int headerEnd = -1;
                int buffered = 0;

                while (headerEnd < 0 && headerBytes.Length < 65536)
                {
                    int read = await stream.ReadAsync(buf, ioToken).ConfigureAwait(false);
                    if (read <= 0)
                        return;

                    headerBytes.Write(buf, 0, read);
                    byte[] arr = headerBytes.GetBuffer();
                    buffered = (int)headerBytes.Length;
                    headerEnd = FindHeaderEnd(arr, buffered);
                }

                if (headerEnd < 0)
                    return;

                byte[] fullBuffer = headerBytes.GetBuffer();
                string headers = Encoding.ASCII.GetString(fullBuffer, 0, headerEnd);
                int contentLength = ParseContentLength(headers);

                int bodyStart = headerEnd + 4;
                int alreadyReadBody = Math.Max(0, buffered - bodyStart);

                string jsonBody = string.Empty;
                if (contentLength > 0 && contentLength <= 2 * 1024 * 1024)
                {
                    byte[] bodyBytes = new byte[contentLength];
                    int copied = Math.Min(alreadyReadBody, contentLength);
                    if (copied > 0)
                        Buffer.BlockCopy(fullBuffer, bodyStart, bodyBytes, 0, copied);

                    int offset = copied;
                    while (offset < contentLength)
                    {
                        int read = await stream.ReadAsync(bodyBytes.AsMemory(offset, contentLength - offset), ioToken)
                            .ConfigureAwait(false);
                        if (read <= 0)
                            break;
                        offset += read;
                    }

                    jsonBody = Encoding.UTF8.GetString(bodyBytes, 0, offset);
                }

                await stream.WriteAsync(OkResponse, ioToken).ConfigureAwait(false);

                if (!string.IsNullOrWhiteSpace(jsonBody))
                    ProcessGsiPayload(jsonBody);
            }
            catch
            {
                // Ignore transient client disconnects or IO timeouts
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(buf);
                try { _clientSlots.Release(); } catch (ObjectDisposedException) { }
            }
        }
    }

    private void ProcessGsiPayload(string jsonBody)
    {
        try
        {
            var root = JObject.Parse(jsonBody);
            if (root["player"] is not JObject player)
                return;

            int health = player["state"]?["health"]?.Value<int?>() ?? 0;
            bool isAlive = health > 0;

            string? rawWeapon = null;
            int ammoClip = 0;
            if (player["weapons"] is JObject weapons)
            {
                foreach (var prop in weapons.Properties())
                {
                    if (prop.Value is JObject w &&
                        string.Equals(w["state"]?.Value<string>(), "active", StringComparison.OrdinalIgnoreCase))
                    {
                        rawWeapon = w["name"]?.Value<string>();
                        ammoClip = Math.Max(0, w["ammo_clip"]?.Value<int?>() ?? 0);
                        break;
                    }
                }
            }

            string? mapped = null;
            if (RcsWeaponCatalog.TryMapGsiWeapon(rawWeapon, out var m))
                mapped = m;

            var next = new GsiState(true, isAlive, rawWeapon, mapped, ammoClip);
            if (!next.Equals(CurrentState))
            {
                CurrentState = next;
                StateChanged?.Invoke(next);
            }
        }
        catch
        {
            // Ignore malformed JSON payloads
        }
    }

    private static int FindHeaderEnd(byte[] buffer, int length)
    {
        for (int i = 0; i <= length - 4; i++)
        {
            if (buffer[i] == '\r' && buffer[i + 1] == '\n' && buffer[i + 2] == '\r' && buffer[i + 3] == '\n')
                return i;
        }
        return -1;
    }

    private static int ParseContentLength(string headers)
    {
        foreach (string line in headers.Split("\r\n", StringSplitOptions.RemoveEmptyEntries))
        {
            if (line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase))
            {
                string val = line["Content-Length:".Length..].Trim();
                if (int.TryParse(val, out int len))
                    return len;
            }
        }
        return 0;
    }

    internal static bool GenerateCs2GsiConfig(int port = DefaultPort)
    {
        try
        {
            string? cs2CfgDir = FindCs2ConfigDirectory();
            if (string.IsNullOrEmpty(cs2CfgDir))
            {
                LogManager.Log(LogManager.LogLevel.Warning, "[RCS] 未自动找到 CS2 cfg 目录，跳过写入 GSI 配置。");
                return false;
            }

            string filePath = Path.Combine(cs2CfgDir, ConfigFileName);
            string content = $$"""
                "Artanis RCS Integration"
                {
                    "uri"                   "http://127.0.0.1:{{port}}"
                    "timeout"               "5.0"
                    "buffer"                "0.1"
                    "throttle"              "0.1"
                    "heartbeat"             "10.0"
                    "data"
                    {
                        "player_state"          "1"
                        "player_weapons"        "1"
                        "round"                 "1"
                        "bomb"                  "1"
                    }
                }
                """.Replace("\r\n", "\n");

            if (File.Exists(filePath))
            {
                string existing = File.ReadAllText(filePath, Encoding.UTF8).Replace("\r\n", "\n").Trim();
                if (string.Equals(existing, content.Trim(), StringComparison.Ordinal))
                    return true;
            }

            File.WriteAllText(filePath, content, new UTF8Encoding(false));
            LogManager.Log(LogManager.LogLevel.Info, $"[RCS] 已生成/更新 CS2 GSI 配置: {filePath}");
            return true;
        }
        catch (Exception ex)
        {
            LogManager.Log(LogManager.LogLevel.Warning, $"[RCS] 写入 CS2 GSI 配置失败: {ex.Message}");
            return false;
        }
    }

    private static string? FindCs2ConfigDirectory()
    {
        var steamRoots = new List<string>();
        try
        {
            using var hklm = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\WOW6432Node\Valve\Steam");
            if (hklm?.GetValue("InstallPath") is string p1 && Directory.Exists(p1))
                steamRoots.Add(p1);
        }
        catch { }

        try
        {
            using var hkcu = Registry.CurrentUser.OpenSubKey(@"SOFTWARE\Valve\Steam");
            if (hkcu?.GetValue("SteamPath") is string p2 && Directory.Exists(p2) &&
                !steamRoots.Contains(p2, StringComparer.OrdinalIgnoreCase))
                steamRoots.Add(p2);
        }
        catch { }

        foreach (string root in steamRoots.ToArray())
        {
            string vdf = Path.Combine(root, "config", "libraryfolders.vdf");
            if (!File.Exists(vdf)) continue;
            string vdfContent = File.ReadAllText(vdf, Encoding.UTF8);
            foreach (Match m in Regex.Matches(vdfContent, "\"path\"\\s+\"([^\"]+)\"", RegexOptions.IgnoreCase))
            {
                string lib = m.Groups[1].Value.Replace("\\\\", "\\");
                if (Directory.Exists(lib) && !steamRoots.Contains(lib, StringComparer.OrdinalIgnoreCase))
                    steamRoots.Add(lib);
            }
        }

        foreach (string root in steamRoots)
        {
            string cfgDir = Path.Combine(root, "steamapps", "common", "Counter-Strike Global Offensive", "game", "csgo", "cfg");
            if (Directory.Exists(cfgDir))
                return cfgDir;
        }

        return null;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Stop();
        _clientSlots.Dispose();
    }
}
