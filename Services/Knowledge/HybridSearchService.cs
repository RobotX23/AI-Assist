
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;

namespace WpfApp1
{
    /// <summary>
    /// Реализует полнотекстовую часть гибридного поиска через SQLite FTS5 и BM25.
    /// Временный индекс создаётся в памяти на каждый запрос; постоянного FTS-индекса в knowledge.db пока нет.
    /// </summary>
    public static class HybridSearchService
    {
        private static readonly HashSet<string> StopWords =
            new(StringComparer.OrdinalIgnoreCase)
            {
                "как", "где", "что", "это",
                "мне", "для", "или", "при",
                "покажи", "найди", "расскажи",
                "можно", "нужно", "какой",
                "какая", "какие", "находится",
                "пожалуйста"
            };


        /// <summary>
        /// Выбирает значимые слова и формирует безопасные строковые термы FTS, соединённые OR.
        /// Усечение двух букв у длинных русских слов — упрощённый префиксный поиск, а не полноценная морфология.
        /// </summary>
        private static string BuildQuery(string question)
        {
            var words = Regex.Matches(
                    question.ToLowerInvariant(),
                    @"[\p{L}\p{N}]+")
                .Cast<Match>()
                .Select(m => m.Value)
                .Where(word => word.Length >= 2)
                .Where(word => !StopWords.Contains(word))
                .Distinct()
                .Take(20)
                .Select(word =>
                {
                    bool isRussian = Regex.IsMatch(
                        word, @"^[а-яё]+$");

                    if (isRussian && word.Length >= 5)
                    {
                        string prefix = word.Substring(
                            0, word.Length - 2);

                        return $"\"{prefix}\"*";
                    }

                    return $"\"{word}\"";
                });

            return string.Join(" OR ", words);
        }


        /// <summary>
        /// Индексирует переданный список и возвращает позиции наиболее подходящих фрагментов.
        /// Позиции относятся к этому же списку; rowid SQLite смещён на единицу относительно индексов C#.
        /// </summary>
        public static List<int> Search(
            List<KnowledgeDocument> documents,
            string question,
            int limit = 20)
        {
            var result = new List<int>();

            string query = BuildQuery(question);

            if (string.IsNullOrWhiteSpace(query))
                return result;

            // Текущий FTS-индекс временный: он отделён от основной базы и исчезнет
            // при закрытии соединения. Построение на каждом вопросе нужно оптимизировать для больших баз.
            using var connection =
                new SqliteConnection(
                    "Data Source=:memory:");

            connection.Open();

            using (var command =
                   connection.CreateCommand())
            {
                command.CommandText = @"
                    CREATE VIRTUAL TABLE SearchIndex
                    USING fts5(
                        Name,
                        Content,
                        tokenize='unicode61'
                    );";

                command.ExecuteNonQuery();
            }

            using (var transaction =
                   connection.BeginTransaction())
            {
                using var insert =
                    connection.CreateCommand();

                insert.Transaction = transaction;

                insert.CommandText = @"
                    INSERT INTO SearchIndex
                    (rowid, Name, Content)
                    VALUES ($id, $name, $content);";

                var idParameter =
                    insert.Parameters.Add(
                        "$id", SqliteType.Integer);

                var nameParameter =
                    insert.Parameters.Add(
                        "$name", SqliteType.Text);

                var contentParameter =
                    insert.Parameters.Add(
                        "$content", SqliteType.Text);

                for (int i = 0;
                     i < documents.Count;
                     i++)
                {
                    string content = ChmImageSource.StripMarkers(documents[i].Content);

                    idParameter.Value = i + 1;
                    nameParameter.Value =
                        documents[i].Name;

                    contentParameter.Value = content;

                    insert.ExecuteNonQuery();
                }

                transaction.Commit();
            }

            using var search =
                connection.CreateCommand();

            search.CommandText = @"
                SELECT rowid
                FROM SearchIndex
                WHERE SearchIndex MATCH $query
                ORDER BY bm25(SearchIndex)
                LIMIT $limit;";

            search.Parameters.AddWithValue(
                "$query", query);

            search.Parameters.AddWithValue(
                "$limit", limit);

            using var reader =
                search.ExecuteReader();

            while (reader.Read())
            {
                result.Add(
                    reader.GetInt32(0) - 1);
            }

            return result;
        }
    }
}
