
using System;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.ComponentModel;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;

using Microsoft.Win32;

namespace WpfApp1
{
    /// <summary>
    /// Управляет рабочими документами пользователя и запускает обновление SQLite-индекса.
    /// Длительная индексация вынесена из потока интерфейса; точный прогресс и отмена пока отсутствуют.
    /// </summary>
    public partial class KnowledgeWindow : Window
    {
        private readonly KnowledgeDatabase database
            = new();

        private readonly KnowledgeService knowledge
            = new();

        private bool isBusy;

        /// <summary>
        /// Создаёт интерфейс управления документацией; список файлов заполняется после Loaded.
        /// </summary>
        public KnowledgeWindow()
        {
            InitializeComponent();
        }

        /// <summary>
        /// Данные строки списка документов: имя относительно Knowledge, полный путь и краткая информация о файле.
        /// </summary>
        public class DocumentItem
        {
            public string Name { get; set; } = "";

            public string FullPath { get; set; } = "";

            public string Info { get; set; } = "";
        }

        /// <summary>
        /// Убеждается, что рабочие папки созданы, и считывает актуальную статистику.
        /// </summary>
        private void Window_Loaded(
            object sender,
            RoutedEventArgs e)
        {
            try
            {
                AppPaths.Initialize();

                RefreshDocuments();
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message);
            }
        }

        /// <summary>
        /// Перечитывает поддерживаемые файлы с диска и отдельно показывает число документов и фрагментов в индексе.
        /// Временные файлы Word с префиксом ~$ не участвуют в списке.
        /// </summary>
        private void RefreshDocuments()
        {
            var documents = Directory
                .EnumerateFiles(
                    AppPaths.KnowledgePath,
                    "*",
                    SearchOption.AllDirectories)
                .Where(DocumentReader.IsSupported)
                .Where(path =>
                    !Path.GetFileName(path)
                        .StartsWith("~$"))
                .Select(path =>
                {
                    var info = new FileInfo(path);

                    return new DocumentItem
                    {
                        Name = Path.GetRelativePath(
                            AppPaths.KnowledgePath,
                            path),

                        FullPath = path,

                        Info =
                            $"{info.Extension.ToUpper()} | " +
                            $"{info.Length / 1024.0:F1} КБ"
                    };
                })
                .OrderBy(x => x.Name)
                .ToList();

            DocumentsList.ItemsSource = documents;

            FileCountText.Text =
                documents.Count.ToString();

            ChunkCountText.Text =
                database.GetChunkCount().ToString();

            long bytes = File.Exists(
                AppPaths.DatabasePath)
                ? new FileInfo(
                    AppPaths.DatabasePath).Length
                : 0;

            DatabaseSizeText.Text =
                $"{bytes / 1048576.0:F2} МБ";

            StatusText.Text =
                $"Документов: {documents.Count}. " +
                $"В индексе: {database.GetFileCount()}.";
        }

        /// <summary>
        /// Копирует выбранные файлы в рабочую Knowledge с подтверждением замены одноимённого документа.
        /// После копирования запускает инкрементальную индексацию; исходный файл вне базы остаётся на месте.
        /// </summary>
        private async void AddButton_Click(
            object sender,
            RoutedEventArgs e)
        {
            if (isBusy)
                return;

            var dialog = new OpenFileDialog
            {
                Title = "Добавить документацию",

                Multiselect = true,

                Filter =
                    "Документы|*.pdf;*.docx;*.txt;*.md;*.chm|" +
                    "Справка CHM|*.chm|" +
                    "PDF|*.pdf|" +
                    "Word|*.docx|" +
                    "Текст|*.txt|" +
                    "Markdown|*.md"
            };

            if (dialog.ShowDialog() != true)
                return;

            try
            {
                foreach (string file in dialog.FileNames)
                {
                    if (!DocumentReader.IsSupported(file))
                        continue;

                    string target = Path.Combine(
                        AppPaths.KnowledgePath,
                        Path.GetFileName(file));

                    if (string.Equals(
                        Path.GetFullPath(file),
                        Path.GetFullPath(target),
                        StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    if (File.Exists(target))
                    {
                        var result = MessageBox.Show(
                            $"Файл {Path.GetFileName(file)} " +
                            "уже существует.\n\nЗаменить его?",
                            "Замена документа",
                            MessageBoxButton.YesNo,
                            MessageBoxImage.Question);

                        if (result != MessageBoxResult.Yes)
                            continue;
                    }

                    File.Copy(file, target, true);
                }

                RefreshDocuments();

                await UpdateIndexAsync(false);
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message);

                RefreshDocuments();
            }
        }

        /// <summary>
        /// После подтверждения удаляет выбранные документы, их записи индекса и принадлежащие удалённым CHM картинки.
        /// Каскадное удаление Chunks выполняется базой; общая очистка PDF-изображений пока не предусмотрена.
        /// </summary>
        private void DeleteButton_Click(
            object sender,
            RoutedEventArgs e)
        {
            if (isBusy)
                return;

            var selected = DocumentsList
                .SelectedItems
                .Cast<DocumentItem>()
                .ToList();

            if (selected.Count == 0)
            {
                MessageBox.Show(
                    "Выберите документы для удаления.");

                return;
            }

            var result = MessageBox.Show(
                $"Удалить документов: {selected.Count}?",
                "Удаление документации",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);

            if (result != MessageBoxResult.Yes)
                return;

            try
            {
                foreach (var document in selected)
                {
                    File.Delete(document.FullPath);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message);
            }

            try
            {
                var existingFiles = Directory
                    .EnumerateFiles(
                        AppPaths.KnowledgePath,
                        "*",
                        SearchOption.AllDirectories)
                    .Where(DocumentReader.IsSupported)
                    .Where(path =>
                        !Path.GetFileName(path)
                            .StartsWith("~$"))
                    .Select(path =>
                        Path.GetRelativePath(
                            AppPaths.KnowledgePath,
                            path))
                    .ToHashSet(StringComparer.Ordinal);

                database.RemoveMissingFiles(
                    existingFiles);

                foreach (var document in selected.Where(document =>
                    Path.GetExtension(document.FullPath).Equals(".chm", StringComparison.OrdinalIgnoreCase) &&
                    !File.Exists(document.FullPath)))
                    ChmDocumentService.PruneImages(document.Name, Array.Empty<string>());

                RefreshDocuments();

                StatusText.Text =
                    "Список документов обновлён.";
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message);
            }
        }

        /// <summary>
        /// Обновляет только новые или изменённые документы, сохраняя индекс неизменённых файлов.
        /// </summary>
        private async void IndexButton_Click(
            object sender,
            RoutedEventArgs e)
        {
            await UpdateIndexAsync(false);
        }

        /// <summary>
        /// Запрашивает подтверждение полной очистки индекса, после которой все эмбеддинги вычисляются заново.
        /// </summary>
        private async void RebuildButton_Click(
            object sender,
            RoutedEventArgs e)
        {
            var result = MessageBox.Show(
                "Все документы будут проиндексированы " +
                "повторно.\n\nПродолжить?",
                "Пересоздание индекса",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);

            if (result == MessageBoxResult.Yes)
                await UpdateIndexAsync(true);
        }

        /// <summary>
        /// Блокирует операции окна на время фоновой индексации и обновляет статистику после завершения или ошибки.
        /// В режиме rebuild сначала очищает индекс; это более дорогая операция, чем обычное обновление.
        /// </summary>
        private async Task UpdateIndexAsync(
            bool rebuild)
        {
            if (isBusy)
                return;

            SetBusy(true);

            try
            {
                StatusText.Text =
                    "Индексация документации...";

                await Task.Run(async () =>
                {
                    if (rebuild)
                        database.ClearIndex();

                    await knowledge.InitializeAsync();
                });

                RefreshDocuments();

                StatusText.Text =
                    "Индексация успешно завершена.";
            }
            catch (Exception ex)
            {
                RefreshDocuments();

                StatusText.Text =
                    "Ошибка индексации: " + ex.Message;

                MessageBox.Show(
                    ex.Message,
                    "Ошибка индексации",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
            finally
            {
                SetBusy(false);
            }
        }

        /// <summary>
        /// Открывает рабочую папку Knowledge стандартным проводником Windows.
        /// </summary>
        private void FolderButton_Click(
            object sender,
            RoutedEventArgs e)
        {
            try
            {
                Process.Start(
                    new ProcessStartInfo
                    {
                        FileName =
                            AppPaths.KnowledgePath,

                        UseShellExecute = true
                    });
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message);
            }
        }

        /// <summary>
        /// Предотвращает изменение списка документов во время индексации и включает неопределённый индикатор выполнения.
        /// </summary>
        private void SetBusy(bool busy)
        {
            isBusy = busy;

            AddButton.IsEnabled = !busy;
            DeleteButton.IsEnabled = !busy;
            IndexButton.IsEnabled = !busy;
            RebuildButton.IsEnabled = !busy;
            FolderButton.IsEnabled = !busy;
            DocumentsList.IsEnabled = !busy;

            IndexProgress.Visibility =
                busy
                    ? Visibility.Visible
                    : Visibility.Collapsed;
        }

        /// <summary>
        /// Не позволяет закрыть окно во время индексации, поскольку операция пока не поддерживает отмену.
        /// </summary>
        private void Window_Closing(
            object? sender,
            CancelEventArgs e)
        {
            if (isBusy)
            {
                e.Cancel = true;

                MessageBox.Show(
                    "Дождитесь завершения индексации.");
            }
        }
    }
}
