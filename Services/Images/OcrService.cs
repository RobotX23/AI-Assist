
using System;
using System.IO;
using Tesseract;

namespace WpfApp1
{
    /// <summary>
    /// Обёртка над нативным Tesseract для чтения русского и английского текста на изображениях.
    /// Экземпляр содержит нативный движок, поэтому должен освобождаться через using или Dispose.
    /// </summary>
    public sealed class OcrService : IDisposable
    {
        private readonly TesseractEngine engine;

        /// <summary>
        /// Проверяет оба файла traineddata рядом с приложением и создаёт LSTM-движок rus+eng.
        /// </summary>
        public OcrService()
        {
            string tessdataPath = Path.Combine(
                AppContext.BaseDirectory,
                "tessdata");

            if (!Directory.Exists(tessdataPath))
            {
                throw new DirectoryNotFoundException(
                    "Папка tessdata не найдена:\n" +
                    tessdataPath);
            }

            foreach (string language in
                     new[] { "rus", "eng" })
            {
                string path = Path.Combine(
                    tessdataPath,
                    language + ".traineddata");

                if (!File.Exists(path))
                {
                    throw new FileNotFoundException(
                        "Языковая модель OCR не найдена.",
                        path);
                }
            }

            engine = new TesseractEngine(
                tessdataPath,
                "rus+eng",
                EngineMode.LstmOnly);
        }

        /// <summary>
        /// Распознаёт разреженный текст изображения. Результат может содержать ошибки и не является описанием рисунка.
        /// </summary>
        public string Recognize(string imagePath)
        {
            if (!File.Exists(imagePath))
            {
                throw new FileNotFoundException(
                    "Изображение не найдено.",
                    imagePath);
            }

            using var image =
                Pix.LoadFromFile(imagePath);

            using var page = engine.Process(
                image,
                PageSegMode.SparseText);

            return page.GetText().Trim();
        }

        /// <summary>
        /// Освобождает нативную память Tesseract после обработки документа.
        /// </summary>
        public void Dispose()
        {
            engine.Dispose();
        }
    }
}
