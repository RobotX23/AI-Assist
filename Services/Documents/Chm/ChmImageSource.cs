using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace WpfApp1;

/// <summary>
/// Метаданные одной CHM-иллюстрации, сериализуемые в служебную метку фрагмента.
/// Содержит относительный путь документа, раздел и имя созданного PNG; сама картинка в SQLite не записывается.
/// </summary>
public sealed class ChmImageSource
{
    /// <summary>
    /// Относительный путь исходного CHM внутри Knowledge.
    /// </summary>
    public string DocumentPath { get; set; } = "";
    /// <summary>
    /// Внутренний путь HTML-раздела в CHM.
    /// </summary>
    public string TopicPath { get; set; } = "";
    /// <summary>
    /// Читаемый заголовок раздела для ответа и подписи источника.
    /// </summary>
    public string TopicTitle { get; set; } = "";
    /// <summary>
    /// Безопасное имя локального PNG с префиксом владельца и хешем ресурса.
    /// </summary>
    public string ImageFileName { get; set; } = "";
    /// <summary>
    /// Подпись из alt, title, figcaption либо заголовка раздела; это не результат распознавания пикселей.
    /// </summary>
    public string Caption { get; set; } = "";

    internal const string Pattern = @"\[\[CHM:([A-Za-z0-9+/=]+)\]\]";

    /// <summary>
    /// Упаковывает JSON в Base64 для хранения метаданных внутри текстового фрагмента.
    /// Такой формат не является шифрованием и должен проверяться после чтения.
    /// </summary>
    internal string ToMarker() => "[[CHM:" + Convert.ToBase64String(
        JsonSerializer.SerializeToUtf8Bytes(this)) + "]]";

    /// <summary>
    /// Ограничивает размер метки, разбирает JSON и проверяет обязательные поля и формат имени PNG.
    /// Ошибочная метка игнорируется; принадлежность пути рабочему каталогу проверяется позже при вложении.
    /// </summary>
    internal static ChmImageSource? Parse(string encoded)
    {
        if (encoded.Length > 16_384) return null;
        try
        {
            var value = JsonSerializer.Deserialize<ChmImageSource>(Convert.FromBase64String(encoded));
            if (value == null || string.IsNullOrWhiteSpace(value.DocumentPath) ||
                !Path.GetExtension(value.DocumentPath).Equals(".chm", StringComparison.OrdinalIgnoreCase) ||
                !ChmArchive.TryNormalizePath(value.TopicPath ?? "", out _) ||
                value.TopicTitle is null || value.Caption is null ||
                value.TopicTitle.Length > 300 || value.Caption.Length > 400 ||
                !Regex.IsMatch(value.ImageFileName ?? "", @"^chm_[a-f0-9]{24}_[a-f0-9]{24}\.png$"))
                return null;
            return value;
        }
        catch (Exception ex) when (ex is FormatException or JsonException or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>
    /// Удаляет PDF- и CHM-метки перед полнотекстовой индексацией и вычислением эмбеддингов.
    /// Служебные идентификаторы и Base64 не должны влиять на семантическую релевантность.
    /// </summary>
    internal static string StripMarkers(string text) => Regex.Replace(
        text, @"\[\[PDF:[A-Za-z0-9+/=]+:\d+\]\]|" + Pattern, "");
}
