using AirPdf.App.Rendering;
using AirPdf.App.Services;
using AirPdf.Core.Printing;
using AirPdf.Core.Services;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;

namespace AirPdf.App.Views;

/// <summary>What the in-app print dialog decided.</summary>
/// <param name="UseSystemDialog">The reader asked for the native dialog's advanced settings.</param>
/// <param name="Selection">The chosen printer, pages and options, when printing.</param>
public sealed record PrintDialogResult(bool UseSystemDialog, PrintDialogSelection? Selection)
{
    public static PrintDialogResult System { get; } = new(true, null);

    public static PrintDialogResult FromSelection(PrintDialogSelection selection) =>
        new(false, selection);
}

/// <summary>
/// The in-app print dialog: printer, copies, orientation, page range, colour, and a live
/// preview of the page that will actually print.
/// </summary>
/// <remarks>
/// It replaces the Win32 property sheet as the first thing Ctrl+P shows. On Windows the system
/// dialog is still one click away — it is the only place paper size, duplex and driver-specific
/// options can be changed without rebuilding them in XAML — so the link that opens it sits at
/// the bottom of the options column, the way browsers do it. Platforms without such a dialog
/// (CUPS) simply hide the link; everything this dialog offers is passed to `lp` instead.
///
/// The preview is rendered from the snapshot the view model wrote, through the same
/// <see cref="PdfDocumentService"/> the reader uses, so what is shown is the page with its
/// annotations rather than a separate thumbnail implementation.
/// </remarks>
public partial class PrintDialog : Window
{
    private PrintJobRequest _request = null!;
    private LocalizationService _localization = null!;
    private IPrintDialogHost _host = null!;
    private readonly List<PrintDialogPrinter> _printers = [];
    private PdfDocumentService? _previewService;
    private WriteableBitmap? _previewBitmap;
    private CancellationTokenSource? _previewCancellation;
    private int _previewPage = 1;
    private bool _initializing = true;

    public PrintDialog()
    {
        InitializeComponent();
    }

    public PrintDialog(PrintJobRequest request, LocalizationService localization, IPrintDialogHost host)
        : this()
    {
        _request = request;
        _localization = localization;
        _host = host;

        Title = localization.T("L.Print");
        HeadingText.Text = localization.T("L.Print");

        // The "system print dialog" link is a Windows escape hatch for driver-specific options.
        // A platform without such a dialog hides the link and its hint instead of offering a
        // button that does nothing.
        SystemDialogButton.IsVisible = host.SupportsSystemPrintDialog;
        SystemDialogHint.IsVisible = host.SupportsSystemPrintDialog;

        LoadPrinters();
        // The radio buttons have no initial state in XAML; without this "All pages" is not
        // selected and Print starts disabled.
        AllPagesRadio.IsChecked = true;
        _initializing = false;

        UpdateRangeState();
        _ = LoadPreviewAsync();
    }

    private PrintDialogPrinter? SelectedPrinter =>
        PrinterBox.SelectedIndex >= 0 && PrinterBox.SelectedIndex < _printers.Count
            ? _printers[PrinterBox.SelectedIndex]
            : null;

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            Close(null);
            e.Handled = true;
            return;
        }

        base.OnKeyDown(e);
    }

    protected override void OnClosed(EventArgs e)
    {
        _previewCancellation?.Cancel();
        _previewCancellation?.Dispose();
        _previewCancellation = null;

        PreviewImage.Source = null;
        _previewBitmap?.Dispose();
        _previewBitmap = null;

        _previewService?.Dispose();
        _previewService = null;

        base.OnClosed(e);
    }

    private void LoadPrinters()
    {
        _printers.AddRange(_host.GetPrinters());
        PrinterBox.ItemsSource = _printers.Select(printer => printer.Name).ToList();

        if (_printers.Count == 0)
        {
            PrintButton.IsEnabled = false;
            PrinterHintText.Text = _localization.T("L.NoPrintersFound");
            return;
        }

        var defaultIndex = _printers.FindIndex(printer => printer.IsDefault);
        PrinterBox.SelectedIndex = defaultIndex >= 0 ? defaultIndex : 0;
        ApplyPrinterDefaults();
    }

    /// <summary>
    /// Opening on a printer fills the controls from the platform's defaults (the printer's
    /// DEVMODE on Windows), so the dialog shows what the printer would do by default instead
    /// of a hard-coded portrait/colour/one copy.
    /// </summary>
    private void ApplyPrinterDefaults()
    {
        var printer = SelectedPrinter;
        if (printer is null)
        {
            return;
        }

        var preferences = _host.GetDefaults(printer);

        CopiesBox.Value = preferences.Copies;
        PortraitRadio.IsChecked = !preferences.Landscape;
        LandscapeRadio.IsChecked = preferences.Landscape;
        ColorBox.SelectedIndex = preferences.Color ? 0 : 1;

        PrinterHintText.Text = printer.Detail;
    }

    private void OnPrinterChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_initializing)
        {
            return;
        }

        ApplyPrinterDefaults();
    }

    private void OnPagesModeChanged(object? sender, RoutedEventArgs e)
    {
        if (_initializing)
        {
            return;
        }

        PagesBox.IsEnabled = CustomPagesRadio.IsChecked == true;

        if (PagesBox.IsEnabled)
        {
            PagesBox.Focus();
            PagesBox.SelectAll();
        }

        UpdateRangeState();
    }

    private void OnPagesTextChanged(object? sender, TextChangedEventArgs e)
    {
        if (_initializing)
        {
            return;
        }

        UpdateRangeState();
    }

    private bool TryResolvePages(out PrintPageRange pages)
    {
        if (CustomPagesRadio.IsChecked == true)
        {
            if (PrintPageRange.TryParse(PagesBox.Text, _request.PageCount, out var parsed, out _))
            {
                pages = parsed!;
                return true;
            }

            pages = null!;
            return false;
        }

        pages = PrintPageRange.All(_request.PageCount);
        return true;
    }

    private void UpdateRangeState()
    {
        if (!TryResolvePages(out var pages))
        {
            RangeErrorText.IsVisible = true;
            RangeErrorText.Text = _localization.T("L.PrintPageRangeInvalid");
            PrintButton.IsEnabled = false;
            SummaryText.Text = string.Empty;
            return;
        }

        RangeErrorText.IsVisible = false;
        PrintButton.IsEnabled = SelectedPrinter is not null;
        SummaryText.Text = _localization.Format("L.PrintWillPrintFormat", pages.Count);

        if (!pages.Pages.Contains(_previewPage))
        {
            _previewPage = pages.Pages[0];
            _ = LoadPreviewAsync();
        }

        UpdatePreviewLabel(pages);
    }

    private void UpdatePreviewLabel(PrintPageRange pages)
    {
        PreviewLabel.Text = _localization.Format(
            "L.PreviewPageFormat",
            _previewPage,
            _request.PageCount);

        var index = IndexOf(pages, _previewPage);
        PrevPreviewButton.IsEnabled = index > 0;
        NextPreviewButton.IsEnabled = index >= 0 && index < pages.Count - 1;
    }

    private static int IndexOf(PrintPageRange pages, int page)
    {
        var list = pages.Pages;
        for (var index = 0; index < list.Count; index++)
        {
            if (list[index] == page)
            {
                return index;
            }
        }

        return -1;
    }

    private void OnPrevPreviewClick(object? sender, RoutedEventArgs e)
    {
        if (!TryResolvePages(out var pages))
        {
            return;
        }

        var index = IndexOf(pages, _previewPage);
        if (index <= 0)
        {
            return;
        }

        _previewPage = pages.Pages[index - 1];
        UpdatePreviewLabel(pages);
        _ = LoadPreviewAsync();
    }

    private void OnNextPreviewClick(object? sender, RoutedEventArgs e)
    {
        if (!TryResolvePages(out var pages))
        {
            return;
        }

        var index = IndexOf(pages, _previewPage);
        if (index < 0 || index >= pages.Count - 1)
        {
            return;
        }

        _previewPage = pages.Pages[index + 1];
        UpdatePreviewLabel(pages);
        _ = LoadPreviewAsync();
    }

    private async Task LoadPreviewAsync()
    {
        _previewCancellation?.Cancel();
        _previewCancellation?.Dispose();

        var cancellation = new CancellationTokenSource();
        _previewCancellation = cancellation;

        try
        {
            _previewService ??= new PdfDocumentService();

            using var skia = await _previewService.RenderPageAsync(
                _request.SnapshotPath,
                _previewPage,
                760,
                cancellationToken: cancellation.Token);

            if (cancellation.IsCancellationRequested || _previewCancellation != cancellation)
            {
                return;
            }

            var next = BitmapHelper.CreateBitmap(skia);
            var previous = _previewBitmap;
            _previewBitmap = next;
            PreviewImage.Source = next;
            previous?.Dispose();
        }
        catch (OperationCanceledException)
        {
            // Another page was requested while this one was rendering.
        }
        catch (Exception)
        {
            // A preview is not worth an error dialog: the page can still be printed.
            PreviewLabel.Text = string.Empty;
        }
    }

    private void OnPrintClick(object? sender, RoutedEventArgs e)
    {
        var printer = SelectedPrinter;
        if (printer is null || !TryResolvePages(out var pages))
        {
            return;
        }

        var preferences = new PrinterPreferences(
            (int)(CopiesBox.Value ?? 1),
            LandscapeRadio.IsChecked == true,
            ColorBox.SelectedIndex != 1);

        Close(PrintDialogResult.FromSelection(
            new PrintDialogSelection(printer.Name, pages, preferences)));
    }

    private void OnCancelClick(object? sender, RoutedEventArgs e) => Close(null);

    private void OnSystemDialogClick(object? sender, RoutedEventArgs e)
    {
        if (_host.SupportsSystemPrintDialog)
        {
            Close(PrintDialogResult.System);
        }
    }
}
