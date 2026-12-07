using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO.Pipes;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using MicDog.Core.Audio;
using MicDog.Core.IPC;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;

namespace MicDog.StreamDeck;

public static class Program
{
    private const string CommandPipeName = "MicDog_IPC_Pipe_B924A108";
    private const string StatePipeName = "MicDog_State_Pipe_B924A108";
    private const string AppGuid = "34294E25-68E8-4B6A-948D-A29C91A1FC16";

    private static readonly ConcurrentDictionary<string, KeyState> _keys = new();
    private static readonly SemaphoreSlim _wsLock = new(1, 1);
    private static readonly Dictionary<string, string> _imageBase64 = new(StringComparer.OrdinalIgnoreCase);

    private static ClientWebSocket? _ws;
    private static MicDogStateSnapshot _lastState = new() { MicCount = 1 };
    private static volatile bool _isAppConnected;
    private static bool _blinkPhase;
    private static string? _cachedExePath;
    private static readonly GlobalAudioMuter _fallbackMuter = new();
    private static MMDeviceEnumerator? _fallbackEnumerator;

    public static async Task Main(string[] args)
    {
        Log($"Started with args: {string.Join(" ", args)}");
        PreloadImageAssets();

        int port = 0;
        string? pluginUuid = null;
        string? registerEvent = null;

        for (int i = 0; i < args.Length; i++)
        {
            string flag = args[i].ToLowerInvariant();
            if (flag == "-port" && i + 1 < args.Length) int.TryParse(args[++i], out port);
            else if (flag == "-pluginuuid" && i + 1 < args.Length) pluginUuid = args[++i];
            else if (flag == "-registerevent" && i + 1 < args.Length) registerEvent = args[++i];
        }

        Log($"Parsed: port={port}, pluginUuid={pluginUuid}, registerEvent={registerEvent}");

        if (port == 0 || string.IsNullOrEmpty(pluginUuid) || string.IsNullOrEmpty(registerEvent))
        {
            Log("Missing required arguments. Exiting.");
            return;
        }

        using var cts = new CancellationTokenSource();

        // 1. Background State Pipe Monitor
        _ = Task.Run(() => MonitorAppStateAsync(cts.Token));

        // 2. Standalone CoreAudio Fallback Monitor (active only when MicDog.exe is closed)
        _ = Task.Run(() => RunFallbackMonitorAsync(cts.Token));

        // 3. Background Blinking Loop
        _ = Task.Run(() => RunBlinkingLoopAsync(cts.Token));

        // 3. Connect to Elgato Stream Deck WebSocket
        try
        {
            var uri = new Uri($"ws://127.0.0.1:{port}");
            Log($"Connecting to WebSocket {uri}...");
            bool connected = false;

            for (int attempt = 1; attempt <= 10; attempt++)
            {
                try
                {
                    _ws = new ClientWebSocket();
                    _ws.Options.Proxy = null;
                    await _ws.ConnectAsync(uri, cts.Token);
                    connected = true;
                    Log("WebSocket connected.");
                    break;
                }
                catch (Exception connEx)
                {
                    Log($"WebSocket attempt {attempt}/10 failed: {connEx}. Retrying...");
                    await Task.Delay(500, cts.Token);
                }
            }

            if (!connected || _ws == null)
            {
                Log("Failed to connect to Stream Deck WebSocket after 10 attempts. Exiting.");
                return;
            }

            var regPayload = JsonSerializer.Serialize(new { @event = registerEvent, uuid = pluginUuid });
            Log($"Sending register payload: {regPayload}");
            await SendWebSocketMessageAsync(regPayload, cts.Token);

            Log("Processing WebSocket events...");
            await ProcessWebSocketEventsAsync(_ws, cts.Token);
            Log("WebSocket event loop ended.");
        }
        catch (Exception ex)
        {
            Log($"Exception in Main: {ex}");
        }
    }

    private static void Log(string msg)
    {
        try
        {
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Elgato", "StreamDeck", "logs");
            Directory.CreateDirectory(dir);
            File.AppendAllText(Path.Combine(dir, "MicDog.StreamDeck.log"), $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] {msg}\n");
        }
        catch { }
    }

    private static async Task ProcessWebSocketEventsAsync(ClientWebSocket ws, CancellationToken ct)
    {
        var buffer = new byte[8192];
        while (!ct.IsCancellationRequested && ws.State == WebSocketState.Open)
        {
            using var ms = new MemoryStream();
            WebSocketReceiveResult result;
            do
            {
                result = await ws.ReceiveAsync(new ArraySegment<byte>(buffer), ct);
                if (result.MessageType == WebSocketMessageType.Close)
                {
                    Log("WebSocket received Close frame.");
                    await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "Closing", ct);
                    return;
                }
                ms.Write(buffer, 0, result.Count);
            } while (!result.EndOfMessage);

            string json = Encoding.UTF8.GetString(ms.ToArray());
            if (string.IsNullOrWhiteSpace(json)) continue;

            try
            {
                var node = JsonNode.Parse(json);
                if (node == null) continue;

                string? evt = node["event"]?.GetValue<string>();
                string? context = node["context"]?.GetValue<string>();

                switch (evt)
                {
                    case "willAppear":
                        if (!string.IsNullOrEmpty(context))
                        {
                            _keys[context] = new KeyState();
                            UpdateKeyDisplay(context);
                        }
                        break;

                    case "willDisappear":
                        if (!string.IsNullOrEmpty(context))
                        {
                            _keys.TryRemove(context, out _);
                        }
                        break;

                    case "keyDown":
                        await HandleKeyDownAsync(context, ct);
                        break;
                }
            }
            catch (Exception ex)
            {
                Log($"Error processing message: {ex.Message}");
            }
        }
    }

    private static Task HandleKeyDownAsync(string? context, CancellationToken ct)
    {
        Log($"KeyDown received. Context={context}, MicCount={_lastState.MicCount}, IsInUse={_lastState.IsInUse}, IsMuted={_lastState.IsMuted}, Connected={_isAppConnected}");

        // Refresh live count if in standalone mode before deciding
        if (!_isAppConnected)
        {
            PollCoreAudioState();
        }

        // If no microphones are available / enabled
        if (_lastState.MicCount == 0)
        {
            Log("No microphone available. Showing alert.");
            if (!string.IsNullOrEmpty(context))
            {
                ShowAlert(context);
                SetTitle(context, "NO MIC");
            }
            return Task.CompletedTask;
        }

        // Active mic exists -> toggle mute (via MicDog IPC if running, or direct CoreAudio fallback)
        bool toggled = false;
        if (_isAppConnected && SendMuteToggleCommand())
        {
            _lastState.IsMuted = !_lastState.IsMuted;
            toggled = true;
        }
        else
        {
            Log("Using standalone CoreAudio fallback to toggle mute.");
            _lastState.IsMuted = _fallbackMuter.ToggleMute();
            toggled = true;
        }

        if (toggled)
        {
            UpdateAllKeysDisplay();
        }

        return Task.CompletedTask;
    }

    private static bool SendMuteToggleCommand()
    {
        try
        {
            using var client = new NamedPipeClientStream(".", CommandPipeName, PipeDirection.Out);
            client.Connect(350);
            byte[] bytes = Encoding.UTF8.GetBytes("toggle_mute");
            client.Write(bytes, 0, bytes.Length);
            client.Flush();
            return true;
        }
        catch (Exception ex)
        {
            Log($"Named pipe send failed: {ex.Message}");
            return false;
        }
    }

    private static void LaunchApp(string[] args)
    {
        string? exePath = FindAppExecutable();
        if (string.IsNullOrEmpty(exePath) || !File.Exists(exePath)) return;

        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = exePath,
                Arguments = string.Join(" ", args),
                UseShellExecute = true,
                WindowStyle = ProcessWindowStyle.Normal
            });
        }
        catch { }
    }

    private static string? FindAppExecutable()
    {
        if (!string.IsNullOrEmpty(_cachedExePath) && File.Exists(_cachedExePath)) return _cachedExePath;

        try
        {
            var running = Process.GetProcessesByName("MicDog").FirstOrDefault();
            if (running != null && running.MainModule?.FileName is { } rPath && File.Exists(rPath))
            {
                _cachedExePath = rPath;
                return rPath;
            }
        }
        catch { }

        string[] registryKeys =
        {
            $@"Software\Microsoft\Windows\CurrentVersion\Uninstall\{{{AppGuid}}}_is1",
            $@"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\{{{AppGuid}}}_is1"
        };

        foreach (var subKey in registryKeys)
        {
            try
            {
                using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(subKey) ??
                                Microsoft.Win32.Registry.LocalMachine.OpenSubKey(subKey);
                if (key?.GetValue("InstallLocation") is string loc && !string.IsNullOrWhiteSpace(loc))
                {
                    string cand = Path.Combine(loc, "MicDog.exe");
                    if (File.Exists(cand)) { _cachedExePath = cand; return cand; }
                }
            }
            catch { }
        }

        string baseDir = AppDomain.CurrentDomain.BaseDirectory;
        string localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string[] candidates =
        {
            Path.Combine(baseDir, "MicDog.exe"),
            Path.Combine(baseDir, "..", "MicDog.exe"),
            Path.Combine(localApp, "Programs", "Appsphinx", "MicDog", "MicDog.exe")
        };

        foreach (var c in candidates)
        {
            try
            {
                string full = Path.GetFullPath(c);
                if (File.Exists(full)) { _cachedExePath = full; return full; }
            }
            catch { }
        }

        return null;
    }

    private static async Task MonitorAppStateAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                using var pipeClient = new NamedPipeClientStream(".", StatePipeName, PipeDirection.In);
                await pipeClient.ConnectAsync(2000, ct);
                _isAppConnected = true;
                Log("Connected to MicDog state pipe.");

                using var reader = new StreamReader(pipeClient, Encoding.UTF8);
                while (!ct.IsCancellationRequested)
                {
                    string? line = await reader.ReadLineAsync();
                    if (line == null) break;
                    if (string.IsNullOrWhiteSpace(line)) continue;

                    var snapshot = JsonSerializer.Deserialize<MicDogStateSnapshot>(line);
                    if (snapshot != null)
                    {
                        _lastState = snapshot;
                        UpdateAllKeysDisplay();
                    }
                }
            }
            catch
            {
                _isAppConnected = false;
                UpdateAllKeysDisplay();
                try { await Task.Delay(1000, ct); } catch { break; }
            }
        }
    }

    private static async Task RunFallbackMonitorAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                if (!_isAppConnected)
                {
                    PollCoreAudioState();
                }
                else if (_fallbackEnumerator != null)
                {
                    _fallbackEnumerator.Dispose();
                    _fallbackEnumerator = null;
                }
                await Task.Delay(800, ct);
            }
            catch (OperationCanceledException) { break; }
            catch { }
        }
    }

    private static void PollCoreAudioState()
    {
        try
        {
            _fallbackEnumerator ??= new MMDeviceEnumerator();
            var devices = _fallbackEnumerator.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active);
            int micCount = devices.Count;
            bool isMuted = micCount > 0 && _fallbackMuter.IsMuted();
            bool isInUse = false;

            if (micCount > 0)
            {
                foreach (var device in devices)
                {
                    using (device)
                    try
                    {
                        var sessionMgr = device.AudioSessionManager;
                        if (sessionMgr == null) continue;
                        sessionMgr.RefreshSessions();
                        var sessions = sessionMgr.Sessions;
                        for (int i = 0; i < sessions.Count; i++)
                        {
                            using var s = sessions[i];
                            if (!isInUse && s.State == AudioSessionState.AudioSessionStateActive && s.GetProcessID > 0)
                            {
                                if (IsSoundSettingsHost((int)s.GetProcessID)) continue;
                                isInUse = true;
                            }
                        }
                    }
                    catch { }
                }
            }

            if (_lastState.MicCount != micCount || _lastState.IsMuted != isMuted || _lastState.IsInUse != isInUse)
            {
                _lastState = new MicDogStateSnapshot
                {
                    MicCount = micCount,
                    IsMuted = isMuted,
                    IsInUse = isInUse
                };
                UpdateAllKeysDisplay();
            }
        }
        catch { }
    }

    private static bool IsSoundSettingsHost(int pid)
    {
        try
        {
            using var proc = Process.GetProcessById(pid);
            if (!proc.ProcessName.Equals("rundll32", StringComparison.OrdinalIgnoreCase)) return false;
            foreach (ProcessModule mod in proc.Modules)
            {
                if (mod.ModuleName.Equals("mmsys.cpl", StringComparison.OrdinalIgnoreCase)) return true;
            }
        }
        catch { }
        return false;
    }

    private static async Task RunBlinkingLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                if (_lastState.MicCount > 0 && _lastState.IsInUse && !_lastState.IsMuted)
                {
                    bool phase = (Environment.TickCount64 / 650) % 2 == 0;
                    if (_blinkPhase != phase)
                    {
                        _blinkPhase = phase;
                        UpdateAllKeysDisplay();
                    }
                }
                await Task.Delay(120, ct);
            }
            catch { }
        }
    }

    private static void UpdateAllKeysDisplay()
    {
        foreach (var context in _keys.Keys)
        {
            UpdateKeyDisplay(context);
        }
    }

    private static void UpdateKeyDisplay(string context)
    {
        if (!_keys.TryGetValue(context, out var keyState)) return;

        string imgKey;
        string title;

        if (_lastState.MicCount == 0)
        {
            imgKey = "status_nomic";
            title = "NO MIC";
        }
        else if (_lastState.IsInUse && !_lastState.IsMuted)
        {
            imgKey = _blinkPhase ? "status_recording" : "status_recording_dim";
            title = "MIC ON";
        }
        else if (string.Equals(_lastState.ProtectionMode, "GlobalMute", StringComparison.OrdinalIgnoreCase) ||
                 (!string.Equals(_lastState.ProtectionMode, "DogMode", StringComparison.OrdinalIgnoreCase) && _lastState.IsMuted))
        {
            imgKey = "status_muted";
            title = "MUTED";
        }
        else if (string.Equals(_lastState.ProtectionMode, "DogMode", StringComparison.OrdinalIgnoreCase))
        {
            imgKey = _imageBase64.ContainsKey("status_dogmode") ? "status_dogmode" : "status_ready";
            title = "DOG MODE";
        }
        else
        {
            imgKey = "status_ready";
            title = "READY✅";
        }

        if (keyState.LastAppliedImageKey != imgKey && _imageBase64.TryGetValue(imgKey, out var b64))
        {
            keyState.LastAppliedImageKey = imgKey;
            SetImage(context, b64);
        }

        if (keyState.LastAppliedTitle != title)
        {
            keyState.LastAppliedTitle = title;
            SetTitle(context, title);
        }
    }

    private static void PreloadImageAssets()
    {
        string baseDir = AppDomain.CurrentDomain.BaseDirectory;
        string appDataPlugin = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Elgato", "StreamDeck", "Plugins", "com.appsphinx.micdog.sdPlugin");
        string localApp = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Appsphinx", "MicDog");

        string[] candidateDirs =
        {
            baseDir,
            Path.Combine(baseDir, "images"),
            Path.Combine(baseDir, "com.appsphinx.micdog.sdPlugin", "images"),
            Path.Combine(baseDir, "com.appsphinx.micdog.sdPlugin"),
            Path.Combine(baseDir, "Assets", "Icons", "Status"),
            Path.Combine(baseDir, "..", "images"),
            Path.Combine(baseDir, "..", "Assets", "Icons", "Status"),
            Path.Combine(baseDir, "..", "..", "Assets", "Icons", "Status"),
            Path.Combine(appDataPlugin, "images"),
            appDataPlugin,
            Path.Combine(localApp, "Assets", "Icons", "Status")
        };

        string[] names = { "status_ready", "status_recording", "status_recording_dim", "status_muted", "status_nomic", "status_dogmode" };

        foreach (var dir in candidateDirs)
        {
            if (!Directory.Exists(dir)) continue;
            foreach (var name in names)
            {
                if (!_imageBase64.ContainsKey(name))
                {
                    string p = Path.Combine(dir, $"{name}.png");
                    if (File.Exists(p))
                    {
                        try
                        {
                            _imageBase64[name] = Convert.ToBase64String(File.ReadAllBytes(p));
                            Log($"Preloaded '{name}' from {p}");
                        }
                        catch { }
                    }
                }
            }
        }
        Log($"Preloaded {_imageBase64.Count}/{names.Length} image assets.");
    }

    private static void ShowAlert(string context) => SendEvent(new { @event = "showAlert", context });
    private static void ShowOk(string context) => SendEvent(new { @event = "showOk", context });
    private static void SetTitle(string context, string title) => SendEvent(new { @event = "setTitle", context, payload = new { title, target = 0 } });
    private static void SetImage(string context, string base64) => SendEvent(new { @event = "setImage", context, payload = new { image = $"data:image/png;base64,{base64}", target = 0 } });

    private static void SendEvent(object payload)
    {
        if (_ws?.State == WebSocketState.Open)
        {
            _ = SendWebSocketMessageAsync(JsonSerializer.Serialize(payload), CancellationToken.None);
        }
    }

    private static async Task SendWebSocketMessageAsync(string json, CancellationToken ct)
    {
        if (_ws?.State != WebSocketState.Open) return;
        await _wsLock.WaitAsync(ct);
        try
        {
            if (_ws.State == WebSocketState.Open)
            {
                await _ws.SendAsync(new ArraySegment<byte>(Encoding.UTF8.GetBytes(json)), WebSocketMessageType.Text, true, ct);
            }
        }
        catch { }
        finally
        {
            _wsLock.Release();
        }
    }
}

public sealed class KeyState
{
    public string LastAppliedImageKey { get; set; } = string.Empty;
    public string LastAppliedTitle { get; set; } = string.Empty;
}
