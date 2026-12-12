using DotNetAzureHarness.Modules.Network;
using DotNetAzureHarness.Operations;
using DotNetAzureHarness.UI;
using Microsoft.AspNetCore.Components.WebView.WindowsForms;
using Microsoft.Extensions.DependencyInjection;

namespace DotNetAzureHarness.Desktop;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        ApplicationConfiguration.Initialize();
        try
        {
            var state = new HarnessState();
            var services = new ServiceCollection();
            services.AddWindowsFormsBlazorWebView();
            services.AddSingleton(state);
            services.AddSingleton(new ParameterStore(ParameterStore.DefaultPath));
            services.AddSingleton(new AzureConnector());
            // Modules are compiled in: add one line per module.
            services.AddSingleton<IHarnessModule, NetworkModule>();
            using var provider = services.BuildServiceProvider();

            using var form = new Form { Text = "Azure Harness", WindowState = FormWindowState.Maximized, MinimumSize = new Size(1000, 650) };
            var view = new BlazorWebView { Dock = DockStyle.Fill, HostPage = "wwwroot/index.html", Services = provider };
            view.RootComponents.Add<HarnessShell>("#app");
            form.FormClosing += (_, e) =>
            {
                if (state.Busy && e.CloseReason == CloseReason.UserClosing)
                {
                    e.Cancel = MessageBox.Show(form, "An operation is running. Azure may complete it even if you close. Close anyway?",
                        "Azure Harness", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes;
                }
            };
            form.Controls.Add(view);
            Application.Run(form);
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "Azure Harness could not start", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }
}
