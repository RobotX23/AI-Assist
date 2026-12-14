using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;

namespace WpfApp1;

/// <summary>
/// Читает потоки CHM через системный COM-компонент Windows ITStorage.
/// HTML не открывается в браузере, а внутренние пути архива не используются как пути записи файлов.
/// </summary>
internal sealed class ChmArchive : IDisposable
{
    // Режим STGM_READ | STGM_SHARE_DENY_WRITE: чтение с запретом параллельной записи в архив.
    private const int ReadOnly = 0x20; // Числовые значения определены контрактом Windows COM.
    private readonly object factory;
    private readonly IStorage storage;
    private readonly Dictionary<string, string> entries = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Нормализованные пути ресурсов внутри архива; обращения к ним не создают файлы на диске.
    /// </summary>
    public IReadOnlyCollection<string> Paths => entries.Keys;

    /// <summary>
    /// Проверяет сигнатуру ITSF, открывает архив только для чтения и перечисляет его ресурсы.
    /// Экземпляр следует использовать и освобождать в том же рабочем потоке, где он был создан.
    /// </summary>
    public ChmArchive(string path)
    {
        using (var input = File.OpenRead(path))
        {
            Span<byte> signature = stackalloc byte[4];
            if (input.Read(signature) != 4 || !signature.SequenceEqual("ITSF"u8))
                throw new InvalidDataException("Файл не является справкой CHM.");
        }

        factory = Activator.CreateInstance(Type.GetTypeFromCLSID(
            new Guid("5D02926A-212E-11D0-9DF9-00A0C922E6EC"), true)!)!;
        try
        {
            ((IITStorage)factory).StgOpenStorage(Path.GetFullPath(path), null,
                ReadOnly, IntPtr.Zero, 0, out storage);
            Enumerate(storage, "", 0);
        }
        catch
        {
            if (storage != null) Marshal.ReleaseComObject(storage);
            Marshal.ReleaseComObject(factory);
            throw;
        }
    }

    /// <summary>
    /// Рекурсивно обходит хранилища COM, сохраняя исходное имя потока для последующего чтения.
    /// Пределы глубины и числа элементов ограничивают обработку некорректных или чрезмерно сложных архивов.
    /// </summary>
    private void Enumerate(IStorage parent, string prefix, int depth)
    {
        if (depth > 32) throw new InvalidDataException("Слишком глубокая структура CHM.");
        parent.EnumElements(0, IntPtr.Zero, 0, out var iterator);
        try
        {
            var item = new STATSTG[1];
            while (true)
            {
                int hr = iterator.Next(1, item, out int fetched);
                Marshal.ThrowExceptionForHR(hr);
                if (fetched == 0) break;
                string path = prefix + item[0].pwcsName;
                if (item[0].type == 1)
                {
                    parent.OpenStorage(item[0].pwcsName, null, ReadOnly,
                        IntPtr.Zero, 0, out var child);
                    try { Enumerate(child, path.TrimEnd('/') + "/", depth + 1); }
                    finally { Marshal.ReleaseComObject(child); }
                }
                else if (item[0].type == 2 && TryNormalizePath(path, out string normalized))
                {
                    if (entries.Count >= 100_000)
                        throw new InvalidDataException("В CHM слишком много файлов.");
                    entries.TryAdd(normalized, path);
                }
            }
        }
        finally { Marshal.ReleaseComObject(iterator); }
    }

    /// <summary>
    /// Читает известный ресурс из архива, предварительно проверив размер, и проверяет полноту чтения.
    /// Буфер счётчика байтов и COM-поток освобождаются даже при исключении.
    /// </summary>
    public byte[] Read(string path, int maxBytes = 20 * 1024 * 1024)
    {
        if (!TryNormalizePath(path, out string normalized) ||
            !entries.TryGetValue(normalized, out string? original))
            throw new FileNotFoundException("Ресурс CHM не найден.", path);

        storage.OpenStream(original, IntPtr.Zero, ReadOnly, 0, out var stream);
        try
        {
            stream.Stat(out var stat, 1);
            if (stat.cbSize < 0 || stat.cbSize > maxBytes)
                throw new InvalidDataException("Ресурс CHM превышает допустимый размер.");
            var bytes = new byte[(int)stat.cbSize];
            IntPtr readCount = Marshal.AllocCoTaskMem(sizeof(int));
            try
            {
                stream.Read(bytes, bytes.Length, readCount);
                if (Marshal.ReadInt32(readCount) != bytes.Length)
                    throw new EndOfStreamException("Ресурс CHM прочитан не полностью.");
            }
            finally { Marshal.FreeCoTaskMem(readCount); }
            return bytes;
        }
        finally { Marshal.ReleaseComObject(stream); }
    }

    /// <summary>
    /// Разрешает src относительно HTML-раздела, убирая параметры URL и декодируя процентные последовательности.
    /// Внешние схемы и выход за корень CHM отклоняются; сетевых запросов здесь нет.
    /// </summary>
    internal static bool TryResolvePath(string topicPath, string reference, out string path)
    {
        path = "";
        reference = System.Net.WebUtility.HtmlDecode(reference).Trim();
        if (reference.Length == 0 || reference.StartsWith("//") || reference.Contains(':'))
            return false;
        reference = reference.Split('?', '#')[0];
        try { reference = Uri.UnescapeDataString(reference); }
        catch (UriFormatException) { return false; }
        string directory = topicPath.Contains('/') ? topicPath[..(topicPath.LastIndexOf('/') + 1)] : "";
        return TryNormalizePath(reference.StartsWith('/') ? reference : directory + reference, out path);
    }

    /// <summary>
    /// Приводит разделители и компоненты . и .. к пути внутри архива.
    /// Если .. выходит выше корня или путь содержит запрещённые признаки, возвращает false.
    /// </summary>
    internal static bool TryNormalizePath(string value, out string path)
    {
        path = "";
        if (value.Contains(':') || value.Contains('\0')) return false;
        var parts = new List<string>();
        foreach (string part in value.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (part == ".") continue;
            if (part == "..")
            {
                if (parts.Count == 0) return false;
                parts.RemoveAt(parts.Count - 1);
            }
            else parts.Add(part);
        }
        path = string.Join('/', parts);
        return path.Length > 0;
    }

    /// <summary>
    /// Освобождает оба COM-объекта; после этого чтение ресурсов данным экземпляром недопустимо.
    /// </summary>
    public void Dispose()
    {
        Marshal.ReleaseComObject(storage);
        Marshal.ReleaseComObject(factory);
    }

    // Порядок методов ниже соответствует нативной таблице COM. Даже неиспользуемые
    // предшествующие методы нельзя удалять: иначе вызов попадёт в другой слот интерфейса.
    [ComImport, Guid("88CC31DE-27AB-11D0-9DF9-00A0C922E6EC"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IITStorage
    {
        void StgCreateDocfile([MarshalAs(UnmanagedType.LPWStr)] string name, int mode, int reserved, out IStorage result);
        void StgCreateDocfileOnILockBytes(IntPtr lockBytes, int mode, int reserved, out IStorage result);
        [PreserveSig] int StgIsStorageFile([MarshalAs(UnmanagedType.LPWStr)] string name);
        [PreserveSig] int StgIsStorageILockBytes(IntPtr lockBytes);
        void StgOpenStorage([MarshalAs(UnmanagedType.LPWStr)] string name, IStorage? priority,
            int mode, IntPtr exclude, int reserved, out IStorage result);
    }

    [ComImport, Guid("0000000B-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IStorage
    {
        void CreateStream([MarshalAs(UnmanagedType.LPWStr)] string name, int mode, int reserved1, int reserved2, out IStream stream);
        void OpenStream([MarshalAs(UnmanagedType.LPWStr)] string name, IntPtr reserved1, int mode, int reserved2, out IStream stream);
        void CreateStorage([MarshalAs(UnmanagedType.LPWStr)] string name, int mode, int reserved1, int reserved2, out IStorage storage);
        void OpenStorage([MarshalAs(UnmanagedType.LPWStr)] string name, IStorage? priority, int mode, IntPtr exclude, int reserved, out IStorage storage);
        void CopyTo(int count, IntPtr excludedInterfaces, IntPtr excludedNames, IStorage destination);
        void MoveElementTo([MarshalAs(UnmanagedType.LPWStr)] string name, IStorage destination,
            [MarshalAs(UnmanagedType.LPWStr)] string newName, int flags);
        void Commit(int flags);
        void Revert();
        void EnumElements(int reserved1, IntPtr reserved2, int reserved3, out IEnumSTATSTG iterator);
    }

    [ComImport, Guid("0000000D-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IEnumSTATSTG
    {
        [PreserveSig]
        int Next(int count, [Out, MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 0)] STATSTG[] items, out int fetched);
    }
}
