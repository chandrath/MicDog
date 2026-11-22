using System;
using System.IO;
using System.IO.Pipes;
using System.Threading;
using System.Threading.Tasks;
using MicDog.Config;

namespace MicDog.Core.IPC
{
    public class SingleInstanceManager : IDisposable
    {
        private readonly string _mutexName;
        private readonly string _pipeName;
        private Mutex? _mutex;
        private CancellationTokenSource? _cts;
        private bool _hasHandle;

        public event Action<string>? CommandReceived;

        public SingleInstanceManager()
        {
            _mutexName = $"Global\\{AppConfig.AppName}_{AppConfig.AppId}";
            _pipeName = $"{AppConfig.AppName}_IPC_{AppConfig.AppId}";
        }

        public bool TryAcquireMutex()
        {
            try
            {
                _mutex = new Mutex(true, _mutexName, out _hasHandle);
                return _hasHandle;
            }
            catch
            {
                return false;
            }
        }

        public void StartIpcServer()
        {
            _cts = new CancellationTokenSource();
            Task.Run(async () =>
            {
                while (!_cts.Token.IsCancellationRequested)
                {
                    try
                    {
                        using var server = new NamedPipeServerStream(_pipeName, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
                        await server.WaitForConnectionAsync(_cts.Token);

                        using var reader = new StreamReader(server);
                        string? cmd = await reader.ReadLineAsync(_cts.Token);
                        if (!string.IsNullOrWhiteSpace(cmd))
                        {
                            CommandReceived?.Invoke(cmd);
                        }
                    }
                    catch (OperationCanceledException)
                    {
                        break;
                    }
                    catch
                    {
                        await Task.Delay(200);
                    }
                }
            }, _cts.Token);
        }

        public bool SendCommandToRunningInstance(string command, int timeoutMs = 2000)
        {
            try
            {
                using var client = new NamedPipeClientStream(".", _pipeName, PipeDirection.Out);
                client.Connect(timeoutMs);

                using var writer = new StreamWriter(client) { AutoFlush = true };
                writer.WriteLine(command);
                return true;
            }
            catch
            {
                return false;
            }
        }

        public void Dispose()
        {
            _cts?.Cancel();
            _cts?.Dispose();
            if (_hasHandle && _mutex != null)
            {
                _mutex.ReleaseMutex();
                _mutex.Dispose();
            }
        }
    }
}
