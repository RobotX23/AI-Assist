
using System;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using System.Security.Cryptography;
using Windows.Data.Pdf;
using Windows.Storage;
using Windows.Storage.Streams;
using Windows.Graphics.Imaging;

namespace WpfApp1
{
    /// <summary>
    /// Рендерит выбранную PDF-страницу средствами Windows.Data.Pdf и кеширует результат в PNG.
    /// </summary>
    public static class PdfRenderService
    {
        /// <summary>
        /// Возвращает имя локального изображения страницы, нумерация страницы начинается с единицы.
        /// Ключ кеша учитывает полный путь, размер и время изменения PDF; это не хеш содержимого документа.
        /// Запись идёт через временный файл, чтобы при ошибке не оставить незавершённый PNG.
        /// </summary>
        public static async Task<string> RenderPageAsync(
            string pdfPath,
            int pageNumber)
        {
            if (!File.Exists(pdfPath))
            {
                throw new FileNotFoundException(
                    "PDF-документ не найден.",
                    pdfPath);
            }

            Directory.CreateDirectory(
                AppPaths.ImagesPath);

            var fileInfo = new FileInfo(pdfPath);

            string identity =
                Path.GetFullPath(pdfPath) + "|" +
                fileInfo.Length + "|" +
                fileInfo.LastWriteTimeUtc.Ticks;

            string documentId = Convert.ToHexString(
                SHA256.HashData(
                    Encoding.UTF8.GetBytes(identity)))
                .Substring(0, 24)
                .ToLowerInvariant();

            string fileName =
                $"page_{documentId}_p{pageNumber}.png";

            string imagePath = Path.Combine(
                AppPaths.ImagesPath,
                fileName);

            // Используем готовое изображение.
            if (File.Exists(imagePath) &&
                new FileInfo(imagePath).Length > 0)
            {
                return fileName;
            }

            StorageFile file =
                await StorageFile.GetFileFromPathAsync(
                    Path.GetFullPath(pdfPath));

            PdfDocument document =
                await PdfDocument.LoadFromFileAsync(file);

            if (pageNumber < 1 ||
                pageNumber > document.PageCount)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(pageNumber));
            }

            using PdfPage page = document.GetPage(
                (uint)(pageNumber - 1));

            using var stream =
                new InMemoryRandomAccessStream();

            var options = new PdfPageRenderOptions
            {
                DestinationWidth = 1600,
                BitmapEncoderId =
                    BitmapEncoder.PngEncoderId
            };

            await page.RenderToStreamAsync(
                stream,
                options);

            stream.Seek(0);

            string tempPath = imagePath +
                "." + Guid.NewGuid() + ".tmp";

            try
            {
                using (var reader = new DataReader(
                    stream.GetInputStreamAt(0)))
                {
                    uint size = checked((uint)stream.Size);

                    uint loaded =
                        await reader.LoadAsync(size);

                    if (loaded != size)
                    {
                        throw new IOException(
                            "Не удалось прочитать изображение.");
                    }

                    byte[] bytes =
                        new byte[checked((int)size)];

                    reader.ReadBytes(bytes);

                    await File.WriteAllBytesAsync(
                        tempPath,
                        bytes);
                }

                File.Move(tempPath, imagePath, true);
            }
            finally
            {
                if (File.Exists(tempPath))
                {
                    File.Delete(tempPath);
                }
            }

            return fileName;
        }
    }
}
