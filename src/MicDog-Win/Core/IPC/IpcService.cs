using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace MicDog.Core.IPC
{
    public static class IpcService
    {
        public const string PipeName = "MicDog_IPC_Pipe_B924A108";
        public const string StatePipeName = "MicDog_State_Pipe_B924A108";

        private static readonly List<NamedPipeServerStream> _stateClients = new();
        private static readonly object _stateLock = new();
        private static MicDogStateSnapshot _lastSnapshot = new();

        public static bool TrySendCommand(string command)
        {
            try
            {
                using var client = new NamedPipeClientStream(".", PipeName, PipeDirection.Out);
                client.Connect(350);
                byte[] bytes = Encoding.UTF8.GetBytes(command);
                client.Write(bytes, 0, bytes.Length);
                client.Flush();
                return true;
            }
            catch
            {
                return false;
            }
        }

        public static void StartServer(Action<string> onCommandReceived, CancellationToken ct = default)
        {
            Task.Run(async () =>
            {
                while (!ct.IsCancellationRequested)
                {
                    try
                    {
                        using var server = new NamedPipeServerStream(
                            PipeName,
                            PipeDirection.In,
                            NamedPipeServerStream.MaxAllowedServerInstances,
                            PipeTransmissionMode.Byte,
                            PipeOptions.Asynchronous);

                        await server.WaitForConnectionAsync(ct);

                        using var ms = new MemoryStream();
                        byte[] buffer = new byte[1024];
                        int bytesRead;

                        while ((bytesRead = await server.ReadAsync(buffer, 0, buffer.Length, ct)) > 0)
                        {
                            ms.Write(buffer, 0, bytesRead);
                            if (bytesRead < buffer.Length) break;
                        }

                        string cmd = Encoding.UTF8.GetString(ms.ToArray()).Trim();
                        if (!string.IsNullOrWhiteSpace(cmd))
                        {
                            onCommandReceived(cmd);
                        }
                    }
                    catch (OperationCanceledException)
                    {
                        break;
                    }
                    catch
                    {
                        try { await Task.Delay(500, ct); } catch { break; }
                    }
                }
            }, ct);
        }

        public static void BroadcastState(MicDogStateSnapshot snapshot)
        {
            _lastSnapshot = snapshot;
            string json = JsonSerializer.Serialize(snapshot) + "\n";
            byte[] bytes = Encoding.UTF8.GetBytes(json);

            lock (_stateLock)
            {
                for (int i = _stateClients.Count - 1; i >= 0; i--)
                {
                    var client = _stateClients[i];
                    if (!client.IsConnected)
                    {
                        try { client.Dispose(); } catch { }
                        _stateClients.RemoveAt(i);
                        continue;
                    }

                    try
                    {
                        client.Write(bytes, 0, bytes.Length);
                        client.Flush();
                    }
                    catch
                    {
                        try { client.Dispose(); } catch { }
                        _stateClients.RemoveAt(i);
                    }
                }
            }
        }

        public static void StartStateServer(CancellationToken ct = default)
        {
            Task.Run(async () =>
            {
                while (!ct.IsCancellationRequested)
                {
                    NamedPipeServerStream? server = null;
                    try
                    {
                        server = new NamedPipeServerStream(
                            StatePipeName,
                            PipeDirection.Out,
                            NamedPipeServerStream.MaxAllowedServerInstances,
                            PipeTransmissionMode.Byte,
                            PipeOptions.Asynchronous);

                        await server.WaitForConnectionAsync(ct);

                        string json = JsonSerializer.Serialize(_lastSnapshot) + "\n";
                        byte[] bytes = Encoding.UTF8.GetBytes(json);
                        await server.WriteAsync(bytes, 0, bytes.Length, ct);
                        await server.FlushAsync(ct);

                        lock (_stateLock)
                        {
                            _stateClients.Add(server);
                        }
                    }
                    catch (OperationCanceledException)
                    {
                        server?.Dispose();
                        break;
                    }
                    catch
                    {
                        server?.Dispose();
                        try { await Task.Delay(500, ct); } catch { break; }
                    }
                }
            }, ct);
        }
    }
}
