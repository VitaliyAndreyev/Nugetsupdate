using NugetsManager.App.Models;
using System.Collections.Concurrent;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;

namespace NugetsManager.App.Services;

public sealed class NuGetUpdateService(PowerShellCommandRunner commandRunner)
{
  private static readonly HttpClient HttpClient = new();
  private static readonly ConcurrentDictionary<string, SemaphoreSlim> UpdateFileLocks = new(StringComparer.OrdinalIgnoreCase);

  public async Task<IReadOnlyList<PackageUpdate>> CheckUpdatesAsync(ProjectNode project, IReadOnlyCollection<string> sources, CancellationToken cancellationToken = default)
  {
    var workingDirectory = Path.GetDirectoryName(project.Path) ?? Environment.CurrentDirectory;
    var result = await commandRunner.RunAsync($"dotnet list \"{project.Path}\" package --include-transitive --format json",
        workingDirectory,
        cancellationToken);

    var packages = result.Succeeded
        ? ParsePackageReferences(project.Name, result.Output)
        : [];

    if (packages.Count == 0)
    {
      var netFrameworkResult = await commandRunner.RunAsync($"dotnet list \"{project.Path}\" package --framework net4.8 --include-transitive --format json",
          workingDirectory,
          cancellationToken);
      var netFrameworkPackages = netFrameworkResult.Succeeded
          ? ParsePackageReferences(project.Name, netFrameworkResult.Output)
          : [];

      // A successful fallback with no package references is still a successful
      // project check. Keep the original result only when the fallback itself
      // failed, so an empty project is not reported as an analysis error.
      if (netFrameworkResult.Succeeded)
      {
        result = netFrameworkResult;
        packages = netFrameworkPackages;
      }
    }

    if (!result.Succeeded)
    {
      throw new InvalidOperationException(result.Error.Length > 0 ? result.Error : result.Output);
    }

    if (packages.Count == 0)
    {
      return [];
    }

    var updates = new List<PackageUpdate>();

    foreach (var package in packages)
    {
      var availableVersions = await ResolveAvailableVersionsAsync(package.PackageName, sources, cancellationToken);
      if (availableVersions.Count == 0)
      {
        continue;
      }

      var selectableVersions = availableVersions
          .Append(package.CurrentVersion)
          .Distinct(StringComparer.OrdinalIgnoreCase)
          .OrderByDescending(version => version, PackageVersionComparer.Instance)
          .ToList();
      var latestAvailableVersion = availableVersions.FirstOrDefault();
      var latestVersion = latestAvailableVersion is not null &&
                          PackageVersionComparer.Instance.Compare(latestAvailableVersion, package.CurrentVersion) > 0
          ? latestAvailableVersion
          : package.CurrentVersion;

      var update = new PackageUpdate
      {
        ProjectName = package.ProjectName,
        PackageName = package.PackageName,
        CurrentVersion = package.CurrentVersion,
        LatestVersion = latestVersion,
        TargetVersion = latestVersion,
        IsSelected = PackageVersionComparer.Instance.Compare(latestVersion, package.CurrentVersion) > 0
      };

      foreach (var version in selectableVersions)
      {
        update.AvailableVersions.Add(version);
      }

      updates.Add(update);
    }

    return updates
        .GroupBy(update => update.PackageName, StringComparer.OrdinalIgnoreCase)
        .Select(group => group.First())
        .OrderBy(update => update.PackageName)
        .ToList();
  }

  public async Task<ProcessResult> ApplySolutionUpdatesAsync(
      string solutionPath,
      IReadOnlyList<(ProjectNode Project, IReadOnlyList<PackageUpdate> PackageUpdates)> projectUpdates,
      IReadOnlyCollection<string> sources,
      int maxConcurrency,
      Action<ProjectNode, string, ProcessResult?>? progress = null,
      CancellationToken cancellationToken = default)
  {
    if (projectUpdates.Count == 0)
    {
      return new ProcessResult(0, "No package updates were selected.", string.Empty);
    }

    var transactionFiles = projectUpdates
        .SelectMany(projectUpdate => new[]
        {
          Path.GetFullPath(projectUpdate.Project.Path),
          FindFileInParents(projectUpdate.Project.Path, "Directory.Packages.props")
        })
        .Where(path => path is not null)
        .Select(path => path!)
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
        .ToList();

    var acquiredLocks = new List<SemaphoreSlim>();
    var backupDirectory = Path.Combine(Path.GetTempPath(), "NugetsManager", Guid.NewGuid().ToString("N"));
    var backups = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    var output = new StringBuilder();
    var errors = new StringBuilder();
    var exitCode = 0;
    var completed = false;
    var workingDirectory = Path.GetDirectoryName(solutionPath) ?? Environment.CurrentDirectory;
    var sourceArguments = BuildSourceArguments(sources, "--source");

    try
    {
      foreach (var file in transactionFiles)
      {
        var fileLock = UpdateFileLocks.GetOrAdd(file, _ => new SemaphoreSlim(1, 1));
        await fileLock.WaitAsync(cancellationToken);
        acquiredLocks.Add(fileLock);
      }

      Directory.CreateDirectory(backupDirectory);
      for (var index = 0; index < transactionFiles.Count; index++)
      {
        var originalFile = transactionFiles[index];
        var backupFile = Path.Combine(backupDirectory, $"{index}-{Path.GetFileName(originalFile)}");
        File.Copy(originalFile, backupFile, true);
        backups.Add(originalFile, backupFile);
      }

      using var concurrencySemaphore = new SemaphoreSlim(maxConcurrency);
      var sharedFileSemaphores = new ConcurrentDictionary<string, SemaphoreSlim>(StringComparer.OrdinalIgnoreCase);
      var updateTasks = projectUpdates.Select(async projectUpdate =>
      {
        await concurrencySemaphore.WaitAsync(cancellationToken);
        SemaphoreSlim? sharedFileSemaphore = null;
        var sharedFileLockAcquired = false;
        try
        {
          var project = projectUpdate.Project;
          var centralFile = FindFileInParents(project.Path, "Directory.Packages.props");
          if (centralFile is not null)
          {
            sharedFileSemaphore = sharedFileSemaphores.GetOrAdd(centralFile, _ => new SemaphoreSlim(1, 1));
            await sharedFileSemaphore.WaitAsync(cancellationToken);
            sharedFileLockAcquired = true;
          }

          progress?.Invoke(project, "Working", null);
          var projectOutput = new StringBuilder();
          var projectErrors = new StringBuilder();
          var projectExitCode = 0;
          var projectWorkingDirectory = Path.GetDirectoryName(project.Path) ?? workingDirectory;
          foreach (var packageUpdate in projectUpdate.PackageUpdates)
          {
            var command = $"dotnet add \"{project.Path}\" package \"{packageUpdate.PackageName}\" --version \"{packageUpdate.TargetVersion}\" --no-restore {sourceArguments}";
            var result = await commandRunner.RunAsync(command, projectWorkingDirectory, cancellationToken);
            AppendCommandResult(projectOutput, projectErrors, $"Add {packageUpdate.PackageName} {packageUpdate.TargetVersion} (no restore)", result);
            if (!result.Succeeded)
            {
              projectExitCode = result.ExitCode;
              break;
            }
          }

          var projectResult = new ProcessResult(projectExitCode, projectOutput.ToString().TrimEnd(), projectErrors.ToString().TrimEnd());
          progress?.Invoke(project, projectResult.Succeeded ? "Completed" : "Failed", projectResult);
          return projectResult;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
          var projectResult = new ProcessResult(-1, string.Empty, exception.Message);
          progress?.Invoke(projectUpdate.Project, "Failed", projectResult);
          return projectResult;
        }
        finally
        {
          if (sharedFileLockAcquired)
          {
            sharedFileSemaphore!.Release();
          }

          concurrencySemaphore.Release();
        }
      }).ToArray();

      var projectResults = await Task.WhenAll(updateTasks);
      for (var index = 0; index < projectResults.Length; index++)
      {
        var project = projectUpdates[index].Project;
        AppendCommandResult(output, errors, $"Stage package updates for {project.Name}", projectResults[index]);
      }

      var failedProjectResult = projectResults.FirstOrDefault(result => !result.Succeeded);
      exitCode = failedProjectResult?.ExitCode ?? 0;

      if (exitCode == 0)
      {
        var restoreCommand = $"dotnet restore \"{solutionPath}\" {sourceArguments}";
        var restoreResult = await commandRunner.RunAsync(restoreCommand, workingDirectory, cancellationToken);
        AppendCommandResult(output, errors, "Restore solution", restoreResult);
        exitCode = restoreResult.ExitCode;
      }

      completed = exitCode == 0;
    }
    catch (Exception exception) when (exception is not OperationCanceledException)
    {
      exitCode = -1;
      errors.AppendLine(exception.Message);
    }
    finally
    {
      if (!completed && backups.Count > 0)
      {
        try
        {
          foreach (var backup in backups)
          {
            File.Copy(backup.Value, backup.Key, true);
          }

          output.AppendLine("All selected project package files were restored from backup.");
          var rollbackRestoreCommand = $"dotnet restore \"{solutionPath}\" {sourceArguments}";
          var rollbackRestoreResult = await commandRunner.RunAsync(rollbackRestoreCommand, workingDirectory, CancellationToken.None);
          AppendCommandResult(output, errors, "Restore rolled-back solution", rollbackRestoreResult);
          if (!rollbackRestoreResult.Succeeded)
          {
            errors.AppendLine("The project files were rolled back, but restoring the original solution dependency state failed.");
          }
        }
        catch (Exception rollbackException)
        {
          errors.AppendLine($"Rollback failed: {rollbackException.Message}");
        }
      }

      try
      {
        if (Directory.Exists(backupDirectory))
        {
          Directory.Delete(backupDirectory, true);
        }
      }
      catch
      {
        // A stale temporary backup is preferable to hiding the actual package operation result.
      }

      for (var index = acquiredLocks.Count - 1; index >= 0; index--)
      {
        acquiredLocks[index].Release();
      }
    }

    return new ProcessResult(exitCode, output.ToString().TrimEnd(), errors.ToString().TrimEnd());
  }

  private static string? FindFileInParents(string projectPath, string fileName)
  {
    var directory = new DirectoryInfo(Path.GetDirectoryName(Path.GetFullPath(projectPath)) ?? Environment.CurrentDirectory);
    while (directory is not null)
    {
      var candidate = Path.Combine(directory.FullName, fileName);
      if (File.Exists(candidate))
      {
        return candidate;
      }

      directory = directory.Parent;
    }

    return null;
  }

  private static void AppendCommandResult(StringBuilder output, StringBuilder errors, string title, ProcessResult result)
  {
    output.AppendLine($"[{title}] Exit code: {result.ExitCode}");
    if (!string.IsNullOrWhiteSpace(result.Output))
    {
      output.AppendLine(result.Output.TrimEnd());
    }

    if (!string.IsNullOrWhiteSpace(result.Error))
    {
      errors.AppendLine($"[{title}]");
      errors.AppendLine(result.Error.TrimEnd());
    }
  }

  private static IReadOnlyList<PackageUpdate> ParsePackageReferences(string projectName, string json)
  {
    using var document = JsonDocument.Parse(json);
    var packages = new List<PackageUpdate>();

    if (!document.RootElement.TryGetProperty("projects", out var projects))
    {
      return packages;
    }

    foreach (var projectElement in projects.EnumerateArray())
    {
      if (!projectElement.TryGetProperty("frameworks", out var frameworks))
      {
        continue;
      }

      foreach (var framework in frameworks.EnumerateArray())
      {
        ReadPackageGroup(projectName, framework, "topLevelPackages", packages);
      }
    }

    return packages
        .GroupBy(package => package.PackageName, StringComparer.OrdinalIgnoreCase)
        .Select(group => group.First())
        .OrderBy(package => package.PackageName)
        .ToList();
  }

  private static void ReadPackageGroup(
      string projectName,
      JsonElement framework,
      string propertyName,
      List<PackageUpdate> packages)
  {
    if (!framework.TryGetProperty(propertyName, out var packageElements))
    {
      return;
    }

    foreach (var package in packageElements.EnumerateArray())
    {
      var currentVersion = GetString(package, "resolvedVersion");
      var requestedVersion = GetString(package, "requestedVersion");
      var packageName = GetString(package, "id");
      var packageVersion = string.IsNullOrWhiteSpace(currentVersion) ? requestedVersion : currentVersion;

      if (string.IsNullOrWhiteSpace(packageName) ||
          string.IsNullOrWhiteSpace(packageVersion))
      {
        continue;
      }

      packages.Add(new PackageUpdate
      {
        ProjectName = projectName,
        PackageName = packageName,
        CurrentVersion = packageVersion,
        LatestVersion = packageVersion,
        TargetVersion = packageVersion,
        IsSelected = false
      });
    }
  }

  private static string GetString(JsonElement element, string propertyName)
      => element.TryGetProperty(propertyName, out var property) ? property.GetString() ?? string.Empty : string.Empty;

  private static string BuildSourceArguments(IReadOnlyCollection<string> sources, string argumentName)
  {
    return string.Join(" ", sources
        .Where(source => !string.IsNullOrWhiteSpace(source))
        .Select(source => $"{argumentName} \"{source.Trim()}\""));
  }

  private static async Task<IReadOnlyList<string>> ResolveAvailableVersionsAsync(string packageName, IReadOnlyCollection<string> sources, CancellationToken cancellationToken)
  {
    if (sources.Count == 0)
    {
      return [];
    }

    var versions = new List<string>();
    foreach (var source in sources.Where(source => !string.IsNullOrWhiteSpace(source)))
    {
      versions.AddRange(await ReadVersionsFromSourceAsync(source.Trim(), packageName, cancellationToken));
    }

    var releaseVersions = versions
        .Where(IsAllowedVersion)
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .OrderByDescending(version => version, PackageVersionComparer.Instance)
        .ToList();

    if (releaseVersions.Count == 0)
    {
      return [];
    }

    return releaseVersions;
  }

  private static async Task<IReadOnlyList<string>> ReadVersionsFromSourceAsync(string source, string packageName, CancellationToken cancellationToken)
  {
    if (source.EndsWith("index.json", StringComparison.OrdinalIgnoreCase))
    {
      return await ReadVersionsFromV3SourceAsync(source, packageName, cancellationToken);
    }

    var v2Versions = await ReadVersionsFromV2SourceAsync(source, packageName, cancellationToken);
    if (v2Versions.Count > 0)
    {
      return v2Versions;
    }

    return source.Contains("/api/v2", StringComparison.OrdinalIgnoreCase)
        ? v2Versions
        : await ReadVersionsFromV3SourceAsync($"{source.TrimEnd('/')}/index.json", packageName, cancellationToken);
  }

  private static async Task<IReadOnlyList<string>> ReadVersionsFromV2SourceAsync(string source, string packageName, CancellationToken cancellationToken)
  {
    try
    {
      var requestUri = $"{source.TrimEnd('/')}/FindPackagesById()?id='{Uri.EscapeDataString(packageName)}'";
      var visitedUris = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
      var versions = new List<string>();

      while (!string.IsNullOrWhiteSpace(requestUri) && visitedUris.Add(requestUri))
      {
        using var stream = await HttpClient.GetStreamAsync(requestUri, cancellationToken);
        var document = await XDocument.LoadAsync(stream, LoadOptions.None, cancellationToken);
        versions.AddRange(document
            .Descendants()
            .Where(element => element.Name.LocalName.Equals("Version", StringComparison.OrdinalIgnoreCase))
            .Select(element => element.Value)
            .Where(version => !string.IsNullOrWhiteSpace(version)));

        var nextUri = document
            .Descendants()
            .Where(element => element.Name.LocalName.Equals("link", StringComparison.OrdinalIgnoreCase))
            .Where(element => string.Equals((string?)element.Attribute("rel"), "next", StringComparison.OrdinalIgnoreCase))
            .Select(element => (string?)element.Attribute("href"))
            .FirstOrDefault(uri => !string.IsNullOrWhiteSpace(uri));

        requestUri = ResolveNextPageUri(requestUri, nextUri);
      }

      return versions;
    }
    catch
    {
      return [];
    }
  }

  private static string? ResolveNextPageUri(string currentUri, string? nextUri)
  {
    if (string.IsNullOrWhiteSpace(nextUri))
    {
      return null;
    }

    return Uri.TryCreate(nextUri, UriKind.Absolute, out var absoluteUri)
        ? absoluteUri.ToString()
        : new Uri(new Uri(currentUri), nextUri).ToString();
  }

  private static async Task<IReadOnlyList<string>> ReadVersionsFromV3SourceAsync(string source, string packageName, CancellationToken cancellationToken)
  {
    try
    {
      using var indexStream = await HttpClient.GetStreamAsync(source, cancellationToken);
      using var indexDocument = await JsonDocument.ParseAsync(indexStream, cancellationToken: cancellationToken);
      if (!indexDocument.RootElement.TryGetProperty("resources", out var resources))
      {
        return [];
      }

      var packageBaseAddress = resources
          .EnumerateArray()
          .Where(resource => GetString(resource, "@type").Contains("PackageBaseAddress", StringComparison.OrdinalIgnoreCase))
          .Select(resource => GetString(resource, "@id"))
          .FirstOrDefault();

      if (string.IsNullOrWhiteSpace(packageBaseAddress))
      {
        return [];
      }

      var packageIndexUri = $"{packageBaseAddress.TrimEnd('/')}/{packageName.ToLowerInvariant()}/index.json";
      using var packageStream = await HttpClient.GetStreamAsync(packageIndexUri, cancellationToken);
      using var packageDocument = await JsonDocument.ParseAsync(packageStream, cancellationToken: cancellationToken);
      return packageDocument.RootElement.TryGetProperty("versions", out var versions)
          ? versions.EnumerateArray().Select(version => version.GetString() ?? string.Empty).Where(version => !string.IsNullOrWhiteSpace(version)).ToList()
          : [];
    }
    catch
    {
      return [];
    }
  }

  private static bool IsAllowedVersion(string version)
      => !version.Contains("alpha", StringComparison.OrdinalIgnoreCase) &&
         !version.Contains('-', StringComparison.OrdinalIgnoreCase);

}
