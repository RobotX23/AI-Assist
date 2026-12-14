
using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Security.Cryptography;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Text.RegularExpressions;

namespace WpfApp1
{
    /// <summary>
    /// Организует RAG: обновляет индекс, ищет фрагменты и формирует контекст для Qwen.
    /// Хранит знания в SQLite; поиск не требует обучения языковой модели на документах пользователя.
    /// </summary>
    public class KnowledgeService
    {
        private readonly EmbeddingService embeddings
            = new();

        private readonly KnowledgeDatabase database
            = new();

        private readonly string knowledgePath =
            AppPaths.KnowledgePath;

        private const string IndexVersion =
            "bge-m3-q8-v5-pdf-page-render";

        /// <summary>
        /// Включает SHA-256 исходного файла и версию алгоритма в ключ актуальности индекса.
        /// Отдельный суффикс CHM позволяет менять его обработку без полной переиндексации остальных форматов.
        /// </summary>
        private static async Task<string> GetHashAsync(
            string filePath)
        {
            using var stream =
                File.OpenRead(filePath);

            byte[] hash =
                await SHA256.HashDataAsync(stream);

            // У CHM собственная версия обработчика; индексы PDF и DOCX остаются действительными.
            string version = Path.GetExtension(filePath).Equals(".chm", StringComparison.OrdinalIgnoreCase)
                ? IndexVersion + "-chm-v1" : IndexVersion;
            return version + ":" +
                Convert.ToHexString(hash);
        }

        /// <summary>
        /// Сканирует поддерживаемые документы и переиндексирует только новые или изменённые файлы.
        /// Сначала получает все эмбеддинги документа, затем заменяет его записи одной транзакцией; в конце убирает отсутствующие файлы.
        /// Отмена и продолжение после ошибки отдельного документа пока не реализованы.
        /// </summary>
        public async Task InitializeAsync()
        {
            AppPaths.Initialize();

            if (!Directory.Exists(knowledgePath))
            {
                throw new DirectoryNotFoundException(
                    "Папка Knowledge не найдена:\n"
                    + knowledgePath);
            }

            var files = Directory
                .EnumerateFiles(
                    knowledgePath,
                    "*",
                    SearchOption.AllDirectories)
                .Where(DocumentReader.IsSupported)
                .Where(path =>
                    !Path.GetFileName(path)
                    .StartsWith("~$"))
                .ToList();

            var existingFiles =
                new HashSet<string>(
                    StringComparer.Ordinal);

            foreach (string file in files)
            {
                string name = Path.GetRelativePath(
                    knowledgePath,
                    file);

                existingFiles.Add(name);

                string hash =
                    await GetHashAsync(file);

                string? oldHash =
                    database.GetFileHash(name);

                // Хеш включает версию разбиения: неизменённый документ с прежним алгоритмом
                // пропускается без OCR и повторного запроса эмбеддингов.
                if (oldHash == hash)
                    continue;

                System.Diagnostics.Debug.WriteLine(
                    $"Индексация: {name}");

                List<string> chunks;

                try
                {
                    chunks = await DocumentReader
                        .ReadChunksAsync(file);
                }
                catch (Exception ex)
                {
                    throw new Exception(
                        $"Не удалось прочитать {name}:\n"
                        + ex.Message,
                        ex);
                }

                var documents =
                    new List<KnowledgeDocument>();

                int chunkNumber = 0;

                foreach (string chunk in chunks)
                {
                    chunkNumber++;

                    // Удаляем служебный маркер только
                    // из текста для векторизации.
                    string embeddingText =
                        ChmImageSource.StripMarkers(chunk);

                    float[] vector =
                        await embeddings.EmbedAsync(
                            $"Документ: {name}\n\n"
                            + embeddingText);

                    documents.Add(
                        new KnowledgeDocument
                        {
                            Name = name,

                            // В базе сохраняем маркер.
                            Content = chunk,

                            Embedding = vector
                        });

                    System.Diagnostics.Debug.WriteLine(
                        $"{name}: фрагмент " +
                        $"{chunkNumber} из {chunks.Count}");
                }

                // Замена выполняется только после получения всех векторов данного файла.
                // Ошибка HTTP до этой точки не уничтожает его предыдущий индекс.
                database.ReplaceFile(
                    name,
                    hash,
                    documents);

                if (Path.GetExtension(file).Equals(".chm", StringComparison.OrdinalIgnoreCase))
                {
                    try { ChmDocumentService.PruneImages(name, chunks); }
                    catch (IOException ex) { System.Diagnostics.Debug.WriteLine(ex.Message); }
                }

                System.Diagnostics.Debug.WriteLine(
                    $"Индексация завершена: {name}");
            }

            database.RemoveMissingFiles(
                existingFiles);
        }


        /// <summary>
        /// Объединяет векторных и полнотекстовых кандидатов, выбирает TopK и возвращает текст с источниками.
        /// Текущая реализация при каждом вопросе проверяет хеши файлов и читает все векторы; это ограничение масштабирования.
        /// </summary>
        public async Task<string> SearchAsync(
            string question)
        {
            await InitializeAsync();

            var documents = database.GetAll();

            if (documents.Count == 0)
                return string.Empty;

            float[] vector =
                await embeddings.EmbedAsync(question);

            int topK = Math.Max(
                1,
                SettingsService.Current.TopK);

            int candidateCount =
                Math.Max(20, topK * 4);

            // 1. Векторный поиск BGE-M3.

            var vectorResults = documents
                .Select((doc, index) => new
                {
                    Document = doc,
                    Index = index
                })
                .Where(x =>
                    x.Document.Embedding.Length ==
                    vector.Length)
                .Select(x => new
                {
                    x.Index,

                    Score =
                        EmbeddingService.Similarity(
                            vector,
                            x.Document.Embedding)
                })
                .Where(x =>
                    x.Score >=
                    SettingsService.Current
                        .SimilarityThreshold)
                .OrderByDescending(x => x.Score)
                .Take(candidateCount)
                .Select(x => x.Index)
                .ToList();

            // 2. Полнотекстовый поиск SQLite.

            var textResults = await Task.Run(() =>
                HybridSearchService.Search(
                    documents,
                    question,
                    candidateCount));

            // 3. Объединяем результаты через RRF.

            var finalResults =
                SearchRankingService.Combine(
                    vectorResults,
                    textResults,
                    topK);



            System.Diagnostics.Debug.WriteLine(
                "===== ВЕКТОРНЫЙ ПОИСК =====");

            foreach (int index in vectorResults.Take(10))
            {
                System.Diagnostics.Debug.WriteLine(
                    documents[index].Content.Substring(
                        0,
                        Math.Min(
                            350,
                            documents[index].Content.Length)));
            }

            System.Diagnostics.Debug.WriteLine(
                "===== ТЕКСТОВЫЙ ПОИСК =====");

            foreach (int index in textResults.Take(10))
            {
                System.Diagnostics.Debug.WriteLine(
                    documents[index].Content.Substring(
                        0,
                        Math.Min(
                            350,
                            documents[index].Content.Length)));
            }

            System.Diagnostics.Debug.WriteLine(
                "===== ИТОГОВЫЙ ПОИСК =====");

            foreach (int index in finalResults)
            {
                System.Diagnostics.Debug.WriteLine(
                    documents[index].Content.Substring(
                        0,
                        Math.Min(
                            350,
                            documents[index].Content.Length)));
            }



            // 4. Формируем контекст для Qwen3.

            var context = new StringBuilder();

            foreach (int index in finalResults)
            {
                var document = documents[index];

                context.AppendLine(
                    $"Источник: {document.Name}");

                context.AppendLine(
                    document.Content);

                context.AppendLine();

                System.Diagnostics.Debug.WriteLine(
                    $"Найден фрагмент: {document.Name}");

                System.Diagnostics.Debug.WriteLine(
                    document.Content.Substring(
                        0,
                        Math.Min(
                            250,
                            document.Content.Length)));
            }

            System.Diagnostics.Debug.WriteLine(
                $"Векторный поиск: {vectorResults.Count}");

            System.Diagnostics.Debug.WriteLine(
                $"Текстовый поиск: {textResults.Count}");

            System.Diagnostics.Debug.WriteLine(
                $"Гибридный поиск: {finalResults.Count}");

            string finalContext =
                context.ToString();

            System.Diagnostics.Debug.WriteLine(
                "PDF-маркеры найдены: " +
                finalContext.Contains("[[PDF:"));

            return finalContext;
        }

    }
}
