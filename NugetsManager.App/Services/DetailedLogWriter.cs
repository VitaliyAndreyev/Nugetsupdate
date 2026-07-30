using System.IO;
using System.Text;

namespace NugetsManager.App.Services;

public sealed class DetailedLogWriter
{
  private readonly object _writeSync = new();
  private Task _pendingWrite = Task.CompletedTask;

  public DetailedLogWriter()
  {
    var logDirectory = ResolveLogDirectory();
    FilePath = Path.Combine(
        logDirectory,
        $"NugetsManager-{DateTime.Now:yyyyMMdd-HHmmss}-{Environment.ProcessId}.txt");
  }

  public string FilePath { get; }

  public void Append(string value)
  {
    lock (_writeSync)
    {
      _pendingWrite = _pendingWrite.ContinueWith(
          _ => AppendCore(value),
          CancellationToken.None,
          TaskContinuationOptions.None,
          TaskScheduler.Default);
    }
  }

  private void AppendCore(string value)
  {
    try
    {
      Directory.CreateDirectory(Path.GetDirectoryName(FilePath) ?? ".");
      File.AppendAllText(FilePath, value, Encoding.UTF8);
    }
    catch
    {
      // Logging must never interrupt package or release operations.
    }
  }

  private static string ResolveLogDirectory()
  {
    var executableDirectory = new DirectoryInfo(AppContext.BaseDirectory);
    var binDirectory = FindAncestor(executableDirectory, "bin");
    var preferredRoot = binDirectory?.Parent
        ?? executableDirectory.Parent
        ?? executableDirectory;
    var preferredDirectory = Path.Combine(preferredRoot.FullName, "Proto");

    try
    {
      Directory.CreateDirectory(preferredDirectory);
      return preferredDirectory;
    }
    catch
    {
      // Published applications can be installed in protected directories.
      // Keep logging available without interrupting the workflow.
      var fallbackDirectory = Path.Combine(
          Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
          "NugetsManager",
          "Proto");
      Directory.CreateDirectory(fallbackDirectory);
      return fallbackDirectory;
    }
  }

  private static DirectoryInfo? FindAncestor(DirectoryInfo? directory, string name)
  {
    while (directory is not null)
    {
      if (string.Equals(directory.Name, name, StringComparison.OrdinalIgnoreCase))
      {
        return directory;
      }

      directory = directory.Parent;
    }

    return null;
  }
}
