using System.Diagnostics;
using System.Runtime.CompilerServices;

namespace DotNetGE.Physics2D;

/// <summary>The parts of one Physics Scene step that <see cref="StepProfile2D"/> times, in the order a step runs them.</summary>
internal enum StepPhase2D
{
    /// <summary>The Scene lists the Entities that carry a Body, Collider, Joint or the settings, and reads the settings.</summary>
    Gather,

    /// <summary>The Scene brings the engine's bodies, shapes and joints in line with the Components.</summary>
    Reconcile,

    /// <summary>The Scene hands the engine every Component value that differs from what the engine last produced.</summary>
    PushState,

    /// <summary>Broad phase: the buffered moves query the trees for new pairs and the contacts are created.</summary>
    BroadPhasePairs,

    /// <summary>Broad phase: the dynamic and kinematic trees are rebuilt.</summary>
    TreeRebuild,

    /// <summary>Narrow phase: every awake contact's manifold is updated.</summary>
    Narrowphase,

    /// <summary>The contacts that started or stopped touching are linked into islands and moved in or out of the constraint graph.</summary>
    ContactStateChanges,

    /// <summary>Awake islands that were linked this step are merged.</summary>
    IslandMerge,

    /// <summary>The colour set-up, the island split and the constraint buffers.</summary>
    SolverSetup,

    /// <summary>Contact preparation: the wide constraints and the overflow constraints are built from the manifolds.</summary>
    PrepareContacts,

    /// <summary>Joint preparation.</summary>
    PrepareJoints,

    /// <summary>Solver sub steps: velocities integrated from gravity, forces and damping.</summary>
    IntegrateVelocities,

    /// <summary>Solver sub steps: warm starting of the joints and contacts.</summary>
    WarmStart,

    /// <summary>Solver sub steps: the biased constraint solve.</summary>
    SolveConstraints,

    /// <summary>Solver sub steps: positions integrated from the velocities.</summary>
    IntegratePositions,

    /// <summary>Solver sub steps: the relax pass without bias.</summary>
    Relax,

    /// <summary>Restitution, and the accumulated impulses stored back in the contacts for the next step's warm start.</summary>
    RestitutionAndStore,

    /// <summary>Body finalization: transforms, shape bounds, the enlarged-body flags and the sleep timers.</summary>
    Finalize,

    /// <summary>The broad-phase proxies of the enlarged bodies are enlarged and buffered as moves.</summary>
    EnlargeProxies,

    /// <summary>Continuous collision for the bullets and the fast bodies.</summary>
    Continuous,

    /// <summary>Islands that stayed still long enough are put to sleep.</summary>
    Sleep,

    /// <summary>Sensor overlaps.</summary>
    Sensors,

    /// <summary>The event list (and, only when asked for, the contact list) is rebuilt.</summary>
    Outputs,

    /// <summary>The Scene writes the simulated pose and velocities back to the Components.</summary>
    PullState,

    /// <summary>The Scene publishes the Contact Events.</summary>
    PublishEvents,
}

/// <summary>
/// An opt-in stopwatch for the phases of a Physics Scene step (showcase-demos/17): the time and the bytes allocated in each <see cref="StepPhase2D"/>, added up over the steps run while it is on.
/// It is off by default and then costs one static field read and one branch (never taken) at each phase boundary: <see cref="Start"/>, <see cref="Lap"/> and <see cref="BeginStep"/> test
/// <see cref="Enabled"/> first and do nothing else, and the work that reads the clock is in a method of its own that the disabled path never reaches. It is a measurement hook of the frame-time
/// harness, which is why its state is static and internal, not a setting of a Physics Scene: it is process wide and not thread safe, so it is meant for one scene stepped on one thread, which is what the
/// harness does when DOTNETGE_FRAME_SPLIT is set, and nothing in a Game turns it on. It never changes what a step computes.
/// </summary>
internal static class StepProfile2D
{
    /// <summary>The number of phases.</summary>
    public const int PhaseCount = (int)StepPhase2D.PublishEvents + 1;

    /// <summary>The ticks (Stopwatch ticks) spent in each phase since the last <see cref="Reset"/>.</summary>
    public static readonly long[] Ticks = new long[PhaseCount];

    /// <summary>The bytes allocated by the stepping thread in each phase since the last <see cref="Reset"/>.</summary>
    public static readonly long[] Bytes = new long[PhaseCount];

    /// <summary>True while phases are being timed.</summary>
    public static bool Enabled;

    /// <summary>Zeroes the totals.</summary>
    public static void Reset()
    {
        System.Array.Clear(Ticks);
        System.Array.Clear(Bytes);
    }

    /// <summary>Starts a lap: the timestamp to give <see cref="Lap"/>, or zero when off.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static long Start() => Enabled ? Stopwatch.GetTimestamp() : 0;

    /// <summary>Adds the time since <paramref name="since"/> to <paramref name="phase"/> and returns the timestamp that starts the next lap.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static long Lap(StepPhase2D phase, long since)
    {
        if (!Enabled)
        {
            return 0;
        }

        return LapSlow(phase, since);
    }

    private static long LapSlow(StepPhase2D phase, long since)
    {
        // Bytes are read first and last so that the cost of this method's own bookkeeping is not charged to the phase it ends.
        var now = Stopwatch.GetTimestamp();
        Ticks[(int)phase] += now - since;
        var allocated = System.GC.GetAllocatedBytesForCurrentThread();
        Bytes[(int)phase] += allocated - _lastAllocated;
        _lastAllocated = allocated;
        return Stopwatch.GetTimestamp();
    }

    private static long _lastAllocated;

    /// <summary>Marks the start of a step so that the allocation of the first lap is counted from here.</summary>
    public static void BeginStep()
    {
        if (Enabled)
        {
            _lastAllocated = System.GC.GetAllocatedBytesForCurrentThread();
        }
    }
}
