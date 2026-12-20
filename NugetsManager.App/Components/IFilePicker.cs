namespace NugetsManager.App.Components;

public interface IFilePicker
{
    Task<string?> PickAsync(bool solution);
}
