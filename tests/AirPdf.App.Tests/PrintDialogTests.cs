using AirPdf.App.Services;
using AirPdf.App.Views;
using AirPdf.Core.Printing;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Xunit;

namespace AirPdf.App.Tests;

/// <summary>
/// The in-app print dialog's behaviour, without clicking: options come up filled, the page
/// range is validated as it is typed, the summary counts what will print, and the preview is
/// actually rendered from the snapshot.
/// </summary>
/// <remarks>
/// The dialog is shared by Windows and the CUPS implementation, so the printer list and the
/// defaults come from a fake host and the tests run on every CI platform.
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
        var host = new FakeHost();
        var dialog = new PrintDialog(
            new PrintJobRequest(SamplePath, "sample.pdf", 8),
            _localization,
            host);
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

            Assert.Equal(2, printerBox.ItemCount);
            Assert.Equal(0, printerBox.SelectedIndex);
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
        var dialog = new PrintDialog(
            new PrintJobRequest(SamplePath, "sample.pdf", 8),
            _localization,
            new FakeHost());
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

    [AvaloniaFact]
    public void Dialog_HidesTheSystemDialogLinkWhenThePlatformHasNone()
    {
        var withoutNative = new FakeHost { SupportsSystemPrintDialog = false };
        var linuxLike = new PrintDialog(
            new PrintJobRequest(SamplePath, "sample.pdf", 8),
            _localization,
            withoutNative);
        linuxLike.Show();

        try
        {
            Assert.False(linuxLike.FindControl<Button>("SystemDialogButton")!.IsVisible);
            Assert.False(linuxLike.FindControl<TextBlock>("SystemDialogHint")!.IsVisible);
        }
        finally
        {
            linuxLike.Close();
        }

        var windowsLike = new PrintDialog(
            new PrintJobRequest(SamplePath, "sample.pdf", 8),
            _localization,
            new FakeHost());
        windowsLike.Show();

        try
        {
            Assert.True(windowsLike.FindControl<Button>("SystemDialogButton")!.IsVisible);
            Assert.True(windowsLike.FindControl<TextBlock>("SystemDialogHint")!.IsVisible);
        }
        finally
        {
            windowsLike.Close();
        }
    }

    [AvaloniaFact]
    public void Dialog_AppliesTheHostsDefaultsForTheSelectedPrinter()
    {
        var host = new FakeHost
        {
            DefaultsFor = printer => printer.Name == "Second queue"
                ? new PrinterPreferences(3, Landscape: true, Color: false)
                : new PrinterPreferences(1, Landscape: false, Color: true)
        };

        var dialog = new PrintDialog(
            new PrintJobRequest(SamplePath, "sample.pdf", 8),
            _localization,
            host);
        dialog.Show();

        try
        {
            var printerBox = dialog.FindControl<ComboBox>("PrinterBox")!;
            var copies = dialog.FindControl<NumericUpDown>("CopiesBox")!;
            var landscape = dialog.FindControl<RadioButton>("LandscapeRadio")!;
            var color = dialog.FindControl<ComboBox>("ColorBox")!;

            Assert.Equal(1m, copies.Value);
            Assert.False(landscape.IsChecked);
            Assert.Equal(0, color.SelectedIndex);

            printerBox.SelectedIndex = 1;

            Assert.Equal(3m, copies.Value);
            Assert.True(landscape.IsChecked);
            Assert.Equal(1, color.SelectedIndex);
            Assert.Equal("other driver", dialog.FindControl<TextBlock>("PrinterHintText")!.Text);
        }
        finally
        {
            dialog.Close();
        }
    }

    [AvaloniaFact]
    public void Dialog_UsesTheManagedTitleBarWithOneCloseAction()
    {
        var dialog = new PrintDialog(
            new PrintJobRequest(SamplePath, "sample.pdf", 8),
            _localization,
            new FakeHost());
        dialog.Show();

        try
        {
            Dispatcher.UIThread.RunJobs();
            Assert.Same(
                dialog.FindControl<ComboBox>("PrinterBox"),
                dialog.FocusManager?.GetFocusedElement());
            var titleBar = dialog.FindControl<Border>("PrintTitleBar");
            var close = dialog.FindControl<Button>("TitleBarCloseButton");
            var documentName = dialog.FindControl<TextBlock>("DocumentNameText");
            Assert.NotNull(titleBar);
            Assert.NotNull(close);
            Assert.NotNull(documentName);
            Assert.Equal("sample.pdf", documentName!.Text);
            Assert.Equal(_localization.T("L.Print"), dialog.Title);
            Assert.False(dialog.CanMinimize);
            Assert.False(dialog.CanMaximize);
            Assert.True(dialog.CanResize);
            var titleButtons = titleBar!.GetVisualDescendants().OfType<Button>().ToList();
            Assert.Single(titleButtons);
            Assert.Same(close, titleButtons[0]);

            if (OperatingSystem.IsWindows())
            {
                dialog.UpdateLayout();
                Assert.True(titleBar.IsVisible);
                Assert.Equal(44, titleBar.Bounds.Height);
                Assert.Equal(46, close!.Bounds.Width);
                Assert.Equal(32, close.Bounds.Height);
                Assert.Equal(SystemDecorations.None, dialog.SystemDecorations);
                Assert.False(dialog.ExtendClientAreaToDecorationsHint);
                Assert.Contains(WindowTransparencyLevel.Transparent, dialog.TransparencyLevelHint);
                Assert.Equal(1160, dialog.Width);
                Assert.Equal(924, dialog.Height);
                Assert.Equal(1020, dialog.MinWidth);
                Assert.Equal(784, dialog.MinHeight);

                var surface = dialog.FindControl<Border>("DialogSurface")!;
                var shadow = dialog.FindControl<Border>("DialogShadow")!;
                var outline = dialog.FindControl<Border>("DialogOutline")!;
                Assert.Equal(new Thickness(80), surface.Margin);
                Assert.Equal(new Thickness(1), surface.BorderThickness);
                Assert.Equal(new CornerRadius(12), surface.CornerRadius);
                var frameBrush = Assert.IsAssignableFrom<ISolidColorBrush>(surface.BorderBrush);
                Assert.Equal(Color.Parse("#A99E8B"), frameBrush.Color);
                Assert.Equal(new Thickness(80), outline.Margin);
                Assert.Equal(new Thickness(1), outline.BorderThickness);
                Assert.Equal(new CornerRadius(12), outline.CornerRadius);
                Assert.False(outline.IsHitTestVisible);
                Assert.Equal(new Thickness(80), shadow.Margin);
                Assert.Equal(new CornerRadius(12), shadow.CornerRadius);
                Assert.Equal(2, shadow.BoxShadow.Count);
                Assert.False(shadow.IsHitTestVisible);
                Assert.True(dialog.FindControl<Grid>("ResizeGripLayer")!.IsVisible);
                Assert.Equal(8, dialog.FindControl<Grid>("ResizeGripLayer")!.Children.OfType<Border>().Count());

                // The task is first; the caption close button trails the normal dialog
                // controls, just like a native caption button would.
                Control? previous = null;
                var reachedClose = false;
                for (var i = 0; i < 20; i++)
                {
                    dialog.KeyPressQwerty(PhysicalKey.Tab, RawInputModifiers.None);
                    Dispatcher.UIThread.RunJobs();
                    var focused = dialog.FocusManager?.GetFocusedElement() as Control;
                    if (ReferenceEquals(focused, close))
                    {
                        Assert.Same(dialog.FindControl<Button>("PrintButton"), previous);
                        var chrome = close.GetVisualDescendants()
                            .OfType<ContentPresenter>()
                            .Single(presenter => presenter.Name == "PART_ContentPresenter");
                        Assert.Equal(new Thickness(2), chrome.BorderThickness);
                        dialog.KeyPressQwerty(PhysicalKey.Tab, RawInputModifiers.None);
                        Dispatcher.UIThread.RunJobs();
                        Assert.Same(
                            dialog.FindControl<ComboBox>("PrinterBox"),
                            dialog.FocusManager?.GetFocusedElement());
                        reachedClose = true;
                        break;
                    }

                    previous = focused;
                }

                Assert.True(reachedClose, "the title-bar close button was not reachable by Tab");
            }
        }
        finally
        {
            dialog.Close();
        }
    }

    [AvaloniaFact]
    public void Dialog_TitleBarCloseButtonClosesWithoutPrinting()
    {
        var dialog = new PrintDialog(
            new PrintJobRequest(SamplePath, "sample.pdf", 8),
            _localization,
            new FakeHost());
        dialog.Show();
        var closed = false;
        dialog.Closed += (_, _) => closed = true;

        var close = dialog.FindControl<Button>("TitleBarCloseButton")!;
        close.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, close));
        Dispatcher.UIThread.RunJobs();

        Assert.False(dialog.IsVisible);
        Assert.True(closed);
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

    private sealed class FakeHost : IPrintDialogHost
    {
        public bool SupportsSystemPrintDialog { get; set; } = true;

        public Func<PrintDialogPrinter, PrinterPreferences> DefaultsFor { get; set; } =
            _ => new PrinterPreferences(1, Landscape: false, Color: true);

        public IReadOnlyList<PrintDialogPrinter> GetPrinters() =>
        [
            new("Test queue", IsDefault: true, "test driver"),
            new("Second queue", IsDefault: false, "other driver")
        ];

        public PrinterPreferences GetDefaults(PrintDialogPrinter printer) => DefaultsFor(printer);
    }
}
