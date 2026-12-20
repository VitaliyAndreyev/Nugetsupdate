using System.Net;
using System.Security.Cryptography;
using System.Windows.Forms;
using Microsoft.Web.WebView2.WinForms;
using NugetsManager.App.Components;
using NugetsManager.App.ViewModels;

namespace NugetsManager.App;

internal static class Program
{
    [STAThread]
    static void Main()
    {
        ApplicationConfiguration.Initialize();
        using var window = new DesktopWindow();
        Application.Run(window);
    }
}

internal sealed class DesktopWindow : Form, IFilePicker
{
    private readonly WebView2 browser = new() { Dock = DockStyle.Fill };
    private readonly WebApplication server;
    private readonly WorkspaceApi workspace;
    private readonly CancellationTokenSource lifetime = new();

    public DesktopWindow(IFilePicker? picker = null)
    {
        Text = "Nugets Manager";
        StartPosition = FormStartPosition.CenterScreen;
        Size = new System.Drawing.Size(1483, 868);
        MinimumSize = new System.Drawing.Size(980, 640);
        Controls.Add(browser);

        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            ContentRootPath = AppContext.BaseDirectory
        });
        builder.Logging.AddFilter("Microsoft.AspNetCore.Hosting.Diagnostics", LogLevel.Warning);

        builder.WebHost.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, 0));

        workspace = new WorkspaceApi(new MainViewModel(), picker ?? this);
        server = builder.Build();
    }

    protected override async void OnShown(EventArgs e)
    {
        base.OnShown(e);
        try
        {
            // A fresh capability per window protects the page and local API.
            var path = "/" + Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
            server.UsePathBase(path);
            server.Use(async (context, next) =>
            {
                var request = context.Request;
                if (request.PathBase.Value != path ||
                    request.Host.Host != "127.0.0.1" ||
                    (request.Headers.Origin.Count > 0 && request.Headers.Origin != $"http://{request.Host}"))
                {
                    context.Response.StatusCode = 404;
                    return;
                }
                context.Response.Headers["Referrer-Policy"] = "no-referrer";
                context.Response.Headers.CacheControl = "no-store";
                context.Response.Headers.ContentSecurityPolicy = "default-src 'self'; frame-ancestors 'none'; base-uri 'none'";
                await next();
            });
            server.UseRouting();
            server.MapGet("/", () => Asset("index.html", "text/html"));
            server.MapGet("/app.css", () => Asset("app.css", "text/css"));
            server.MapGet("/app.js", () => Asset("app.js", "text/javascript"));

            // Keep the model and its async continuations on the same Windows UI thread.
            server.MapGet("/api/state", () => InvokeAsync(workspace.State));
            server.MapGet("/api/progress", () => InvokeAsync(workspace.Progress));
            server.MapPost("/api/action", (WorkspaceAction action) =>
                InvokeAsync<IResult>(async _ => await workspace.ExecuteAsync(action), lifetime.Token));
            await server.StartAsync(lifetime.Token);
            var home = server.Urls.Single() + path + "/";
            browser.CreationProperties = new CoreWebView2CreationProperties
            {
                UserDataFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "NugetsManager", "WebView2"),
                IsInPrivateModeEnabled = true
            };
            await browser.EnsureCoreWebView2Async();
            if (IsDisposed) return;
            browser.CoreWebView2.Settings.AreBrowserAcceleratorKeysEnabled = false;
            browser.CoreWebView2.Settings.AreDefaultContextMenusEnabled = false;
            browser.CoreWebView2.NavigationStarting += (_, args) => args.Cancel = !args.Uri.StartsWith(home, StringComparison.Ordinal);
            browser.CoreWebView2.NewWindowRequested += (_, args) => args.Handled = true;
            browser.Source = new Uri(home);
        }
        catch (Exception) when (IsDisposed || lifetime.IsCancellationRequested)
        {
            // The window closed while Kestrel or WebView2 was starting.
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
            Close();
        }
    }

    private static IResult Asset(string name, string contentType) =>
        Results.Stream(typeof(Program).Assembly.GetManifestResourceStream(name)!, contentType);

    public Task<string?> PickAsync(bool solution) => InvokeAsync<string?>(() =>
    {
        using var dialog = new OpenFileDialog
        {
            Title = solution ? "Select solution" : "Select MSBuild.exe",
            Filter = solution ? "Visual Studio solution (*.sln)|*.sln" : "MSBuild.exe|MSBuild.exe|Executable files (*.exe)|*.exe"
        };
        return dialog.ShowDialog(this) == DialogResult.OK ? dialog.FileName : null;
    });

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        lifetime.Cancel();
        browser.Dispose();
        Task.Run(async () =>
        {
            await server.StopAsync(TimeSpan.FromSeconds(3));
            await server.DisposeAsync();
        }).GetAwaiter().GetResult();
        lifetime.Dispose();
        base.OnFormClosed(e);
    }
}
