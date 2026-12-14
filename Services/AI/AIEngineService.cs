
using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace WpfApp1
{
    /// <summary>
    /// Управляет двумя локальными процессами llama.cpp: генерацией Qwen и эмбеддингами BGE-M3.
    /// Пути движка и моделей вычисляются от каталога приложения; пользовательские журналы хранятся отдельно.
    /// </summary>
    public sealed class AIEngineService : IDisposable
    {
        public const string ChatUrl =
            "http://127.0.0.1:18080/v1/";

        public const string EmbeddingUrl =
            "http://127.0.0.1:18081/v1/";

        private readonly HttpClient http = new()
        {
            Timeout = TimeSpan.FromSeconds(3)
        };

        private Process? chatProcess;
        private Process? embeddingProcess;


        private readonly string enginePath =
            Path.Combine(
                AppContext.BaseDirectory,
                "Engine");

        private readonly string modelsPath =
            Path.Combine(
                AppContext.BaseDirectory,
                "Models");


        /// <summary>
        /// Проверяет занятость порта перед запуском. При конфликте сообщает об ошибке,
        /// не пытаясь завершить чужой процесс или использовать его API.
        /// </summary>
        private static void CheckPort(int port)
        {
            var listeners =
                IPGlobalProperties
                    .GetIPGlobalProperties()
                    .GetActiveTcpListeners();

            foreach (var endpoint in listeners)
            {
                if (endpoint.Port == port)
                {
                    throw new Exception(
                        $"Порт {port} уже занят.");
                }
            }
        }

        /// <summary>
        /// Проверяет комплект поставки, запускает один сервер без окна и перенаправляет его вывод в журнал.
        /// Аргументы передаются по отдельности через ArgumentList, чтобы пути с пробелами и кириллицей не разбирались оболочкой.
        /// </summary>
        private Process StartServer(
            string modelName,
            string logName,
            params string[] arguments)
        {
            string exePath = Path.Combine(
                enginePath,
                "llama-server.exe");

            string modelPath = Path.Combine(
                modelsPath,
                modelName);

            if (!File.Exists(exePath))
            {
                throw new FileNotFoundException(
                    $"Движок llama.cpp не найден.\n\n" +
                    $"Ожидаемый путь:\n{exePath}",
                    exePath);
            }


            if (!File.Exists(modelPath))
            {
                throw new FileNotFoundException(
                    $"Файл модели не найден.\n\n" +
                    $"Модель: {modelName}\n\n" +
                    $"Ожидаемый путь:\n{modelPath}",
                    modelPath);
            }



            string logFolder = Path.Combine(
                AppPaths.DataPath,
                "Logs");

            Directory.CreateDirectory(logFolder);

            string logPath = Path.Combine(
                logFolder,
                logName);

            // Новый запуск заменяет предыдущий журнал. Ротация и ограничение подробности
            // пока отсутствуют; при диагностике важно сохранить нужный журнал до перезапуска.
            File.WriteAllText(logPath, "");


            var info = new ProcessStartInfo
            {
                FileName = exePath,

                WorkingDirectory = enginePath,

                UseShellExecute = false,

                CreateNoWindow = true,

                RedirectStandardOutput = true,

                RedirectStandardError = true
            };

            info.ArgumentList.Add("-m");
            info.ArgumentList.Add(modelPath);

            foreach (string argument in arguments)
            {
                info.ArgumentList.Add(argument);
            }

            var process = new Process
            {
                StartInfo = info
            };

            // stdout и stderr приходят разными обработчиками. Общий замок защищает
            // AppendAllText от одновременной записи в один и тот же файл.
            object logLock = new();

            void WriteLog(string? text)
            {
                if (text == null)
                    return;

                try
                {
                    lock (logLock)
                    {
                        File.AppendAllText(
                            logPath,
                            text + Environment.NewLine);
                    }
                }
                catch
                {
                    // Ошибка записи журнала не должна
                    // останавливать движок.
                }
            }

            process.OutputDataReceived +=
                (s, e) => WriteLog(e.Data);

            process.ErrorDataReceived +=
                (s, e) => WriteLog(e.Data);

            try
            {
                process.Start();

                process.BeginOutputReadLine();
                process.BeginErrorReadLine();

                return process;
            }
            catch
            {
                StopProcess(process);
                throw;
            }
        }

        /// <summary>
        /// Ожидает HTTP 200 от /health, одновременно проверяя, что запущенный процесс не завершился.
        /// Отмена пользователя прерывает ожидание; короткий таймаут отдельной проверки допускает повторную попытку.
        /// </summary>
        private async Task WaitReadyAsync(
            Process process,
            int port,
            CancellationToken token)
        {
            if (process == null)
            {
                throw new InvalidOperationException(
                    $"Процесс llama-server для порта {port} " +
                    "не был создан.");
            }

            var timer = Stopwatch.StartNew();

            while (timer.Elapsed <
                TimeSpan.FromMinutes(3))
            {
                token.ThrowIfCancellationRequested();

                if (process.HasExited)
                {
                    throw new Exception(
                        $"Движок на порту {port} " +
                        "завершился с ошибкой. " +
                        "Проверьте папку Logs.");
                }

                try
                {
                    using var response =
                        await http.GetAsync(
                            $"http://127.0.0.1:{port}/health",
                            token);

                    if (response.StatusCode ==
                        HttpStatusCode.OK)
                    {
                        return;
                    }
                }
                catch (HttpRequestException)
                {
                    // Сервер ещё запускается.
                }
                catch (OperationCanceledException)
                    when (!token.IsCancellationRequested)
                {
                    // Истёк таймаут проверки.
                }

                await Task.Delay(1000, token);
            }

            throw new TimeoutException(
                $"Сервер {port} не успел загрузиться.");
        }


        /// <summary>
        /// Последовательно запускает Qwen с выбранными CPU/GPU-параметрами, затем BGE-M3 на CPU.
        /// При сбое любого шага останавливает уже запущенные собственные серверы.
        /// </summary>
        public async Task StartAsync(
            IProgress<string>? progress = null,
            CancellationToken token = default)
        {
            var settings = SettingsService.Current;

            try
            {
                CheckPort(18080);
                CheckPort(18081);

                token.ThrowIfCancellationRequested();

                progress?.Report("Запуск Qwen...");

                chatProcess = StartServer(
                    "qwen.gguf",
                    "qwen.log",
                    "--host", "127.0.0.1",
                    "--port", "18080",

                    "--device",
                    settings.UseGpu
                        ? settings.GpuDevice
                        : "none",

                    "-c",
                    settings.ContextSize.ToString(),

                    "-ngl",
                    settings.UseGpu
                        ? settings.GpuLayers.ToString()
                        : "0",

                    "-b",
                    settings.BatchSize.ToString(),

                    "-ub",
                    settings.MicroBatchSize.ToString(),

                    "-np", "1",
                    "-lv", "5",
                    "--alias", "qwen");

                await WaitReadyAsync(
                    chatProcess,
                    18080,
                    token);

                token.ThrowIfCancellationRequested();

                progress?.Report("Запуск BGE-M3...");

                // BGE-M3 намеренно запускается на CPU: видеопамять оставлена Qwen.
                // Выбор GPU в настройках поэтому относится только к серверу генерации.
                embeddingProcess = StartServer(
                    "bge-m3.gguf",
                    "bge-m3.log",
                    "--host", "127.0.0.1",
                    "--port", "18081",
                    "--device", "none",
                    "-c", "2048",
                    "-b", "2048",
                    "-ub", "2048",
                    "-ngl", "0",
                    "-np", "1",
                    "--embedding",
                    "--pooling", "cls",
                    "--alias", "bge-m3");

                await WaitReadyAsync(
                    embeddingProcess,
                    18081,
                    token);

                progress?.Report(
                    "Нейросети готовы к работе.");
            }
            catch
            {
                Stop();
                throw;
            }
        }


        /// <summary>
        /// Освобождает дескриптор процесса и при необходимости завершает его дерево.
        /// Получает только сохранённый объект собственного процесса; поиск и остановка процессов по имени не выполняются.
        /// </summary>
        private static void StopProcess(
            Process? process)
        {
            if (process == null)
                return;

            try
            {
                if (!process.HasExited)
                {
                    process.Kill(
                        entireProcessTree: true);

                    process.WaitForExit(3000);
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine(ex.Message);
            }
            finally
            {
                process.Dispose();
            }
        }

        /// <summary>
        /// Останавливает оба сервера и обнуляет ссылки, чтобы последующее завершение не использовало освобождённые объекты.
        /// </summary>
        public void Stop()
        {
            StopProcess(embeddingProcess);
            embeddingProcess = null;

            StopProcess(chatProcess);
            chatProcess = null;
        }

        /// <summary>
        /// Завершает серверы и освобождает HTTP-клиент проверок готовности.
        /// </summary>
        public void Dispose()
        {
            Stop();
            http.Dispose();
        }
    }
}
