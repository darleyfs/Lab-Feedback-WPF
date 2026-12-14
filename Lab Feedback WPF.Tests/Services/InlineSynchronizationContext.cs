namespace Lab_Feedback_WPF_Tests.Services;

/// <summary>
/// Stands in for the UI thread: every await continuation runs on the calling thread, immediately.
/// Without it, two awaiters of one task resume on different threads, which the app never does.
/// </summary>
internal sealed class InlineSynchronizationContext : SynchronizationContext
{
    public override void Post(SendOrPostCallback d, object? state) => d(state);
}
