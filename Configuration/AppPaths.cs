
using System;
using System.IO;

namespace WpfApp1
{
    /// <summary>
    /// Определяет постоянные пути пользовательских данных в LocalApplicationData.
    /// Каталог с EXE служит источником начального комплекта Knowledge, но не местом записи базы и настроек.
    /// </summary>
    public static class AppPaths
    {
        /// <summary>
        /// Корень пользовательских данных текущей учётной записи Windows.
        /// </summary>
        public static string DataPath =>
            Path.Combine(
                Environment.GetFolderPath(
                    Environment.SpecialFolder
                        .LocalApplicationData),
                "ProductAssistant");

        /// <summary>
        /// Журналы локальных серверов; могут содержать диагностический вывод модели.
        /// </summary>
        public static string LogsPath =>
    Path.Combine(DataPath, "Logs");

        /// <summary>
        /// Рабочая документация пользователя, которую приложение индексирует.
        /// </summary>
        public static string KnowledgePath =>
            Path.Combine(
                DataPath,
                "Knowledge");

        /// <summary>
        /// Извлечённые и отрендеренные изображения, доступные WebView2 через knowledge.local.
        /// </summary>
        public static string ImagesPath =>
            Path.Combine(
                KnowledgePath,
                "Images");

        /// <summary>
        /// SQLite-индекс фрагментов и эмбеддингов; исходные документы лежат отдельно.
        /// </summary>
        public static string DatabasePath =>
            Path.Combine(
                DataPath,
                "knowledge.db");

        /// <summary>
        /// Профиль WebView2, чтобы компоненту не требовалась запись рядом с EXE.
        /// </summary>
        public static string WebViewPath =>
            Path.Combine(
                DataPath,
                "WebView2");

        /// <summary>
        /// Создаёт рабочие каталоги и один раз копирует начальную документацию из комплекта приложения.
        /// Маркер knowledge.initialized предотвращает повторное добавление удалённых пользователем примеров при каждом запуске.
        /// </summary>
        public static void Initialize()
        {
            Directory.CreateDirectory(DataPath);
            Directory.CreateDirectory(KnowledgePath);
            Directory.CreateDirectory(ImagesPath);
            Directory.CreateDirectory(WebViewPath);
            Directory.CreateDirectory(LogsPath);

            string marker = Path.Combine(
                DataPath,
                "knowledge.initialized");

            if (File.Exists(marker))
                return;

            string source = Path.Combine(
                AppContext.BaseDirectory,
                "Knowledge");

            if (Directory.Exists(source))
            {
                CopyDirectory(
                    source,
                    KnowledgePath);
            }

            File.WriteAllText(
                marker,
                "Initialized");
        }

        /// <summary>
        /// Рекурсивно переносит начальные файлы, не перезаписывая уже существующие пользовательские документы.
        /// </summary>
        private static void CopyDirectory(
            string source,
            string destination)
        {
            Directory.CreateDirectory(destination);

            foreach (string file in
                Directory.GetFiles(source))
            {
                string target = Path.Combine(
                    destination,
                    Path.GetFileName(file));

                if (!File.Exists(target))
                    File.Copy(file, target);
            }

            foreach (string folder in
                Directory.GetDirectories(source))
            {
                string target = Path.Combine(
                    destination,
                    Path.GetFileName(folder));

                CopyDirectory(folder, target);
            }
        }
    }
}
