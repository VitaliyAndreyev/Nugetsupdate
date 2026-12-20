using System.Text.Json;
using System.Windows.Input;
using NugetsManager.App.Infrastructure;
using NugetsManager.App.ViewModels;

namespace NugetsManager.App.Components;

internal sealed record WorkspaceAction(string Name, string Value = "", int Index = -1);

internal sealed class WorkspaceApi(MainViewModel vm, IFilePicker picker)
{
    private bool running;
    private readonly Dictionary<string, ICommand> commands = new()
    {
        ["check"] = vm.CheckUpdatesCommand,
        ["apply"] = vm.ApplyUpdatesCommand,
        ["build"] = vm.BuildCommand,
        ["commit"] = vm.CommitCommand,
        ["tag"] = vm.CreateTagCommand,
        ["setVersion"] = vm.SetSolutionVersionCommand,
        ["useAll"] = vm.SelectAllPackageUpdatesCommand,
        ["clear"] = vm.ClearAllPackageUpdatesCommand,
        ["addSource"] = vm.AddNuGetSourceCommand,
        ["removeEmpty"] = vm.RemoveEmptyNuGetSourcesCommand,
        ["save"] = vm.SaveNuGetSourcesCommand,
        ["latest"] = vm.SelectLatestPackageTargetsCommand,
        ["clearTargets"] = vm.ClearPackageTargetsCommand,
        ["applyTargets"] = vm.ApplyPackageTargetsCommand,
        ["assign"] = vm.ApplyPackageGroupTargetCommand
    };

    // Serialize before leaving the UI thread, while collections are stable.
    private static IResult Snapshot(object data) =>
        Results.Bytes(JsonSerializer.SerializeToUtf8Bytes(data, JsonSerializerOptions.Web), "application/json");

    public IResult Progress() => Snapshot(new
    {
        vm.Status, vm.IsBusy, vm.WorkflowLogLines,
        statuses = vm.ProjectTree.Select(p => p.WorkflowStatus)
    });

    public IResult State() => Snapshot(new
    {
        vm.SolutionPath, vm.SolutionVersion, vm.NewVersion, vm.CommitMessage, vm.TagPattern,
        vm.ResolvedTagName, vm.Status, vm.IsBusy, vm.DetailedLogPath, vm.WorkflowLogLines,
        projects = vm.ProjectTree.Select(p => new { p.Name, p.DisplayName, p.Path, p.WorkflowStatus }),
        selected = vm.SelectedProject == null ? -1 : vm.ProjectTree.IndexOf(vm.SelectedProject),
        rows = vm.PackageUpdates,
        msBuild = vm.MSBuildPath,
        sources = vm.NuGetSources.Select(s => s.Source),
        modes = vm.PackageGroupMatchModes, mode = vm.PackageGroupMatchMode,
        pattern = vm.PackageGroupPattern, versions = vm.PackageGroupAvailableVersions,
        version = vm.PackageGroupTargetVersion, summary = vm.PackageGroupMatchSummary,
        targets = vm.FilteredTargets,
        enabled = commands.Where(pair => pair.Value.CanExecute(null)).Select(pair => pair.Key)
    });

    public async Task<IResult> ExecuteAsync(WorkspaceAction action)
    {
        if (running || vm.IsBusy) return Results.Conflict("An operation is already running.");
        running = true;
        try
        {
            var (name, value, index) = action;
            if (commands.TryGetValue(name, out var command))
            {
                if (!command.CanExecute(null)) return Results.Conflict("Command unavailable.");
                if (command is AsyncRelayCommand operation) await operation.ExecuteAsync(null);
                else command.Execute(null);
            }
            else switch (name)
            {
                case "open":
                    if (await picker.PickAsync(true) is string path) 
                            vm.LoadSolution(path);
                    break;
                case "browse":
                    if (await picker.PickAsync(false) is string exe) vm.MSBuildPath = exe;
                    break;
                case "project": vm.SelectedProject = vm.ProjectTree[index]; break;
                case "newVersion": vm.NewVersion = value; break;
                case "tagPattern": vm.TagPattern = value; break;
                case "commitMessage": vm.CommitMessage = value; break;
                case "msBuild": vm.MSBuildPath = value; break;
                case "source": vm.NuGetSources[index].Source = value; break;
                case "mode": vm.PackageGroupMatchMode = value; break;
                case "pattern": vm.PackageGroupPattern = value; break;
                case "version": vm.PackageGroupTargetVersion = value; break;
                case "rowUse": vm.PackageUpdates[index].IsSelected = bool.Parse(value); break;
                case "rowVersion":
                    var row = vm.PackageUpdates[index];
                    if (!row.AvailableVersions.Contains(value)) return Results.BadRequest("Unknown version.");
                    row.TargetVersion = value;
                    break;
                case "targetUse": vm.FilteredTargets.ElementAt(index).IsSelected = bool.Parse(value); break;
                case "targetVersion":
                    var target = vm.FilteredTargets.ElementAt(index);
                    if (!target.AvailableVersions.Contains(value)) return Results.BadRequest("Unknown version.");
                    target.TargetVersion = value;
                    break;
                default: return Results.BadRequest("Unknown action.");
            }
            return State();
        }
        catch (Exception ex) { return Results.BadRequest(ex.Message); }
        finally { running = false; }
    }
}
