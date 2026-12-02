using System.IO;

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

        LocalConfiguration configuration = LocalConfiguration.LoadRaw(path);
        configuration.RouterKely.ExpandEnvironmentReferences(Path.GetFullPath(path));
        configuration.RouterKely.Validate();
        return configuration;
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
