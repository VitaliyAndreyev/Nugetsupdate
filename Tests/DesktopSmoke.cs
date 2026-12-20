using Microsoft.Web.WebView2.WinForms;
using NugetsManager.App.ViewModels;
using System.Windows.Forms;
using NugetsManager.App.Components;

namespace NugetsManager.App;

// Alternate entry point compiled only when DesktopSmoke=true.
internal sealed class DesktopSmoke : IFilePicker
{
    public Task<string?> PickAsync(bool solution) =>
        Task.FromResult<string?>(solution ? Path.GetFullPath("../NugetsManager.sln") : null);

    [STAThread]
    static int Main()
    {
        ApplicationConfiguration.Initialize();
        using var window = new DesktopWindow(new DesktopSmoke());
        var browser = window.Controls.OfType<WebView2>().Single();
        var result = 1;
        browser.NavigationCompleted += async (_, e) =>
        {
            try
            {
                if (!e.IsSuccess) throw new Exception(e.WebErrorStatus.ToString());
                await CheckWindow(browser);
                CheckGrouping();
                File.WriteAllText("obj/smoke.txt", "PASS");
                result = 0;
            }
            catch (Exception ex) { File.WriteAllText("obj/smoke.txt", ex.ToString()); }
            finally { window.Close(); }
        };
        Application.Run(window);
        return result;
    }

    private static void CheckGrouping()
    {
        var vm = new MainViewModel();
        vm.SolutionPackageTargets.Add(new() { PackageName = "Test.Core", AvailableVersions = { "2", "1" } });
        vm.SolutionPackageTargets.Add(new() { PackageName = "Other.Test", AvailableVersions = { "1" } });
        vm.PackageGroupPattern = "test";
        if (vm.FilteredTargets.Single().PackageName != "Test.Core") throw new Exception("Prefix filter");
        vm.PackageGroupMatchMode = "Contains";
        if (vm.FilteredTargets.Count() != 2 || vm.PackageGroupAvailableVersions.Single() != "1")
            throw new Exception("Common versions");
        vm.PackageGroupMatchMode = "Exact name";
        if (vm.FilteredTargets.Any()) throw new Exception("Exact filter");
    }

    private static async Task CheckWindow(WebView2 browser)
    {
        using var client = new HttpClient();
        var result = await client.GetAsync(new Uri(browser.Source, "/"));
        if ((int)result.StatusCode != 404) throw new Exception("Unprotected root");

        async Task WaitFor(string expression, int attempts = 80)
        {
            for (int i = 0; i < attempts; i++)
            {
                await Task.Delay(150);
                if (await browser.ExecuteScriptAsync(expression) == "true") return;
            }
            throw new Exception("Timeout " + expression + " " +
                await browser.ExecuteScriptAsync("document.querySelector('.projects')?.innerText + document.querySelector('footer')?.innerText + document.getElementById('log')?.innerText.split('NugetsManager.App: ').pop().slice(0,350).replace(/https?:\\S+/g, '[source]')"));
        }

        await WaitFor("!!document.querySelector('header') && getComputedStyle(document.body).display === 'grid'");
        await browser.ExecuteScriptAsync("document.querySelector('header button').click()");
        await WaitFor("document.querySelector('.projects').innerText.includes('NugetsManager.App')");
        await browser.ExecuteScriptAsync("""
            const input = document.getElementById('newVersion');
            for (const value of ['2', '2.4', '2.4.0']) {
                input.value = value;
                input.dispatchEvent(new Event('input', { bubbles: true }));
            }
            """);
        await WaitFor("document.querySelector('.actions').innerText.includes('V_2.4.0')");
        await browser.ExecuteScriptAsync("document.querySelector('header button:last-child').click()");
        await WaitFor("!!document.getElementById('msbuild')");
        // Change only the test window's in-memory sources. Never click Save.
        if (Environment.GetEnvironmentVariable("CHECK_NUGET") == "1")
        {
            await browser.ExecuteScriptAsync("document.querySelector('.modal .row:last-child button').click()");
            await WaitFor("!!document.querySelector('.sources input')");
            await browser.ExecuteScriptAsync("""
                document.querySelectorAll('.sources input').forEach((input, i) => {
                    input.value = i === 0 ? 'https://api.nuget.org/v3/index.json' : '';
                    input.dispatchEvent(new Event('input', { bubbles: true }));
                })
                """);
        }

        await browser.ExecuteScriptAsync("document.querySelector('.modal .row:last-child button:last-child').click()");
        await WaitFor("!document.querySelector('.modal')");
        if (Environment.GetEnvironmentVariable("CHECK_NUGET") == "1")
        {
            await browser.ExecuteScriptAsync("document.querySelector('.actions button').click()");
            await WaitFor("!!document.querySelector('.Completed, .Failed')", 600);
            await WaitFor("document.querySelector('main table')?.innerText.includes('Microsoft.Web.WebView2')");
            await browser.ExecuteScriptAsync("document.querySelector('.actions button:nth-child(4)').click()");
            await WaitFor("!document.querySelector('tbody input').checked");
        }
        await browser.ExecuteScriptAsync("document.querySelector('.actions button:nth-child(2)').click()");
        await WaitFor("!!document.querySelector('.modal table')");
        if (Environment.GetEnvironmentVariable("CHECK_NUGET") == "1")
        {
            await browser.ExecuteScriptAsync("""
                const pattern = document.getElementById('pattern');
                pattern.value = 'Microsoft.Web.WebView2';
                pattern.dispatchEvent(new Event('input', { bubbles: true }));
                """);
            await WaitFor("document.querySelectorAll('.modal tbody tr').length === 1 && document.querySelector('.modal tbody').innerText.includes('WebView2')");
        }
    }
}
