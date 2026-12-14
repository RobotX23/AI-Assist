
using System;
using System.Linq;
using System.Collections.Generic;

namespace WpfApp1
{
    /// <summary>
    /// Согласует порядок кандидатов двух поисковых механизмов через взвешенный Reciprocal Rank Fusion.
    /// </summary>
    public static class SearchRankingService
    {
        /// <summary>
        /// Складывает вклад позиций: 0,6/(60+ранг) для векторного и 0,4/(60+ранг) для текстового поиска.
        /// Так сравниваются ранги разных систем, а не несопоставимые сырые оценки сходства и BM25.
        /// </summary>
        public static List<int> Combine(
            List<int> vectorResults,
            List<int> textResults,
            int topK)
        {
            const double k = 60.0;

            const double vectorWeight = 0.6;
            const double textWeight = 0.4;

            var scores =
                new Dictionary<int, double>();

            for (int i = 0;
                 i < vectorResults.Count;
                 i++)
            {
                int id = vectorResults[i];

                double score =
                    vectorWeight / (k + i + 1);

                scores.TryGetValue(
                    id, out double current);

                scores[id] = current + score;
            }

            for (int i = 0;
                 i < textResults.Count;
                 i++)
            {
                int id = textResults[i];

                double score =
                    textWeight / (k + i + 1);

                scores.TryGetValue(
                    id, out double current);

                scores[id] = current + score;
            }

            return scores
                .OrderByDescending(x => x.Value)
                .Take(topK)
                .Select(x => x.Key)
                .ToList();
        }
    }
}
