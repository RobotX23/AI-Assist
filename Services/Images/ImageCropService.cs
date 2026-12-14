
using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using OpenCvSharp;

namespace WpfApp1
{
    /// <summary>
    /// Выделяет крупные графические области отрендеренной PDF-страницы средствами OpenCV.
    /// Использует геометрию контуров, а не смысл вопроса или визуальную нейросеть; возможны ошибки на сложной вёрстке.
    /// </summary>
    public static class ImageCropService
    {
        /// <summary>
        /// Преобразует страницу в бинарную маску, объединяет соседние линии и отбирает до трёх крупных областей.
        /// Возвращает имена PNG по убыванию площади; соответствие каждой области вопросу здесь не оценивается.
        /// </summary>
        public static List<string> ExtractFigures(
            string imagePath)
        {
            var result = new List<string>();

            if (!File.Exists(imagePath))
            {
                throw new FileNotFoundException(
                    "Изображение не найдено.",
                    imagePath);
            }

            Directory.CreateDirectory(
                AppPaths.ImagesPath);

            byte[] bytes =
                File.ReadAllBytes(imagePath);

            using var source = Cv2.ImDecode(
                bytes,
                ImreadModes.Color);

            if (source.Empty())
            {
                throw new Exception(
                    "Не удалось открыть изображение.");
            }

            using var gray = new Mat();

            Cv2.CvtColor(
                source,
                gray,
                ColorConversionCodes.BGR2GRAY);

            using var binary = new Mat();

            Cv2.Threshold(
                gray,
                binary,
                0,
                255,
                ThresholdTypes.BinaryInv |
                ThresholdTypes.Otsu);

            // Объединяем близкие линии схемы.
            using var kernel =
                Cv2.GetStructuringElement(
                    MorphShapes.Rect,
                    new Size(15, 15));

            using var connected = new Mat();

            Cv2.Dilate(
                binary,
                connected,
                kernel);

            // Находим контуры объектов.
            Cv2.FindContours(
                connected,
                out Point[][] contours,
                out HierarchyIndex[] hierarchy,
                RetrievalModes.External,
                ContourApproximationModes.ApproxSimple);

            double pageArea =
                (double)source.Width *
                source.Height;

            var candidates = new List<Rect>();

            foreach (var contour in contours)
            {
                Rect rect =
                    Cv2.BoundingRect(contour);

                double area =
                    (double)rect.Width *
                    rect.Height;

                // Исключаем небольшие объекты.
                if (rect.Width < 200 ||
                    rect.Height < 180)
                {
                    continue;
                }

                // Исключаем мелкие элементы страницы.
                if (area < pageArea * 0.025)
                {
                    continue;
                }

                // Исключаем почти целую страницу.
                if (area > pageArea * 0.85)
                {
                    continue;
                }

                double ratio =
                    (double)rect.Width /
                    rect.Height;

                // Исключаем длинные строки текста.
                if (ratio > 5.0)
                {
                    continue;
                }

                candidates.Add(rect);
            }

            var selected = candidates
                .OrderByDescending(r =>
                    (double)r.Width * r.Height)
                .Take(3)
                .ToList();

            int number = 1;

            foreach (Rect rect in selected)
            {
                // Добавляем поля вокруг рисунка.
                int padding = 25;

                int x = Math.Max(
                    0,
                    rect.X - padding);

                int y = Math.Max(
                    0,
                    rect.Y - padding);

                int right = Math.Min(
                    source.Width,
                    rect.Right + padding);

                int bottom = Math.Min(
                    source.Height,
                    rect.Bottom + padding);

                var cropRect = new Rect(
                    x,
                    y,
                    right - x,
                    bottom - y);

                using var cropped =
                    new Mat(source, cropRect);

                string fileName =
                    Path.GetFileNameWithoutExtension(
                        imagePath) +
                    $"_figure{number}.png";

                string outputPath = Path.Combine(
                    AppPaths.ImagesPath,
                    fileName);

                // Сохраняем изображение.
                Cv2.ImEncode(
                    ".png",
                    cropped,
                    out byte[] encoded);

                File.WriteAllBytes(
                    outputPath,
                    encoded);

                result.Add(fileName);

                number++;
            }

            return result;
        }
    }
}
