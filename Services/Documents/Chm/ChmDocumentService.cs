using System.Diagnostics;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Media.Imaging;
using HtmlAgilityPack;

namespace WpfApp1;

/// <summary>
/// Извлекает статические HTML-разделы и растровые картинки CHM, формируя поисковые фрагменты.
/// Связь с иллюстрацией строится по позиции в тексте и подписи, без OCR и визуального анализа.
/// </summary>
public static class ChmDocumentService
{
    private static readonly HashSet<string> Blocks = new(StringComparer.OrdinalIgnoreCase)
        { "p", "div", "section", "article", "h1", "h2", "h3", "h4", "h5", "h6", "li", "tr", "table", "ul", "ol", "pre", "blockquote", "figure", "figcaption", "br", "hr" };
    private static readonly HashSet<string> Ignored = new(StringComparer.OrdinalIgnoreCase)
        { "script", "style", "head", "object", "iframe", "noscript", "nav" };

    /// <summary>
    /// Запускает синхронное чтение COM-архива в рабочем потоке, используя пользовательские папки приложения.
    /// </summary>
    public static Task<List<string>> ReadChunksAsync(string path, CancellationToken token = default) =>
        Task.Run(() => ReadChunks(path, AppPaths.KnowledgePath, AppPaths.ImagesPath, token), token);

    // Параметры корней отделяют чтение архива от конкретного расположения пользовательского хранилища.
    /// <summary>
    /// Импортирует разделы из архива в указанное хранилище и кеширует уже обработанные картинки.
    /// Явные корни позволяют изолировать импорт; лимиты ресурсов ограничивают потребление памяти.
    /// </summary>
    internal static List<string> ReadChunks(string path, string knowledgeRoot, string imagesRoot,
        CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        string relativePath = Path.GetRelativePath(knowledgeRoot, path);
        string owner = GetImagePrefix(relativePath);
        Directory.CreateDirectory(imagesRoot);
        using var archive = new ChmArchive(path);
        var images = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        var chunks = new List<string>();
        long readBytes = 0;
        int topics = 0;

        byte[] ReadResource(string resource, int maxBytes)
        {
            // Один общий счётчик охватывает HTML и реально прочитанные изображения,
            // а кеш ResolveImage предотвращает повторное чтение одного ресурса.
            token.ThrowIfCancellationRequested();
            var bytes = archive.Read(resource, maxBytes);
            readBytes += bytes.Length;
            if (readBytes > 256L * 1024 * 1024)
                throw new InvalidDataException("Распакованная справка CHM превышает 256 МБ.");
            return bytes;
        }

        foreach (string topicPath in archive.Paths.OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
        {
            token.ThrowIfCancellationRequested();
            if (Path.GetExtension(topicPath).ToLowerInvariant() is not (".htm" or ".html" or ".xhtml"))
                continue;
            if (++topics > 10_000) throw new InvalidDataException("В CHM слишком много разделов.");
            string html = DecodeHtml(ReadResource(topicPath, 8 * 1024 * 1024));

            string? ResolveImage(string reference)
            {
                if (!ChmArchive.TryResolvePath(topicPath, reference, out string resource)) return null;
                if (images.TryGetValue(resource, out string? cached)) return cached;
                string? image = null;
                try
                {
                    if (Path.GetExtension(resource).ToLowerInvariant() is ".png" or ".jpg" or ".jpeg" or ".gif" or ".bmp" or ".tif" or ".tiff")
                        image = SaveImage(ReadResource(resource, 20 * 1024 * 1024), owner, imagesRoot);
                }
                catch (Exception ex) when (ex is IOException or NotSupportedException or FileFormatException or ArgumentException or COMException)
                {
                    Debug.WriteLine($"Не удалось прочитать изображение CHM: {ex.GetType().Name}");
                }
                images[resource] = image;
                return image;
            }

            chunks.AddRange(ParseTopic(html, relativePath, topicPath, ResolveImage));
        }

        if (chunks.Count == 0)
            throw new InvalidDataException("В CHM не найдены текстовые разделы HTML.");
        return chunks;
    }

    /// <summary>
    /// Выбирает кодировку по BOM, затем HTML charset, затем строгому UTF-8 и резервной Windows-1251.
    /// Без явного charset другие старые кодировки автоматически не определяются.
    /// </summary>
    internal static string DecodeHtml(byte[] bytes)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        if (bytes.AsSpan().StartsWith(new byte[] { 0xEF, 0xBB, 0xBF }) ||
            bytes.AsSpan().StartsWith(new byte[] { 0xFF, 0xFE }) ||
            bytes.AsSpan().StartsWith(new byte[] { 0xFE, 0xFF }))
        {
            using var reader = new StreamReader(new MemoryStream(bytes), Encoding.UTF8, true);
            return reader.ReadToEnd();
        }
        string header = Encoding.ASCII.GetString(bytes, 0, Math.Min(bytes.Length, 8192));
        var charset = Regex.Match(header, "charset\\s*=\\s*[\"']?\\s*([a-zA-Z0-9_-]+)", RegexOptions.IgnoreCase);
        if (charset.Success)
        {
            try { return Encoding.GetEncoding(charset.Groups[1].Value).GetString(bytes); }
            catch (ArgumentException) { /* Неизвестный charset: ниже пробуем UTF-8 и Windows-1251. */ }
        }
        try { return new UTF8Encoding(false, true).GetString(bytes); }
        catch (DecoderFallbackException) { return Encoding.GetEncoding(1251).GetString(bytes); }
    }

    /// <summary>
    /// Обходит HTML, исключает активные и явно скрытые элементы и запоминает позицию каждой картинки.
    /// Разбивает полученный текст и прикрепляет метки к перекрывающимся либо ближайшему фрагменту.
    /// </summary>
    internal static List<string> ParseTopic(string html, string documentPath, string topicPath,
        Func<string, string?> resolveImage)
    {
        var document = new HtmlDocument();
        document.LoadHtml(html);
        string title = Clean(document.DocumentNode.SelectSingleNode("//h1")?.InnerText ??
            document.DocumentNode.SelectSingleNode("//title")?.InnerText ?? Path.GetFileNameWithoutExtension(topicPath));
        title = title[..Math.Min(title.Length, 300)];
        var body = document.DocumentNode.SelectSingleNode("//body") ?? document.DocumentNode;
        var text = new StringBuilder();
        var figures = new List<(int Position, ChmImageSource Source)>();

        void Visit(HtmlNode node, int depth)
        {
            // Обход DOM извлекает данные, но не выполняет JavaScript и не загружает CSS.
            // Проверяются только явно заданные признаки скрытия; полноценной CSS-вёрстки здесь нет.
            if (depth > 128) throw new InvalidDataException("Слишком глубокая структура HTML в CHM.");
            if (Ignored.Contains(node.Name) || node.Attributes.Contains("hidden") ||
                node.GetAttributeValue("aria-hidden", "").Equals("true", StringComparison.OrdinalIgnoreCase) ||
                Regex.IsMatch(node.GetAttributeValue("style", ""), @"(?:display\s*:\s*none|visibility\s*:\s*hidden)", RegexOptions.IgnoreCase))
                return;
            if (node.NodeType == HtmlNodeType.Text)
            {
                text.Append(Clean(((HtmlTextNode)node).Text));
                text.Append(' ');
                return;
            }
            if (node.Name.Equals("img", StringComparison.OrdinalIgnoreCase))
            {
                string? fileName = resolveImage(node.GetAttributeValue("src", ""));
                if (fileName == null) return;
                string caption = Clean(node.GetAttributeValue("alt", ""));
                if (caption.Length == 0) caption = Clean(node.GetAttributeValue("title", ""));
                if (caption.Length == 0)
                    caption = Clean(node.Ancestors("figure").FirstOrDefault()?.SelectSingleNode(".//figcaption")?.InnerText ?? "");
                if (caption.Length == 0) caption = $"Иллюстрация раздела «{title}»";
                caption = caption[..Math.Min(caption.Length, 400)];
                figures.Add((text.Length, new ChmImageSource
                {
                    DocumentPath = documentPath, TopicPath = topicPath, TopicTitle = title,
                    ImageFileName = fileName, Caption = caption
                }));
                text.AppendLine().Append("Иллюстрация: ").AppendLine(caption);
                return;
            }
            bool block = Blocks.Contains(node.Name);
            if (block) text.AppendLine();
            foreach (HtmlNode child in node.ChildNodes) Visit(child, depth + 1);
            if (block) text.AppendLine();
        }

        Visit(body, 0);
        string content = text.ToString();
        var fragments = TextChunker.Split(content);
        if (fragments.Count == 0) return new List<string>();
        var ranges = new List<(int Start, int End)>();
        int searchStart = 0;
        foreach (string fragment in fragments)
        {
            int start = content.IndexOf(fragment, searchStart, StringComparison.Ordinal);
            ranges.Add((start, start + fragment.Length));
            searchStart = start + 1;
        }

        // Позиции относятся к исходной строке до разбиения: это сохраняет близость текста
        // и рисунка. При перекрытии метка может присутствовать в двух соседних фрагментах.
        var imageMarkers = ranges.Select(_ => new HashSet<string>()).ToArray();
        foreach (var figure in figures)
        {
            int nearest = 0;
            int minimum = int.MaxValue;
            bool overlapping = false;
            string marker = figure.Source.ToMarker();
            for (int i = 0; i < ranges.Count; i++)
            {
                int distance = Distance(figure.Position, ranges[i]);
                if (distance == 0) { imageMarkers[i].Add(marker); overlapping = true; }
                if (distance < minimum) { minimum = distance; nearest = i; }
            }
            if (!overlapping) imageMarkers[nearest].Add(marker);
        }

        var result = new List<string>();
        for (int i = 0; i < fragments.Count; i++)
        {
            result.Add($"Документ: {documentPath}\nРаздел: {title}\nПуть раздела: {topicPath}\n\n" +
                fragments[i] + "\n" + string.Join("\n", imageMarkers[i]));
        }
        return result;
    }

    /// <summary>
    /// Возвращает расстояние от позиции изображения до интервала фрагмента; внутри интервала оно равно нулю.
    /// </summary>
    private static int Distance(int position, (int Start, int End) range) =>
        Math.Max(0, Math.Max(range.Start - position, position - range.End));

    /// <summary>
    /// Декодирует HTML-сущности и нормализует пробелы для поиска и подписей изображений.
    /// </summary>
    private static string Clean(string text) => Regex.Replace(
        WebUtility.HtmlDecode(HtmlEntity.DeEntitize(text)).Replace('\u00a0', ' '), @"\s+", " ").Trim();

    /// <summary>
    /// Читает первый кадр поддерживаемого растра, проверяет размеры и сохраняет PNG через временный файл.
    /// Хеш исходных байтов исключает повторные копии одного ресурса внутри документа; мелкие иконки пропускаются.
    /// </summary>
    private static string? SaveImage(byte[] bytes, string prefix, string imagesRoot)
    {
        using var input = new MemoryStream(bytes);
        var decoder = BitmapDecoder.Create(input, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
        var frame = decoder.Frames[0];
        if (frame.PixelWidth <= 32 && frame.PixelHeight <= 32) return null;
        if ((long)frame.PixelWidth * frame.PixelHeight > 25_000_000)
            throw new InvalidDataException("Изображение CHM слишком большое.");
        string name = prefix + Convert.ToHexString(SHA256.HashData(bytes))[..24].ToLowerInvariant() + ".png";
        string target = Path.Combine(imagesRoot, name);
        if (File.Exists(target) && new FileInfo(target).Length > 0) return name;
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(frame));
        string temporary = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var output = File.Create(temporary)) encoder.Save(output);
            File.Move(temporary, target, true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
        return name;
    }

    /// <summary>
    /// Получает устойчивый префикс владельца изображения из относительного пути документа.
    /// Нормализация регистра и разделителей соответствует нечувствительным к регистру путям Windows.
    /// </summary>
    internal static string GetImagePrefix(string relativePath) => "chm_" +
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(relativePath.Replace('\\', '/').ToUpperInvariant())))[..24].ToLowerInvariant() + "_";

    /// <summary>
    /// Удаляет только PNG с префиксом данного CHM, на которые больше не ссылаются актуальные фрагменты.
    /// Вызывается после успешной записи нового индекса или после подтверждённого удаления исходного документа.
    /// </summary>
    internal static void PruneImages(string documentPath, IEnumerable<string> chunks)
    {
        if (!Directory.Exists(AppPaths.ImagesPath)) return;
        var keep = chunks.SelectMany(chunk => Regex.Matches(chunk, ChmImageSource.Pattern).Cast<Match>())
            .Select(match => ChmImageSource.Parse(match.Groups[1].Value)?.ImageFileName)
            .Where(name => name != null).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (string path in Directory.EnumerateFiles(AppPaths.ImagesPath, GetImagePrefix(documentPath) + "*.png"))
            if (!keep.Contains(Path.GetFileName(path))) File.Delete(path);
    }
}
