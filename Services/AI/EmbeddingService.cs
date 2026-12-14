
using System;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

namespace WpfApp1
{
    /// <summary>
    /// Получает текстовые эмбеддинги от локальной BGE-M3 для индексации и поиска.
    /// Эта модель сравнивает смысл текста; непосредственно содержимое пикселей изображений она не анализирует.
    /// </summary>
    public class EmbeddingService
    {
        private static readonly HttpClient client = new()
        {
            BaseAddress = new Uri(
    AIEngineService.EmbeddingUrl),

            Timeout = TimeSpan.FromMinutes(5)
        };

        private string? modelId;

        /// <summary>
        /// Оставшийся от прежней интеграции метод поиска идентификатора модели через /models.
        /// В текущем EmbedAsync не вызывается: используется фиксированный alias bge-m3.
        /// </summary>
        private async Task<string> GetModelAsync()
        {
            if (modelId != null)
                return modelId;

            string json = await client.GetStringAsync(
                "models");

            using var document =
                JsonDocument.Parse(json);

            foreach (var model in document
                .RootElement
                .GetProperty("data")
                .EnumerateArray())
            {
                string id =
                    model.GetProperty("id").GetString()
                    ?? "";

                if (id.Contains(
                    "bge-m3",
                    StringComparison.OrdinalIgnoreCase))
                {
                    modelId = id;
                    return id;
                }
            }

            throw new Exception(
                "Модель BGE-M3 не найдена в LM Studio.");
        }

        /// <summary>
        /// Отправляет текст локальному endpoint /embeddings и преобразует JSON-массив чисел в вектор float.
        /// Один и тот же alias модели должен использоваться при индексации документов и при поиске вопросов.
        /// </summary>
        public async Task<float[]> EmbedAsync(string text)
        {
            string model = "bge-m3";

            var request = new
            {
                model = model,
                input = text
            };

            string json =
                JsonSerializer.Serialize(request);

            using var content = new StringContent(
                json,
                Encoding.UTF8,
                "application/json");

            using var response = await client.PostAsync(
                "embeddings",
                content);

            string result =
                await response.Content.ReadAsStringAsync();

            if (!response.IsSuccessStatusCode)
            {
                throw new Exception(
                    "Ошибка Embedding API: " + result);
            }

            using var document =
                JsonDocument.Parse(result);

            var embedding = document.RootElement
                .GetProperty("data")[0]
                .GetProperty("embedding");

            float[] vector =
                new float[embedding.GetArrayLength()];

            int index = 0;

            foreach (var value in
                embedding.EnumerateArray())
            {
                vector[index++] = value.GetSingle();
            }

            return vector;
        }

        /// <summary>
        /// Вычисляет косинусное сходство двух векторов. Разные размерности и нулевая длина дают нулевую оценку.
        /// Оценка используется как фильтр кандидатов, а не как вероятность правильности будущего ответа.
        /// </summary>
        public static double Similarity(
            float[] a,
            float[] b)
        {
            if (a.Length != b.Length)
                return 0;

            double dot = 0;
            double normA = 0;
            double normB = 0;

            for (int i = 0; i < a.Length; i++)
            {
                dot += (double)a[i] * b[i];
                normA += (double)a[i] * a[i];
                normB += (double)b[i] * b[i];
            }

            if (normA == 0 || normB == 0)
                return 0;

            return dot /
                (Math.Sqrt(normA) * Math.Sqrt(normB));
        }
    }
}
