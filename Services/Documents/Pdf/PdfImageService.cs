using System.Linq;
using System;
using System.IO;
using System.Text;
using System.Security.Cryptography;
using UglyToad.PdfPig;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;

namespace WpfApp1
{
    /// <summary>
    /// Извлекает текст страниц PDF и встроенные растровые изображения, добавляя результаты OCR в индекс.
    /// Векторные рисунки этот проход не выделяет: для них используется отдельный рендеринг страницы и обрезка.
    /// </summary>
    public static class PdfImageService
    {
        /// <summary>
        /// Формирует размеченный по страницам текст, который затем разбирает PdfChunkService.
        /// Изображения получают имена с хешем относительного пути документа; слишком маленькие и чрезмерно большие ресурсы пропускаются.
        /// </summary>
        public static string Extract(string pdfPath)
        {
            Directory.CreateDirectory(
                AppPaths.ImagesPath);

            string documentName =
                Path.GetFileName(pdfPath);

            string relativePath =
                Path.GetRelativePath(
                    AppPaths.KnowledgePath,
                    pdfPath);

            string documentId = Convert.ToHexString(
                SHA256.HashData(
                    Encoding.UTF8.GetBytes(relativePath)))
                .Substring(0, 24)
                .ToLowerInvariant();

            var result = new StringBuilder();

            using var document =
                PdfDocument.Open(pdfPath);

            using var ocr = new OcrService();

            foreach (var page in document.GetPages())
            {
                result.AppendLine(
                    $"## Документ: {documentName}");

                result.AppendLine(
                    $"Страница: {page.Number}");

                result.AppendLine();

                string pageText =
                    ContentOrderTextExtractor.GetText(page);

                if (!string.IsNullOrWhiteSpace(pageText))
                {
                    result.AppendLine(pageText);
                    result.AppendLine();
                }

                int imageNumber = 0;

                foreach (var image in page.GetImages())
                {
                    imageNumber++;

                    // Пропускаем мелкие иконки.
                    if (image.WidthInSamples < 200 ||
                        image.HeightInSamples < 100)
                    {
                        continue;
                    }

                    // Ограничиваем размер изображения.
                    if ((long)image.WidthInSamples *
                        image.HeightInSamples > 25000000)
                    {
                        continue;
                    }

                    string fileName =
                        $"pdf_{documentId}_" +
                        $"p{page.Number}_" +
                        $"i{imageNumber}";

                    string imagePath;

                    if (image.TryGetPng(out var pngBytes))
                    {
                        fileName += ".png";

                        imagePath = Path.Combine(
                            AppPaths.ImagesPath,
                            fileName);

                        File.WriteAllBytes(
                            imagePath,
                            pngBytes);
                    }
                    else
                    {
                        var raw = image.RawBytes.ToArray();

                        // Проверяем сигнатуру JPEG.
                        if (raw.Length < 3 ||
                            raw[0] != 0xFF ||
                            raw[1] != 0xD8 ||
                            raw[2] != 0xFF)
                        {
                            continue;
                        }

                        fileName += ".jpg";

                        imagePath = Path.Combine(
                            AppPaths.ImagesPath,
                            fileName);

                        File.WriteAllBytes(
                            imagePath,
                            raw);
                    }

                    string recognizedText = "";

                    try
                    {
                        recognizedText =
                            ocr.Recognize(imagePath);
                    }
                    catch (Exception ex)
                    {
                        System.Diagnostics.Debug.WriteLine(
                            $"Ошибка OCR: {ex.Message}");
                    }

                    string imageUrl =
                        "https://knowledge.local/" +
                        fileName;

                    result.AppendLine(
                        $"Скриншот из документа " +
                        $"{documentName}, " +
                        $"страница {page.Number}.");

                    result.AppendLine();

                    result.AppendLine(
                        $"![Скриншот, страница " +
                        $"{page.Number}]({imageUrl})");

                    result.AppendLine();

                    if (!string.IsNullOrWhiteSpace(
                            recognizedText))
                    {
                        result.AppendLine(
                            "Текст на скриншоте:");

                        result.AppendLine(recognizedText);

                        result.AppendLine();
                    }
                }

                result.AppendLine();
                result.AppendLine("---");
                result.AppendLine();
            }

            return result.ToString();
        }
    }
}
