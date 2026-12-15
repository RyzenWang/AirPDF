using AirPdf.App.Services;
using AirPdf.App.Views;
using AirPdf.Core.Printing;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Xunit;

namespace AirPdf.App.Tests;

/// <summary>
/// The in-app print dialog's behaviour, without clicking: options come up filled, the page
/// range is validated as it is typed, the summary counts what will print, and the preview is
/// actually rendered from the snapshot.
/// </summary>
/// <remarks>
/// It drives the real <see cref="PrintDialog"/> on the real printer list, so it only means
/// something on Windows with a PDF writer installed; elsewhere it returns quietly.
/// </remarks>
public sealed class PrintDialogTests : IDisposable
{
    private static readonly string SamplePath =
        Path.Combine(AppContext.BaseDirectory, "Assets", "sample.pdf");

    private readonly LocalizationService _localization = new();

    public void Dispose() => _localization.Dispose();

    [AvaloniaFact]
    public async Task Dialog_ShowsTheOptionsAndAValidatedRangeSummary()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var dialog = new PrintDialog(new PrintJobRequest(SamplePath, "sample.pdf", 8), _localization);
        dialog.Show();

        try
        {
            var printerBox = dialog.FindControl<ComboBox>("PrinterBox")!;
            var allPages = dialog.FindControl<RadioButton>("AllPagesRadio")!;
            var customPages = dialog.FindControl<RadioButton>("CustomPagesRadio")!;
            var pagesBox = dialog.FindControl<TextBox>("PagesBox")!;
            var summary = dialog.FindControl<TextBlock>("SummaryText")!;
            var printButton = dialog.FindControl<Button>("PrintButton")!;
            var rangeError = dialog.FindControl<TextBlock>("RangeErrorText")!;

            Assert.True(printerBox.ItemCount > 0, "The printer list should be populated on Windows.");
            Assert.True(allPages.IsChecked);
            Assert.False(pagesBox.IsEnabled);

            Assert.Equal(
                _localization.Format("L.PrintWillPrintFormat", 8),
                summary.Text);
            Assert.True(printButton.IsEnabled);

            // Switch to a custom range: the box unlocks and the summary follows the text.
            customPages.IsChecked = true;
            Assert.True(pagesBox.IsEnabled);

            pagesBox.Text = "2-3";
            await WaitAsync(
                () => summary.Text == _localization.Format("L.PrintWillPrintFormat", 2),
                "the summary should follow the typed range");
            Assert.True(printButton.IsEnabled);
            Assert.False(rangeError.IsVisible);

            // A range the parser rejects disables Print and says why.
            pagesBox.Text = "nonsense";
            await WaitAsync(() => rangeError.IsVisible, "an invalid range should show its error");
            Assert.False(printButton.IsEnabled);
            Assert.Equal(string.Empty, summary.Text);

            pagesBox.Text = "2-3";
            await WaitAsync(() => printButton.IsEnabled, "a valid range should re-enable Print");
            Assert.True(printButton.IsEnabled);
            Assert.False(rangeError.IsVisible);

            // The preview renders the page that will print from the snapshot.
            await WaitAsync(
                () => dialog.FindControl<Image>("PreviewImage")!.Source is not null,
                "the preview should render");
            Assert.NotNull(dialog.FindControl<Image>("PreviewImage")!.Source);
        }
        finally
        {
            dialog.Close();
        }
    }

    [AvaloniaFact]
    public async Task Dialog_StartsItsPreviewOnTheFirstRequestedPage()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var dialog = new PrintDialog(new PrintJobRequest(SamplePath, "sample.pdf", 8), _localization);
        dialog.Show();

        try
        {
            var label = dialog.FindControl<TextBlock>("PreviewLabel")!;
            var next = dialog.FindControl<Button>("NextPreviewButton")!;
            var previous = dialog.FindControl<Button>("PrevPreviewButton")!;

            await WaitAsync(() => label.Text?.Contains('1') == true);

            Assert.Equal(_localization.Format("L.PreviewPageFormat", 1, 8), label.Text);
            Assert.False(previous.IsEnabled);
            Assert.True(next.IsEnabled);
        }
        finally
        {
            dialog.Close();
        }
    }

    private static async Task WaitAsync(Func<bool> condition, string? because = null, int timeoutMs = 20_000)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (DateTime.UtcNow < deadline && !condition())
        {
            await Task.Delay(50);
        }

        Assert.True(condition(), because ?? "Timed out waiting for the dialog to update.");
    }
}
