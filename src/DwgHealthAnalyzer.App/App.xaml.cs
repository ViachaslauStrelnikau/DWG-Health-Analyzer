using System.IO;
using System.Windows;
using DwgHealthAnalyzer.Reporting;

namespace DwgHealthAnalyzer.App;

public partial class App : Application
{
    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (e.Args is not ["--smoke", var drawing, var outputDirectory])
        {
            MainWindow = new MainWindow();
            MainWindow.Show();
            return;
        }

        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        int exitCode = 1;
        var window = new MainWindow { ShowInTaskbar = false, ShowActivated = false, Opacity = 0 };
        try
        {
            window.Show();
            var model = (AnalysisViewModel)window.DataContext;
            if (model.SelectDrawing(drawing))
            {
                await model.AnalyzeAsync();
                if (model.HasReport &&
                    await model.ExportAsync(Path.Combine(outputDirectory, "smoke.json"), ReportFormat.Json) &&
                    await model.ExportAsync(Path.Combine(outputDirectory, "smoke.html"), ReportFormat.Html))
                    exitCode = 0;
            }
        }
        finally
        {
            window.Close();
            Shutdown(exitCode);
        }
    }
}
