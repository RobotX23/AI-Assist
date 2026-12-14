
using System;
using System.Collections.Generic;

namespace WpfApp1
{
    /// <summary>
    /// Делит обычный текст на небольшие перекрывающиеся фрагменты для поиска и ограничения контекста.
    /// </summary>
    public static class TextChunker
    {
        /// <summary>
        /// Формирует фрагменты примерно по chunkSize символов и сохраняет overlap символов общего контекста.
        /// По возможности заканчивает фрагмент переводом строки; параметры задаются в символах, а не в токенах модели.
        /// </summary>
        public static List<string> Split(
            string text,
            int chunkSize = 1000,
            int overlap = 150)
        {
            var chunks = new List<string>();

            if (string.IsNullOrWhiteSpace(text))
                return chunks;

            if (chunkSize <= 0 ||
                overlap < 0 ||
                overlap >= chunkSize)
            {
                throw new ArgumentException(
                    "Неверные параметры разбиения.");
            }

            text = text.Trim();

            int start = 0;

            while (start < text.Length)
            {
                int end = Math.Min(
                    start + chunkSize,
                    text.Length);

                if (end < text.Length)
                {
                    int lineBreak = text.LastIndexOf(
                        '\n',
                        end - 1,
                        end - start);

                    if (lineBreak >
                        start + chunkSize / 2)
                    {
                        end = lineBreak + 1;
                    }
                }

                string chunk = text
                    .Substring(start, end - start)
                    .Trim();

                if (!string.IsNullOrWhiteSpace(chunk))
                    chunks.Add(chunk);

                if (end >= text.Length)
                    break;

                // Перекрытие сохраняет смысл на стыке фрагментов. start + 1 гарантирует
                // продвижение даже при переносах строк рядом с началом текущего фрагмента.
                start = Math.Max(
                    start + 1,
                    end - overlap);
            }

            return chunks;
        }
    }
}
