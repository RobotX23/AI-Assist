
using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

using UglyToad.PdfPig;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;

using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;

namespace WpfApp1
{
    /// <summary>
    /// Единая точка выбора обработчика TXT, Markdown, PDF, DOCX и CHM.
    /// Извлечение текста отделено от поиска; сохранение страниц и изображений обеспечивают обработчики форматов.
    /// </summary>
    public static class DocumentReader
    {
        /// <summary>
        /// Проверяет расширение без открытия файла. Это фильтр форматов, а не проверка целостности содержимого.
        /// </summary>
        public static bool IsSupported(string path)
        {
            string extension = Path
                .GetExtension(path)
                .ToLowerInvariant();

            return extension == ".txt" ||
                   extension == ".md" ||
                   extension == ".pdf" ||
                   extension == ".chm" ||
                   extension == ".docx";
        }

        /// <summary>
        /// Читает содержимое документа. Синхронные библиотеки PDF и DOCX вызываются в фоновом задании.
        /// TXT и Markdown читаются как текст; CHM возвращает объединённые фрагменты с метаданными.
        /// </summary>
        public static async Task<string> ReadAsync(
            string path)
        {
            string extension = Path
                .GetExtension(path)
                .ToLowerInvariant();

            switch (extension)
            {
                case ".chm":
                    return string.Join("\n\n", await ChmDocumentService.ReadChunksAsync(path));

                case ".txt":
                case ".md":

                    return await File.ReadAllTextAsync(
                        path);

                case ".pdf":

                    return await Task.Run(
                        () => ReadPdf(path));

                case ".docx":

                    return await Task.Run(
                        () => ReadWord(path));

                default:

                    throw new NotSupportedException(
                        "Неподдерживаемый формат: "
                        + extension);
            }
        }

        /// <summary>
        /// Выбирает разбиение по формату: CHM сохраняет разделы и картинки, PDF — страницы, остальные — обычный текст.
        /// </summary>
        public static async Task<List<string>> ReadChunksAsync(string path)
        {
            if (Path.GetExtension(path).Equals(".chm", StringComparison.OrdinalIgnoreCase))
                return await ChmDocumentService.ReadChunksAsync(path);

            string text = await ReadAsync(path);
            return Path.GetExtension(path).Equals(".pdf", StringComparison.OrdinalIgnoreCase)
                ? PdfChunkService.Split(text, Path.GetRelativePath(AppPaths.KnowledgePath, path))
                : TextChunker.Split(text);
        }

        /// <summary>
        /// Делегирует извлечение текста, растровых изображений и OCR специализированному PDF-сервису.
        /// </summary>
        private static string ReadPdf(string path)
        {
            return PdfImageService.Extract(path);
        }

        /// <summary>
        /// Читает текст абзацев DOCX в режиме только чтения. Изображения и структура таблиц отдельно не извлекаются.
        /// </summary>
        private static string ReadWord(string path)
        {
            using var document =
                WordprocessingDocument.Open(
                    path, false);

            var body = document
                .MainDocumentPart?
                .Document?
                .Body;

            if (body == null)
                return string.Empty;

            var paragraphs = body
                .Descendants<Paragraph>()
                .Select(p => p.InnerText);

            return string.Join(
                Environment.NewLine,
                paragraphs);
        }
    }
}
