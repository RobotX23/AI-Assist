
using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace WpfApp1
{
    /// <summary>
    /// Разбивает результат PdfImageService по страницам и добавляет источник к каждому фрагменту.
    /// Формат заголовков страниц согласован с Extract; изменение одной стороны требует изменения другой и версии индекса.
    /// </summary>
    public static class PdfChunkService
    {
        /// <summary>
        /// Находит границы страниц и запускает TextChunker внутри каждой страницы отдельно.
        /// Маркер хранит Base64 относительного пути и номер страницы с единицы, чтобы не потерять источник при разбиении.
        /// </summary>
        public static List<string> Split(
            string text,
            string relativePath)
        {
            var result = new List<string>();

            string encodedPath =
                Convert.ToBase64String(
                    Encoding.UTF8.GetBytes(
                        relativePath));

            // Определяем границы страниц PDF.
            var pages = Regex.Matches(
                text,
                @"(?ms)^## Документ: [^\r\n]+\r?\n" +
                @"Страница: (\d+)[ \t]*\r?\n" +
                @"(.*?)(?=^## Документ: |\z)");

            System.Diagnostics.Debug.WriteLine(
                $"Документ: {relativePath}");

            System.Diagnostics.Debug.WriteLine(
                $"Найдено страниц PDF: {pages.Count}");

            if (pages.Count == 0)
            {
                throw new InvalidOperationException(
                    "Не удалось определить страницы PDF: "
                    + relativePath);
            }

            foreach (Match page in pages)
            {
                string pageNumber =
                    page.Groups[1].Value;

                string pageText =
                    page.Groups[2].Value.Trim();

                if (string.IsNullOrWhiteSpace(pageText))
                    continue;

                var chunks =
                    TextChunker.Split(pageText);

                foreach (string chunk in chunks)
                {
                    string marker =
                        $"[[PDF:{encodedPath}:{pageNumber}]]";

                    string content =
                        $"Документ: {relativePath}\n" +
                        $"Страница: {pageNumber}\n" +
                        $"{marker}\n\n" +
                        chunk;

                    result.Add(content);
                }
            }

            System.Diagnostics.Debug.WriteLine(
                $"Создано фрагментов PDF: {result.Count}");

            return result;
        }
    }
}
