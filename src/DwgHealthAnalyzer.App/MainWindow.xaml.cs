using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using DwgHealthAnalyzer.Reporting;
using Microsoft.Win32;

namespace DwgHealthAnalyzer.App;

public partial class MainWindow : Window
{
    private readonly AnalysisViewModel model;
    private readonly Func<string?> pickDrawing;
    private readonly Func<ReportFormat, string?> pickReport;

    public MainWindow() : this(new WorkerSupervisor(Path.Combine(AppContext.BaseDirectory, "worker",
        "DwgHealthAnalyzer.Worker.exe"), WorkerLimits.Default)) { }

    internal MainWindow(WorkerSupervisor supervisor, Func<string?>? pickDrawing = null,
        Func<ReportFormat, string?>? pickReport = null)
    {
        model = new(supervisor);
        this.pickDrawing = pickDrawing ?? OpenDrawingDialog;
        this.pickReport = pickReport ?? OpenReportDialog;
        InitializeComponent();
        DataContext = model;
    }

    private string? OpenDrawingDialog()
    {
        var dialog = new OpenFileDialog
        {
            Filter = "Чертежи DWG (*.dwg)|*.dwg", CheckFileExists = true, Multiselect = false
        };
        return dialog.ShowDialog(this) == true ? dialog.FileName : null;
    }

    private string? OpenReportDialog(ReportFormat format)
    {
        string extension = format == ReportFormat.Html ? "html" : "json";
        var dialog = new SaveFileDialog
        {
            Filter = $"Отчёт {extension.ToUpperInvariant()} (*.{extension})|*.{extension}",
            DefaultExt = $".{extension}", AddExtension = true, OverwritePrompt = false,
            FileName = Path.GetFileNameWithoutExtension(model.DrawingPath) + "-диагностика"
        };
        return dialog.ShowDialog(this) == true ? dialog.FileName : null;
    }

    private void ChooseDrawing(object sender, RoutedEventArgs e)
    {
        if (model.CanChoose && pickDrawing() is { } path)
            model.SelectDrawing(path);
    }

    private void PreviewDrawingDrag(object sender, DragEventArgs e)
    {
        e.Effects = model.CanChoose && GetDraggedDrawing(e) != null ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void DropDrawing(object sender, DragEventArgs e)
    {
        if (model.CanChoose && GetDraggedDrawing(e) is { } path)
            model.SelectDrawing(path);
        e.Handled = true;
    }

    private static string? GetDraggedDrawing(DragEventArgs e) =>
        e.Data.GetData(DataFormats.FileDrop, autoConvert: false) is string[] { Length: 1 } files &&
        Path.GetExtension(files[0]).Equals(".dwg", StringComparison.OrdinalIgnoreCase) ? files[0] : null;

    private async void AnalyzeDrawing(object sender, RoutedEventArgs e) => await model.AnalyzeAsync();
    private void CancelReading(object sender, RoutedEventArgs e) => model.Cancel();

    private async void SaveReport(object sender, RoutedEventArgs e)
    {
        if (!model.CanExport || sender is not Button { Tag: string tag })
            return;
        var format = tag == "Html" ? ReportFormat.Html : ReportFormat.Json;
        if (pickReport(format) is { } destination)
            await model.ExportAsync(destination, format);
    }

    private void CopyCommand(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string command })
            return;
        try
        {
            Clipboard.SetText(command);
            model.StatusText = $"Команда скопирована: {command}";
        }
        catch (ExternalException)
        {
            model.StatusText = "Буфер обмена занят. Повторите копирование.";
        }
    }

    private void OpenSource(object sender, RoutedEventArgs e)
    {
        if (sender is not Hyperlink { Tag: string url } || !ReportExport.IsOfficialLink(url))
            return;
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true })?.Dispose(); }
        catch (Win32Exception) { model.StatusText = "Не удалось открыть справку Autodesk."; }
    }

    protected override void OnClosed(EventArgs e)
    {
        model.Dispose();
        base.OnClosed(e);
    }
}
