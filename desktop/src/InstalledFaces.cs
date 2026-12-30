using System.IO;
using System.Text.RegularExpressions;
using System.Windows.Media.Imaging;

namespace FmGraphicsStudio;

public sealed record InstalledFace(string Id, string SourcePath, bool Present)
{
    public string SourceName => Path.GetFileName(SourcePath);
    public string ExpectedName => PackMerge.PortraitFileName(Id);
    public string Status => Present ? "Ya existe" : "Falta";
}

public sealed record InstalledFacesResult(
    string SourceRoot,
    string InstalledRoot,
    IReadOnlyList<InstalledFace> Images,
    int Skipped,
    IReadOnlyList<string> Warnings)
{
    public int PresentCount => Images.Count(image => image.Present);
    public int MissingCount => Images.Count - PresentCount;
}

public static class InstalledFaces
{
    private static readonly Regex SourceName = new(@"^(?:face_)?([0-9]+)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static InstalledFacesResult Compare(string source, string installed, CancellationToken token = default)
    {
        source = Path.GetFullPath(source);
        installed = Path.GetFullPath(installed);
        if (!Directory.Exists(source)) throw new DirectoryNotFoundException("La carpeta del pack no existe.");
        if (!Directory.Exists(installed)) throw new DirectoryNotFoundException("La carpeta de caras instaladas no existe.");
        if (IsSameOrChild(source, installed) || IsSameOrChild(installed, source))
            throw new IOException("Elegí dos carpetas independientes: una no puede estar dentro de la otra.");

        // The installed config.xml can be very large. The comparison needs only names.
        var installedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in Directory.EnumerateFiles(installed, "*.png", SearchOption.TopDirectoryOnly))
        {
            token.ThrowIfCancellationRequested();
            var name = Path.GetFileNameWithoutExtension(path);
            if (name.StartsWith("face_", StringComparison.OrdinalIgnoreCase))
            {
                var id = name[5..];
                if (MappingEngine.IsValidId(id)) installedIds.Add(id);
            }
        }

        var scan = MappingEngine.Scan(source, true, Presets.ByKey("face"), token);
        var images = new List<InstalledFace>(scan.Rows.Count);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var skipped = 0;
        foreach (var row in scan.Rows)
        {
            token.ThrowIfCancellationRequested();
            var match = SourceName.Match(Path.GetFileNameWithoutExtension(row.FullPath));
            if (!match.Success || !MappingEngine.IsValidId(match.Groups[1].Value))
            {
                skipped++;
                continue;
            }
            var id = match.Groups[1].Value;
            if (!seen.Add(id)) throw new IOException($"El pack tiene más de una imagen con el ID {id}. Corregí el duplicado antes de exportar.");
            images.Add(new(id, row.FullPath, installedIds.Contains(id)));
        }
        return new(source, installed, images, skipped, scan.Warnings);
    }

    public static bool IsSameOrChild(string path, string directory)
    {
        path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        directory = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
        var prefix = Path.EndsInDirectorySeparator(directory) ? directory : directory + Path.DirectorySeparatorChar;
        return path.Equals(directory, StringComparison.OrdinalIgnoreCase) ||
            path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    }

    public static void RequireOutputOutsideInputs(string path, InstalledFacesResult result)
    {
        if (IsSameOrChild(path, result.SourceRoot) || IsSameOrChild(path, result.InstalledRoot))
            throw new IOException("Elegí una ubicación fuera del pack y de la carpeta de caras instaladas.");
    }

    public static string Export(InstalledFacesResult result, bool missingOnly, string parent, CancellationToken token = default,
        IProgress<PackProgress>? progress = null)
    {
        parent = Path.GetFullPath(parent);
        if (!Directory.Exists(parent)) throw new DirectoryNotFoundException("La carpeta donde se guardará el pack no existe.");
        RequireOutputOutsideInputs(parent, result);
        var selected = result.Images.Where(image => !missingOnly || !image.Present).ToList();
        if (selected.Count == 0) throw new IOException("No hay imágenes para exportar con el alcance elegido.");

        var label = missingOnly ? "faltantes" : "completo";
        var output = Path.Combine(parent, $"FMHub-caras-{label}-{DateTime.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid().ToString("N")[..8]}");
        var stage = Path.Combine(parent, ".fmhub-caras-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(stage);
        try
        {
            var mappings = new List<MappingRecord>(selected.Count);
            var facePreset = Presets.ByKey("face");
            for (var i = 0; i < selected.Count; i++)
            {
                token.ThrowIfCancellationRequested();
                var image = selected[i];
                if (missingOnly && File.Exists(Path.Combine(result.InstalledRoot, image.ExpectedName)))
                    throw new IOException("La carpeta de caras instaladas cambió. Compará otra vez antes de exportar.");
                var destination = Path.Combine(stage, image.ExpectedName);
                try
                {
                    if (Path.GetExtension(image.SourcePath).Equals(".png", StringComparison.OrdinalIgnoreCase))
                        File.Copy(image.SourcePath, destination);
                    else
                        ConvertToPng(image.SourcePath, destination);
                }
                catch (FileNotFoundException)
                {
                    throw new FileNotFoundException("Una imagen del pack ya no existe. Compará otra vez.", image.SourcePath);
                }
                mappings.Add(new MappingRecord(Path.GetFileNameWithoutExtension(destination),
                    facePreset.Target(image.Id), null, true, true));
                if ((i + 1) % 250 == 0 || i + 1 == selected.Count)
                    progress?.Report(new("Preparando caras", i + 1, selected.Count));
            }
            StreamingConfig.Save(stage, mappings, false, ConfigStamp.Missing, token, progress);
            token.ThrowIfCancellationRequested();
            Directory.Move(stage, output);
            return output;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            throw new IOException($"No se completó la exportación: {ex.Message} Los archivos parciales están en {stage}", ex);
        }
    }

    private static void ConvertToPng(string source, string destination)
    {
        using var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read);
        var decoder = BitmapDecoder.Create(input, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(decoder.Frames[0]));
        using var output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        encoder.Save(output);
    }
}
