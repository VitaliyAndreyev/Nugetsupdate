using Microsoft.Win32;
using NugetsManager.App.Infrastructure;
using NugetsManager.App.Models;
using NugetsManager.App.Services;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using System.Windows.Data;

namespace NugetsManager.App.ViewModels;

public sealed class MainViewModel : INotifyPropertyChanged
{
  private const int MaxConcurrentProjects = 2;
  private const int MaxUiLogLines = 2000;
  private const int MaxUiSummaryParts = 3;
  private readonly SolutionAnalyzer _solutionAnalyzer = new();
  private readonly PowerShellCommandRunner _commandRunner = new();
  private readonly NuGetUpdateService _nugetUpdateService;
  private readonly ReleaseWorkflowService _releaseWorkflowService;
  private readonly ProjectVersionService _projectVersionService = new();
  private readonly NuGetSourceSettingsService _sourceSettingsService = new();
  private readonly DetailedLogWriter _detailedLogWriter = new();
  private ProjectNode? _selectedProject;
  private string _solutionPath = string.Empty;
  private string _newVersion = string.Empty;
  private string _tagPattern = "V_{version}";
  private string _commitMessage = "Update NuGet packages";
  private string _msBuildPath = string.Empty;
  private string _status = "Select a solution to begin.";
  private string _packageGroupMatchMode = "Prefix";
  private string _packageGroupPattern = string.Empty;
  private string _packageGroupTargetVersion = string.Empty;
  private string _packageGroupMatchSummary = "Enter a package prefix or name.";
  private bool _isBusy;

  public MainViewModel()
  {
    SolutionPackageTargetsView = CollectionViewSource.GetDefaultView(SolutionPackageTargets);
    SolutionPackageTargetsView.Filter = FilterSolutionPackageTarget;
    _nugetUpdateService = new NuGetUpdateService(_commandRunner);
    _releaseWorkflowService = new ReleaseWorkflowService(_commandRunner);
    BrowseSolutionCommand = new RelayCommand(BrowseSolution);
    SaveNuGetSourcesCommand = new RelayCommand(SaveNuGetSources);
    AddNuGetSourceCommand = new RelayCommand(() => NuGetSources.Add(new NuGetSourceSetting()));
    RemoveEmptyNuGetSourcesCommand = new RelayCommand(RemoveEmptyNuGetSources);
    SetSolutionVersionCommand = new RelayCommand(SetSolutionVersion, () => Projects.Count > 0 && !string.IsNullOrWhiteSpace(NewVersion) && !IsBusy);
    SelectAllPackageUpdatesCommand = new RelayCommand(SelectAllPackageUpdates, () => HasPackageRows && !IsBusy);
    ClearAllPackageUpdatesCommand = new RelayCommand(ClearAllPackageUpdates, () => HasPackageRows && !IsBusy);
    ApplyPackageTargetsCommand = new RelayCommand(ApplyPackageTargets, () => SolutionPackageTargets.Count > 0 && !IsBusy);
    SelectLatestPackageTargetsCommand = new RelayCommand(SelectLatestPackageTargets, () => SolutionPackageTargets.Count > 0 && !IsBusy);
    ClearPackageTargetsCommand = new RelayCommand(ClearPackageTargets, () => SolutionPackageTargets.Count > 0 && !IsBusy);
    ApplyPackageGroupTargetCommand = new RelayCommand(ApplyPackageGroupTarget, () => PackageGroupAvailableVersions.Count > 0 && !string.IsNullOrWhiteSpace(PackageGroupTargetVersion) && !IsBusy);
    CheckUpdatesCommand = new AsyncRelayCommand(CheckUpdatesAsync, () => !string.IsNullOrWhiteSpace(SolutionPath) && !IsBusy);
    ApplyUpdatesCommand = new AsyncRelayCommand(ApplyUpdatesAsync, () => Projects.SelectMany(project => project.PackageUpdates).Any(update => update.IsSelected && update.CanApply) && !IsBusy);
    BuildCommand = new AsyncRelayCommand(BuildAsync, () => !string.IsNullOrWhiteSpace(SolutionPath) && !IsBusy);
    CommitCommand = new AsyncRelayCommand(CommitAndPushAsync, () => !string.IsNullOrWhiteSpace(SolutionPath) && !string.IsNullOrWhiteSpace(CommitMessage) && !IsBusy);
    CreateTagCommand = new AsyncRelayCommand(CreateAndPushTagAsync, () => !string.IsNullOrWhiteSpace(SolutionPath) && !string.IsNullOrWhiteSpace(ResolvedTagName) && !IsBusy);

    var settings = _sourceSettingsService.Load();
    MSBuildPath = settings.MSBuildPath;
    foreach (var source in settings.NuGetSources)
    {
      NuGetSources.Add(source);
    }

    AppendUiLogLine($"Detailed log file: {_detailedLogWriter.FilePath}");
  }

  public event PropertyChangedEventHandler? PropertyChanged;

  public ObservableCollection<ProjectNode> Projects { get; } = [];
  public ObservableCollection<ProjectNode> ProjectTree { get; } = [];
  public ObservableCollection<PackageUpdate> PackageUpdates { get; } = [];
  public ObservableCollection<SolutionPackageTarget> SolutionPackageTargets { get; } = [];
  public ICollectionView SolutionPackageTargetsView { get; }
  public ObservableCollection<string> PackageGroupMatchModes { get; } = ["Prefix", "Contains", "Exact name"];
  public ObservableCollection<string> PackageGroupAvailableVersions { get; } = [];
  public ObservableCollection<NuGetSourceSetting> NuGetSources { get; } = [];
  public ObservableCollection<string> WorkflowLogLines { get; } = [];
  public string DetailedLogPath => _detailedLogWriter.FilePath;

  public RelayCommand BrowseSolutionCommand { get; }
  public RelayCommand SaveNuGetSourcesCommand { get; }
  public RelayCommand AddNuGetSourceCommand { get; }
  public RelayCommand RemoveEmptyNuGetSourcesCommand { get; }
  public RelayCommand SetSolutionVersionCommand { get; }
  public RelayCommand SelectAllPackageUpdatesCommand { get; }
  public RelayCommand ClearAllPackageUpdatesCommand { get; }
  public RelayCommand ApplyPackageTargetsCommand { get; }
  public RelayCommand SelectLatestPackageTargetsCommand { get; }
  public RelayCommand ClearPackageTargetsCommand { get; }
  public RelayCommand ApplyPackageGroupTargetCommand { get; }
  public AsyncRelayCommand CheckUpdatesCommand { get; }
  public AsyncRelayCommand ApplyUpdatesCommand { get; }
  public AsyncRelayCommand BuildCommand { get; }
  public AsyncRelayCommand CommitCommand { get; }
  public AsyncRelayCommand CreateTagCommand { get; }

  public string SolutionPath
  {
    get => _solutionPath;
    private set => SetField(ref _solutionPath, value);
  }

  public string PackageGroupMatchMode
  {
    get => _packageGroupMatchMode;
    set
    {
      if (SetField(ref _packageGroupMatchMode, value))
      {
        RefreshPackageGroupSelection();
      }
    }
  }

  public string PackageGroupPattern
  {
    get => _packageGroupPattern;
    set
    {
      if (SetField(ref _packageGroupPattern, value))
      {
        RefreshPackageGroupSelection();
      }
    }
  }

  public string PackageGroupTargetVersion
  {
    get => _packageGroupTargetVersion;
    set
    {
      if (SetField(ref _packageGroupTargetVersion, value))
      {
        ApplyPackageGroupTargetCommand.RaiseCanExecuteChanged();
      }
    }
  }

  public string PackageGroupMatchSummary
  {
    get => _packageGroupMatchSummary;
    private set => SetField(ref _packageGroupMatchSummary, value);
  }

  public string NewVersion
  {
    get => _newVersion;
    set
    {
      if (SetField(ref _newVersion, value))
      {
        SetSolutionVersionCommand.RaiseCanExecuteChanged();
        CreateTagCommand.RaiseCanExecuteChanged();
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ResolvedTagName)));
      }
    }
  }

  public string TagPattern
  {
    get => _tagPattern;
    set
    {
      if (SetField(ref _tagPattern, value))
      {
        CreateTagCommand.RaiseCanExecuteChanged();
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ResolvedTagName)));
      }
    }
  }

  public string ResolvedTagName => ResolveTagName();

  public string CommitMessage
  {
    get => _commitMessage;
    set
    {
      if (SetField(ref _commitMessage, value))
      {
        CommitCommand.RaiseCanExecuteChanged();
      }
    }
  }

  public string MSBuildPath
  {
    get => _msBuildPath;
    set => SetField(ref _msBuildPath, value);
  }

  public string SolutionVersion => ResolveSolutionVersion();

  public string SelectedProjectVersion => SelectedProject?.ProjectVersion ?? string.Empty;

  public ProjectNode? SelectedProject
  {
    get => _selectedProject;
    set
    {
      if (SetField(ref _selectedProject, value))
      {
        WorkflowLogLines.Clear();
        if (value is not null)
        {
          AppendUiLogLine($"[{DateTime.Now:HH:mm:ss}] Project selected — {value.Name}");
        }

        RefreshProjectTree();
        RefreshPackageGrid();
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(SelectedProjectVersion)));
        RaiseCommandStates();
      }
    }
  }

  public string Status
  {
    get => _status;
    private set => SetField(ref _status, value);
  }

  public bool IsBusy
  {
    get => _isBusy;
    private set
    {
      if (SetField(ref _isBusy, value))
      {
        RaiseCommandStates();
      }
    }
  }

  private bool HasPackageRows => Projects.SelectMany(project => project.PackageUpdates).Any();

  private void BrowseSolution()
  {
    var dialog = new OpenFileDialog
    {
      Filter = "Visual Studio solution (*.sln)|*.sln",
      Title = "Select solution"
    };

    if (dialog.ShowDialog() != true)
    {
      return;
    }

    LoadSolution(dialog.FileName);
  }

  private void LoadSolution(string solutionPath)
  {
    WorkflowLogLines.Clear();
    SolutionPath = solutionPath;
    Projects.Clear();
    ProjectTree.Clear();
    PackageUpdates.Clear();
    SolutionPackageTargets.Clear();
    PackageGroupAvailableVersions.Clear();
    PackageGroupPattern = string.Empty;
    PackageGroupTargetVersion = string.Empty;
    PackageGroupMatchSummary = "Enter a package prefix or name.";

    foreach (var project in _solutionAnalyzer.LoadProjects(solutionPath))
    {
      project.ProjectVersion = _projectVersionService.ReadVersion(project);
      Projects.Add(project);
      ProjectTree.Add(project);
    }

    SelectedProject = Projects.FirstOrDefault();
    NewVersion = ResolveInitialVersion();
    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(SolutionVersion)));
    RaiseCommandStates();
    AppendLog("Solution loaded", $"Path: {solutionPath}{Environment.NewLine}Projects: {Projects.Count}{Environment.NewLine}Current version: {SolutionVersion}");
  }

  private void SetSolutionVersion()
  {
    var version = NewVersion.Trim();
    foreach (var project in Projects)
    {
      _projectVersionService.WriteVersion(project, version);
    }

    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(SelectedProjectVersion)));
    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(SolutionVersion)));
    AppendLog("Version set", $"Version {version} was written to {Projects.Count} project(s).{Environment.NewLine}{string.Join(Environment.NewLine, Projects.Select(project => $"- {project.Name}: {version}"))}");
  }

  private async Task CheckUpdatesAsync()
  {
    await RunStageAsync("Checking NuGet updates...", async () =>
    {
      if (Projects.Count == 0)
      {
        AppendLog("Check updates skipped", "No projects were loaded from the selected solution.");
        return;
      }

      RefreshProjectVersionsFromDisk();
      var sources = ActiveNuGetSources();
      var log = new StringBuilder();
      log.AppendLine("NuGet sources:");
      foreach (var source in sources.DefaultIfEmpty("<default NuGet configuration>"))
      {
        log.AppendLine($"- {source}");
      }
      log.AppendLine();

      foreach (var project in Projects)
      {
        project.WorkflowStatus = "Pending";
      }
      await Task.Yield();

      await RunWithConcurrencyAsync(Projects.ToList(), MaxConcurrentProjects, async project =>
      {
        var projectLog = new StringBuilder();
        string? checkError = null;
        project.WorkflowStatus = "Working";
        AppendLog("Project check started", project.Name);
        await Task.Yield();

        foreach (var existingUpdate in project.PackageUpdates)
        {
          existingUpdate.PropertyChanged -= PackageUpdate_PropertyChanged;
        }

        project.PackageUpdates.Clear();
        try
        {
          projectLog.AppendLine($"Checking {project.Name}...");
          var updates = await _nugetUpdateService.CheckUpdatesAsync(project, sources);
          foreach (var update in updates)
          {
            update.PropertyChanged += PackageUpdate_PropertyChanged;
            project.PackageUpdates.Add(update);
          }

          project.RefreshDisplayName();
          projectLog.AppendLine($"{project.Name}: {project.PackageUpdates.Count} package(s) found");
          foreach (var update in project.PackageUpdates)
          {
            projectLog.AppendLine($"  - {update.PackageName}: {update.CurrentVersion} -> {update.LatestVersion}");
          }

          project.WorkflowStatus = "Completed";
        }
        catch (Exception exception)
        {
          checkError = exception.Message;
          project.WorkflowStatus = "Failed";
          project.RefreshDisplayName();
          projectLog.AppendLine($"{project.Name}: check failed");
          projectLog.AppendLine($"  {exception.Message}");
        }

        AppendLog(
            project.WorkflowStatus == "Completed" ? "Project check completed" : "Project check failed",
            projectLog.ToString().TrimEnd(),
            project.WorkflowStatus == "Completed"
                ? $"{project.Name}: {project.PackageUpdates.Count} package(s) found"
                : $"{project.Name}: {FirstLine(checkError)}");
        return project.PackageUpdates.Count;
      });

      RefreshPackageGrid();
      RefreshSolutionPackageTargets();
      var updateCount = Projects.Sum(project => project.PackageUpdates.Count);
      log.AppendLine();
      log.AppendLine($"Total: {updateCount} package(s) found across {Projects.Count} project(s).");
      AppendLog(
          "Check updates completed",
          log.ToString().TrimEnd(),
          $"{updateCount} package(s) found across {Projects.Count} project(s)");
      RaiseCommandStates();
    });
  }

  private async Task ApplyUpdatesAsync()
  {
    var refreshUpdatesAfterApply = false;
    await RunStageAsync("Applying selected package versions...", async () =>
    {
      var sources = ActiveNuGetSources();
      var log = new StringBuilder();
      var projectsToUpdate = Projects
          .Select(project => new ProjectUpdateWorkItem(
              project,
              project.PackageUpdates.Where(update => update.IsSelected && update.CanApply).ToList()))
          .Where(workItem => workItem.PackageUpdates.Count > 0)
          .ToList();

      foreach (var project in Projects)
      {
        project.WorkflowStatus = projectsToUpdate.Any(workItem => ReferenceEquals(workItem.Project, project)) ? "Pending" : string.Empty;
      }
      await Task.Yield();

      foreach (var workItem in projectsToUpdate)
      {
        foreach (var update in workItem.PackageUpdates)
        {
          log.AppendLine($"{workItem.Project.Name}: {update.PackageName} -> {update.TargetVersion}");
        }
      }

      var transactionUpdates = projectsToUpdate
          .Select(workItem => (workItem.Project, (IReadOnlyList<PackageUpdate>)workItem.PackageUpdates))
          .ToList();
      var result = await _nugetUpdateService.ApplySolutionUpdatesAsync(
          SolutionPath,
          transactionUpdates,
          sources,
          MaxConcurrentProjects,
          (project, status, projectResult) =>
          {
            project.WorkflowStatus = status;
            switch (status)
            {
              case "Working":
                AppendLog("Apply project started", project.Name);
                break;
              case "Completed":
                AppendLog(
                    "Project package changes staged",
                    $"{project.Name}{Environment.NewLine}Exit code: {projectResult?.ExitCode ?? 0}");
                break;
              case "Failed":
                AppendLog(
                    "Apply project failed",
                    $"{project.Name}{Environment.NewLine}{(projectResult is null ? "Unknown error." : FormatProcessResult(projectResult))}",
                    $"{project.Name}: {(projectResult is null ? "Unknown error." : FormatProcessSummary(projectResult))}");
                break;
            }
          });
      log.AppendLine(FormatProcessResult(result));

      if (!result.Succeeded)
      {
        foreach (var workItem in projectsToUpdate)
        {
          workItem.Project.WorkflowStatus = "Failed";
        }

        log.AppendLine();
        log.AppendLine("Applied package updates: 0 (transaction rolled back)");
        AppendLog(
            "Apply versions completed with errors",
            log.ToString().TrimEnd(),
            $"Transaction rolled back. {FormatProcessSummary(result)}");
        throw new InvalidOperationException(result.Error.Length > 0 ? result.Error : result.Output);
      }

      foreach (var workItem in projectsToUpdate)
      {
        workItem.Project.WorkflowStatus = "Completed";
      }

      var appliedCount = projectsToUpdate.Sum(workItem => workItem.PackageUpdates.Count);
      log.AppendLine();
      log.AppendLine($"Applied package updates: {appliedCount}");
      AppendLog(
          "Apply versions completed",
          log.ToString().TrimEnd(),
          $"Applied package updates: {appliedCount}. Solution restore succeeded.");
      refreshUpdatesAfterApply = true;
    });

    if (refreshUpdatesAfterApply)
    {
      await CheckUpdatesAsync();
    }
  }

  private async Task BuildAsync()
  {
    await RunStageAsync("Building solution...", async () =>
    {
      var result = await _releaseWorkflowService.BuildAsync(SolutionPath, MSBuildPath);
      if (!result.Succeeded)
      {
        AppendLog("Build failed", FormatProcessResult(result), FormatProcessSummary(result));
        throw new InvalidOperationException(result.Error.Length > 0 ? result.Error : result.Output);
      }

      AppendLog("Build succeeded", FormatProcessResult(result), $"Exit code: {result.ExitCode}");
    });
  }

  private async Task CommitAndPushAsync()
  {
    await RunStageAsync("Committing and pushing changes...", async () =>
    {
      var repositoryPath = Path.GetDirectoryName(SolutionPath) ?? Environment.CurrentDirectory;
      var commit = await _releaseWorkflowService.CommitAsync(repositoryPath, CommitMessage.Trim());
      if (!commit.Succeeded)
      {
        AppendLog(
            "Commit failed",
            $"Message: {CommitMessage.Trim()}{Environment.NewLine}{FormatProcessResult(commit)}",
            FormatProcessSummary(commit));
        throw new InvalidOperationException(commit.Error.Length > 0 ? commit.Error : commit.Output);
      }

      var push = await _releaseWorkflowService.PushAsync(repositoryPath);
      if (!push.Succeeded)
      {
        AppendLog("Push failed", FormatProcessResult(push), FormatProcessSummary(push));
        throw new InvalidOperationException(push.Error.Length > 0 ? push.Error : push.Output);
      }

      AppendLog(
          "Commit and push completed",
          $"Message: {CommitMessage.Trim()}{Environment.NewLine}{FormatProcessResult(commit)}{Environment.NewLine}{FormatProcessResult(push)}",
          $"Commit and push succeeded. Message: {CommitMessage.Trim()}");
    });
  }

  private async Task CreateAndPushTagAsync()
  {
    await RunStageAsync("Creating and pushing tag...", async () =>
    {
      var repositoryPath = Path.GetDirectoryName(SolutionPath) ?? Environment.CurrentDirectory;
      var tagName = ResolveTagName();
      var tag = await _releaseWorkflowService.CreateTagAsync(repositoryPath, tagName);
      if (!tag.Succeeded)
      {
        AppendLog(
            "Create tag failed",
            $"Tag: {tagName}{Environment.NewLine}{FormatProcessResult(tag)}",
            $"{tagName}: {FormatProcessSummary(tag)}");
        throw new InvalidOperationException(tag.Error.Length > 0 ? tag.Error : tag.Output);
      }

      var pushTag = await _releaseWorkflowService.PushTagAsync(repositoryPath, tagName);
      if (!pushTag.Succeeded)
      {
        AppendLog(
            "Push tag failed",
            $"Tag: {tagName}{Environment.NewLine}{FormatProcessResult(pushTag)}",
            $"{tagName}: {FormatProcessSummary(pushTag)}");
        throw new InvalidOperationException(pushTag.Error.Length > 0 ? pushTag.Error : pushTag.Output);
      }

      AppendLog(
          "Tag created and pushed",
          $"Tag: {tagName}{Environment.NewLine}{FormatProcessResult(tag)}{Environment.NewLine}{FormatProcessResult(pushTag)}",
          $"Tag {tagName} created and pushed.");
    });
  }

  private static async Task<TResult[]> RunWithConcurrencyAsync<T, TResult>(
      IReadOnlyList<T> items,
      int maxConcurrency,
      Func<T, Task<TResult>> action)
  {
    using var semaphore = new SemaphoreSlim(maxConcurrency);
    var tasks = items.Select(async item =>
    {
      await semaphore.WaitAsync();
      try
      {
        return await action(item);
      }
      finally
      {
        semaphore.Release();
      }
    });

    return await Task.WhenAll(tasks);
  }

  private async Task RunStageAsync(string stage, Func<Task> action)
  {
    try
    {
      IsBusy = true;
      AppendLog("Stage started", stage);
      await action();
    }
    catch (Exception exception)
    {
      Status = exception.Message;
      AppendLog("Stage failed", exception.Message, FirstLine(exception.Message));
    }
    finally
    {
      IsBusy = false;
    }
  }

  private void SelectAllPackageUpdates()
  {
    var selectedCount = 0;
    foreach (var update in Projects.SelectMany(project => project.PackageUpdates).Where(update => update.CanApply))
    {
      update.IsSelected = true;
      selectedCount++;
    }

    RefreshPackageGrid();
    AppendLog("Package selection changed", $"Use was enabled for {selectedCount} package row(s) across all projects.");
    RaiseCommandStates();
  }

  private void ClearAllPackageUpdates()
  {
    var clearedCount = 0;
    foreach (var update in Projects.SelectMany(project => project.PackageUpdates))
    {
      if (update.IsSelected)
      {
        clearedCount++;
      }

      update.IsSelected = false;
    }

    RefreshPackageGrid();
    AppendLog("Package selection changed", $"Use was disabled for {clearedCount} selected package row(s) across all projects.");
    RaiseCommandStates();
  }

  private void ApplyPackageTargets()
  {
    var updatedCount = 0;
    var alreadyCurrentCount = 0;
    var unavailableCount = 0;
    var log = new StringBuilder();

    foreach (var packageTarget in SolutionPackageTargets)
    {
      var packageUpdates = Projects
          .SelectMany(project => project.PackageUpdates)
          .Where(update => string.Equals(update.PackageName, packageTarget.PackageName, StringComparison.OrdinalIgnoreCase))
          .ToList();

      if (!packageTarget.IsSelected || string.IsNullOrWhiteSpace(packageTarget.TargetVersion))
      {
        foreach (var update in packageUpdates)
        {
          update.IsSelected = false;
        }

        continue;
      }

      log.AppendLine($"- {packageTarget.PackageName}: {packageTarget.TargetVersion} ({packageUpdates.Count} project(s))");
      foreach (var update in packageUpdates)
      {
        var availableVersion = update.AvailableVersions
            .FirstOrDefault(version => string.Equals(version, packageTarget.TargetVersion, StringComparison.OrdinalIgnoreCase));
        if (availableVersion is null)
        {
          update.IsSelected = false;
          unavailableCount++;
          continue;
        }

        update.TargetVersion = availableVersion;
        var requiresUpdate = !string.Equals(update.CurrentVersion, availableVersion, StringComparison.OrdinalIgnoreCase);
        update.IsSelected = requiresUpdate;
        if (requiresUpdate)
        {
          updatedCount++;
        }
        else
        {
          alreadyCurrentCount++;
        }
      }
    }

    RefreshPackageGrid();
    AppendLog(
        "Solution package targets applied",
        $"Package targets:{Environment.NewLine}{log}" +
        $"Selected updates: {updatedCount}{Environment.NewLine}" +
        $"Already at target: {alreadyCurrentCount}{Environment.NewLine}" +
        $"Unavailable target occurrences: {unavailableCount}");
    RaiseCommandStates();
  }

  private void SelectLatestPackageTargets()
  {
    foreach (var packageTarget in SolutionPackageTargets.Where(target => target.AvailableVersions.Count > 0))
    {
      packageTarget.TargetVersion = packageTarget.AvailableVersions[0];
      packageTarget.IsSelected = true;
    }
  }

  private void ClearPackageTargets()
  {
    foreach (var packageTarget in SolutionPackageTargets)
    {
      packageTarget.IsSelected = false;
    }
  }

  private void ApplyPackageGroupTarget()
  {
    var matchingTargets = MatchingPackageGroupTargets();
    var appliedCount = 0;
    foreach (var packageTarget in matchingTargets)
    {
      var matchingVersion = packageTarget.AvailableVersions
          .FirstOrDefault(version => string.Equals(version, PackageGroupTargetVersion, StringComparison.OrdinalIgnoreCase));
      if (matchingVersion is null)
      {
        continue;
      }

      packageTarget.TargetVersion = matchingVersion;
      packageTarget.IsSelected = true;
      appliedCount++;
    }

    AppendLog(
        "Package group target set",
        $"Match: {PackageGroupMatchMode} '{PackageGroupPattern.Trim()}'{Environment.NewLine}" +
        $"Target version: {PackageGroupTargetVersion}{Environment.NewLine}" +
        $"Packages updated in target table: {appliedCount}");
  }

  private void RefreshPackageGroupSelection()
  {
    SolutionPackageTargetsView.Refresh();
    var previousTarget = PackageGroupTargetVersion;
    PackageGroupAvailableVersions.Clear();

    var matchingTargets = MatchingPackageGroupTargets();
    if (matchingTargets.Count == 0)
    {
      PackageGroupMatchSummary = string.IsNullOrWhiteSpace(PackageGroupPattern)
          ? "Enter a package prefix or name."
          : "No matching packages.";
      PackageGroupTargetVersion = string.Empty;
      ApplyPackageGroupTargetCommand.RaiseCanExecuteChanged();
      return;
    }

    var commonVersions = matchingTargets[0].AvailableVersions
        .Where(version => matchingTargets.All(target => target.AvailableVersions.Any(candidate => string.Equals(candidate, version, StringComparison.OrdinalIgnoreCase))))
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .OrderByDescending(version => version, PackageVersionComparer.Instance);
    foreach (var version in commonVersions)
    {
      PackageGroupAvailableVersions.Add(version);
    }

    PackageGroupTargetVersion = PackageGroupAvailableVersions
        .FirstOrDefault(version => string.Equals(version, previousTarget, StringComparison.OrdinalIgnoreCase))
        ?? PackageGroupAvailableVersions.FirstOrDefault()
        ?? string.Empty;
    PackageGroupMatchSummary = $"{matchingTargets.Count} matching package(s), {PackageGroupAvailableVersions.Count} common version(s).";
    ApplyPackageGroupTargetCommand.RaiseCanExecuteChanged();
  }

  private List<SolutionPackageTarget> MatchingPackageGroupTargets()
  {
    var pattern = PackageGroupPattern.Trim();
    if (string.IsNullOrWhiteSpace(pattern))
    {
      return [];
    }

    return SolutionPackageTargets
        .Where(MatchesPackageGroup)
        .ToList();
  }

  private bool FilterSolutionPackageTarget(object item)
      => item is SolutionPackageTarget target &&
         (string.IsNullOrWhiteSpace(PackageGroupPattern) || MatchesPackageGroup(target));

  private bool MatchesPackageGroup(SolutionPackageTarget target)
  {
    var pattern = PackageGroupPattern.Trim();
    return PackageGroupMatchMode switch
    {
      "Exact name" => string.Equals(target.PackageName, pattern, StringComparison.OrdinalIgnoreCase),
      "Contains" => target.PackageName.Contains(pattern, StringComparison.OrdinalIgnoreCase),
      _ => target.PackageName.StartsWith(pattern, StringComparison.OrdinalIgnoreCase)
    };
  }

  private void RefreshProjectTree()
  {
    RefreshPackageGrid();
  }

  private void RefreshPackageGrid()
  {
    PackageUpdates.Clear();
    if (SelectedProject is null)
    {
      return;
    }

    foreach (var update in SelectedProject.PackageUpdates)
    {
      PackageUpdates.Add(update);
    }
  }

  private void RefreshSolutionPackageTargets()
  {
    SolutionPackageTargets.Clear();

    var packageGroups = Projects
        .SelectMany(project => project.PackageUpdates)
        .GroupBy(update => update.PackageName, StringComparer.OrdinalIgnoreCase)
        .OrderBy(group => group.Key, StringComparer.OrdinalIgnoreCase);

    foreach (var packageGroup in packageGroups)
    {
      var updates = packageGroup.ToList();
      var currentVersions = updates
          .Select(update => update.CurrentVersion)
          .Distinct(StringComparer.OrdinalIgnoreCase)
          .OrderByDescending(version => version, PackageVersionComparer.Instance)
          .ToList();
      var projectNames = updates
          .Select(update => update.ProjectName)
          .Distinct(StringComparer.OrdinalIgnoreCase)
          .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
          .ToList();
      var commonVersions = updates[0].AvailableVersions
          .Where(version => updates.All(update => update.AvailableVersions.Any(candidate => string.Equals(candidate, version, StringComparison.OrdinalIgnoreCase))))
          .Distinct(StringComparer.OrdinalIgnoreCase)
          .OrderByDescending(version => version, PackageVersionComparer.Instance)
          .ToList();

      var shouldSelect = commonVersions.Count > 0 && updates.Any(update => update.IsSelected);
      var target = new SolutionPackageTarget
      {
        PackageName = packageGroup.Key,
        ProjectCount = projectNames.Count,
        ProjectNames = string.Join(Environment.NewLine, projectNames),
        CurrentVersions = currentVersions.Count == 1 ? currentVersions[0] : $"Mixed: {string.Join(", ", currentVersions)}"
      };

      foreach (var version in commonVersions)
      {
        target.AvailableVersions.Add(version);
      }

      target.TargetVersion = commonVersions.FirstOrDefault() ?? string.Empty;
      target.IsSelected = shouldSelect;
      SolutionPackageTargets.Add(target);
    }

    RefreshPackageGroupSelection();
  }

  private void RaiseCommandStates()
  {
    SetSolutionVersionCommand.RaiseCanExecuteChanged();
    SelectAllPackageUpdatesCommand.RaiseCanExecuteChanged();
    ClearAllPackageUpdatesCommand.RaiseCanExecuteChanged();
    ApplyPackageTargetsCommand.RaiseCanExecuteChanged();
    SelectLatestPackageTargetsCommand.RaiseCanExecuteChanged();
    ClearPackageTargetsCommand.RaiseCanExecuteChanged();
    ApplyPackageGroupTargetCommand.RaiseCanExecuteChanged();
    CheckUpdatesCommand.RaiseCanExecuteChanged();
    ApplyUpdatesCommand.RaiseCanExecuteChanged();
    BuildCommand.RaiseCanExecuteChanged();
    CommitCommand.RaiseCanExecuteChanged();
    CreateTagCommand.RaiseCanExecuteChanged();
  }

  private void PackageUpdate_PropertyChanged(object? sender, PropertyChangedEventArgs e)
  {
    if (e.PropertyName is nameof(PackageUpdate.IsSelected) or nameof(PackageUpdate.TargetVersion) or nameof(PackageUpdate.CanApply))
    {
      ApplyUpdatesCommand.RaiseCanExecuteChanged();
    }
  }

  private void SaveNuGetSources()
  {
    RemoveEmptyNuGetSources();
    _sourceSettingsService.Save(new ApplicationSettings
    {
      MSBuildPath = MSBuildPath,
      NuGetSources = NuGetSources
    });
    AppendLog(
        "Settings saved",
        $"MSBuild: {MSBuildPath}{Environment.NewLine}NuGet sources:{Environment.NewLine}{string.Join(Environment.NewLine, NuGetSources.Select(source => $"- {source.Source}"))}");
  }

  private void RemoveEmptyNuGetSources()
  {
    foreach (var emptySource in NuGetSources.Where(source => string.IsNullOrWhiteSpace(source.Source)).ToList())
    {
      NuGetSources.Remove(emptySource);
    }
  }

  private IReadOnlyCollection<string> ActiveNuGetSources()
      => NuGetSources
          .Select(source => source.Source.Trim())
          .Where(source => !string.IsNullOrWhiteSpace(source))
          .Distinct(StringComparer.OrdinalIgnoreCase)
          .ToList();

  private void RefreshProjectVersionsFromDisk()
  {
    foreach (var project in Projects)
    {
      project.ProjectVersion = _projectVersionService.ReadVersion(project);
    }

    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(SelectedProjectVersion)));
    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(SolutionVersion)));
  }

  private string ResolveInitialVersion()
  {
    var versions = Projects
        .Select(project => project.ProjectVersion)
        .Where(version => !string.IsNullOrWhiteSpace(version))
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .ToList();

    return versions.Count == 1 ? versions[0] : string.Empty;
  }

  private string ResolveSolutionVersion()
  {
    var versions = Projects
        .Select(project => project.ProjectVersion)
        .Where(version => !string.IsNullOrWhiteSpace(version))
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .ToList();

    return versions.Count switch
    {
      0 => string.Empty,
      1 => versions[0],
      _ => "Mixed"
    };
  }

  private string ResolveTagName()
  {
    var version = NewVersion.Trim();
    if (string.IsNullOrWhiteSpace(version))
    {
      return string.Empty;
    }

    var pattern = string.IsNullOrWhiteSpace(TagPattern) ? "{version}" : TagPattern.Trim();
    return pattern.Replace("{version}", version, StringComparison.OrdinalIgnoreCase);
  }

  private void AppendLog(string title, string details, string? uiDetails = null)
  {
    Status = title;
    var timestamp = DateTime.Now;
    var entry = new StringBuilder();
    entry.AppendLine($"[{timestamp:yyyy-MM-dd HH:mm:ss}] {title}");
    if (!string.IsNullOrWhiteSpace(details))
    {
      entry.AppendLine(details.TrimEnd());
    }
    entry.AppendLine();

    _detailedLogWriter.Append(entry.ToString());

    var visibleDetails = uiDetails ?? details;
    var summary = CreateUiSummary(visibleDetails);
    AppendUiLogLine(string.IsNullOrEmpty(summary)
        ? $"[{timestamp:HH:mm:ss}] {title}"
        : $"[{timestamp:HH:mm:ss}] {title} — {summary}");
  }

  private static string CreateUiSummary(string value)
  {
    if (string.IsNullOrWhiteSpace(value))
    {
      return string.Empty;
    }

    var parts = value
        .Replace("\r\n", "\n", StringComparison.Ordinal)
        .Replace('\r', '\n')
        .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Select(line => line.StartsWith("- ", StringComparison.Ordinal) ? line[2..].Trim() : line)
        .Where(line => !string.IsNullOrWhiteSpace(line))
        .ToArray();
    var summary = string.Join(" · ", parts.Take(MaxUiSummaryParts));
    if (parts.Length > MaxUiSummaryParts)
    {
      summary += $" · +{parts.Length - MaxUiSummaryParts} detail(s) in TXT log";
    }

    return summary;
  }

  private void AppendUiLogLine(string value)
  {
    WorkflowLogLines.Add(value);
    while (WorkflowLogLines.Count > MaxUiLogLines)
    {
      WorkflowLogLines.RemoveAt(0);
    }
  }

  private static string FormatProcessResult(ProcessResult result)
  {
    var builder = new StringBuilder();
    builder.AppendLine($"Exit code: {result.ExitCode}");
    AppendOutput(builder, "Output", result.Output);
    AppendOutput(builder, "Error", result.Error);
    return builder.ToString().TrimEnd();
  }

  private static string FormatProcessSummary(ProcessResult result)
  {
    var lines = $"{result.Error}{Environment.NewLine}{result.Output}"
        .Replace("\r\n", "\n", StringComparison.Ordinal)
        .Replace('\r', '\n')
        .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    var diagnostic = lines.FirstOrDefault(line => line.Contains("error", StringComparison.OrdinalIgnoreCase))
        ?? lines.FirstOrDefault();
    return diagnostic is null
        ? $"Exit code: {result.ExitCode}"
        : $"Exit code: {result.ExitCode}. {Truncate(diagnostic, 240)}";
  }

  private static string FirstLine(string? value)
  {
    if (string.IsNullOrWhiteSpace(value))
    {
      return "Unknown error.";
    }

    var line = value
        .Replace("\r\n", "\n", StringComparison.Ordinal)
        .Replace('\r', '\n')
        .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .FirstOrDefault();
    return Truncate(line ?? value.Trim(), 240);
  }

  private static string Truncate(string value, int maxLength)
      => value.Length <= maxLength ? value : $"{value[..maxLength]}...";

  private static void AppendOutput(StringBuilder builder, string title, string value)
  {
    if (string.IsNullOrWhiteSpace(value))
    {
      return;
    }

    builder.AppendLine($"{title}:");
    builder.AppendLine(value.TrimEnd());
  }

  private sealed record ProjectUpdateWorkItem(
      ProjectNode Project,
      IReadOnlyList<PackageUpdate> PackageUpdates);

  private bool SetField<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
  {
    if (EqualityComparer<T>.Default.Equals(field, value))
    {
      return false;
    }

    field = value;
    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    return true;
  }
}
