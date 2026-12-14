
using System;
using System.IO;
using System.Text.RegularExpressions;

namespace WpfApp1
{
    /// <summary>
    /// Последний фильтр Markdown-картинок перед отображением: разрешает существующие файлы knowledge.local.
    /// Проверяет адрес и имя файла; смысловую релевантность изображения вопросу не определяет.
    /// </summary>
    public static class ImageValidationService
    {
        /// <summary>
        /// Удаляет внешние и некорректные ссылки, вложенные пути, закодированные имена и ссылки на отсутствующие файлы.
        /// </summary>
        public static string Validate(string markdown)
        {
            return Regex.Replace(
                markdown,
                @"!\[([^\]]*)\]\(([^)\r\n]*)\)",
                match =>
                {
                    string url =
                        match.Groups[2].Value.Trim();

                    const string prefix =
                        "https://knowledge.local/";

                    if (!url.StartsWith(
                        prefix,
                        StringComparison.OrdinalIgnoreCase))
                    {
                        return "";
                    }

                    string fileName =
                        url.Substring(prefix.Length);

                    if (string.IsNullOrWhiteSpace(fileName) ||
                        fileName.Contains("/") ||
                        fileName.Contains("\\") ||
                        fileName.Contains("%") ||
                        fileName.Contains("?") ||
                        fileName.Contains("#") ||
                        fileName.Contains("..") ||
                        fileName.IndexOfAny(
                            Path.GetInvalidFileNameChars()) >= 0)
                    {
                        return "";
                    }

                    string path = Path.Combine(
                        AppPaths.ImagesPath,
                        fileName);

                    return File.Exists(path)
                        ? match.Value
                        : "";
                });
        }
    }
}
