
namespace WpfApp1
{
    /// <summary>
    /// Один поисковый фрагмент: относительное имя документа, текст и эмбеддинг BGE-M3.
    /// </summary>
    public class KnowledgeDocument
    {
        /// <summary>
        /// Относительный путь документа внутри рабочей папки Knowledge.
        /// </summary>
        public string Name { get; set; } = "";

        /// <summary>
        /// Текст фрагмента вместе с маркерами источников; маркеры убираются перед вычислением эмбеддинга.
        /// </summary>
        public string Content { get; set; } = "";

        /// <summary>
        /// Числовое представление смысла текста; размерность должна совпадать с вектором вопроса.
        /// </summary>
        public float[] Embedding { get; set; }
            = System.Array.Empty<float>();
    }
}
