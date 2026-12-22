using Pixelwright.Core;
namespace Pixelwright.Agent;

/// <summary>Plain text log in the data folder; one old file is kept.</summary>
static class Log
{
    const long MaxBytes = 512 * 1024;
    static readonly Lock Gate = new();

    public static string Folder { get; } = InstanceName.DataFolder ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Pixelwright");
    public static string FilePath { get; } = Path.Combine(Folder, "pixelwright.log");

    public static void Write(string message)
    {
        lock (Gate)
        {
            try
            {
                Directory.CreateDirectory(Folder);
                var file = new FileInfo(FilePath);
                if (file.Exists && file.Length > MaxBytes) file.MoveTo(FilePath + ".old", overwrite: true);
                using var stream = new FileStream(FilePath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
                using var writer = new StreamWriter(stream);
                writer.WriteLine($"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [{Environment.ProcessId}] {message}");
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
