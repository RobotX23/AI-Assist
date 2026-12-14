
namespace WpfApp1
{
    /// <summary>
    /// Сохраняемая в JSON конфигурация. Здесь заданы значения по умолчанию для новой установки;
    /// проверку допустимых диапазонов выполняет SettingsService, а реальные значения могут отличаться в settings.json.
    /// </summary>
    public class AppSettings
    {
        // Оборудование

        /// <summary>
        /// Разрешает выгрузку слоёв Qwen на GPU. BGE-M3 в текущей реализации всегда работает на CPU.
        /// </summary>
        public bool UseGpu { get; set; } = true;

        /// <summary>
        /// Имя устройства llama.cpp, например Vulkan0. Это строка настройки, автоматического выбора адаптера пока нет.
        /// </summary>
        public string GpuDevice { get; set; }
            = "Vulkan0";

        /// <summary>
        /// Запрашиваемое число GPU-слоёв Qwen; рост значения увеличивает потребление видеопамяти.
        /// </summary>
        public int GpuLayers { get; set; } = 20;

        /// <summary>
        /// Ёмкость контекста Qwen в токенах: инструкции, найденный текст, вопрос и ответ должны помещаться вместе.
        /// </summary>
        public int ContextSize { get; set; } = 4096;

        /// <summary>
        /// Размер логического пакета обработки входных токенов; влияет на скорость и память.
        /// </summary>
        public int BatchSize { get; set; } = 512;

        /// <summary>
        /// Размер физического микропакета; не должен превышать BatchSize.
        /// </summary>
        public int MicroBatchSize { get; set; } = 256;

        // Генерация ответов

        /// <summary>
        /// Верхняя граница длины генерируемого ответа; это часть контекста, а не дополнительные токены сверх него.
        /// </summary>
        public int MaxTokens { get; set; } = 1024;

        /// <summary>
        /// Степень случайности генерации: небольшое значение уменьшает вариативность ответов по документации.
        /// </summary>
        public double Temperature { get; set; } = 0.1;

        /// <summary>
        /// Общий таймер запроса в главном окне; фактическая скорость отмены зависит от текущей операции.
        /// </summary>
        public int TimeoutMinutes { get; set; } = 5;

        // Семантический поиск

        /// <summary>
        /// Минимальное косинусное сходство для векторных кандидатов. Полнотекстовый поиск имеет отдельный путь отбора.
        /// </summary>
        public double SimilarityThreshold
        {
            get;
            set;
        } = 0.45;

        /// <summary>
        /// Максимальное число фрагментов в контексте ответа, а не количество документов или иллюстраций.
        /// </summary>
        public int TopK { get; set; } = 2;
    }
}
