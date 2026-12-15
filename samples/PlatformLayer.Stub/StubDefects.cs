using System;

namespace PlatformLayerStub;

/// <summary>
/// Deliberate bugs a <see cref="StubPlatformLayer"/> can be built with, each the kind of mistake a real layer makes. They exist to show that the
/// Conformance Suite is not a rubber stamp: <see cref="DefectCheck"/> runs the suite against a layer with each one and demands the named Case fails.
/// </summary>
[Flags]
public enum StubDefects
{
    /// <summary>A correct layer.</summary>
    None = 0,

    /// <summary>Suspending delivers no final Frame, so the Game never gets its chance to save.</summary>
    NoFinalFrame = 1,

    /// <summary>The final Frame reports the Active lifecycle instead of Suspending, so the Game cannot tell it must save now.</summary>
    FinalFrameNotSuspending = 2,

    /// <summary>Frames keep reaching the Game while the application is suspended.</summary>
    FramesWhileSuspended = 4,

    /// <summary>The first Frame after a resume carries no Resumed event.</summary>
    NoResumedEvent = 8,

    /// <summary>Suspension is acknowledged before the writes of the final Frame reach storage, so the process may be frozen with the save lost.</summary>
    SuspendWithoutFlush = 16,

    /// <summary>A write overwrites the old blob in place, so a shorter write leaves the tail of the longer one behind.</summary>
    NonAtomicReplace = 32,

    /// <summary>A zero-size Surface is clamped to one pixel instead of being reported, so the Game never learns it has nothing to draw into.</summary>
    ClampsZeroSurface = 64,

    /// <summary>A Storage write is carried out but never reported with a completion event.</summary>
    NoWriteCompletion = 128,
}
