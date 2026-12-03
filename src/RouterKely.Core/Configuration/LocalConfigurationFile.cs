using System.IO;
using System.Text.Json;

namespace RouterKely.Configuration;

/// <summary>
/// File-backed configuration: the original entry point, kept for a deployment that provides no
/// database, and the template a database instance formats the file from on first start.
/// </summary>
public static class LocalConfigurationFile
{
    public static LocalConfiguration Load(string path)
    {
        EnsureConfigurationFileExists(path);
        return Read(path);
    }

    /// <summary>
    /// Reads the configuration a database instance is seeded from: the file when an operator
    /// provided one, the built-in default otherwise. Nothing is written, so a database deployment
    /// works on a read-only file system and the rows become the only copy of the configuration.
    /// </summary>
    public static LocalConfiguration LoadSeed(string path)
    {
        if (!File.Exists(path) && IsUnwritable(Path.GetDirectoryName(Path.GetFullPath(path))!))
            return FromTemplate(Path.GetFullPath(path));

        EnsureConfigurationFileExists(path);
        return Read(path);
    }

    private static LocalConfiguration Read(string path)
    {
        LocalConfiguration configuration = LocalConfiguration.LoadRaw(path);
        configuration.RouterKely.ExpandEnvironmentReferences(Path.GetFullPath(path));
        configuration.RouterKely.Validate();
        return configuration;
    }

    private static LocalConfiguration FromTemplate(string path)
    {
        // The identity file path resolves against the configuration file, as it would had the file
        // been written; the database keeps the identities itself.
        var configuration = JsonSerializer.Deserialize(
            ReadDefaultTemplate(),
            LocalConfigurationJsonContext.Default.LocalConfiguration)
            ?? throw new InvalidOperationException("The built-in configuration is empty.");
        configuration.RouterKely.ResolvePaths(Path.GetDirectoryName(path)!);
        configuration.RouterKely.ExpandEnvironmentReferences(path);
        configuration.RouterKely.Validate();
        return configuration;
    }

    private static bool IsUnwritable(string directory)
    {
        for (DirectoryInfo? current = new(directory); current is not null; current = current.Parent)
        {
            if (current.Exists)
                return !CanCreate(current.FullName);
        }

        return false;
    }

    private static bool CanCreate(string directory)
    {
        string probe = Path.Combine(directory, $".router-kely-{Guid.NewGuid():N}");
        try
        {
            using (new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None)) { }
            File.Delete(probe);
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    /// Creates the configuration file from the built-in default when it is absent, so a first
    /// start (or a reset that deletes it) yields an editable file referencing the secrets
    /// through environment variables instead of a startup failure.
    /// </summary>
    public static void EnsureConfigurationFileExists(string path)
    {
        if (File.Exists(path))
            return;

        string fullPath = Path.GetFullPath(path);
        byte[] template = ReadDefaultTemplate();
        using Stream resource = new MemoryStream(template);

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
            using (FileStream stream = new(fullPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                resource.CopyTo(stream);
                stream.Flush(true);
            }

            if (!OperatingSystem.IsWindows())
                File.SetUnixFileMode(fullPath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
        catch (IOException) when (File.Exists(fullPath))
        {
            return; // Another process created it first.
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new InvalidOperationException(
                $"Cannot create the configuration file '{fullPath}': {exception.Message}. "
                + "The directory is not writable by this user. Mount a Docker volume, or chown the "
                + "host directory to 1654:1654.",
                exception);
        }

        Console.Error.WriteLine(
            $"router-kely: created {fullPath} from the built-in default. "
            + "Edit it to set models, prices and quotas; the secrets it references come from the environment.");
    }

    public static byte[] ReadDefaultTemplate()
    {
        using Stream stream = typeof(LocalConfiguration).Assembly.GetManifestResourceStream(LocalConfiguration.DefaultTemplateResourceName)
            ?? throw new InvalidOperationException($"Missing embedded resource '{LocalConfiguration.DefaultTemplateResourceName}'.");
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return buffer.ToArray();
    }
}
