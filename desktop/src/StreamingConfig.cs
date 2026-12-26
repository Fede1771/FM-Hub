using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Xml;

namespace FmGraphicsStudio;

public readonly record struct ConfigStamp(bool Exists, long Length, string Hash)
{
    public static ConfigStamp Missing => new(false, 0, "");
    public static ConfigStamp FromBytes(byte[]? bytes) => bytes is null ? Missing
        : new(true, bytes.Length, Convert.ToHexString(SHA256.HashData(bytes)));
    public static ConfigStamp Capture(string path, CancellationToken token = default)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            return FromStream(stream, token);
        }
        catch (FileNotFoundException) { return Missing; }
    }
    internal static ConfigStamp FromStream(Stream stream, CancellationToken token)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[64 * 1024];
        int count;
        while ((count = stream.Read(buffer)) > 0) { token.ThrowIfCancellationRequested(); hash.AppendData(buffer, 0, count); }
        token.ThrowIfCancellationRequested();
        return new(true, stream.Length, Convert.ToHexString(hash.GetHashAndReset()));
    }
}

public readonly record struct MappingRecord(string Source, string Target, string? OriginalTarget, bool Included, bool ValidId)
{
    public static MappingRecord FromRow(GraphicRow row) => new(row.Source, row.Target, row.OriginalTarget,
        row.Included, MappingEngine.IsValidId(row.ResourceId));
}

public sealed record ExistingConfigState(ConfigStamp Stamp,
    Dictionary<string, (string ResourceId, Preset Preset)> Mappings, string? Error);

// Production saves never construct a full XML tree or a full XML string.
public static class StreamingConfig
{
    private static XmlReaderSettings ReaderSettings => new() { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null };
    private static XmlWriterSettings WriterSettings => new() { OmitXmlDeclaration = true, Indent = true,
        NewLineChars = "\r\n", Encoding = new UTF8Encoding(false), CloseOutput = false };

    public static ExistingConfigState ReadExisting(string path, CancellationToken token = default)
    {
        var mappings = new Dictionary<string, (string, Preset)>(StringComparer.OrdinalIgnoreCase);
        FileStream stream;
        try { stream = new(path, FileMode.Open, FileAccess.Read, FileShare.Read); }
        catch (FileNotFoundException) { return new(ConfigStamp.Missing, mappings, null); }
        using (stream)
        {
            var stamp = ConfigStamp.FromStream(stream, token);
            stream.Position = 0;
            try
            {
                using var reader = XmlReader.Create(stream, ReaderSettings);
                var maps = 0;
                var insideMaps = false;
                var root = false;
                while (reader.Read())
                {
                    token.ThrowIfCancellationRequested();
                    if (reader.NodeType == XmlNodeType.Element && reader.Depth == 0)
                    { RequireRoot(reader); root = true; }
                    if (reader.NodeType == XmlNodeType.Element && reader.Depth == 1 && reader.Name == "list" && reader.NamespaceURI.Length == 0 && reader.GetAttribute("id") == "maps")
                    {
                        if (++maps > 1) throw new InvalidDataException("El XML contiene más de una lista maps.");
                        insideMaps = !reader.IsEmptyElement;
                    }
                    else if (insideMaps && reader.NodeType == XmlNodeType.EndElement && reader.Depth == 1) insideMaps = false;
                    else if (insideMaps && reader.NodeType == XmlNodeType.Element && reader.Depth == 2 && reader.Name == "record" && reader.NamespaceURI.Length == 0)
                    {
                        var source = reader.GetAttribute("from");
                        var target = reader.GetAttribute("to");
                        if (string.IsNullOrWhiteSpace(source) || string.IsNullOrWhiteSpace(target)) continue;
                        var match = Presets.TryMatchTarget(target);
                        if (match.HasValue) mappings[source.Replace('\\', '/')] = (match.Value.ResourceId, match.Value.Preset);
                    }
                }
                if (!root) throw new InvalidDataException("El config no contiene un record raíz.");
                return new(stamp, mappings, null);
            }
            catch (Exception ex) when (ex is XmlException or InvalidDataException)
            { return new(stamp, new(StringComparer.OrdinalIgnoreCase), "No se pudo leer el config existente: " + ex.Message); }
        }
    }

    private sealed class PairComparer : IEqualityComparer<(string Source, string Target)>
    {
        public bool Equals((string Source, string Target) x, (string Source, string Target) y) =>
            StringComparer.OrdinalIgnoreCase.Equals(x.Source, y.Source) && StringComparer.OrdinalIgnoreCase.Equals(x.Target, y.Target);
        public int GetHashCode((string Source, string Target) pair) => HashCode.Combine(
            StringComparer.OrdinalIgnoreCase.GetHashCode(pair.Source), StringComparer.OrdinalIgnoreCase.GetHashCode(pair.Target));
    }
    private sealed record Prepared(HashSet<string> Targets, HashSet<(string Source, string Target)> Imported, int Selected);

    private static Prepared Prepare(IReadOnlyList<MappingRecord> rows, CancellationToken token, IProgress<PackProgress>? progress)
    {
        var sources = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var targets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var imported = new HashSet<(string, string)>(new PairComparer());
        for (var i = 0; i < rows.Count; i++)
        {
            token.ThrowIfCancellationRequested();
            var row = rows[i];
            if (row.OriginalTarget is not null) imported.Add((row.Source, row.OriginalTarget));
            if (row.Included)
            {
                if (!row.ValidId || MappingEngine.IsFaceIconTarget(row.Target))
                    throw new InvalidOperationException("Corregí los IDs de las imágenes seleccionadas antes de generar.");
                if (!sources.Add(row.Source) || !targets.Add(row.Target))
                    throw new InvalidOperationException("Corregí los destinos o nombres base duplicados antes de generar.");
            }
            if ((i + 1) % MappingEngine.BatchSize == 0 || i + 1 == rows.Count)
                progress?.Report(new("Validando", i + 1, rows.Count));
        }
        if (targets.Count == 0) throw new InvalidOperationException("Elegí al menos una imagen.");
        return new(targets, imported, targets.Count);
    }

    public static string? Save(string root, IReadOnlyList<MappingRecord> rows, bool merge, ConfigStamp expected,
        CancellationToken token = default, IProgress<PackProgress>? progress = null)
    {
        var path = Path.Combine(root, "config.xml");
        var prepared = Prepare(rows, token, progress);
        if (ConfigStamp.Capture(path, token) != expected) throw Changed();
        var temp = Path.Combine(root, ".fmgs-" + Guid.NewGuid().ToString("N") + ".tmp");
        string? backup = null;
        try
        {
            int records;
            using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 64 * 1024))
            {
                using (var writer = XmlWriter.Create(output, WriterSettings))
                {
                    if (merge && expected.Exists)
                    {
                        using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
                        if (ConfigStamp.FromStream(input, token) != expected) throw Changed();
                        input.Position = 0;
                        using var reader = XmlReader.Create(input, ReaderSettings);
                        records = Write(writer, rows, prepared, reader, token, progress);
                    }
                    else records = Write(writer, rows, prepared, null, token, progress);
                }
                output.Flush(flushToDisk: true);
            }
            Verify(temp, records, token);
            token.ThrowIfCancellationRequested();
            if (ConfigStamp.Capture(path, token) != expected) throw Changed();
            token.ThrowIfCancellationRequested();
            if (!expected.Exists) File.Move(temp, path);
            else
            {
                backup = path + ".bak-" + DateTime.Now.ToString("yyyyMMdd-HHmmss-fffffff");
                File.Replace(temp, path, backup);
                PruneBackups(path, keep: 10);
            }
            return backup;
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    private static void PruneBackups(string configPath, int keep)
    {
        try
        {
            var dir = Path.GetDirectoryName(configPath);
            if (string.IsNullOrEmpty(dir)) return;
            var prefix = Path.GetFileName(configPath) + ".bak-";
            var old = new DirectoryInfo(dir)
                .GetFiles(prefix + "*")
                .OrderByDescending(f => f.LastWriteTimeUtc)
                .Skip(keep);
            foreach (var file in old)
            {
                try { file.Delete(); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    public static string Preview(string path, IReadOnlyList<MappingRecord> rows, bool merge, ConfigStamp expected,
        CancellationToken token = default)
    {
        var prepared = Prepare(rows, token, null);
        var text = new StringBuilder();
        using var writer = XmlWriter.Create(text, WriterSettings);
        if (merge && expected.Exists)
        {
            using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (ConfigStamp.FromStream(input, token) != expected) throw Changed();
            input.Position = 0;
            using var reader = XmlReader.Create(input, ReaderSettings);
            Write(writer, rows, prepared, reader, token, null, 200);
        }
        else Write(writer, rows, prepared, null, token, null, 200);
        writer.Flush();
        return text.ToString();
    }

    private static IOException Changed() => new("config.xml cambió desde la carga. Volvé a cargar la carpeta antes de guardar.");
    private static void RequireRoot(XmlReader reader)
    {
        if (reader.Name != "record" || reader.NamespaceURI.Length != 0)
            throw new InvalidDataException("El XML no tiene la raíz <record> de un config de Football Manager.");
    }
    private static bool Formatting(XmlReader reader) => reader.NodeType is XmlNodeType.Whitespace or XmlNodeType.SignificantWhitespace
        || reader.NodeType == XmlNodeType.Text && string.IsNullOrWhiteSpace(reader.Value);
    private static void Start(XmlWriter writer, XmlReader reader)
    {
        writer.WriteStartElement(reader.Prefix, reader.LocalName, reader.NamespaceURI);
        writer.WriteAttributes(reader, true);
    }

    private static int Write(XmlWriter writer, IReadOnlyList<MappingRecord> rows, Prepared prepared, XmlReader? reader,
        CancellationToken token, IProgress<PackProgress>? progress, int limit = int.MaxValue)
    {
        var records = 0;
        var displayed = 0;
        void AppendRows()
        {
            var processed = 0;
            foreach (var row in rows)
            {
                token.ThrowIfCancellationRequested();
                if (!row.Included) continue;
                records++;
                if (displayed++ < limit)
                {
                    writer.WriteStartElement("record");
                    writer.WriteAttributeString("from", row.Source);
                    writer.WriteAttributeString("to", row.Target);
                    writer.WriteEndElement();
                }
                if (++processed % MappingEngine.BatchSize == 0 || processed == prepared.Selected)
                {
                    writer.Flush();
                    progress?.Report(new("Escribiendo", processed, prepared.Selected));
                }
            }
            if (records > limit) writer.WriteComment($" Vista previa: {limit:N0} de {records:N0} mapeos. Al guardar se incluyen todos. ");
        }
        void NewMaps()
        {
            writer.WriteStartElement("list"); writer.WriteAttributeString("id", "maps");
            AppendRows(); writer.WriteEndElement();
        }
        if (reader is null)
        {
            writer.WriteStartElement("record");
            writer.WriteComment(" Generated by FM Hub ");
            foreach (var id in new[] { "preload", "amap" })
            {
                writer.WriteStartElement("boolean"); writer.WriteAttributeString("id", id);
                writer.WriteAttributeString("value", "false"); writer.WriteEndElement();
            }
            NewMaps(); writer.WriteEndElement();
            return records;
        }
        var sawRoot = false;
        var sawMaps = false;
        reader.Read();
        while (!reader.EOF)
        {
            token.ThrowIfCancellationRequested();
            if (reader.NodeType == XmlNodeType.XmlDeclaration) { reader.Read(); continue; }
            if (reader.NodeType == XmlNodeType.Element && reader.Depth == 0)
            {
                RequireRoot(reader); sawRoot = true; Start(writer, reader);
                if (reader.IsEmptyElement) { NewMaps(); writer.WriteEndElement(); }
                reader.Read(); continue;
            }
            if (reader.NodeType == XmlNodeType.EndElement && reader.Depth == 0)
            {
                if (!sawMaps) NewMaps();
                writer.WriteEndElement(); reader.Read(); continue;
            }
            if (reader.NodeType == XmlNodeType.Element && reader.Depth == 1 && reader.Name == "list" && reader.NamespaceURI.Length == 0 && reader.GetAttribute("id") == "maps")
            {
                if (sawMaps) throw new InvalidDataException("El XML contiene más de una lista maps.");
                sawMaps = true;
                Start(writer, reader);
                if (!reader.IsEmptyElement)
                {
                    reader.Read();
                    while (!(reader.NodeType == XmlNodeType.EndElement && reader.Depth == 1))
                    {
                        token.ThrowIfCancellationRequested();
                        if (reader.EOF) throw new InvalidDataException("Lista maps incompleta.");
                        if (Formatting(reader)) { reader.Read(); continue; }
                        if (reader.NodeType == XmlNodeType.Element && reader.Depth == 2 && reader.Name == "record" && reader.NamespaceURI.Length == 0)
                        {
                            var source = (reader.GetAttribute("from") ?? "").Replace('\\', '/');
                            var target = reader.GetAttribute("to") ?? "";
                            if (MappingEngine.IsFaceIconTarget(target) || prepared.Targets.Contains(target) || prepared.Imported.Contains((source, target)))
                            { reader.Skip(); continue; }
                            records++;
                            if (displayed++ >= limit) { reader.Skip(); continue; }
                        }
                        writer.WriteNode(reader, true);
                    }
                }
                AppendRows(); writer.WriteEndElement(); reader.Read(); continue;
            }
            if (reader.Depth == 1 && Formatting(reader)) { reader.Read(); continue; }
            writer.WriteNode(reader, true);
        }
        if (!sawRoot) throw new InvalidDataException("El config no contiene un record raíz.");
        return records;
    }

    private static void Verify(string path, int expectedRecords, CancellationToken token)
    {
        using var reader = XmlReader.Create(path, ReaderSettings);
        var records = 0;
        var maps = 0;
        var insideMaps = false;
        while (reader.Read())
        {
            token.ThrowIfCancellationRequested();
            if (reader.NodeType == XmlNodeType.Element && reader.Depth == 0) RequireRoot(reader);
            if (reader.NodeType == XmlNodeType.Element && reader.Depth == 1 && reader.Name == "list" && reader.NamespaceURI.Length == 0 && reader.GetAttribute("id") == "maps")
            { maps++; insideMaps = !reader.IsEmptyElement; }
            else if (reader.NodeType == XmlNodeType.EndElement && reader.Depth == 1) insideMaps = false;
            else if (insideMaps && reader.NodeType == XmlNodeType.Element && reader.Depth == 2 && reader.Name == "record" && reader.NamespaceURI.Length == 0) records++;
        }
        if (maps != 1 || records != expectedRecords) throw new InvalidDataException("El XML temporal no superó la verificación final.");
    }
}
