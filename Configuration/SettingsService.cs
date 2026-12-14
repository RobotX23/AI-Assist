
using System;
using System.IO;
using System.Text.Json;

namespace WpfApp1
{
    /// <summary>
    /// Загружает и сохраняет конфигурацию приложения в пользовательской директории.
    /// Неверные или повреждённые настройки вызывают исключение, а не молчаливую замену пользовательских значений.
    /// </summary>
    public static class SettingsService
    {
        public static string SettingsPath =>
            Path.Combine(
                AppPaths.DataPath,
                "settings.json");

        private static readonly JsonSerializerOptions
            options = new()
            {
                WriteIndented = true
            };

        public static AppSettings Current
        {
            get;
            private set;
        } = new();

        /// <summary>
        /// Читает JSON и проверяет настройки; при первом запуске создаёт файл со значениями по умолчанию.
        /// </summary>
        public static void Load()
        {
            Directory.CreateDirectory(
                AppPaths.DataPath);

            if (!File.Exists(SettingsPath))
            {
                Save(new AppSettings());
                return;
            }

            var json = File.ReadAllText(
                SettingsPath);

            var settings =
                JsonSerializer.Deserialize<AppSettings>(
                    json);

            if (settings == null)
            {
                throw new InvalidDataException(
                    "Не удалось прочитать настройки.");
            }

            Validate(settings);

            Current = settings;
        }

        /// <summary>
        /// Проверяет конфигурацию, записывает временный файл и заменяет основной.
        /// Current обновляется после успешной записи, чтобы память не расходилась с сохранённым состоянием.
        /// </summary>
        public static void Save(AppSettings settings)
        {
            Validate(settings);

            Directory.CreateDirectory(
                AppPaths.DataPath);

            string json = JsonSerializer.Serialize(
                settings,
                options);

            string tempPath =
                SettingsPath + ".tmp";

            File.WriteAllText(
                tempPath,
                json);

            // Замена выполняется после записи временного файла: это сокращает вероятность
            // сохранения неполного JSON, хотя полноценного восстановления после сбоя питания здесь нет.
            File.Move(
                tempPath,
                SettingsPath,
                true);

            Current = settings;
        }

        /// <summary>
        /// Проверяет числовые диапазоны и взаимосвязи параметров до передачи серверу.
        /// Проверка имени GPU здесь синтаксическая: существование устройства выясняется при запуске llama.cpp.
        /// </summary>
        public static void Validate(AppSettings s)
        {
            if (s.GpuLayers < 0 ||
                s.GpuLayers > 99)
                throw new Exception(
                    "Недопустимое количество слоёв GPU.");

            if (s.ContextSize < 2048 ||
                s.ContextSize > 8192)
                throw new Exception(
                    "Недопустимый размер контекста.");

            if (s.MaxTokens < 128 ||
                s.MaxTokens >= s.ContextSize)
                throw new Exception(
                    "Недопустимое количество токенов.");

            if (s.Temperature < 0 ||
                s.Temperature > 1)
                throw new Exception(
                    "Недопустимая температура.");

            if (s.SimilarityThreshold < 0 ||
                s.SimilarityThreshold > 1)
                throw new Exception(
                    "Недопустимый порог сходства.");

            if (s.TopK < 1 || s.TopK > 5)
                throw new Exception(
                    "Недопустимое количество фрагментов.");

            if (s.TimeoutMinutes < 1 ||
                s.TimeoutMinutes > 30)
                throw new Exception(
                    "Недопустимое время ожидания.");

            if (s.BatchSize < 1 ||
                s.BatchSize > 2048 ||
                s.MicroBatchSize < 1 ||
                s.MicroBatchSize > s.BatchSize)
                throw new Exception(
                    "Недопустимый размер пакета.");

            if (s.UseGpu &&
                string.IsNullOrWhiteSpace(s.GpuDevice))
                throw new Exception(
                    "Не указано устройство GPU.");
        }
    }
}
