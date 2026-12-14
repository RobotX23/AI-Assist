
using System;
using System.IO;
using System.Collections.Generic;
using Microsoft.Data.Sqlite;

namespace WpfApp1
{
    /// <summary>
    /// Хранит индекс документов в SQLite: Files содержит хеши, Chunks — текст и векторы.
    /// Имена файлов относительные; сведения о PDF-страницах и CHM-картинках пока находятся в текстовых маркерах.
    /// </summary>
    public class KnowledgeDatabase
    {
        private readonly string connectionString;

        public string DatabasePath { get; }

        /// <summary>
        /// Создаёт строку подключения к пользовательскому индексу и проверяет наличие таблиц.
        /// ForeignKeys включает каскадное удаление фрагментов при удалении записи документа.
        /// </summary>
        public KnowledgeDatabase()
        {
            string folder = Path.Combine(
                Environment.GetFolderPath(
                    Environment.SpecialFolder
                        .LocalApplicationData),
                "ProductAssistant");

            Directory.CreateDirectory(folder);

            DatabasePath = Path.Combine(
                folder,
                "knowledge.db");

            connectionString =
                new SqliteConnectionStringBuilder
                {
                    DataSource = DatabasePath,
                    ForeignKeys = true
                }.ToString();

            Initialize();
        }

        /// <summary>
        /// Создаёт таблицы и индекс по имени файла, если они отсутствуют. Исходные документы не изменяются.
        /// </summary>
        private void Initialize()
        {
            using var connection =
                new SqliteConnection(connectionString);

            connection.Open();

            using var command =
                connection.CreateCommand();

            command.CommandText = @"
                CREATE TABLE IF NOT EXISTS Files (
                    FileName TEXT PRIMARY KEY,
                    FileHash TEXT NOT NULL
                );

                CREATE TABLE IF NOT EXISTS Chunks (
                    Id INTEGER PRIMARY KEY AUTOINCREMENT,
                    FileName TEXT NOT NULL,
                    Content TEXT NOT NULL,
                    Embedding BLOB NOT NULL,
                    FOREIGN KEY (FileName)
                        REFERENCES Files(FileName)
                        ON DELETE CASCADE
                );

                CREATE INDEX IF NOT EXISTS
                    IX_Chunks_FileName
                    ON Chunks(FileName);
            ";

            command.ExecuteNonQuery();
        }

        /// <summary>
        /// Возвращает сохранённый ключ актуальности либо null, если документ ещё не индексировался.
        /// </summary>
        public string? GetFileHash(string fileName)
        {
            using var connection =
                new SqliteConnection(connectionString);

            connection.Open();

            using var command =
                connection.CreateCommand();

            command.CommandText = @"
                SELECT FileHash
                FROM Files
                WHERE FileName = $name
            ";

            command.Parameters.AddWithValue(
                "$name", fileName);

            return command.ExecuteScalar() as string;
        }

        /// <summary>
        /// Заменяет хеш и все фрагменты одного документа в общей транзакции.
        /// При исключении до Commit прежние записи остаются в базе; векторы записываются компактным двоичным BLOB.
        /// </summary>
        public void ReplaceFile(
            string fileName,
            string hash,
            List<KnowledgeDocument> chunks)
        {
            using var connection =
                new SqliteConnection(connectionString);

            connection.Open();

            using var transaction =
                connection.BeginTransaction();

            using (var delete =
                connection.CreateCommand())
            {
                delete.Transaction = transaction;

                delete.CommandText = @"
                    DELETE FROM Files
                    WHERE FileName = $name
                ";

                delete.Parameters.AddWithValue(
                    "$name", fileName);

                delete.ExecuteNonQuery();
            }

            using (var insertFile =
                connection.CreateCommand())
            {
                insertFile.Transaction = transaction;

                insertFile.CommandText = @"
                    INSERT INTO Files
                    (FileName, FileHash)
                    VALUES ($name, $hash)
                ";

                insertFile.Parameters.AddWithValue(
                    "$name", fileName);

                insertFile.Parameters.AddWithValue(
                    "$hash", hash);

                insertFile.ExecuteNonQuery();
            }

            foreach (var chunk in chunks)
            {
                byte[] bytes = new byte[
                    chunk.Embedding.Length *
                    sizeof(float)];

                // float[] превращается в BLOB без текстовой сериализации: один элемент
                // занимает sizeof(float) байт. Обратное преобразование выполняется в GetAll.
                Buffer.BlockCopy(
                    chunk.Embedding,
                    0,
                    bytes,
                    0,
                    bytes.Length);

                using var insert =
                    connection.CreateCommand();

                insert.Transaction = transaction;

                insert.CommandText = @"
                    INSERT INTO Chunks
                    (FileName, Content, Embedding)
                    VALUES ($name, $content, $embedding)
                ";

                insert.Parameters.AddWithValue(
                    "$name", fileName);

                insert.Parameters.AddWithValue(
                    "$content", chunk.Content);

                insert.Parameters.AddWithValue(
                    "$embedding", bytes);

                insert.ExecuteNonQuery();
            }

            transaction.Commit();
        }

        /// <summary>
        /// Загружает все фрагменты и восстанавливает массивы float из BLOB.
        /// Некорректная длина вектора пропускается; поиск по этой модели пока выполняется в памяти приложения.
        /// </summary>
        public List<KnowledgeDocument> GetAll()
        {
            var result =
                new List<KnowledgeDocument>();

            using var connection =
                new SqliteConnection(connectionString);

            connection.Open();

            using var command =
                connection.CreateCommand();

            command.CommandText = @"
                SELECT FileName, Content, Embedding
                FROM Chunks
            ";

            using var reader =
                command.ExecuteReader();

            while (reader.Read())
            {
                byte[] bytes =
                    (byte[])reader["Embedding"];

                if (bytes.Length % sizeof(float) != 0)
                    continue;

                float[] vector = new float[
                    bytes.Length / sizeof(float)];

                Buffer.BlockCopy(
                    bytes,
                    0,
                    vector,
                    0,
                    bytes.Length);

                result.Add(new KnowledgeDocument
                {
                    Name = reader.GetString(0),
                    Content = reader.GetString(1),
                    Embedding = vector
                });
            }

            return result;
        }

        /// <summary>
        /// Удаляет индекс файлов, которых больше нет в переданном списке; связанные Chunks удаляет SQLite.
        /// Эта операция не удаляет файлы изображений — их жизненный цикл обрабатывается отдельно.
        /// </summary>
        public void RemoveMissingFiles(
            HashSet<string> existingFiles)
        {
            using var connection =
                new SqliteConnection(connectionString);

            connection.Open();

            var storedFiles = new List<string>();

            using (var select =
                connection.CreateCommand())
            {
                select.CommandText =
                    "SELECT FileName FROM Files";

                using var reader =
                    select.ExecuteReader();

                while (reader.Read())
                    storedFiles.Add(reader.GetString(0));
            }

            using var transaction =
                connection.BeginTransaction();

            foreach (string file in storedFiles)
            {
                if (existingFiles.Contains(file))
                    continue;

                using var delete =
                    connection.CreateCommand();

                delete.Transaction = transaction;

                delete.CommandText = @"
                    DELETE FROM Files
                    WHERE FileName = $name
                ";

                delete.Parameters.AddWithValue(
                    "$name", file);

                delete.ExecuteNonQuery();
            }

            transaction.Commit();
        }


        /// <summary>
        /// Считает документы в индексе; число может отличаться от числа файлов на диске до завершения индексации.
        /// </summary>
        public int GetFileCount()
        {
            using var connection =
                new SqliteConnection(connectionString);

            connection.Open();

            using var command =
                connection.CreateCommand();

            command.CommandText =
                "SELECT COUNT(*) FROM Files";

            return Convert.ToInt32(
                command.ExecuteScalar());
        }

        /// <summary>
        /// Считает проиндексированные текстовые фрагменты для статистики окна базы знаний.
        /// </summary>
        public int GetChunkCount()
        {
            using var connection =
                new SqliteConnection(connectionString);

            connection.Open();

            using var command =
                connection.CreateCommand();

            command.CommandText =
                "SELECT COUNT(*) FROM Chunks";

            return Convert.ToInt32(
                command.ExecuteScalar());
        }

        /// <summary>
        /// Очищает таблицы индекса внутри транзакции, сохраняя сам файл базы и исходные документы.
        /// Следующая индексация повторно вычислит эмбеддинги; вызывать только при явном пересоздании индекса.
        /// </summary>
        public void ClearIndex()
        {
            using var connection =
                new SqliteConnection(connectionString);

            connection.Open();

            using var transaction =
                connection.BeginTransaction();

            using var command =
                connection.CreateCommand();

            command.Transaction = transaction;

            command.CommandText = @"
        DELETE FROM Chunks;
        DELETE FROM Files;
    ";

            command.ExecuteNonQuery();

            transaction.Commit();
        }

    }
}
