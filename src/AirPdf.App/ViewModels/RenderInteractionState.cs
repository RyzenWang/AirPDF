using Avalonia.Threading;

namespace AirPdf.App.ViewModels;

/// <summary>
/// Tracks whether the reader is actively scrolling or zooming. Page renders use a smaller
/// target while this is true, and pages that were rendered at the reduced size re-render
/// once the interaction has been quiet for a moment.
/// </summary>
public sealed class RenderInteractionState : IDisposable
{
    // 120 ms rather than 220 ms: the refine that follows a scroll is what makes a page
    // sharp, and waiting another fifth of a second after the reader has stopped is what
    // made "blurry, then clear" readable. The timer is restarted on every scroll tick, so
    // a shorter window does not fire in the middle of a continuous scroll.
    private static readonly TimeSpan QuietDelay = TimeSpan.FromMilliseconds(120);

    private readonly DispatcherTimer _timer;
    private volatile bool _isInteracting;

    public RenderInteractionState()
    {
        _timer = new DispatcherTimer { Interval = QuietDelay };
        _timer.Tick += (_, _) => EndInteraction();
    }

    public bool IsInteracting => _isInteracting;

    public event EventHandler? Changed;

    public void BeginInteraction()
    {
        if (!_isInteracting)
        {
            _isInteracting = true;
            Changed?.Invoke(this, EventArgs.Empty);
        }

        _timer.Stop();
        _timer.Start();
    }

    private void EndInteraction()
    {
        _timer.Stop();
        if (!_isInteracting)
        {
            return;
        }

        _isInteracting = false;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Dispose() => _timer.Stop();
}
