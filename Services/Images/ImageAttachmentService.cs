
using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace WpfApp1
{
    /// <summary>
    /// Связывает ответ модели с разрешёнными иллюстрациями из найденного контекста.
    /// P1 обозначает PDF-страницу, I1 — отдельную CHM-картинку; отсутствие корректного выбора не вызывает случайного вложения.
    /// </summary>
    public static class ImageAttachmentService
    {
        /// <summary>
        /// Временный источник одного ответа. Идентификаторы назначаются заново по контексту и не являются ключами SQLite.
        /// </summary>
        public class ImageSource
        {
            public string Id { get; set; } = "";
            public string RelativePath { get; set; } = "";
            public int PageNumber { get; set; }
            public ChmImageSource? Chm { get; set; }
        }

        private const string PdfPattern =
            @"\[\[PDF:([A-Za-z0-9+/=]+):(\d+)\]\]";

        /// <summary>
        /// Читает PDF- и CHM-маркеры и исключает повторы, сохраняя связь идентификатора с документом.
        /// Base64 служит упаковкой метаданных, а не подтверждением доверия; пути дополнительно проверяются перед вложением.
        /// </summary>
        public static List<ImageSource> GetSources(
            string context)
        {
            var sources = new List<ImageSource>();

            var added = new HashSet<string>(
                StringComparer.OrdinalIgnoreCase);

            var matches = Regex.Matches(
                context, PdfPattern);

            foreach (Match match in matches)
            {
                try
                {
                    string relativePath =
                        Encoding.UTF8.GetString(
                            Convert.FromBase64String(
                                match.Groups[1].Value));

                    if (!int.TryParse(
                        match.Groups[2].Value,
                        out int pageNumber))
                    {
                        continue;
                    }

                    if (pageNumber <= 0)
                        continue;

                    string key =
                        relativePath + "|" + pageNumber;

                    if (!added.Add(key))
                        continue;

                    sources.Add(new ImageSource
                    {
                        Id = $"P{sources.Count + 1}",
                        RelativePath = relativePath,
                        PageNumber = pageNumber
                    });
                }
                catch (FormatException)
                {
                    continue;
                }
            }

            int imageNumber = 0;
            foreach (Match match in Regex.Matches(context, ChmImageSource.Pattern))
            {
                var image = ChmImageSource.Parse(match.Groups[1].Value);
                if (image == null || !added.Add("CHM|" + image.DocumentPath + "|" + image.TopicPath + "|" + image.ImageFileName))
                    continue;
                sources.Add(new ImageSource
                {
                    Id = $"I{++imageNumber}", RelativePath = image.DocumentPath, Chm = image
                });
            }

            return sources;
        }

        /// <summary>
        /// Заменяет длинные служебные маркеры понятными модели идентификаторами и подписями.
        /// Это представление предназначено для запроса к Qwen, а не для хранения в индексе.
        /// </summary>
        public static string PrepareContext(
            string context,
            List<ImageSource> sources)
        {
            string prepared = Regex.Replace(
                context,
                PdfPattern,
                match =>
                {
                    try
                    {
                        string relativePath =
                            Encoding.UTF8.GetString(
                                Convert.FromBase64String(
                                    match.Groups[1].Value));

                        if (!int.TryParse(
                            match.Groups[2].Value,
                            out int pageNumber))
                        {
                            return "";
                        }

                        var source = sources
                            .FirstOrDefault(x =>
                                string.Equals(
                                    x.RelativePath,
                                    relativePath,
                                    StringComparison.OrdinalIgnoreCase)
                                && x.PageNumber == pageNumber);

                        return source == null
                            ? ""
                            : $"Идентификатор страницы: {source.Id}";
                    }
                    catch (FormatException)
                    {
                        return "";
                    }
                });

            return Regex.Replace(prepared, ChmImageSource.Pattern, match =>
            {
                var image = ChmImageSource.Parse(match.Groups[1].Value);
                var source = sources.FirstOrDefault(source => source.Chm != null && image != null &&
                    string.Equals(source.RelativePath, image.DocumentPath, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(source.Chm.TopicPath, image.TopicPath, StringComparison.OrdinalIgnoreCase) &&
                    source.Chm.ImageFileName == image.ImageFileName);
                return source == null ? "" : $"Идентификатор иллюстрации: {source.Id}. Подпись: {source.Chm!.Caption}";
            });
        }

        /// <summary>
        /// Формирует Markdown выбранных иллюстраций в пользовательских каталогах приложения.
        /// </summary>
        public static Task<string> BuildAsync(
            string question,
            string context,
            string answer,
            CancellationToken token = default) =>
            BuildCoreAsync(question, context, answer, AppPaths.KnowledgePath, AppPaths.ImagesPath, token);

        /// <summary>
        /// Обрабатывает первую корректно оформленную команду IMAGES и допускает только известные источники.
        /// Явные пути позволяют использовать механизм с отдельным хранилищем; суммарный предел — три вложения.
        /// </summary>
        internal static async Task<string> BuildCoreAsync(
            string question, string context, string answer,
            string knowledgePath, string imagesPath, CancellationToken token = default)
        {
            var result = new StringBuilder();

            var sources = GetSources(context);

            var selection = Regex.Match(
                answer,
                @"\[\[IMAGES:\s*([^\]\r\n]*)\]\]",
                RegexOptions.IgnoreCase);

            if (!selection.Success)
            {
                System.Diagnostics.Debug.WriteLine(
                    "ИИ не выбрал изображения.");

                return string.Empty;
            }

            string selected =
                selection.Groups[1].Value.Trim();

            if (string.Equals(
                selected,
                "NONE",
                StringComparison.OrdinalIgnoreCase))
            {
                return string.Empty;
            }

            var selectedIds = selected
                .Split(
                    ',',
                    StringSplitOptions.RemoveEmptyEntries |
                    StringSplitOptions.TrimEntries)
                .Where(id =>
                    Regex.IsMatch(
                        id,
                        @"^[PI][1-9]\d*$",
                        RegexOptions.IgnoreCase))
                .Distinct(
                    StringComparer.OrdinalIgnoreCase)
                .ToList();

            System.Diagnostics.Debug.WriteLine(
                $"Вопрос: {question}");

            System.Diagnostics.Debug.WriteLine(
                "Выбранные изображения: " +
                string.Join(", ", selectedIds));

            string root = Path.GetFullPath(
                knowledgePath)
                .TrimEnd(
                    Path.DirectorySeparatorChar,
                    Path.AltDirectorySeparatorChar)
                + Path.DirectorySeparatorChar;

            string imagesRoot = Path.GetFullPath(
                imagesPath)
                .TrimEnd(
                    Path.DirectorySeparatorChar,
                    Path.AltDirectorySeparatorChar)
                + Path.DirectorySeparatorChar;

            int count = 0;

            foreach (string id in selectedIds)
            {
                token.ThrowIfCancellationRequested();

                // Не более трёх вложений суммарно для PDF-страниц и CHM-картинок.
                if (count >= 3)
                    break;

                var source = sources.FirstOrDefault(x =>
                    string.Equals(
                        x.Id,
                        id,
                        StringComparison.OrdinalIgnoreCase));

                // Запрещаем неизвестные источники.
                if (source == null)
                    continue;

                try
                {
                    if (source.Chm is { } chm)
                    {
                        string documentPath = Path.GetFullPath(Path.Combine(root, source.RelativePath));
                        // Проверяются и каталог документа, и префикс владельца PNG:
                        // известный файл другой справки нельзя использовать как вложение этого CHM.
                        if (!documentPath.StartsWith(root, StringComparison.OrdinalIgnoreCase) ||
                            !Path.GetExtension(documentPath).Equals(".chm", StringComparison.OrdinalIgnoreCase) ||
                            !File.Exists(documentPath) ||
                            !chm.ImageFileName.StartsWith(ChmDocumentService.GetImagePrefix(source.RelativePath), StringComparison.Ordinal) ||
                            !File.Exists(Path.Combine(imagesRoot, chm.ImageFileName)))
                            continue;

                        if (count == 0)
                            result.AppendLine("\n---\n\n## Иллюстрации из документации");
                        string caption = EscapeMarkdown(chm.Caption ?? "Иллюстрация справки");
                        result.AppendLine($"\n![{caption}](https://knowledge.local/{chm.ImageFileName})\n");
                        result.AppendLine($"Источник: {EscapeMarkdown(source.RelativePath)}, раздел «{EscapeMarkdown(chm.TopicTitle ?? chm.TopicPath)}» ({EscapeMarkdown(chm.TopicPath)}).\n");
                        count++;
                        continue;
                    }

                    string pdfPath = Path.GetFullPath(
                        Path.Combine(
                            root,
                            source.RelativePath));

                    if (!pdfPath.StartsWith(
                        root,
                        StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    if (!Path.GetExtension(pdfPath)
                        .Equals(
                            ".pdf",
                            StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    if (!File.Exists(pdfPath))
                        continue;

                    int pageNumber = source.PageNumber;

                    string imageName =
                        await PdfRenderService
                            .RenderPageAsync(
                                pdfPath,
                                pageNumber);

                    token.ThrowIfCancellationRequested();

                    string imagePath = Path.GetFullPath(
                        Path.Combine(
                            imagesRoot,
                            imageName));

                    if (!imagePath.StartsWith(
                        imagesRoot,
                        StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    if (!File.Exists(imagePath))
                        continue;

                    var figures = await Task.Run(
                        () => ImageCropService.ExtractFigures(
                            imagePath),
                        token);

                    token.ThrowIfCancellationRequested();

                    // Пока берётся первая существующая область (крупнейшая после сортировки OpenCV).
                    // Смысловое ранжирование нескольких рисунков на PDF-странице ещё не реализовано.
                    string selectedImage = figures
                        .FirstOrDefault(name =>
                            Path.GetFileName(name) == name &&
                            File.Exists(Path.Combine(
                                imagesRoot,
                                name)))
                        ?? Path.GetFileName(imageName);

                    if (!File.Exists(Path.Combine(
                        imagesRoot,
                        selectedImage)))
                    {
                        continue;
                    }

                    if (count == 0)
                    {
                        result.AppendLine();
                        result.AppendLine("---");
                        result.AppendLine();
                        result.AppendLine(
                            "## Иллюстрации из документации");
                    }

                    result.AppendLine();

                    string imageUrl =
                        "https://knowledge.local/" +
                        Uri.EscapeDataString(selectedImage);

                    result.AppendLine(
                        $"![Иллюстрация со страницы {pageNumber}]" +
                        $"({imageUrl})");

                    result.AppendLine();

                    result.AppendLine(
                        $"Источник: {Path.GetFileName(pdfPath)}, " +
                        $"страница {pageNumber}.");

                    result.AppendLine();

                    System.Diagnostics.Debug.WriteLine(
                        $"Прикреплено: {source.Id}, " +
                        $"страница {pageNumber}, " +
                        $"{selectedImage}");

                    count++;
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine(
                        $"Ошибка прикрепления: {ex.Message}");
                }
            }

            return result.ToString();
        }

        /// <summary>
        /// Экранирует подписи и пути CHM, чтобы специальные символы не превращались в разметку ответа.
        /// </summary>
        private static string EscapeMarkdown(string value) =>
            Regex.Replace(value.Replace('\r', ' ').Replace('\n', ' '), @"([\\`*_{}\[\]()<>#!|])", @"\$1");
    }
}
