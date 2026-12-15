#if DOTNETGE_RECORDER
using System;
using DotNetGE.Recordings;

namespace DotNetGE.Hosting;

// The hooks of the recorder (ADR 0020). The whole file is compiled only where the Sdk defines DOTNETGE_RECORDER, which is every configuration but
// Release, so a Release Game carries no recorder and its Frame calls no hook.
public sealed partial class Game
{
    private FrameRecorder? _recorder;

    internal void Attach(FrameRecorder recorder)
    {
        if (_recorder is not null)
        {
            throw new InvalidOperationException("This Game is already being recorded.");
        }

        _recorder = recorder;
    }

    internal void Detach(FrameRecorder recorder)
    {
        if (ReferenceEquals(_recorder, recorder))
        {
            _recorder = null;
        }
    }

    partial void OnFrameStarted(in FrameRequest request, in InputBatch input) => _recorder?.FrameStarted(in request, in input);

    partial void OnFrameFinished() => _recorder?.FrameFinished(PendingCommands);
}
#endif
