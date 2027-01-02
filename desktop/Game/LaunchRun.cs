namespace JimmCL.Desktop.Game;

// Step list and weights mirror the WPF loader combo built in ModLaunch.vb McLaunchStart.
public enum LaunchStepId
{
    Java,
    Login,
    Files,
    Arguments,
    Natives,
    PreLaunch,
    CustomCommand,
    StartProcess,
    WaitWindow,
    End
}

public enum LaunchStepState
{
    Waiting,
    Loading,
    Done,
    Failed,
    Canceled
}

public sealed record LaunchStepSnapshot(LaunchStepId Id, LaunchStepState State, double Progress, int Weight);

public sealed record LaunchRunSnapshot(
    IReadOnlyList<LaunchStepSnapshot> Steps,
    LaunchStepId? Current,
    LaunchStepState State,
    double Progress,
    bool IsLaunched);

/// <summary>
/// Thread-safe launch state shared by the engine and the launching page. The page polls
/// Snapshot() every 100 ms; engine threads update the run at real work boundaries only.
/// </summary>
public sealed class LaunchRun
{
    public const int TotalWeight = 44;

    private static readonly int[] Weights = [4, 15, 15, 2, 2, 1, 1, 2, 1, 1];
    // PageLaunchLeft.xaml.vb HorizonLaunch: sign-in, resources, process, window.
    private static readonly int[] HorizonWeights = [0, 2, 9, 0, 0, 0, 0, 1, 1, 0];
    private readonly int[] weights;
    private readonly int totalWeight;
    private readonly object gate = new();
    private readonly LaunchStepState[] states = new LaunchStepState[Weights.Length];
    private readonly double[] progress = new double[Weights.Length];
    private long downloadedBytes;

    // Set on successful launch and read only after awaiting LaunchAsync. Local
    // metadata can contain private instance names and must be filtered for sharing.
    internal (string Minecraft, string Loader) StartedGame { get; set; } = ("", "");
    internal CrashSession? Diagnostics { get; set; }
    internal LanWorld? World { get; set; }
    internal Func<Task>? ValidateFriendConnection { get; init; }

    public LaunchRun() : this(false) { }
    internal LaunchRun(bool horizon)
    {
        weights = horizon ? HorizonWeights : Weights;
        totalWeight = weights.Sum();
        for (int i = 0; i < weights.Length; i++)
            if (weights[i] == 0) Complete((LaunchStepId)i);
    }

    // Count only response payloads read by this launch. A cache hit or a checksum
    // pass is not a download, even though it advances the step's progress.
    internal long DownloadedBytes => Interlocked.Read(ref downloadedBytes);
    internal void RecordDownload(int bytes)
    {
        if (bytes > 0) Interlocked.Add(ref downloadedBytes, bytes);
    }

    private static int Index(LaunchStepId step)
    {
        int index = (int)step;
        return (uint)index < Weights.Length ? index : throw new ArgumentOutOfRangeException(nameof(step));
    }

    public static int Weight(LaunchStepId step) => Weights[Index(step)];

    public void Start(LaunchStepId step)
    {
        lock (gate)
        {
            int index = Index(step);
            if (states[index] is LaunchStepState.Done or LaunchStepState.Failed or LaunchStepState.Canceled) return;
            states[index] = LaunchStepState.Loading;
        }
    }

    /// <summary>Reports progress in 0..1 for a step; a waiting step becomes loading.</summary>
    public void Report(LaunchStepId step, double value)
    {
        lock (gate)
        {
            int index = Index(step);
            if (states[index] is LaunchStepState.Done or LaunchStepState.Failed or LaunchStepState.Canceled) return;
            states[index] = LaunchStepState.Loading;
            progress[index] = double.IsNaN(value) ? 0d : Math.Clamp(value, 0d, 1d);
        }
    }

    public void Complete(LaunchStepId step)
    {
        lock (gate)
        {
            int index = Index(step);
            if (states[index] is LaunchStepState.Failed or LaunchStepState.Canceled) return;
            states[index] = LaunchStepState.Done;
            progress[index] = 1d;
        }
    }

    /// <summary>Marks a step as failed and cancels every other unfinished step.</summary>
    public void Fail(LaunchStepId? step = null)
    {
        lock (gate)
        {
            int index;
            if (step is { } target) index = Index(target);
            else
            {
                index = Array.IndexOf(states, LaunchStepState.Loading);
                if (index < 0) index = Array.IndexOf(states, LaunchStepState.Waiting);
            }
            if (index < 0 || states[index] is LaunchStepState.Done or LaunchStepState.Failed or LaunchStepState.Canceled) return;
            states[index] = LaunchStepState.Failed;
            for (int i = 0; i < states.Length; i++)
                if (i != index && states[i] is LaunchStepState.Waiting or LaunchStepState.Loading)
                    states[i] = LaunchStepState.Canceled;
        }
    }

    public void Cancel()
    {
        lock (gate)
        {
            for (int i = 0; i < states.Length; i++)
                if (states[i] is LaunchStepState.Waiting or LaunchStepState.Loading)
                    states[i] = LaunchStepState.Canceled;
        }
    }

    public LaunchRunSnapshot Snapshot()
    {
        lock (gate)
        {
            var steps = new LaunchStepSnapshot[Weights.Length];
            double weighted = 0d;
            bool failed = false, canceled = false, allDone = true, allWaiting = true;
            int current = -1;
            for (int i = 0; i < steps.Length; i++)
            {
                LaunchStepState state = states[i];
                double value = Math.Clamp(progress[i], 0d, 1d);
                steps[i] = new LaunchStepSnapshot((LaunchStepId)i, state, value, weights[i]);
                weighted += weights[i] * value;
                if (state == LaunchStepState.Failed) failed = true;
                if (state == LaunchStepState.Canceled) canceled = true;
                if (state != LaunchStepState.Done) allDone = false;
                if (state != LaunchStepState.Waiting) allWaiting = false;
                if (current < 0 && state is LaunchStepState.Waiting or LaunchStepState.Loading) current = i;
            }
            LaunchStepState overall = failed ? LaunchStepState.Failed
                : canceled ? LaunchStepState.Canceled
                : allDone ? LaunchStepState.Done
                : allWaiting ? LaunchStepState.Waiting
                : LaunchStepState.Loading;
            LaunchStepId? currentStep = current >= 0 ? (LaunchStepId)current : null;
            bool launched = currentStep is LaunchStepId.WaitWindow or LaunchStepId.End
                || current < 0 && allDone;
            return new LaunchRunSnapshot(steps, currentStep, overall, weighted / totalWeight, launched);
        }
    }

    /// <summary>
    /// WPF PageLaunchLeft.LaunchingRefresh progress easing: approach the real value by
    /// 10% plus a 0.25 percentage-point nudge, but never show more than the actual value.
    /// </summary>
    public static double SmoothProgress(double shown, double actual)
    {
        actual = Math.Clamp(actual, 0d, 1d);
        if (actual >= shown) shown += (actual - shown) * 0.1 + 0.0025;
        if (actual <= shown) shown = actual;
        return Math.Clamp(shown, 0d, 1d);
    }
}
