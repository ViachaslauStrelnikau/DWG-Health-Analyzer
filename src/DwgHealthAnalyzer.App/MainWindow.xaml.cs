using System.IO;
using System.Windows;
using Microsoft.Win32;

namespace DwgHealthAnalyzer.App;

public partial class MainWindow : Window
{
    private readonly WorkerSupervisor supervisor = new(Path.Combine(AppContext.BaseDirectory,
        "worker", "DwgHealthAnalyzer.Worker.exe"), WorkerLimits.Default);
    private CancellationTokenSource? activeRun;

    public MainWindow() => InitializeComponent();

    private async void ReadDrawing(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = "Чертежи DWG (*.dwg)|*.dwg" };
        if (dialog.ShowDialog(this) != true)
            return;

        using var run = new CancellationTokenSource();
        activeRun = run;
        ReadButton.IsEnabled = false;
        CancelButton.IsEnabled = true;
        Status.Text = "Читаю чертёж…";
        try
        {
            var result = await supervisor.AnalyzeAsync(dialog.FileName, cancellationToken: run.Token);
            Status.Text = $"Модель: {result.Drawing.ModelEntities:N0}. Листы: {result.Drawing.PaperEntities:N0} сущностей. " +
                $"Предупреждения чтения: {result.Drawing.ReaderWarnings:N0}. Ошибки чтения: {result.Drawing.ReaderErrors:N0}. " +
                $"Предупреждения правил: {result.Findings.Count(finding => finding.Status == "warning")}. " +
                $"Проверки с неполным покрытием: {result.Coverage.Count(rule => rule.Status == "not_checked")}.";
        }
        catch (OperationCanceledException) { Status.Text = "Чтение отменено."; }
        catch (WorkerFailure failure)
        {
            Status.Text = failure.Code switch
            {
                "timeout" => "Истекло время чтения.",
                "unsupported_format" => "Поддерживается формат AC1032.",
                "source_busy" => "Чертёж открыт для записи. Выберите сохранённую копию.",
                "non_local_source" or "reparse_source" => "Выберите локальный DWG без перенаправления пути.",
                _ => $"Чтение завершилось без результата ({failure.Code})."
            };
        }
        finally
        {
            activeRun = null;
            CancelButton.IsEnabled = false;
            ReadButton.IsEnabled = true;
        }
    }

    private void CancelReading(object sender, RoutedEventArgs e) => activeRun?.Cancel();

    protected override void OnClosed(EventArgs e)
    {
        activeRun?.Cancel();
        base.OnClosed(e);
    }
}
