namespace OffPlay.Shell;

/// <summary>
/// How the one-file build runs its background analysis: it starts a second copy of itself with
/// this first argument, followed by the worker's own <c>session --db &lt;file&gt;</c> arguments.
/// That copy runs only the analysis (no window, no single-instance hand-over, no updates).
/// </summary>
internal static class WorkerMode
{
    public const string Argument = "--offplay-analysis-worker";
}
